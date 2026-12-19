using System;
using NAudio.Wave;

namespace Task_4.Services
{
    /// <summary>
    /// Пофреймовая огибающая деки для Dual-Deck Crossfade с равномощностной кривой (equal-power sin/cos),
    /// синхронизацией доступа к источнику и автоматическим завершением потока при затухании до нуля.
    /// </summary>
    public sealed class DeckEnvelopeSampleProvider : ISampleProvider
    {
        private const double HalfPi = Math.PI * 0.5;

        private readonly ISampleProvider _source;
        private readonly object _readerLock;
        private readonly object _envelopeLock = new object();
        private readonly int _channels;
        private readonly int _sampleRate;

        private float _currentGain = 1.0f;
        private float _startGain = 1.0f;
        private int _totalFadeFrames;
        private int _elapsedFadeFrames;
        private bool _isFading;
        private bool _isFadingIn;
        private bool _stopStreamOnZero;
        private volatile bool _completedOnZero;
        private volatile bool _endOfStreamReached;
        private volatile bool _disposed;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public bool EndOfStreamReached => _endOfStreamReached;

        public bool HasCompletedFadeOut => _completedOnZero;

        public bool IsFading
        {
            get
            {
                lock (_envelopeLock)
                {
                    return _isFading;
                }
            }
        }

        public float CurrentGain
        {
            get
            {
                lock (_envelopeLock)
                {
                    return _currentGain;
                }
            }
        }

        public DeckEnvelopeSampleProvider(ISampleProvider source, object readerLock = null)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _readerLock = readerLock ?? new object();
            _channels = Math.Max(1, _source.WaveFormat.Channels);
            _sampleRate = Math.Max(1, _source.WaveFormat.SampleRate);
        }

        public void StartEqualPowerFadeIn(int durationMs)
        {
            lock (_envelopeLock)
            {
                _completedOnZero = false;
                _stopStreamOnZero = false;

                if (durationMs <= 0)
                {
                    _currentGain = 1.0f;
                    _startGain = 1.0f;
                    _totalFadeFrames = 0;
                    _elapsedFadeFrames = 0;
                    _isFading = false;
                    return;
                }

                _currentGain = 0.0f;
                _startGain = 0.0f;
                _totalFadeFrames = Math.Max(1, (int)Math.Round(_sampleRate * (durationMs / 1000.0)));
                _elapsedFadeFrames = 0;
                _isFadingIn = true;
                _isFading = true;
            }
        }

        public void StartEqualPowerFadeOut(int durationMs, bool stopStreamOnZero = true)
        {
            lock (_envelopeLock)
            {
                _stopStreamOnZero = stopStreamOnZero;

                if (durationMs <= 0 || _currentGain <= 0.0001f)
                {
                    _currentGain = 0.0f;
                    _startGain = 0.0f;
                    _totalFadeFrames = 0;
                    _elapsedFadeFrames = 0;
                    _isFading = false;
                    if (stopStreamOnZero)
                        _completedOnZero = true;
                    return;
                }

                _startGain = _currentGain;
                _totalFadeFrames = Math.Max(1, (int)Math.Round(_sampleRate * (durationMs / 1000.0)));
                _elapsedFadeFrames = 0;
                _isFadingIn = false;
                _isFading = true;
                _completedOnZero = false;
            }
        }

        public void SnapToFullGain()
        {
            lock (_envelopeLock)
            {
                _currentGain = 1.0f;
                _startGain = 1.0f;
                _totalFadeFrames = 0;
                _elapsedFadeFrames = 0;
                _isFading = false;
                _stopStreamOnZero = false;
                _completedOnZero = false;
            }
        }

        public void ResetForReplay()
        {
            lock (_envelopeLock)
            {
                _endOfStreamReached = false;
                _completedOnZero = false;
                _stopStreamOnZero = false;
                _currentGain = 1.0f;
                _startGain = 1.0f;
                _totalFadeFrames = 0;
                _elapsedFadeFrames = 0;
                _isFading = false;
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            if (count <= 0 || _completedOnZero)
                return 0;

            bool fading;
            bool fadingIn;
            bool stopOnZero;
            float startGain;
            float currentGain;
            int totalFrames;
            int elapsedFrames;

            lock (_envelopeLock)
            {
                if (_completedOnZero)
                    return 0;

                fading = _isFading;
                fadingIn = _isFadingIn;
                stopOnZero = _stopStreamOnZero;
                startGain = _startGain;
                currentGain = _currentGain;
                totalFrames = _totalFadeFrames;
                elapsedFrames = _elapsedFadeFrames;
            }

            int requestedSamples = count - (count % _channels);
            if (requestedSamples <= 0)
                return 0;

            if (fading && !fadingIn && stopOnZero)
            {
                int remainingFrames = Math.Max(0, totalFrames - elapsedFrames);
                if (remainingFrames <= 0)
                {
                    MarkCompletedOnZero();
                    return 0;
                }

                int maxSamplesForFade = remainingFrames * _channels;
                if (requestedSamples > maxSamplesForFade)
                    requestedSamples = maxSamplesForFade;
            }

            int samplesRead;
            lock (_readerLock)
            {
                if (_disposed)
                    return 0;

                samplesRead = _source.Read(buffer, offset, requestedSamples);
            }

            if (samplesRead <= 0)
            {
                _endOfStreamReached = true;
                if (fading && !fadingIn && stopOnZero)
                    MarkCompletedOnZero();
                return 0;
            }

            if (!fading)
            {
                if (Math.Abs(currentGain - 1.0f) > 0.0001f)
                {
                    for (int n = 0; n < samplesRead; n++)
                        buffer[offset + n] *= currentGain;
                }

                return samplesRead;
            }

            bool finishedInThisRead = false;
            float gain = currentGain;
            int frameCount = samplesRead / _channels;
            int sampleIndex = offset;

            for (int f = 0; f < frameCount; f++)
            {
                if (fading)
                {
                    elapsedFrames++;
                    if (elapsedFrames >= totalFrames)
                    {
                        elapsedFrames = totalFrames;
                        gain = fadingIn ? 1.0f : 0.0f;
                        fading = false;
                        finishedInThisRead = true;
                    }
                    else
                    {
                        double progress = (double)elapsedFrames / totalFrames;
                        double angle = progress * HalfPi;
                        gain = fadingIn
                            ? (float)(startGain + (1.0 - startGain) * Math.Sin(angle))
                            : (float)(startGain * Math.Cos(angle));
                    }
                }

                for (int ch = 0; ch < _channels; ch++)
                {
                    buffer[sampleIndex] *= gain;
                    sampleIndex++;
                }
            }

            // Хвостовые сэмплы, если источник вернул неполный фрейм:
            while (sampleIndex < offset + samplesRead)
            {
                buffer[sampleIndex] *= gain;
                sampleIndex++;
            }

            lock (_envelopeLock)
            {
                // Обновляем состояние только если внешний поток не перезапустил огибающую во время Read().
                if (_isFading && _totalFadeFrames == totalFrames && _isFadingIn == fadingIn)
                {
                    _elapsedFadeFrames = elapsedFrames;
                    _currentGain = gain;
                    if (finishedInThisRead)
                    {
                        _isFading = false;
                        if (!fadingIn && _stopStreamOnZero)
                            _completedOnZero = true;
                    }
                }
            }

            return samplesRead;
        }

        internal void MarkDisposed()
        {
            lock (_readerLock)
            {
                _disposed = true;
            }
        }

        private void MarkCompletedOnZero()
        {
            lock (_envelopeLock)
            {
                _currentGain = 0.0f;
                _isFading = false;
                _completedOnZero = true;
            }
        }
    }
}
