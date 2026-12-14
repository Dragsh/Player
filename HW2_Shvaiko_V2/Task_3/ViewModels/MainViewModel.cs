using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Task_3.Models;
using Task_3.Services;

namespace Task_3.ViewModels
{
    /// <summary>
    /// Главная ViewModel плеера, координирующая состояние воспроизведения, плейлист и сервисы.
    /// </summary>
    public sealed class MainViewModel : ViewModelBase, IDisposable
    {
        private const string DefaultTrackInfo = "Трек";
        private const string DefaultBitRate = "000";
        private const string DefaultKhz = "00,0";
        private const string DefaultTimeText = "00:00";
        private const string NotPlayingStatus = "Not playing...";
        private const string NoFileSelectedStatus = "No file selected...";
        private const string DefaultPlaylistHeader = "Плейлист";
        private const string DefaultRemoveButtonToolTip = "Удалить трек (ПКМ — очистить плейлист)";
        private const int MaxMissingPreviewItems = 5;

        private readonly PlayList _playList;
        private readonly PlaybackSession _session;
        private readonly ITrackMetadataService _metadataService;
        private readonly IPlaylistStorageService _playlistStorage;
        private readonly IAudioPlayerService _audioPlayer;
        private readonly IDialogService _dialogService;
        private readonly IEqualizerSettingsService _equalizerSettings;
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();
        private readonly List<TrackItem> _selectedTracks = new List<TrackItem>();

        private TrackItem _selectedTrack;
        private TrackItem _seekTrack;
        private bool _isDraggingProgress;
        private bool _hasUserModifiedPlaylist;
        private bool _shutdownCompleted;
        private bool _disposed;
        private double _progressMaximum;
        private double _progressValue;
        private string _currentTimeText = DefaultTimeText;
        private string _statusText = NotPlayingStatus;
        private string _trackInfoText = DefaultTrackInfo;
        private string _bitRateText = DefaultBitRate;
        private string _khzText = DefaultKhz;

        public ReadOnlyObservableCollection<TrackItem> Tracks => _playList.Tracks;

        public EqualizerViewModel Equalizer { get; }

        public int TotalTracks => _playList.Tracks.Count;

        public PlaybackState PlaybackState => _session.State;

        public bool IsPlaying => _session.IsPlaying;

        public bool IsPaused => _session.IsPaused;

        public bool HasLoadedMedia => _audioPlayer.HasMedia;

        public bool IsSeeking => _isDraggingProgress;

        public event EventHandler SelectionSyncRequested;

        public IReadOnlyList<TrackItem> SelectedTracks => _selectedTracks;

        public int SelectedTrackCount => _selectedTracks.Count;

        public string PlaylistHeaderText => _selectedTracks.Count > 1
            ? $"{DefaultPlaylistHeader} — выбрано: {_selectedTracks.Count}"
            : DefaultPlaylistHeader;

        public string RemoveButtonToolTip => _selectedTracks.Count > 1
            ? $"Удалить выбранные треки ({_selectedTracks.Count}) (ПКМ — очистить плейлист)"
            : DefaultRemoveButtonToolTip;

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
                if (_session.IsShuffle == value) return;
                _session.IsShuffle = value;
                OnPropertyChanged();
            }
        }

        public bool IsRepeat
        {
            get => _session.IsRepeat;
            set
            {
                if (_session.IsRepeat == value) return;
                _session.IsRepeat = value;
                OnPropertyChanged();
            }
        }

        public double Volume
        {
            get => _audioPlayer.Volume;
            set
            {
                double clamped = Clamp(value, 0, 100);
                if (Math.Abs(_audioPlayer.Volume - clamped) < 0.001) return;
                _audioPlayer.Volume = clamped;
                OnPropertyChanged();
            }
        }

        public double Balance
        {
            get => _audioPlayer.Balance;
            set
            {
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
        public ICommand StopCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand PlaySelectedCommand { get; }
        public ICommand OpenFilesCommand { get; }
        public ICommand LoadFolderCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand RemoveSelectedTrackCommand { get; }
        public ICommand ClearPlaylistCommand { get; }
        public ICommand SavePlaylistCommand { get; }
        public ICommand LoadPlaylistCommand { get; }

        public MainViewModel(
            PlaybackSession session,
            ITrackMetadataService metadataService,
            IPlaylistStorageService playlistStorage,
            IAudioPlayerService audioPlayer,
            IDialogService dialogService,
            IEqualizerSettingsService equalizerSettings = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _playList = _session.PlayList;
            _metadataService = metadataService ?? throw new ArgumentNullException(nameof(metadataService));
            _playlistStorage = playlistStorage ?? throw new ArgumentNullException(nameof(playlistStorage));
            _audioPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _equalizerSettings = equalizerSettings;

            Equalizer = new EqualizerViewModel(_audioPlayer);

            ((INotifyCollectionChanged)_playList.Tracks).CollectionChanged += Tracks_CollectionChanged;

            _audioPlayer.MediaOpened += AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded += AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed += AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged += AudioPlayer_PositionChanged;

            PlayCommand = new RelayCommand(() => ApplyTransition(_session.Play()), () => TotalTracks > 0);
            PauseCommand = new RelayCommand(() => ApplyTransition(_session.Pause()), () => IsPlaying);
            StopCommand = new RelayCommand(() => ApplyTransition(_session.Stop()), () => _session.CurrentTrack != null);
            NextCommand = new RelayCommand(() => ApplyTransition(_session.Next()), () => TotalTracks > 0);
            PreviousCommand = new RelayCommand(() => ApplyTransition(_session.Previous()), () => TotalTracks > 0);
            PlaySelectedCommand = new RelayCommand(PlaySelectedTrack, CanPlaySelectedTrack);
            SelectAllCommand = new RelayCommand(SelectAll, () => TotalTracks > 0);
            RemoveSelectedTrackCommand = new RelayCommand(RemoveSelectedTracks, () => SelectedTrackCount > 0);
            ClearPlaylistCommand = new RelayCommand(ClearPlaylist, () => TotalTracks > 0);

            OpenFilesCommand = new AsyncRelayCommand(OpenFilesAsync, onException: ShowWarning);
            LoadFolderCommand = new AsyncRelayCommand(LoadFolderAsync, onException: ShowWarning);
            SavePlaylistCommand = new AsyncRelayCommand(SavePlaylistAsync, () => TotalTracks > 0, onException: ShowWarning);
            LoadPlaylistCommand = new AsyncRelayCommand(LoadPlaylistAsync, onException: ShowWarning);
        }

        public async Task InitializeAsync()
        {
            if (_disposed) return;

            await LoadEqualizerSettingsAsync();

            if (_disposed) return;

            try
            {
                PlaylistLoadResult result = await _playlistStorage.LoadAsync(
                    _playlistStorage.DefaultPlaylistPath,
                    _lifetimeCts.Token);

                if (_disposed || _hasUserModifiedPlaylist || !result.FileExists)
                    return;

                ApplyTransition(_session.LoadTracks(result.Tracks));
                NotifyMissingTracksIfAny(result);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    _dialogService.ShowWarning(ex.Message);
            }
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

                if (_disposed || Equalizer.HasUserModifiedSettings || !eqResult.FileExists)
                    return;

                Equalizer.ApplyLoadedSettings(eqResult.Settings);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                // При повреждённом файле настроек эквалайзера безопасно остаёмся на значении по умолчанию (Flat, 0 dB).
            }
        }

        /// <summary>
        /// Сохраняет текущий плейлист и настройки эквалайзера и освобождает все ресурсы (идемпотентно).
        /// </summary>
        public void Shutdown()
        {
            if (_shutdownCompleted) return;
            _shutdownCompleted = true;

            IReadOnlyList<TrackItem> snapshot = _playList.CreatePersistenceSnapshot();
            string defaultPath = _playlistStorage.DefaultPlaylistPath;
            EqualizerSettings equalizerSnapshot = Equalizer.CreatePersistenceSnapshot();
            string equalizerPath = _equalizerSettings?.DefaultSettingsPath;

            Dispose();

            try
            {
                // Выполнение в пуле потоков предотвращает deadlock UI-потока при любом адаптере IPlaylistStorageService.
                Task.Run(() => _playlistStorage.SaveAsync(snapshot, defaultPath))
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }

            if (_equalizerSettings != null)
            {
                try
                {
                    Task.Run(() => _equalizerSettings.SaveAsync(equalizerSnapshot, equalizerPath))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (Exception ex)
                {
                    _dialogService.ShowWarning(ex.Message);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                _lifetimeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            ((INotifyCollectionChanged)_playList.Tracks).CollectionChanged -= Tracks_CollectionChanged;

            _audioPlayer.MediaOpened -= AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded -= AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed -= AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged -= AudioPlayer_PositionChanged;

            _session.Stop();
            _audioPlayer.Dispose();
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

                if (_metadataService.IsSupportedAudioFile(path))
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
            catch (Exception ex)
            {
                if (!_disposed)
                    _dialogService.ShowWarning(ex.Message);
            }
        }

        public void BeginSeek()
        {
            if (!_audioPlayer.HasMedia) return;
            _isDraggingProgress = true;
            _seekTrack = _session.CurrentTrack;
        }

        public void EndSeek()
        {
            if (!_isDraggingProgress) return;

            _isDraggingProgress = false;
            TrackItem seekTrack = _seekTrack;
            _seekTrack = null;

            if (!_audioPlayer.HasMedia || !ReferenceEquals(seekTrack, _session.CurrentTrack))
                return;

            SeekTo(ProgressValue);
        }

        public void SeekTo(double seconds)
        {
            if (!_audioPlayer.HasMedia) return;

            double max = _progressMaximum > 0 ? _progressMaximum : _audioPlayer.Duration.TotalSeconds;
            double clamped = Clamp(seconds, 0, max > 0 ? max : Math.Max(0, seconds));

            ProgressValue = clamped;
            _audioPlayer.Position = TimeSpan.FromSeconds(clamped);
        }

        public void ResetBalance()
        {
            Balance = 0;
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

            SelectedTrack = track;
            ApplyTransition(_session.SelectAndPlay(track));
        }

        private void SelectAll()
        {
            if (_playList.Tracks.Count == 0)
                return;

            SetSelectionInternal(_playList.Tracks, primaryOverride: _playList.Tracks[0], raiseSyncRequest: true, forceSync: true);
        }

        private void RemoveSelectedTracks()
        {
            List<TrackItem> targets = NormalizeSelection(_selectedTracks);
            if (targets.Count == 0 && SelectedTrack != null && _playList.IndexOf(SelectedTrack) >= 0)
                targets.Add(SelectedTrack);

            if (targets.Count == 0)
                return;

            int firstRemovedIndex = _playList.IndexOf(targets[0]);
            if (firstRemovedIndex < 0)
                return;

            _hasUserModifiedPlaylist = true;
            ApplyTransition(_session.RemoveTracks(targets));

            if (_playList.Tracks.Count == 0)
            {
                SetSelectionInternal(Array.Empty<TrackItem>(), primaryOverride: null, raiseSyncRequest: true, forceSync: true);
                return;
            }

            int nextSelectionIndex = firstRemovedIndex < _playList.Tracks.Count
                ? firstRemovedIndex
                : _playList.Tracks.Count - 1;

            TrackItem nextSelected = _playList.Tracks[nextSelectionIndex];
            SetSelectionInternal(new[] { nextSelected }, primaryOverride: nextSelected, raiseSyncRequest: true, forceSync: true);
        }

        private void ClearPlaylist()
        {
            _hasUserModifiedPlaylist = true;
            ApplyTransition(_session.Clear());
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
                _dialogService.ShowInfo($"Плейлист сохранён \"{Path.GetFileName(fileName)}\"", "Отлично!");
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
                    _dialogService.ShowWarning($"Файл плейлиста не найден: \"{fileName}\".");
                    return;
                }

                _hasUserModifiedPlaylist = true;
                ApplyTransition(_session.LoadTracks(result.Tracks));
                NotifyMissingTracksIfAny(result);
                _dialogService.ShowInfo(
                    $"Плейлист загружен \"{Path.GetFileName(fileName)}\" (треков: {result.Tracks.Count}).",
                    "Отлично!");
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void ApplyTrackLoadResult(TrackLoadResult result)
        {
            _playList.AddTracks(result.Tracks);

            if (result.Errors.Count > 0)
                _dialogService.ShowWarning(string.Join(Environment.NewLine, result.Errors));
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
                ? $"{Environment.NewLine}... и ещё {remaining}"
                : string.Empty;

            _dialogService.ShowWarning(
                $"Из плейлиста удалено отсутствующих треков: {result.MissingTrackPaths.Count}, так как диск с этими файлами не подключен (или файлы перемещены/удалены).{Environment.NewLine}{Environment.NewLine}{details}{more}",
                "Отсутствующие файлы");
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

        private void ApplyTransition(PlaybackTransition transition)
        {
            if (transition == null) return;

            if (transition.ClearSource)
            {
                _isDraggingProgress = false;
                _seekTrack = null;
                SetSelectionInternal(Array.Empty<TrackItem>(), primaryOverride: null, raiseSyncRequest: true, forceSync: true);
                _audioPlayer.Unload();
                ResetTrackDisplay();
                NotifyPlaybackStateChanged();
                return;
            }

            if (transition.TrackChanged && transition.Track != null)
            {
                _isDraggingProgress = false;
                _seekTrack = null;
                ProgressMaximum = 0;

                _audioPlayer.Load(transition.Track.Path);
                if (!_audioPlayer.HasMedia)
                {
                    ResetTrackDisplay();
                    NotifyPlaybackStateChanged();
                    return;
                }

                UpdateTrackDisplay(transition.Track);
                ResetProgressDisplay();

                if (transition.ShouldPlay)
                    _audioPlayer.Play();

                NotifyPlaybackStateChanged();
                return;
            }

            if (transition.ShouldPlay)
            {
                if (!_audioPlayer.HasMedia && transition.Track != null)
                {
                    ProgressMaximum = 0;
                    _audioPlayer.Load(transition.Track.Path);
                    if (!_audioPlayer.HasMedia)
                    {
                        ResetTrackDisplay();
                        NotifyPlaybackStateChanged();
                        return;
                    }

                    UpdateTrackDisplay(transition.Track);
                    ResetProgressDisplay();
                }

                _audioPlayer.Play();
            }
            else if (transition.ShouldPause)
            {
                _audioPlayer.Pause();
            }
            else if (transition.ShouldStop)
            {
                _isDraggingProgress = false;
                _seekTrack = null;
                _audioPlayer.Stop();
                ResetProgressDisplay();
            }

            NotifyPlaybackStateChanged();
        }

        private void UpdateTrackDisplay(TrackItem track)
        {
            TrackInfoText = $"{track.DisplayTitle} ({track.Duration})";
            BitRateText = string.IsNullOrWhiteSpace(track.BitRate) ? DefaultBitRate : track.BitRate;
            KhzText = string.IsNullOrWhiteSpace(track.Khz) ? DefaultKhz : track.Khz;
        }

        private void ResetTrackDisplay()
        {
            TrackInfoText = DefaultTrackInfo;
            BitRateText = DefaultBitRate;
            KhzText = DefaultKhz;
            StatusText = NotPlayingStatus;
            ProgressMaximum = 0;
            ResetProgressDisplay();
        }

        private void ResetProgressDisplay()
        {
            ProgressValue = 0;
            CurrentTimeText = DefaultTimeText;
        }

        private void NotifyPlaybackStateChanged()
        {
            OnPropertyChanged(nameof(PlaybackState));
            OnPropertyChanged(nameof(IsPlaying));
            OnPropertyChanged(nameof(IsPaused));
            OnPropertyChanged(nameof(HasLoadedMedia));
            RaiseCommandsCanExecuteChanged();
        }

        private void RaiseCommandsCanExecuteChanged()
        {
            (PlayCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (PauseCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (StopCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (NextCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (PreviousCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (PlaySelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SelectAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (RemoveSelectedTrackCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (ClearPlaylistCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (SavePlaylistCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }

        private void AudioPlayer_MediaOpened(object sender, EventArgs e)
        {
            if (_disposed) return;

            OnPropertyChanged(nameof(HasLoadedMedia));
            if (_audioPlayer.Duration <= TimeSpan.Zero) return;

            ProgressMaximum = _audioPlayer.Duration.TotalSeconds;
            ProgressValue = 0;
        }

        private void AudioPlayer_MediaEnded(object sender, EventArgs e)
        {
            if (_disposed) return;

            _isDraggingProgress = false;
            _seekTrack = null;
            ApplyTransition(_session.HandleMediaEnded());
        }

        private void AudioPlayer_MediaFailed(object sender, MediaErrorEventArgs e)
        {
            if (_disposed) return;

            _isDraggingProgress = false;
            _seekTrack = null;
            _session.HandleMediaFailed();
            ProgressMaximum = 0;
            ResetProgressDisplay();
            StatusText = NotPlayingStatus;
            NotifyPlaybackStateChanged();

            _dialogService.ShowWarning(e.Message);
        }

        private void AudioPlayer_PositionChanged(object sender, PlaybackPositionEventArgs e)
        {
            if (_disposed) return;

            if (_audioPlayer.HasMedia && e.Duration > TimeSpan.Zero)
            {
                if (!_isDraggingProgress)
                {
                    ProgressMaximum = e.Duration.TotalSeconds;
                    ProgressValue = e.Position.TotalSeconds;
                    StatusText = string.Format("{0} / {1}",
                        DurationFormatter.Format(e.Position),
                        DurationFormatter.Format(e.Duration));
                }
            }
            else if (!_audioPlayer.HasMedia)
            {
                StatusText = NoFileSelectedStatus;
            }
        }

        private void Tracks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            PruneRemovedFromSelection();
            OnPropertyChanged(nameof(TotalTracks));
            RaiseCommandsCanExecuteChanged();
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
                    OnPropertyChanged(nameof(SelectedTrack));

                if (listChanged)
                {
                    OnPropertyChanged(nameof(SelectedTracks));
                    OnPropertyChanged(nameof(SelectedTrackCount));
                    OnPropertyChanged(nameof(PlaylistHeaderText));
                    OnPropertyChanged(nameof(RemoveButtonToolTip));
                }

                RaiseCommandsCanExecuteChanged();
            }

            if (raiseSyncRequest && (primaryChanged || listChanged || forceSync))
                SelectionSyncRequested?.Invoke(this, EventArgs.Empty);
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
