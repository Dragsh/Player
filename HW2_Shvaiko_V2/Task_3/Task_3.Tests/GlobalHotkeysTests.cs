using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
    public class GlobalHotkeysTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampHotkeysTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsGlobalHotkeysEnabled_AndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                Volume = 70,
                GlobalHotkeysEnabled = true
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.IsTrue(loaded.State.GlobalHotkeysEnabled);

            // Старый XML без GlobalHotkeysEnabled безопасно читается с GlobalHotkeysEnabled=false.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><MinimizeToTray>true</MinimizeToTray></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.IsFalse(legacy.State.GlobalHotkeysEnabled);
        }

        [TestMethod]
        public void Win32GlobalHotkeyService_RegistersDefaultBindings_HandlesPartialConflicts_DispatchesWmHotkey_AndCleansUp()
        {
            // Проверяем состав стандартных привязок: 12 клавиш, без перехвата системной громкости,
            // с MOD_NOREPEAT на дискретных действиях и разрешённым повтором для VolumeUp/VolumeDown.
            IReadOnlyList<GlobalHotkeyBinding> defaults = GlobalHotkeyBinding.DefaultBindings;
            Assert.AreEqual(12, defaults.Count);
            Assert.AreEqual(12, defaults.Select(b => b.Id).Distinct().Count());

            foreach (GlobalHotkeyBinding binding in defaults)
            {
                Assert.AreNotEqual((uint)0xAD, binding.VirtualKey, "Нельзя глобально перехватывать VK_VOLUME_MUTE.");
                Assert.AreNotEqual((uint)0xAE, binding.VirtualKey, "Нельзя глобально перехватывать VK_VOLUME_DOWN.");
                Assert.AreNotEqual((uint)0xAF, binding.VirtualKey, "Нельзя глобально перехватывать VK_VOLUME_UP.");

                bool expectsNoRepeat = binding.Action != GlobalHotkeyAction.VolumeUp &&
                                       binding.Action != GlobalHotkeyAction.VolumeDown;
                Assert.AreEqual(
                    expectsNoRepeat,
                    (binding.Modifiers & GlobalHotkeyModifiers.NoRepeat) != 0,
                    $"Неожиданный флаг MOD_NOREPEAT для {binding.DisplayGesture}.");
            }

            var api = new FakeWin32HotkeyApi();
            api.BlockedVirtualKeys.Add(GlobalHotkeyBinding.VkMediaPlayPause);
            api.BlockedVirtualKeys.Add(GlobalHotkeyBinding.VkSpace);

            var errorLog = new FakeErrorLogService();
            var fakeHandle = new IntPtr(0x12345);

            var receivedActions = new List<GlobalHotkeyAction>();
            using (var service = new Win32GlobalHotkeyService(defaults, errorLog, api, () => fakeHandle))
            {
                service.HotkeyPressed += (s, e) => receivedActions.Add(e.Action);

                Assert.IsFalse(service.IsEnabled);
                Assert.IsFalse(service.ProcessHotkeyMessage(defaults[0].Id));

                GlobalHotkeyRegistrationResult result = service.SetEnabled(true);
                Assert.IsTrue(service.IsEnabled);
                Assert.IsTrue(result.IsEnabled);
                Assert.AreEqual(12, result.TotalBindings);
                Assert.AreEqual(10, result.RegisteredCount);
                Assert.IsTrue(result.HasConflicts);
                Assert.IsFalse(result.AllRegistered);
                Assert.AreEqual(2, result.FailedBindings.Count);
                Assert.AreEqual(1, errorLog.Entries.Count);
                Assert.AreEqual("GlobalHotkeys", errorLog.Entries[0].Category);

                // Повторное SetEnabled(true) идемпотентно и не перерегистрирует повторно.
                int registerCallsAfterEnable = api.RegisterCalls.Count;
                GlobalHotkeyRegistrationResult secondEnable = service.SetEnabled(true);
                Assert.AreEqual(registerCallsAfterEnable, api.RegisterCalls.Count);
                Assert.AreSame(result, secondEnable);

                // Заблокированный ID не диспатчится, зарегистрированные ID маршрутизируются в HotkeyPressed.
                GlobalHotkeyBinding blocked = defaults.First(b => b.VirtualKey == GlobalHotkeyBinding.VkMediaPlayPause);
                GlobalHotkeyBinding nextBinding = defaults.First(b => b.VirtualKey == GlobalHotkeyBinding.VkMediaNextTrack);
                GlobalHotkeyBinding volumeUpBinding = defaults.First(b => b.Action == GlobalHotkeyAction.VolumeUp);

                Assert.IsFalse(service.ProcessHotkeyMessage(blocked.Id));
                Assert.IsFalse(service.ProcessHotkeyMessage(999999));
                Assert.IsTrue(service.ProcessHotkeyMessage(nextBinding.Id));
                Assert.IsTrue(service.ProcessHotkeyMessage(volumeUpBinding.Id));
                CollectionAssert.AreEqual(
                    new[] { GlobalHotkeyAction.NextTrack, GlobalHotkeyAction.VolumeUp },
                    receivedActions);

                // Выключение снимает ровно 10 успешно зарегистрированных ID.
                GlobalHotkeyRegistrationResult disabled = service.SetEnabled(false);
                Assert.IsFalse(service.IsEnabled);
                Assert.IsFalse(disabled.IsEnabled);
                Assert.AreEqual(10, api.UnregisteredIds.Count);
                Assert.IsFalse(api.UnregisteredIds.Contains(blocked.Id));
                Assert.IsFalse(service.ProcessHotkeyMessage(nextBinding.Id));

                // Повторное включение без конфликтов успешно регистрирует все 12 клавиш.
                api.BlockedVirtualKeys.Clear();
                GlobalHotkeyRegistrationResult fullResult = service.SetEnabled(true);
                Assert.IsTrue(fullResult.AllRegistered);
                Assert.IsFalse(fullResult.HasConflicts);
                Assert.AreEqual(12, fullResult.RegisteredCount);
            }

            // Dispose освободил все 12 зарегистрированных клавиш (итого 10 + 12 = 22 снятий).
            Assert.AreEqual(22, api.UnregisteredIds.Count);
        }

        [TestMethod]
        public void Win32GlobalHotkeyService_LiveWin32MessageWindow_RegistersAndUnregistersSafelyOnStaThread()
        {
            const uint vkF23 = 0x86;
            var isolatedBinding = new GlobalHotkeyBinding(
                id: 9901,
                action: GlobalHotkeyAction.PlayPause,
                modifiers: GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Alt | GlobalHotkeyModifiers.Shift | GlobalHotkeyModifiers.NoRepeat,
                virtualKey: vkF23,
                displayGesture: "Ctrl+Alt+Shift+F23");

            RunOnStaThread(() =>
            {
                var errorLog = new FakeErrorLogService();
                using (var service = new Win32GlobalHotkeyService(new[] { isolatedBinding }, errorLog))
                {
                    GlobalHotkeyRegistrationResult result = service.SetEnabled(true);
                    Assert.IsTrue(service.IsEnabled);
                    Assert.AreEqual(1, result.TotalBindings);
                    Assert.AreEqual(1, result.RegisteredCount, "Реальная регистрация изолированной клавиши Ctrl+Alt+Shift+F23 через Win32 RegisterHotKey должна пройти успешно.");
                    Assert.IsTrue(result.AllRegistered);

                    int pressed = 0;
                    service.HotkeyPressed += (s, e) =>
                    {
                        if (e.Action == GlobalHotkeyAction.PlayPause)
                            pressed++;
                    };

                    Assert.IsTrue(service.ProcessHotkeyMessage(isolatedBinding.Id));
                    Assert.AreEqual(1, pressed);

                    service.SetEnabled(false);
                    Assert.IsFalse(service.IsEnabled);

                    service.Dispose();
                    service.Dispose();
                }
            });
        }

        [TestMethod]
        public async Task MainViewModel_GlobalHotkeys_RoutesAllActions_SyncsTrayAndConflicts_PreservesEarlyEdits_AndPersists()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("First", "Artist A", "03:00", path: @"C:\Music\1.mp3");
            TrackItem t2 = TestData.CreateTrack("Second", "Artist B", "04:00", path: @"C:\Music\2.mp3");
            playList.AddTracks(new[] { t1, t2 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var tray = new FakeTrayIconService();
            var hotkeys = new FakeGlobalHotkeyService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    Volume = 50,
                    GlobalHotkeysEnabled = true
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
                new FakeAppVersionProvider("0.14.0-beta.1"),
                tray,
                hotkeys);

            Assert.IsTrue(vm.IsGlobalHotkeysAvailable);
            Assert.IsFalse(vm.GlobalHotkeysEnabled);
            Assert.IsFalse(hotkeys.IsEnabled);
            StringAssert.Contains(vm.GlobalHotkeysStatusText, "Выключены");

            // Пока глобальные клавиши выключены, события не исполняются.
            hotkeys.RaiseHotkey(GlobalHotkeyAction.PlayPause);
            Assert.IsFalse(vm.IsPlaying);

            // Инициализация поднимает GlobalHotkeysEnabled=true из sessionState.xml.
            await vm.InitializeAsync();
            Assert.IsTrue(vm.GlobalHotkeysEnabled);
            Assert.IsTrue(hotkeys.IsEnabled);
            Assert.IsFalse(vm.HasGlobalHotkeyConflicts);
            Assert.IsTrue(tray.LastState.GlobalHotkeysEnabled);
            StringAssert.Contains(vm.GlobalHotkeysStatusText, "12 из 12");

            int toggleWindowCalls = 0;
            vm.ToggleWindowActivationRequested += (s, e) => toggleWindowCalls++;

            // Проверяем все 8 действий глобальных горячих клавиш.
            hotkeys.RaiseHotkey(GlobalHotkeyAction.PlayPause);
            Assert.IsTrue(vm.IsPlaying);
            Assert.AreSame(t1, session.CurrentTrack);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.NextTrack);
            Assert.AreSame(t2, session.CurrentTrack);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.PreviousTrack);
            Assert.AreSame(t1, session.CurrentTrack);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.PlayPause);
            Assert.IsTrue(vm.IsPaused);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.VolumeUp);
            Assert.AreEqual(55.0, vm.Volume, 0.001);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.VolumeDown);
            Assert.AreEqual(50.0, vm.Volume, 0.001);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.ToggleMute);
            Assert.IsTrue(vm.IsMuted);
            hotkeys.RaiseHotkey(GlobalHotkeyAction.ToggleMute);
            Assert.IsFalse(vm.IsMuted);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.Stop);
            Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);

            hotkeys.RaiseHotkey(GlobalHotkeyAction.ToggleWindowVisibility);
            Assert.AreEqual(1, toggleWindowCalls);

            // Переключение из контекстного меню трея + отображение конфликтов при повторном включении.
            tray.RaiseToggleGlobalHotkeys();
            Assert.IsFalse(vm.GlobalHotkeysEnabled);
            Assert.IsFalse(hotkeys.IsEnabled);
            Assert.IsFalse(tray.LastState.GlobalHotkeysEnabled);

            hotkeys.SimulatedFailedBindings.Add(GlobalHotkeyBinding.DefaultBindings[0]);
            hotkeys.SimulatedFailedBindings.Add(GlobalHotkeyBinding.DefaultBindings[4]);
            tray.RaiseToggleGlobalHotkeys();
            Assert.IsTrue(vm.GlobalHotkeysEnabled);
            Assert.IsTrue(vm.HasGlobalHotkeyConflicts);
            StringAssert.Contains(vm.GlobalHotkeysStatusText, "10 из 12");
            StringAssert.Contains(vm.GlobalHotkeysStatusText, "2");

            // Shutdown сохраняет GlobalHotkeysEnabled и освобождает IGlobalHotkeyService.
            vm.Shutdown();
            Assert.AreEqual(1, hotkeys.DisposeCalls);
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.IsTrue(sessionStorage.SavedCalls[0].State.GlobalHotkeysEnabled);

            // Раннее ручное изменение GlobalHotkeysEnabled до завершения InitializeAsync не перезаписывается.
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
                globalHotkeys: new FakeGlobalHotkeyService()))
            {
                Task initTask = vm2.InitializeAsync();
                vm2.GlobalHotkeysEnabled = true;

                gate.SetResult(new SessionStateLoadResult(true, new SessionState
                {
                    GlobalHotkeysEnabled = false
                }));

                await initTask;
                Assert.IsTrue(vm2.GlobalHotkeysEnabled);
            }
        }

        [TestMethod]
        public void MainWindow_GlobalHotkeysMenu_AndToggleWindowVisibilityHotkey_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                var playList = new PlayList();
                playList.AddTracks(new[] { TestData.CreateTrack("Song", "Artist", "03:00", path: @"C:\Music\s.mp3") });
                var tray = new FakeTrayIconService();
                var hotkeys = new FakeGlobalHotkeyService();
                var sessionStorage = new FakeSessionStateService();

                var vm = new MainViewModel(
                    new PlaybackSession(playList),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) },
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    sessionStorage,
                    new FakeErrorLogService(),
                    new FakeAppVersionProvider("0.14.0-beta.1"),
                    tray,
                    hotkeys);

                var window = new MainWindow(vm)
                {
                    Left = 100,
                    Top = 100,
                    Width = 420,
                    Height = 460
                };

                try
                {
                    window.Show();
                    FlushDispatcher();

                    var btnTrayOptions = (Button)window.FindName("BtnTrayOptions");
                    Assert.IsNotNull(btnTrayOptions?.ContextMenu);
                    btnTrayOptions.ContextMenu.DataContext = vm;

                    var menuGlobalHotkeys = btnTrayOptions.ContextMenu.Items
                        .OfType<MenuItem>()
                        .First(m => m.Name == "MenuGlobalHotkeys");
                    var menuReference = btnTrayOptions.ContextMenu.Items
                        .OfType<MenuItem>()
                        .First(m => m.Name == "MenuGlobalHotkeysReference");
                    var menuStatus = menuReference.Items
                        .OfType<MenuItem>()
                        .First(m => m.Name == "MenuGlobalHotkeysStatus");

                    Assert.IsTrue(menuGlobalHotkeys.IsEnabled);
                    Assert.IsFalse(menuGlobalHotkeys.IsChecked);
                    StringAssert.Contains(menuStatus.Header as string, "Выключены");

                    // Включаем глобальные клавиши через пункт меню UI.
                    menuGlobalHotkeys.IsChecked = true;
                    FlushDispatcher();

                    Assert.IsTrue(vm.GlobalHotkeysEnabled);
                    Assert.IsTrue(hotkeys.IsEnabled);
                    StringAssert.Contains(menuStatus.Header as string, "12 из 12");

                    // Свернём в трей и проверим восстановление по глобальной клавише Ctrl+Alt+W (ToggleWindowVisibility).
                    vm.HideToTrayCommand.Execute(null);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsWindowHiddenToTray);
                    Assert.IsFalse(window.IsVisible);

                    hotkeys.RaiseHotkey(GlobalHotkeyAction.ToggleWindowVisibility);
                    FlushDispatcher();
                    Assert.IsFalse(vm.IsWindowHiddenToTray);
                    Assert.IsTrue(window.IsVisible);
                    Assert.IsTrue(window.ShowInTaskbar);

                    // Если окно свернуто на панель задач (WindowState.Minimized), Ctrl+Alt+W возвращает его в Normal.
                    window.WindowState = WindowState.Minimized;
                    FlushDispatcher();
                    hotkeys.RaiseHotkey(GlobalHotkeyAction.ToggleWindowVisibility);
                    FlushDispatcher();
                    Assert.AreEqual(WindowState.Normal, window.WindowState);
                    Assert.IsTrue(window.IsVisible);
                }
                finally
                {
                    window.Close();
                    FlushDispatcher();
                }

                Assert.AreEqual(1, hotkeys.DisposeCalls);
                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                Assert.IsTrue(sessionStorage.SavedCalls[0].State.GlobalHotkeysEnabled);
            });
        }

        private sealed class FakeWin32HotkeyApi : IWin32HotkeyApi
        {
            public HashSet<uint> BlockedVirtualKeys { get; } = new HashSet<uint>();
            public List<(IntPtr Handle, int Id, uint Modifiers, uint Vk)> RegisterCalls { get; } =
                new List<(IntPtr, int, uint, uint)>();
            public List<int> UnregisteredIds { get; } = new List<int>();
            public int SimulatedErrorCode { get; set; } = 1409;

            public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk)
            {
                RegisterCalls.Add((hWnd, id, fsModifiers, vk));
                return !BlockedVirtualKeys.Contains(vk);
            }

            public bool UnregisterHotKey(IntPtr hWnd, int id)
            {
                UnregisteredIds.Add(id);
                return true;
            }

            public int GetLastWin32Error() => SimulatedErrorCode;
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
