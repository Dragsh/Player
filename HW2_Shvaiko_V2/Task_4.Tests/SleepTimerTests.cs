using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class SleepTimerTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampSleepTimerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsSleepTimerDefaultAction_AndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState { SleepTimerDefaultAction = SleepTimerAction.Exit };
            await service.SaveAsync(state, sessionPath);

            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(SleepTimerAction.Exit, loaded.State.SleepTimerDefaultAction);

            Assert.AreEqual(SleepTimerAction.Pause, new SessionState { SleepTimerDefaultAction = (SleepTimerAction)999 }.Normalize().SleepTimerDefaultAction);

            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual(SleepTimerAction.Pause, legacy.State.SleepTimerDefaultAction);
        }

        [TestMethod]
        public void MainViewModel_SleepTimerCountdown_TriggersPreFadeAndExecutesPauseStopAndExit()
        {
            var playList = new PlayList();
            playList.AddTrack(TestData.CreateTrack("Lullaby", "Ambient", "05:00", @"C:\Music\lullaby.mp3"));

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(5) };
            var tray = new FakeTrayIconService();
            var startUtc = new DateTime(2026, 12, 17, 22, 0, 0, DateTimeKind.Utc);

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                trayIcon: tray))
            {
                vm.PlayCommand.Execute(null);
                Assert.IsTrue(vm.IsPlaying);

                // 1. Действие Pause: запускаем на 10 секунд, за 3 секунды до конца вызывается FadeOut, в 0 — Pause.
                vm.StartSleepTimer(TimeSpan.FromSeconds(10), startUtc);
                Assert.IsTrue(vm.IsSleepTimerActive);
                Assert.IsTrue(vm.IsSleepTimerCountdown);
                Assert.AreEqual("00:10", vm.SleepTimerBadgeText);
                StringAssert.Contains(tray.LastState.ToolTipText, "00:10");

                vm.TickSleepTimer(startUtc.AddSeconds(5));
                Assert.AreEqual(0, audio.FadeOutCalls.Count);
                Assert.AreEqual("00:05", vm.SleepTimerBadgeText);

                vm.TickSleepTimer(startUtc.AddSeconds(7)); // осталось 3 с -> запускается pre-fade ровно один раз
                Assert.AreEqual(1, audio.FadeOutCalls.Count);
                Assert.IsTrue(audio.FadeOutCalls[0] >= 2500);

                vm.TickSleepTimer(startUtc.AddSeconds(8)); // повторного FadeOut быть не должно
                Assert.AreEqual(1, audio.FadeOutCalls.Count);

                vm.TickSleepTimer(startUtc.AddSeconds(10)); // срабатывание -> Pause и сброс таймера
                Assert.IsTrue(vm.IsPaused);
                Assert.IsFalse(vm.IsSleepTimerActive);
                Assert.AreEqual(string.Empty, vm.SleepTimerBadgeText);

                // 2. Действие Stop.
                vm.PlayCommand.Execute(null);
                vm.SetSleepTimerActionCommand.Execute("Stop");
                Assert.IsTrue(vm.IsSleepActionStop);
                vm.StartSleepTimer(TimeSpan.FromSeconds(5), startUtc);
                vm.TickSleepTimer(startUtc.AddSeconds(5));
                Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
                Assert.IsFalse(vm.IsSleepTimerActive);

                // 3. Действие Exit (поднимает ExitRequested).
                int exitCount = 0;
                vm.ExitRequested += (s, e) => exitCount++;
                vm.SetSleepTimerActionCommand.Execute("Exit");
                Assert.IsTrue(vm.IsSleepActionExit);
                vm.StartSleepTimer(TimeSpan.FromSeconds(5), startUtc);
                vm.TickSleepTimer(startUtc.AddSeconds(5));
                Assert.AreEqual(1, exitCount);
                Assert.IsFalse(vm.IsSleepTimerActive);
            }
        }

        [TestMethod]
        public async Task MainViewModel_SleepTimerAfterTrackCustomPromptAndPersistence_HandleEdgeCases()
        {
            var playList = new PlayList();
            playList.AddTracks(new[]
            {
                TestData.CreateTrack("One", "Band", "03:00", @"C:\Music\1.mp3"),
                TestData.CreateTrack("Two", "Band", "03:00", @"C:\Music\2.mp3")
            });

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var dialog = new FakeDialogService
            {
                OnPromptText = (title, prompt, initial, validator) =>
                {
                    Assert.IsFalse(string.IsNullOrEmpty(validator("0")));
                    Assert.IsFalse(string.IsNullOrEmpty(validator("481")));
                    Assert.IsFalse(string.IsNullOrEmpty(validator("abc")));
                    Assert.AreEqual(string.Empty, validator("45"));
                    return "45";
                }
            };
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState { SleepTimerDefaultAction = SleepTimerAction.Stop }
            };

            var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                sessionStorage);

            await vm.InitializeAsync();
            Assert.AreEqual(SleepTimerAction.Stop, vm.SleepTimerAction);

            // Режим «После текущего трека» временно игнорирует RepeatMode.One / RepeatMode.All при окончании трека.
            vm.RepeatMode = RepeatMode.One;
            vm.PlayCommand.Execute(null);
            vm.StartSleepTimerAfterTrackCommand.Execute(null);
            Assert.IsTrue(vm.IsSleepTimerAfterCurrentTrack);
            Assert.AreEqual(Resources.SleepTimerAfterTrackBadge, vm.SleepTimerBadgeText);

            audio.RaiseMediaEnded();
            Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
            Assert.IsFalse(vm.IsSleepTimerActive);

            // Ручной Stop автоматически отменяет режим «После текущего трека».
            vm.PlayCommand.Execute(null);
            vm.StartSleepTimerAfterTrackCommand.Execute(null);
            vm.StopCommand.Execute(null);
            Assert.IsFalse(vm.IsSleepTimerActive);

            // «Своё время...» запускает таймер на 45 минут.
            vm.StartCustomSleepTimerCommand.Execute(null);
            Assert.IsTrue(vm.IsSleepTimerCountdown);
            Assert.AreEqual(45, (int)Math.Round(vm.SleepTimerRemaining.TotalMinutes));

            vm.SleepTimerAction = SleepTimerAction.Exit;
            vm.Shutdown();
            Assert.AreEqual(SleepTimerAction.Exit, sessionStorage.SavedCalls[0].State.SleepTimerDefaultAction);
        }

        [TestMethod]
        public void InputPromptWindow_AndMainWindowSleepTimerMenu_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                // 1. Проверяем универсальный InputPromptWindow в тёмной теме + валидацию.
                ThemeManager.ApplyTheme(AppTheme.Dark);
                var promptVm = new InputPromptViewModel(
                    Resources.SleepTimerCustomPromptTitle,
                    Resources.SleepTimerCustomPromptLabel,
                    "25",
                    MainViewModel.ValidateCustomSleepMinutes);
                var promptWindow = new InputPromptWindow(promptVm);
                try
                {
                    promptWindow.Show();
                    FlushDispatcher();

                    var input = (TextBox)promptWindow.FindName("TxbPromptInput");
                    var error = (TextBlock)promptWindow.FindName("TxbPromptError");
                    var btnOk = (Button)promptWindow.FindName("BtnPromptOk");

                    var darkDict = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Dark) };
                    Assert.AreEqual(((SolidColorBrush)darkDict["WindowBackgroundBrush"]).Color, ((SolidColorBrush)promptWindow.Background).Color);
                    Assert.AreEqual("25", input.Text);
                    Assert.AreEqual(Visibility.Collapsed, error.Visibility);
                    Assert.IsTrue(btnOk.IsEnabled);

                    input.Text = "999";
                    FlushDispatcher();
                    Assert.AreEqual(Visibility.Visible, error.Visibility);
                    Assert.IsFalse(btnOk.IsEnabled);

                    input.Text = "20";
                    FlushDispatcher();
                    Assert.AreEqual(Visibility.Collapsed, error.Visibility);
                    Assert.IsTrue(btnOk.IsEnabled);

                    btnOk.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreEqual("20", promptVm.Result);
                }
                finally
                {
                    if (promptWindow.IsLoaded)
                        promptWindow.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                }

                // 2. Проверяем BtnSleepTimer и SleepTimerMenu в MainWindow (включая Window Shade).
                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService(),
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

                    var btnSleep = (Button)window.FindName("BtnSleepTimer");
                    var badge = (TextBlock)window.FindName("TxbSleepTimerBadge");
                    Assert.IsNotNull(btnSleep?.ContextMenu);
                    Assert.AreEqual(Visibility.Visible, btnSleep.Visibility);
                    Assert.AreEqual(Visibility.Collapsed, badge.Visibility);

                    btnSleep.ContextMenu.DataContext = vm;
                    var menu15 = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnSleep.ContextMenu, "MenuSleep15");
                    var menuCancel = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnSleep.ContextMenu, "MenuSleepCancel");
                    Assert.IsNotNull(menu15);
                    Assert.IsNotNull(menuCancel);

                    menu15.Command.Execute(menu15.CommandParameter);
                    FlushDispatcher();

                    Assert.IsTrue(vm.IsSleepTimerCountdown);
                    Assert.AreEqual(Visibility.Visible, badge.Visibility);
                    Assert.AreEqual("15:00", badge.Text);

                    // В компактном режиме Window Shade кнопка и бейдж таймера сна остаются видны.
                    vm.IsCompactMode = true;
                    FlushDispatcher();
                    Assert.AreEqual(Visibility.Visible, btnSleep.Visibility);
                    Assert.AreEqual(Visibility.Visible, badge.Visibility);

                    menuCancel.Command.Execute(null);
                    FlushDispatcher();
                    Assert.IsFalse(vm.IsSleepTimerActive);
                    Assert.AreEqual(Visibility.Collapsed, badge.Visibility);
                }
                finally
                {
                    window.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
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
