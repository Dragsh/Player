using System;
using System.Xml.Serialization;

namespace Task_4.Models
{
    /// <summary>
    /// Сериализуемая модель сохранённой сессии воспроизведения (активный трек, позиция, громкость, баланс и режимы).
    /// </summary>
    [Serializable]
    [XmlRoot("SessionState")]
    public sealed class SessionState
    {
        public const double DefaultVolume = 50.0;
        public const double DefaultBalance = 0.0;
        public const int NoTrackIndex = -1;

        private bool _hasExplicitRepeatMode;
        private RepeatMode _repeatMode = RepeatMode.Off;
        private bool _isRepeat;
        private bool _hasExplicitWindowMode;
        private WindowViewMode _windowMode = WindowViewMode.Normal;
        private bool _isCompactMode;

        public string TrackPath { get; set; } = string.Empty;

        public string PlayingTabId { get; set; } = string.Empty;

        public int TrackIndex { get; set; } = NoTrackIndex;

        public double PositionSeconds { get; set; }

        public bool RestorePaused { get; set; }

        public double Volume { get; set; } = DefaultVolume;

        public bool IsMuted { get; set; }

        public double Balance { get; set; } = DefaultBalance;

        public bool IsShuffle { get; set; }

        /// <summary>
        /// Совместимость со старым форматом sessionState.xml (до появления RepeatMode).
        /// При чтении legacy-файла без элемента RepeatMode значение true преобразуется в RepeatMode.All.
        /// </summary>
        public bool IsRepeat
        {
            get => _hasExplicitRepeatMode ? _repeatMode != RepeatMode.Off : _isRepeat;
            set
            {
                _isRepeat = value;
                if (!_hasExplicitRepeatMode)
                    _repeatMode = value ? RepeatMode.All : RepeatMode.Off;
            }
        }

        public RepeatMode RepeatMode
        {
            get => _repeatMode;
            set
            {
                _repeatMode = Enum.IsDefined(typeof(RepeatMode), value) ? value : RepeatMode.Off;
                _hasExplicitRepeatMode = true;
                _isRepeat = _repeatMode != RepeatMode.Off;
            }
        }

        public WindowBounds WindowBounds { get; set; }

        public AppTheme Theme { get; set; } = AppTheme.Light;

        public bool DynamicAccentEnabled { get; set; }

        /// <summary>
        /// Совместимость со старым форматом sessionState.xml (до появления WindowViewMode).
        /// При чтении legacy-файла без элемента WindowMode значение true преобразуется в WindowViewMode.Shade.
        /// </summary>
        public bool IsCompactMode
        {
            get => _hasExplicitWindowMode ? _windowMode != WindowViewMode.Normal : _isCompactMode;
            set
            {
                _isCompactMode = value;
                if (!_hasExplicitWindowMode)
                    _windowMode = value ? WindowViewMode.Shade : WindowViewMode.Normal;
            }
        }

        public WindowViewMode WindowMode
        {
            get => _windowMode;
            set
            {
                _windowMode = Enum.IsDefined(typeof(WindowViewMode), value) ? value : WindowViewMode.Normal;
                _hasExplicitWindowMode = true;
                _isCompactMode = _windowMode != WindowViewMode.Normal;
            }
        }

        public bool AlwaysOnTop { get; set; }

        public VisualizerMode VisualizerMode { get; set; } = VisualizerMode.SpectrumAndLevel;

        public VisualizerStyle VisualizerStyle { get; set; } = VisualizerStyle.Classic;

        public bool MinimizeToTray { get; set; }

        public bool CloseToTray { get; set; }

        public bool ShowTrackNotifications { get; set; } = true;

        public int FadeDurationMs { get; set; } = AudioFadePresets.DefaultDurationMs;

        public int CrossfadeDurationSeconds { get; set; } = CrossfadePresets.DefaultDurationSeconds;

        public SleepTimerAction SleepTimerDefaultAction { get; set; } = SleepTimerAction.Pause;

        public bool GlobalHotkeysEnabled { get; set; }

        public bool AutoBookmarksEnabled { get; set; } = true;

        public AudioOutputApi AudioOutputApi { get; set; } = AudioOutputApi.WaveOut;

        public string AudioOutputDeviceId { get; set; } = string.Empty;

        public bool GaplessPlaybackEnabled { get; set; } = true;

        public ReplayGainMode ReplayGainMode { get; set; } = ReplayGainMode.Off;

        public double PreampDb { get; set; } = ReplayGainDefaults.DefaultPreampDb;

        public static SessionState CreateDefault()
        {
            return new SessionState
            {
                TrackPath = string.Empty,
                PlayingTabId = string.Empty,
                TrackIndex = NoTrackIndex,
                PositionSeconds = 0.0,
                RestorePaused = false,
                Volume = DefaultVolume,
                IsMuted = false,
                Balance = DefaultBalance,
                IsShuffle = false,
                RepeatMode = RepeatMode.Off,
                WindowBounds = null,
                Theme = AppTheme.Light,
                DynamicAccentEnabled = false,
                WindowMode = WindowViewMode.Normal,
                AlwaysOnTop = false,
                VisualizerMode = VisualizerMode.SpectrumAndLevel,
                VisualizerStyle = VisualizerStyle.Classic,
                MinimizeToTray = false,
                CloseToTray = false,
                ShowTrackNotifications = true,
                FadeDurationMs = AudioFadePresets.DefaultDurationMs,
                CrossfadeDurationSeconds = CrossfadePresets.DefaultDurationSeconds,
                SleepTimerDefaultAction = SleepTimerAction.Pause,
                GlobalHotkeysEnabled = false,
                AutoBookmarksEnabled = true,
                AudioOutputApi = AudioOutputApi.WaveOut,
                AudioOutputDeviceId = string.Empty,
                GaplessPlaybackEnabled = true,
                ReplayGainMode = ReplayGainMode.Off,
                PreampDb = ReplayGainDefaults.DefaultPreampDb
            };
        }

        /// <summary>
        /// Приводит поля сессии к допустимым границам и согласует инварианты трека, состояния и позиции.
        /// </summary>
        public SessionState Normalize()
        {
            string normalizedPath = (TrackPath ?? string.Empty).Trim();
            bool hasTrack = !string.IsNullOrEmpty(normalizedPath);
            int normalizedIndex = hasTrack && TrackIndex >= 0 ? TrackIndex : NoTrackIndex;
            bool normalizedRestorePaused = hasTrack && RestorePaused;
            double normalizedPosition = normalizedRestorePaused && IsValidPositiveFinite(PositionSeconds)
                ? PositionSeconds
                : 0.0;
            RepeatMode normalizedRepeatMode = Enum.IsDefined(typeof(RepeatMode), RepeatMode)
                ? RepeatMode
                : RepeatMode.Off;
            AppTheme normalizedTheme = Enum.IsDefined(typeof(AppTheme), Theme)
                ? Theme
                : AppTheme.Light;
            WindowViewMode normalizedWindowMode = Enum.IsDefined(typeof(WindowViewMode), WindowMode)
                ? WindowMode
                : WindowViewMode.Normal;
            VisualizerMode normalizedVisualizerMode = Enum.IsDefined(typeof(VisualizerMode), VisualizerMode)
                ? VisualizerMode
                : VisualizerMode.SpectrumAndLevel;
            VisualizerStyle normalizedVisualizerStyle = Enum.IsDefined(typeof(VisualizerStyle), VisualizerStyle)
                ? VisualizerStyle
                : VisualizerStyle.Classic;
            SleepTimerAction normalizedSleepAction = Enum.IsDefined(typeof(SleepTimerAction), SleepTimerDefaultAction)
                ? SleepTimerDefaultAction
                : SleepTimerAction.Pause;
            AudioOutputApi normalizedOutputApi = Enum.IsDefined(typeof(AudioOutputApi), AudioOutputApi)
                ? AudioOutputApi
                : AudioOutputApi.WaveOut;
            ReplayGainMode normalizedReplayGainMode = Enum.IsDefined(typeof(ReplayGainMode), ReplayGainMode)
                ? ReplayGainMode
                : ReplayGainMode.Off;

            return new SessionState
            {
                TrackPath = normalizedPath,
                PlayingTabId = (PlayingTabId ?? string.Empty).Trim(),
                TrackIndex = normalizedIndex,
                PositionSeconds = normalizedPosition,
                RestorePaused = normalizedRestorePaused,
                Volume = NormalizeClamped(Volume, 0.0, 100.0, DefaultVolume),
                IsMuted = IsMuted,
                Balance = NormalizeClamped(Balance, -100.0, 100.0, DefaultBalance),
                IsShuffle = IsShuffle,
                RepeatMode = normalizedRepeatMode,
                WindowBounds = WindowBounds?.Normalize(),
                Theme = normalizedTheme,
                DynamicAccentEnabled = DynamicAccentEnabled,
                WindowMode = normalizedWindowMode,
                AlwaysOnTop = AlwaysOnTop,
                VisualizerMode = normalizedVisualizerMode,
                VisualizerStyle = normalizedVisualizerStyle,
                MinimizeToTray = MinimizeToTray,
                CloseToTray = CloseToTray,
                ShowTrackNotifications = ShowTrackNotifications,
                FadeDurationMs = AudioFadePresets.NormalizeDurationMs(FadeDurationMs),
                CrossfadeDurationSeconds = CrossfadePresets.NormalizeDurationSeconds(CrossfadeDurationSeconds),
                SleepTimerDefaultAction = normalizedSleepAction,
                GlobalHotkeysEnabled = GlobalHotkeysEnabled,
                AutoBookmarksEnabled = AutoBookmarksEnabled,
                AudioOutputApi = normalizedOutputApi,
                AudioOutputDeviceId = (AudioOutputDeviceId ?? string.Empty).Trim(),
                GaplessPlaybackEnabled = GaplessPlaybackEnabled,
                ReplayGainMode = normalizedReplayGainMode,
                PreampDb = ReplayGainDefaults.ClampPreampDb(PreampDb)
            };
        }

        private static bool IsValidPositiveFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;

        private static double NormalizeClamped(double value, double min, double max, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return fallback;

            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
