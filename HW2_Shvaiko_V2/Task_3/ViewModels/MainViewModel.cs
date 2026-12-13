using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using Task_3.Models;
using Task_3.Services;

namespace Task_3.ViewModels
{
    /// <summary>
    /// Главная ViewModel плеера, координирующая состояние воспроизведения, плейлист и сервисы.
    /// </summary>
    public sealed class MainViewModel : ViewModelBase
    {
        private const string DefaultTrackInfo = "Трек";
        private const string DefaultBitRate = "000";
        private const string DefaultKhz = "00,0";
        private const string DefaultTimeText = "00:00";
        private const string NotPlayingStatus = "Not playing...";
        private const string NoFileSelectedStatus = "No file selected...";

        private readonly PlayList _playList;
        private readonly PlaybackSession _session;
        private readonly ITrackMetadataService _metadataService;
        private readonly IPlaylistStorageService _playlistStorage;
        private readonly IAudioPlayerService _audioPlayer;
        private readonly IDialogService _dialogService;

        private TrackItem _selectedTrack;
        private bool _isDraggingProgress;
        private double _progressMaximum = 100;
        private double _progressValue;
        private string _currentTimeText = DefaultTimeText;
        private string _statusText = NotPlayingStatus;
        private string _trackInfoText = DefaultTrackInfo;
        private string _bitRateText = DefaultBitRate;
        private string _khzText = DefaultKhz;

        public ObservableCollection<TrackItem> Tracks => _playList.Tracks;

        public int TotalTracks => _playList.Tracks.Count;

        public TrackItem SelectedTrack
        {
            get => _selectedTrack;
            set => SetProperty(ref _selectedTrack, value);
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
                if (Math.Abs(_audioPlayer.Volume - value) < 0.001) return;
                _audioPlayer.Volume = value;
                OnPropertyChanged();
            }
        }

        public double Balance
        {
            get => _audioPlayer.Balance;
            set
            {
                if (Math.Abs(_audioPlayer.Balance - value) < 0.001) return;
                _audioPlayer.Balance = value;
                OnPropertyChanged();
            }
        }

        public double ProgressMaximum
        {
            get => _progressMaximum;
            private set => SetProperty(ref _progressMaximum, value);
        }

        public double ProgressValue
        {
            get => _progressValue;
            set
            {
                if (SetProperty(ref _progressValue, value))
                    CurrentTimeText = TimeSpan.FromSeconds(Math.Max(0, value)).ToString(@"mm\:ss");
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
        public ICommand RemoveSelectedTrackCommand { get; }
        public ICommand ClearPlaylistCommand { get; }
        public ICommand SavePlaylistCommand { get; }
        public ICommand LoadPlaylistCommand { get; }

        public MainViewModel(
            PlayList playList,
            PlaybackSession session,
            ITrackMetadataService metadataService,
            IPlaylistStorageService playlistStorage,
            IAudioPlayerService audioPlayer,
            IDialogService dialogService)
        {
            _playList = playList ?? throw new ArgumentNullException(nameof(playList));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _metadataService = metadataService ?? throw new ArgumentNullException(nameof(metadataService));
            _playlistStorage = playlistStorage ?? throw new ArgumentNullException(nameof(playlistStorage));
            _audioPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

            ((INotifyCollectionChanged)_playList.Tracks).CollectionChanged += Tracks_CollectionChanged;

            _audioPlayer.MediaOpened += AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded += AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed += AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged += AudioPlayer_PositionChanged;

            PlayCommand = new RelayCommand(() => ApplyTransition(_session.Play()));
            PauseCommand = new RelayCommand(() => ApplyTransition(_session.Pause()));
            StopCommand = new RelayCommand(() => ApplyTransition(_session.Stop()));
            NextCommand = new RelayCommand(() => ApplyTransition(_session.Next()));
            PreviousCommand = new RelayCommand(() => ApplyTransition(_session.Previous()));
            PlaySelectedCommand = new RelayCommand(PlaySelectedTrack);
            RemoveSelectedTrackCommand = new RelayCommand(RemoveSelectedTrack);
            ClearPlaylistCommand = new RelayCommand(() => ApplyTransition(_session.Clear()));

            OpenFilesCommand = new AsyncRelayCommand(OpenFilesAsync, onException: ShowWarning);
            LoadFolderCommand = new AsyncRelayCommand(LoadFolderAsync, onException: ShowWarning);
            SavePlaylistCommand = new AsyncRelayCommand(SavePlaylistAsync, onException: ShowWarning);
            LoadPlaylistCommand = new AsyncRelayCommand(LoadPlaylistAsync, onException: ShowWarning);
        }

        public async Task InitializeAsync()
        {
            try
            {
                IReadOnlyList<TrackItem> tracks = await _playlistStorage.LoadAsync(_playlistStorage.DefaultPlaylistPath);
                ApplyTransition(_session.LoadTracks(tracks));
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        public void Shutdown()
        {
            ((INotifyCollectionChanged)_playList.Tracks).CollectionChanged -= Tracks_CollectionChanged;

            _audioPlayer.MediaOpened -= AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded -= AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed -= AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged -= AudioPlayer_PositionChanged;

            _session.Stop();
            _audioPlayer.Dispose();

            try
            {
                _playlistStorage
                    .SaveAsync(_playList.CreatePersistenceSnapshot(), _playlistStorage.DefaultPlaylistPath)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        public async Task AddFilesAsync(IEnumerable<string> fileNames)
        {
            if (fileNames == null) return;

            try
            {
                TrackLoadResult result = await _metadataService.LoadFromFilesAsync(fileNames);
                ApplyTrackLoadResult(result);
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        public void BeginSeek()
        {
            _isDraggingProgress = true;
        }

        public void EndSeek()
        {
            _isDraggingProgress = false;
            if (_audioPlayer.HasMedia)
                _audioPlayer.Position = TimeSpan.FromSeconds(Math.Max(0, ProgressValue));
        }

        private void PlaySelectedTrack(object parameter)
        {
            TrackItem track = parameter as TrackItem ?? SelectedTrack;
            if (track == null || _playList.IndexOf(track) < 0) return;

            SelectedTrack = track;
            ApplyTransition(_session.SelectAndPlay(track));
        }

        private void RemoveSelectedTrack()
        {
            if (SelectedTrack == null) return;
            ApplyTransition(_session.RemoveTrack(SelectedTrack));
        }

        private async Task OpenFilesAsync()
        {
            IReadOnlyList<string> fileNames = _dialogService.PickAudioFiles();
            if (fileNames.Count == 0) return;

            TrackLoadResult result = await _metadataService.LoadFromFilesAsync(fileNames);
            ApplyTrackLoadResult(result);
        }

        private async Task LoadFolderAsync()
        {
            string folder = _dialogService.PickFolder();
            if (string.IsNullOrWhiteSpace(folder)) return;

            TrackLoadResult result = await _metadataService.LoadFromFolderAsync(folder);
            ApplyTrackLoadResult(result);
        }

        private async Task SavePlaylistAsync()
        {
            string fileName = _dialogService.PickSavePlaylistFile();
            if (string.IsNullOrWhiteSpace(fileName)) return;

            await _playlistStorage.SaveAsync(_playList.CreatePersistenceSnapshot(), fileName);
            _dialogService.ShowInfo($"Плейлист сохранён \"{Path.GetFileName(fileName)}\"", "Отлично!");
        }

        private async Task LoadPlaylistAsync()
        {
            string fileName = _dialogService.PickOpenPlaylistFile();
            if (string.IsNullOrWhiteSpace(fileName)) return;

            IReadOnlyList<TrackItem> tracks = await _playlistStorage.LoadAsync(fileName);
            ApplyTransition(_session.LoadTracks(tracks));
            _dialogService.ShowInfo($"Плейлист загружен \"{Path.GetFileName(fileName)}\"", "Отлично!");
        }

        private void ApplyTrackLoadResult(TrackLoadResult result)
        {
            _playList.AddTracks(result.Tracks);

            if (result.Errors.Count > 0)
                _dialogService.ShowWarning(string.Join(Environment.NewLine, result.Errors));
        }

        private void ApplyTransition(PlaybackTransition transition)
        {
            if (transition == null) return;

            if (transition.ClearSource)
            {
                _audioPlayer.Unload();
                ResetTrackDisplay();
                return;
            }

            if (transition.TrackChanged && transition.Track != null)
            {
                _audioPlayer.Load(transition.Track.Path);
                UpdateTrackDisplay(transition.Track);
                ResetProgressDisplay();

                if (transition.ShouldPlay)
                    _audioPlayer.Play();

                return;
            }

            if (transition.ShouldPlay)
            {
                _audioPlayer.Play();
            }
            else if (transition.ShouldPause)
            {
                _audioPlayer.Pause();
            }
            else if (transition.ShouldStop)
            {
                _audioPlayer.Stop();
                ResetProgressDisplay();
            }
        }

        private void UpdateTrackDisplay(TrackItem track)
        {
            TrackInfoText = $"{track.Artist}-{track.Title}({track.Duration})";
            BitRateText = $"{track.BitRate}";
            KhzText = $"{track.Khz}";
        }

        private void ResetTrackDisplay()
        {
            TrackInfoText = DefaultTrackInfo;
            BitRateText = DefaultBitRate;
            KhzText = DefaultKhz;
            StatusText = NotPlayingStatus;
            ResetProgressDisplay();
        }

        private void ResetProgressDisplay()
        {
            ProgressValue = 0;
            CurrentTimeText = DefaultTimeText;
        }

        private void AudioPlayer_MediaOpened(object sender, EventArgs e)
        {
            if (_audioPlayer.Duration <= TimeSpan.Zero) return;

            ProgressValue = 0;
            ProgressMaximum = _audioPlayer.Duration.TotalSeconds;
        }

        private void AudioPlayer_MediaEnded(object sender, EventArgs e)
        {
            ApplyTransition(_session.HandleMediaEnded());
        }

        private void AudioPlayer_MediaFailed(object sender, MediaErrorEventArgs e)
        {
            _dialogService.ShowWarning(e.Message);
        }

        private void AudioPlayer_PositionChanged(object sender, PlaybackPositionEventArgs e)
        {
            if (_audioPlayer.HasMedia && e.Duration > TimeSpan.Zero)
            {
                StatusText = string.Format("{0} / {1}",
                    e.Position.ToString(@"mm\:ss"),
                    e.Duration.ToString(@"mm\:ss"));

                if (!_isDraggingProgress)
                {
                    ProgressMaximum = e.Duration.TotalSeconds;
                    ProgressValue = e.Position.TotalSeconds;
                }
            }
            else
            {
                StatusText = NoFileSelectedStatus;
            }
        }

        private void Tracks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(TotalTracks));
        }

        private void ShowWarning(Exception ex)
        {
            _dialogService.ShowWarning(ex.Message);
        }
    }
}
