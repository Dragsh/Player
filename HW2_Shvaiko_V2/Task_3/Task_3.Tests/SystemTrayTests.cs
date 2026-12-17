using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_3.Models;
using Task_3.Properties;
using Task_3.Services;
using Task_3.Tests.Fakes;
using Task_3.ViewModels;
using Task_3.Views;

namespace Task_3.Tests
{
    [TestClass]
    public class SystemTrayTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampTrayTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsTraySettings_AndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                Volume = 65,
                MinimizeToTray = true,
                ShowTrackNotifications = false
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.IsTrue(loaded.State.MinimizeToTray);
            Assert.IsFalse(loaded.State.ShowTrackNotifications);

            // Старый XML без полей трея безопасно читается с MinimizeToTray=false и ShowTrackNotifications=true.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><Balance>0</Balance><IsShuffle>false</IsShuffle><IsRepeat>false</IsRepeat></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.IsFalse(legacy.State.MinimizeToTray);
            Assert.IsTrue(legacy.State.ShowTrackNotifications);
        }

        [TestMethod]
        public void TrayIconState_FormatsAndTruncatesToolTipAndNotificationBody_AndWinFormsAdapterUpdatesAndDisposesSafely()
        {
            TrackItem longTrack = TestData.CreateTrack(
                title: "A Very Long Symphony Movement Name That Easily Exceeds Sixty Three Characters",
                artist: "Orchestra With An Extremely Long Name",
                duration: "07:45",
                album: "Complete Recordings");

            string playingTip = TrayIconState.FormatToolTip(Resources.AppTitle, longTrack, PlaybackState.Playing);
            Assert.IsTrue(playingTip.Length <= TrayIconState.MaxToolTipLength,
                $"Подсказка трея не должна превышать {TrayIconState.MaxToolTipLength} символов, получено {playingTip.Length}.");
            Assert.IsTrue(playingTip.EndsWith("…"));
            StringAssert.Contains(playingTip, "▶ ");

            string pausedTip = TrayIconState.FormatToolTip(Resources.AppTitle, TestData.CreateTrack("Song", "Band"), PlaybackState.Paused);
            StringAssert.Contains(pausedTip, "⏸ Band - Song");

            string emptyTip = TrayIconState.FormatToolTip(Resources.AppTitle, null, PlaybackState.Stopped);
            Assert.AreEqual(Resources.AppTitle, emptyTip);

            string body = TrayIconState.FormatTrackNotificationBody(longTrack);
            StringAssert.Contains(body, longTrack.DisplayTitle);
            StringAssert.Contains(body, "Complete Recordings (07:45)");

            // Проверяем реальный WinFormsTrayIconService на STA-потоке: обновление с длинной подсказкой, скрытие и идемпотентный Dispose.
            RunOnStaThread(() =>
            {
                using (var adapter = new WinFormsTrayIconService())
                {
                    adapter.UpdateState(new TrayIconState(
                        isVisible: false,
                        toolTipText: new string('A', 120),
                        isWindowHiddenToTray: true,
                        isPlaying: true,
                        hasTracks: true,
                        hasCurrentTrack: true,
                        isMuted: true,
                        minimizeToTrayEnabled: true,
                        trackNotificationsEnabled: true));

                    Assert.IsFalse(adapter.IsIconVisible);
                    Assert.AreEqual(TrayIconState.MaxToolTipLength, adapter.CurrentToolTip.Length);

                    adapter.Dispose();
                    adapter.Dispose();
                    Assert.IsFalse(adapter.IsIconVisible);
                }
            });
        }

        [TestMethod]
        public async Task MainViewModel_TrayIconStateSyncAndContextMenuEvents_ControlPlaybackSettingsAndDispose()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("Track One", "Artist A", "03:10", path: @"C:\Music\t1.mp3");
            TrackItem t2 = TestData.CreateTrack("Track Two", "Artist B", "04:20", path: @"C:\Music\t2.mp3");
            playList.AddTracks(new[] { t1, t2 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var tray = new FakeTrayIconService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    MinimizeToTray = true,
                    ShowTrackNotifications = false
                }
            };

            var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage,
                new FakeErrorLogService(),
                new FakeAppVersionProvider("0.8.0-beta.1"),
                tray);

            Assert.IsTrue(vm.IsTrayAvailable);
            Assert.IsNotNull(tray.LastState);
            Assert.IsTrue(tray.LastState.IsVisible);
            Assert.IsTrue(tray.LastState.HasTracks);
            Assert.IsFalse(tray.LastState.IsPlaying);
            Assert.IsFalse(vm.MinimizeToTray);
            Assert.IsTrue(vm.ShowTrackNotifications);

            await vm.InitializeAsync();
            Assert.IsTrue(vm.MinimizeToTray);
            Assert.IsFalse(vm.ShowTrackNotifications);
            Assert.IsTrue(tray.LastState.MinimizeToTrayEnabled);
            Assert.IsFalse(tray.LastState.TrackNotificationsEnabled);

            int hideRequests = 0;
            int restoreRequests = 0;
            int exitRequests = 0;
            vm.HideToTrayRequested += (s, e) => hideRequests++;
            vm.RestoreWindowRequested += (s, e) => restoreRequests++;
            vm.ExitRequested += (s, e) => exitRequests++;

            // Управление воспроизведением и режимами из контекстного меню трея.
            tray.RaisePlayPause();
            Assert.IsTrue(vm.IsPlaying);
            Assert.AreSame(t1, session.CurrentTrack);
            Assert.IsTrue(tray.LastState.IsPlaying);
            StringAssert.Contains(tray.LastState.ToolTipText, "▶ Artist A - Track One");

            tray.RaiseNextTrack();
            Assert.AreSame(t2, session.CurrentTrack);
            StringAssert.Contains(tray.LastState.ToolTipText, "▶ Artist B - Track Two");

            tray.RaisePreviousTrack();
            Assert.AreSame(t1, session.CurrentTrack);

            tray.RaisePlayPause();
            Assert.IsTrue(vm.IsPaused);
            Assert.IsFalse(tray.LastState.IsPlaying);
            StringAssert.Contains(tray.LastState.ToolTipText, "⏸ Artist A - Track One");

            tray.RaiseToggleMute();
            Assert.IsTrue(vm.IsMuted);
            Assert.IsTrue(tray.LastState.IsMuted);

            tray.RaiseStop();
            Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
            Assert.IsFalse(tray.LastState.IsPlaying);

            // Переключение видимости окна и настроек из меню трея.
            tray.RaiseToggleWindowVisibility();
            Assert.AreEqual(1, hideRequests);
            vm.SetWindowHiddenToTray(true);
            Assert.IsTrue(tray.LastState.IsWindowHiddenToTray);

            tray.RaiseToggleWindowVisibility();
            Assert.AreEqual(1, restoreRequests);
            tray.RaiseRestoreWindow();
            Assert.AreEqual(2, restoreRequests);

            tray.RaiseToggleMinimizeToTray();
            Assert.IsFalse(vm.MinimizeToTray);
            tray.RaiseToggleTrackNotifications();
            Assert.IsTrue(vm.ShowTrackNotifications);

            tray.RaiseExit();
            Assert.AreEqual(1, exitRequests);

            // Shutdown сохраняет настройки трея и корректно освобождает ITrayIconService.
            vm.Shutdown();
            Assert.AreEqual(1, tray.DisposeCalls);
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.IsFalse(sessionStorage.SavedCalls[0].State.MinimizeToTray);
            Assert.IsTrue(sessionStorage.SavedCalls[0].State.ShowTrackNotifications);

            // Раннее ручное изменение настроек трея до завершения InitializeAsync не перезаписывается.
            var gate = new TaskCompletionSource<SessionStateLoadResult>();
            var delayedStorage = new FakeSessionStateService { OnLoadAsync = (p, ct) => gate.Task };
            using (var vm2 = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                delayedStorage,
                trayIcon: new FakeTrayIconService()))
            {
                Task initTask = vm2.InitializeAsync();
                vm2.MinimizeToTray = true;
                vm2.ShowTrackNotifications = false;

                gate.SetResult(new SessionStateLoadResult(true, new SessionState
                {
                    MinimizeToTray = false,
                    ShowTrackNotifications = true
                }));

                await initTask;
                Assert.IsTrue(vm2.MinimizeToTray);
                Assert.IsFalse(vm2.ShowTrackNotifications);
            }
        }

        [TestMethod]
        public void MainViewModel_TrackChangeNotifications_FireOnNewTrackAndAutoAdvance_SuppressOnPauseBrokenAndDisabled()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("First", "Band A", "02:30", path: @"C:\Music\1.mp3", album: "Debut");
            TrackItem t2Broken = TestData.CreateTrack("Broken", "Band X", "03:00", path: @"C:\Music\broken.mp3");
            TrackItem t3 = TestData.CreateTrack("Third", "Band C", "04:05", path: @"C:\Music\3.mp3", album: "Encore");
            playList.AddTracks(new[] { t1, t2Broken, t3 });

            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromMinutes(3),
                FailLoadWithMessage = path => path.Contains("broken") ? "Файл повреждён" : null
            };
            var tray = new FakeTrayIconService();

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                new FakeErrorLogService(),
                trayIcon: tray))
            {
                // 1. Запуск первого трека -> одно уведомление.
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(1, tray.Notifications.Count);
                Assert.AreEqual(Resources.TrayNotificationNowPlayingTitle, tray.Notifications[0].Title);
                StringAssert.Contains(tray.Notifications[0].Message, "Band A - First");
                StringAssert.Contains(tray.Notifications[0].Message, "Debut (02:30)");

                // 2. Пауза и возобновление того же трека не дублируют уведомление.
                vm.PauseCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(1, tray.Notifications.Count);

                // 3. Автопереход пропускает битый трек (без уведомления) и уведомляет только о рабочем t3.
                audio.RaiseMediaEnded();
                Assert.AreEqual(2, tray.Notifications.Count);
                StringAssert.Contains(tray.Notifications[1].Message, "Band C - Third");

                // 4. Повтор одного трека (Repeat One) не спамит уведомлением при каждом круге того же трека.
                vm.RepeatMode = RepeatMode.One;
                audio.RaiseMediaEnded();
                Assert.AreEqual(2, tray.Notifications.Count);

                // 5. После Stop повторный запуск снова показывает уведомление.
                vm.StopCommand.Execute(null);
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(3, tray.Notifications.Count);

                // 6. При отключении ShowTrackNotifications уведомления перестают приходить.
                vm.ShowTrackNotifications = false;
                vm.PreviousCommand.Execute(null);
                Assert.AreEqual(3, tray.Notifications.Count);
            }
        }

        [TestMethod]
        public void MainWindow_SystemTrayMenuMinimizeToTrayRestoreAndExit_WorkAndPreserveBoundsInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                Rect workArea = SystemParameters.WorkArea;
                double initialHeight = Math.Min(520.0, workArea.Height);
                var tray = new FakeTrayIconService();
                var sessionStorage = new FakeSessionStateService
                {
                    StoredState = new SessionState
                    {
                        MinimizeToTray = true,
                        ShowTrackNotifications = true,
                        WindowBounds = new WindowBounds(workArea.Left + 70, workArea.Top + 50, 450, initialHeight)
                    }
                };

                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService(),
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    sessionStorage,
                    trayIcon: tray);

                var window = new MainWindow(vm)
                {
                    ShowInTaskbar = true
                };

                bool closed = false;
                window.Closed += (s, e) => closed = true;

                try
                {
                    window.Show();
                    FlushDispatcher();
                    window.UpdateLayout();

                    var btnTray = (Button)window.FindName("BtnTrayOptions");
                    Assert.IsNotNull(btnTray);
                    Assert.AreEqual(Visibility.Visible, btnTray.Visibility);
                    Assert.IsNotNull(btnTray.ContextMenu);

                    var menuHide = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuHideToTray");
                    var menuMinimize = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuMinimizeToTray");
                    var menuNotify = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuTrackNotifications");
                    Assert.IsNotNull(menuHide);
                    Assert.IsNotNull(menuMinimize);
                    Assert.IsNotNull(menuNotify);
                    Assert.IsTrue(vm.MinimizeToTray);

                    // Сворачивание окна при MinimizeToTray=true прячет окно из панели задач в трей.
                    window.WindowState = WindowState.Minimized;
                    FlushDispatcher();

                    Assert.IsTrue(vm.IsWindowHiddenToTray);
                    Assert.IsFalse(window.ShowInTaskbar);
                    Assert.IsFalse(window.IsVisible);
                    Assert.IsTrue(tray.LastState.IsWindowHiddenToTray);

                    // Восстановление из трея возвращает окно и кнопку на панели задач.
                    tray.RaiseRestoreWindow();
                    FlushDispatcher();

                    Assert.IsFalse(vm.IsWindowHiddenToTray);
                    Assert.IsTrue(window.ShowInTaskbar);
                    Assert.IsTrue(window.IsVisible);
                    Assert.AreEqual(WindowState.Normal, window.WindowState);
                    Assert.IsFalse(tray.LastState.IsWindowHiddenToTray);

                    // Ручное скрытие в трей через команду меню и выход прямо из трея сохраняют корректную геометрию окна.
                    vm.HideToTrayCommand.Execute(null);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsWindowHiddenToTray);
                    Assert.IsFalse(window.IsVisible);

                    tray.RaiseExit();
                    FlushDispatcher();
                    Assert.IsTrue(closed, "Выход из контекстного меню трея должен закрывать главное окно.");
                }
                finally
                {
                    if (!closed)
                        window.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }

                Assert.AreEqual(1, tray.DisposeCalls);
                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                SessionState saved = sessionStorage.SavedCalls[0].State;
                Assert.IsTrue(saved.MinimizeToTray);
                Assert.IsTrue(saved.ShowTrackNotifications);
                Assert.IsNotNull(saved.WindowBounds);
                Assert.AreEqual(450.0, saved.WindowBounds.Width, 2.0);
                Assert.AreEqual(initialHeight, saved.WindowBounds.Height, 2.0);
            });
        }

        private static void RunOnStaThread(Action action)
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    threadException = ex;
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
