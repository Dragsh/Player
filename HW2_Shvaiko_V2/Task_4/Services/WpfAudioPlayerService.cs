using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Реализация аудиодвижка поверх WPF MediaPlayer и DispatcherTimer.
    /// </summary>
    public sealed class WpfAudioPlayerService : IAudioPlayerService
    {
        private readonly MediaPlayer _player;
        private readonly DispatcherTimer _timer;
        private bool _hasMedia;
        private bool _isOpening;
        private bool _disposed;
        private int _loadGeneration;
        private int _activeGeneration;
        private double _volume = 50;
        private double _balance;
        private bool _equalizerEnabled = true;
        private int _fadeDurationMs = AudioFadePresets.DefaultDurationMs;
        private readonly double[] _equalizerBandGains = EqualizerBands.CreateFlatGains();

        public event EventHandler MediaOpened;
        public event EventHandler MediaEnded;
        public event EventHandler<MediaErrorEventArgs> MediaFailed;
        public event EventHandler<PlaybackPositionEventArgs> PositionChanged;
#pragma warning disable CS0067
        public event EventHandler<StreamMetadataEventArgs> StreamMetadataChanged;
        public event EventHandler<GaplessTransitionEventArgs> GaplessTransitioned;
        public event EventHandler<OutputDeviceFallbackEventArgs> OutputDeviceFallback;
#pragma warning restore CS0067

        public double Volume
        {
            get => _volume;
            set
            {
                _volume = Clamp(value, 0, 100);
                if (!_disposed)
                    _player.Volume = _volume / 100.0;
            }
        }

        public double Balance
        {
            get => _balance;
            set
            {
                _balance = Clamp(value, -100, 100);
                if (!_disposed)
                    _player.Balance = _balance / 100.0;
            }
        }

        public bool EqualizerEnabled
        {
            get => _equalizerEnabled;
            set => _equalizerEnabled = value;
        }

        public int FadeDurationMs
        {
            get => _fadeDurationMs;
            set => _fadeDurationMs = AudioFadePresets.NormalizeDurationMs(value);
        }

        public bool SupportsCrossfade => false;
        public bool SupportsGapless => false;
        public bool SupportsOutputSelection => false;
        public AudioOutputApi OutputApi => AudioOutputApi.WaveOut;
        public string OutputDeviceId => string.Empty;
        public AudioOutputBackendInfo ActiveOutputInfo { get; } = AudioOutputBackendInfo.CreateDefault();
        public bool GaplessPlaybackEnabled { get; set; }
        public ReplayGainMode ReplayGainMode { get; set; } = ReplayGainMode.Off;
        public double PreampDb { get; set; }

        public IReadOnlyList<double> EqualizerBandGains => Array.AsReadOnly((double[])_equalizerBandGains.Clone());

        public void FadeOut(int durationMs)
        {
        }

        public void CancelFadeOut(int restoreDurationMs = 150)
        {
        }

        public void ReleaseInactiveFileLocks()
        {
        }

        public void SetEqualizerBandGain(int bandIndex, double gainDb)
        {
            if (bandIndex < 0 || bandIndex >= _equalizerBandGains.Length)
                throw new ArgumentOutOfRangeException(nameof(bandIndex));

            _equalizerBandGains[bandIndex] = EqualizerBands.ClampGain(gainDb);
        }

        public void SetEqualizerBandGains(IReadOnlyList<double> gainsDb)
        {
            double[] normalized = EqualizerBands.NormalizeGains(gainsDb);
            Array.Copy(normalized, _equalizerBandGains, _equalizerBandGains.Length);
        }

        public AudioSpectrumSnapshot GetSpectrumSnapshot() => AudioSpectrumSnapshot.Empty;

        public TimeSpan Position
        {
            get => !_disposed && _hasMedia ? _player.Position : TimeSpan.Zero;
            set
            {
                if (_disposed || !_hasMedia) return;

                TimeSpan clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                TimeSpan duration = Duration;
                if (duration > TimeSpan.Zero && clamped > duration)
                    clamped = duration;

                _player.Position = clamped;
                if (!_isOpening)
                    RaisePositionChanged();
            }
        }

        public TimeSpan Duration =>
            !_disposed && _hasMedia && _player.NaturalDuration.HasTimeSpan
                ? _player.NaturalDuration.TimeSpan
                : TimeSpan.Zero;

        public bool HasMedia => !_disposed && _hasMedia;

        public bool IsLiveStream => false;

        public WpfAudioPlayerService()
        {
            _player = new MediaPlayer();
            ApplyAudioSettings();

            _player.MediaOpened += OnPlayerMediaOpened;
            _player.MediaEnded += OnPlayerMediaEnded;
            _player.MediaFailed += OnPlayerMediaFailed;

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _timer.Tick += OnTimerTick;
        }

        public AudioOutputBackendInfo ApplyOutputSettings(AudioOutputApi api, string deviceId) => ActiveOutputInfo;

        public void SetCurrentTrackReplayGain(ReplayGainInfo replayGain)
        {
        }

        public bool TryPreloadNextTrack(string filePath, ReplayGainInfo replayGain, out string errorMessage)
        {
            errorMessage = "Gapless Playback не поддерживается резервным движком WPF MediaPlayer.";
            return false;
        }

        public void ClearPreloadedNextTrack()
        {
        }

        public bool TryCrossfadeTo(string filePath, int durationMs, out string errorMessage) =>
            TryCrossfadeTo(filePath, durationMs, null, out errorMessage);

        public bool TryCrossfadeTo(string filePath, int durationMs, ReplayGainInfo incomingReplayGain, out string errorMessage)
        {
            errorMessage = "Кроссфейд не поддерживается резервным движком WPF MediaPlayer.";
            return false;
        }

        public void Load(string filePath, ReplayGainInfo replayGain) => Load(filePath);

        public void Load(string filePath)
        {
            if (_disposed) return;

            if (!TryResolveAudioUri(filePath, out Uri mediaUri, out string errorMessage))
            {
                Unload();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs(errorMessage));
                return;
            }

            _timer.Stop();
            _player.Stop();

            _activeGeneration = ++_loadGeneration;
            _hasMedia = true;
            _isOpening = true;

            ApplyAudioSettings();
            _player.Open(mediaUri);
        }

        public void Play()
        {
            if (_disposed || !_hasMedia) return;
            ApplyAudioSettings();
            _player.Play();
            _timer.Start();
        }

        public void Pause()
        {
            if (_disposed || !_hasMedia) return;
            _player.Pause();
            _timer.Stop();
            if (!_isOpening)
                RaisePositionChanged();
        }

        public void Stop()
        {
            if (_disposed) return;
            _timer.Stop();
            if (!_hasMedia) return;
            _player.Stop();
            _player.Position = TimeSpan.Zero;
            if (!_isOpening)
                RaisePositionChanged();
        }

        public void Unload()
        {
            if (_disposed) return;
            _loadGeneration++;
            _timer.Stop();
            _isOpening = false;
            _hasMedia = false;
            _player.Stop();
            _player.Close();
            RaisePositionChanged();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _hasMedia = false;
            _isOpening = false;

            _timer.Stop();
            _timer.Tick -= OnTimerTick;

            _player.MediaOpened -= OnPlayerMediaOpened;
            _player.MediaEnded -= OnPlayerMediaEnded;
            _player.MediaFailed -= OnPlayerMediaFailed;
            _player.Stop();
            _player.Close();
        }

        private void OnPlayerMediaOpened(object sender, EventArgs e)
        {
            if (_disposed || !_hasMedia || _activeGeneration != _loadGeneration)
                return;

            _isOpening = false;
            ApplyAudioSettings();
            MediaOpened?.Invoke(this, EventArgs.Empty);
            RaisePositionChanged();
        }

        private void OnPlayerMediaEnded(object sender, EventArgs e)
        {
            if (_disposed || !_hasMedia || _activeGeneration != _loadGeneration)
                return;

            _timer.Stop();
            MediaEnded?.Invoke(this, EventArgs.Empty);
        }

        private void OnPlayerMediaFailed(object sender, ExceptionEventArgs e)
        {
            if (_disposed || _activeGeneration != _loadGeneration)
                return;

            _timer.Stop();
            _isOpening = false;
            _hasMedia = false;
            string message = e.ErrorException != null ? e.ErrorException.Message : "Ошибка воспроизведения файла.";
            MediaFailed?.Invoke(this, new MediaErrorEventArgs(message));
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_disposed || !_hasMedia || _isOpening)
                return;

            RaisePositionChanged();
        }

        private void ApplyAudioSettings()
        {
            _player.Volume = _volume / 100.0;
            _player.Balance = _balance / 100.0;
        }

        private void RaisePositionChanged()
        {
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
        }

        private static bool TryResolveAudioUri(string filePath, out Uri mediaUri, out string errorMessage)
        {
            mediaUri = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(filePath))
            {
                errorMessage = "Путь к аудиофайлу не указан.";
                return false;
            }

            string fullPath;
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

            if (!Uri.TryCreate(fullPath, UriKind.Absolute, out mediaUri))
            {
                errorMessage = $"Не удалось сформировать путь для воспроизведения: \"{filePath}\".";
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
