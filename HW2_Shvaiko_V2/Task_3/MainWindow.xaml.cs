using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Task_2.Models;
using Task_2.Services;

namespace Task_2
{
    /// <summary>
    /// Логика взаимодействия для MainWindow.xaml (промежуточная привязка к сервисам на Этапе 1).
    /// </summary>
    public partial class MainWindow : Window
    {
        private bool _userIsDraggingSlider;

        private readonly PlayList _playList;
        private readonly PlaybackSession _session;
        private readonly ITrackMetadataService _metadataService;
        private readonly IPlaylistStorageService _playlistStorage;
        private readonly IAudioPlayerService _audioPlayer;
        private readonly IDialogService _dialogService;

        public MainWindow()
        {
            InitializeComponent();

            _playList = new PlayList();
            _session = new PlaybackSession(_playList);
            _metadataService = new TagLibTrackMetadataService();
            _playlistStorage = new XmlPlaylistStorageService();
            _audioPlayer = new WpfAudioPlayerService();
            _dialogService = new WpfDialogService();

            LbxTreks.ItemsSource = _playList.Tracks;

            CheckBoxShaffl.Checked += (s, e) => _session.IsShuffle = true;
            CheckBoxShaffl.Unchecked += (s, e) => _session.IsShuffle = false;
            CheckBoxRepit.Checked += (s, e) => _session.IsRepeat = true;
            CheckBoxRepit.Unchecked += (s, e) => _session.IsRepeat = false;

            _audioPlayer.MediaOpened += AudioPlayer_MediaOpened;
            _audioPlayer.MediaEnded += AudioPlayer_MediaEnded;
            _audioPlayer.MediaFailed += AudioPlayer_MediaFailed;
            _audioPlayer.PositionChanged += AudioPlayer_PositionChanged;

            stsMainUpdate();
        }

        #region Слайдер прогресса

        private void AudioPlayer_PositionChanged(object sender, PlaybackPositionEventArgs e)
        {
            if (_audioPlayer.HasMedia && e.Duration > TimeSpan.Zero)
            {
                double totalSeconds = e.Duration.TotalSeconds;
                double positionSeconds = e.Position.TotalSeconds;

                LblStatusTrek.Content = string.Format("{0} / {1}",
                    e.Position.ToString(@"mm\:ss"),
                    e.Duration.ToString(@"mm\:ss"));

                if (!_userIsDraggingSlider)
                {
                    SbProgress.Minimum = 0;
                    SbProgress.Maximum = totalSeconds;
                    SbProgress.Value = positionSeconds;
                    ProgressPosition.Maximum = totalSeconds;
                    ProgressPosition.Value = positionSeconds;
                }
            }
            else
            {
                LblStatusTrek.Content = "No file selected...";
            }
        }

        private void SliderProgres_DragStarted(object sender, DragStartedEventArgs e)
        {
            _userIsDraggingSlider = true;
        }

        private void SliderProgres_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            _userIsDraggingSlider = false;
            if (_audioPlayer.HasMedia)
                _audioPlayer.Position = TimeSpan.FromSeconds(SbProgress.Value);
        }

        private void SliderProgres_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            TxbTimeTrekStatus.Text = TimeSpan.FromSeconds(SbProgress.Value).ToString(@"mm\:ss");
        }

        #endregion

        #region Управление воспроизведением

        private void Play_Trek(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Play());
        }

        private void Stop_Trek(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Stop());
        }

        private void Pause_Click(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Pause());
        }

        private void Next_Track(object sender, RoutedEventArgs e)
        {
            SyncSessionModes();
            ApplyTransition(_session.Next());
        }

        private void Previos_Track(object sender, RoutedEventArgs e)
        {
            SyncSessionModes();
            ApplyTransition(_session.Previous());
        }

        #endregion

        #region События аудиоплеера

        private void AudioPlayer_MediaOpened(object sender, EventArgs e)
        {
            if (_audioPlayer.Duration <= TimeSpan.Zero) return;

            double totalSeconds = _audioPlayer.Duration.TotalSeconds;
            ProgressPosition.Value = 0;
            ProgressPosition.Maximum = totalSeconds;
            SbProgress.Minimum = 0;
            SbProgress.Maximum = totalSeconds;
        }

        private void AudioPlayer_MediaEnded(object sender, EventArgs e)
        {
            SyncSessionModes();
            ApplyTransition(_session.HandleMediaEnded());
        }

        private void AudioPlayer_MediaFailed(object sender, MediaErrorEventArgs e)
        {
            _dialogService.ShowWarning(e.Message);
        }

        // Оставлены для совместимости с текущей разметкой MainWindow.xaml до перехода на MVVM на Этапе 2.
        private void Player_MediaOpened(object sender, RoutedEventArgs e) { }
        private void _player_MediaEnded(object sender, RoutedEventArgs e) { }

        #endregion

        #region Загрузка треков

        private async void Open_File(object sender, RoutedEventArgs e)
        {
            var fileNames = _dialogService.PickAudioFiles();
            if (fileNames.Count == 0) return;

            await AddTracksFromFilesAsync(fileNames);
        }

        private async void Load_Folder(object sender, RoutedEventArgs e)
        {
            string folder = _dialogService.PickFolder();
            if (string.IsNullOrWhiteSpace(folder)) return;

            try
            {
                TrackLoadResult result = await _metadataService.LoadFromFolderAsync(folder);
                _playList.AddTracks(result.Tracks);
                stsMainUpdate();

                if (result.Errors.Count > 0)
                    _dialogService.ShowWarning(string.Join(Environment.NewLine, result.Errors));
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        private async Task AddTracksFromFilesAsync(System.Collections.Generic.IEnumerable<string> fileNames)
        {
            try
            {
                TrackLoadResult result = await _metadataService.LoadFromFilesAsync(fileNames);
                _playList.AddTracks(result.Tracks);
                stsMainUpdate();

                if (result.Errors.Count > 0)
                    _dialogService.ShowWarning(string.Join(Environment.NewLine, result.Errors));
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        #endregion

        #region Операции с плейлистом

        private async void Save_PlayList(object sender, RoutedEventArgs e)
        {
            string fileName = _dialogService.PickSavePlaylistFile();
            if (string.IsNullOrWhiteSpace(fileName)) return;

            try
            {
                await _playlistStorage.SaveAsync(_playList.CreatePersistenceSnapshot(), fileName);
                _dialogService.ShowInfo($"Плейлист сохранён \"{Path.GetFileName(fileName)}\"", "Отлично!");
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        private async void Load_PlayList(object sender, RoutedEventArgs e)
        {
            string fileName = _dialogService.PickOpenPlaylistFile();
            if (string.IsNullOrWhiteSpace(fileName)) return;

            try
            {
                var tracks = await _playlistStorage.LoadAsync(fileName);
                ApplyTransition(_session.LoadTracks(tracks));
                stsMainUpdate();
                _dialogService.ShowInfo($"Плейлист загружен \"{Path.GetFileName(fileName)}\"", "Отлично!");
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        private void DoubleClick_Change(object sender, MouseButtonEventArgs e)
        {
            if (!(LbxTreks.SelectedItem is TrackItem selected)) return;

            SyncSessionModes();
            ApplyTransition(_session.SelectAndPlay(selected));
        }

        private void Del_Click(object sender, RoutedEventArgs e)
        {
            if (!(LbxTreks.SelectedItem is TrackItem selected)) return;

            SyncSessionModes();
            ApplyTransition(_session.RemoveTrack(selected));
            stsMainUpdate();
        }

        private void Dell_All(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Clear());
            stsMainUpdate();
        }

        #endregion

        #region Синхронизация состояния и UI

        private void SyncSessionModes()
        {
            _session.IsShuffle = CheckBoxShaffl.IsChecked == true;
            _session.IsRepeat = CheckBoxRepit.IsChecked == true;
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
            TxbTrekInfo.Text = $"{track.Artist}-{track.Title}({track.Duration})";
            TextBlockBitRate.Text = $"{track.BitRate}";
            TextBlock_kHz.Text = $"{track.Khz}";
        }

        private void ResetTrackDisplay()
        {
            TxbTrekInfo.Text = "Трек";
            TextBlockBitRate.Text = "000";
            TextBlock_kHz.Text = "00,0";
            LblStatusTrek.Content = "Not playing...";
            ResetProgressDisplay();
        }

        private void ResetProgressDisplay()
        {
            SbProgress.Value = 0;
            ProgressPosition.Value = 0;
            TxbTimeTrekStatus.Text = "00:00";
        }

        private void stsMainUpdate()
        {
            TbSbTotalTracks.Text = $"{_playList.Tracks.Count}";
        }

        #endregion

        #region События окна

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var tracks = await _playlistStorage.LoadAsync(_playlistStorage.DefaultPlaylistPath);
                ApplyTransition(_session.LoadTracks(tracks));
                stsMainUpdate();
            }
            catch (Exception ex)
            {
                _dialogService.ShowWarning(ex.Message);
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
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

        #endregion

        #region Реализация Drag&Drop

        private void LbxTreks_OnPreviewDragEnter(object sender, DragEventArgs e)
        {
            bool isCorrect = false;

            if (e.Data.GetDataPresent(DataFormats.FileDrop, true))
            {
                isCorrect = true;
                string[] filenames = (string[])e.Data.GetData(DataFormats.FileDrop, true);
                foreach (string filename in filenames)
                {
                    if (!File.Exists(filename))
                    {
                        isCorrect = false;
                        break;
                    }
                    FileInfo info = new FileInfo(filename);
                    if (!info.Extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                    {
                        isCorrect = false;
                        break;
                    }
                }
            }

            e.Effects = isCorrect ? DragDropEffects.All : DragDropEffects.None;
            e.Handled = true;
        }

        private async void LbxTreks_OnPreviewDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, true)) return;

            string[] filenames = (string[])e.Data.GetData(DataFormats.FileDrop, true);
            e.Handled = true;
            await AddTracksFromFilesAsync(filenames);
        }

        #endregion
    }
}
