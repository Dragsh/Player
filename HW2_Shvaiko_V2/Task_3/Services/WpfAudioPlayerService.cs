using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;

namespace Task_2.Services
{
    /// <summary>
    /// Реализация аудиодвижка поверх WPF MediaPlayer и DispatcherTimer.
    /// </summary>
    public sealed class WpfAudioPlayerService : IAudioPlayerService
    {
        private readonly MediaPlayer _player;
        private readonly DispatcherTimer _timer;
        private bool _hasMedia;
        private bool _disposed;
        private double _volume = 50;
        private double _balance;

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
                _player.Volume = _volume / 100.0;
            }
        }

        public double Balance
        {
            get => _balance;
            set
            {
                _balance = Clamp(value, -100, 100);
                _player.Balance = _balance / 100.0;
            }
        }

        public TimeSpan Position
        {
            get => _hasMedia ? _player.Position : TimeSpan.Zero;
            set
            {
                if (!_hasMedia) return;
                _player.Position = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                RaisePositionChanged();
            }
        }

        public TimeSpan Duration =>
            _hasMedia && _player.NaturalDuration.HasTimeSpan
                ? _player.NaturalDuration.TimeSpan
                : TimeSpan.Zero;

        public bool HasMedia => _hasMedia;

        public WpfAudioPlayerService()
        {
            _player = new MediaPlayer
            {
                Volume = _volume / 100.0,
                Balance = _balance / 100.0
            };

            _player.MediaOpened += OnPlayerMediaOpened;
            _player.MediaEnded += OnPlayerMediaEnded;
            _player.MediaFailed += OnPlayerMediaFailed;

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _timer.Tick += OnTimerTick;
        }

        public void Load(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                Unload();
                MediaFailed?.Invoke(this, new MediaErrorEventArgs($"Аудиофайл не найден: \"{filePath}\"."));
                return;
            }

            _timer.Stop();
            _player.Stop();
            _hasMedia = true;
            _player.Open(new Uri(filePath, UriKind.Absolute));
            RaisePositionChanged();
        }

        public void Play()
        {
            if (!_hasMedia) return;
            _player.Play();
            _timer.Start();
        }

        public void Pause()
        {
            if (!_hasMedia) return;
            _player.Pause();
            _timer.Stop();
            RaisePositionChanged();
        }

        public void Stop()
        {
            _timer.Stop();
            if (!_hasMedia) return;
            _player.Stop();
            _player.Position = TimeSpan.Zero;
            RaisePositionChanged();
        }

        public void Unload()
        {
            _timer.Stop();
            _hasMedia = false;
            _player.Stop();
            _player.Close();
            RaisePositionChanged();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _timer.Stop();
            _timer.Tick -= OnTimerTick;

            _player.MediaOpened -= OnPlayerMediaOpened;
            _player.MediaEnded -= OnPlayerMediaEnded;
            _player.MediaFailed -= OnPlayerMediaFailed;
            _player.Close();
        }

        private void OnPlayerMediaOpened(object sender, EventArgs e)
        {
            MediaOpened?.Invoke(this, EventArgs.Empty);
            RaisePositionChanged();
        }

        private void OnPlayerMediaEnded(object sender, EventArgs e)
        {
            _timer.Stop();
            MediaEnded?.Invoke(this, EventArgs.Empty);
        }

        private void OnPlayerMediaFailed(object sender, ExceptionEventArgs e)
        {
            _timer.Stop();
            _hasMedia = false;
            string message = e.ErrorException != null ? e.ErrorException.Message : "Ошибка воспроизведения файла.";
            MediaFailed?.Invoke(this, new MediaErrorEventArgs(message));
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            RaisePositionChanged();
        }

        private void RaisePositionChanged()
        {
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
