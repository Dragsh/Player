using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Threading;
using NAudio.Wave;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Реализация аудиодвижка на базе NAudio (AudioFileReader + EqualizerSampleProvider + WaveOutEvent)
    /// с реальной многополосной фильтрацией частот в реальном времени.
    /// </summary>
    public sealed class NAudioPlayerService : IAudioPlayerService
    {
        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _timer;
        private readonly object _streamLock = new object();
        private readonly double[] _equalizerBandGains = EqualizerBands.CreateFlatGains();

        private AudioFileReader _audioReader;
        private EqualizerSampleProvider _equalizer;
        private AudioAnalyzerSampleProvider _analyzer;
        private WaveOutEvent _waveOut;
        private EventHandler<StoppedEventArgs> _playbackStoppedHandler;

        private bool _hasMedia;
        private bool _userStopped;
        private bool _disposed;
        private int _loadGeneration;
        private int _activeGeneration;
        private double _volume = 50;
        private double _balance;
        private bool _equalizerEnabled = true;

        public event EventHandler MediaOpened;
        public event EventHandler MediaEnded;
        public event EventHandler<MediaErrorEventArgs> MediaFailed;
        public event EventHandler<PlaybackPositionEventArgs> PositionChanged;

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

        public IReadOnlyList<double> EqualizerBandGains =>
            Array.AsReadOnly((double[])_equalizerBandGains.Clone());

        public TimeSpan Position
        {
            get
            {
                if (_disposed || !_hasMedia || _audioReader == null)
                    return TimeSpan.Zero;

                lock (_streamLock)
                {
                    return _audioReader != null ? _audioReader.CurrentTime : TimeSpan.Zero;
                }
            }
            set
            {
                if (_disposed || !_hasMedia || _audioReader == null)
                    return;

                TimeSpan clamped = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                TimeSpan duration = Duration;
                if (duration > TimeSpan.Zero && clamped > duration)
                    clamped = duration;

                lock (_streamLock)
                {
                    if (_audioReader == null)
                        return;

                    _audioReader.CurrentTime = clamped;
                    _equalizer?.ResetFilterState();
                    _equalizer?.ResetEndOfStream();
                    _analyzer?.Reset();
                }

                RaisePositionChanged();
            }
        }

        public TimeSpan Duration =>
            !_disposed && _hasMedia && _audioReader != null
                ? _audioReader.TotalTime
                : TimeSpan.Zero;

        public bool HasMedia => !_disposed && _hasMedia;

        public NAudioPlayerService(Dispatcher dispatcher = null)
        {
            _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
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

        public void Load(string filePath)
        {
            if (_disposed) return;

            if (!TryResolveAudioPath(filePath, out string fullPath, out string errorMessage))
            {
                Unload();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs(errorMessage));
                return;
            }

            ReleasePlaybackResources();

            _activeGeneration = ++_loadGeneration;
            _userStopped = false;

            try
            {
                var reader = new AudioFileReader(fullPath);
                var equalizer = new EqualizerSampleProvider(reader, _streamLock);
                equalizer.Volume = _volume;
                equalizer.Balance = _balance;
                equalizer.IsEnabled = _equalizerEnabled;
                equalizer.SetBandGains(_equalizerBandGains);
                equalizer.ResetFilterState();

                var analyzer = new AudioAnalyzerSampleProvider(equalizer);

                _audioReader = reader;
                _equalizer = equalizer;
                _analyzer = analyzer;
                _hasMedia = true;
            }
            catch (Exception ex)
            {
                ReleasePlaybackResources();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs($"Не удалось открыть аудиофайл: {ex.Message}"));
                return;
            }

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
                    lock (_streamLock)
                    {
                        _audioReader.CurrentTime = TimeSpan.Zero;
                        _equalizer.ResetFilterState();
                        _equalizer.ResetEndOfStream();
                    }
                }

                _userStopped = false;
                _waveOut.Play();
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

            _timer.Stop();
            _waveOut?.Pause();
            RaisePositionChanged();
        }

        public void Stop()
        {
            if (_disposed) return;

            _timer.Stop();
            if (!_hasMedia) return;

            _userStopped = true;
            _waveOut?.Stop();

            lock (_streamLock)
            {
                if (_audioReader != null)
                    _audioReader.CurrentTime = TimeSpan.Zero;

                _equalizer?.ResetFilterState();
                _equalizer?.ResetEndOfStream();
                _analyzer?.Reset();
            }

            RaisePositionChanged();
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

        private void EnsureWaveOutInitialized()
        {
            if (_waveOut != null)
                return;

            int generation = _activeGeneration;
            var waveOut = new WaveOutEvent { DesiredLatency = 100 };
            EventHandler<StoppedEventArgs> handler = (s, e) => OnPlaybackStopped(generation, e);
            waveOut.PlaybackStopped += handler;

            try
            {
                waveOut.Init((ISampleProvider)_analyzer ?? _equalizer);
            }
            catch
            {
                waveOut.PlaybackStopped -= handler;
                waveOut.Dispose();
                throw;
            }

            _playbackStoppedHandler = handler;
            _waveOut = waveOut;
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

                if (!_userStopped && _equalizer != null && _equalizer.EndOfStreamReached)
                {
                    _timer.Stop();
                    MediaEnded?.Invoke(this, EventArgs.Empty);
                }
            }

            if (_dispatcher != null && !_dispatcher.HasShutdownStarted && !_dispatcher.CheckAccess())
            {
                _dispatcher.BeginInvoke((Action)Handle);
            }
            else
            {
                Handle();
            }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_disposed || !_hasMedia)
                return;

            RaisePositionChanged();
        }

        private void ReleasePlaybackResources()
        {
            _timer.Stop();
            _hasMedia = false;
            _userStopped = true;

            WaveOutEvent waveOut = _waveOut;
            EventHandler<StoppedEventArgs> handler = _playbackStoppedHandler;
            _waveOut = null;
            _playbackStoppedHandler = null;

            if (waveOut != null)
            {
                if (handler != null)
                    waveOut.PlaybackStopped -= handler;

                try
                {
                    waveOut.Stop();
                }
                catch
                {
                }

                waveOut.Dispose();
            }

            AudioFileReader reader;
            AudioAnalyzerSampleProvider analyzer;
            lock (_streamLock)
            {
                reader = _audioReader;
                analyzer = _analyzer;
                _audioReader = null;
                _equalizer = null;
                _analyzer = null;
            }

            analyzer?.Reset();
            reader?.Dispose();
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
