using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class MainViewModelTests
    {
        private PlayList _playList;
        private PlaybackSession _session;
        private FakeTrackMetadataService _metadataService;
        private FakePlaylistStorageService _playlistStorage;
        private FakeAudioPlayerService _audioPlayer;
        private FakeDialogService _dialogService;
        private MainViewModel _viewModel;

        [TestInitialize]
        public void SetUp()
        {
            _playList = new PlayList();
            _session = new PlaybackSession(_playList);
            _metadataService = new FakeTrackMetadataService();
            _playlistStorage = new FakePlaylistStorageService();
            _audioPlayer = new FakeAudioPlayerService();
            _dialogService = new FakeDialogService();

            _viewModel = new MainViewModel(
                _session,
                _metadataService,
                _playlistStorage,
                _audioPlayer,
                _dialogService);
        }

        [TestMethod]
        public void PlaybackCommands_ControlAudioPlayerAndUpdateTrackDisplay()
        {
            TrackItem t1 = TestData.CreateTrack("Song 1", "Band A", "04:10", @"C:\Music\s1.mp3", "256", "48,0");
            TrackItem t2 = TestData.CreateTrack("Song 2", "Band B", "02:50", @"C:\Music\s2.mp3", "320", "44,1");
            _playList.AddTracks(new[] { t1, t2 });

            _viewModel.PlayCommand.Execute(null);

            Assert.AreEqual(1, _audioPlayer.LoadedPaths.Count);
            Assert.AreEqual(t1.Path, _audioPlayer.LoadedPaths[0]);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
            Assert.IsTrue(_viewModel.IsPlaying);
            Assert.IsFalse(_viewModel.IsPaused);
            Assert.AreEqual("Band A - Song 1 (04:10)", _viewModel.TrackInfoText);
            Assert.AreEqual("256", _viewModel.BitRateText);
            Assert.AreEqual("48,0", _viewModel.KhzText);

            _viewModel.NextCommand.Execute(null);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[1]);
            Assert.AreEqual(2, _audioPlayer.PlayCalls);
            Assert.AreEqual("Band B - Song 2 (02:50)", _viewModel.TrackInfoText);

            _viewModel.PauseCommand.Execute(null);
            Assert.AreEqual(1, _audioPlayer.PauseCalls);
            Assert.IsTrue(_viewModel.IsPaused);
            Assert.IsFalse(_viewModel.IsPlaying);

            _viewModel.StopCommand.Execute(null);
            Assert.AreEqual(1, _audioPlayer.StopCalls);
            Assert.IsFalse(_viewModel.IsPaused);
            Assert.IsFalse(_viewModel.IsPlaying);
            Assert.AreEqual(0, _viewModel.ProgressValue);
            Assert.AreEqual("00:00", _viewModel.CurrentTimeText);
        }

        [TestMethod]
        public void PlaySelectedCommand_PlaysCurrentlySelectedTrack()
        {
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.SelectedTrack = t2;

            _viewModel.PlaySelectedCommand.Execute(null);

            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[0]);
        }

        [TestMethod]
        public void PlaySelectedCommand_WithTrackParameter_SelectsAndPlaysTrack()
        {
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            TrackItem outside = TestData.CreateTrack("Outside");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.SelectedTrack = t1;

            _viewModel.PlaySelectedCommand.Execute(t2);

            Assert.AreSame(t2, _viewModel.SelectedTrack);
            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[0]);

            _viewModel.PlaySelectedCommand.Execute(outside);
            Assert.AreSame(t2, _viewModel.SelectedTrack);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
        }

        [TestMethod]
        public void VolumeBalanceAndModes_SynchronizeWithUnderlyingServicesAndSession()
        {
            var changedProperties = new List<string>();
            _viewModel.PropertyChanged += (s, e) => changedProperties.Add(e.PropertyName);

            _viewModel.Volume = 75;
            _viewModel.Balance = -25;
            _viewModel.IsShuffle = true;
            _viewModel.IsRepeat = true;

            Assert.AreEqual(75, _audioPlayer.Volume);
            Assert.AreEqual(-25, _audioPlayer.Balance);
            Assert.IsTrue(_session.IsShuffle);
            Assert.IsTrue(_session.IsRepeat);
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.Volume));
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.Balance));
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.IsShuffle));
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.IsRepeat));
        }

        [TestMethod]
        public void ProgressEventsAndSeek_UpdateProgressWithoutFightingUserDrag()
        {
            _audioPlayer.RaiseMediaOpened(TimeSpan.FromSeconds(180));
            Assert.AreEqual(180, _viewModel.ProgressMaximum, 0.001);

            _audioPlayer.RaisePositionChanged(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(180));
            Assert.AreEqual(45, _viewModel.ProgressValue, 0.001);
            Assert.AreEqual("00:45", _viewModel.CurrentTimeText);
            Assert.AreEqual("00:45 / 03:00", _viewModel.StatusText);

            _viewModel.BeginSeek();
            _viewModel.ProgressValue = 90;
            _audioPlayer.RaisePositionChanged(TimeSpan.FromSeconds(46), TimeSpan.FromSeconds(180));
            Assert.AreEqual(90, _viewModel.ProgressValue, 0.001);
            Assert.AreEqual("01:30", _viewModel.CurrentTimeText);

            _viewModel.EndSeek();
            Assert.AreEqual(TimeSpan.FromSeconds(90), _audioPlayer.Position);
        }

        [TestMethod]
        public void AudioPlayerMediaEndedAndFailed_AdvanceTrackAndReportWarnings()
        {
            TrackItem t1 = TestData.CreateTrack("First");
            TrackItem t2 = TestData.CreateTrack("Second");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.PlayCommand.Execute(null);

            _audioPlayer.RaiseMediaEnded();
            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[1]);

            _audioPlayer.RaiseMediaFailed("Corrupted stream");
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);
            Assert.AreEqual("Corrupted stream", _dialogService.WarningMessages[0].Message);
        }

        [TestMethod]
        public void OpenFilesAndLoadFolderCommands_AddTracksAndDisplayMetadataErrors()
        {
            TrackItem fromFiles = TestData.CreateTrack("FileTrack");
            TrackItem fromFolder = TestData.CreateTrack("FolderTrack");

            _dialogService.AudioFilesToReturn = new[] { fromFiles.Path };
            _metadataService.OnLoadFromFilesAsync = paths =>
                Task.FromResult(new TrackLoadResult(new[] { fromFiles }, new[] { "Bad file" }));

            _viewModel.OpenFilesCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(fromFiles, _viewModel.Tracks[0]);
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);
            Assert.AreEqual("Bad file", _dialogService.WarningMessages[0].Message);

            _dialogService.FolderToReturn = @"C:\Music\Rock";
            _metadataService.OnLoadFromFolderAsync = folder =>
                Task.FromResult(new TrackLoadResult(new[] { fromFolder }, Array.Empty<string>()));

            _viewModel.LoadFolderCommand.Execute(null);

            Assert.AreEqual(2, _viewModel.TotalTracks);
            Assert.AreSame(fromFolder, _viewModel.Tracks[1]);
            Assert.AreEqual(@"C:\Music\Rock", _metadataService.RequestedFolders[0]);
        }

        [TestMethod]
        public void SaveAndLoadPlaylistCommands_PersistAndRestoreTracks()
        {
            TrackItem initial = TestData.CreateTrack("Initial");
            _playList.AddTrack(initial);
            _dialogService.SaveFileToReturn = @"C:\Playlists\fav.xml";

            _viewModel.SavePlaylistCommand.Execute(null);

            Assert.AreEqual(1, _playlistStorage.SavedCalls.Count);
            Assert.AreEqual(@"C:\Playlists\fav.xml", _playlistStorage.SavedCalls[0].Path);
            Assert.AreEqual(1, _dialogService.InfoMessages.Count);

            TrackItem restored = TestData.CreateTrack("Restored");
            _playlistStorage.StoredPlaylists[@"C:\Playlists\other.xml"] = new[] { restored };
            _dialogService.OpenFileToReturn = @"C:\Playlists\other.xml";

            _viewModel.LoadPlaylistCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(restored, _viewModel.Tracks[0]);
            Assert.AreEqual(1, _audioPlayer.UnloadCalls);
            Assert.AreEqual(2, _dialogService.InfoMessages.Count);
        }

        [TestMethod]
        public async Task InitializeAsyncAndShutdown_ManageDefaultPlaylistAndAudioLifecycle()
        {
            TrackItem defaultTrack = TestData.CreateTrack("Default");
            _playlistStorage.StoredPlaylists[_playlistStorage.DefaultPlaylistPath] = new[] { defaultTrack };

            await _viewModel.InitializeAsync();

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(defaultTrack, _viewModel.Tracks[0]);

            _viewModel.PlayCommand.Execute(null);
            _viewModel.Shutdown();

            Assert.IsFalse(_session.IsPlaying);
            Assert.IsTrue(_audioPlayer.IsDisposed);
            Assert.AreEqual(1, _playlistStorage.SavedCalls.Count);
            Assert.AreEqual(_playlistStorage.DefaultPlaylistPath, _playlistStorage.SavedCalls[0].Path);
        }

        [TestMethod]
        public void RemoveSelectedAndClearCommands_UpdateTracksAndResetDisplay()
        {
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.SelectedTrack = t1;

            _viewModel.RemoveSelectedTrackCommand.Execute(null);
            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(t2, _viewModel.Tracks[0]);

            _viewModel.ClearPlaylistCommand.Execute(null);
            Assert.AreEqual(0, _viewModel.TotalTracks);
            Assert.AreEqual("Трек", _viewModel.TrackInfoText);
            Assert.AreEqual(Task_4.Properties.Resources.StatusNotPlaying, _viewModel.StatusText);
        }

        [TestMethod]
        public void AsyncRelayCommand_PreventsConcurrentReentryWhileExecuting()
        {
            var tcs = new TaskCompletionSource<bool>();
            int executions = 0;
            var command = new AsyncRelayCommand(() =>
            {
                executions++;
                return tcs.Task;
            });

            Assert.IsTrue(command.CanExecute(null));
            command.Execute(null);
            Assert.IsFalse(command.CanExecute(null));
            command.Execute(null);
            Assert.AreEqual(1, executions);

            tcs.SetResult(true);
            Assert.IsTrue(command.CanExecute(null));
        }

        [TestMethod]
        public void EmptyPlaylist_DisablesPlaybackAndModificationCommands()
        {
            Assert.IsFalse(_viewModel.PlayCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.PauseCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.StopCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.NextCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.PreviousCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.RemoveSelectedTrackCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.ClearPlaylistCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.SavePlaylistCommand.CanExecute(null));
            Assert.IsFalse(_viewModel.HasLoadedMedia);

            _viewModel.PauseCommand.Execute(null);
            Assert.IsFalse(_viewModel.IsPaused);
            Assert.AreEqual(0, _audioPlayer.PauseCalls);
        }

        [TestMethod]
        public void MissingOrCorruptedTrack_ResetsStateAndAllowsRetryOnPlay()
        {
            TrackItem missing = TestData.CreateTrack("Missing", path: @"Z:\Disconnected\missing.mp3");
            _playList.AddTrack(missing);

            _audioPlayer.FailLoadWithMessage = p => $"Аудиофайл не найден: \"{p}\".";
            _viewModel.PlayCommand.Execute(null);

            Assert.IsFalse(_viewModel.IsPlaying);
            Assert.IsFalse(_viewModel.IsPaused);
            Assert.IsFalse(_viewModel.HasLoadedMedia);
            Assert.AreEqual(0, _audioPlayer.PlayCalls);
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);

            // Имитируем подключение диска: повторный Play должен перезагрузить и запустить трек.
            _audioPlayer.FailLoadWithMessage = null;
            _viewModel.PlayCommand.Execute(null);

            Assert.IsTrue(_viewModel.IsPlaying);
            Assert.IsTrue(_viewModel.HasLoadedMedia);
            Assert.AreEqual(2, _audioPlayer.LoadedPaths.Count);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
        }

        [TestMethod]
        public void SeekTo_ClickSeekClampsToDurationAndIgnoresStaleDragAfterAutoAdvance()
        {
            TrackItem t1 = TestData.CreateTrack("First");
            TrackItem t2 = TestData.CreateTrack("Second");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.PlayCommand.Execute(null);
            _audioPlayer.RaiseMediaOpened(TimeSpan.FromSeconds(120));

            // Клик по дорожке ползунка (без BeginSeek/EndSeek) + выход за верхнюю границу.
            _viewModel.SeekTo(150);
            Assert.AreEqual(TimeSpan.FromSeconds(120), _audioPlayer.Position);
            Assert.AreEqual(120, _viewModel.ProgressValue, 0.001);

            // Начинаем перетаскивание, но во время drag трек заканчивается и переходит на t2.
            _viewModel.BeginSeek();
            _viewModel.ProgressValue = 115;
            _audioPlayer.RaiseMediaEnded();
            _audioPlayer.RaiseMediaOpened(TimeSpan.FromSeconds(200));
            _audioPlayer.Position = TimeSpan.Zero;

            // Отпускание бегунка от старого трека НЕ должно перематывать новый трек.
            _viewModel.EndSeek();
            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(TimeSpan.Zero, _audioPlayer.Position);
        }

        [TestMethod]
        public void LoadPlaylistCommand_MissingFile_WarnsAndPreservesCurrentPlaylist()
        {
            TrackItem existing = TestData.CreateTrack("KeepMe");
            _playList.AddTrack(existing);
            _dialogService.OpenFileToReturn = @"C:\Playlists\missing.xml";

            _viewModel.LoadPlaylistCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(existing, _viewModel.Tracks[0]);
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);
            Assert.AreEqual(0, _dialogService.InfoMessages.Count);
        }

        [TestMethod]
        public void LoadPlaylistCommand_FilteredMissingTracks_ShowsDisconnectedDriveWarning()
        {
            TrackItem present = TestData.CreateTrack("Present");
            _playlistStorage.StoredPlaylists[@"C:\Playlists\mixed.xml"] = new[] { present };
            _playlistStorage.MissingPathsByPlaylist[@"C:\Playlists\mixed.xml"] = new[]
            {
                @"E:\ExternalDrive\Song1.mp3",
                @"E:\ExternalDrive\Song2.mp3"
            };
            _dialogService.OpenFileToReturn = @"C:\Playlists\mixed.xml";

            _viewModel.LoadPlaylistCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(present, _viewModel.Tracks[0]);
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);
            StringAssert.Contains(_dialogService.WarningMessages[0].Message, "диск с этими файлами не подключен");
            StringAssert.Contains(_dialogService.WarningMessages[0].Message, "2");
        }

        [TestMethod]
        public async Task InitializeAsync_DoesNotOverwritePlaylistModifiedByUserDuringStartup()
        {
            var loadTcs = new TaskCompletionSource<PlaylistLoadResult>();
            _playlistStorage.OnLoadAsync = (path, token) => loadTcs.Task;

            Task initTask = _viewModel.InitializeAsync();

            TrackItem userTrack = TestData.CreateTrack("UserAdded");
            _metadataService.OnLoadFromFilesAsync = _ =>
                Task.FromResult(new TrackLoadResult(new[] { userTrack }, Array.Empty<string>()));
            await _viewModel.AddFilesAsync(new[] { userTrack.Path });

            TrackItem oldDefault = TestData.CreateTrack("OldDefault");
            loadTcs.SetResult(new PlaylistLoadResult(true, new[] { oldDefault }));
            await initTask;

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(userTrack, _viewModel.Tracks[0]);
        }

        [TestMethod]
        public void Shutdown_IsIdempotentAndDisposesAudioPlayerOnce()
        {
            _playList.AddTrack(TestData.CreateTrack("One"));

            _viewModel.Shutdown();
            _viewModel.Shutdown();

            Assert.AreEqual(1, _audioPlayer.DisposeCalls);
            Assert.AreEqual(1, _playlistStorage.SavedCalls.Count);
        }

        [TestMethod]
        public void CanAcceptDroppedPaths_ValidatesExtensionsWithoutDiskIo()
        {
            Assert.IsTrue(_viewModel.CanAcceptDroppedPaths(new[] { @"Z:\Fake\track.mp3" }));
            Assert.IsTrue(_viewModel.CanAcceptDroppedPaths(new[] { @"Z:\Fake\cover.jpg", @"Z:\Fake\track.MP3" }));
            Assert.IsTrue(_viewModel.CanAcceptDroppedPaths(new[] { @"Z:\Fake\MusicFolder" }));
            Assert.IsFalse(_viewModel.CanAcceptDroppedPaths(new[] { @"Z:\Fake\notes.txt", @"Z:\Fake\cover.jpg" }));
            Assert.IsFalse(_viewModel.CanAcceptDroppedPaths(null));
        }

        [TestMethod]
        public void LongDurationFormatting_DisplaysHoursInCurrentTimeAndStatus()
        {
            _audioPlayer.RaiseMediaOpened(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(9));
            _audioPlayer.RaisePositionChanged(
                TimeSpan.FromHours(1) + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(3),
                TimeSpan.FromHours(1) + TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(9));

            Assert.AreEqual("01:02:03", _viewModel.CurrentTimeText);
            Assert.AreEqual("01:02:03 / 01:05:09", _viewModel.StatusText);
        }

        [TestMethod]
        public void VolumeAndBalance_ClampOutOfRangeValuesAndResetBalance()
        {
            _viewModel.Volume = 150;
            Assert.AreEqual(100, _audioPlayer.Volume, 0.001);

            _viewModel.Volume = -10;
            Assert.AreEqual(0, _audioPlayer.Volume, 0.001);

            _viewModel.Balance = -200;
            Assert.AreEqual(-100, _audioPlayer.Balance, 0.001);

            _viewModel.ResetBalance();
            Assert.AreEqual(0, _audioPlayer.Balance, 0.001);
        }

        [TestMethod]
        public void MainWindow_ProgressSliderTrackClick_SeeksImmediatelyOnMouseDown()
        {
            Exception threadException = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    if (System.Windows.Application.Current == null)
                    {
                        var app = new App
                        {
                            ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
                        };
                        app.InitializeComponent();
                    }

                    var playList = new PlayList();
                    TrackItem track = TestData.CreateTrack("Seekable");
                    playList.AddTrack(track);
                    var session = new PlaybackSession(playList);
                    var audio = new FakeAudioPlayerService();
                    var vm = new MainViewModel(
                        session,
                        new FakeTrackMetadataService(),
                        new FakePlaylistStorageService(),
                        audio,
                        new FakeDialogService());

                    var window = new MainWindow(vm)
                    {
                        ShowInTaskbar = false,
                        Left = -3000,
                        Top = -3000
                    };

                    try
                    {
                        window.Show();
                        vm.PlayCommand.Execute(null);
                        audio.RaiseMediaOpened(TimeSpan.FromSeconds(180));
                        audio.RaisePositionChanged(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(180));
                        window.UpdateLayout();

                        var slider = (System.Windows.Controls.Slider)window.FindName("SbProgress");
                        var trackControl = (System.Windows.Controls.Primitives.Track)slider.Template.FindName("PART_Track", slider);
                        Assert.IsNotNull(trackControl);

                        // 1. Проверяем, что IsMoveToPointEnabled включён и клик по бегунку Thumb не вызывает мгновенный SeekTo (не мешает плавному drag).
                        Assert.IsTrue(slider.IsMoveToPointEnabled);

                        var thumbDownArgs = new System.Windows.Input.MouseButtonEventArgs(
                            System.Windows.Input.Mouse.PrimaryDevice,
                            0,
                            System.Windows.Input.MouseButton.Left)
                        {
                            RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonDownEvent,
                            Source = trackControl.Thumb
                        };
                        slider.RaiseEvent(thumbDownArgs);
                        Assert.AreEqual(TimeSpan.FromSeconds(10), audio.Position,
                            "Нажатие на бегунок Thumb должно оставлять перемотку для DragStarted/DragCompleted без рывка.");

                        // 2. Проверяем точный одиночный клик по дорожке: имитируем, что базовый Slider уже установил
                        // точное целевое значение (e.Handled = true), и убеждаемся, что повторное смещение не добавляется.
                        slider.Value = 90;
                        var trackDownArgs = new System.Windows.Input.MouseButtonEventArgs(
                            System.Windows.Input.Mouse.PrimaryDevice,
                            1,
                            System.Windows.Input.MouseButton.Left)
                        {
                            RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonDownEvent,
                            Source = trackControl.IncreaseRepeatButton,
                            Handled = true
                        };

                        slider.RaiseEvent(trackDownArgs);

                        Assert.IsTrue(trackDownArgs.Handled);
                        Assert.AreEqual(TimeSpan.FromSeconds(90), audio.Position,
                            "Клик по дорожке должен устанавливать точную позицию без двойного смещения.");
                        Assert.AreEqual(90, vm.ProgressValue, 0.001);
                        Assert.AreEqual(90, slider.Value, 0.001);
                    }
                    finally
                    {
                        window.Close();
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        [TestMethod]
        public void MultiSelection_UpdatesCountHeaderToolTipAndSelectAllCommand()
        {
            Assert.IsFalse(_viewModel.SelectAllCommand.CanExecute(null));
            Assert.AreEqual(0, _viewModel.SelectedTrackCount);
            Assert.AreEqual("Плейлист", _viewModel.PlaylistHeaderText);
            Assert.AreEqual("Удалить трек (ПКМ — очистить плейлист)", _viewModel.RemoveButtonToolTip);

            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            TrackItem t3 = TestData.CreateTrack("Three");
            _playList.AddTracks(new[] { t1, t2, t3 });

            Assert.IsTrue(_viewModel.SelectAllCommand.CanExecute(null));

            _viewModel.UpdateSelectedTracks(new[] { t1 });
            Assert.AreEqual(1, _viewModel.SelectedTrackCount);
            Assert.AreEqual("Плейлист", _viewModel.PlaylistHeaderText);
            Assert.AreEqual("Удалить трек (ПКМ — очистить плейлист)", _viewModel.RemoveButtonToolTip);

            _viewModel.UpdateSelectedTracks(new[] { t3, t1 });
            Assert.AreEqual(2, _viewModel.SelectedTrackCount);
            Assert.AreSame(t1, _viewModel.SelectedTracks[0]);
            Assert.AreSame(t3, _viewModel.SelectedTracks[1]);
            Assert.AreEqual("Плейлист — выбрано: 2", _viewModel.PlaylistHeaderText);
            Assert.AreEqual("Удалить выбранные треки (2) (ПКМ — очистить плейлист)", _viewModel.RemoveButtonToolTip);
            Assert.IsTrue(_viewModel.RemoveSelectedTrackCommand.CanExecute(null));

            int syncRequests = 0;
            _viewModel.SelectionSyncRequested += (s, e) => syncRequests++;
            _viewModel.SelectAllCommand.Execute(null);

            Assert.AreEqual(3, _viewModel.SelectedTrackCount);
            Assert.AreEqual("Плейлист — выбрано: 3", _viewModel.PlaylistHeaderText);
            Assert.AreEqual("Удалить выбранные треки (3) (ПКМ — очистить плейлист)", _viewModel.RemoveButtonToolTip);
            Assert.AreEqual(1, syncRequests);
        }

        [TestMethod]
        public void RemoveSelectedTracks_BatchDeletion_SelectsNearestSurvivingAndHandlesPlayingAndEmpty()
        {
            TrackItem t0 = TestData.CreateTrack("T0", path: @"C:\Music\t0.mp3");
            TrackItem t1 = TestData.CreateTrack("T1", path: @"C:\Music\t1.mp3");
            TrackItem t2 = TestData.CreateTrack("T2", path: @"C:\Music\t2.mp3");
            TrackItem t3 = TestData.CreateTrack("T3", path: @"C:\Music\t3.mp3");
            TrackItem t4 = TestData.CreateTrack("T4", path: @"C:\Music\t4.mp3");
            _playList.AddTracks(new[] { t0, t1, t2, t3, t4 });

            // Играет t2; выделяем t1 и t2 -> после удаления остаются [t0, t3, t4],
            // воспроизведение переходит на t3, а выделение — на позицию первого удалённого (индекс 1 -> t3).
            _viewModel.PlaySelectedCommand.Execute(t2);
            _viewModel.UpdateSelectedTracks(new[] { t1, t2 });

            _viewModel.RemoveSelectedTrackCommand.Execute(null);

            Assert.AreEqual(3, _viewModel.TotalTracks);
            Assert.AreSame(t0, _viewModel.Tracks[0]);
            Assert.AreSame(t3, _viewModel.Tracks[1]);
            Assert.AreSame(t4, _viewModel.Tracks[2]);
            Assert.AreSame(t3, _session.CurrentTrack);
            Assert.IsTrue(_viewModel.IsPlaying);
            Assert.AreEqual(t3.Path, _audioPlayer.LoadedPaths[_audioPlayer.LoadedPaths.Count - 1]);
            Assert.AreEqual(1, _viewModel.SelectedTrackCount);
            Assert.AreSame(t3, _viewModel.SelectedTrack);
            Assert.AreEqual("Плейлист", _viewModel.PlaylistHeaderText);

            // Удаляем хвост [t3, t4] -> остаётся t0, он же становится выделенным и начинает играть.
            _viewModel.UpdateSelectedTracks(new[] { t3, t4 });
            _viewModel.RemoveSelectedTrackCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(t0, _viewModel.Tracks[0]);
            Assert.AreSame(t0, _viewModel.SelectedTrack);
            Assert.AreSame(t0, _session.CurrentTrack);
            Assert.IsTrue(_viewModel.IsPlaying);

            // Удаляем последний оставшийся трек -> плейлист пуст, выделение пустое, источник выгружен.
            _viewModel.RemoveSelectedTrackCommand.Execute(null);

            Assert.AreEqual(0, _viewModel.TotalTracks);
            Assert.AreEqual(0, _viewModel.SelectedTrackCount);
            Assert.IsNull(_viewModel.SelectedTrack);
            Assert.IsFalse(_viewModel.IsPlaying);
            Assert.IsFalse(_viewModel.RemoveSelectedTrackCommand.CanExecute(null));
            Assert.AreEqual(1, _audioPlayer.UnloadCalls);
        }

        [TestMethod]
        public void MainWindow_MultiSelectHeaderToolTipAndShortcuts_SynchronizeWithListBox()
        {
            Exception threadException = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    if (System.Windows.Application.Current == null)
                    {
                        var app = new App
                        {
                            ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
                        };
                        app.InitializeComponent();
                    }

                    var playList = new PlayList();
                    TrackItem t0 = TestData.CreateTrack("First");
                    TrackItem t1 = TestData.CreateTrack("Second");
                    TrackItem t2 = TestData.CreateTrack("Third");
                    TrackItem t3 = TestData.CreateTrack("Fourth");
                    playList.AddTracks(new[] { t0, t1, t2, t3 });

                    var session = new PlaybackSession(playList);
                    var audio = new FakeAudioPlayerService();
                    var vm = new MainViewModel(
                        session,
                        new FakeTrackMetadataService(),
                        new FakePlaylistStorageService(),
                        audio,
                        new FakeDialogService());

                    var window = new MainWindow(vm)
                    {
                        ShowInTaskbar = false,
                        Left = -3000,
                        Top = -3000
                    };

                    try
                    {
                        window.Show();
                        FlushDispatcher();
                        window.UpdateLayout();

                        var listBox = (System.Windows.Controls.ListBox)window.FindName("LbxTreks");
                        var groupBox = (System.Windows.Controls.GroupBox)window.FindName("PlaylistGroupBox");
                        var removeButton = (System.Windows.Controls.Button)window.FindName("BtnRemoveTrack");

                        Assert.AreEqual(System.Windows.Controls.SelectionMode.Extended, listBox.SelectionMode);
                        Assert.AreEqual("Плейлист", groupBox.Header);
                        Assert.AreEqual("Удалить трек (ПКМ — очистить плейлист)", removeButton.ToolTip);

                        // Проверяем наличие Window-level горячих клавиш Ctrl+A и Delete.
                        bool hasCtrlA = false;
                        bool hasDelete = false;
                        foreach (System.Windows.Input.InputBinding binding in window.InputBindings)
                        {
                            if (binding is System.Windows.Input.KeyBinding kb)
                            {
                                if (kb.Key == System.Windows.Input.Key.A && kb.Modifiers == System.Windows.Input.ModifierKeys.Control)
                                    hasCtrlA = ReferenceEquals(kb.Command, vm.SelectAllCommand);
                                if (kb.Key == System.Windows.Input.Key.Delete && kb.Modifiers == System.Windows.Input.ModifierKeys.None)
                                    hasDelete = ReferenceEquals(kb.Command, vm.RemoveSelectedTrackCommand);
                            }
                        }

                        Assert.IsTrue(hasCtrlA, "Окно должно обрабатывать Ctrl+A через SelectAllCommand.");
                        Assert.IsTrue(hasDelete, "Окно должно обрабатывать Delete через RemoveSelectedTrackCommand.");

                        // Выделяем два несмежных трека в ListBox -> проверяем синхронизацию с ViewModel, GroupBox и ToolTip.
                        listBox.SelectedItems.Add(t1);
                        listBox.SelectedItems.Add(t3);
                        FlushDispatcher();

                        Assert.AreEqual(2, vm.SelectedTrackCount);
                        Assert.AreEqual("Плейлист — выбрано: 2", groupBox.Header);
                        Assert.AreEqual("Удалить выбранные треки (2) (ПКМ — очистить плейлист)", removeButton.ToolTip);

                        // Удаляем выбранные треки кнопкой/командой -> остаются [t0, t2], в ListBox выделен t2 (позиция 1).
                        vm.RemoveSelectedTrackCommand.Execute(null);
                        FlushDispatcher();

                        Assert.AreEqual(2, vm.TotalTracks);
                        Assert.AreEqual(1, listBox.SelectedItems.Count);
                        Assert.AreSame(t2, listBox.SelectedItems[0]);
                        Assert.AreEqual("Плейлист", groupBox.Header);
                        Assert.AreEqual("Удалить трек (ПКМ — очистить плейлист)", removeButton.ToolTip);

                        // Выделяем всё через SelectAllCommand (эквивалент Ctrl+A при фокусе на кнопке панели).
                        removeButton.Focus();
                        vm.SelectAllCommand.Execute(null);
                        FlushDispatcher();

                        Assert.AreEqual(2, listBox.SelectedItems.Count);
                        Assert.AreEqual("Плейлист — выбрано: 2", groupBox.Header);

                        // Имитируем нажатие клавиши Delete при фокусе на кнопке панели -> удаляются все треки.
                        var deleteArgs = new System.Windows.Input.KeyEventArgs(
                            System.Windows.Input.Keyboard.PrimaryDevice,
                            System.Windows.PresentationSource.FromVisual(window),
                            0,
                            System.Windows.Input.Key.Delete)
                        {
                            RoutedEvent = System.Windows.UIElement.KeyDownEvent
                        };
                        removeButton.RaiseEvent(deleteArgs);
                        FlushDispatcher();

                        Assert.AreEqual(0, vm.TotalTracks);
                        Assert.AreEqual(0, listBox.SelectedItems.Count);
                        Assert.AreEqual("Плейлист", groupBox.Header);
                    }
                    finally
                    {
                        window.Close();
                        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        private static void FlushDispatcher()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new System.Windows.Threading.DispatcherOperationCallback(f =>
                {
                    ((System.Windows.Threading.DispatcherFrame)f).Continue = false;
                    return null;
                }),
                frame);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
    }
}
