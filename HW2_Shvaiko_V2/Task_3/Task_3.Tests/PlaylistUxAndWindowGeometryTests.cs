using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_3.Models;
using Task_3.Services;
using Task_3.Tests.Fakes;
using Task_3.ViewModels;
using Task_3.Views;

namespace Task_3.Tests
{
    [TestClass]
    public class PlaylistUxAndWindowGeometryTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampUxTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void PlayList_MoveTracksUpAndDown_SingleAndMultiSelect_PreservesOrderAndReindexes()
        {
            var playList = new PlayList();
            TrackItem a = TestData.CreateTrack("A");
            TrackItem b = TestData.CreateTrack("B");
            TrackItem c = TestData.CreateTrack("C");
            TrackItem d = TestData.CreateTrack("D");
            playList.AddTracks(new[] { a, b, c, d });

            // Верхний элемент нельзя сдвинуть вверх.
            Assert.IsFalse(playList.CanMoveTracksUp(new[] { a }));
            Assert.IsFalse(playList.MoveTracksUp(new[] { a }));

            // Нижний элемент нельзя сдвинуть вниз.
            Assert.IsFalse(playList.CanMoveTracksDown(new[] { d }));
            Assert.IsFalse(playList.MoveTracksDown(new[] { d }));

            // Сдвиг блока [C, D] вверх -> [A, C, D, B].
            Assert.IsTrue(playList.CanMoveTracksUp(new[] { c, d }));
            Assert.IsTrue(playList.MoveTracksUp(new[] { c, d }));
            CollectionAssert.AreEqual(new[] { a, c, d, b }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, playList.Tracks.Select(t => t.Id).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, playList.Tracks.Select(t => t.DisplayNumber).ToArray());

            // Разрозненное выделение [A, D] вверх -> A остаётся на 0, D поднимается на 1 -> [A, D, C, B].
            Assert.IsTrue(playList.MoveTracksUp(new[] { a, d }));
            CollectionAssert.AreEqual(new[] { a, d, c, b }, playList.Tracks.ToArray());

            // Сдвиг [A, D] вниз -> [C, A, D, B].
            Assert.IsTrue(playList.CanMoveTracksDown(new[] { a, d }));
            Assert.IsTrue(playList.MoveTracksDown(new[] { a, d }));
            CollectionAssert.AreEqual(new[] { c, a, d, b }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, playList.Tracks.Select(t => t.Id).ToArray());
        }

        [TestMethod]
        public void PlayList_MoveTracksToIndex_DragDropUpDownMultiSelectAndBoundaries()
        {
            var playList = new PlayList();
            TrackItem a = TestData.CreateTrack("A");
            TrackItem b = TestData.CreateTrack("B");
            TrackItem c = TestData.CreateTrack("C");
            TrackItem d = TestData.CreateTrack("D");
            TrackItem e = TestData.CreateTrack("E");
            playList.AddTracks(new[] { a, b, c, d, e });

            // Одиночный элемент B(1) перетаскивается вниз на D(3) -> [A, C, D, B, E].
            Assert.IsTrue(playList.MoveTracksToIndex(new[] { b }, 3));
            CollectionAssert.AreEqual(new[] { a, c, d, b, e }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, playList.Tracks.Select(t => t.Id).ToArray());

            // Одиночный элемент B(3) перетаскивается вверх на C(1) -> [A, B, C, D, E].
            Assert.IsTrue(playList.MoveTracksToIndex(new[] { b }, 1));
            CollectionAssert.AreEqual(new[] { a, b, c, d, e }, playList.Tracks.ToArray());

            // Перетаскивание на самого себя -> false, порядок не меняется.
            Assert.IsFalse(playList.MoveTracksToIndex(new[] { b }, 1));

            // Мультивыделение [A, B] перетаскивается вниз на C(2) -> [C, A, B, D, E].
            Assert.IsTrue(playList.MoveTracksToIndex(new[] { a, b }, 2));
            CollectionAssert.AreEqual(new[] { c, a, b, d, e }, playList.Tracks.ToArray());

            // Перетаскивание в пустую область в конце списка (index == Count) -> [A, B, D, E, C].
            Assert.IsTrue(playList.MoveTracksToIndex(new[] { c }, playList.Tracks.Count));
            CollectionAssert.AreEqual(new[] { a, b, d, e, c }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, playList.Tracks.Select(t => t.Id).ToArray());
        }

        [TestMethod]
        public void WindowBounds_ConstrainToScreen_ValidatesMultiMonitorDisconnectedMonitorAndInvalidValues()
        {
            var singlePrimary = new Rect(0, 0, 1920, 1040);
            var dualVirtual = new Rect(0, 0, 3840, 1080);

            // 1. Валидная позиция на втором мониторе сохраняется без изменений.
            WindowBounds onSecondMonitor = WindowBounds.ConstrainToScreen(
                new WindowBounds(2100, 120, 520, 600),
                dualVirtual,
                singlePrimary,
                minWidth: 400,
                minHeight: 400);
            Assert.IsNotNull(onSecondMonitor);
            Assert.AreEqual(2100, onSecondMonitor.Left, 0.001);
            Assert.AreEqual(120, onSecondMonitor.Top, 0.001);
            Assert.AreEqual(520, onSecondMonitor.Width, 0.001);
            Assert.AreEqual(600, onSecondMonitor.Height, 0.001);

            // 2. Второй монитор отключён -> окно возвращается в пределы основного монитора.
            WindowBounds disconnected = WindowBounds.ConstrainToScreen(
                new WindowBounds(2100, 120, 520, 600),
                singlePrimary,
                singlePrimary,
                minWidth: 400,
                minHeight: 400);
            Assert.IsNotNull(disconnected);
            Assert.IsTrue(disconnected.Left >= singlePrimary.Left);
            Assert.IsTrue(disconnected.Left + disconnected.Width <= singlePrimary.Right);
            Assert.IsTrue(disconnected.Top >= singlePrimary.Top);
            Assert.IsTrue(disconnected.Top + disconnected.Height <= singlePrimary.Bottom);

            // 3. Слишком маленький/большой размер ограничивается minWidth/minHeight и экраном.
            WindowBounds clampedSize = WindowBounds.ConstrainToScreen(
                new WindowBounds(100, 100, 200, 3000),
                singlePrimary,
                singlePrimary,
                minWidth: 400,
                minHeight: 400);
            Assert.IsNotNull(clampedSize);
            Assert.AreEqual(400, clampedSize.Width, 0.001);
            Assert.AreEqual(1040, clampedSize.Height, 0.001);

            // 4. Заголовок выше верхней границы экрана -> возвращается в видимую область.
            WindowBounds aboveTop = WindowBounds.ConstrainToScreen(
                new WindowBounds(100, -50, 450, 500),
                singlePrimary,
                singlePrimary,
                minWidth: 400,
                minHeight: 400);
            Assert.IsNotNull(aboveTop);
            Assert.IsTrue(aboveTop.Top >= singlePrimary.Top);

            // 5. NaN / Infinity / нулевые размеры -> null.
            Assert.IsNull(WindowBounds.ConstrainToScreen(null, singlePrimary, singlePrimary, 400, 400));
            Assert.IsNull(WindowBounds.ConstrainToScreen(new WindowBounds(double.NaN, 10, 400, 450), singlePrimary, singlePrimary, 400, 400));
            Assert.IsNull(WindowBounds.ConstrainToScreen(new WindowBounds(10, 10, 0, 450), singlePrimary, singlePrimary, 400, 400));
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsWindowBounds_AndReadsLegacyXmlWithoutWindowBounds()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                TrackPath = @"C:\Music\Song.mp3",
                TrackIndex = 0,
                PositionSeconds = 25.5,
                RestorePaused = true,
                Volume = 65,
                Balance = 10,
                WindowBounds = new WindowBounds(250, 140, 540, 620)
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.IsNotNull(loaded.State.WindowBounds);
            Assert.AreEqual(250, loaded.State.WindowBounds.Left, 0.001);
            Assert.AreEqual(140, loaded.State.WindowBounds.Top, 0.001);
            Assert.AreEqual(540, loaded.State.WindowBounds.Width, 0.001);
            Assert.AreEqual(620, loaded.State.WindowBounds.Height, 0.001);

            // Старый XML без элемента <WindowBounds> читается без ошибок с WindowBounds == null.
            string legacyPath = Path.Combine(_tempDir, "legacySession.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><TrackPath>C:\\Music\\Old.mp3</TrackPath><TrackIndex>0</TrackIndex><PositionSeconds>12</PositionSeconds><RestorePaused>true</RestorePaused><Volume>60</Volume><Balance>0</Balance><IsShuffle>false</IsShuffle><IsRepeat>false</IsRepeat></SessionState>");

            SessionStateLoadResult legacyLoaded = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacyLoaded.FileExists);
            Assert.AreEqual(@"C:\Music\Old.mp3", legacyLoaded.State.TrackPath);
            Assert.IsNull(legacyLoaded.State.WindowBounds);
        }

        [TestMethod]
        public void MainViewModel_SearchFilter_FiltersByTitleArtistAlbumFileName_ScopesSelectAllAndUpdatesHeader()
        {
            var playList = new PlayList();
            TrackItem t1 = new TrackItem(@"C:\Music\bohemian_rhapsody.mp3", "Queen", "A Night at the Opera", "Bohemian Rhapsody", "05:55", "320", "44,1");
            TrackItem t2 = new TrackItem(@"C:\Music\unsainted.mp3", "Slipknot", "We Are Not Your Kind", "Unsainted", "04:20", "320", "44,1");
            TrackItem t3 = new TrackItem(@"C:\Music\killer_queen.mp3", "Queen", "Sheer Heart Attack", "Killer Queen", "03:00", "320", "44,1");
            playList.AddTracks(new[] { t1, t2, t3 });

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService()))
            {
                Assert.IsFalse(vm.IsFiltering);
                Assert.AreEqual(3, vm.FilteredTracks.Count);
                Assert.AreEqual("Плейлист", vm.PlaylistHeaderText);
                Assert.IsFalse(vm.ClearSearchCommand.CanExecute(null));

                // Фильтрация по исполнителю (регистронезависимо).
                vm.SearchQuery = "queen";
                Assert.IsTrue(vm.IsFiltering);
                Assert.IsTrue(vm.ClearSearchCommand.CanExecute(null));
                CollectionAssert.AreEqual(new[] { t1, t3 }, vm.FilteredTracks.ToArray());
                Assert.AreEqual("Плейлист (найдено: 2 из 3)", vm.PlaylistHeaderText);

                // SelectAll при активном фильтре выделяет только видимые треки.
                vm.SelectAllCommand.Execute(null);
                CollectionAssert.AreEqual(new[] { t1, t3 }, vm.SelectedTracks.ToArray());
                Assert.AreEqual("Плейлист (найдено: 2 из 3) — выбрано: 2", vm.PlaylistHeaderText);

                // Фильтрация по альбому.
                vm.SearchQuery = "Opera";
                CollectionAssert.AreEqual(new[] { t1 }, vm.FilteredTracks.ToArray());
                // Скрытый t3 автоматически убирается из выделения.
                CollectionAssert.AreEqual(new[] { t1 }, vm.SelectedTracks.ToArray());

                // Фильтрация по имени файла.
                vm.SearchQuery = "unsainted.mp3";
                CollectionAssert.AreEqual(new[] { t2 }, vm.FilteredTracks.ToArray());
                Assert.AreEqual(0, vm.SelectedTrackCount);

                // Очистка поиска возвращает весь список.
                vm.ClearSearchCommand.Execute(null);
                Assert.IsFalse(vm.IsFiltering);
                Assert.AreEqual(string.Empty, vm.SearchQuery);
                CollectionAssert.AreEqual(new[] { t1, t2, t3 }, vm.FilteredTracks.ToArray());
                Assert.AreEqual("Плейлист", vm.PlaylistHeaderText);
            }
        }

        [TestMethod]
        public void MainViewModel_ReorderCommandsAndDragDrop_PreservePlaybackAndDisableWhileFiltering()
        {
            var playList = new PlayList();
            TrackItem t0 = TestData.CreateTrack("Alpha");
            TrackItem t1 = TestData.CreateTrack("Beta");
            TrackItem t2 = TestData.CreateTrack("Gamma");
            playList.AddTracks(new[] { t0, t1, t2 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };

            using (var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService()))
            {
                // Запускаем Beta, затем перемещаем его вверх -> воспроизведение не прерывается!
                vm.PlaySelectedCommand.Execute(t1);
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreSame(t1, session.CurrentTrack);
                Assert.AreEqual(1, audio.LoadedPaths.Count);

                Assert.IsTrue(vm.MoveSelectedTracksUpCommand.CanExecute(null));
                vm.MoveSelectedTracksUpCommand.Execute(null);

                CollectionAssert.AreEqual(new[] { t1, t0, t2 }, vm.Tracks.ToArray());
                CollectionAssert.AreEqual(new[] { t1, t0, t2 }, vm.FilteredTracks.ToArray());
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreSame(t1, session.CurrentTrack);
                Assert.AreEqual(1, audio.LoadedPaths.Count, "Переупорядочивание не должно перезагружать текущий трек.");
                Assert.AreSame(t1, vm.SelectedTrack);
                Assert.IsFalse(vm.MoveSelectedTracksUpCommand.CanExecute(null));
                Assert.IsTrue(vm.MoveSelectedTracksDownCommand.CanExecute(null));

                // Next после перемещения следует новому порядку (после t1 идёт t0).
                vm.NextCommand.Execute(null);
                Assert.AreSame(t0, session.CurrentTrack);

                // Drag&Drop перемещение t2 на позицию 0 -> [t2, t1, t0].
                Assert.IsTrue(vm.MoveTracksToIndex(new[] { t2 }, 0));
                CollectionAssert.AreEqual(new[] { t2, t1, t0 }, vm.Tracks.ToArray());
                Assert.AreSame(t2, vm.SelectedTrack);

                // При активном поиске переупорядочивание отключено.
                vm.SearchQuery = "a";
                Assert.IsFalse(vm.MoveSelectedTracksUpCommand.CanExecute(null));
                Assert.IsFalse(vm.MoveSelectedTracksDownCommand.CanExecute(null));
                Assert.IsFalse(vm.MoveTracksToIndex(new[] { t2 }, 2));
            }
        }

        [TestMethod]
        public void MainViewModel_ScrollToTrackRequested_FiresOnNextPreviousAndMediaEndedWithoutMutatingSelection()
        {
            var playList = new PlayList();
            TrackItem t0 = TestData.CreateTrack("First");
            TrackItem t1 = TestData.CreateTrack("Second");
            TrackItem t2 = TestData.CreateTrack("Third");
            playList.AddTracks(new[] { t0, t1, t2 });

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var scrolledTracks = new List<TrackItem>();

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService()))
            {
                vm.ScrollToTrackRequested += (s, track) => scrolledTracks.Add(track);

                // Пользователь выделил t2 вручную, затем запускает Play -> скролл к t0, выделение t2 сохраняется.
                vm.SelectedTrack = t2;
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(1, scrolledTracks.Count);
                Assert.AreSame(t0, scrolledTracks[0]);
                Assert.AreSame(t2, vm.SelectedTrack);

                // Next -> скролл к t1, выделение t2 сохраняется.
                vm.NextCommand.Execute(null);
                Assert.AreEqual(2, scrolledTracks.Count);
                Assert.AreSame(t1, scrolledTracks[1]);
                Assert.AreSame(t2, vm.SelectedTrack);

                // MediaEnded -> автопереход и скролл к t2.
                audio.RaiseMediaEnded();
                Assert.AreEqual(3, scrolledTracks.Count);
                Assert.AreSame(t2, scrolledTracks[2]);

                // Previous -> скролл к t1.
                vm.PreviousCommand.Execute(null);
                Assert.AreEqual(4, scrolledTracks.Count);
                Assert.AreSame(t1, scrolledTracks[3]);
            }
        }

        [TestMethod]
        public async Task MainViewModel_WindowBounds_RestoredOnInitializeAndPersistedOnShutdown()
        {
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    Volume = 60,
                    WindowBounds = new WindowBounds(180, 90, 510, 610)
                }
            };

            WindowBounds eventBounds = null;
            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage);

            vm.WindowBoundsRestored += (s, b) => eventBounds = b;
            await vm.InitializeAsync();

            Assert.IsNotNull(eventBounds);
            Assert.AreEqual(180, eventBounds.Left, 0.001);
            Assert.AreEqual(90, eventBounds.Top, 0.001);
            Assert.AreEqual(510, eventBounds.Width, 0.001);
            Assert.AreEqual(610, eventBounds.Height, 0.001);

            vm.UpdateWindowBounds(new WindowBounds(300, 200, 600, 700));
            vm.Shutdown();

            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            WindowBounds saved = sessionStorage.SavedCalls[0].State.WindowBounds;
            Assert.IsNotNull(saved);
            Assert.AreEqual(300, saved.Left, 0.001);
            Assert.AreEqual(200, saved.Top, 0.001);
            Assert.AreEqual(600, saved.Width, 0.001);
            Assert.AreEqual(700, saved.Height, 0.001);
        }

        [TestMethod]
        public void MainWindow_PlaylistSearchReorderAndAutoScroll_WorkInWpfUi()
        {
            RunInSta(() =>
            {
                var playList = new PlayList();
                var tracks = new List<TrackItem>();
                for (int i = 0; i < 30; i++)
                {
                    tracks.Add(TestData.CreateTrack(
                        $"Track {i:D2}",
                        artist: i % 5 == 0 ? "Queen" : "Other",
                        duration: "03:00",
                        path: $@"C:\Music\Track{i:D2}.mp3"));
                }

                playList.AddTracks(tracks);

                var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
                var vm = new MainViewModel(
                    new PlaybackSession(playList),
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

                    var searchBox = (TextBox)window.FindName("TxbPlaylistSearch");
                    var clearButton = (Button)window.FindName("BtnClearSearch");
                    var moveUpButton = (Button)window.FindName("BtnMoveTrackUp");
                    var moveDownButton = (Button)window.FindName("BtnMoveTrackDown");
                    var listBox = (ListBox)window.FindName("LbxTreks");

                    Assert.IsNotNull(searchBox);
                    Assert.IsNotNull(clearButton);
                    Assert.IsNotNull(moveUpButton);
                    Assert.IsNotNull(moveDownButton);
                    Assert.AreEqual(30, listBox.Items.Count);
                    Assert.AreEqual(Visibility.Collapsed, clearButton.Visibility);

                    // 1. Ввод поиска фильтрует ListBox и показывает кнопку очистки.
                    searchBox.Text = "Queen";
                    FlushDispatcher();
                    Assert.AreEqual(6, listBox.Items.Count);
                    Assert.AreEqual(Visibility.Visible, clearButton.Visibility);

                    // 2. Delete в поле поиска не удаляет выделенный трек.
                    vm.SelectedTrack = tracks[0];
                    FlushDispatcher();
                    KeyEventArgs deleteInSearch = RaiseKeyEvent(window, searchBox, UIElement.KeyDownEvent, Key.Delete);
                    Assert.IsTrue(deleteInSearch.Handled);
                    Assert.AreEqual(30, vm.TotalTracks);

                    // 3. Esc в поле поиска очищает запрос.
                    KeyEventArgs escInSearch = RaiseKeyEvent(window, searchBox, UIElement.KeyDownEvent, Key.Escape);
                    FlushDispatcher();
                    Assert.IsTrue(escInSearch.Handled);
                    Assert.AreEqual(string.Empty, vm.SearchQuery);
                    Assert.AreEqual(30, listBox.Items.Count);

                    // 4. Кнопки ▲ / ▼ переупорядочивают выделенный трек.
                    vm.SelectedTrack = tracks[1];
                    FlushDispatcher();
                    Assert.IsTrue(moveUpButton.Command.CanExecute(null));
                    moveUpButton.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreSame(tracks[1], vm.Tracks[0]);
                    Assert.AreSame(tracks[0], vm.Tracks[1]);

                    moveDownButton.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreSame(tracks[0], vm.Tracks[0]);
                    Assert.AreSame(tracks[1], vm.Tracks[1]);

                    // 5. Автопрокрутка при Previous (переход с 0-го на последний 29-й трек сдвигает ScrollViewer).
                    vm.PlayCommand.Execute(null);
                    FlushDispatcher();
                    ScrollViewer scrollViewer = FindVisualChild<ScrollViewer>(listBox);
                    Assert.IsNotNull(scrollViewer);
                    double initialOffset = scrollViewer.VerticalOffset;

                    vm.PreviousCommand.Execute(null);
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.IsTrue(scrollViewer.VerticalOffset > initialOffset,
                        "При переходе к последнему треку ListBox должен автоматически прокрутиться вниз.");
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [TestMethod]
        public void MainWindow_WindowBounds_RestoresValidatedGeometryAndSavesOnCloseInWpfUi()
        {
            RunInSta(() =>
            {
                Rect workArea = SystemParameters.WorkArea;
                double expectedLeft = workArea.Left + 60;
                double expectedTop = workArea.Top + 50;
                double expectedWidth = Math.Min(520, workArea.Width);
                double expectedHeight = Math.Min(580, workArea.Height);

                var sessionStorage = new FakeSessionStateService
                {
                    StoredState = new SessionState
                    {
                        WindowBounds = new WindowBounds(expectedLeft, expectedTop, expectedWidth, expectedHeight)
                    }
                };

                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService(),
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    sessionStorage);

                var window = new MainWindow(vm)
                {
                    ShowInTaskbar = false
                };

                try
                {
                    window.Show();
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.AreEqual(expectedWidth, window.Width, 1.0);
                    Assert.AreEqual(expectedHeight, window.Height, 1.0);
                    Assert.AreEqual(expectedLeft, window.Left, 1.0);
                    Assert.AreEqual(expectedTop, window.Top, 1.0);

                    // Изменяем размер и закрываем окно -> новая геометрия сохраняется в sessionState.
                    double resizedWidth = Math.Min(560, workArea.Width);
                    double resizedHeight = Math.Min(610, workArea.Height);
                    window.Width = resizedWidth;
                    window.Height = resizedHeight;
                    FlushDispatcher();
                    window.UpdateLayout();
                }
                finally
                {
                    window.Close();
                }

                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                WindowBounds saved = sessionStorage.SavedCalls[0].State.WindowBounds;
                Assert.IsNotNull(saved);
                Assert.AreEqual(Math.Min(560, workArea.Width), saved.Width, 2.0);
                Assert.AreEqual(Math.Min(610, workArea.Height), saved.Height, 2.0);
            });
        }

        private static KeyEventArgs RaiseKeyEvent(Window window, UIElement target, RoutedEvent routedEvent, Key key)
        {
            PresentationSource source = PresentationSource.FromVisual(window);
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = routedEvent
            };
            target.RaiseEvent(args);
            return args;
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
                return null;

            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;

                T nested = FindVisualChild<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private static void RunInSta(Action action)
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        var app = new App
                        {
                            ShutdownMode = ShutdownMode.OnExplicitShutdown
                        };
                        app.InitializeComponent();
                    }

                    action();
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        private static void FlushDispatcher()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new DispatcherOperationCallback(f =>
                {
                    ((DispatcherFrame)f).Continue = false;
                    return null;
                }),
                frame);
            Dispatcher.PushFrame(frame);
        }
    }
}
