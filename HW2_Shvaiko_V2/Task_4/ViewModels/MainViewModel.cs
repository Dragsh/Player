using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Services;

namespace Task_4.ViewModels
{
    /// <summary>
    /// Главная ViewModel плеера, координирующая состояние воспроизведения, плейлист и сервисы.
    /// </summary>
    public sealed class MainViewModel : ViewModelBase, IDisposable
    {
        public const double DefaultSeekStepSeconds = 5.0;
        public const double DefaultVolumeStep = 5.0;
        public const int MinSleepTimerMinutes = 1;
        public const int MaxSleepTimerMinutes = 480;
        public const int SleepTimerPreFadeSeconds = 3;

        private const string DefaultBitRate = "000";
        private const string DefaultKhz = "00,0";
        private const string DefaultTimeText = "00:00";
        private const int MaxMissingPreviewItems = 5;
        private const int CoverArtDecodePixelWidth = 320;

        private readonly PlaybackSession _session;
        private readonly ITrackMetadataService _metadataService;
        private readonly IPlaylistStorageService _playlistStorage;
        private readonly IAudioPlayerService _audioPlayer;
        private readonly IDialogService _dialogService;
        private readonly IEqualizerSettingsService _equalizerSettings;
        private readonly ISessionStateService _sessionState;
        private readonly IErrorLogService _errorLog;
        private readonly IAppVersionProvider _versionProvider;
        private readonly ITrayIconService _trayIcon;
        private readonly IGlobalHotkeyService _globalHotkeys;
        private readonly ISystemMediaTransportControlsService _smtc;
        private readonly ITrackBookmarkService _bookmarkService;
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();
        private readonly List<TrackItem> _selectedTracks = new List<TrackItem>();
        private readonly BatchObservableCollection<TrackItem> _filteredTracks = new BatchObservableCollection<TrackItem>();
        private readonly ObservableCollection<PlaylistTabViewModel> _playlistTabs = new ObservableCollection<PlaylistTabViewModel>();
        private readonly Dictionary<string, TrackBookmark> _bookmarks = new Dictionary<string, TrackBookmark>(StringComparer.OrdinalIgnoreCase);

        private PlaylistTabViewModel _activeTab;
        private PlaylistTabViewModel _playingTab;
        private PlayList _playList => _activeTab.PlayList;
        private bool _bookmarksLoaded;
        private bool _hasUserModifiedBookmarks;
        private bool _autoBookmarksEnabled = true;
        private const double GaplessPreloadLeadSeconds = 8.0;

        private readonly IAudioDeviceEnumerator _deviceEnumerator;
        private bool _hasUserModifiedAutoBookmarks;
        private bool _hasUserModifiedOutputSettings;
        private bool _hasUserModifiedGapless;
        private bool _hasUserModifiedReplayGain;
        private bool _hasUserModifiedPreamp;
        private TrackItem _preloadedNextTrack;
        private bool _preloadAttemptedForCurrentPlay;
        private bool _isPreloadingNextTrack;
        private CancellationTokenSource _replayGainCts;
        private CancellationTokenSource _preloadCts;
        private AudioOutputApi _audioOutputApi = AudioOutputApi.WaveOut;
        private string _audioOutputDeviceId = string.Empty;
        private bool _gaplessPlaybackEnabled = true;
        private ReplayGainMode _replayGainMode = ReplayGainMode.Off;
        private double _preampDb = ReplayGainDefaults.DefaultPreampDb;
        private DateTime _lastPeriodicBookmarkUtc = DateTime.MinValue;
        private string _liveStationName = string.Empty;
        private string _liveStreamTitle = string.Empty;
        private string _liveStreamStatusMessage = string.Empty;
        private string _lastNotifiedLiveStreamTitle = string.Empty;
        private TrackItem _bookmarkResumedTrack;
        private TimeSpan? _bookmarkResumedPosition;

        private CancellationTokenSource _coverArtCts;
        private TrackItem _coverArtTrack;
        private TrackItem _selectedTrack;
        private TrackItem _seekTrack;
        private WindowBounds _windowBounds;
        private ImageSource _currentCoverArt;
        private byte[] _currentCoverArtBytes;
        private string _currentCoverArtKey = string.Empty;
        private bool _hasCurrentTrack;
        private string _currentTrackTitle = string.Empty;
        private string _currentTrackArtist = string.Empty;
        private string _currentTrackAlbum = string.Empty;
        private string _currentTrackYear = string.Empty;
        private string _currentTrackGenre = string.Empty;
        private string _currentTrackSubtitle = string.Empty;
        private string _currentTrackFormatSummary = string.Empty;
        private string _currentTrackDetailsToolTip = Resources.CoverArtDefaultToolTip;
        private double? _pendingRestorePositionSeconds;
        private string _searchQuery = string.Empty;
        private bool _isDraggingProgress;
        private bool _isAutoAdvancing;
        private TrackItem _autoAdvancingCandidateTrack;
        private bool _isEditingTags;
        private bool _isReloadingActiveTrackForTagEdit;
        private string _lastAutoAdvanceError;
        private bool _initializeStarted;
        private bool _equalizerLoaded;
        private bool _sessionLoaded;
        private bool _playlistLoaded;
        private bool _hasUserModifiedPlaylist;
        private bool _hasUserModifiedVolume;
        private bool _hasUserModifiedMute;
        private bool _hasUserModifiedBalance;
        private bool _hasUserModifiedShuffle;
        private bool _hasUserModifiedRepeat;
        private bool _hasUserModifiedWindowBounds;
        private bool _hasUserModifiedTheme;
        private bool _hasUserModifiedDynamicAccent;
        private bool _hasUserModifiedCompactMode;
        private bool _hasUserModifiedAlwaysOnTop;
        private bool _hasUserModifiedVisualizerMode;
        private bool _hasUserModifiedVisualizerStyle;
        private bool _hasUserModifiedMinimizeToTray;
        private bool _hasUserModifiedCloseToTray;
        private bool _hasUserModifiedShowTrackNotifications;
        private bool _hasUserModifiedFadeDuration;
        private bool _hasUserModifiedCrossfadeDuration;
        private bool _hasUserModifiedSleepTimerAction;
        private bool _hasUserModifiedGlobalHotkeys;
        private bool _hasUserInteractedWithPlayback;
        private bool _crossfadeTriggeredForCurrentPlay;
        private bool _shutdownCompleted;
        private bool _disposed;
        private AppTheme _theme = AppTheme.Light;
        private bool _dynamicAccentEnabled;
        private Color? _currentCoverAccentSeedColor;
        private WindowViewMode _windowMode = WindowViewMode.Normal;
        private bool _alwaysOnTop;
        private VisualizerMode _visualizerMode = VisualizerMode.SpectrumAndLevel;
        private VisualizerStyle _visualizerStyle = VisualizerStyle.Classic;
        private bool _minimizeToTray;
        private bool _closeToTray;
        private bool _showTrackNotifications = true;
        private bool _globalHotkeysEnabled;
        private GlobalHotkeyRegistrationResult _globalHotkeysRegistrationResult = GlobalHotkeyRegistrationResult.Disabled;
        private int _fadeDurationMs = AudioFadePresets.DefaultDurationMs;
        private int _crossfadeDurationSeconds = CrossfadePresets.DefaultDurationSeconds;
        private SleepTimerMode _sleepTimerMode = SleepTimerMode.Off;
        private SleepTimerAction _sleepTimerAction = SleepTimerAction.Pause;
        private DateTime? _sleepTimerTargetUtc;
        private TimeSpan _sleepTimerRemaining = TimeSpan.Zero;
        private bool _sleepTimerFadeTriggered;
        private bool _isWindowHiddenToTray;
        private TrackItem _lastNotifiedTrack;
        private double _volume = SessionState.DefaultVolume;
        private double _lastNonZeroVolume = SessionState.DefaultVolume;
        private bool _isMuted;
        private double _progressMaximum;
        private double _progressValue;
        private string _currentTimeText = DefaultTimeText;
        private string _statusText = Resources.StatusNotPlaying;
        private string _trackInfoText = Resources.DefaultTrackInfo;
        private string _bitRateText = DefaultBitRate;
        private string _khzText = DefaultKhz;

        public ReadOnlyObservableCollection<TrackItem> Tracks => _playList.Tracks;

        public ReadOnlyObservableCollection<TrackItem> FilteredTracks { get; }

        public ReadOnlyObservableCollection<PlaylistTabViewModel> PlaylistTabs { get; }

        public PlaylistTabViewModel ActiveTab
        {
            get => _activeTab;
            set => SelectPlaylistTab(value);
        }

        public PlaylistTabViewModel PlayingTab => _playingTab;

        public bool IsLiveStream => _audioPlayer.IsLiveStream || (_session.CurrentTrack?.IsStream ?? false);

        public bool CanSeekCurrentTrack => HasLoadedMedia && !IsLiveStream;

        public int QueueCount => _session.QueueCount;

        public bool HasQueuedTracks => _session.QueueCount > 0;

        public string QueueSelectedTrackMenuHeader =>
            AreAllSelectedTracksQueued() ? "Убрать из очереди" : "Играть следующим";

        public string ClearQueueMenuHeader =>
            QueueCount > 0 ? $"Очистить очередь ({QueueCount})" : "Очистить очередь";

        public bool AutoBookmarksEnabled
        {
            get => _autoBookmarksEnabled;
            set
            {
                _hasUserModifiedAutoBookmarks = true;
                if (_autoBookmarksEnabled == value)
                    return;

                _autoBookmarksEnabled = value;
                OnPropertyChanged();
            }
        }

        public bool ShowResetSelectedTrackBookmark =>
            SelectedTrackCount == 1 && SelectedTrack != null && !SelectedTrack.IsStream;

        public bool IsSortedByTitle => _activeTab?.LastSortField == PlaylistSortField.Title;
        public bool IsSortedByArtist => _activeTab?.LastSortField == PlaylistSortField.Artist;
        public bool IsSortedByAlbum => _activeTab?.LastSortField == PlaylistSortField.Album;
        public bool IsSortedByDuration => _activeTab?.LastSortField == PlaylistSortField.Duration;
        public bool IsSortedByPath => _activeTab?.LastSortField == PlaylistSortField.Path;
        public bool IsSortedByFormatBitrate => _activeTab?.LastSortField == PlaylistSortField.FormatBitrate;

        public string SortByTitleHeader => FormatSortMenuHeader("Сортировать по названию", PlaylistSortField.Title);
        public string SortByArtistHeader => FormatSortMenuHeader("Сортировать по исполнителю", PlaylistSortField.Artist);
        public string SortByAlbumHeader => FormatSortMenuHeader("Сортировать по альбому", PlaylistSortField.Album);
        public string SortByDurationHeader => FormatSortMenuHeader("Сортировать по длительности", PlaylistSortField.Duration);
        public string SortByPathHeader => FormatSortMenuHeader("Сортировать по пути файла", PlaylistSortField.Path);
        public string SortByFormatBitrateHeader => FormatSortMenuHeader("Сортировать по формату / битрейту", PlaylistSortField.FormatBitrate);

        public EqualizerViewModel Equalizer { get; }

        public string AppVersion { get; }

        public string WindowTitle { get; }

        public int TotalTracks => _playList.Tracks.Count;

        public bool IsFiltering => !string.IsNullOrWhiteSpace(_searchQuery);

        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(_searchQuery, normalized, StringComparison.Ordinal))
                    return;

                _searchQuery = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFiltering));
                RebuildFilteredTracks();
                PruneHiddenFromSelection(raiseSyncRequest: true);
                OnPropertyChanged(nameof(PlaylistHeaderText));
                RaiseCommandsCanExecuteChanged();
            }
        }

        public WindowBounds WindowBounds => _windowBounds?.Normalize();

        public PlaybackState PlaybackState => _session.State;

        public bool IsPlaying => _session.IsPlaying;

        public bool IsPaused => _session.IsPaused;

        public bool HasLoadedMedia => _audioPlayer.HasMedia;

        public bool IsSeeking => _isDraggingProgress;

        public event EventHandler SelectionSyncRequested;

        public event EventHandler<TrackItem> ScrollToTrackRequested;
        public event EventHandler OpenAudioSettingsRequested;

        public event EventHandler<WindowBounds> WindowBoundsRestored;

        public event EventHandler HideToTrayRequested;

        public event EventHandler RestoreWindowRequested;

        public event EventHandler ToggleWindowActivationRequested;

        public event EventHandler ExitRequested;

        public IReadOnlyList<TrackItem> SelectedTracks => _selectedTracks;

        public int SelectedTrackCount => _selectedTracks.Count;

        public string PlaylistHeaderText
        {
            get
            {
                string baseHeader = IsFiltering
                    ? string.Format(Resources.PlaylistHeaderFilteredFormat, _filteredTracks.Count, TotalTracks)
                    : Resources.PlaylistHeaderDefault;

                return _selectedTracks.Count > 1
                    ? string.Format(Resources.PlaylistHeaderSelectedFormat, baseHeader, _selectedTracks.Count)
                    : baseHeader;
            }
        }

        public string RemoveButtonToolTip => _selectedTracks.Count > 1
            ? string.Format(Resources.RemoveButtonToolTipMultipleFormat, _selectedTracks.Count)
            : Resources.RemoveButtonToolTipDefault;

        public TrackItem SelectedTrack
        {
            get => _selectedTrack;
            set
            {
                IReadOnlyList<TrackItem> next = value != null && _playList.IndexOf(value) >= 0
                    ? new[] { value }
                    : Array.Empty<TrackItem>();

                SetSelectionInternal(next, primaryOverride: value, raiseSyncRequest: true);
            }
        }

        public bool IsShuffle
        {
            get => _session.IsShuffle;
            set
            {
                _hasUserModifiedShuffle = true;
                if (_session.IsShuffle == value) return;
                _session.IsShuffle = value;
                InvalidatePreloadedNextTrack();
                OnPropertyChanged();
            }
        }

        public RepeatMode RepeatMode
        {
            get => _session.RepeatMode;
            set
            {
                _hasUserModifiedRepeat = true;
                RepeatMode normalized = Enum.IsDefined(typeof(RepeatMode), value) ? value : RepeatMode.Off;
                if (_session.RepeatMode == normalized) return;
                _session.RepeatMode = normalized;
                InvalidatePreloadedNextTrack();
                NotifyRepeatModeChanged();
            }
        }

        public bool IsRepeat
        {
            get => _session.IsRepeat;
            set => RepeatMode = value ? RepeatMode.All : RepeatMode.Off;
        }

        public bool IsRepeatOne => _session.RepeatMode == RepeatMode.One;

        public string RepeatModeLabel
        {
            get
            {
                switch (_session.RepeatMode)
                {
                    case RepeatMode.All:
                        return Resources.RepeatModeAllLabel;
                    case RepeatMode.One:
                        return Resources.RepeatModeOneLabel;
                    default:
                        return Resources.RepeatModeOffLabel;
                }
            }
        }

        public string RepeatModeToolTip
        {
            get
            {
                switch (_session.RepeatMode)
                {
                    case RepeatMode.All:
                        return Resources.RepeatModeAllToolTip;
                    case RepeatMode.One:
                        return Resources.RepeatModeOneToolTip;
                    default:
                        return Resources.RepeatModeOffToolTip;
                }
            }
        }

        public ImageSource CurrentCoverArt
        {
            get => _currentCoverArt;
            private set
            {
                if (SetProperty(ref _currentCoverArt, value))
                    OnPropertyChanged(nameof(HasCoverArt));
            }
        }

        public bool HasCoverArt => _currentCoverArt != null;

        public bool HasCurrentTrack
        {
            get => _hasCurrentTrack;
            private set => SetProperty(ref _hasCurrentTrack, value);
        }

        public string CurrentTrackTitle
        {
            get => _currentTrackTitle;
            private set => SetProperty(ref _currentTrackTitle, value);
        }

        public string CurrentTrackArtist
        {
            get => _currentTrackArtist;
            private set => SetProperty(ref _currentTrackArtist, value);
        }

        public string CurrentTrackAlbum
        {
            get => _currentTrackAlbum;
            private set => SetProperty(ref _currentTrackAlbum, value);
        }

        public string CurrentTrackYear
        {
            get => _currentTrackYear;
            private set => SetProperty(ref _currentTrackYear, value);
        }

        public string CurrentTrackGenre
        {
            get => _currentTrackGenre;
            private set => SetProperty(ref _currentTrackGenre, value);
        }

        public string CurrentTrackSubtitle
        {
            get => _currentTrackSubtitle;
            private set
            {
                if (SetProperty(ref _currentTrackSubtitle, value))
                    OnPropertyChanged(nameof(HasTrackSubtitle));
            }
        }

        public bool HasTrackSubtitle => !string.IsNullOrWhiteSpace(_currentTrackSubtitle);

        public string CurrentTrackFormatSummary
        {
            get => _currentTrackFormatSummary;
            private set => SetProperty(ref _currentTrackFormatSummary, value);
        }

        public string CurrentTrackDetailsToolTip
        {
            get => _currentTrackDetailsToolTip;
            private set => SetProperty(ref _currentTrackDetailsToolTip, value);
        }

        public double Volume
        {
            get => _volume;
            set
            {
                _hasUserModifiedVolume = true;
                double clamped = Clamp(value, 0, 100);
                bool volumeChanged = Math.Abs(_volume - clamped) >= 0.001;
                bool shouldAutoUnmute = _isMuted && clamped > 0.0;

                if (!volumeChanged && !shouldAutoUnmute)
                    return;

                _volume = clamped;
                if (_volume > 0.0)
                    _lastNonZeroVolume = _volume;

                if (shouldAutoUnmute)
                {
                    _hasUserModifiedMute = true;
                    _isMuted = false;
                    OnPropertyChanged(nameof(IsMuted));
                    OnPropertyChanged(nameof(MuteButtonToolTip));
                    UpdateTrayIconState();
                }

                _audioPlayer.Volume = _isMuted ? 0.0 : _volume;
                if (volumeChanged)
                    OnPropertyChanged();
            }
        }

        public bool IsMuted
        {
            get => _isMuted;
            set
            {
                _hasUserModifiedMute = true;
                if (_isMuted == value)
                    return;

                _isMuted = value;
                if (!_isMuted && _volume <= 0.0)
                {
                    _volume = _lastNonZeroVolume > 0.0 ? _lastNonZeroVolume : SessionState.DefaultVolume;
                    OnPropertyChanged(nameof(Volume));
                }

                _audioPlayer.Volume = _isMuted ? 0.0 : _volume;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MuteButtonToolTip));
                UpdateTrayIconState();
            }
        }

        public string MuteButtonToolTip => _isMuted
            ? Resources.MuteButtonToolTipMuted
            : Resources.MuteButtonToolTipUnmuted;

        public AppTheme Theme
        {
            get => _theme;
            set
            {
                AppTheme normalized = Enum.IsDefined(typeof(AppTheme), value) ? value : AppTheme.Light;
                _hasUserModifiedTheme = true;
                if (_theme == normalized) return;
                _theme = normalized;
                NotifyThemeChanged();
            }
        }

        public bool IsDarkTheme => _theme == AppTheme.Dark;

        public bool DynamicAccentEnabled
        {
            get => _dynamicAccentEnabled;
            set
            {
                _hasUserModifiedDynamicAccent = true;
                if (_dynamicAccentEnabled == value)
                    return;

                _dynamicAccentEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveDynamicAccentSeedColor));
            }
        }

        public Color? CurrentCoverAccentSeedColor
        {
            get => _currentCoverAccentSeedColor;
            private set
            {
                if (_currentCoverAccentSeedColor == value)
                    return;

                _currentCoverAccentSeedColor = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EffectiveDynamicAccentSeedColor));
            }
        }

        public Color? EffectiveDynamicAccentSeedColor =>
            _dynamicAccentEnabled && _session.State != PlaybackState.Stopped
                ? _currentCoverAccentSeedColor
                : null;

        public string ThemeButtonGlyph => IsDarkTheme ? "☀" : "☾";

        public string ThemeButtonToolTip => IsDarkTheme
            ? Resources.ThemeButtonToolTipDark
            : Resources.ThemeButtonToolTipLight;

        public WindowViewMode WindowMode
        {
            get => _windowMode;
            set
            {
                WindowViewMode normalized = Enum.IsDefined(typeof(WindowViewMode), value)
                    ? value
                    : WindowViewMode.Normal;
                _hasUserModifiedCompactMode = true;
                if (_windowMode == normalized) return;
                _windowMode = normalized;
                NotifyCompactModeChanged();
                UpdateTrayIconState();
            }
        }

        public bool IsNormalMode => _windowMode == WindowViewMode.Normal;

        public bool IsShadeMode => _windowMode == WindowViewMode.Shade;

        public bool IsCompactArtworkMode => _windowMode == WindowViewMode.CompactArtwork;

        public bool IsCompactMode
        {
            get => _windowMode != WindowViewMode.Normal;
            set => WindowMode = value ? WindowViewMode.Shade : WindowViewMode.Normal;
        }

        public string CompactModeButtonGlyph
        {
            get
            {
                switch (_windowMode)
                {
                    case WindowViewMode.Shade:
                        return "◫";
                    case WindowViewMode.CompactArtwork:
                        return "⊞";
                    default:
                        return "⊟";
                }
            }
        }

        public string CompactModeButtonToolTip
        {
            get
            {
                switch (_windowMode)
                {
                    case WindowViewMode.Shade:
                        return "Режим: Шторка (ЛКМ / Ctrl+M — мини-плеер с обложкой, ПКМ — выбор режима)";
                    case WindowViewMode.CompactArtwork:
                        return "Режим: Мини-плеер с обложкой (ЛКМ / Ctrl+M — полный режим, ПКМ — выбор режима)";
                    default:
                        return "Режим: Полный (ЛКМ / Ctrl+M — шторка Winamp, ПКМ — выбор режима)";
                }
            }
        }

        public bool AlwaysOnTop
        {
            get => _alwaysOnTop;
            set
            {
                _hasUserModifiedAlwaysOnTop = true;
                if (_alwaysOnTop == value) return;
                _alwaysOnTop = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AlwaysOnTopToolTip));
            }
        }

        public string AlwaysOnTopToolTip => _alwaysOnTop
            ? "Поверх всех окон: Вкл (клик — открепить)"
            : "Закрепить поверх всех окон";

        public VisualizerMode VisualizerMode
        {
            get => _visualizerMode;
            set
            {
                VisualizerMode normalized = Enum.IsDefined(typeof(VisualizerMode), value)
                    ? value
                    : VisualizerMode.SpectrumAndLevel;
                _hasUserModifiedVisualizerMode = true;
                if (_visualizerMode == normalized) return;
                _visualizerMode = normalized;
                NotifyVisualizerModeChanged();
            }
        }

        public string VisualizerModeToolTip
        {
            get
            {
                switch (_visualizerMode)
                {
                    case VisualizerMode.Oscilloscope:
                        return Resources.VisualizerModeOscilloscopeToolTip;
                    case VisualizerMode.LevelOnly:
                        return Resources.VisualizerModeLevelToolTip;
                    case VisualizerMode.Off:
                        return Resources.VisualizerModeOffToolTip;
                    case VisualizerMode.SpectrumAndLevel:
                    default:
                        return Resources.VisualizerModeSpectrumToolTip;
                }
            }
        }

        public bool IsVisualizerSpectrum => _visualizerMode == VisualizerMode.SpectrumAndLevel;
        public bool IsVisualizerOscilloscope => _visualizerMode == VisualizerMode.Oscilloscope;
        public bool IsVisualizerLevelOnly => _visualizerMode == VisualizerMode.LevelOnly;
        public bool IsVisualizerOff => _visualizerMode == VisualizerMode.Off;

        public VisualizerStyle VisualizerStyle
        {
            get => _visualizerStyle;
            set
            {
                VisualizerStyle normalized = Enum.IsDefined(typeof(VisualizerStyle), value)
                    ? value
                    : VisualizerStyle.Classic;
                _hasUserModifiedVisualizerStyle = true;
                if (_visualizerStyle == normalized) return;
                _visualizerStyle = normalized;
                NotifyVisualizerStyleChanged();
            }
        }

        public bool IsVisualizerStyleClassic => _visualizerStyle == VisualizerStyle.Classic;
        public bool IsVisualizerStyleGradientPeaks => _visualizerStyle == VisualizerStyle.GradientPeaks;
        public bool IsVisualizerStyleFire => _visualizerStyle == VisualizerStyle.Fire;

        public bool IsTrayAvailable => _trayIcon != null;

        public bool MinimizeToTray
        {
            get => _minimizeToTray;
            set
            {
                _hasUserModifiedMinimizeToTray = true;
                if (_minimizeToTray == value) return;
                _minimizeToTray = value;
                OnPropertyChanged();
                UpdateTrayIconState();
            }
        }

        public bool CloseToTray
        {
            get => _closeToTray;
            set
            {
                _hasUserModifiedCloseToTray = true;
                if (_closeToTray == value) return;
                _closeToTray = value;
                OnPropertyChanged();
                UpdateTrayIconState();
            }
        }

        public bool ShowTrackNotifications
        {
            get => _showTrackNotifications;
            set
            {
                _hasUserModifiedShowTrackNotifications = true;
                if (_showTrackNotifications == value) return;
                _showTrackNotifications = value;
                OnPropertyChanged();
                UpdateTrayIconState();
            }
        }

        public bool IsWindowHiddenToTray => _isWindowHiddenToTray;

        public bool IsGlobalHotkeysAvailable => _globalHotkeys != null;

        public bool GlobalHotkeysEnabled
        {
            get => _globalHotkeysEnabled;
            set
            {
                _hasUserModifiedGlobalHotkeys = true;
                ApplyGlobalHotkeysEnabled(value);
            }
        }

        public GlobalHotkeyRegistrationResult GlobalHotkeysRegistrationResult => _globalHotkeysRegistrationResult;

        public bool HasGlobalHotkeyConflicts => _globalHotkeysRegistrationResult.HasConflicts;

        public string GlobalHotkeysStatusText
        {
            get
            {
                if (!IsGlobalHotkeysAvailable)
                    return Resources.GlobalHotkeysStatusUnavailable;

                if (!_globalHotkeysEnabled)
                    return Resources.GlobalHotkeysStatusDisabled;

                if (_globalHotkeysRegistrationResult.HasConflicts)
                {
                    return string.Format(
                        Resources.GlobalHotkeysStatusConflictFormat,
                        _globalHotkeysRegistrationResult.RegisteredCount,
                        _globalHotkeysRegistrationResult.TotalBindings,
                        _globalHotkeysRegistrationResult.FailedBindings.Count);
                }

                return string.Format(
                    Resources.GlobalHotkeysStatusActiveFormat,
                    _globalHotkeysRegistrationResult.RegisteredCount,
                    _globalHotkeysRegistrationResult.TotalBindings);
            }
        }

        public string GlobalHotkeysToolTip =>
            string.Format(Resources.GlobalHotkeysToolTipFormat, GlobalHotkeysStatusText);

        public string TrayOptionsToolTip => Resources.TrayOptionsToolTip;

        public int FadeDurationMs
        {
            get => _fadeDurationMs;
            set
            {
                int normalized = AudioFadePresets.NormalizeDurationMs(value);
                _hasUserModifiedFadeDuration = true;
                if (_fadeDurationMs == normalized && _audioPlayer.FadeDurationMs == normalized)
                    return;

                _fadeDurationMs = normalized;
                _audioPlayer.FadeDurationMs = normalized;
                NotifyFadeDurationChanged();
            }
        }

        public bool IsFadeOff => _fadeDurationMs == AudioFadePresets.OffMs;
        public bool IsFade250 => _fadeDurationMs == AudioFadePresets.ShortMs;
        public bool IsFade500 => _fadeDurationMs == AudioFadePresets.MediumMs;
        public bool IsFade1000 => _fadeDurationMs == AudioFadePresets.LongMs;

        public bool IsCrossfadeSupported => _audioPlayer.SupportsCrossfade;

        public int CrossfadeDurationSeconds
        {
            get => _crossfadeDurationSeconds;
            set
            {
                int normalized = CrossfadePresets.NormalizeDurationSeconds(value);
                _hasUserModifiedCrossfadeDuration = true;
                if (_crossfadeDurationSeconds == normalized)
                    return;

                _crossfadeDurationSeconds = normalized;
                if (normalized > 0)
                    InvalidatePreloadedNextTrack();
                else
                    _preloadAttemptedForCurrentPlay = false;
                NotifyCrossfadeDurationChanged();
            }
        }

        public bool IsCrossfadeEnabled => _crossfadeDurationSeconds > 0;
        public bool IsCrossfadeOff => _crossfadeDurationSeconds == CrossfadePresets.OffSeconds;
        public bool IsCrossfade2 => _crossfadeDurationSeconds == CrossfadePresets.ShortSeconds;
        public bool IsCrossfade4 => _crossfadeDurationSeconds == CrossfadePresets.MediumSeconds;
        public bool IsCrossfade6 => _crossfadeDurationSeconds == CrossfadePresets.LongSeconds;
        public bool IsCrossfade8 => _crossfadeDurationSeconds == CrossfadePresets.ExtraLongSeconds;
        public bool IsCrossfade10 => _crossfadeDurationSeconds == CrossfadePresets.MaxPresetSeconds;

        public AudioOutputApi AudioOutputApi => _audioOutputApi;
        public string AudioOutputDeviceId => _audioOutputDeviceId;
        public AudioOutputBackendInfo ActiveOutputInfo => _audioPlayer.ActiveOutputInfo;

        public bool GaplessPlaybackEnabled
        {
            get => _gaplessPlaybackEnabled;
            set
            {
                _hasUserModifiedGapless = true;
                if (_gaplessPlaybackEnabled == value)
                    return;

                _gaplessPlaybackEnabled = value;
                _audioPlayer.GaplessPlaybackEnabled = value;
                if (!value)
                    InvalidatePreloadedNextTrack();
                else
                    _preloadAttemptedForCurrentPlay = false;
                OnPropertyChanged();
            }
        }

        public ReplayGainMode ReplayGainMode
        {
            get => _replayGainMode;
            set
            {
                ReplayGainMode normalized = Enum.IsDefined(typeof(ReplayGainMode), value) ? value : ReplayGainMode.Off;
                _hasUserModifiedReplayGain = true;
                if (_replayGainMode == normalized)
                    return;

                _replayGainMode = normalized;
                _audioPlayer.ReplayGainMode = normalized;
                if (normalized != ReplayGainMode.Off && _session.CurrentTrack != null)
                    BackfillReplayGainForCurrentTrackIfNeeded(_session.CurrentTrack);
                OnPropertyChanged();
            }
        }

        public double PreampDb
        {
            get => _preampDb;
            set
            {
                double clamped = ReplayGainDefaults.ClampPreampDb(value);
                _hasUserModifiedPreamp = true;
                if (Math.Abs(_preampDb - clamped) < 0.0001)
                    return;

                _preampDb = clamped;
                _audioPlayer.PreampDb = clamped;
                OnPropertyChanged();
            }
        }

        public AudioOutputBackendInfo ApplyAudioOutputSettings(AudioOutputApi api, string deviceId)
        {
            AudioOutputApi normalizedApi = Enum.IsDefined(typeof(AudioOutputApi), api) ? api : AudioOutputApi.WaveOut;
            string normalizedDeviceId = (deviceId ?? string.Empty).Trim();

            _hasUserModifiedOutputSettings = true;
            _audioOutputApi = normalizedApi;
            _audioOutputDeviceId = normalizedDeviceId;
            InvalidatePreloadedNextTrack();

            AudioOutputBackendInfo result = _audioPlayer.ApplyOutputSettings(normalizedApi, normalizedDeviceId);
            OnPropertyChanged(nameof(AudioOutputApi));
            OnPropertyChanged(nameof(AudioOutputDeviceId));
            OnPropertyChanged(nameof(ActiveOutputInfo));
            return result;
        }

        public AudioSettingsViewModel CreateAudioSettingsViewModel()
        {
            return new AudioSettingsViewModel(
                _deviceEnumerator,
                _audioOutputApi,
                _audioOutputDeviceId,
                _gaplessPlaybackEnabled,
                _crossfadeDurationSeconds,
                _replayGainMode,
                _preampDb,
                (api, deviceId) => ApplyAudioOutputSettings(api, deviceId),
                enabled => GaplessPlaybackEnabled = enabled,
                seconds => CrossfadeDurationSeconds = seconds,
                mode => ReplayGainMode = mode,
                preamp => PreampDb = preamp,
                () => _audioPlayer.ActiveOutputInfo);
        }

        public string CrossfadeMenuHeader => _crossfadeDurationSeconds > 0
            ? string.Format(Resources.CrossfadeMenuHeaderActiveFormat, _crossfadeDurationSeconds)
            : Resources.CrossfadeMenuHeaderOff;

        public SleepTimerMode SleepTimerMode => _sleepTimerMode;

        public SleepTimerAction SleepTimerAction
        {
            get => _sleepTimerAction;
            set
            {
                SleepTimerAction normalized = Enum.IsDefined(typeof(SleepTimerAction), value)
                    ? value
                    : SleepTimerAction.Pause;
                _hasUserModifiedSleepTimerAction = true;
                if (_sleepTimerAction == normalized)
                    return;

                _sleepTimerAction = normalized;
                NotifySleepTimerStateChanged();
            }
        }

        public bool IsSleepTimerActive => _sleepTimerMode != SleepTimerMode.Off;
        public bool IsSleepTimerCountdown => _sleepTimerMode == SleepTimerMode.Countdown;
        public bool IsSleepTimerAfterCurrentTrack => _sleepTimerMode == SleepTimerMode.AfterCurrentTrack;
        public bool IsSleepActionPause => _sleepTimerAction == SleepTimerAction.Pause;
        public bool IsSleepActionStop => _sleepTimerAction == SleepTimerAction.Stop;
        public bool IsSleepActionExit => _sleepTimerAction == SleepTimerAction.Exit;
        public TimeSpan SleepTimerRemaining => _sleepTimerRemaining;

        public string SleepTimerBadgeText
        {
            get
            {
                if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack)
                    return Resources.SleepTimerAfterTrackBadge;

                if (_sleepTimerMode == SleepTimerMode.Countdown && _sleepTimerRemaining > TimeSpan.Zero)
                    return DurationFormatter.Format(_sleepTimerRemaining);

                return string.Empty;
            }
        }

        public string SleepTimerToolTip
        {
            get
            {
                string actionLabel = GetSleepTimerActionLabel(_sleepTimerAction);
                if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack)
                    return string.Format(Resources.SleepTimerAfterTrackToolTipFormat, actionLabel);

                if (_sleepTimerMode == SleepTimerMode.Countdown)
                    return string.Format(Resources.SleepTimerCountdownToolTipFormat, DurationFormatter.Format(_sleepTimerRemaining), actionLabel);

                return Resources.SleepTimerDefaultToolTip;
            }
        }

        public double Balance
        {
            get => _audioPlayer.Balance;
            set
            {
                _hasUserModifiedBalance = true;
                double clamped = Clamp(value, -100, 100);
                if (Math.Abs(_audioPlayer.Balance - clamped) < 0.001) return;
                _audioPlayer.Balance = clamped;
                OnPropertyChanged();
            }
        }

        public double ProgressMaximum
        {
            get => _progressMaximum;
            private set => SetProperty(ref _progressMaximum, value < 0 ? 0 : value);
        }

        public double ProgressValue
        {
            get => _progressValue;
            set
            {
                double clamped = Clamp(value, 0, _progressMaximum > 0 ? _progressMaximum : Math.Max(0, value));
                if (SetProperty(ref _progressValue, clamped))
                {
                    CurrentTimeText = DurationFormatter.Format(TimeSpan.FromSeconds(clamped));
                    if (_isDraggingProgress && _progressMaximum > 0)
                    {
                        StatusText = string.Format("{0} / {1}",
                            CurrentTimeText,
                            DurationFormatter.Format(TimeSpan.FromSeconds(_progressMaximum)));
                    }
                }
            }
        }

        public string CurrentTimeText
        {
            get => _currentTimeText;
            private set => SetProperty(ref _currentTimeText, value);
        }

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public string TrackInfoText
        {
            get => _trackInfoText;
            private set => SetProperty(ref _trackInfoText, value);
        }

        public string BitRateText
        {
            get => _bitRateText;
            private set => SetProperty(ref _bitRateText, value);
        }

        public string KhzText
        {
            get => _khzText;
            private set => SetProperty(ref _khzText, value);
        }

        public ICommand PlayCommand { get; }
        public ICommand PauseCommand { get; }
        public ICommand TogglePlayPauseCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand CycleRepeatModeCommand { get; }
        public ICommand ToggleShuffleCommand { get; }
        public ICommand ToggleMuteCommand { get; }
        public ICommand ToggleThemeCommand { get; }
        public ICommand ToggleCompactModeCommand { get; }
        public ICommand SetWindowModeCommand { get; }
        public ICommand ToggleAlwaysOnTopCommand { get; }
        public ICommand CycleVisualizerModeCommand { get; }
        public ICommand SetVisualizerModeCommand { get; }
        public ICommand SetVisualizerStyleCommand { get; }
        public ICommand HideToTrayCommand { get; }
        public ICommand RestoreWindowCommand { get; }
        public ICommand RequestExitCommand { get; }
        public ICommand SetFadeDurationCommand { get; }
        public ICommand SetCrossfadeDurationCommand { get; }
        public ICommand StartSleepTimerMinutesCommand { get; }
        public ICommand StartCustomSleepTimerCommand { get; }
        public ICommand StartSleepTimerAfterTrackCommand { get; }
        public ICommand CancelSleepTimerCommand { get; }
        public ICommand SetSleepTimerActionCommand { get; }
        public ICommand SeekForwardCommand { get; }
        public ICommand SeekBackwardCommand { get; }
        public ICommand VolumeUpCommand { get; }
        public ICommand VolumeDownCommand { get; }
        public ICommand PlaySelectedCommand { get; }
        public ICommand OpenFilesCommand { get; }
        public ICommand LoadFolderCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand ClearSearchCommand { get; }
        public ICommand MoveSelectedTracksUpCommand { get; }
        public ICommand MoveSelectedTracksDownCommand { get; }
        public ICommand SortByTitleCommand { get; }
        public ICommand SortByArtistCommand { get; }
        public ICommand SortByAlbumCommand { get; }
        public ICommand SortByDurationCommand { get; }
        public ICommand SortByPathCommand { get; }
        public ICommand SortByFormatBitrateCommand { get; }
        public ICommand ReversePlaylistCommand { get; }
        public ICommand RemoveDuplicatesCommand { get; }
        public ICommand RemoveSelectedTrackCommand { get; }
        public ICommand ClearPlaylistCommand { get; }
        public ICommand EditSelectedTrackTagsCommand { get; }
        public ICommand EditCurrentTrackTagsCommand { get; }
        public ICommand SavePlaylistCommand { get; }
        public ICommand LoadPlaylistCommand { get; }
        public ICommand AddPlaylistTabCommand { get; }
        public ICommand SelectPlaylistTabCommand { get; }
        public ICommand RenamePlaylistTabCommand { get; }
        public ICommand DuplicatePlaylistTabCommand { get; }
        public ICommand ClosePlaylistTabCommand { get; }
        public ICommand ToggleQueueSelectedTracksCommand { get; }
        public ICommand ClearQueueCommand { get; }
        public ICommand AddRadioStreamCommand { get; }
        public ICommand ResetSelectedTrackBookmarkCommand { get; }
        public ICommand OpenAudioSettingsCommand { get; }

        public MainViewModel(
            PlaybackSession session,
            ITrackMetadataService metadataService,
            IPlaylistStorageService playlistStorage,
            IAudioPlayerService audioPlayer,
            IDialogService dialogService,
            IEqualizerSettingsService equalizerSettings = null,
            ISessionStateService sessionState = null,
            IErrorLogService errorLog = null,
            IAppVersionProvider versionProvider = null,
            ITrayIconService trayIcon = null,
            IGlobalHotkeyService globalHotkeys = null,
            ISystemMediaTransportControlsService smtcService = null,
            ITrackBookmarkService bookmarkService = null,
            IAudioDeviceEnumerator deviceEnumerator = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _metadataService = metadataService ?? throw new ArgumentNullException(nameof(metadataService));
            _playlistStorage = playlistStorage ?? throw new ArgumentNullException(nameof(playlistStorage));
            _audioPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _equalizerSettings = equalizerSettings;
            _sessionState = sessionState;
            _errorLog = errorLog;
            _versionProvider = versionProvider ?? new AssemblyAppVersionProvider();
            _trayIcon = trayIcon;
            _globalHotkeys = globalHotkeys;
            _smtc = smtcService;
            _bookmarkService = bookmarkService;
            _deviceEnumerator = deviceEnumerator ?? new WasapiAudioDeviceEnumerator();

            PlaylistTabs = new ReadOnlyObservableCollection<PlaylistTabViewModel>(_playlistTabs);
            var initialTab = new PlaylistTabViewModel("default", "Основной", _session.PlayList)
            {
                IsSelected = true,
                IsPlayingTab = true,
                CanClose = false
            };
            _playlistTabs.Add(initialTab);
            _activeTab = initialTab;
            _playingTab = initialTab;

            AppVersion = AssemblyAppVersionProvider.NormalizeVersionString(_versionProvider.DisplayVersion);
            WindowTitle = string.IsNullOrEmpty(AppVersion)
                ? Resources.AppTitle
                : string.Format(Resources.MainWindowTitleFormat, Resources.AppTitle, AppVersion);

            _volume = Clamp(_audioPlayer.Volume, 0, 100);
            _lastNonZeroVolume = _volume > 0.0 ? _volume : SessionState.DefaultVolume;
            _fadeDurationMs = AudioFadePresets.NormalizeDurationMs(_audioPlayer.FadeDurationMs);
            _audioPlayer.FadeDurationMs = _fadeDurationMs;

            FilteredTracks = new ReadOnlyObservableCollection<TrackItem>(_filteredTracks);
            RebuildFilteredTracks();

            Equalizer = new EqualizerViewModel(_audioPlayer, _dialogService);

            ((INotifyCollectionChanged)_activeTab.PlayList.Tracks).CollectionChanged += Tracks_CollectionChanged;

            _audioPlayer.MediaOpened += AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded += AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed += AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged += AudioPlayer_PositionChanged;
            _audioPlayer.StreamMetadataChanged += AudioPlayer_StreamMetadataChanged;
            _audioPlayer.GaplessTransitioned += AudioPlayer_GaplessTransitioned;
            _audioPlayer.OutputDeviceFallback += AudioPlayer_OutputDeviceFallback;

            _audioPlayer.GaplessPlaybackEnabled = _gaplessPlaybackEnabled;
            _audioPlayer.ReplayGainMode = _replayGainMode;
            _audioPlayer.PreampDb = _preampDb;

            PlayCommand = new RelayCommand(() =>
            {
                _hasUserInteractedWithPlayback = true;
                EnsurePlayingTabHasTracksForStart();
                ApplyTransition(_session.Play());
            }, CanStartOrNavigatePlayback);
            PauseCommand = new RelayCommand(() =>
            {
                _hasUserInteractedWithPlayback = true;
                SaveCurrentTrackBookmarkIfEligible();
                ApplyTransition(_session.Pause());
            }, () => IsPlaying);
            TogglePlayPauseCommand = new RelayCommand(() =>
            {
                _hasUserInteractedWithPlayback = true;
                if (IsPlaying)
                    SaveCurrentTrackBookmarkIfEligible();
                else
                    EnsurePlayingTabHasTracksForStart();
                ApplyTransition(_session.TogglePlayPause());
            }, CanStartOrNavigatePlayback);
            StopCommand = new RelayCommand(() =>
            {
                _hasUserInteractedWithPlayback = true;
                SaveCurrentTrackBookmarkIfEligible();
                if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack)
                    CancelSleepTimer();
                ApplyTransition(_session.Stop());
            }, () => _session.CurrentTrack != null);
            NextCommand = new RelayCommand(() =>
            {
                _hasUserInteractedWithPlayback = true;
                SaveCurrentTrackBookmarkIfEligible();
                ApplyTransition(_session.Next());
                NotifyQueueStateChanged();
            }, CanStartOrNavigatePlayback);
            PreviousCommand = new RelayCommand(() =>
            {
                _hasUserInteractedWithPlayback = true;
                SaveCurrentTrackBookmarkIfEligible();
                ApplyTransition(_session.Previous());
                NotifyQueueStateChanged();
            }, CanStartOrNavigatePlayback);
            CycleRepeatModeCommand = new RelayCommand(CycleRepeatMode);
            ToggleShuffleCommand = new RelayCommand(() => IsShuffle = !IsShuffle);
            ToggleMuteCommand = new RelayCommand(() => IsMuted = !IsMuted);
            ToggleThemeCommand = new RelayCommand(() => Theme = IsDarkTheme ? AppTheme.Light : AppTheme.Dark);
            ToggleCompactModeCommand = new RelayCommand(CycleWindowMode);
            SetWindowModeCommand = new RelayCommand(SetWindowModeFromParameter);
            ToggleAlwaysOnTopCommand = new RelayCommand(() => AlwaysOnTop = !AlwaysOnTop);
            CycleVisualizerModeCommand = new RelayCommand(CycleVisualizerMode);
            SetVisualizerModeCommand = new RelayCommand(SetVisualizerModeFromParameter);
            SetVisualizerStyleCommand = new RelayCommand(SetVisualizerStyleFromParameter);
            HideToTrayCommand = new RelayCommand(() => HideToTrayRequested?.Invoke(this, EventArgs.Empty), () => IsTrayAvailable);
            RestoreWindowCommand = new RelayCommand(() => RestoreWindowRequested?.Invoke(this, EventArgs.Empty));
            RequestExitCommand = new RelayCommand(() => ExitRequested?.Invoke(this, EventArgs.Empty));
            SetFadeDurationCommand = new RelayCommand(SetFadeDurationFromParameter);
            SetCrossfadeDurationCommand = new RelayCommand(SetCrossfadeDurationFromParameter);
            OpenAudioSettingsCommand = new RelayCommand(() => OpenAudioSettingsRequested?.Invoke(this, EventArgs.Empty));
            StartSleepTimerMinutesCommand = new RelayCommand(StartSleepTimerFromParameter);
            StartCustomSleepTimerCommand = new RelayCommand(StartCustomSleepTimer);
            StartSleepTimerAfterTrackCommand = new RelayCommand(StartSleepTimerAfterCurrentTrack);
            CancelSleepTimerCommand = new RelayCommand(CancelSleepTimer, () => IsSleepTimerActive);
            SetSleepTimerActionCommand = new RelayCommand(SetSleepTimerActionFromParameter);
            SeekForwardCommand = new RelayCommand(() => SeekBy(DefaultSeekStepSeconds), () => CanSeekCurrentTrack);
            SeekBackwardCommand = new RelayCommand(() => SeekBy(-DefaultSeekStepSeconds), () => CanSeekCurrentTrack);
            VolumeUpCommand = new RelayCommand(() => AdjustVolume(DefaultVolumeStep));
            VolumeDownCommand = new RelayCommand(() => AdjustVolume(-DefaultVolumeStep));
            PlaySelectedCommand = new RelayCommand(PlaySelectedTrack, CanPlaySelectedTrack);
            SelectAllCommand = new RelayCommand(SelectAll, () => _filteredTracks.Count > 0);
            ClearSearchCommand = new RelayCommand(() => SearchQuery = string.Empty, () => IsFiltering);
            MoveSelectedTracksUpCommand = new RelayCommand(MoveSelectedTracksUp, CanMoveSelectedTracksUp);
            MoveSelectedTracksDownCommand = new RelayCommand(MoveSelectedTracksDown, CanMoveSelectedTracksDown);
            SortByTitleCommand = new RelayCommand(() => ToggleSortPlaylist(PlaylistSortField.Title), () => TotalTracks > 1);
            SortByArtistCommand = new RelayCommand(() => ToggleSortPlaylist(PlaylistSortField.Artist), () => TotalTracks > 1);
            SortByAlbumCommand = new RelayCommand(() => ToggleSortPlaylist(PlaylistSortField.Album), () => TotalTracks > 1);
            SortByDurationCommand = new RelayCommand(() => ToggleSortPlaylist(PlaylistSortField.Duration), () => TotalTracks > 1);
            SortByPathCommand = new RelayCommand(() => ToggleSortPlaylist(PlaylistSortField.Path), () => TotalTracks > 1);
            SortByFormatBitrateCommand = new RelayCommand(() => ToggleSortPlaylist(PlaylistSortField.FormatBitrate), () => TotalTracks > 1);
            ReversePlaylistCommand = new RelayCommand(ReversePlaylist, () => TotalTracks > 1);
            RemoveDuplicatesCommand = new RelayCommand(RemoveDuplicateTracks, () => TotalTracks > 1);
            RemoveSelectedTrackCommand = new RelayCommand(RemoveSelectedTracks, () => SelectedTrackCount > 0);
            ClearPlaylistCommand = new RelayCommand(ClearPlaylist, () => TotalTracks > 0);
            AddPlaylistTabCommand = new RelayCommand(() => CreatePlaylistTab());
            SelectPlaylistTabCommand = new RelayCommand(param => SelectPlaylistTab(param as PlaylistTabViewModel));
            RenamePlaylistTabCommand = new RelayCommand(param => RenamePlaylistTab(param as PlaylistTabViewModel ?? _activeTab));
            DuplicatePlaylistTabCommand = new RelayCommand(param => DuplicatePlaylistTab(param as PlaylistTabViewModel ?? _activeTab));
            ClosePlaylistTabCommand = new RelayCommand(
                param => ClosePlaylistTab(param as PlaylistTabViewModel ?? _activeTab),
                param => _playlistTabs.Count > 1);
            ToggleQueueSelectedTracksCommand = new RelayCommand(ToggleQueueSelectedTracks, () => SelectedTrackCount > 0);
            ClearQueueCommand = new RelayCommand(ClearQueue, () => QueueCount > 0);
            AddRadioStreamCommand = new RelayCommand(AddRadioStreamViaDialog);
            ResetSelectedTrackBookmarkCommand = new RelayCommand(ResetSelectedTrackBookmark, CanResetSelectedTrackBookmark);

            OpenFilesCommand = new AsyncRelayCommand(OpenFilesAsync, onException: ShowWarning);
            LoadFolderCommand = new AsyncRelayCommand(LoadFolderAsync, onException: ShowWarning);
            EditSelectedTrackTagsCommand = new AsyncRelayCommand(EditSelectedTrackTagsAsync, CanEditSelectedTrackTags, onException: ShowWarning);
            EditCurrentTrackTagsCommand = new AsyncRelayCommand(EditCurrentTrackTagsAsync, CanEditCurrentTrackTags, onException: ShowWarning);
            SavePlaylistCommand = new AsyncRelayCommand(SavePlaylistAsync, () => TotalTracks > 0, onException: ShowWarning);
            LoadPlaylistCommand = new AsyncRelayCommand(LoadPlaylistAsync, onException: ShowWarning);

            if (_trayIcon != null)
            {
                _trayIcon.RestoreWindowRequested += TrayIcon_RestoreWindowRequested;
                _trayIcon.ToggleWindowVisibilityRequested += TrayIcon_ToggleWindowVisibilityRequested;
                _trayIcon.ToggleWindowActivationRequested += TrayIcon_ToggleWindowActivationRequested;
                _trayIcon.PlayPauseRequested += TrayIcon_PlayPauseRequested;
                _trayIcon.PreviousTrackRequested += TrayIcon_PreviousTrackRequested;
                _trayIcon.NextTrackRequested += TrayIcon_NextTrackRequested;
                _trayIcon.StopRequested += TrayIcon_StopRequested;
                _trayIcon.ToggleMuteRequested += TrayIcon_ToggleMuteRequested;
                _trayIcon.ToggleMinimizeToTrayRequested += TrayIcon_ToggleMinimizeToTrayRequested;
                _trayIcon.ToggleCloseToTrayRequested += TrayIcon_ToggleCloseToTrayRequested;
                _trayIcon.ToggleTrackNotificationsRequested += TrayIcon_ToggleTrackNotificationsRequested;
                _trayIcon.ToggleGlobalHotkeysRequested += TrayIcon_ToggleGlobalHotkeysRequested;
                _trayIcon.WindowModeRequested += TrayIcon_WindowModeRequested;
                _trayIcon.ExitRequested += TrayIcon_ExitRequested;
                UpdateTrayIconState();
            }

            if (_globalHotkeys != null)
                _globalHotkeys.HotkeyPressed += GlobalHotkeys_HotkeyPressed;

            if (_smtc != null)
            {
                _smtc.PlayRequested += Smtc_PlayRequested;
                _smtc.PauseRequested += Smtc_PauseRequested;
                _smtc.StopRequested += Smtc_StopRequested;
                _smtc.NextRequested += Smtc_NextRequested;
                _smtc.PreviousRequested += Smtc_PreviousRequested;
                _smtc.SeekRequested += Smtc_SeekRequested;
                UpdateSmtcMediaState();
            }
        }

        public async Task InitializeAsync()
        {
            if (_disposed) return;

            _initializeStarted = true;

            await LoadEqualizerSettingsAsync();

            if (_disposed) return;

            SessionState loadedSession = await LoadSessionStateAsync();

            if (_disposed) return;

            await LoadBookmarksAsync();

            if (_disposed) return;

            try
            {
                PlaylistTabsLoadResult tabsResult = await _playlistStorage.LoadTabsAsync(
                    _playlistStorage.DefaultTabsPath,
                    _lifetimeCts.Token);

                if (_disposed)
                    return;

                _playlistLoaded = true;

                if (_hasUserModifiedPlaylist || !tabsResult.FileExists)
                    return;

                ApplyLoadedPlaylistTabs(tabsResult, loadedSession);

                if (!_disposed && !_hasUserModifiedPlaylist && !_hasUserInteractedWithPlayback && loadedSession != null)
                    RestoreSessionTrack(loadedSession);

                if (tabsResult.MissingTrackPaths.Count > 0)
                    NotifyMissingTracksIfAny(new PlaylistLoadResult(true, Array.Empty<TrackItem>(), tabsResult.MissingTrackPaths));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    _playlistLoaded = true;
                _errorLog?.LogError("PlaylistIO", "Ошибка загрузки плейлистов при старте.", ex);
                if (!_disposed)
                    _dialogService.ShowWarning(ex.Message);
            }
        }

        private async Task<SessionState> LoadSessionStateAsync()
        {
            if (_sessionState == null || _disposed)
                return null;

            try
            {
                SessionStateLoadResult sessionResult = await _sessionState.LoadAsync(
                    _sessionState.DefaultSessionPath,
                    _lifetimeCts.Token);

                if (_disposed)
                    return null;

                _sessionLoaded = true;

                if (!sessionResult.FileExists)
                    return null;

                SessionState normalized = sessionResult.State;
                ApplyLoadedSessionPreferences(normalized);
                return normalized;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    _sessionLoaded = true;
                // При повреждённом файле состояния сессии безопасно остаёмся на значениях по умолчанию.
                _errorLog?.LogError("SessionIO", "Не удалось загрузить состояние сессии; использованы значения по умолчанию.", ex);
                return null;
            }
        }

        private void ApplyLoadedSessionPreferences(SessionState state)
        {
            if (state == null)
                return;

            if (!_hasUserModifiedVolume)
            {
                double clampedVolume = Clamp(state.Volume, 0, 100);
                if (Math.Abs(_volume - clampedVolume) >= 0.001)
                {
                    _volume = clampedVolume;
                    if (_volume > 0.0)
                        _lastNonZeroVolume = _volume;
                    OnPropertyChanged(nameof(Volume));
                }
            }

            if (!_hasUserModifiedMute && _isMuted != state.IsMuted)
            {
                _isMuted = state.IsMuted;
                OnPropertyChanged(nameof(IsMuted));
                OnPropertyChanged(nameof(MuteButtonToolTip));
            }

            double effectiveAudioVolume = _isMuted ? 0.0 : _volume;
            if (Math.Abs(_audioPlayer.Volume - effectiveAudioVolume) >= 0.001)
                _audioPlayer.Volume = effectiveAudioVolume;

            if (!_hasUserModifiedBalance)
            {
                double clampedBalance = Clamp(state.Balance, -100, 100);
                if (Math.Abs(_audioPlayer.Balance - clampedBalance) >= 0.001)
                {
                    _audioPlayer.Balance = clampedBalance;
                    OnPropertyChanged(nameof(Balance));
                }
            }

            if (!_hasUserModifiedShuffle && _session.IsShuffle != state.IsShuffle)
            {
                _session.IsShuffle = state.IsShuffle;
                OnPropertyChanged(nameof(IsShuffle));
            }

            if (!_hasUserModifiedRepeat && _session.RepeatMode != state.RepeatMode)
            {
                _session.RepeatMode = state.RepeatMode;
                NotifyRepeatModeChanged();
            }

            if (!_hasUserModifiedTheme && _theme != state.Theme)
            {
                _theme = Enum.IsDefined(typeof(AppTheme), state.Theme) ? state.Theme : AppTheme.Light;
                NotifyThemeChanged();
            }

            if (!_hasUserModifiedDynamicAccent && _dynamicAccentEnabled != state.DynamicAccentEnabled)
            {
                _dynamicAccentEnabled = state.DynamicAccentEnabled;
                OnPropertyChanged(nameof(DynamicAccentEnabled));
                OnPropertyChanged(nameof(EffectiveDynamicAccentSeedColor));
            }

            WindowBounds restoredBounds = state.WindowBounds?.Normalize();
            if (!_hasUserModifiedWindowBounds && restoredBounds != null)
            {
                _windowBounds = restoredBounds;
                WindowBoundsRestored?.Invoke(this, restoredBounds);
            }

            if (!_hasUserModifiedCompactMode)
            {
                WindowViewMode loadedMode = Enum.IsDefined(typeof(WindowViewMode), state.WindowMode)
                    ? state.WindowMode
                    : WindowViewMode.Normal;
                if (_windowMode != loadedMode)
                {
                    _windowMode = loadedMode;
                    NotifyCompactModeChanged();
                }
            }

            if (!_hasUserModifiedAlwaysOnTop && _alwaysOnTop != state.AlwaysOnTop)
            {
                _alwaysOnTop = state.AlwaysOnTop;
                OnPropertyChanged(nameof(AlwaysOnTop));
                OnPropertyChanged(nameof(AlwaysOnTopToolTip));
            }

            if (!_hasUserModifiedVisualizerMode && _visualizerMode != state.VisualizerMode)
            {
                _visualizerMode = Enum.IsDefined(typeof(VisualizerMode), state.VisualizerMode)
                    ? state.VisualizerMode
                    : VisualizerMode.SpectrumAndLevel;
                NotifyVisualizerModeChanged();
            }

            if (!_hasUserModifiedVisualizerStyle && _visualizerStyle != state.VisualizerStyle)
            {
                _visualizerStyle = Enum.IsDefined(typeof(VisualizerStyle), state.VisualizerStyle)
                    ? state.VisualizerStyle
                    : VisualizerStyle.Classic;
                NotifyVisualizerStyleChanged();
            }

            if (!_hasUserModifiedMinimizeToTray && _minimizeToTray != state.MinimizeToTray)
            {
                _minimizeToTray = state.MinimizeToTray;
                OnPropertyChanged(nameof(MinimizeToTray));
            }

            if (!_hasUserModifiedCloseToTray && _closeToTray != state.CloseToTray)
            {
                _closeToTray = state.CloseToTray;
                OnPropertyChanged(nameof(CloseToTray));
            }

            if (!_hasUserModifiedShowTrackNotifications && _showTrackNotifications != state.ShowTrackNotifications)
            {
                _showTrackNotifications = state.ShowTrackNotifications;
                OnPropertyChanged(nameof(ShowTrackNotifications));
            }

            if (!_hasUserModifiedFadeDuration)
            {
                int loadedFade = AudioFadePresets.NormalizeDurationMs(state.FadeDurationMs);
                if (_fadeDurationMs != loadedFade || _audioPlayer.FadeDurationMs != loadedFade)
                {
                    _fadeDurationMs = loadedFade;
                    _audioPlayer.FadeDurationMs = loadedFade;
                    NotifyFadeDurationChanged();
                }
            }

            if (!_hasUserModifiedCrossfadeDuration)
            {
                int loadedCrossfade = CrossfadePresets.NormalizeDurationSeconds(state.CrossfadeDurationSeconds);
                if (_crossfadeDurationSeconds != loadedCrossfade)
                {
                    _crossfadeDurationSeconds = loadedCrossfade;
                    NotifyCrossfadeDurationChanged();
                }
            }

            if (!_hasUserModifiedSleepTimerAction)
            {
                SleepTimerAction loadedSleepAction = Enum.IsDefined(typeof(SleepTimerAction), state.SleepTimerDefaultAction)
                    ? state.SleepTimerDefaultAction
                    : SleepTimerAction.Pause;
                if (_sleepTimerAction != loadedSleepAction)
                {
                    _sleepTimerAction = loadedSleepAction;
                    NotifySleepTimerStateChanged();
                }
            }

            if (!_hasUserModifiedAutoBookmarks && _autoBookmarksEnabled != state.AutoBookmarksEnabled)
            {
                _autoBookmarksEnabled = state.AutoBookmarksEnabled;
                OnPropertyChanged(nameof(AutoBookmarksEnabled));
            }

            if (!_hasUserModifiedGapless)
            {
                _gaplessPlaybackEnabled = state.GaplessPlaybackEnabled;
                _audioPlayer.GaplessPlaybackEnabled = state.GaplessPlaybackEnabled;
                OnPropertyChanged(nameof(GaplessPlaybackEnabled));
            }

            if (!_hasUserModifiedReplayGain)
            {
                ReplayGainMode loadedRg = Enum.IsDefined(typeof(ReplayGainMode), state.ReplayGainMode)
                    ? state.ReplayGainMode
                    : ReplayGainMode.Off;
                _replayGainMode = loadedRg;
                _audioPlayer.ReplayGainMode = loadedRg;
                OnPropertyChanged(nameof(ReplayGainMode));
            }

            if (!_hasUserModifiedPreamp)
            {
                double loadedPreamp = ReplayGainDefaults.ClampPreampDb(state.PreampDb);
                _preampDb = loadedPreamp;
                _audioPlayer.PreampDb = loadedPreamp;
                OnPropertyChanged(nameof(PreampDb));
            }

            if (!_hasUserModifiedOutputSettings)
            {
                AudioOutputApi loadedApi = Enum.IsDefined(typeof(AudioOutputApi), state.AudioOutputApi)
                    ? state.AudioOutputApi
                    : AudioOutputApi.WaveOut;
                string loadedDeviceId = (state.AudioOutputDeviceId ?? string.Empty).Trim();
                bool differs = loadedApi != _audioOutputApi ||
                               !string.Equals(loadedDeviceId, _audioOutputDeviceId, StringComparison.OrdinalIgnoreCase);
                _audioOutputApi = loadedApi;
                _audioOutputDeviceId = loadedDeviceId;
                if (differs || loadedApi != AudioOutputApi.WaveOut || !string.IsNullOrEmpty(loadedDeviceId))
                    _audioPlayer.ApplyOutputSettings(loadedApi, loadedDeviceId);

                OnPropertyChanged(nameof(AudioOutputApi));
                OnPropertyChanged(nameof(AudioOutputDeviceId));
                OnPropertyChanged(nameof(ActiveOutputInfo));
            }

            if (!_hasUserModifiedGlobalHotkeys && _globalHotkeysEnabled != state.GlobalHotkeysEnabled)
                ApplyGlobalHotkeysEnabled(state.GlobalHotkeysEnabled);

            UpdateTrayIconState();
        }

        private void CycleVisualizerMode()
        {
            switch (_visualizerMode)
            {
                case VisualizerMode.SpectrumAndLevel:
                    VisualizerMode = VisualizerMode.Oscilloscope;
                    break;
                case VisualizerMode.Oscilloscope:
                    VisualizerMode = VisualizerMode.LevelOnly;
                    break;
                case VisualizerMode.LevelOnly:
                    VisualizerMode = VisualizerMode.Off;
                    break;
                case VisualizerMode.Off:
                default:
                    VisualizerMode = VisualizerMode.SpectrumAndLevel;
                    break;
            }
        }

        private void SetVisualizerModeFromParameter(object parameter)
        {
            if (parameter is VisualizerMode mode)
            {
                VisualizerMode = mode;
                return;
            }

            if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out VisualizerMode parsed))
                VisualizerMode = parsed;
        }

        private void SetVisualizerStyleFromParameter(object parameter)
        {
            if (parameter is VisualizerStyle style)
            {
                VisualizerStyle = style;
                return;
            }

            if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out VisualizerStyle parsed))
                VisualizerStyle = parsed;
        }

        /// <summary>
        /// Возвращает актуальный снимок спектра и уровня для визуализатора (или Empty при паузе/остановке/режиме Выкл).
        /// </summary>
        public AudioSpectrumSnapshot CaptureVisualizerSnapshot()
        {
            if (_disposed || !IsPlaying || _visualizerMode == VisualizerMode.Off)
                return AudioSpectrumSnapshot.Empty;

            return _audioPlayer.GetSpectrumSnapshot() ?? AudioSpectrumSnapshot.Empty;
        }

        private void NotifyThemeChanged()
        {
            OnPropertyChanged(nameof(Theme));
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(ThemeButtonGlyph));
            OnPropertyChanged(nameof(ThemeButtonToolTip));
        }

        private void CycleWindowMode()
        {
            switch (_windowMode)
            {
                case WindowViewMode.Normal:
                    WindowMode = WindowViewMode.Shade;
                    break;
                case WindowViewMode.Shade:
                    WindowMode = WindowViewMode.CompactArtwork;
                    break;
                case WindowViewMode.CompactArtwork:
                default:
                    WindowMode = WindowViewMode.Normal;
                    break;
            }
        }

        private void SetWindowModeFromParameter(object parameter)
        {
            if (parameter is WindowViewMode mode)
            {
                WindowMode = mode;
                return;
            }

            if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out WindowViewMode parsed))
                WindowMode = parsed;
        }

        private void NotifyCompactModeChanged()
        {
            OnPropertyChanged(nameof(WindowMode));
            OnPropertyChanged(nameof(IsNormalMode));
            OnPropertyChanged(nameof(IsShadeMode));
            OnPropertyChanged(nameof(IsCompactArtworkMode));
            OnPropertyChanged(nameof(IsCompactMode));
            OnPropertyChanged(nameof(CompactModeButtonGlyph));
            OnPropertyChanged(nameof(CompactModeButtonToolTip));
        }

        private void NotifyVisualizerModeChanged()
        {
            OnPropertyChanged(nameof(VisualizerMode));
            OnPropertyChanged(nameof(VisualizerModeToolTip));
            OnPropertyChanged(nameof(IsVisualizerSpectrum));
            OnPropertyChanged(nameof(IsVisualizerOscilloscope));
            OnPropertyChanged(nameof(IsVisualizerLevelOnly));
            OnPropertyChanged(nameof(IsVisualizerOff));
        }

        private void NotifyVisualizerStyleChanged()
        {
            OnPropertyChanged(nameof(VisualizerStyle));
            OnPropertyChanged(nameof(IsVisualizerStyleClassic));
            OnPropertyChanged(nameof(IsVisualizerStyleGradientPeaks));
            OnPropertyChanged(nameof(IsVisualizerStyleFire));
        }

        private void SetFadeDurationFromParameter(object parameter)
        {
            if (parameter is int intVal)
            {
                FadeDurationMs = intVal;
                return;
            }

            if (parameter is string strVal && int.TryParse(strVal, out int parsed))
                FadeDurationMs = parsed;
        }

        private void SetCrossfadeDurationFromParameter(object parameter)
        {
            if (parameter is int intVal)
            {
                CrossfadeDurationSeconds = intVal;
                return;
            }

            if (parameter is string strVal && int.TryParse(strVal, out int parsed))
                CrossfadeDurationSeconds = parsed;
        }

        private void NotifyCrossfadeDurationChanged()
        {
            OnPropertyChanged(nameof(CrossfadeDurationSeconds));
            OnPropertyChanged(nameof(IsCrossfadeEnabled));
            OnPropertyChanged(nameof(IsCrossfadeOff));
            OnPropertyChanged(nameof(IsCrossfade2));
            OnPropertyChanged(nameof(IsCrossfade4));
            OnPropertyChanged(nameof(IsCrossfade6));
            OnPropertyChanged(nameof(IsCrossfade8));
            OnPropertyChanged(nameof(IsCrossfade10));
            OnPropertyChanged(nameof(CrossfadeMenuHeader));
        }

        private void NotifyFadeDurationChanged()
        {
            OnPropertyChanged(nameof(FadeDurationMs));
            OnPropertyChanged(nameof(IsFadeOff));
            OnPropertyChanged(nameof(IsFade250));
            OnPropertyChanged(nameof(IsFade500));
            OnPropertyChanged(nameof(IsFade1000));
        }

        public void StartSleepTimer(TimeSpan duration, DateTime? utcNow = null)
        {
            if (_disposed || duration <= TimeSpan.Zero)
                return;

            bool wasPreFading = _sleepTimerFadeTriggered;
            DateTime now = utcNow ?? DateTime.UtcNow;
            _sleepTimerMode = SleepTimerMode.Countdown;
            _sleepTimerTargetUtc = now.Add(duration);
            _sleepTimerRemaining = duration;
            _sleepTimerFadeTriggered = false;
            if (wasPreFading && IsPlaying)
                _audioPlayer.CancelFadeOut();
            NotifySleepTimerStateChanged();
        }

        public void StartSleepTimerAfterCurrentTrack()
        {
            if (_disposed)
                return;

            bool wasPreFading = _sleepTimerFadeTriggered;
            _sleepTimerMode = SleepTimerMode.AfterCurrentTrack;
            _sleepTimerTargetUtc = null;
            _sleepTimerRemaining = TimeSpan.Zero;
            _sleepTimerFadeTriggered = false;
            if (wasPreFading && IsPlaying)
                _audioPlayer.CancelFadeOut();
            NotifySleepTimerStateChanged();
        }

        public void CancelSleepTimer()
        {
            if (_sleepTimerMode == SleepTimerMode.Off && _sleepTimerRemaining == TimeSpan.Zero)
                return;

            bool wasPreFading = _sleepTimerFadeTriggered;
            _sleepTimerMode = SleepTimerMode.Off;
            _sleepTimerTargetUtc = null;
            _sleepTimerRemaining = TimeSpan.Zero;
            _sleepTimerFadeTriggered = false;
            if (wasPreFading && IsPlaying)
                _audioPlayer.CancelFadeOut();
            NotifySleepTimerStateChanged();
        }

        public void TickSleepTimer(DateTime? utcNow = null)
        {
            if (_disposed || _sleepTimerMode != SleepTimerMode.Countdown || !_sleepTimerTargetUtc.HasValue)
                return;

            DateTime now = utcNow ?? DateTime.UtcNow;
            TimeSpan remaining = _sleepTimerTargetUtc.Value - now;

            if (remaining <= TimeSpan.Zero)
            {
                ExecuteSleepTimerExpiration(fromTrackEnd: false);
                return;
            }

            _sleepTimerRemaining = remaining;

            if (!_sleepTimerFadeTriggered &&
                remaining.TotalSeconds <= SleepTimerPreFadeSeconds &&
                _fadeDurationMs > 0 &&
                IsPlaying)
            {
                _sleepTimerFadeTriggered = true;
                int fadeMs = Math.Max(500, (int)Math.Round(remaining.TotalMilliseconds));
                _audioPlayer.FadeOut(fadeMs);
            }

            OnPropertyChanged(nameof(SleepTimerRemaining));
            OnPropertyChanged(nameof(SleepTimerBadgeText));
            OnPropertyChanged(nameof(SleepTimerToolTip));
            UpdateTrayIconState();
        }

        public static string ValidateCustomSleepMinutes(string input)
        {
            string trimmed = (input ?? string.Empty).Trim();
            if (!int.TryParse(trimmed, out int minutes) ||
                minutes < MinSleepTimerMinutes ||
                minutes > MaxSleepTimerMinutes)
            {
                return Resources.SleepTimerCustomMinutesError;
            }

            return string.Empty;
        }

        private void StartSleepTimerFromParameter(object parameter)
        {
            int minutes = 0;
            if (parameter is int intVal)
                minutes = intVal;
            else if (parameter is string strVal)
                int.TryParse(strVal, out minutes);

            if (minutes >= MinSleepTimerMinutes && minutes <= MaxSleepTimerMinutes)
                StartSleepTimer(TimeSpan.FromMinutes(minutes));
        }

        private void StartCustomSleepTimer()
        {
            string result = _dialogService.PromptText(
                Resources.SleepTimerCustomPromptTitle,
                Resources.SleepTimerCustomPromptLabel,
                "30",
                ValidateCustomSleepMinutes);

            if (string.IsNullOrWhiteSpace(result))
                return;

            if (int.TryParse(result.Trim(), out int minutes) &&
                minutes >= MinSleepTimerMinutes &&
                minutes <= MaxSleepTimerMinutes)
            {
                StartSleepTimer(TimeSpan.FromMinutes(minutes));
            }
        }

        private void SetSleepTimerActionFromParameter(object parameter)
        {
            if (parameter is SleepTimerAction action)
            {
                SleepTimerAction = action;
                return;
            }

            if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out SleepTimerAction parsed))
                SleepTimerAction = parsed;
        }

        private void ExecuteSleepTimerExpiration(bool fromTrackEnd)
        {
            SleepTimerAction action = _sleepTimerAction;
            CancelSleepTimer();

            switch (action)
            {
                case SleepTimerAction.Exit:
                    ExitRequested?.Invoke(this, EventArgs.Empty);
                    break;

                case SleepTimerAction.Stop:
                    ApplyTransition(_session.Stop());
                    break;

                case SleepTimerAction.Pause:
                default:
                    if (fromTrackEnd)
                        ApplyTransition(_session.Stop());
                    else if (IsPlaying)
                        ApplyTransition(_session.Pause());
                    break;
            }
        }

        private void NotifySleepTimerStateChanged()
        {
            OnPropertyChanged(nameof(SleepTimerMode));
            OnPropertyChanged(nameof(SleepTimerAction));
            OnPropertyChanged(nameof(IsSleepTimerActive));
            OnPropertyChanged(nameof(IsSleepTimerCountdown));
            OnPropertyChanged(nameof(IsSleepTimerAfterCurrentTrack));
            OnPropertyChanged(nameof(IsSleepActionPause));
            OnPropertyChanged(nameof(IsSleepActionStop));
            OnPropertyChanged(nameof(IsSleepActionExit));
            OnPropertyChanged(nameof(SleepTimerRemaining));
            OnPropertyChanged(nameof(SleepTimerBadgeText));
            OnPropertyChanged(nameof(SleepTimerToolTip));
            (CancelSleepTimerCommand as RelayCommand)?.RaiseCanExecuteChanged();
            UpdateTrayIconState();
        }

        private static string GetSleepTimerActionLabel(SleepTimerAction action)
        {
            switch (action)
            {
                case SleepTimerAction.Stop:
                    return Resources.SleepTimerActionStopLabel;
                case SleepTimerAction.Exit:
                    return Resources.SleepTimerActionExitLabel;
                case SleepTimerAction.Pause:
                default:
                    return Resources.SleepTimerActionPauseLabel;
            }
        }

        private void RestoreSessionTrack(SessionState state)
        {
            PlayList targetPlayList = _playingTab?.PlayList ?? _playList;
            if (state == null || string.IsNullOrWhiteSpace(state.TrackPath) || targetPlayList.Tracks.Count == 0)
                return;

            TrackItem matchedTrack = FindMatchingTrack(targetPlayList, state.TrackPath, state.TrackIndex);
            if (matchedTrack == null)
                return;

            double restorePositionSeconds = state.RestorePaused && !matchedTrack.IsStream ? state.PositionSeconds : 0.0;
            ApplyTransition(_session.RestoreTrack(matchedTrack, state.RestorePaused && !matchedTrack.IsStream), restorePositionSeconds);

            if (_audioPlayer.HasMedia && ReferenceEquals(_session.CurrentTrack, matchedTrack) && ReferenceEquals(_activeTab, _playingTab))
                SelectedTrack = matchedTrack;
        }

        private static TrackItem FindMatchingTrack(PlayList list, string trackPath, int trackIndex)
        {
            if (trackIndex >= 0 && trackIndex < list.Tracks.Count)
            {
                TrackItem indexedTrack = list.Tracks[trackIndex];
                if (string.Equals(indexedTrack.Path, trackPath, StringComparison.OrdinalIgnoreCase))
                    return indexedTrack;
            }

            for (int i = 0; i < list.Tracks.Count; i++)
            {
                TrackItem candidate = list.Tracks[i];
                if (string.Equals(candidate.Path, trackPath, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }

            return null;
        }

        private SessionState CreateSessionStateSnapshot()
        {
            PlayList playingList = _playingTab?.PlayList ?? _playList;
            TrackItem currentTrack = _session.CurrentTrack;
            int trackIndex = currentTrack != null ? playingList.IndexOf(currentTrack) : SessionState.NoTrackIndex;
            bool hasValidTrack = currentTrack != null &&
                                 trackIndex >= 0 &&
                                 !string.IsNullOrWhiteSpace(currentTrack.Path);
            bool restorePaused = hasValidTrack &&
                                 !currentTrack.IsStream &&
                                 (_session.State == PlaybackState.Playing || _session.State == PlaybackState.Paused);

            double positionSeconds = 0.0;
            if (restorePaused)
            {
                if (_isDraggingProgress)
                {
                    positionSeconds = ProgressValue;
                }
                else if (_audioPlayer.HasMedia)
                {
                    double playerSeconds = _audioPlayer.Position.TotalSeconds;
                    if (playerSeconds > 0.0)
                        positionSeconds = playerSeconds;
                    else if (_pendingRestorePositionSeconds.HasValue && _pendingRestorePositionSeconds.Value > 0.0)
                        positionSeconds = _pendingRestorePositionSeconds.Value;
                    else if (ProgressValue > 0.0)
                        positionSeconds = ProgressValue;
                }
                else if (_pendingRestorePositionSeconds.HasValue && _pendingRestorePositionSeconds.Value > 0.0)
                {
                    positionSeconds = _pendingRestorePositionSeconds.Value;
                }
            }

            return new SessionState
            {
                TrackPath = hasValidTrack ? currentTrack.Path : string.Empty,
                PlayingTabId = _playingTab?.Id ?? string.Empty,
                TrackIndex = hasValidTrack ? trackIndex : SessionState.NoTrackIndex,
                PositionSeconds = positionSeconds,
                RestorePaused = restorePaused,
                Volume = Volume,
                IsMuted = IsMuted,
                Balance = Balance,
                IsShuffle = IsShuffle,
                RepeatMode = RepeatMode,
                WindowBounds = _windowBounds?.Normalize(),
                Theme = Theme,
                DynamicAccentEnabled = DynamicAccentEnabled,
                WindowMode = WindowMode,
                AlwaysOnTop = AlwaysOnTop,
                VisualizerMode = VisualizerMode,
                VisualizerStyle = VisualizerStyle,
                MinimizeToTray = MinimizeToTray,
                CloseToTray = CloseToTray,
                ShowTrackNotifications = ShowTrackNotifications,
                FadeDurationMs = FadeDurationMs,
                CrossfadeDurationSeconds = CrossfadeDurationSeconds,
                SleepTimerDefaultAction = SleepTimerAction,
                GlobalHotkeysEnabled = GlobalHotkeysEnabled,
                AutoBookmarksEnabled = AutoBookmarksEnabled,
                AudioOutputApi = AudioOutputApi,
                AudioOutputDeviceId = AudioOutputDeviceId,
                GaplessPlaybackEnabled = GaplessPlaybackEnabled,
                ReplayGainMode = ReplayGainMode,
                PreampDb = PreampDb
            }.Normalize();
        }

        private async Task LoadEqualizerSettingsAsync()
        {
            if (_equalizerSettings == null || _disposed)
                return;

            try
            {
                EqualizerSettingsLoadResult eqResult = await _equalizerSettings.LoadAsync(
                    _equalizerSettings.DefaultSettingsPath,
                    _lifetimeCts.Token);

                if (_disposed)
                    return;

                _equalizerLoaded = true;

                if (!eqResult.FileExists)
                    return;

                Equalizer.ApplyLoadedSettings(eqResult.Settings);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    _equalizerLoaded = true;
                // При повреждённом файле настроек эквалайзера безопасно остаёмся на значении по умолчанию (Flat, 0 dB).
                _errorLog?.LogError("EqualizerIO", "Не удалось загрузить настройки эквалайзера; использованы значения по умолчанию.", ex);
            }
        }

        private bool HasAnyUserModifiedSessionSetting() =>
            _hasUserModifiedVolume ||
            _hasUserModifiedMute ||
            _hasUserModifiedBalance ||
            _hasUserModifiedShuffle ||
            _hasUserModifiedRepeat ||
            _hasUserModifiedWindowBounds ||
            _hasUserModifiedTheme ||
            _hasUserModifiedDynamicAccent ||
            _hasUserModifiedCompactMode ||
            _hasUserModifiedAlwaysOnTop ||
            _hasUserModifiedVisualizerMode ||
            _hasUserModifiedVisualizerStyle ||
            _hasUserModifiedMinimizeToTray ||
            _hasUserModifiedCloseToTray ||
            _hasUserModifiedShowTrackNotifications ||
            _hasUserModifiedFadeDuration ||
            _hasUserModifiedCrossfadeDuration ||
            _hasUserModifiedSleepTimerAction ||
            _hasUserModifiedGlobalHotkeys ||
            _hasUserModifiedAutoBookmarks ||
            _hasUserInteractedWithPlayback;

        /// <summary>
        /// Сохраняет вкладки плейлистов, настройки эквалайзера, состояние сессии и авто-закладки, затем освобождает все ресурсы (идемпотентно).
        /// </summary>
        public void Shutdown()
        {
            if (_shutdownCompleted) return;
            _shutdownCompleted = true;

            SaveCurrentTrackBookmarkIfEligible();

            bool shouldSavePlaylist = !_initializeStarted || _playlistLoaded || _hasUserModifiedPlaylist;
            bool shouldSaveEqualizer = _equalizerSettings != null &&
                                       (!_initializeStarted || _equalizerLoaded || Equalizer.HasUserModifiedSettings);
            bool shouldSaveSession = _sessionState != null &&
                                     (!_initializeStarted || _sessionLoaded || HasAnyUserModifiedSessionSetting());
            bool shouldSaveBookmarks = _bookmarkService != null &&
                                       (!_initializeStarted || _bookmarksLoaded || _hasUserModifiedBookmarks);

            IReadOnlyList<TrackItem> snapshot = shouldSavePlaylist ? _playList.CreatePersistenceSnapshot() : null;
            PlaylistTabsSnapshot tabsSnapshot = shouldSavePlaylist ? CreatePlaylistTabsSnapshot() : null;
            string defaultPath = _playlistStorage.DefaultPlaylistPath;
            string defaultTabsPath = _playlistStorage.DefaultTabsPath;
            EqualizerSettings equalizerSnapshot = shouldSaveEqualizer ? Equalizer.CreatePersistenceSnapshot() : null;
            string equalizerPath = _equalizerSettings?.DefaultSettingsPath;
            SessionState sessionSnapshot = shouldSaveSession ? CreateSessionStateSnapshot() : null;
            string sessionPath = _sessionState?.DefaultSessionPath;
            List<TrackBookmark> bookmarksSnapshot = shouldSaveBookmarks ? _bookmarks.Values.ToList() : null;
            string bookmarksPath = _bookmarkService?.DefaultBookmarksPath;

            Dispose();

            if (shouldSavePlaylist)
            {
                try
                {
                    // Сохраняем многовкладочное состояние + актуальный снимок активного плейлиста для обратной совместимости.
                    Task.Run(() => _playlistStorage.SaveTabsAsync(tabsSnapshot, defaultTabsPath))
                        .GetAwaiter()
                        .GetResult();
                    Task.Run(() => _playlistStorage.SaveAsync(snapshot, defaultPath))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    _errorLog?.LogError("PlaylistIO", "Ошибка сохранения плейлиста при закрытии приложения.", ex);
                    _dialogService.ShowWarning(ex.Message);
                }
            }

            if (shouldSaveEqualizer)
            {
                try
                {
                    Task.Run(() => _equalizerSettings.SaveAsync(equalizerSnapshot, equalizerPath))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    _errorLog?.LogError("EqualizerIO", "Ошибка сохранения настроек эквалайзера при закрытии приложения.", ex);
                    _dialogService.ShowWarning(ex.Message);
                }
            }

            if (shouldSaveSession)
            {
                try
                {
                    Task.Run(() => _sessionState.SaveAsync(sessionSnapshot, sessionPath))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    _errorLog?.LogError("SessionIO", "Ошибка сохранения состояния сессии при закрытии приложения.", ex);
                    _dialogService.ShowWarning(ex.Message);
                }
            }

            if (shouldSaveBookmarks)
            {
                try
                {
                    Task.Run(() => _bookmarkService.SaveAsync(bookmarksSnapshot, bookmarksPath))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    _errorLog?.LogError("BookmarksIO", "Ошибка сохранения авто-закладок при закрытии приложения.", ex);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            CancelPendingCoverArtLoad();

            try
            {
                _lifetimeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            if (_activeTab != null)
                ((INotifyCollectionChanged)_activeTab.PlayList.Tracks).CollectionChanged -= Tracks_CollectionChanged;

            CancelReplayGainBackfill();
            InvalidatePreloadedNextTrack();

            _audioPlayer.MediaOpened -= AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded -= AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed -= AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged -= AudioPlayer_PositionChanged;
            _audioPlayer.StreamMetadataChanged -= AudioPlayer_StreamMetadataChanged;
            _audioPlayer.GaplessTransitioned -= AudioPlayer_GaplessTransitioned;
            _audioPlayer.OutputDeviceFallback -= AudioPlayer_OutputDeviceFallback;

            _session.Stop();
            _audioPlayer.Dispose();

            if (_trayIcon != null)
            {
                _trayIcon.RestoreWindowRequested -= TrayIcon_RestoreWindowRequested;
                _trayIcon.ToggleWindowVisibilityRequested -= TrayIcon_ToggleWindowVisibilityRequested;
                _trayIcon.ToggleWindowActivationRequested -= TrayIcon_ToggleWindowActivationRequested;
                _trayIcon.PlayPauseRequested -= TrayIcon_PlayPauseRequested;
                _trayIcon.PreviousTrackRequested -= TrayIcon_PreviousTrackRequested;
                _trayIcon.NextTrackRequested -= TrayIcon_NextTrackRequested;
                _trayIcon.StopRequested -= TrayIcon_StopRequested;
                _trayIcon.ToggleMuteRequested -= TrayIcon_ToggleMuteRequested;
                _trayIcon.ToggleMinimizeToTrayRequested -= TrayIcon_ToggleMinimizeToTrayRequested;
                _trayIcon.ToggleCloseToTrayRequested -= TrayIcon_ToggleCloseToTrayRequested;
                _trayIcon.ToggleTrackNotificationsRequested -= TrayIcon_ToggleTrackNotificationsRequested;
                _trayIcon.ToggleGlobalHotkeysRequested -= TrayIcon_ToggleGlobalHotkeysRequested;
                _trayIcon.WindowModeRequested -= TrayIcon_WindowModeRequested;
                _trayIcon.ExitRequested -= TrayIcon_ExitRequested;
                _trayIcon.Dispose();
            }

            if (_globalHotkeys != null)
            {
                _globalHotkeys.HotkeyPressed -= GlobalHotkeys_HotkeyPressed;
                _globalHotkeys.Dispose();
            }

            if (_smtc != null)
            {
                _smtc.PlayRequested -= Smtc_PlayRequested;
                _smtc.PauseRequested -= Smtc_PauseRequested;
                _smtc.StopRequested -= Smtc_StopRequested;
                _smtc.NextRequested -= Smtc_NextRequested;
                _smtc.PreviousRequested -= Smtc_PreviousRequested;
                _smtc.SeekRequested -= Smtc_SeekRequested;
                _smtc.Dispose();
            }

            _lifetimeCts.Dispose();
        }

        /// <summary>
        /// Быстрая проверка путей для Drag&amp;Drop без синхронного файлового I/O.
        /// </summary>
        public bool CanAcceptDroppedPaths(IEnumerable<string> paths)
        {
            if (paths == null) return false;

            foreach (string path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                if (_metadataService.IsSupportedAudioFile(path) || _playlistStorage.IsSupportedPlaylistFile(path))
                    return true;

                try
                {
                    if (string.IsNullOrEmpty(Path.GetExtension(path)))
                        return true;
                }
                catch (ArgumentException)
                {
                }
            }

            return false;
        }

        public async Task AddFilesAsync(IEnumerable<string> fileNames)
        {
            if (_disposed || fileNames == null) return;

            var playlistPaths = new List<string>();
            var audioOrFolderPaths = new List<string>();

            foreach (string path in fileNames)
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                if (_playlistStorage.IsSupportedPlaylistFile(path))
                    playlistPaths.Add(path);
                else
                    audioOrFolderPaths.Add(path);
            }

            if (playlistPaths.Count == 0 && audioOrFolderPaths.Count == 0)
                return;

            _hasUserModifiedPlaylist = true;

            foreach (string playlistPath in playlistPaths)
            {
                if (_disposed) return;

                try
                {
                    PlaylistLoadResult playlistResult = await _playlistStorage.LoadAsync(playlistPath, _lifetimeCts.Token);
                    if (_disposed) return;

                    if (!playlistResult.FileExists)
                    {
                        _dialogService.ShowWarning(string.Format(Resources.PlaylistNotFoundMessageFormat, playlistPath));
                        continue;
                    }

                    _playList.AddTracks(playlistResult.Tracks);
                    NotifyMissingTracksIfAny(playlistResult);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _errorLog?.LogError("PlaylistIO", $"Ошибка загрузки плейлиста \"{playlistPath}\" при перетаскивании.", ex);
                    if (!_disposed)
                        _dialogService.ShowWarning(ex.Message);
                }
            }

            if (audioOrFolderPaths.Count == 0 || _disposed)
                return;

            try
            {
                TrackLoadResult result = await _metadataService.LoadFromFilesAsync(audioOrFolderPaths, _lifetimeCts.Token);
                if (_disposed) return;
                ApplyTrackLoadResult(result);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("Metadata", "Ошибка добавления аудиофайлов.", ex);
                if (!_disposed)
                    _dialogService.ShowWarning(ex.Message);
            }
        }

        public void BeginSeek()
        {
            if (!CanSeekCurrentTrack) return;
            _pendingRestorePositionSeconds = null;
            _isDraggingProgress = true;
            _seekTrack = _session.CurrentTrack;
        }

        public void EndSeek()
        {
            if (!_isDraggingProgress) return;

            _isDraggingProgress = false;
            TrackItem seekTrack = _seekTrack;
            _seekTrack = null;

            if (!CanSeekCurrentTrack || !ReferenceEquals(seekTrack, _session.CurrentTrack))
                return;

            SeekTo(ProgressValue);
        }

        public void SeekTo(double seconds)
        {
            if (!CanSeekCurrentTrack) return;

            _pendingRestorePositionSeconds = null;
            _bookmarkResumedTrack = null;
            _bookmarkResumedPosition = null;
            _crossfadeTriggeredForCurrentPlay = false;
            InvalidatePreloadedNextTrack();
            double max = _progressMaximum > 0 ? _progressMaximum : _audioPlayer.Duration.TotalSeconds;
            double clamped = Clamp(seconds, 0, max > 0 ? max : Math.Max(0, seconds));

            ProgressValue = clamped;
            if (max > 0)
            {
                StatusText = string.Format("{0} / {1}",
                    CurrentTimeText,
                    DurationFormatter.Format(TimeSpan.FromSeconds(max)));
            }

            _audioPlayer.Position = TimeSpan.FromSeconds(clamped);
            UpdateSmtcTimeline(TimeSpan.FromSeconds(clamped), TimeSpan.FromSeconds(max), forceUpdate: true);
        }

        public void SeekBy(double deltaSeconds)
        {
            if (!CanSeekCurrentTrack || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
                return;

            double currentSeconds = _isDraggingProgress
                ? ProgressValue
                : (_pendingRestorePositionSeconds ?? _audioPlayer.Position.TotalSeconds);
            if (double.IsNaN(currentSeconds) || double.IsInfinity(currentSeconds) || currentSeconds < 0)
                currentSeconds = ProgressValue;

            SeekTo(currentSeconds + deltaSeconds);
        }

        public void AdjustVolume(double delta)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta))
                return;

            Volume = Clamp(Volume + delta, 0, 100);
        }

        public void ResetBalance()
        {
            Balance = 0;
        }

        /// <summary>
        /// Сохраняет актуальную геометрию окна для последующей записи при закрытии приложения.
        /// </summary>
        public void UpdateWindowBounds(WindowBounds bounds)
        {
            _hasUserModifiedWindowBounds = true;
            _windowBounds = bounds?.Normalize();
        }

        /// <summary>
        /// Привязывает сервис Windows SMTC к HWND главного окна после его создания.
        /// </summary>
        public bool AttachSystemMediaTransportControls(IntPtr windowHandle)
        {
            if (_disposed || _smtc == null)
                return false;

            bool attached = _smtc.AttachWindow(windowHandle);
            if (attached)
            {
                UpdateSmtcMediaState();
                UpdateSmtcTimeline(forceUpdate: true);
            }

            return attached;
        }

        /// <summary>
        /// Синхронизирует признак скрытия окна в системный трей с ViewModel и контекстным меню трея.
        /// </summary>
        public void SetWindowHiddenToTray(bool isHidden)
        {
            if (_isWindowHiddenToTray == isHidden)
                return;

            _isWindowHiddenToTray = isHidden;
            OnPropertyChanged(nameof(IsWindowHiddenToTray));
            UpdateTrayIconState();
        }

        /// <summary>
        /// Перемещает указанные треки к целевой позиции плейлиста (отключено при активной фильтрации).
        /// </summary>
        public bool MoveTracksToIndex(IEnumerable<TrackItem> tracks, int targetIndex)
        {
            if (IsFiltering || tracks == null)
                return false;

            List<TrackItem> targets = NormalizeSelection(tracks);
            if (targets.Count == 0)
                return false;

            if (!_playList.MoveTracksToIndex(targets, targetIndex))
                return false;

            _hasUserModifiedPlaylist = true;
            List<TrackItem> orderedSelection = NormalizeSelection(targets);
            TrackItem primary = orderedSelection.Count > 0 ? orderedSelection[0] : null;
            SetSelectionInternal(orderedSelection, primaryOverride: primary, raiseSyncRequest: true, forceSync: true);
            RaiseCommandsCanExecuteChanged();
            return true;
        }

        /// <summary>
        /// Перемещает указанные треки в точный слот вставки (0..TotalTracks) с сохранением выделения.
        /// </summary>
        public bool MoveTracksToInsertionSlot(IEnumerable<TrackItem> tracks, int insertionSlot)
        {
            if (IsFiltering || tracks == null)
                return false;

            List<TrackItem> targets = NormalizeSelection(tracks);
            if (targets.Count == 0)
                return false;

            if (!_playList.MoveTracksToInsertionSlot(targets, insertionSlot))
                return false;

            _activeTab.LastSortField = null;
            NotifySortHeadersChanged();
            _hasUserModifiedPlaylist = true;
            List<TrackItem> orderedSelection = NormalizeSelection(targets);
            TrackItem primary = orderedSelection.Count > 0 ? orderedSelection[0] : null;
            SetSelectionInternal(orderedSelection, primaryOverride: primary, raiseSyncRequest: true, forceSync: true);
            RaiseCommandsCanExecuteChanged();
            return true;
        }

        /// <summary>
        /// Сортирует плейлист по выбранному критерию; повторный клик по активному критерию меняет направление ↑ / ↓.
        /// </summary>
        public void ToggleSortPlaylist(PlaylistSortField field)
        {
            if (TotalTracks < 2)
                return;

            bool descending = _activeTab.LastSortField == field && !_activeTab.LastSortDescending;
            SortPlaylist(field, descending);
        }

        /// <summary>
        /// Сортирует плейлист по выбранному полю без прерывания текущего воспроизведения.
        /// </summary>
        public void SortPlaylist(PlaylistSortField field, bool descending = false)
        {
            if (TotalTracks < 2)
                return;

            List<TrackItem> previousSelection = NormalizeSelection(_selectedTracks);
            _activeTab.LastSortField = field;
            _activeTab.LastSortDescending = descending;
            NotifySortHeadersChanged();

            if (!_playList.Sort(field, descending))
                return;

            CompletePlaylistReorder(previousSelection);
        }

        /// <summary>
        /// Инвертирует порядок треков в плейлисте без прерывания текущего воспроизведения.
        /// </summary>
        public void ReversePlaylist()
        {
            if (TotalTracks < 2)
                return;

            List<TrackItem> previousSelection = NormalizeSelection(_selectedTracks);
            if (!_playList.Reverse())
                return;

            if (_activeTab.LastSortField.HasValue)
            {
                _activeTab.LastSortDescending = !_activeTab.LastSortDescending;
                NotifySortHeadersChanged();
            }

            CompletePlaylistReorder(previousSelection);
        }

        /// <summary>
        /// Синхронизирует множественное выделение из UI-списка в ViewModel без обратного события синхронизации.
        /// </summary>
        public void UpdateSelectedTracks(IEnumerable<TrackItem> tracks)
        {
            List<TrackItem> normalized = NormalizeSelection(tracks);
            TrackItem primary = normalized.Count > 0 ? normalized[0] : null;
            SetSelectionInternal(normalized, primaryOverride: primary, raiseSyncRequest: false);
        }

        private bool CanPlaySelectedTrack(object parameter)
        {
            TrackItem track = parameter as TrackItem ?? SelectedTrack;
            return track != null && _playList.IndexOf(track) >= 0;
        }

        private void PlaySelectedTrack(object parameter)
        {
            TrackItem track = parameter as TrackItem ?? SelectedTrack;
            if (track == null || _playList.IndexOf(track) < 0) return;

            _hasUserInteractedWithPlayback = true;
            SaveCurrentTrackBookmarkIfEligible();
            SelectedTrack = track;
            SetPlayingTab(_activeTab);
            ApplyTransition(_session.SelectAndPlay(track));
            NotifyQueueStateChanged();
        }

        private void SelectAll()
        {
            if (_filteredTracks.Count == 0)
                return;

            SetSelectionInternal(_filteredTracks, primaryOverride: _filteredTracks[0], raiseSyncRequest: true, forceSync: true);
        }

        private bool CanMoveSelectedTracksUp() =>
            !IsFiltering && _selectedTracks.Count > 0 && _playList.CanMoveTracksUp(_selectedTracks);

        private bool CanMoveSelectedTracksDown() =>
            !IsFiltering && _selectedTracks.Count > 0 && _playList.CanMoveTracksDown(_selectedTracks);

        private void MoveSelectedTracksUp()
        {
            if (!CanMoveSelectedTracksUp())
                return;

            List<TrackItem> targets = NormalizeSelection(_selectedTracks);
            if (!_playList.MoveTracksUp(targets))
                return;

            _hasUserModifiedPlaylist = true;
            List<TrackItem> orderedSelection = NormalizeSelection(targets);
            TrackItem primary = orderedSelection.Count > 0 ? orderedSelection[0] : null;
            SetSelectionInternal(orderedSelection, primaryOverride: primary, raiseSyncRequest: true, forceSync: true);
            RaiseCommandsCanExecuteChanged();
        }

        private void MoveSelectedTracksDown()
        {
            if (!CanMoveSelectedTracksDown())
                return;

            List<TrackItem> targets = NormalizeSelection(_selectedTracks);
            if (!_playList.MoveTracksDown(targets))
                return;

            _hasUserModifiedPlaylist = true;
            List<TrackItem> orderedSelection = NormalizeSelection(targets);
            TrackItem primary = orderedSelection.Count > 0 ? orderedSelection[0] : null;
            SetSelectionInternal(orderedSelection, primaryOverride: primary, raiseSyncRequest: true, forceSync: true);
            RaiseCommandsCanExecuteChanged();
        }

        private void CompletePlaylistReorder(IReadOnlyList<TrackItem> preservedSelection)
        {
            _hasUserModifiedPlaylist = true;
            List<TrackItem> orderedSelection = NormalizeSelection(preservedSelection);
            if (IsFiltering)
            {
                var visible = new HashSet<TrackItem>(_filteredTracks, ReferenceEqualityComparer<TrackItem>.Instance);
                orderedSelection = orderedSelection.Where(t => visible.Contains(t)).ToList();
            }

            TrackItem primary = orderedSelection.Count > 0 ? orderedSelection[0] : null;
            SetSelectionInternal(orderedSelection, primaryOverride: primary, raiseSyncRequest: true, forceSync: true);
            RaiseCommandsCanExecuteChanged();
        }

        private void RemoveDuplicateTracks()
        {
            if (TotalTracks < 2)
                return;

            IReadOnlyDictionary<TrackItem, TrackItem> duplicateToKeeper = _playList.FindDuplicateMappings();
            if (duplicateToKeeper.Count == 0)
            {
                _dialogService.ShowInfo(Resources.NoDuplicatesFoundMessage, Resources.DuplicatesDialogTitle);
                return;
            }

            var preservedSelection = new List<TrackItem>();
            var seen = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            foreach (TrackItem selected in _selectedTracks)
            {
                TrackItem mapped = duplicateToKeeper.TryGetValue(selected, out TrackItem keeper)
                    ? keeper
                    : selected;
                if (mapped != null && seen.Add(mapped))
                    preservedSelection.Add(mapped);
            }

            int removedCount;
            if (ReferenceEquals(_activeTab, _playingTab))
            {
                removedCount = _session.RemoveDuplicates();
            }
            else
            {
                _session.RemapQueueDuplicates(duplicateToKeeper);
                removedCount = _playList.RemoveTracks(duplicateToKeeper.Keys);
            }

            if (removedCount <= 0)
            {
                _dialogService.ShowInfo(Resources.NoDuplicatesFoundMessage, Resources.DuplicatesDialogTitle);
                return;
            }

            NotifyQueueStateChanged();
            CompletePlaylistReorder(preservedSelection);
            _dialogService.ShowInfo(
                string.Format(Resources.DuplicatesRemovedMessageFormat, removedCount),
                Resources.DuplicatesDialogTitle);
        }

        private void RemoveSelectedTracks()
        {
            List<TrackItem> targets = NormalizeSelection(_selectedTracks);
            if (targets.Count == 0 && SelectedTrack != null && _playList.IndexOf(SelectedTrack) >= 0)
                targets.Add(SelectedTrack);

            if (targets.Count == 0)
                return;

            int firstRemovedVisibleIndex = _filteredTracks.IndexOf(targets[0]);
            if (firstRemovedVisibleIndex < 0)
                firstRemovedVisibleIndex = _playList.IndexOf(targets[0]);

            if (firstRemovedVisibleIndex < 0)
                return;

            _hasUserModifiedPlaylist = true;
            if (ReferenceEquals(_activeTab, _playingTab))
            {
                ApplyTransition(_session.RemoveTracks(targets));
            }
            else
            {
                _session.RemoveFromQueue(targets);
                bool removingCurrentQueued = _session.IsPlayingQueuedTrack &&
                                             _session.CurrentTrack != null &&
                                             targets.Any(t => ReferenceEquals(t, _session.CurrentTrack));
                _playList.RemoveTracks(targets);
                if (removingCurrentQueued)
                    ApplyTransition(_session.RemoveTracks(targets));
            }

            NotifyQueueStateChanged();

            if (_filteredTracks.Count == 0)
            {
                SetSelectionInternal(Array.Empty<TrackItem>(), primaryOverride: null, raiseSyncRequest: true, forceSync: true);
                return;
            }

            int nextSelectionIndex = firstRemovedVisibleIndex < _filteredTracks.Count
                ? firstRemovedVisibleIndex
                : _filteredTracks.Count - 1;

            TrackItem nextSelected = _filteredTracks[nextSelectionIndex];
            SetSelectionInternal(new[] { nextSelected }, primaryOverride: nextSelected, raiseSyncRequest: true, forceSync: true);
        }

        private void ClearPlaylist()
        {
            _hasUserModifiedPlaylist = true;
            if (ReferenceEquals(_activeTab, _playingTab))
            {
                if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack)
                    CancelSleepTimer();
                ApplyTransition(_session.Clear());
            }
            else
            {
                bool currentQueuedInTab = _session.IsPlayingQueuedTrack &&
                                          _session.CurrentTrack != null &&
                                          _playList.IndexOf(_session.CurrentTrack) >= 0;
                _session.RemoveQueueEntriesForPlayList(_playList);
                _playList.Clear();
                if (currentQueuedInTab)
                    ApplyTransition(_session.Stop());
            }

            _activeTab.LastSortField = null;
            NotifySortHeadersChanged();
            NotifyQueueStateChanged();
        }

        private bool CanEditSelectedTrackTags() =>
            !_isEditingTags &&
            SelectedTrackCount == 1 &&
            SelectedTrack != null &&
            _metadataService.IsSupportedAudioFile(SelectedTrack.Path);

        private bool CanEditCurrentTrackTags() =>
            !_isEditingTags &&
            _session.CurrentTrack != null &&
            _metadataService.IsSupportedAudioFile(_session.CurrentTrack.Path);

        private Task EditSelectedTrackTagsAsync() => EditTrackTagsAsync(SelectedTrack);

        private Task EditCurrentTrackTagsAsync() => EditTrackTagsAsync(_session.CurrentTrack);

        private async Task EditTrackTagsAsync(TrackItem targetTrack)
        {
            if (_disposed || _isEditingTags || targetTrack == null || string.IsNullOrWhiteSpace(targetTrack.Path))
                return;

            _isEditingTags = true;
            RaiseCommandsCanExecuteChanged();
            try
            {
                await EditTrackTagsCoreAsync(targetTrack);
            }
            finally
            {
                _isEditingTags = false;
                if (!_disposed)
                    RaiseCommandsCanExecuteChanged();
            }
        }

        private async Task EditTrackTagsCoreAsync(TrackItem targetTrack)
        {
            string initialAlbum = targetTrack.Album;
            string initialYear = targetTrack.Year;
            string initialGenre = targetTrack.Genre;

            if (string.IsNullOrWhiteSpace(initialAlbum) ||
                string.IsNullOrWhiteSpace(initialYear) ||
                string.IsNullOrWhiteSpace(initialGenre))
            {
                try
                {
                    TrackDetails details = await _metadataService.LoadTrackDetailsAsync(targetTrack.Path, _lifetimeCts.Token);
                    if (_disposed)
                        return;

                    if (details != null)
                    {
                        if (string.IsNullOrWhiteSpace(initialAlbum))
                            initialAlbum = details.Album;
                        if (string.IsNullOrWhiteSpace(initialYear))
                            initialYear = details.Year;
                        if (string.IsNullOrWhiteSpace(initialGenre))
                            initialGenre = details.Genre;
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _errorLog?.LogError("TagEditor", $"Не удалось прочитать расширенные теги перед редактированием \"{targetTrack.Path}\".", ex);
                }
            }

            var initialData = new TrackTagEditData(
                targetTrack.Path,
                targetTrack.Title,
                targetTrack.Artist,
                initialAlbum,
                initialYear,
                initialGenre,
                BuildFormatSummaryForTrack(targetTrack));

            TrackTagEditData edited = _dialogService.EditTrackTags(initialData);
            if (_disposed || edited == null)
                return;

            TrackItem activeTrack = _session.CurrentTrack;
            bool isActiveFileLocked = _audioPlayer.HasMedia &&
                                      activeTrack != null &&
                                      AreSameCanonicalPath(activeTrack.Path, targetTrack.Path);
            double savedPositionSeconds = 0.0;

            _audioPlayer.ReleaseInactiveFileLocks();

            if (isActiveFileLocked)
            {
                savedPositionSeconds = CaptureActivePlaybackPositionSeconds();
                _isReloadingActiveTrackForTagEdit = true;
                _audioPlayer.Unload();
            }

            TrackTagEditData savedTags = null;
            Exception saveError = null;
            try
            {
                savedTags = await _metadataService.SaveTrackTagsAsync(targetTrack.Path, edited, _lifetimeCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                saveError = ex;
                _errorLog?.LogError("TagEditor", $"Ошибка сохранения тегов файла \"{targetTrack.Path}\".", ex);
            }
            finally
            {
                if (isActiveFileLocked)
                {
                    try
                    {
                        if (!_disposed && ReferenceEquals(_session.CurrentTrack, activeTrack))
                        {
                            PlaybackState liveState = _session.State;
                            if (liveState == PlaybackState.Stopped)
                            {
                                _pendingRestorePositionSeconds = null;
                                _audioPlayer.Load(activeTrack.Path);
                            }
                            else
                            {
                                _pendingRestorePositionSeconds = savedPositionSeconds > 0.0
                                    ? (double?)savedPositionSeconds
                                    : null;
                                _audioPlayer.Load(activeTrack.Path);
                                if (_audioPlayer.HasMedia && liveState == PlaybackState.Playing)
                                    _audioPlayer.Play();
                            }
                        }
                    }
                    finally
                    {
                        _isReloadingActiveTrackForTagEdit = false;
                        if (!_disposed)
                            NotifyPlaybackStateChanged();
                    }
                }
            }

            if (_disposed)
                return;

            if (saveError != null)
            {
                string fileName = Path.GetFileName(targetTrack.Path);
                _dialogService.ShowWarning(
                    string.Format(Resources.TagEditorSaveFailedMessageFormat, fileName, saveError.Message));
                return;
            }

            TrackTagEditData applied = savedTags ?? edited.Normalize();
            foreach (TrackItem item in _playList.Tracks)
            {
                if (AreSameCanonicalPath(item.Path, targetTrack.Path))
                    item.ApplyEditedTags(applied);
            }

            _hasUserModifiedPlaylist = true;

            if (IsFiltering)
            {
                RebuildFilteredTracks();
                PruneHiddenFromSelection(raiseSyncRequest: true);
                OnPropertyChanged(nameof(PlaylistHeaderText));
            }

            if (_session.CurrentTrack != null && AreSameCanonicalPath(_session.CurrentTrack.Path, targetTrack.Path))
            {
                UpdateTrackDisplay(_session.CurrentTrack);
                UpdateTrayIconState();
            }
        }

        private double CaptureActivePlaybackPositionSeconds()
        {
            if (_isDraggingProgress)
                return ProgressValue;

            double playerSeconds = _audioPlayer.Position.TotalSeconds;
            if (playerSeconds > 0.0)
                return playerSeconds;

            if (_pendingRestorePositionSeconds.HasValue && _pendingRestorePositionSeconds.Value > 0.0)
                return _pendingRestorePositionSeconds.Value;

            return ProgressValue > 0.0 ? ProgressValue : 0.0;
        }

        private static string BuildFormatSummaryForTrack(TrackItem track)
        {
            if (track == null)
                return string.Empty;

            string formatExt = ExtractFormatLabel(track.Path);
            var parts = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(formatExt))
                parts.Add(formatExt);
            if (!string.IsNullOrWhiteSpace(track.BitRate) && track.BitRate != DefaultBitRate)
                parts.Add($"{track.BitRate} kbps");
            if (!string.IsNullOrWhiteSpace(track.Khz) && track.Khz != DefaultKhz)
                parts.Add($"{track.Khz} kHz");
            if (!string.IsNullOrWhiteSpace(track.Duration))
                parts.Add(track.Duration);

            return string.Join(" • ", parts);
        }

        private static bool AreSameCanonicalPath(string left, string right)
        {
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
                return false;

            string normalizedLeft = NormalizePathForComparison(left);
            string normalizedRight = NormalizePathForComparison(right);
            return string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizePathForComparison(string path)
        {
            string trimmed = path.Trim();
            try
            {
                return Path.GetFullPath(trimmed);
            }
            catch (Exception)
            {
                return trimmed;
            }
        }

        private async Task OpenFilesAsync()
        {
            IReadOnlyList<string> fileNames = _dialogService.PickAudioFiles();
            if (fileNames == null || fileNames.Count == 0) return;

            _hasUserModifiedPlaylist = true;
            try
            {
                TrackLoadResult result = await _metadataService.LoadFromFilesAsync(fileNames, _lifetimeCts.Token);
                if (_disposed) return;
                ApplyTrackLoadResult(result);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task LoadFolderAsync()
        {
            string folder = _dialogService.PickFolder();
            if (string.IsNullOrWhiteSpace(folder)) return;

            _hasUserModifiedPlaylist = true;
            try
            {
                TrackLoadResult result = await _metadataService.LoadFromFolderAsync(folder, _lifetimeCts.Token);
                if (_disposed) return;
                ApplyTrackLoadResult(result);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task SavePlaylistAsync()
        {
            string fileName = _dialogService.PickSavePlaylistFile();
            if (string.IsNullOrWhiteSpace(fileName)) return;

            try
            {
                await _playlistStorage.SaveAsync(_playList.CreatePersistenceSnapshot(), fileName, _lifetimeCts.Token);
                if (_disposed) return;
                _dialogService.ShowInfo(
                    string.Format(Resources.PlaylistSavedMessageFormat, Path.GetFileName(fileName)),
                    Resources.SuccessDialogTitle);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task LoadPlaylistAsync()
        {
            string fileName = _dialogService.PickOpenPlaylistFile();
            if (string.IsNullOrWhiteSpace(fileName)) return;

            try
            {
                PlaylistLoadResult result = await _playlistStorage.LoadAsync(fileName, _lifetimeCts.Token);
                if (_disposed) return;

                if (!result.FileExists)
                {
                    _dialogService.ShowWarning(string.Format(Resources.PlaylistNotFoundMessageFormat, fileName));
                    return;
                }

                _hasUserModifiedPlaylist = true;
                if (ReferenceEquals(_activeTab, _playingTab))
                {
                    ApplyTransition(_session.LoadTracks(result.Tracks));
                }
                else
                {
                    _session.RemoveQueueEntriesForPlayList(_playList);
                    _playList.ReplaceAll(result.Tracks);
                }

                _activeTab.LastSortField = null;
                NotifySortHeadersChanged();
                NotifyQueueStateChanged();
                NotifyMissingTracksIfAny(result);
                _dialogService.ShowInfo(
                    string.Format(Resources.PlaylistLoadedMessageFormat, Path.GetFileName(fileName), result.Tracks.Count),
                    Resources.SuccessDialogTitle);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void ApplyTrackLoadResult(TrackLoadResult result)
        {
            _playList.AddTracks(result.Tracks);

            if (result.Errors.Count > 0)
            {
                string combined = string.Join(Environment.NewLine, result.Errors);
                _errorLog?.LogError("Metadata", combined);
                _dialogService.ShowWarning(combined);
            }
        }

        private void NotifyMissingTracksIfAny(PlaylistLoadResult result)
        {
            if (result == null || result.MissingTrackPaths.Count == 0)
                return;

            IEnumerable<string> preview = result.MissingTrackPaths
                .Take(MaxMissingPreviewItems)
                .Select(FormatMissingEntry);

            string details = string.Join(Environment.NewLine, preview);
            int remaining = result.MissingTrackPaths.Count - MaxMissingPreviewItems;
            string more = remaining > 0
                ? $"{Environment.NewLine}{string.Format(Resources.MissingTracksMoreFormat, remaining)}"
                : string.Empty;

            _dialogService.ShowWarning(
                $"{string.Format(Resources.MissingTracksMessageFormat, result.MissingTrackPaths.Count)}{Environment.NewLine}{Environment.NewLine}{details}{more}",
                Resources.MissingTracksTitle);
        }

        private static string FormatMissingEntry(string path)
        {
            try
            {
                string fileName = Path.GetFileName(path);
                if (!string.IsNullOrWhiteSpace(fileName) && !string.Equals(fileName, path, StringComparison.OrdinalIgnoreCase))
                    return $"• {fileName} ({path})";
            }
            catch (ArgumentException)
            {
            }

            return $"• {path}";
        }

        private void ApplyTransition(PlaybackTransition transition, double? restorePositionSeconds = null)
        {
            if (transition == null) return;

            if (_isReloadingActiveTrackForTagEdit)
            {
                if (transition.ShouldStop)
                {
                    _pendingRestorePositionSeconds = null;
                    _crossfadeTriggeredForCurrentPlay = false;
                    _isDraggingProgress = false;
                    _seekTrack = null;
                    ResetProgressDisplay();
                }

                NotifyPlaybackStateChanged();
                return;
            }

            if (transition.ClearSource)
            {
                _pendingRestorePositionSeconds = null;
                _crossfadeTriggeredForCurrentPlay = false;
                _isDraggingProgress = false;
                _seekTrack = null;
                _lastNotifiedTrack = null;
                SetSelectionInternal(Array.Empty<TrackItem>(), primaryOverride: null, raiseSyncRequest: true, forceSync: true);
                _audioPlayer.Unload();
                ResetTrackDisplay();
                NotifyPlaybackStateChanged();
                return;
            }

            if (transition.TrackChanged && transition.Track != null)
            {
                _pendingRestorePositionSeconds = restorePositionSeconds;
                _crossfadeTriggeredForCurrentPlay = false;
                InvalidatePreloadedNextTrack();
                _isDraggingProgress = false;
                _seekTrack = null;
                ProgressMaximum = 0;
                ResetProgressDisplay();

                _audioPlayer.Load(transition.Track.Path, transition.Track.GetReplayGainInfo());
                if (!_audioPlayer.HasMedia)
                {
                    _pendingRestorePositionSeconds = null;
                    _lastNotifiedTrack = null;
                    ResetTrackDisplay();
                    NotifyPlaybackStateChanged();
                    return;
                }

                BackfillReplayGainForCurrentTrackIfNeeded(transition.Track);
                UpdateTrackDisplay(transition.Track);

                if (transition.ShouldPlay)
                {
                    _audioPlayer.Play();
                    NotifyTrackChangeIfNeeded(transition.Track);
                }

                NotifyPlaybackStateChanged();
                ScrollToTrackRequested?.Invoke(this, transition.Track);
                return;
            }

            if (transition.ShouldPlay)
            {
                if (!_audioPlayer.HasMedia && transition.Track != null)
                {
                    _pendingRestorePositionSeconds = null;
                    ProgressMaximum = 0;
                    ResetProgressDisplay();
                    _audioPlayer.Load(transition.Track.Path, transition.Track.GetReplayGainInfo());
                    if (!_audioPlayer.HasMedia)
                    {
                        _lastNotifiedTrack = null;
                        ResetTrackDisplay();
                        NotifyPlaybackStateChanged();
                        return;
                    }

                    BackfillReplayGainForCurrentTrackIfNeeded(transition.Track);
                    UpdateTrackDisplay(transition.Track);
                }

                _audioPlayer.Play();
                NotifyTrackChangeIfNeeded(transition.Track ?? _session.CurrentTrack);
            }
            else if (transition.ShouldPause)
            {
                _audioPlayer.Pause();
            }
            else if (transition.ShouldStop)
            {
                _pendingRestorePositionSeconds = null;
                _crossfadeTriggeredForCurrentPlay = false;
                _isDraggingProgress = false;
                _seekTrack = null;
                _lastNotifiedTrack = null;
                _audioPlayer.Stop();
                ResetProgressDisplay();
            }

            NotifyPlaybackStateChanged();
        }

        private void CycleRepeatMode()
        {
            _hasUserModifiedRepeat = true;
            _session.CycleRepeatMode();
            NotifyRepeatModeChanged();
        }

        private void NotifyRepeatModeChanged()
        {
            OnPropertyChanged(nameof(RepeatMode));
            OnPropertyChanged(nameof(IsRepeat));
            OnPropertyChanged(nameof(IsRepeatOne));
            OnPropertyChanged(nameof(RepeatModeLabel));
            OnPropertyChanged(nameof(RepeatModeToolTip));
        }

        private void UpdateTrackDisplay(TrackItem track)
        {
            _liveStationName = track.IsStream
                ? (!string.IsNullOrWhiteSpace(track.StationName) ? track.StationName : track.Title)
                : string.Empty;
            _liveStreamTitle = string.Empty;
            _liveStreamStatusMessage = string.Empty;
            _lastNotifiedLiveStreamTitle = string.Empty;

            TrackInfoText = track.IsStream
                ? $"{(string.IsNullOrWhiteSpace(_liveStationName) ? track.DisplayTitle : _liveStationName)} (LIVE)"
                : $"{track.DisplayTitle} ({track.Duration})";
            BitRateText = string.IsNullOrWhiteSpace(track.BitRate) ? DefaultBitRate : track.BitRate;
            KhzText = string.IsNullOrWhiteSpace(track.Khz) ? DefaultKhz : track.Khz;
            HasCurrentTrack = true;

            ApplyCurrentTrackMetadata(track, track.Album, track.Year, track.Genre);

            if (track.IsStream)
            {
                CancelPendingCoverArtLoad();
                _coverArtTrack = track;
                CurrentCoverArt = null;
                _currentCoverArtBytes = null;
                _currentCoverArtKey = string.Empty;
                CurrentCoverAccentSeedColor = null;
                StatusText = "LIVE • 00:00";
                UpdateSmtcMediaState();
                return;
            }

            if (ReferenceEquals(_coverArtTrack, track) && _currentCoverArt != null)
            {
                UpdateSmtcMediaState();
                return;
            }

            CurrentCoverArt = null;
            _currentCoverArtBytes = null;
            _currentCoverArtKey = string.Empty;
            CurrentCoverAccentSeedColor = null;
            _coverArtTrack = track;
            UpdateSmtcMediaState();
            _ = LoadCurrentTrackDetailsAsync(track);
        }

        private async Task LoadCurrentTrackDetailsAsync(TrackItem track)
        {
            CancelPendingCoverArtLoad();

            if (_disposed || track == null || string.IsNullOrWhiteSpace(track.Path))
                return;

            var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _coverArtCts = cts;

            try
            {
                TrackDetails details = await _metadataService.LoadTrackDetailsAsync(track.Path, cts.Token);
                if (_disposed || cts.IsCancellationRequested || !ReferenceEquals(_session.CurrentTrack, track))
                    return;

                if (details == null)
                    return;

                string effectiveAlbum = !string.IsNullOrWhiteSpace(track.Album) ? track.Album : details.Album;
                string effectiveYear = !string.IsNullOrWhiteSpace(track.Year) ? track.Year : details.Year;
                string effectiveGenre = !string.IsNullOrWhiteSpace(track.Genre) ? track.Genre : details.Genre;

                ApplyCurrentTrackMetadata(track, effectiveAlbum, effectiveYear, effectiveGenre);

                if (details.HasCoverArt)
                {
                    BitmapSource decodedCover = TryDecodeCoverArt(details.CoverArtBytes, track.Path);
                    CurrentCoverArt = decodedCover;
                    if (decodedCover != null)
                    {
                        _currentCoverArtBytes = details.CoverArtBytes;
                        _currentCoverArtKey = $"{track.Path}|{details.CoverArtBytes.Length}";
                        CurrentCoverAccentSeedColor = CoverColorExtractor.ExtractDominantColor(decodedCover);
                    }
                    else
                    {
                        _currentCoverArtBytes = null;
                        _currentCoverArtKey = string.Empty;
                        CurrentCoverAccentSeedColor = null;
                    }
                }
                else
                {
                    CurrentCoverArt = null;
                    _currentCoverArtBytes = null;
                    _currentCoverArtKey = string.Empty;
                    CurrentCoverAccentSeedColor = null;
                }

                UpdateSmtcMediaState();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("CoverArt", $"Не удалось загрузить обложку или теги трека \"{track.Path}\".", ex);
            }
            finally
            {
                if (ReferenceEquals(_coverArtCts, cts))
                    _coverArtCts = null;

                cts.Dispose();
            }
        }

        private void ApplyCurrentTrackMetadata(TrackItem track, string album, string year, string genre)
        {
            string fallback = Resources.TrackDetailsNotAvailable;
            string cleanTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title.Trim() : track.DisplayTitle;
            string cleanArtist = (track.Artist ?? string.Empty).Trim();
            string cleanAlbum = (album ?? string.Empty).Trim();
            string cleanYear = (year ?? string.Empty).Trim();
            string cleanGenre = (genre ?? string.Empty).Trim();

            CurrentTrackTitle = string.IsNullOrWhiteSpace(cleanTitle) ? fallback : cleanTitle;
            CurrentTrackArtist = string.IsNullOrWhiteSpace(cleanArtist) ? fallback : cleanArtist;
            CurrentTrackAlbum = string.IsNullOrWhiteSpace(cleanAlbum) ? fallback : cleanAlbum;
            CurrentTrackYear = string.IsNullOrWhiteSpace(cleanYear) ? fallback : cleanYear;
            CurrentTrackGenre = string.IsNullOrWhiteSpace(cleanGenre) ? fallback : cleanGenre;

            var subtitleParts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(cleanAlbum))
                subtitleParts.Add(cleanAlbum);
            if (!string.IsNullOrWhiteSpace(cleanYear))
                subtitleParts.Add(cleanYear);
            if (!string.IsNullOrWhiteSpace(cleanGenre))
                subtitleParts.Add(cleanGenre);
            CurrentTrackSubtitle = string.Join(" • ", subtitleParts);

            string formatExt = ExtractFormatLabel(track.Path);
            var formatParts = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(formatExt))
                formatParts.Add(formatExt);
            if (!string.IsNullOrWhiteSpace(BitRateText) && BitRateText != DefaultBitRate)
                formatParts.Add($"{BitRateText} kbps");
            if (!string.IsNullOrWhiteSpace(KhzText) && KhzText != DefaultKhz)
                formatParts.Add($"{KhzText} kHz");
            if (!string.IsNullOrWhiteSpace(track.Duration))
                formatParts.Add(track.Duration);
            CurrentTrackFormatSummary = formatParts.Count > 0 ? string.Join(" • ", formatParts) : fallback;

            var tooltipLines = new List<string>();
            if (!string.IsNullOrWhiteSpace(track.DisplayTitle))
                tooltipLines.Add(track.DisplayTitle);
            if (!string.IsNullOrWhiteSpace(cleanAlbum))
                tooltipLines.Add($"Альбом: {cleanAlbum}");
            if (!string.IsNullOrWhiteSpace(cleanYear))
                tooltipLines.Add($"Год: {cleanYear}");
            if (!string.IsNullOrWhiteSpace(cleanGenre))
                tooltipLines.Add($"Жанр: {cleanGenre}");
            if (formatParts.Count > 0)
                tooltipLines.Add(CurrentTrackFormatSummary);

            CurrentTrackDetailsToolTip = tooltipLines.Count > 0
                ? string.Join(Environment.NewLine, tooltipLines)
                : Resources.CoverArtDefaultToolTip;
        }

        private BitmapSource TryDecodeCoverArt(byte[] imageBytes, string trackPath)
        {
            if (imageBytes == null || imageBytes.Length == 0)
                return null;

            try
            {
                using (var stream = new MemoryStream(imageBytes))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = CoverArtDecodePixelWidth;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("CoverArt", $"Повреждённая встроенная обложка в файле \"{trackPath}\".", ex);
                return null;
            }
        }

        private static string ExtractFormatLabel(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return string.Empty;

            try
            {
                string ext = Path.GetExtension(filePath);
                return !string.IsNullOrWhiteSpace(ext)
                    ? ext.TrimStart('.').ToUpperInvariant()
                    : string.Empty;
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }

        private void CancelPendingCoverArtLoad()
        {
            CancellationTokenSource cts = _coverArtCts;
            _coverArtCts = null;
            if (cts == null)
                return;

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        private void ResetTrackDisplay()
        {
            CancelPendingCoverArtLoad();
            _coverArtTrack = null;
            _liveStationName = string.Empty;
            _liveStreamTitle = string.Empty;
            _liveStreamStatusMessage = string.Empty;
            _lastNotifiedLiveStreamTitle = string.Empty;
            _bookmarkResumedTrack = null;
            _bookmarkResumedPosition = null;
            CurrentCoverArt = null;
            _currentCoverArtBytes = null;
            _currentCoverArtKey = string.Empty;
            CurrentCoverAccentSeedColor = null;
            HasCurrentTrack = false;
            CurrentTrackTitle = string.Empty;
            CurrentTrackArtist = string.Empty;
            CurrentTrackAlbum = string.Empty;
            CurrentTrackYear = string.Empty;
            CurrentTrackGenre = string.Empty;
            CurrentTrackSubtitle = string.Empty;
            CurrentTrackFormatSummary = string.Empty;
            CurrentTrackDetailsToolTip = Resources.CoverArtDefaultToolTip;

            TrackInfoText = Resources.DefaultTrackInfo;
            BitRateText = DefaultBitRate;
            KhzText = DefaultKhz;
            StatusText = Resources.StatusNotPlaying;
            ProgressMaximum = 0;
            ResetProgressDisplay();
            UpdateSmtcMediaState();
        }

        private void ResetProgressDisplay()
        {
            ProgressValue = 0;
            CurrentTimeText = DefaultTimeText;
            UpdateSmtcTimeline(TimeSpan.Zero, TimeSpan.FromSeconds(ProgressMaximum), forceUpdate: true);
        }

        private void NotifyPlaybackStateChanged()
        {
            OnPropertyChanged(nameof(PlaybackState));
            OnPropertyChanged(nameof(IsPlaying));
            OnPropertyChanged(nameof(IsPaused));
            OnPropertyChanged(nameof(HasLoadedMedia));
            OnPropertyChanged(nameof(IsLiveStream));
            OnPropertyChanged(nameof(CanSeekCurrentTrack));
            OnPropertyChanged(nameof(EffectiveDynamicAccentSeedColor));
            RaiseCommandsCanExecuteChanged();
            UpdateTrayIconState();
            UpdateSmtcMediaState();
            UpdateSmtcTimeline(forceUpdate: true);
        }

        private void UpdateSmtcMediaState()
        {
            if (_disposed || _smtc == null)
                return;

            bool hasTrackList = CanStartOrNavigatePlayback();
            TrackItem current = _session.CurrentTrack;
            if (current == null)
            {
                _smtc.UpdateMediaState(new SmtcMediaState(
                    playbackState: PlaybackState.Stopped,
                    hasTracks: hasTrackList,
                    hasCurrentTrack: false,
                    canGoNext: hasTrackList,
                    canGoPrevious: hasTrackList,
                    title: string.Empty,
                    artist: string.Empty,
                    albumTitle: string.Empty,
                    genres: Array.Empty<string>(),
                    coverArtBytes: null,
                    coverArtKey: string.Empty));
                return;
            }

            string title;
            string artist;
            string album;
            if (current.IsStream)
            {
                if (!string.IsNullOrWhiteSpace(_liveStreamTitle))
                {
                    IcyMetadataParser.SplitArtistAndTitle(_liveStreamTitle, out string icyArtist, out string icyTitle);
                    title = !string.IsNullOrWhiteSpace(icyTitle) ? icyTitle : _liveStreamTitle;
                    artist = !string.IsNullOrWhiteSpace(icyArtist) ? icyArtist : _liveStationName;
                    album = _liveStationName;
                }
                else
                {
                    title = !string.IsNullOrWhiteSpace(_liveStationName) ? _liveStationName : current.DisplayTitle;
                    artist = "LIVE Radio";
                    album = string.Empty;
                }
            }
            else
            {
                title = !string.IsNullOrWhiteSpace(current.Title) ? current.Title : current.DisplayTitle;
                artist = current.Artist ?? string.Empty;
                album = !string.IsNullOrWhiteSpace(CurrentTrackAlbum) && CurrentTrackAlbum != Resources.TrackDetailsNotAvailable
                    ? CurrentTrackAlbum
                    : (current.Album ?? string.Empty);
            }

            string genreSource = !string.IsNullOrWhiteSpace(CurrentTrackGenre) && CurrentTrackGenre != Resources.TrackDetailsNotAvailable
                ? CurrentTrackGenre
                : (current.Genre ?? string.Empty);
            string[] genres = TrackTagEditData.SplitMultiValueTag(genreSource);

            _smtc.UpdateMediaState(new SmtcMediaState(
                playbackState: _session.State,
                hasTracks: hasTrackList,
                hasCurrentTrack: true,
                canGoNext: hasTrackList,
                canGoPrevious: hasTrackList,
                title: title,
                artist: artist,
                albumTitle: album,
                genres: genres,
                coverArtBytes: _currentCoverArtBytes,
                coverArtKey: _currentCoverArtKey));
        }

        private void UpdateSmtcTimeline(bool forceUpdate)
        {
            if (_disposed || _smtc == null)
                return;

            if (IsLiveStream)
            {
                UpdateSmtcTimeline(TimeSpan.Zero, TimeSpan.Zero, forceUpdate);
                return;
            }

            TimeSpan duration = _audioPlayer.HasMedia && _audioPlayer.Duration > TimeSpan.Zero
                ? _audioPlayer.Duration
                : TimeSpan.FromSeconds(ProgressMaximum);
            TimeSpan position = _audioPlayer.HasMedia
                ? _audioPlayer.Position
                : TimeSpan.FromSeconds(ProgressValue);

            UpdateSmtcTimeline(position, duration, forceUpdate);
        }

        private void UpdateSmtcTimeline(TimeSpan position, TimeSpan duration, bool forceUpdate)
        {
            if (_disposed || _smtc == null)
                return;

            _smtc.UpdateTimeline(new SmtcTimelineState(position, duration, forceUpdate));
        }

        private void Smtc_PlayRequested(object sender, EventArgs e)
        {
            if (!_disposed && PlayCommand.CanExecute(null))
                PlayCommand.Execute(null);
        }

        private void Smtc_PauseRequested(object sender, EventArgs e)
        {
            if (!_disposed && PauseCommand.CanExecute(null))
                PauseCommand.Execute(null);
        }

        private void Smtc_StopRequested(object sender, EventArgs e)
        {
            if (!_disposed && StopCommand.CanExecute(null))
                StopCommand.Execute(null);
        }

        private void Smtc_NextRequested(object sender, EventArgs e)
        {
            if (!_disposed && NextCommand.CanExecute(null))
                NextCommand.Execute(null);
        }

        private void Smtc_PreviousRequested(object sender, EventArgs e)
        {
            if (!_disposed && PreviousCommand.CanExecute(null))
                PreviousCommand.Execute(null);
        }

        private void Smtc_SeekRequested(object sender, TimeSpan position)
        {
            if (!_disposed && CanSeekCurrentTrack)
                SeekTo(position.TotalSeconds);
        }

        private void UpdateTrayIconState()
        {
            if (_disposed || _trayIcon == null)
                return;

            string baseToolTip;
            if (IsLiveStream && _session.CurrentTrack != null)
            {
                string liveText = !string.IsNullOrWhiteSpace(_liveStreamTitle)
                    ? (!string.IsNullOrWhiteSpace(_liveStationName) ? $"{_liveStationName}: {_liveStreamTitle}" : _liveStreamTitle)
                    : (!string.IsNullOrWhiteSpace(_liveStationName) ? _liveStationName : _session.CurrentTrack.DisplayTitle);
                string prefix = IsPlaying ? "▶ LIVE " : (IsPaused ? "⏸ LIVE " : "LIVE ");
                baseToolTip = TrayIconState.TruncateToolTip($"{Resources.AppTitle} — {prefix}{liveText}");
            }
            else
            {
                baseToolTip = TrayIconState.FormatToolTip(Resources.AppTitle, _session.CurrentTrack, _session.State);
            }

            string toolTip = IsSleepTimerActive && !string.IsNullOrWhiteSpace(SleepTimerBadgeText)
                ? TrayIconState.TruncateToolTip($"{baseToolTip} [⏱ {SleepTimerBadgeText}]")
                : baseToolTip;
            var state = new TrayIconState(
                isVisible: true,
                toolTipText: toolTip,
                isWindowHiddenToTray: _isWindowHiddenToTray,
                isPlaying: IsPlaying,
                hasTracks: CanStartOrNavigatePlayback(),
                hasCurrentTrack: _session.CurrentTrack != null,
                isMuted: _isMuted,
                minimizeToTrayEnabled: _minimizeToTray,
                trackNotificationsEnabled: _showTrackNotifications,
                globalHotkeysEnabled: _globalHotkeysEnabled,
                closeToTrayEnabled: _closeToTray,
                windowMode: _windowMode);

            _trayIcon.UpdateState(state);
        }

        private void NotifyTrackChangeIfNeeded(TrackItem track)
        {
            if (_disposed ||
                _trayIcon == null ||
                !_showTrackNotifications ||
                track == null ||
                !_audioPlayer.HasMedia ||
                !_session.IsPlaying)
            {
                return;
            }

            if (ReferenceEquals(_lastNotifiedTrack, track))
                return;

            _lastNotifiedTrack = track;
            string body = TrayIconState.FormatTrackNotificationBody(track);
            if (!string.IsNullOrWhiteSpace(body))
                _trayIcon.ShowTrackNotification(Resources.TrayNotificationNowPlayingTitle, body);
        }

        private void TrayIcon_RestoreWindowRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                RestoreWindowRequested?.Invoke(this, EventArgs.Empty);
        }

        private void TrayIcon_ToggleWindowVisibilityRequested(object sender, EventArgs e)
        {
            if (_disposed)
                return;

            if (_isWindowHiddenToTray)
                RestoreWindowRequested?.Invoke(this, EventArgs.Empty);
            else
                HideToTrayRequested?.Invoke(this, EventArgs.Empty);
        }

        private void TrayIcon_ToggleWindowActivationRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                ToggleWindowActivationRequested?.Invoke(this, EventArgs.Empty);
        }

        private void TrayIcon_PlayPauseRequested(object sender, EventArgs e)
        {
            if (!_disposed && TogglePlayPauseCommand.CanExecute(null))
                TogglePlayPauseCommand.Execute(null);
        }

        private void TrayIcon_PreviousTrackRequested(object sender, EventArgs e)
        {
            if (!_disposed && PreviousCommand.CanExecute(null))
                PreviousCommand.Execute(null);
        }

        private void TrayIcon_NextTrackRequested(object sender, EventArgs e)
        {
            if (!_disposed && NextCommand.CanExecute(null))
                NextCommand.Execute(null);
        }

        private void TrayIcon_StopRequested(object sender, EventArgs e)
        {
            if (!_disposed && StopCommand.CanExecute(null))
                StopCommand.Execute(null);
        }

        private void TrayIcon_ToggleMuteRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                ToggleMuteCommand.Execute(null);
        }

        private void TrayIcon_ToggleMinimizeToTrayRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                MinimizeToTray = !MinimizeToTray;
        }

        private void TrayIcon_ToggleCloseToTrayRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                CloseToTray = !CloseToTray;
        }

        private void TrayIcon_WindowModeRequested(object sender, WindowViewMode mode)
        {
            if (_disposed)
                return;

            WindowMode = mode;
            if (_isWindowHiddenToTray)
                RestoreWindowRequested?.Invoke(this, EventArgs.Empty);
        }

        private void TrayIcon_ToggleTrackNotificationsRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                ShowTrackNotifications = !ShowTrackNotifications;
        }

        private void TrayIcon_ToggleGlobalHotkeysRequested(object sender, EventArgs e)
        {
            if (!_disposed && IsGlobalHotkeysAvailable)
                GlobalHotkeysEnabled = !GlobalHotkeysEnabled;
        }

        private void TrayIcon_ExitRequested(object sender, EventArgs e)
        {
            if (!_disposed)
                ExitRequested?.Invoke(this, EventArgs.Empty);
        }

        private void ApplyGlobalHotkeysEnabled(bool enabled)
        {
            if (_disposed)
                return;

            bool serviceMatches = _globalHotkeys == null || _globalHotkeys.IsEnabled == enabled;
            if (_globalHotkeysEnabled == enabled && serviceMatches)
                return;

            _globalHotkeysEnabled = enabled;
            _globalHotkeysRegistrationResult = _globalHotkeys != null
                ? (_globalHotkeys.SetEnabled(enabled) ?? GlobalHotkeyRegistrationResult.Disabled)
                : GlobalHotkeyRegistrationResult.Disabled;

            OnPropertyChanged(nameof(GlobalHotkeysEnabled));
            OnPropertyChanged(nameof(GlobalHotkeysRegistrationResult));
            OnPropertyChanged(nameof(HasGlobalHotkeyConflicts));
            OnPropertyChanged(nameof(GlobalHotkeysStatusText));
            OnPropertyChanged(nameof(GlobalHotkeysToolTip));
            UpdateTrayIconState();
        }

        private void GlobalHotkeys_HotkeyPressed(object sender, GlobalHotkeyPressedEventArgs e)
        {
            if (_disposed || e == null || !_globalHotkeysEnabled)
                return;

            switch (e.Action)
            {
                case GlobalHotkeyAction.PlayPause:
                    if (TogglePlayPauseCommand.CanExecute(null))
                        TogglePlayPauseCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.NextTrack:
                    if (NextCommand.CanExecute(null))
                        NextCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.PreviousTrack:
                    if (PreviousCommand.CanExecute(null))
                        PreviousCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.Stop:
                    if (StopCommand.CanExecute(null))
                        StopCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.VolumeUp:
                    VolumeUpCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.VolumeDown:
                    VolumeDownCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.ToggleMute:
                    ToggleMuteCommand.Execute(null);
                    break;
                case GlobalHotkeyAction.ToggleWindowVisibility:
                    ToggleWindowActivationRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }

        private void RaiseCommandsCanExecuteChanged()
        {
            CommandManager.InvalidateRequerySuggested();
        }

        private void AudioPlayer_MediaOpened(object sender, EventArgs e)
        {
            if (_disposed) return;

            OnPropertyChanged(nameof(HasLoadedMedia));
            OnPropertyChanged(nameof(IsLiveStream));
            OnPropertyChanged(nameof(CanSeekCurrentTrack));
            RaiseCommandsCanExecuteChanged();

            if (IsLiveStream)
            {
                _pendingRestorePositionSeconds = null;
                ProgressMaximum = 0;
                ProgressValue = 0;
                CurrentTimeText = DefaultTimeText;
                StatusText = "LIVE • 00:00";
                UpdateSmtcTimeline(TimeSpan.Zero, TimeSpan.Zero, forceUpdate: true);
                return;
            }

            if (_audioPlayer.Duration <= TimeSpan.Zero)
            {
                _pendingRestorePositionSeconds = null;
                return;
            }

            double durationSeconds = _audioPlayer.Duration.TotalSeconds;
            ProgressMaximum = durationSeconds;

            double? targetRestoreSeconds = _pendingRestorePositionSeconds;
            bool isAutoBookmarkResume = false;
            _pendingRestorePositionSeconds = null;

            TrackItem currentTrack = _session.CurrentTrack;
            if (!targetRestoreSeconds.HasValue &&
                _autoBookmarksEnabled &&
                currentTrack != null &&
                TryGetEligibleBookmarkSeconds(currentTrack.Path, _audioPlayer.Duration, out double bookmarkedSec))
            {
                targetRestoreSeconds = bookmarkedSec;
                isAutoBookmarkResume = true;
            }

            if (targetRestoreSeconds.HasValue)
            {
                double requestedSeconds = targetRestoreSeconds.Value;
                double appliedSeconds = (!double.IsNaN(requestedSeconds) &&
                                         !double.IsInfinity(requestedSeconds) &&
                                         requestedSeconds > 0.0 &&
                                         requestedSeconds < durationSeconds)
                    ? requestedSeconds
                    : 0.0;

                ProgressValue = appliedSeconds;
                if (isAutoBookmarkResume && appliedSeconds > 0.0)
                {
                    _bookmarkResumedTrack = currentTrack;
                    _bookmarkResumedPosition = TimeSpan.FromSeconds(appliedSeconds);
                    StatusText = $"Возобновлено с {DurationFormatter.Format(_bookmarkResumedPosition.Value)}";
                }
                else
                {
                    StatusText = string.Format("{0} / {1}",
                        DurationFormatter.Format(TimeSpan.FromSeconds(appliedSeconds)),
                        DurationFormatter.Format(_audioPlayer.Duration));
                }

                if (appliedSeconds > 0.0)
                    _audioPlayer.Position = TimeSpan.FromSeconds(appliedSeconds);

                return;
            }

            ProgressValue = 0;
        }

        private void AudioPlayer_MediaEnded(object sender, EventArgs e)
        {
            if (_disposed || !_session.IsPlaying) return;

            TrackItem finishedTrack = _session.CurrentTrack;
            if (finishedTrack != null)
                ClearBookmarkForPath(finishedTrack.Path);

            _pendingRestorePositionSeconds = null;
            _isDraggingProgress = false;
            _seekTrack = null;

            if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack ||
                (_sleepTimerFadeTriggered && _sleepTimerMode == SleepTimerMode.Countdown))
            {
                ExecuteSleepTimerExpiration(fromTrackEnd: true);
                return;
            }

            IReadOnlyList<TrackItem> candidates = _session.GetAutoAdvanceCandidates();
            if (candidates.Count == 0)
            {
                ApplyTransition(_session.HandleMediaEnded());
                NotifyQueueStateChanged();
                return;
            }

            _isAutoAdvancing = true;
            _lastAutoAdvanceError = null;
            try
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    TrackItem candidate = candidates[i];
                    if (candidate == null || (!_session.IsQueued(candidate) && _session.PlayList.IndexOf(candidate) < 0))
                        continue;

                    _autoAdvancingCandidateTrack = candidate;
                    _crossfadeTriggeredForCurrentPlay = false;
                    InvalidatePreloadedNextTrack();
                    ProgressMaximum = 0;
                    ResetProgressDisplay();

                    _audioPlayer.Load(candidate.Path, candidate.GetReplayGainInfo());
                    if (!_audioPlayer.HasMedia)
                        continue;

                    BackfillReplayGainForCurrentTrackIfNeeded(candidate);
                    _session.CommitAutoAdvance(candidate);
                    _autoAdvancingCandidateTrack = null;
                    NotifyQueueStateChanged();

                    UpdateTrackDisplay(candidate);
                    _audioPlayer.Play();

                    if (_audioPlayer.HasMedia && _session.IsPlaying)
                    {
                        NotifyTrackChangeIfNeeded(candidate);
                        NotifyPlaybackStateChanged();
                        ScrollToTrackRequested?.Invoke(this, candidate);
                        return;
                    }
                }

                _autoAdvancingCandidateTrack = null;
                _session.HandleMediaFailed();
                ResetTrackDisplay();
                if (!string.IsNullOrWhiteSpace(_lastAutoAdvanceError))
                    StatusText = string.Format(Resources.StatusTrackErrorFormat, _lastAutoAdvanceError);
                NotifyPlaybackStateChanged();
            }
            finally
            {
                _isAutoAdvancing = false;
                _autoAdvancingCandidateTrack = null;
                _lastAutoAdvanceError = null;
            }
        }

        private void AudioPlayer_MediaFailed(object sender, MediaErrorEventArgs e)
        {
            if (_disposed) return;

            _pendingRestorePositionSeconds = null;
            _isDraggingProgress = false;
            _seekTrack = null;

            if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack)
            {
                ExecuteSleepTimerExpiration(fromTrackEnd: true);
                return;
            }

            TrackItem failedTrack = _autoAdvancingCandidateTrack ?? _session.CurrentTrack;
            string trackContext = failedTrack != null
                ? $"{failedTrack.DisplayTitle} ({failedTrack.Path}): {e.Message}"
                : e.Message;
            _errorLog?.LogError("MediaFailed", trackContext);

            if (_isAutoAdvancing)
            {
                _lastAutoAdvanceError = e.Message;
                StatusText = string.Format(Resources.StatusTrackErrorFormat, e.Message);
                NotifyPlaybackStateChanged();
                return;
            }

            _lastNotifiedTrack = null;
            _session.HandleMediaFailed();
            ProgressMaximum = 0;
            ResetProgressDisplay();

            StatusText = Resources.StatusNotPlaying;
            NotifyPlaybackStateChanged();

            _dialogService.ShowWarning(e.Message);
        }

        private void AudioPlayer_PositionChanged(object sender, PlaybackPositionEventArgs e)
        {
            if (_disposed || _isReloadingActiveTrackForTagEdit) return;

            if (_audioPlayer.HasMedia && IsLiveStream)
            {
                ProgressMaximum = 0;
                ProgressValue = 0;
                CurrentTimeText = DurationFormatter.Format(e.Position);
                StatusText = !string.IsNullOrWhiteSpace(_liveStreamStatusMessage)
                    ? _liveStreamStatusMessage
                    : $"LIVE • {CurrentTimeText}";
                return;
            }

            if (_audioPlayer.HasMedia && e.Duration > TimeSpan.Zero)
            {
                if (!_isDraggingProgress)
                {
                    ProgressMaximum = e.Duration.TotalSeconds;
                    ProgressValue = e.Position.TotalSeconds;

                    bool keepBookmarkResumeBanner = ReferenceEquals(_bookmarkResumedTrack, _session.CurrentTrack) &&
                                                    _bookmarkResumedPosition.HasValue &&
                                                    Math.Abs((e.Position - _bookmarkResumedPosition.Value).TotalSeconds) < 2.0;
                    if (!keepBookmarkResumeBanner)
                    {
                        _bookmarkResumedTrack = null;
                        _bookmarkResumedPosition = null;
                        StatusText = string.Format("{0} / {1}",
                            DurationFormatter.Format(e.Position),
                            DurationFormatter.Format(e.Duration));
                    }
                }

                UpdateSmtcTimeline(e.Position, e.Duration, forceUpdate: false);
                MaybeUpdatePeriodicBookmark(e.Position, e.Duration);
                TryTriggerAutomaticCrossfade(e.Position, e.Duration);
                TryPreloadNextTrackForGapless(e.Position, e.Duration);
            }
            else if (!_audioPlayer.HasMedia)
            {
                StatusText = Resources.StatusNoFileSelected;
            }
        }

        private void AudioPlayer_StreamMetadataChanged(object sender, StreamMetadataEventArgs e)
        {
            if (_disposed || e == null)
                return;

            TrackItem current = _session.CurrentTrack;
            if (current == null || !current.IsStream)
                return;

            if (!string.IsNullOrWhiteSpace(e.StationName))
            {
                _liveStationName = e.StationName;
                current.StationName = e.StationName;
            }

            if (e.BitRateKbps > 0)
            {
                string br = e.BitRateKbps.ToString(System.Globalization.CultureInfo.InvariantCulture);
                current.BitRate = br;
                BitRateText = br;
            }

            if (!string.IsNullOrWhiteSpace(e.Genre))
                current.Genre = e.Genre;

            _liveStreamStatusMessage = e.StatusMessage ?? string.Empty;

            bool streamTitleChanged = !string.IsNullOrWhiteSpace(e.StreamTitle) &&
                                      !string.Equals(_liveStreamTitle, e.StreamTitle, StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(e.StreamTitle))
                _liveStreamTitle = e.StreamTitle;

            string stationLabel = !string.IsNullOrWhiteSpace(_liveStationName) ? _liveStationName : current.DisplayTitle;
            if (!string.IsNullOrWhiteSpace(_liveStreamTitle))
            {
                TrackInfoText = !string.IsNullOrWhiteSpace(stationLabel)
                    ? $"{stationLabel} — {_liveStreamTitle} (LIVE)"
                    : $"{_liveStreamTitle} (LIVE)";
                CurrentTrackTitle = !string.IsNullOrWhiteSpace(e.Title) ? e.Title : _liveStreamTitle;
                CurrentTrackArtist = !string.IsNullOrWhiteSpace(e.Artist) ? e.Artist : stationLabel;
                CurrentTrackAlbum = stationLabel;
            }
            else
            {
                TrackInfoText = $"{stationLabel} (LIVE)";
                CurrentTrackTitle = stationLabel;
                CurrentTrackArtist = "LIVE Radio";
                CurrentTrackAlbum = Resources.TrackDetailsNotAvailable;
            }

            CurrentTrackGenre = !string.IsNullOrWhiteSpace(e.Genre) ? e.Genre : Resources.TrackDetailsNotAvailable;
            var subtitleParts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(stationLabel) && !string.Equals(CurrentTrackTitle, stationLabel, StringComparison.OrdinalIgnoreCase))
                subtitleParts.Add(stationLabel);
            if (!string.IsNullOrWhiteSpace(e.Genre))
                subtitleParts.Add(e.Genre);
            CurrentTrackSubtitle = string.Join(" • ", subtitleParts);

            var fmtParts = new List<string>(3) { !string.IsNullOrWhiteSpace(e.FormatName) ? e.FormatName : "STREAM" };
            if (e.BitRateKbps > 0)
                fmtParts.Add($"{e.BitRateKbps} kbps");
            fmtParts.Add(TrackItem.LiveDurationLabel);
            CurrentTrackFormatSummary = string.Join(" • ", fmtParts);
            CurrentTrackDetailsToolTip = $"{TrackInfoText}{Environment.NewLine}{CurrentTrackFormatSummary}{Environment.NewLine}{current.Path}";

            if (!string.IsNullOrWhiteSpace(_liveStreamStatusMessage))
                StatusText = _liveStreamStatusMessage;

            UpdateTrayIconState();
            UpdateSmtcMediaState();

            if (streamTitleChanged &&
                _trayIcon != null &&
                _showTrackNotifications &&
                IsPlaying &&
                !string.Equals(_lastNotifiedLiveStreamTitle, _liveStreamTitle, StringComparison.Ordinal))
            {
                _lastNotifiedLiveStreamTitle = _liveStreamTitle;
                string body = !string.IsNullOrWhiteSpace(stationLabel)
                    ? $"{_liveStreamTitle}{Environment.NewLine}{stationLabel} (LIVE)"
                    : $"{_liveStreamTitle} (LIVE)";
                _trayIcon.ShowTrackNotification(Resources.TrayNotificationNowPlayingTitle, body);
            }
        }

        private void TryTriggerAutomaticCrossfade(TimeSpan position, TimeSpan duration)
        {
            if (_disposed ||
                IsLiveStream ||
                _crossfadeDurationSeconds <= 0 ||
                !_audioPlayer.SupportsCrossfade ||
                !_session.IsPlaying ||
                _isDraggingProgress ||
                _isAutoAdvancing ||
                _isReloadingActiveTrackForTagEdit ||
                _crossfadeTriggeredForCurrentPlay ||
                _sleepTimerMode == SleepTimerMode.AfterCurrentTrack ||
                _sleepTimerFadeTriggered)
            {
                return;
            }

            double totalSeconds = duration.TotalSeconds;
            if (totalSeconds < CrossfadePresets.MinTrackDurationSecondsForCrossfade)
                return;

            double maxAllowedOverlapSeconds = totalSeconds * CrossfadePresets.MaxTrackOverlapFraction;
            double effectiveOverlapSeconds = Math.Min(_crossfadeDurationSeconds, maxAllowedOverlapSeconds);
            if (effectiveOverlapSeconds <= 0.1)
                return;

            double remainingSeconds = (duration - position).TotalSeconds;
            if (remainingSeconds <= 0.0 || remainingSeconds > effectiveOverlapSeconds)
                return;

            if (!_session.HasNextTrackForAutoAdvance())
                return;

            IReadOnlyList<TrackItem> candidates = _session.GetAutoAdvanceCandidates();
            if (candidates.Count == 0)
                return;

            _crossfadeTriggeredForCurrentPlay = true;
            int crossfadeMs = Math.Max(100, (int)Math.Round(Math.Min(remainingSeconds, effectiveOverlapSeconds) * 1000.0));

            _isAutoAdvancing = true;
            try
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    TrackItem candidate = candidates[i];
                    if (candidate == null || string.IsNullOrWhiteSpace(candidate.Path) || candidate.IsStream)
                        continue;

                    if (_audioPlayer.TryCrossfadeTo(candidate.Path, crossfadeMs, candidate.GetReplayGainInfo(), out string errorMessage))
                    {
                        TrackItem previousTrack = _session.CurrentTrack;
                        if (previousTrack != null)
                            ClearBookmarkForPath(previousTrack.Path);

                        _pendingRestorePositionSeconds = null;
                        _isDraggingProgress = false;
                        _seekTrack = null;
                        _crossfadeTriggeredForCurrentPlay = false;
                        InvalidatePreloadedNextTrack();

                        _session.CommitAutoAdvance(candidate);
                        BackfillReplayGainForCurrentTrackIfNeeded(candidate);
                        NotifyQueueStateChanged();
                        UpdateTrackDisplay(candidate);
                        NotifyTrackChangeIfNeeded(candidate);
                        NotifyPlaybackStateChanged();
                        ScrollToTrackRequested?.Invoke(this, candidate);
                        return;
                    }

                    string errText = string.IsNullOrWhiteSpace(errorMessage)
                        ? "Не удалось открыть трек для кроссфейда."
                        : errorMessage;
                    _errorLog?.LogError("Crossfade", $"{candidate.DisplayTitle} ({candidate.Path}): {errText}");
                }
            }
            finally
            {
                _isAutoAdvancing = false;
            }
        }

        private void Tracks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (!IsFiltering &&
                e.Action == NotifyCollectionChangedAction.Move &&
                _filteredTracks.Count == _playList.Tracks.Count &&
                e.OldStartingIndex >= 0 &&
                e.OldStartingIndex < _filteredTracks.Count &&
                e.NewStartingIndex >= 0 &&
                e.NewStartingIndex < _filteredTracks.Count)
            {
                _filteredTracks.Move(e.OldStartingIndex, e.NewStartingIndex);
            }
            else
            {
                RebuildFilteredTracks();
            }

            PruneRemovedFromSelection();
            OnPropertyChanged(nameof(TotalTracks));
            OnPropertyChanged(nameof(PlaylistHeaderText));
            RaiseCommandsCanExecuteChanged();
            UpdateTrayIconState();
            UpdateSmtcMediaState();
        }

        private void RebuildFilteredTracks()
        {
            string trimmedQuery = (_searchQuery ?? string.Empty).Trim();
            bool filtering = trimmedQuery.Length > 0;

            var desired = new List<TrackItem>(_playList.Tracks.Count);
            foreach (TrackItem item in _playList.Tracks)
            {
                if (!filtering || MatchesSearchQuery(item, trimmedQuery))
                    desired.Add(item);
            }

            if (AreSameSequence(_filteredTracks, desired))
                return;

            _filteredTracks.ReplaceAll(desired);
        }

        private static bool MatchesSearchQuery(TrackItem track, string trimmedQuery)
        {
            if (track == null)
                return false;

            if (ContainsIgnoreCase(track.DisplayTitle, trimmedQuery) ||
                ContainsIgnoreCase(track.Title, trimmedQuery) ||
                ContainsIgnoreCase(track.Artist, trimmedQuery) ||
                ContainsIgnoreCase(track.Album, trimmedQuery) ||
                ContainsIgnoreCase(track.Genre, trimmedQuery))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(track.Path))
            {
                try
                {
                    string fileName = Path.GetFileName(track.Path);
                    if (ContainsIgnoreCase(fileName, trimmedQuery))
                        return true;
                }
                catch (ArgumentException)
                {
                }
            }

            return false;
        }

        private static bool ContainsIgnoreCase(string source, string query) =>
            !string.IsNullOrEmpty(source) &&
            source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        private void PruneHiddenFromSelection(bool raiseSyncRequest)
        {
            if (_selectedTracks.Count == 0 && _selectedTrack == null)
                return;

            var visibleSet = new HashSet<TrackItem>(_filteredTracks, ReferenceEqualityComparer<TrackItem>.Instance);
            var surviving = new List<TrackItem>();
            foreach (TrackItem item in _selectedTracks)
            {
                if (visibleSet.Contains(item))
                    surviving.Add(item);
            }

            TrackItem nextPrimary = surviving.Count > 0 ? surviving[0] : null;
            SetSelectionInternal(surviving, primaryOverride: nextPrimary, raiseSyncRequest: raiseSyncRequest, forceSync: raiseSyncRequest);
        }

        private void PruneRemovedFromSelection()
        {
            if (_selectedTracks.Count == 0 && _selectedTrack == null)
                return;

            List<TrackItem> surviving = NormalizeSelection(_selectedTracks);
            TrackItem nextPrimary = surviving.Count > 0 ? surviving[0] : null;
            SetSelectionInternal(surviving, primaryOverride: nextPrimary, raiseSyncRequest: false);
        }

        private List<TrackItem> NormalizeSelection(IEnumerable<TrackItem> tracks)
        {
            var result = new List<TrackItem>();
            if (tracks == null || _playList.Tracks.Count == 0)
                return result;

            var requested = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            foreach (TrackItem track in tracks)
            {
                if (track != null)
                    requested.Add(track);
            }

            if (requested.Count == 0)
                return result;

            foreach (TrackItem item in _playList.Tracks)
            {
                if (requested.Contains(item))
                    result.Add(item);
            }

            return result;
        }

        private void SetSelectionInternal(
            IReadOnlyList<TrackItem> nextTracks,
            TrackItem primaryOverride,
            bool raiseSyncRequest,
            bool forceSync = false)
        {
            bool primaryChanged = !ReferenceEquals(_selectedTrack, primaryOverride);
            bool listChanged = !AreSameSequence(_selectedTracks, nextTracks);

            if (primaryChanged || listChanged)
            {
                _selectedTrack = primaryOverride;
                _selectedTracks.Clear();
                if (nextTracks != null)
                    _selectedTracks.AddRange(nextTracks);

                if (primaryChanged)
                {
                    OnPropertyChanged(nameof(SelectedTrack));
                    OnPropertyChanged(nameof(ShowResetSelectedTrackBookmark));
                }

                if (listChanged)
                {
                    OnPropertyChanged(nameof(SelectedTracks));
                    OnPropertyChanged(nameof(SelectedTrackCount));
                    OnPropertyChanged(nameof(PlaylistHeaderText));
                    OnPropertyChanged(nameof(RemoveButtonToolTip));
                    OnPropertyChanged(nameof(QueueSelectedTrackMenuHeader));
                    OnPropertyChanged(nameof(ShowResetSelectedTrackBookmark));
                }

                RaiseCommandsCanExecuteChanged();
            }

            if (raiseSyncRequest && (primaryChanged || listChanged || forceSync))
                SelectionSyncRequested?.Invoke(this, EventArgs.Empty);
        }

        // ── Вкладки плейлистов (Этап 3) ──────────────────────────────────────────────

        public PlaylistTabViewModel CreatePlaylistTab(string name = null, IEnumerable<TrackItem> initialTracks = null, bool selectTab = true)
        {
            string resolvedName = string.IsNullOrWhiteSpace(name)
                ? GenerateNextPlaylistTabName()
                : PlaylistTabState.NormalizeTabName(name, GenerateNextPlaylistTabName());

            var list = new PlayList();
            if (initialTracks != null)
                list.AddTracks(initialTracks);

            var tab = new PlaylistTabViewModel(Guid.NewGuid().ToString("N"), resolvedName, list);
            _playlistTabs.Add(tab);
            UpdateTabsCanCloseState();
            _hasUserModifiedPlaylist = true;

            if (selectTab)
                SelectPlaylistTab(tab);

            RaiseCommandsCanExecuteChanged();
            return tab;
        }

        public void SelectPlaylistTab(PlaylistTabViewModel tab)
        {
            if (tab == null || ReferenceEquals(_activeTab, tab) || !_playlistTabs.Contains(tab))
                return;

            if (_activeTab != null)
            {
                ((INotifyCollectionChanged)_activeTab.PlayList.Tracks).CollectionChanged -= Tracks_CollectionChanged;
                _activeTab.IsSelected = false;
            }

            _activeTab = tab;
            _activeTab.IsSelected = true;
            ((INotifyCollectionChanged)_activeTab.PlayList.Tracks).CollectionChanged += Tracks_CollectionChanged;

            RebuildFilteredTracks();
            SetSelectionInternal(Array.Empty<TrackItem>(), primaryOverride: null, raiseSyncRequest: true, forceSync: true);
            OnPropertyChanged(nameof(ActiveTab));
            OnPropertyChanged(nameof(Tracks));
            OnPropertyChanged(nameof(TotalTracks));
            OnPropertyChanged(nameof(PlaylistHeaderText));
            NotifySortHeadersChanged();
            RaiseCommandsCanExecuteChanged();
        }

        public void RenamePlaylistTab(PlaylistTabViewModel tab, string newNameOverride = null)
        {
            if (tab == null || !_playlistTabs.Contains(tab))
                return;

            string targetName = newNameOverride;
            if (targetName == null)
            {
                targetName = _dialogService.PromptText(
                    "Переименовать вкладку",
                    "Введите новое название плейлиста:",
                    tab.Name,
                    input => string.IsNullOrWhiteSpace(input) ? "Название вкладки не может быть пустым." : null);
            }

            if (string.IsNullOrWhiteSpace(targetName))
                return;

            tab.Name = targetName;
            _hasUserModifiedPlaylist = true;
        }

        public PlaylistTabViewModel DuplicatePlaylistTab(PlaylistTabViewModel sourceTab)
        {
            if (sourceTab == null || !_playlistTabs.Contains(sourceTab))
                return null;

            string copyName = PlaylistTabState.NormalizeTabName($"{sourceTab.Name} (копия)", GenerateNextPlaylistTabName());
            return CreatePlaylistTab(copyName, sourceTab.PlayList.CreatePersistenceSnapshot(), selectTab: true);
        }

        public bool ClosePlaylistTab(PlaylistTabViewModel tab)
        {
            if (tab == null || _playlistTabs.Count <= 1)
                return false;

            int index = _playlistTabs.IndexOf(tab);
            if (index < 0)
                return false;

            bool closingActive = ReferenceEquals(tab, _activeTab);
            bool closingPlaying = ReferenceEquals(tab, _playingTab);

            _session.RemoveQueueEntriesForPlayList(tab.PlayList);

            PlaylistTabViewModel fallbackTab = index > 0 ? _playlistTabs[index - 1] : _playlistTabs[index + 1];

            if (closingActive)
                SelectPlaylistTab(fallbackTab);

            if (closingPlaying)
            {
                SaveCurrentTrackBookmarkIfEligible();
                if (_sleepTimerMode == SleepTimerMode.AfterCurrentTrack)
                    CancelSleepTimer();

                SetPlayingTab(fallbackTab, stopAndClearCurrent: true);
            }
            else if (_session.IsPlayingQueuedTrack && _session.CurrentTrack != null && tab.PlayList.IndexOf(_session.CurrentTrack) >= 0)
            {
                ApplyTransition(_session.Stop());
            }

            _playlistTabs.Remove(tab);
            UpdateTabsCanCloseState();
            _hasUserModifiedPlaylist = true;
            NotifyQueueStateChanged();
            RaiseCommandsCanExecuteChanged();
            return true;
        }

        private void ApplyLoadedPlaylistTabs(PlaylistTabsLoadResult tabsResult, SessionState loadedSession)
        {
            if (tabsResult == null || tabsResult.Tabs.Count == 0)
                return;

            // Если в дефолтной вкладке только одна вкладка и нет дополнительных — заполняем исходный _session.PlayList напрямую.
            PlaylistTabState firstState = tabsResult.Tabs[0];
            _playingTab.PlayList.ReplaceAll(firstState.Tracks);
            _playingTab.Name = firstState.Name;

            // Синхронизируем id первой вкладки, создав чистую коллекцию вкладок при необходимости.
            if (!string.Equals(_playingTab.Id, firstState.Id, StringComparison.OrdinalIgnoreCase) || tabsResult.Tabs.Count > 1)
            {
                ((INotifyCollectionChanged)_activeTab.PlayList.Tracks).CollectionChanged -= Tracks_CollectionChanged;
                _playlistTabs.Clear();

                PlayList existingList = _session.PlayList;
                var firstTab = new PlaylistTabViewModel(firstState.Id, firstState.Name, existingList);
                _playlistTabs.Add(firstTab);

                for (int i = 1; i < tabsResult.Tabs.Count; i++)
                {
                    PlaylistTabState tabState = tabsResult.Tabs[i];
                    var tabList = new PlayList();
                    tabList.ReplaceAll(tabState.Tracks);
                    _playlistTabs.Add(new PlaylistTabViewModel(tabState.Id, tabState.Name, tabList));
                }

                PlaylistTabViewModel targetActive = _playlistTabs.FirstOrDefault(
                    t => string.Equals(t.Id, tabsResult.ActiveTabId, StringComparison.OrdinalIgnoreCase)) ?? _playlistTabs[0];

                PlaylistTabViewModel targetPlaying = !string.IsNullOrWhiteSpace(loadedSession?.PlayingTabId)
                    ? (_playlistTabs.FirstOrDefault(t => string.Equals(t.Id, loadedSession.PlayingTabId, StringComparison.OrdinalIgnoreCase)) ?? targetActive)
                    : targetActive;

                _activeTab = targetActive;
                _activeTab.IsSelected = true;
                ((INotifyCollectionChanged)_activeTab.PlayList.Tracks).CollectionChanged += Tracks_CollectionChanged;

                _playingTab = targetPlaying;
                foreach (PlaylistTabViewModel item in _playlistTabs)
                    item.IsPlayingTab = ReferenceEquals(item, _playingTab);

                _session.SetPlayList(_playingTab.PlayList, stopAndClearCurrent: true);
                UpdateTabsCanCloseState();

                RebuildFilteredTracks();
                OnPropertyChanged(nameof(ActiveTab));
                OnPropertyChanged(nameof(PlayingTab));
                OnPropertyChanged(nameof(Tracks));
                OnPropertyChanged(nameof(TotalTracks));
                OnPropertyChanged(nameof(PlaylistHeaderText));
                NotifySortHeadersChanged();
                RaiseCommandsCanExecuteChanged();
            }
            else
            {
                ApplyTransition(_session.LoadTracks(firstState.Tracks));
            }
        }

        private PlaylistTabsSnapshot CreatePlaylistTabsSnapshot()
        {
            var states = _playlistTabs.Select(t => t.CreatePersistenceState()).ToList();
            return new PlaylistTabsSnapshot(_activeTab?.Id, states);
        }

        private void SetPlayingTab(PlaylistTabViewModel tab, bool stopAndClearCurrent = false)
        {
            if (tab == null)
                return;

            if (_playingTab != null)
                _playingTab.IsPlayingTab = false;

            _playingTab = tab;
            _playingTab.IsPlayingTab = true;
            OnPropertyChanged(nameof(PlayingTab));

            PlaybackTransition transition = _session.SetPlayList(_playingTab.PlayList, stopAndClearCurrent);
            if (stopAndClearCurrent && !ReferenceEquals(transition, PlaybackTransition.None))
                ApplyTransition(transition);
        }

        private void EnsurePlayingTabHasTracksForStart()
        {
            if (_session.CurrentTrack == null &&
                _playingTab.PlayList.Tracks.Count == 0 &&
                _activeTab.PlayList.Tracks.Count > 0)
            {
                SetPlayingTab(_activeTab);
            }
        }

        private bool CanStartOrNavigatePlayback() =>
            (_playingTab?.PlayList.Tracks.Count ?? 0) > 0 ||
            (_activeTab?.PlayList.Tracks.Count ?? 0) > 0 ||
            _session.QueueCount > 0;

        private void UpdateTabsCanCloseState()
        {
            bool canClose = _playlistTabs.Count > 1;
            foreach (PlaylistTabViewModel tab in _playlistTabs)
                tab.CanClose = canClose;
        }

        private string GenerateNextPlaylistTabName()
        {
            int index = _playlistTabs.Count + 1;
            while (_playlistTabs.Any(t => string.Equals(t.Name, $"Плейлист {index}", StringComparison.OrdinalIgnoreCase)))
                index++;

            return $"Плейлист {index}";
        }

        // ── Очередь «Играть следующим» (Этап 3) ─────────────────────────────────────

        public void ToggleQueueSelectedTracks()
        {
            List<TrackItem> targets = NormalizeSelection(_selectedTracks);
            if (targets.Count == 0 && SelectedTrack != null && _playList.IndexOf(SelectedTrack) >= 0)
                targets.Add(SelectedTrack);

            if (targets.Count == 0)
                return;

            if (AreAllTracksQueued(targets))
                _session.RemoveFromQueue(targets);
            else
                _session.EnqueueNext(targets, _activeTab.PlayList);

            NotifyQueueStateChanged();
        }

        public void ClearQueue()
        {
            if (_session.ClearQueue() > 0)
                NotifyQueueStateChanged();
        }

        private bool AreAllSelectedTracksQueued()
        {
            if (_selectedTracks.Count > 0)
                return AreAllTracksQueued(_selectedTracks);

            return SelectedTrack != null && _session.IsQueued(SelectedTrack);
        }

        private bool AreAllTracksQueued(IEnumerable<TrackItem> tracks)
        {
            bool any = false;
            foreach (TrackItem item in tracks)
            {
                if (item == null) continue;
                any = true;
                if (!_session.IsQueued(item))
                    return false;
            }

            return any;
        }

        private void AudioPlayer_GaplessTransitioned(object sender, GaplessTransitionEventArgs e)
        {
            if (_disposed || e == null)
                return;

            TrackItem previousTrack = _session.CurrentTrack;
            TrackItem nextTrack = _preloadedNextTrack;
            if (nextTrack == null ||
                (!string.IsNullOrWhiteSpace(e.NextFilePath) &&
                 !string.Equals(nextTrack.Path, e.NextFilePath, StringComparison.OrdinalIgnoreCase)))
            {
                IReadOnlyList<TrackItem> candidates = _session.GetAutoAdvanceCandidates();
                nextTrack = candidates.FirstOrDefault(c =>
                    c != null && string.Equals(c.Path, e.NextFilePath, StringComparison.OrdinalIgnoreCase));
            }

            _preloadedNextTrack = null;
            _preloadAttemptedForCurrentPlay = false;
            _crossfadeTriggeredForCurrentPlay = false;

            if (nextTrack == null)
                return;

            if (previousTrack != null)
                ClearBookmarkForPath(previousTrack.Path);

            _pendingRestorePositionSeconds = null;
            _isDraggingProgress = false;
            _seekTrack = null;

            _session.CommitAutoAdvance(nextTrack);
            BackfillReplayGainForCurrentTrackIfNeeded(nextTrack);
            NotifyQueueStateChanged();
            UpdateTrackDisplay(nextTrack);
            NotifyTrackChangeIfNeeded(nextTrack);
            NotifyPlaybackStateChanged();
            ScrollToTrackRequested?.Invoke(this, nextTrack);
        }

        private void AudioPlayer_OutputDeviceFallback(object sender, OutputDeviceFallbackEventArgs e)
        {
            if (_disposed || e == null)
                return;

            if (!string.IsNullOrWhiteSpace(e.Message))
            {
                _errorLog?.LogError("AudioOutput", e.Message);
                StatusText = e.Message;
            }

            OnPropertyChanged(nameof(ActiveOutputInfo));
        }

        private void TryPreloadNextTrackForGapless(TimeSpan position, TimeSpan duration)
        {
            if (_disposed ||
                IsLiveStream ||
                !_gaplessPlaybackEnabled ||
                _crossfadeDurationSeconds > 0 ||
                !_audioPlayer.SupportsGapless ||
                !_session.IsPlaying ||
                _isDraggingProgress ||
                _isAutoAdvancing ||
                _isReloadingActiveTrackForTagEdit ||
                _preloadAttemptedForCurrentPlay ||
                _isPreloadingNextTrack ||
                _sleepTimerMode == SleepTimerMode.AfterCurrentTrack ||
                _sleepTimerFadeTriggered)
            {
                return;
            }

            double remainingSeconds = (duration - position).TotalSeconds;
            if (remainingSeconds <= 0.1 || remainingSeconds > GaplessPreloadLeadSeconds)
                return;

            if (!_session.HasNextTrackForAutoAdvance())
                return;

            IReadOnlyList<TrackItem> candidates = _session.GetAutoAdvanceCandidates();
            TrackItem candidate = candidates.FirstOrDefault(c => c != null && !string.IsNullOrWhiteSpace(c.Path) && !c.IsStream);
            if (candidate == null)
                return;

            _preloadAttemptedForCurrentPlay = true;

            if (!candidate.HasReplayGainData && _replayGainMode != ReplayGainMode.Off)
            {
                _ = PreloadCandidateWithReplayGainAsync(candidate);
                return;
            }

            if (_audioPlayer.TryPreloadNextTrack(candidate.Path, candidate.GetReplayGainInfo(), out string errorMessage))
            {
                _preloadedNextTrack = candidate;
            }
            else if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                _errorLog?.LogError("Gapless", $"{candidate.DisplayTitle} ({candidate.Path}): {errorMessage}");
            }
        }

        private async Task PreloadCandidateWithReplayGainAsync(TrackItem candidate)
        {
            if (candidate == null || _disposed)
                return;

            CancellationTokenSource cts = new CancellationTokenSource();
            CancellationTokenSource previous = Interlocked.Exchange(ref _preloadCts, cts);
            previous?.Cancel();
            previous?.Dispose();

            _isPreloadingNextTrack = true;
            try
            {
                ReplayGainInfo rg = await _metadataService.LoadReplayGainAsync(candidate.Path, cts.Token);
                if (cts.IsCancellationRequested || _disposed || !_gaplessPlaybackEnabled || _crossfadeDurationSeconds > 0)
                    return;

                if (rg != null && rg.HasAnyData)
                    candidate.ApplyReplayGainInfo(rg);

                if (_audioPlayer.TryPreloadNextTrack(candidate.Path, candidate.GetReplayGainInfo(), out string errorMessage))
                {
                    _preloadedNextTrack = candidate;
                }
                else if (!string.IsNullOrWhiteSpace(errorMessage))
                {
                    _errorLog?.LogError("Gapless", $"{candidate.DisplayTitle} ({candidate.Path}): {errorMessage}");
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("Gapless", $"Ошибка фоновой предзагрузки ReplayGain: {ex.Message}", ex);
            }
            finally
            {
                if (ReferenceEquals(_preloadCts, cts))
                    _preloadCts = null;
                cts.Dispose();
                _isPreloadingNextTrack = false;
            }
        }

        private void InvalidatePreloadedNextTrack()
        {
            _preloadedNextTrack = null;
            _preloadAttemptedForCurrentPlay = false;

            CancellationTokenSource cts = Interlocked.Exchange(ref _preloadCts, null);
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            }

            _audioPlayer.ClearPreloadedNextTrack();
        }

        private void BackfillReplayGainForCurrentTrackIfNeeded(TrackItem track)
        {
            CancelReplayGainBackfill();

            if (_disposed || track == null || track.IsStream || track.HasReplayGainData || string.IsNullOrWhiteSpace(track.Path))
                return;

            var cts = new CancellationTokenSource();
            _replayGainCts = cts;
            _ = BackfillReplayGainCoreAsync(track, cts);
        }

        private async Task BackfillReplayGainCoreAsync(TrackItem track, CancellationTokenSource cts)
        {
            try
            {
                ReplayGainInfo rg = await _metadataService.LoadReplayGainAsync(track.Path, cts.Token);
                if (cts.IsCancellationRequested || _disposed || rg == null || !rg.HasAnyData)
                    return;

                track.ApplyReplayGainInfo(rg);
                if (ReferenceEquals(_session.CurrentTrack, track))
                    _audioPlayer.SetCurrentTrackReplayGain(rg);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("ReplayGain", $"Не удалось прочитать теги ReplayGain: {ex.Message}", ex);
            }
            finally
            {
                if (ReferenceEquals(_replayGainCts, cts))
                    _replayGainCts = null;
                cts.Dispose();
            }
        }

        private void CancelReplayGainBackfill()
        {
            CancellationTokenSource cts = Interlocked.Exchange(ref _replayGainCts, null);
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            }
        }

        private void NotifyQueueStateChanged()
        {
            InvalidatePreloadedNextTrack();
            OnPropertyChanged(nameof(QueueCount));
            OnPropertyChanged(nameof(HasQueuedTracks));
            OnPropertyChanged(nameof(QueueSelectedTrackMenuHeader));
            OnPropertyChanged(nameof(ClearQueueMenuHeader));
            RaiseCommandsCanExecuteChanged();
        }

        // ── Интернет-радио (Этап 3) ──────────────────────────────────────────────────

        public TrackItem AddRadioStream(string url, string customStationName = null)
        {
            if (!TrackItem.IsStreamUrl(url))
                return null;

            string trimmedUrl = url.Trim();
            string station = (customStationName ?? string.Empty).Trim();
            var item = new TrackItem(
                path: trimmedUrl,
                artist: string.Empty,
                album: string.Empty,
                title: station,
                duration: TrackItem.LiveDurationLabel,
                bitRate: "000",
                khz: "00,0",
                stationName: station);
            item.NormalizeMetadata();

            _hasUserModifiedPlaylist = true;
            _playList.AddTrack(item);
            SelectedTrack = item;
            ScrollToTrackRequested?.Invoke(this, item);
            return item;
        }

        private void AddRadioStreamViaDialog()
        {
            string url = _dialogService.PromptText(
                "Добавить интернет-радио",
                "Введите прямую ссылку на поток Icecast / Shoutcast (http:// или https://):",
                "https://",
                input => TrackItem.IsStreamUrl(input)
                    ? null
                    : "Укажите корректный URL, начинающийся с http:// или https://.");

            if (string.IsNullOrWhiteSpace(url))
                return;

            AddRadioStream(url);
        }

        // ── Авто-закладки для длинных файлов (> 15 мин, Этап 3) ─────────────────────

        public bool HasBookmarkForTrack(TrackItem track)
        {
            if (track == null || track.IsStream)
                return false;

            string key = TrackBookmark.NormalizePathKey(track.Path);
            return !string.IsNullOrEmpty(key) && _bookmarks.ContainsKey(key);
        }

        private async Task LoadBookmarksAsync()
        {
            if (_bookmarkService == null || _disposed)
                return;

            try
            {
                IReadOnlyDictionary<string, TrackBookmark> loaded = await _bookmarkService.LoadAsync(
                    _bookmarkService.DefaultBookmarksPath,
                    _lifetimeCts.Token);

                if (_disposed)
                    return;

                _bookmarksLoaded = true;
                if (loaded == null)
                    return;

                foreach (KeyValuePair<string, TrackBookmark> pair in loaded)
                {
                    if (!_bookmarks.ContainsKey(pair.Key))
                        _bookmarks[pair.Key] = pair.Value;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    _bookmarksLoaded = true;
                _errorLog?.LogError("BookmarksIO", "Не удалось загрузить авто-закладки.", ex);
            }
        }

        private bool TryGetEligibleBookmarkSeconds(string filePath, TimeSpan duration, out double positionSeconds)
        {
            positionSeconds = 0.0;
            if (!TrackBookmark.IsEligibleLongTrack(filePath, duration))
                return false;

            string key = TrackBookmark.NormalizePathKey(filePath);
            if (string.IsNullOrEmpty(key) || !_bookmarks.TryGetValue(key, out TrackBookmark bookmark))
                return false;

            TimeSpan savedPos = TimeSpan.FromSeconds(bookmark.PositionSeconds);
            if (!TrackBookmark.ShouldSaveBookmark(filePath, savedPos, duration))
            {
                _bookmarks.Remove(key);
                _hasUserModifiedBookmarks = true;
                return false;
            }

            positionSeconds = bookmark.PositionSeconds;
            return true;
        }

        private void SaveCurrentTrackBookmarkIfEligible()
        {
            TrackItem current = _session.CurrentTrack;
            if (current == null || current.IsStream || !_audioPlayer.HasMedia)
                return;

            TimeSpan duration = _audioPlayer.Duration;
            TimeSpan position = _isDraggingProgress ? TimeSpan.FromSeconds(ProgressValue) : _audioPlayer.Position;
            UpdateBookmarkForTrack(current.Path, position, duration);
        }

        private void MaybeUpdatePeriodicBookmark(TimeSpan position, TimeSpan duration)
        {
            TrackItem current = _session.CurrentTrack;
            if (current == null || current.IsStream || !TrackBookmark.IsEligibleLongTrack(current.Path, duration))
                return;

            DateTime now = DateTime.UtcNow;
            if ((now - _lastPeriodicBookmarkUtc).TotalSeconds < 15.0)
                return;

            _lastPeriodicBookmarkUtc = now;
            UpdateBookmarkForTrack(current.Path, position, duration);
        }

        private void UpdateBookmarkForTrack(string filePath, TimeSpan position, TimeSpan duration)
        {
            if (!TrackBookmark.IsEligibleLongTrack(filePath, duration))
                return;

            string key = TrackBookmark.NormalizePathKey(filePath);
            if (string.IsNullOrEmpty(key))
                return;

            if (TrackBookmark.ShouldClearBookmark(filePath, position, duration))
            {
                if (_bookmarks.Remove(key))
                    _hasUserModifiedBookmarks = true;
                return;
            }

            if (!TrackBookmark.ShouldSaveBookmark(filePath, position, duration))
                return;

            _bookmarks[key] = new TrackBookmark(key, position.TotalSeconds, duration.TotalSeconds, DateTime.UtcNow);
            _hasUserModifiedBookmarks = true;
        }

        private void ClearBookmarkForPath(string filePath)
        {
            string key = TrackBookmark.NormalizePathKey(filePath);
            if (string.IsNullOrEmpty(key))
                return;

            if (_bookmarks.Remove(key))
                _hasUserModifiedBookmarks = true;
        }

        private bool CanResetSelectedTrackBookmark() =>
            SelectedTrackCount == 1 && SelectedTrack != null && !SelectedTrack.IsStream;

        private void ResetSelectedTrackBookmark()
        {
            TrackItem target = SelectedTrack;
            if (target == null || target.IsStream)
                return;

            ClearBookmarkForPath(target.Path);

            if (ReferenceEquals(_session.CurrentTrack, target) && CanSeekCurrentTrack)
                SeekTo(0.0);

            RaiseCommandsCanExecuteChanged();
        }

        // ── Индикаторы сортировки (Этап 3) ───────────────────────────────────────────

        private string FormatSortMenuHeader(string baseText, PlaylistSortField field)
        {
            if (_activeTab?.LastSortField != field)
                return baseText;

            return _activeTab.LastSortDescending ? $"{baseText} ↓" : $"{baseText} ↑";
        }

        private void NotifySortHeadersChanged()
        {
            OnPropertyChanged(nameof(IsSortedByTitle));
            OnPropertyChanged(nameof(IsSortedByArtist));
            OnPropertyChanged(nameof(IsSortedByAlbum));
            OnPropertyChanged(nameof(IsSortedByDuration));
            OnPropertyChanged(nameof(IsSortedByPath));
            OnPropertyChanged(nameof(IsSortedByFormatBitrate));
            OnPropertyChanged(nameof(SortByTitleHeader));
            OnPropertyChanged(nameof(SortByArtistHeader));
            OnPropertyChanged(nameof(SortByAlbumHeader));
            OnPropertyChanged(nameof(SortByDurationHeader));
            OnPropertyChanged(nameof(SortByPathHeader));
            OnPropertyChanged(nameof(SortByFormatBitrateHeader));
        }

        private static bool AreSameSequence(IReadOnlyList<TrackItem> left, IReadOnlyList<TrackItem> right)
        {
            int leftCount = left?.Count ?? 0;
            int rightCount = right?.Count ?? 0;
            if (leftCount != rightCount)
                return false;

            for (int i = 0; i < leftCount; i++)
            {
                if (!ReferenceEquals(left[i], right[i]))
                    return false;
            }

            return true;
        }

        private void ShowWarning(Exception ex)
        {
            _errorLog?.LogError("CommandError", ex?.Message, ex);
            if (!_disposed)
                _dialogService.ShowWarning(ex.Message);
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
