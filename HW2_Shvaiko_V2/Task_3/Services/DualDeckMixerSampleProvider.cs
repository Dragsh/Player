using System;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Task_3.Services
{
    /// <summary>
    /// Нормализует произвольный аудиопоток ISampleProvider (моно/многоканал/любая частота дискретизации)
    /// в единый формат стерео IEEE Float заданной частоты дискретизации для микширования.
    /// </summary>
    public static class AudioFormatNormalizer
    {
        public const int DefaultMixerSampleRate = 44100;
        public const int MixerChannels = 2;

        public static WaveFormat CreateMixerFormat(int sampleRate = DefaultMixerSampleRate) =>
            WaveFormat.CreateIeeeFloatWaveFormat(Math.Max(1000, sampleRate), MixerChannels);

        public static ISampleProvider NormalizeToStereoFloat(ISampleProvider source, int targetSampleRate = DefaultMixerSampleRate)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            int safeTargetRate = Math.Max(1000, targetSampleRate);
            ISampleProvider current = source;

            if (current.WaveFormat.Channels == 1)
                current = new MonoToStereoSampleProvider(current);
            else if (current.WaveFormat.Channels > 2)
                current = new MultiChannelToStereoSampleProvider(current);

            if (current.WaveFormat.SampleRate != safeTargetRate)
                current = new WdlResamplingSampleProvider(current, safeTargetRate);

            return current;
        }

        private sealed class MultiChannelToStereoSampleProvider : ISampleProvider
        {
            private readonly ISampleProvider _source;
            private readonly int _sourceChannels;
            private float[] _tempBuffer = Array.Empty<float>();

            public WaveFormat WaveFormat { get; }

            public MultiChannelToStereoSampleProvider(ISampleProvider source)
            {
                _source = source;
                _sourceChannels = source.WaveFormat.Channels;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int framesRequested = count / 2;
                if (framesRequested <= 0)
                    return 0;

                int sourceSamplesNeeded = framesRequested * _sourceChannels;
                if (_tempBuffer.Length < sourceSamplesNeeded)
                    _tempBuffer = new float[sourceSamplesNeeded];

                int sourceRead = _source.Read(_tempBuffer, 0, sourceSamplesNeeded);
                int framesRead = sourceRead / _sourceChannels;
                int outIndex = offset;

                for (int f = 0; f < framesRead; f++)
                {
                    int srcBase = f * _sourceChannels;
                    buffer[outIndex++] = _tempBuffer[srcBase];
                    buffer[outIndex++] = _tempBuffer[srcBase + 1];
                }

                return framesRead * 2;
            }
        }
    }

    /// <summary>
    /// Инкапсулирует одну аудиодеку (источник, блокировку чтения, огибающую кроссфейда и ресурс для освобождения).
    /// </summary>
    public sealed class CrossfadeDeck : IDisposable
    {
        private readonly IDisposable _ownedResource;
        private int _disposed;

        public CrossfadeDeck(
            ISampleProvider normalizedStereoSource,
            IDisposable ownedResource = null,
            object readerLock = null,
            string fullPath = null)
        {
            if (normalizedStereoSource == null)
                throw new ArgumentNullException(nameof(normalizedStereoSource));

            ReaderLock = readerLock ?? new object();
            FullPath = fullPath ?? string.Empty;
            _ownedResource = ownedResource;
            Envelope = new DeckEnvelopeSampleProvider(normalizedStereoSource, ReaderLock);
        }

        public object ReaderLock { get; }

        public string FullPath { get; }

        public DeckEnvelopeSampleProvider Envelope { get; }

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            Envelope.MarkDisposed();

            lock (ReaderLock)
            {
                try
                {
                    _ownedResource?.Dispose();
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>
    /// Единый двухдековый микшер (Dual-Deck Crossfade) поверх NAudio MixingSampleProvider
    /// с автоматической нормализацией формата и безопасным освобождением уходящей деки вне аудиопотока.
    /// </summary>
    public sealed class DualDeckMixerSampleProvider : ISampleProvider
    {
        private readonly MixingSampleProvider _mixer;
        private readonly object _stateLock = new object();
        private readonly Action<CrossfadeDeck> _disposeDeckAsync;

        private CrossfadeDeck _activeDeck;
        private CrossfadeDeck _outgoingDeck;
        private bool _activeDeckAttached;

        public WaveFormat WaveFormat => _mixer.WaveFormat;

        public bool HasActiveCrossfade
        {
            get
            {
                lock (_stateLock)
                {
                    return _outgoingDeck != null;
                }
            }
        }

        public CrossfadeDeck ActiveDeck
        {
            get
            {
                lock (_stateLock)
                {
                    return _activeDeck;
                }
            }
        }

        public DualDeckMixerSampleProvider(
            int sampleRate = AudioFormatNormalizer.DefaultMixerSampleRate,
            Action<CrossfadeDeck> disposeDeckAsync = null)
        {
            WaveFormat format = AudioFormatNormalizer.CreateMixerFormat(sampleRate);
            _mixer = new MixingSampleProvider(format)
            {
                ReadFully = false
            };
            _mixer.MixerInputEnded += Mixer_InputEnded;
            _disposeDeckAsync = disposeDeckAsync ?? (deck => ThreadPool.QueueUserWorkItem(_ => deck.Dispose()));
        }

        public int Read(float[] buffer, int offset, int count) =>
            _mixer.Read(buffer, offset, count);

        public void SetActiveDeck(CrossfadeDeck deck)
        {
            CrossfadeDeck oldActive;
            CrossfadeDeck oldOutgoing;

            lock (_stateLock)
            {
                oldActive = _activeDeck;
                oldOutgoing = _outgoingDeck;
                _activeDeck = deck;
                _outgoingDeck = null;
                _activeDeckAttached = deck != null;
            }

            if (oldOutgoing != null)
                _mixer.RemoveMixerInput(oldOutgoing.Envelope);
            if (oldActive != null)
                _mixer.RemoveMixerInput(oldActive.Envelope);

            if (deck != null)
            {
                ValidateDeckFormat(deck);
                deck.Envelope.SnapToFullGain();
                _mixer.AddMixerInput(deck.Envelope);
            }

            oldOutgoing?.Dispose();
            oldActive?.Dispose();
        }

        public void CrossfadeToDeck(CrossfadeDeck incomingDeck, int durationMs)
        {
            if (incomingDeck == null)
                throw new ArgumentNullException(nameof(incomingDeck));

            ValidateDeckFormat(incomingDeck);

            CrossfadeDeck previousOutgoing;
            CrossfadeDeck demotedActive;
            bool demoteWasAttached;

            lock (_stateLock)
            {
                previousOutgoing = _outgoingDeck;
                demotedActive = _activeDeck;
                demoteWasAttached = _activeDeckAttached;

                if (demotedActive != null && durationMs > 0)
                {
                    _outgoingDeck = demotedActive;
                }
                else
                {
                    _outgoingDeck = null;
                }

                _activeDeck = incomingDeck;
                _activeDeckAttached = true;
            }

            if (previousOutgoing != null)
            {
                _mixer.RemoveMixerInput(previousOutgoing.Envelope);
                previousOutgoing.Dispose();
            }

            if (demotedActive != null && durationMs > 0)
            {
                demotedActive.Envelope.StartEqualPowerFadeOut(durationMs, stopStreamOnZero: true);
                if (!demoteWasAttached)
                {
                    // Если уходящая дека уже достигла EOF, сразу убираем её.
                    DetachAndDisposeOutgoing(demotedActive);
                    incomingDeck.Envelope.SnapToFullGain();
                }
                else
                {
                    incomingDeck.Envelope.StartEqualPowerFadeIn(durationMs);
                }
            }
            else
            {
                if (demotedActive != null)
                {
                    _mixer.RemoveMixerInput(demotedActive.Envelope);
                    demotedActive.Dispose();
                }

                incomingDeck.Envelope.SnapToFullGain();
            }

            _mixer.AddMixerInput(incomingDeck.Envelope);
        }

        public void CancelOutgoingDeck()
        {
            CrossfadeDeck outgoing;
            CrossfadeDeck active;

            lock (_stateLock)
            {
                outgoing = _outgoingDeck;
                _outgoingDeck = null;
                active = _activeDeck;
            }

            if (outgoing != null)
            {
                _mixer.RemoveMixerInput(outgoing.Envelope);
                outgoing.Dispose();
            }

            active?.Envelope.SnapToFullGain();
        }

        public void ReattachActiveDeckIfNeeded()
        {
            CrossfadeDeck deckToReattach = null;

            lock (_stateLock)
            {
                if (_activeDeck != null && !_activeDeckAttached)
                {
                    _activeDeckAttached = true;
                    deckToReattach = _activeDeck;
                }
            }

            if (deckToReattach != null)
            {
                deckToReattach.Envelope.ResetForReplay();
                _mixer.AddMixerInput(deckToReattach.Envelope);
            }
        }

        public void ClearAllDecks()
        {
            CrossfadeDeck oldActive;
            CrossfadeDeck oldOutgoing;

            lock (_stateLock)
            {
                oldActive = _activeDeck;
                oldOutgoing = _outgoingDeck;
                _activeDeck = null;
                _outgoingDeck = null;
                _activeDeckAttached = false;
            }

            if (oldOutgoing != null)
                _mixer.RemoveMixerInput(oldOutgoing.Envelope);
            if (oldActive != null)
                _mixer.RemoveMixerInput(oldActive.Envelope);

            oldOutgoing?.Dispose();
            oldActive?.Dispose();
        }

        private void Mixer_InputEnded(object sender, SampleProviderEventArgs e)
        {
            CrossfadeDeck completedOutgoing = null;

            lock (_stateLock)
            {
                if (_outgoingDeck != null && ReferenceEquals(_outgoingDeck.Envelope, e.SampleProvider))
                {
                    completedOutgoing = _outgoingDeck;
                    _outgoingDeck = null;
                }
                else if (_activeDeck != null && ReferenceEquals(_activeDeck.Envelope, e.SampleProvider))
                {
                    _activeDeckAttached = false;
                }
            }

            if (completedOutgoing != null)
                _disposeDeckAsync(completedOutgoing);
        }

        private void DetachAndDisposeOutgoing(CrossfadeDeck outgoing)
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_outgoingDeck, outgoing))
                    _outgoingDeck = null;
            }

            _mixer.RemoveMixerInput(outgoing.Envelope);
            outgoing.Dispose();
        }

        private void ValidateDeckFormat(CrossfadeDeck deck)
        {
            WaveFormat deckFormat = deck.Envelope.WaveFormat;
            if (deckFormat.SampleRate != WaveFormat.SampleRate ||
                deckFormat.Channels != WaveFormat.Channels ||
                deckFormat.Encoding != WaveFormatEncoding.IeeeFloat)
            {
                throw new ArgumentException(
                    $"Формат деки ({deckFormat}) не совпадает с форматом микшера ({WaveFormat}).");
            }
        }
    }
}
