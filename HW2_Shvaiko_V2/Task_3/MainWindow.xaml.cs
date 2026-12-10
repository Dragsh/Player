using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Dialogs;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Task_2.Models;

namespace Task_2
{
    /// <summary>
    /// Логика взаимодействия для MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private bool userIsDraggingSlider = false;

        // для сохранения и загрузки треков при старте программы(список песен оставшийся до закрытия программы, загружается при старте)
        private readonly string _saveList = @"..\..\playListSave.xml";

        private readonly PlayList _playList;
        private readonly PlaybackSession _session;
        private readonly DispatcherTimer _timer;

        public MainWindow()
        {
            InitializeComponent();

            _playList = new PlayList();
            _session = new PlaybackSession(_playList);

            LbxTreks.ItemsSource = _playList.Tracks;

            CheckBoxShaffl.Checked += (s, e) => _session.IsShuffle = true;
            CheckBoxShaffl.Unchecked += (s, e) => _session.IsShuffle = false;
            CheckBoxRepit.Checked += (s, e) => _session.IsRepeat = true;
            CheckBoxRepit.Unchecked += (s, e) => _session.IsRepeat = false;

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _timer.Tick += timer_Tick;
            _timer.Start();

            stsMainUpdate();
        }//MainWindow()

        #region методы слайдбара

        //связь слайдера с таймером
        private void timer_Tick(object sender, EventArgs e)
        {
            if (MediaElementPlayer.Source != null && MediaElementPlayer.NaturalDuration.HasTimeSpan)
            {
                double totalSeconds = MediaElementPlayer.NaturalDuration.TimeSpan.TotalSeconds;
                double positionSeconds = MediaElementPlayer.Position.TotalSeconds;

                LblStatusTrek.Content = string.Format("{0} / {1}",
                    MediaElementPlayer.Position.ToString(@"mm\:ss"),
                    MediaElementPlayer.NaturalDuration.TimeSpan.ToString(@"mm\:ss"));

                if (!userIsDraggingSlider)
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
        }//timer_Tick

        //Проверить, если юзер начинает перетаскивать слайдер воспроизведения
        private void SliderProgres_DragStarted(object sender, DragStartedEventArgs e)
        {
            userIsDraggingSlider = true;
        }//SliderProgress_DragStarted

        //завершение перемещения 
        private void SliderProgres_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            userIsDraggingSlider = false;
            if (MediaElementPlayer.Source != null)
                MediaElementPlayer.Position = TimeSpan.FromSeconds(SbProgress.Value);
        }//SliderProgres_DragCompleted

        private void SliderProgres_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            TxbTimeTrekStatus.Text = TimeSpan.FromSeconds(SbProgress.Value).ToString(@"mm\:ss");
        }//SliderProgres_ValueChanged

        #endregion

        #region События управления проигрывателя

        private void Play_Trek(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Play());
        }//Play_Trek

        private void Stop_Trek(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Stop());
        }//Stop_Trek

        private void Pause_Click(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Pause());
        }//Pause_Click

        private void Next_Track(object sender, RoutedEventArgs e)
        {
            SyncSessionModes();
            ApplyTransition(_session.Next());
        }//Next_Track

        private void Previos_Track(object sender, RoutedEventArgs e)
        {
            SyncSessionModes();
            ApplyTransition(_session.Previous());
        }//Previos_Track

        #endregion

        #region События проигрывателя

        private void Player_MediaOpened(object sender, RoutedEventArgs e)
        {
            if (!MediaElementPlayer.NaturalDuration.HasTimeSpan) return;

            double totalSeconds = MediaElementPlayer.NaturalDuration.TimeSpan.TotalSeconds;
            ProgressPosition.Value = 0;
            ProgressPosition.Maximum = totalSeconds;
            SbProgress.Minimum = 0;
            SbProgress.Maximum = totalSeconds;
        }//Player_MediaOpened

        private void _player_MediaEnded(object sender, RoutedEventArgs e)
        {
            SyncSessionModes();
            ApplyTransition(_session.HandleMediaEnded());
        }//_player_MediaEnded

        #endregion

        #region Загрузка треков

        //Открыть файл
        private void Open_File(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Multiselect = true,
                Filter = "Media files (*.mp3)|*.mp3|All files (*.*)|*.*"
            };

            if (openFileDialog.ShowDialog() != true)
                return;

            foreach (string fileName in openFileDialog.FileNames)
                _playList.AddTrack(new TrackItem(fileName));

            stsMainUpdate();
        }//Open_File

        //Добавить файлы из выбранной папки в плейлист
        private void Load_Folder(object sender, RoutedEventArgs e)
        {
            CommonOpenFileDialog cofd = new CommonOpenFileDialog
            {
                IsFolderPicker = true
            };

            if (cofd.ShowDialog() == CommonFileDialogResult.Cancel) return;

            DirectoryInfo dir = new DirectoryInfo(cofd.FileName);

            foreach (FileInfo file in dir.GetFiles("*.mp3"))
                _playList.AddTrack(new TrackItem(file.FullName));

            foreach (DirectoryInfo directory in dir.GetDirectories())
            {
                foreach (FileInfo file in directory.GetFiles("*.mp3"))
                    _playList.AddTrack(new TrackItem(file.FullName));
            }

            stsMainUpdate();
        }//Load_Folder

        #endregion

        #region методы с плейлистом

        //Сохранить плейлист
        private void Save_PlayList(object sender, RoutedEventArgs e)
        {
            SaveFileDialog sfd = new SaveFileDialog
            {
                Title = "Сохранить плейлист",
                InitialDirectory = Environment.CurrentDirectory,
                Filter = "XML-файлы (*.xml)|*.xml|Все файлы (*.*)|*.*",
                FilterIndex = 0,
                FileName = "playlist"
            };

            if (sfd.ShowDialog() != true)
                return;

            _playList.SaveXml(sfd.FileName);
            FileInfo info = new FileInfo(sfd.FileName);
            MessageBox.Show($"Плейлист сохранён \"{info.Name}\"",
                "Отлично!", MessageBoxButton.OK, MessageBoxImage.Information);
        }//Save_PlayList

        //загрузить плейлист
        private void Load_PlayList(object sender, RoutedEventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog
            {
                Title = "Открыть плейлист",
                InitialDirectory = Environment.CurrentDirectory,
                Filter = "XML-файлы (*.xml)|*.xml|Все файлы (*.*)|*.*",
                FilterIndex = 0
            };

            if (ofd.ShowDialog() != true)
                return;

            ApplyTransition(_session.LoadFromXml(ofd.FileName));

            FileInfo info = new FileInfo(ofd.FileName);
            MessageBox.Show($"Плейлист загружен \"{info.Name}\"",
                "Отлично!", MessageBoxButton.OK, MessageBoxImage.Information);
            stsMainUpdate();
        }//Load_PlayList

        private void DoubleClick_Change(object sender, MouseButtonEventArgs e)
        {
            if (!(LbxTreks.SelectedItem is TrackItem selected)) return;

            SyncSessionModes();
            ApplyTransition(_session.SelectAndPlay(selected));
        }//DoubleClick_Change

        //удалить выбранный трек
        private void Del_Click(object sender, RoutedEventArgs e)
        {
            if (!(LbxTreks.SelectedItem is TrackItem selected)) return;

            SyncSessionModes();
            ApplyTransition(_session.RemoveTrack(selected));
            stsMainUpdate();
        }//Del_Click

        //Очистить плейлист
        private void Dell_All(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.Clear());
            stsMainUpdate();
        }//Dell_All

        #endregion

        #region Дополнительные методы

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
                MediaElementPlayer.Stop();
                MediaElementPlayer.Close();
                MediaElementPlayer.Source = null;
                ResetTrackDisplay();
                return;
            }

            if (transition.TrackChanged && transition.Track != null)
            {
                MediaElementPlayer.Stop();
                MediaElementPlayer.Position = TimeSpan.Zero;
                MediaElementPlayer.Source = new Uri(transition.Track.Path);
                UpdateTrackDisplay(transition.Track);
                ResetProgressDisplay();

                if (transition.ShouldPlay)
                    MediaElementPlayer.Play();

                return;
            }

            if (transition.ShouldPlay)
            {
                MediaElementPlayer.Play();
            }
            else if (transition.ShouldPause)
            {
                MediaElementPlayer.Pause();
            }
            else if (transition.ShouldStop)
            {
                MediaElementPlayer.Stop();
                MediaElementPlayer.Position = TimeSpan.Zero;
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

        //общее количество треков
        private void stsMainUpdate()
        {
            TbSbTotalTracks.Text = $"{_playList.Tracks.Count}";
        }//stsMainUpdate()

        #endregion

        #region События окна

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            ApplyTransition(_session.LoadFromXml(_saveList));
            stsMainUpdate();
        }//Window_Loaded

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _timer.Stop();
            _session.Stop();
            _playList.SaveXml(_saveList);
            MediaElementPlayer.Close();
        }//Window_Closing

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
        }//LbxTreks_OnPreviewDragEnter

        private void LbxTreks_OnPreviewDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, true)) return;

            string[] filenames = (string[])e.Data.GetData(DataFormats.FileDrop, true);
            foreach (string fileName in filenames)
                _playList.AddTrack(new TrackItem(fileName));

            e.Handled = true;
            stsMainUpdate();
        }//LbxTreks_OnPreviewDrop

        #endregion
    }//MainWindow : Window
}//Task_2
