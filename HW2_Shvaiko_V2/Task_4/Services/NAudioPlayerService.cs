using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using NAudio.Wave;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Реализация аудиодвижка на базе NAudio (DualDeckMixerSampleProvider + EqualizerSampleProvider +
    /// AudioAnalyzerSampleProvider + WaveOutEvent) с реальной многополосной фильтрацией частот,
    /// Soft Fade и бесшовным Dual-Deck Crossfade с ресемплингом.
    /// </summary>
    public sealed class NAudioPlayerService : IAudioPlayerService
    {
        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _timer;
        private readonly object _streamLock = new object();
        private readonly object _tailLock = new object();
        private readonly object _pendingDisposeLock = new object();
        private readonly List<CrossfadeDeck> _pendingDisposeDecks = new List<CrossfadeDeck>();
        private readonly double[] _equalizerBandGains = EqualizerBands.CreateFlatGains();

        private readonly IAudioDeviceEnumerator _deviceEnumerator;
        private DualDeckMixerSampleProvider _mixer;
        private CrossfadeDeck _activeDeck;
        private IAudioStreamReader _audioReader;
        private EqualizerSampleProvider _equalizer;
        private AudioAnalyzerSampleProvider _analyzer;
        private AudioOutputSession _outputSession;
        private EventHandler<StoppedEventArgs> _playbackStoppedHandler;
        private DetachedFadeOutTail _activeFadeTail;
        private string _loadedFullPath;
        private ReplayGainInfo _currentReplayGain = ReplayGainInfo.Empty;
        private int _mixerSampleRate = AudioFormatNormalizer.DefaultMixerSampleRate;
        private AudioOutputApi _outputApi = AudioOutputApi.WaveOut;
        private string _outputDeviceId = string.Empty;
        private AudioOutputBackendInfo _activeOutputInfo = AudioOutputBackendInfo.CreateDefault();
        private bool _gaplessPlaybackEnabled = true;
        private ReplayGainMode _replayGainMode = ReplayGainMode.Off;
        private double _preampDb = ReplayGainDefaults.DefaultPreampDb;

        private bool _hasMedia;
        private bool _isLiveStream;
        private bool _userStopped;
        private bool _disposed;
        private int _loadGeneration;
        private int _activeGeneration;
        private int _fadeOperationId;
        private bool _isFadingOutToPause;
        private bool _isFadingOutToStop;
        private double _volume = 50;
        private double _balance;
        private bool _equalizerEnabled = true;
        private int _fadeDurationMs = AudioFadePresets.DefaultDurationMs;
        private readonly System.Net.Http.HttpMessageHandler _radioHttpHandler;

        public event EventHandler MediaOpened;
        public event EventHandler MediaEnded;
        public event EventHandler<MediaErrorEventArgs> MediaFailed;
        public event EventHandler<PlaybackPositionEventArgs> PositionChanged;
        public event EventHandler<StreamMetadataEventArgs> StreamMetadataChanged;
        public event EventHandler<GaplessTransitionEventArgs> GaplessTransitioned;
        public event EventHandler<OutputDeviceFallbackEventArgs> OutputDeviceFallback;

        public double Volume
        {
            get => _volume;
            set
            {
                _volume = Clamp(value, 0, 100);
                if (!_disposed && _equalizer != null)
                    _equalizer.Volume = _volume;
            }
        }

        public double Balance
        {
            get => _balance;
            set
            {
                _balance = Clamp(value, -100, 100);
                if (!_disposed && _equalizer != null)
                    _equalizer.Balance = _balance;
            }
        }

        public bool EqualizerEnabled
        {
            get => _equalizerEnabled;
            set
            {
                _equalizerEnabled = value;
                if (!_disposed && _equalizer != null)
                    _equalizer.IsEnabled = _equalizerEnabled;
            }
        }

        public int FadeDurationMs
        {
            get => _fadeDurationMs;
            set => _fadeDurationMs = AudioFadePresets.NormalizeDurationMs(value);
        }

        public bool SupportsCrossfade => true;
        public bool SupportsGapless => true;
        public bool SupportsOutputSelection => true;

        public AudioOutputApi OutputApi => _outputApi;
        public string OutputDeviceId => _outputDeviceId;
        public AudioOutputBackendInfo ActiveOutputInfo => _activeOutputInfo;

        public bool GaplessPlaybackEnabled
        {
            get => _gaplessPlaybackEnabled;
            set
            {
                _gaplessPlaybackEnabled = value;
                if (!value)
                    ClearPreloadedNextTrack();
            }
        }

        public ReplayGainMode ReplayGainMode
        {
            get => _replayGainMode;
            set
            {
                ReplayGainMode normalized = Enum.IsDefined(typeof(ReplayGainMode), value) ? value : ReplayGainMode.Off;
                if (_replayGainMode == normalized)
                    return;

                _replayGainMode = normalized;
                ApplyReplayGainToAllDecks();
            }
        }

        public double PreampDb
        {
            get => _preampDb;
            set
            {
                double clamped = ReplayGainDefaults.ClampPreampDb(value);
                _preampDb = clamped;
                if (!_disposed && _equalizer != null)
                    _equalizer.PreampDb = clamped;
            }
        }

        internal bool IsCrossfading => !_disposed && _mixer != null && _mixer.HasActiveCrossfade;
        internal bool HasPreloadedNextTrack => !_disposed && _mixer != null && _mixer.HasPreloadedNextDeck;

        public IReadOnlyList<double> EqualizerBandGains =>
            Array.AsReadOnly((double[])_equalizerBandGains.Clone());

        public TimeSpan Position
        {
            get
            {
                if (_disposed || !_hasMedia)
                    return TimeSpan.Zero;

                CrossfadeDeck deck;
                IAudioStreamReader reader;
                lock (_streamLock)
                {
                    deck = _activeDeck;
                    reader = _audioReader;
                }

                if (deck == null || reader == null)
                    return TimeSpan.Zero;

                lock (deck.ReaderLock)
                {
                    return !deck.IsDisposed ? reader.CurrentTime : TimeSpan.Zero;
                }
            }
            set
            {
                if (_disposed || !_hasMedia || _isLiveStream)
                    return;

                CrossfadeDeck deck;
                IAudioStreamReader reader;
                DualDeckMixerSampleProvider mixer;
                lock (_streamLock)
                {
                    deck = _activeDeck;
                    reader = _audioReader;
                    mixer = _mixer;
                }

                if (deck == null || reader == null)
                    return;

                TimeSpan clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                TimeSpan duration = Duration;
                if (duration > TimeSpan.Zero && clamped > duration)
                    clamped = duration;

                mixer?.CancelOutgoingDeck();
                mixer?.CancelPreloadedNextDeck();

                lock (deck.ReaderLock)
                {
                    if (deck.IsDisposed)
                        return;

                    reader.CurrentTime = clamped;
                    deck.Envelope.ResetForReplay();
                }

                mixer?.ReattachActiveDeckIfNeeded();
                _equalizer?.ResetFilterState();
                _equalizer?.ResetEndOfStream();
                _analyzer?.Reset();

                RaisePositionChanged();
            }
        }

        public TimeSpan Duration
        {
            get
            {
                if (_disposed || !_hasMedia)
                    return TimeSpan.Zero;

                CrossfadeDeck deck;
                IAudioStreamReader reader;
                lock (_streamLock)
                {
                    deck = _activeDeck;
                    reader = _audioReader;
                }

                if (deck == null || reader == null)
                    return TimeSpan.Zero;

                lock (deck.ReaderLock)
                {
                    return !deck.IsDisposed ? reader.TotalTime : TimeSpan.Zero;
                }
            }
        }

        public bool HasMedia => !_disposed && _hasMedia;

        public bool IsLiveStream => !_disposed && _hasMedia && _isLiveStream;

        public NAudioPlayerService(
            Dispatcher dispatcher = null,
            System.Net.Http.HttpMessageHandler radioHttpHandler = null,
            IAudioDeviceEnumerator deviceEnumerator = null)
        {
            _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
            _radioHttpHandler = radioHttpHandler;
            _deviceEnumerator = deviceEnumerator ?? new WasapiAudioDeviceEnumerator();
            _timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _timer.Tick += OnTimerTick;
        }

        public void SetEqualizerBandGain(int bandIndex, double gainDb)
        {
            if (bandIndex < 0 || bandIndex >= _equalizerBandGains.Length)
                throw new ArgumentOutOfRangeException(nameof(bandIndex));

            double clamped = EqualizerBands.ClampGain(gainDb);
            _equalizerBandGains[bandIndex] = clamped;

            if (!_disposed && _equalizer != null)
                _equalizer.SetBandGain(bandIndex, clamped);
        }

        public void SetEqualizerBandGains(IReadOnlyList<double> gainsDb)
        {
            double[] normalized = EqualizerBands.NormalizeGains(gainsDb);
            Array.Copy(normalized, _equalizerBandGains, _equalizerBandGains.Length);

            if (!_disposed && _equalizer != null)
                _equalizer.SetBandGains(_equalizerBandGains);
        }

        public AudioSpectrumSnapshot GetSpectrumSnapshot()
        {
            if (_disposed || !_hasMedia)
                return AudioSpectrumSnapshot.Empty;

            AudioAnalyzerSampleProvider analyzer = _analyzer;
            return analyzer != null ? analyzer.CaptureSnapshot() : AudioSpectrumSnapshot.Empty;
        }

        public void FadeOut(int durationMs)
        {
            if (_disposed || !_hasMedia || _equalizer == null)
                return;

            int effectiveMs = durationMs > 0 ? Math.Min(durationMs, AudioFadePresets.MaxDurationMs) : 0;
            if (effectiveMs <= 0)
                return;

            if (_outputSession?.Player != null && _outputSession.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing)
                _equalizer.StartFadeOut(effectiveMs);
        }

        public void CancelFadeOut(int restoreDurationMs = 150)
        {
            if (_disposed || !_hasMedia || _equalizer == null)
                return;

            _fadeOperationId++;
            _isFadingOutToPause = false;
            _isFadingOutToStop = false;

            if (_equalizer.CurrentFadeGain < 0.999f)
                _equalizer.StartFadeIn(Math.Max(0, restoreDurationMs));
            else if (_equalizer.IsFading)
                _equalizer.SetFadeGainImmediate(1.0f);
        }

        public void ReleaseInactiveFileLocks()
        {
            if (_disposed)
                return;

            DisposeActiveFadeTail();

            DualDeckMixerSampleProvider mixer;
            lock (_streamLock)
            {
                mixer = _mixer;
            }

            mixer?.CancelOutgoingDeck();
            FlushPendingDisposeDecks();
        }

        public AudioOutputBackendInfo ApplyOutputSettings(AudioOutputApi api, string deviceId)
        {
            AudioOutputApi normalizedApi = Enum.IsDefined(typeof(AudioOutputApi), api) ? api : AudioOutputApi.WaveOut;
            string normalizedDeviceId = (deviceId ?? string.Empty).Trim();

            _outputApi = normalizedApi;
            _outputDeviceId = normalizedDeviceId;

            if (_disposed)
                return _activeOutputInfo;

            AudioOutputBackendInfo targetInfo = AudioOutputFactory.ResolveTargetFormat(
                normalizedApi,
                normalizedDeviceId,
                _deviceEnumerator);

            bool hasActiveLocalOrStream = _hasMedia && !string.IsNullOrWhiteSpace(_loadedFullPath);
            if (!hasActiveLocalOrStream)
            {
                _mixerSampleRate = targetInfo.SampleRate;
                _activeOutputInfo = targetInfo;
                if (targetInfo.IsFallback && !string.IsNullOrWhiteSpace(targetInfo.FallbackReason))
                    MarshalUiCallback(() => OutputDeviceFallback?.Invoke(this, new OutputDeviceFallbackEventArgs(targetInfo, targetInfo.FallbackReason)));
                return targetInfo;
            }

            // Переключение на лету с сохранением позиции и состояния воспроизведения.
            bool wasPlaying = _outputSession?.Player != null &&
                              _outputSession.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing;
            bool wasLive = _isLiveStream;
            TimeSpan savedPosition = wasLive ? TimeSpan.Zero : Position;
            string savedPath = _loadedFullPath;
            ReplayGainInfo savedReplayGain = _currentReplayGain;

            _mixer?.CancelPreloadedNextDeck();
            _mixer?.CancelOutgoingDeck();
            ReleasePlaybackResources();

            _mixerSampleRate = targetInfo.SampleRate;
            _activeOutputInfo = targetInfo;

            LoadInternal(savedPath, savedReplayGain, suppressMediaOpened: true, preResolvedTarget: targetInfo);

            if (_hasMedia)
            {
                if (!wasLive && savedPosition > TimeSpan.Zero)
                    Position = savedPosition;

                if (wasPlaying)
                {
                    try
                    {
                        EnsureWaveOutInitialized(targetInfo);
                        _equalizer?.SetFadeGainImmediate(1f);
                        _userStopped = false;
                        _outputSession.Player.Play();
                        _timer.Start();
                    }
                    catch (Exception ex)
                    {
                        _timer.Stop();
                        MediaFailed?.Invoke(this, new MediaErrorEventArgs($"Ошибка переключения аудиоустройства: {ex.Message}"));
                    }
                }
            }

            return _activeOutputInfo;
        }

        public void SetCurrentTrackReplayGain(ReplayGainInfo replayGain)
        {
            _currentReplayGain = replayGain ?? ReplayGainInfo.Empty;
            CrossfadeDeck deck;
            bool isLive;
            lock (_streamLock)
            {
                deck = _activeDeck;
                isLive = _isLiveStream;
            }

            if (deck != null)
            {
                deck.ReplayGain = _currentReplayGain;
                deck.ReplayGainProvider.LinearGain = isLive
                    ? 1.0f
                    : _currentReplayGain.ComputeLinearGain(_replayGainMode, preventClipping: true);
            }
        }

        public bool TryPreloadNextTrack(string filePath, ReplayGainInfo replayGain, out string errorMessage)
        {
            errorMessage = null;
            if (_disposed || !_gaplessPlaybackEnabled || !_hasMedia || _isLiveStream || _mixer == null)
            {
                errorMessage = "Предзагрузка для Gapless недоступна.";
                return false;
            }

            if (TrackItem.IsStreamUrl(filePath))
            {
                errorMessage = "Gapless недоступен для интернет-радиопотоков.";
                return false;
            }

            if (!TryResolveAudioPath(filePath, out string fullPath, out errorMessage))
                return false;

            // Если этот же трек уже предзагружен — повторно не открываем.
            CrossfadeDeck existing = _mixer.PreloadedNextDeck;
            if (existing != null && string.Equals(existing.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                existing.ReplayGain = replayGain ?? ReplayGainInfo.Empty;
                existing.ReplayGainProvider.LinearGain = existing.ReplayGain.ComputeLinearGain(_replayGainMode, preventClipping: true);
                return true;
            }

            IAudioStreamReader nextReader = null;
            CrossfadeDeck nextDeck = null;
            try
            {
                ReplayGainInfo rg = replayGain ?? ReplayGainInfo.Empty;
                float linearGain = rg.ComputeLinearGain(_replayGainMode, preventClipping: true);
                nextReader = AudioStreamReaderFactory.Open(fullPath);
                var readerLock = new object();
                ISampleProvider normalized = AudioFormatNormalizer.NormalizeToStereoFloat(nextReader, _mixerSampleRate);
                nextDeck = new CrossfadeDeck(normalized, nextReader, readerLock, fullPath, rg, linearGain);
                _mixer.SetPreloadedNextDeck(nextDeck);
                return true;
            }
            catch (Exception ex)
            {
                nextDeck?.Dispose();
                if (nextDeck == null)
                    nextReader?.Dispose();

                errorMessage = $"Не удалось предзагрузить трек для Gapless: {ex.Message}";
                return false;
            }
        }

        public void ClearPreloadedNextTrack()
        {
            if (_disposed)
                return;

            DualDeckMixerSampleProvider mixer;
            lock (_streamLock)
            {
                mixer = _mixer;
            }

            mixer?.CancelPreloadedNextDeck();
        }

        public bool TryCrossfadeTo(string filePath, int durationMs, out string errorMessage) =>
            TryCrossfadeTo(filePath, durationMs, null, out errorMessage);

        public bool TryCrossfadeTo(string filePath, int durationMs, ReplayGainInfo incomingReplayGain, out string errorMessage)
        {
            errorMessage = null;
            if (_disposed)
            {
                errorMessage = "Аудиодвижок уже освобождён.";
                return false;
            }

            if (_isLiveStream || TrackItem.IsStreamUrl(filePath))
            {
                errorMessage = "Кроссфейд недоступен для интернет-радиопотоков.";
                return false;
            }

            if (!TryResolveAudioPath(filePath, out string fullPath, out errorMessage))
                return false;

            if (!_hasMedia || _mixer == null || _equalizer == null)
            {
                Load(fullPath, incomingReplayGain);
                if (!_hasMedia)
                {
                    errorMessage = "Не удалось загрузить аудиофайл.";
                    return false;
                }

                Play();
                return true;
            }

            IAudioStreamReader nextReader = null;
            CrossfadeDeck nextDeck = null;
            try
            {
                ReplayGainInfo rg = incomingReplayGain ?? ReplayGainInfo.Empty;
                float linearGain = rg.ComputeLinearGain(_replayGainMode, preventClipping: true);
                nextReader = AudioStreamReaderFactory.Open(fullPath);
                var readerLock = new object();
                ISampleProvider normalized = AudioFormatNormalizer.NormalizeToStereoFloat(
                    nextReader,
                    _mixerSampleRate);
                nextDeck = new CrossfadeDeck(normalized, nextReader, readerLock, fullPath, rg, linearGain);
            }
            catch (Exception ex)
            {
                nextDeck?.Dispose();
                if (nextDeck == null)
                    nextReader?.Dispose();

                errorMessage = $"Не удалось открыть аудиофайл для кроссфейда: {ex.Message}";
                return false;
            }

            int maxPresetMs = CrossfadePresets.MaxDurationSeconds * 1000;
            int effectiveMs = Math.Max(0, Math.Min(durationMs, maxPresetMs));
            if (nextReader.TotalTime > TimeSpan.Zero)
            {
                int maxIncomingMs = Math.Max(0, (int)(nextReader.TotalTime.TotalMilliseconds * CrossfadePresets.MaxTrackOverlapFraction));
                effectiveMs = Math.Min(effectiveMs, maxIncomingMs);
            }

            TimeSpan outgoingDuration = Duration;
            if (outgoingDuration > TimeSpan.Zero)
            {
                double remainingMs = Math.Max(0.0, (outgoingDuration - Position).TotalMilliseconds);
                effectiveMs = Math.Min(effectiveMs, (int)Math.Min(remainingMs, int.MaxValue));
            }

            bool transferredToMixer = false;
            try
            {
                EnsureWaveOutInitialized();

                _fadeOperationId++;
                _isFadingOutToPause = false;
                _isFadingOutToStop = false;
                _userStopped = false;

                if (_equalizer.CurrentFadeGain < 0.999f)
                    _equalizer.StartFadeIn(Math.Min(150, Math.Max(1, effectiveMs)));
                else if (_equalizer.IsFading)
                    _equalizer.SetFadeGainImmediate(1.0f);

                _equalizer.ResetEndOfStream();
                _mixer.CrossfadeToDeck(nextDeck, effectiveMs);
                transferredToMixer = true;

                lock (_streamLock)
                {
                    _activeDeck = nextDeck;
                    _audioReader = nextReader;
                    _loadedFullPath = fullPath;
                    _currentReplayGain = nextDeck.ReplayGain;
                    _hasMedia = true;
                }

                if (_outputSession.Player.PlaybackState != NAudio.Wave.PlaybackState.Playing)
                    _outputSession.Player.Play();

                _timer.Start();
            }
            catch (Exception ex)
            {
                if (!transferredToMixer)
                    nextDeck.Dispose();
                else
                    ReleasePlaybackResources();

                errorMessage = $"Ошибка запуска кроссфейда: {ex.Message}";
                return false;
            }

            MediaOpened?.Invoke(this, EventArgs.Empty);
            RaisePositionChanged();
            return true;
        }

        public void Load(string filePath) => Load(filePath, null);

        public void Load(string filePath, ReplayGainInfo replayGain) =>
            LoadInternal(filePath, replayGain, suppressMediaOpened: false, preResolvedTarget: null);

        private void LoadInternal(
            string filePath,
            ReplayGainInfo replayGain,
            bool suppressMediaOpened,
            AudioOutputBackendInfo preResolvedTarget)
        {
            if (_disposed) return;

            if (!TryResolveAudioPath(filePath, out string fullPath, out string errorMessage))
            {
                Unload();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs(errorMessage));
                return;
            }

            bool canDetachTail = !suppressMediaOpened &&
                                 _fadeDurationMs > 0 &&
                                 _outputSession?.Player != null &&
                                 _outputSession.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing &&
                                 !string.Equals(_loadedFullPath, fullPath, StringComparison.OrdinalIgnoreCase);

            if (canDetachTail)
                DetachCurrentStreamForFadeOut(Math.Min(_fadeDurationMs, 350));
            else
                ReleasePlaybackResources();

            int loadGeneration = ++_loadGeneration;
            _activeGeneration = loadGeneration;
            _fadeOperationId++;
            _isFadingOutToPause = false;
            _isFadingOutToStop = false;
            _userStopped = false;

            AudioOutputBackendInfo targetInfo = preResolvedTarget ??
                AudioOutputFactory.ResolveTargetFormat(_outputApi, _outputDeviceId, _deviceEnumerator);
            _mixerSampleRate = targetInfo.SampleRate;
            _activeOutputInfo = targetInfo;

            bool isStream = TrackItem.IsStreamUrl(fullPath);
            ReplayGainInfo effectiveReplayGain = isStream ? ReplayGainInfo.Empty : (replayGain ?? ReplayGainInfo.Empty);
            float linearReplayGain = isStream
                ? 1.0f
                : effectiveReplayGain.ComputeLinearGain(_replayGainMode, preventClipping: true);

            IAudioStreamReader reader = null;
            CrossfadeDeck deck = null;
            try
            {
                if (isStream)
                {
                    var radioReader = new InternetRadioStreamReader(fullPath, _radioHttpHandler);
                    radioReader.MetadataChanged += (s, meta) => MarshalUiCallback(() =>
                    {
                        if (_disposed || _activeGeneration != loadGeneration)
                            return;

                        StreamMetadataChanged?.Invoke(this, meta);
                    });
                    radioReader.StreamFailed += (s, err) => MarshalUiCallback(() =>
                    {
                        if (_disposed || _activeGeneration != loadGeneration)
                            return;

                        _timer.Stop();
                        _hasMedia = false;
                        _isLiveStream = false;
                        MediaFailed?.Invoke(this, new MediaErrorEventArgs(err));
                    });
                    reader = radioReader;
                }
                else
                {
                    reader = AudioStreamReaderFactory.Open(fullPath);
                }

                var readerLock = new object();
                ISampleProvider normalized = AudioFormatNormalizer.NormalizeToStereoFloat(reader, _mixerSampleRate);
                deck = new CrossfadeDeck(normalized, reader, readerLock, fullPath, effectiveReplayGain, linearReplayGain);

                var mixer = new DualDeckMixerSampleProvider(
                    _mixerSampleRate,
                    ScheduleDeckDispose,
                    (finishedDeck, promotedDeck) => HandleGaplessTransition(loadGeneration, finishedDeck, promotedDeck));
                mixer.SetActiveDeck(deck);

                var equalizer = new EqualizerSampleProvider(mixer);
                equalizer.Volume = _volume;
                equalizer.Balance = _balance;
                equalizer.PreampDb = _preampDb;
                equalizer.IsEnabled = _equalizerEnabled;
                equalizer.SetBandGains(_equalizerBandGains);
                equalizer.ResetFilterState();

                var analyzer = new AudioAnalyzerSampleProvider(equalizer);

                lock (_streamLock)
                {
                    _mixer = mixer;
                    _activeDeck = deck;
                    _audioReader = reader;
                    _equalizer = equalizer;
                    _analyzer = analyzer;
                    _loadedFullPath = fullPath;
                    _currentReplayGain = effectiveReplayGain;
                    _isLiveStream = isStream;
                    _hasMedia = true;
                }
            }
            catch (Exception ex)
            {
                deck?.Dispose();
                if (deck == null)
                    reader?.Dispose();

                ReleasePlaybackResources();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs($"Не удалось открыть аудиофайл: {ex.Message}"));
                return;
            }

            if (!suppressMediaOpened)
                MediaOpened?.Invoke(this, EventArgs.Empty);

            RaisePositionChanged();
        }

        public void Play()
        {
            if (_disposed || !_hasMedia || _audioReader == null || _equalizer == null)
                return;

            try
            {
                EnsureWaveOutInitialized();

                if (_equalizer.EndOfStreamReached)
                {
                    CrossfadeDeck deck;
                    IAudioStreamReader reader;
                    DualDeckMixerSampleProvider mixer;
                    lock (_streamLock)
                    {
                        deck = _activeDeck;
                        reader = _audioReader;
                        mixer = _mixer;
                    }

                    if (deck != null && reader != null)
                    {
                        lock (deck.ReaderLock)
                        {
                            if (!deck.IsDisposed)
                            {
                                reader.CurrentTime = TimeSpan.Zero;
                                deck.Envelope.ResetForReplay();
                            }
                        }
                    }

                    mixer?.ReattachActiveDeckIfNeeded();
                    _equalizer.ResetFilterState();
                    _equalizer.ResetEndOfStream();
                }

                _fadeOperationId++;
                bool wasAlreadyPlaying = _outputSession.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing;
                _isFadingOutToPause = false;
                _isFadingOutToStop = false;

                if (_fadeDurationMs > 0)
                {
                    if (!wasAlreadyPlaying)
                        _equalizer.SetFadeGainImmediate(0f);

                    _equalizer.StartFadeIn(_fadeDurationMs);
                }
                else
                {
                    _equalizer.SetFadeGainImmediate(1f);
                }

                _userStopped = false;
                _outputSession.Player.Play();
                _timer.Start();
            }
            catch (Exception ex)
            {
                _timer.Stop();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs($"Ошибка воспроизведения аудио: {ex.Message}"));
            }
        }

        public void Pause()
        {
            if (_disposed || !_hasMedia)
                return;

            _fadeOperationId++;
            int opId = _fadeOperationId;
            int generation = _activeGeneration;

            if (_fadeDurationMs > 0 &&
                !_isFadingOutToPause &&
                _outputSession?.Player != null &&
                _outputSession.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing &&
                _equalizer != null)
            {
                _isFadingOutToPause = true;
                _isFadingOutToStop = false;
                _equalizer.StartFadeOut(_fadeDurationMs, () => CompleteDeferredPause(opId, generation));
                return;
            }

            _isFadingOutToPause = false;
            _isFadingOutToStop = false;
            _equalizer?.CancelFade();
            _timer.Stop();
            _outputSession?.Player.Pause();
            RaisePositionChanged();
        }

        public void Stop()
        {
            if (_disposed) return;

            _fadeOperationId++;
            int opId = _fadeOperationId;
            int generation = _activeGeneration;

            if (!_hasMedia)
            {
                _timer.Stop();
                return;
            }

            if (_fadeDurationMs > 0 &&
                !_isFadingOutToStop &&
                _outputSession?.Player != null &&
                _outputSession.Player.PlaybackState == NAudio.Wave.PlaybackState.Playing &&
                _equalizer != null)
            {
                _isFadingOutToStop = true;
                _isFadingOutToPause = false;
                _equalizer.StartFadeOut(_fadeDurationMs, () => CompleteDeferredStop(opId, generation));
                return;
            }

            CompleteStopImmediate();
        }

        public void Unload()
        {
            if (_disposed) return;

            _loadGeneration++;
            ReleasePlaybackResources();
            RaisePositionChanged();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _loadGeneration++;

            _timer.Stop();
            _timer.Tick -= OnTimerTick;

            ReleasePlaybackResources();
        }

        private void EnsureWaveOutInitialized(AudioOutputBackendInfo preResolvedTarget = null)
        {
            if (_outputSession != null)
                return;

            int generation = _activeGeneration;
            ISampleProvider root = (ISampleProvider)_analyzer ?? _equalizer;
            AudioOutputBackendInfo targetInfo = preResolvedTarget ?? _activeOutputInfo;
            AudioOutputSession session = AudioOutputFactory.CreateAndInitOutput(
                _outputApi,
                _outputDeviceId,
                root,
                targetInfo,
                _deviceEnumerator);

            EventHandler<StoppedEventArgs> handler = (s, e) => OnPlaybackStopped(generation, e);
            session.Player.PlaybackStopped += handler;

            _playbackStoppedHandler = handler;
            _outputSession = session;
            _activeOutputInfo = session.Info;

            if (session.Info.IsFallback && !string.IsNullOrWhiteSpace(session.Info.FallbackReason))
                MarshalUiCallback(() => OutputDeviceFallback?.Invoke(this, new OutputDeviceFallbackEventArgs(session.Info, session.Info.FallbackReason)));
        }

        private void ApplyReplayGainToAllDecks()
        {
            CrossfadeDeck active;
            CrossfadeDeck preloaded;
            bool isLive;
            lock (_streamLock)
            {
                active = _activeDeck;
                preloaded = _mixer?.PreloadedNextDeck;
                isLive = _isLiveStream;
            }

            if (active != null)
            {
                active.ReplayGainProvider.LinearGain = isLive
                    ? 1.0f
                    : active.ReplayGain.ComputeLinearGain(_replayGainMode, preventClipping: true);
            }

            if (preloaded != null)
            {
                preloaded.ReplayGainProvider.LinearGain = preloaded.ReplayGain.ComputeLinearGain(_replayGainMode, preventClipping: true);
            }
        }

        private void HandleGaplessTransition(int generation, CrossfadeDeck finishedDeck, CrossfadeDeck promotedDeck)
        {
            if (promotedDeck == null)
                return;

            IAudioStreamReader promotedReader = promotedDeck.OwnedReaderAsStream();
            string previousPath = finishedDeck?.FullPath ?? string.Empty;
            string nextPath = promotedDeck.FullPath ?? string.Empty;

            lock (_streamLock)
            {
                if (_disposed || _activeGeneration != generation)
                    return;

                _activeDeck = promotedDeck;
                if (promotedReader != null)
                    _audioReader = promotedReader;
                _loadedFullPath = nextPath;
                _currentReplayGain = promotedDeck.ReplayGain;
                _hasMedia = true;
            }

            MarshalUiCallback(() =>
            {
                if (_disposed || _activeGeneration != generation)
                    return;

                GaplessTransitioned?.Invoke(this, new GaplessTransitionEventArgs(previousPath, nextPath));
                MediaOpened?.Invoke(this, EventArgs.Empty);
                RaisePositionChanged();
            });
        }

        private void OnPlaybackStopped(int generation, StoppedEventArgs e)
        {
            void Handle()
            {
                if (_disposed || !_hasMedia || _activeGeneration != generation)
                    return;

                if (e.Exception != null)
                {
                    _timer.Stop();
                    _hasMedia = false;
                    MediaFailed?.Invoke(this, new MediaErrorEventArgs(e.Exception.Message));
                    return;
                }

                if (!_userStopped && !_isFadingOutToPause && !_isFadingOutToStop &&
                    !_isLiveStream &&
                    _equalizer != null && _equalizer.EndOfStreamReached)
                {
                    _timer.Stop();
                    MediaEnded?.Invoke(this, EventArgs.Empty);
                }
            }

            MarshalUiCallback(Handle);
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_disposed || !_hasMedia)
                return;

            RaisePositionChanged();
        }

        private void ReleasePlaybackResources()
        {
            DisposeActiveFadeTail();

            _timer.Stop();
            _hasMedia = false;
            _isLiveStream = false;
            _userStopped = true;
            _isFadingOutToPause = false;
            _isFadingOutToStop = false;
            _fadeOperationId++;
            _loadedFullPath = null;

            AudioOutputSession outputSession = _outputSession;
            EventHandler<StoppedEventArgs> handler = _playbackStoppedHandler;
            _outputSession = null;
            _playbackStoppedHandler = null;

            if (outputSession != null)
            {
                if (handler != null)
                    outputSession.Player.PlaybackStopped -= handler;

                outputSession.Dispose();
            }

            DualDeckMixerSampleProvider mixer;
            AudioAnalyzerSampleProvider analyzer;
            EqualizerSampleProvider equalizer;
            lock (_streamLock)
            {
                mixer = _mixer;
                analyzer = _analyzer;
                equalizer = _equalizer;
                _mixer = null;
                _activeDeck = null;
                _audioReader = null;
                _equalizer = null;
                _analyzer = null;
            }

            equalizer?.CancelFade();
            analyzer?.Reset();
            mixer?.ClearAllDecks();
            FlushPendingDisposeDecks();
        }

        private void CompleteDeferredPause(int operationId, int generation)
        {
            void Finish()
            {
                if (_disposed || !_hasMedia || _activeGeneration != generation || _fadeOperationId != operationId)
                    return;

                _isFadingOutToPause = false;
                _timer.Stop();
                _outputSession?.Player.Pause();
                RaisePositionChanged();
            }

            MarshalUiCallback(Finish);
        }

        private void CompleteDeferredStop(int operationId, int generation)
        {
            void Finish()
            {
                if (_disposed || !_hasMedia || _activeGeneration != generation || _fadeOperationId != operationId)
                    return;

                CompleteStopImmediate();
            }

            MarshalUiCallback(Finish);
        }

        private void CompleteStopImmediate()
        {
            _isFadingOutToPause = false;
            _isFadingOutToStop = false;
            _timer.Stop();
            if (!_hasMedia)
                return;

            _userStopped = true;
            _outputSession?.Player.Stop();

            DualDeckMixerSampleProvider mixer;
            CrossfadeDeck deck;
            IAudioStreamReader reader;
            lock (_streamLock)
            {
                mixer = _mixer;
                deck = _activeDeck;
                reader = _audioReader;
            }

            mixer?.CancelPreloadedNextDeck();
            mixer?.CancelOutgoingDeck();

            if (deck != null && reader != null)
            {
                lock (deck.ReaderLock)
                {
                    if (!deck.IsDisposed)
                    {
                        reader.CurrentTime = TimeSpan.Zero;
                        deck.Envelope.ResetForReplay();
                    }
                }
            }

            mixer?.ReattachActiveDeckIfNeeded();
            _equalizer?.CancelFade(1f);
            _equalizer?.ResetFilterState();
            _equalizer?.ResetEndOfStream();
            _analyzer?.Reset();

            RaisePositionChanged();
        }

        private void DetachCurrentStreamForFadeOut(int fadeOutMs)
        {
            DisposeActiveFadeTail();

            _timer.Stop();
            _hasMedia = false;
            _isLiveStream = false;
            _userStopped = true;
            _isFadingOutToPause = false;
            _isFadingOutToStop = false;
            _loadedFullPath = null;

            AudioOutputSession outputSession = _outputSession;
            EventHandler<StoppedEventArgs> handler = _playbackStoppedHandler;
            _outputSession = null;
            _playbackStoppedHandler = null;

            if (outputSession != null && handler != null)
                outputSession.Player.PlaybackStopped -= handler;

            DualDeckMixerSampleProvider mixer;
            EqualizerSampleProvider equalizer;
            AudioAnalyzerSampleProvider analyzer;
            lock (_streamLock)
            {
                mixer = _mixer;
                equalizer = _equalizer;
                analyzer = _analyzer;
                _mixer = null;
                _activeDeck = null;
                _audioReader = null;
                _equalizer = null;
                _analyzer = null;
            }

            analyzer?.Reset();

            if (outputSession == null || mixer == null || equalizer == null)
            {
                outputSession?.Dispose();
                mixer?.ClearAllDecks();
                return;
            }

            var tail = new DetachedFadeOutTail(outputSession, mixer, equalizer, DisposeFadeTailIfCurrent);
            lock (_tailLock)
            {
                _activeFadeTail = tail;
            }

            equalizer.StartFadeOut(fadeOutMs, () => DisposeFadeTailIfCurrent(tail));
        }

        private void DisposeActiveFadeTail()
        {
            DetachedFadeOutTail tail;
            lock (_tailLock)
            {
                tail = _activeFadeTail;
                _activeFadeTail = null;
            }

            tail?.Dispose();
        }

        private void DisposeFadeTailIfCurrent(DetachedFadeOutTail tail)
        {
            void Cleanup()
            {
                lock (_tailLock)
                {
                    if (ReferenceEquals(_activeFadeTail, tail))
                        _activeFadeTail = null;
                }

                tail?.Dispose();
            }

            MarshalOffAudioThread(Cleanup);
        }

        private void ScheduleDeckDispose(CrossfadeDeck deck)
        {
            if (deck == null)
                return;

            lock (_pendingDisposeLock)
            {
                _pendingDisposeDecks.Add(deck);
            }

            MarshalOffAudioThread(() => DisposePendingDeck(deck));
        }

        private void DisposePendingDeck(CrossfadeDeck deck)
        {
            if (deck == null)
                return;

            bool removed;
            lock (_pendingDisposeLock)
            {
                removed = _pendingDisposeDecks.Remove(deck);
            }

            if (removed)
                deck.Dispose();
        }

        private void FlushPendingDisposeDecks()
        {
            CrossfadeDeck[] pending;
            lock (_pendingDisposeLock)
            {
                if (_pendingDisposeDecks.Count == 0)
                    return;

                pending = _pendingDisposeDecks.ToArray();
                _pendingDisposeDecks.Clear();
            }

            foreach (CrossfadeDeck deck in pending)
                deck?.Dispose();
        }

        private void MarshalUiCallback(Action action)
        {
            if (_dispatcher != null && !_dispatcher.CheckAccess())
            {
                if (_dispatcher.HasShutdownStarted)
                    return;

                _dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }

        private void MarshalOffAudioThread(Action action)
        {
            if (_dispatcher != null && !_dispatcher.CheckAccess())
            {
                if (!_dispatcher.HasShutdownStarted)
                {
                    _dispatcher.BeginInvoke(action);
                }
                else
                {
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            action();
                        }
                        catch
                        {
                        }
                    });
                }
            }
            else
            {
                action();
            }
        }

        private sealed class DetachedFadeOutTail : IDisposable
        {
            private readonly AudioOutputSession _outputSession;
            private readonly DualDeckMixerSampleProvider _mixer;
            private readonly EqualizerSampleProvider _equalizer;
            private readonly EventHandler<StoppedEventArgs> _playbackStoppedHandler;
            private int _disposed;

            public DetachedFadeOutTail(
                AudioOutputSession outputSession,
                DualDeckMixerSampleProvider mixer,
                EqualizerSampleProvider equalizer,
                Action<DetachedFadeOutTail> onPlaybackStopped)
            {
                _outputSession = outputSession;
                _mixer = mixer;
                _equalizer = equalizer;

                if (onPlaybackStopped != null)
                {
                    _playbackStoppedHandler = (s, e) => onPlaybackStopped(this);
                    _outputSession.Player.PlaybackStopped += _playbackStoppedHandler;
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                if (_playbackStoppedHandler != null)
                    _outputSession.Player.PlaybackStopped -= _playbackStoppedHandler;

                _equalizer.CancelFade();
                _outputSession.Dispose();
                _mixer.ClearAllDecks();
            }
        }

        private void RaisePositionChanged()
        {
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
        }

        private static bool TryResolveAudioPath(string filePath, out string fullPath, out string errorMessage)
        {
            fullPath = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(filePath))
            {
                errorMessage = "Путь к аудиофайлу не указан.";
                return false;
            }

            if (TrackItem.IsStreamUrl(filePath))
            {
                fullPath = filePath.Trim();
                return true;
            }

            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                errorMessage = $"Некорректный путь к аудиофайлу: \"{filePath}\".";
                return false;
            }

            if (!File.Exists(fullPath))
            {
                errorMessage = $"Аудиофайл не найден: \"{filePath}\".";
                return false;
            }

            return true;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
