using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class Stage2WindowsIntegrationAndModesTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampStage2Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task MainViewModel_SmtcIntegration_PushesMetadataArtworkStatusTimelineAndHandlesCommands()
        {
            byte[] coverPng = CreateSolidPngBytes(16, 16, 40, 140, 220);
            string track1Path = Path.Combine(_tempDir, "track1.mp3");
            string track2Path = Path.Combine(_tempDir, "track2.mp3");
            File.WriteAllBytes(track1Path, Array.Empty<byte>());
            File.WriteAllBytes(track2Path, Array.Empty<byte>());

            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack(
                "Midnight Drive",
                artist: "Synth Wave",
                duration: "03:45",
                path: track1Path,
                album: "Neon Nights",
                genre: "Electronic");
            TrackItem t2 = TestData.CreateTrack(
                "Dawn Horizon",
                artist: "Solar Echo",
                duration: "04:10",
                path: track2Path,
                album: "Sunrise",
                genre: "Ambient");
            playList.AddTracks(new[] { t1, t2 });

            var metadata = new FakeTrackMetadataService
            {
                OnLoadTrackDetailsAsync = (path, ct) =>
                {
                    if (string.Equals(path, track1Path, StringComparison.OrdinalIgnoreCase))
                    {
                        return Task.FromResult(new TrackDetails(
                            coverArtBytes: coverPng,
                            coverArtMimeType: "image/png",
                            album: "Neon Nights",
                            year: "2024",
                            genre: "Electronic"));
                    }

                    return Task.FromResult(new TrackDetails(
                        coverArtBytes: null,
                        coverArtMimeType: null,
                        album: "Sunrise",
                        year: "2025",
                        genre: "Ambient"));
                }
            };

            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromSeconds(225)
            };
            var smtc = new FakeSmtcService();

            var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                new FakeErrorLogService(),
                new FakeAppVersionProvider("0.19.0-beta.1"),
                trayIcon: new FakeTrayIconService(),
                smtcService: smtc);

            // 1. Привязка HWND и начальное состояние.
            vm.AttachSystemMediaTransportControls(new IntPtr(12345));
            Assert.AreEqual(1, smtc.AttachedHandles.Count);
            Assert.AreEqual(new IntPtr(12345), smtc.AttachedHandles[0]);
            Assert.IsNotNull(smtc.LastMediaState);
            Assert.IsTrue(smtc.LastMediaState.HasTracks);
            Assert.IsTrue(smtc.LastMediaState.CanGoNext);
            Assert.IsTrue(smtc.LastMediaState.CanGoPrevious);

            // 2. Воспроизведение первого трека -> статус Playing, метаданные и обложка переданы в SMTC.
            vm.PlayCommand.Execute(null);
            await WaitUntilAsync(() => smtc.LastMediaState != null && smtc.LastMediaState.CoverArtBytes != null);

            SmtcMediaState playingState = smtc.LastMediaState;
            Assert.AreEqual(PlaybackState.Playing, playingState.PlaybackState);
            Assert.IsTrue(playingState.HasCurrentTrack);
            Assert.AreEqual("Midnight Drive", playingState.Title);
            Assert.AreEqual("Synth Wave", playingState.Artist);
            Assert.AreEqual("Neon Nights", playingState.AlbumTitle);
            Assert.AreEqual(1, playingState.Genres.Count);
            Assert.AreEqual("Electronic", playingState.Genres[0]);
            Assert.AreEqual(coverPng.Length, playingState.CoverArtBytes.Length);
            Assert.IsTrue(playingState.CanGoNext);
            Assert.IsTrue(playingState.CanGoPrevious);

            // 3. Позиция и длительность синхронизируются в Timeline.
            audio.RaisePositionChanged(TimeSpan.FromSeconds(42), TimeSpan.FromSeconds(225));
            Assert.IsTrue(smtc.LastTimelineState.HasValue);
            Assert.AreEqual(TimeSpan.FromSeconds(42), smtc.LastTimelineState.Value.Position);
            Assert.AreEqual(TimeSpan.FromSeconds(225), smtc.LastTimelineState.Value.Duration);

            // 4. Команды из системного оверлея Windows управляют плеером.
            smtc.RaisePause();
            Assert.AreEqual(PlaybackState.Paused, vm.PlaybackState);
            Assert.AreEqual(PlaybackState.Paused, smtc.LastMediaState.PlaybackState);

            smtc.RaisePlay();
            Assert.AreEqual(PlaybackState.Playing, vm.PlaybackState);
            Assert.AreEqual(PlaybackState.Playing, smtc.LastMediaState.PlaybackState);

            smtc.RaiseSeek(TimeSpan.FromSeconds(100));
            Assert.AreEqual(100.0, audio.Position.TotalSeconds, 0.5);

            smtc.RaiseNext();
            await WaitUntilAsync(() => smtc.LastMediaState != null && smtc.LastMediaState.Title == "Dawn Horizon");
            Assert.AreEqual("Dawn Horizon", smtc.LastMediaState.Title);
            Assert.AreEqual("Solar Echo", smtc.LastMediaState.Artist);
            Assert.IsNull(smtc.LastMediaState.CoverArtBytes);

            smtc.RaisePrevious();
            await WaitUntilAsync(() => smtc.LastMediaState != null && smtc.LastMediaState.Title == "Midnight Drive");
            Assert.AreEqual("Midnight Drive", smtc.LastMediaState.Title);

            smtc.RaiseStop();
            Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
            Assert.AreEqual(PlaybackState.Stopped, smtc.LastMediaState.PlaybackState);

            // 5. Shutdown корректно освобождает SMTC.
            vm.Shutdown();
            Assert.AreEqual(1, smtc.DisposeCalls);
        }

        [TestMethod]
        public void WindowsSmtcService_AttachPushArtworkTimelineAndDispose_WorksOnRealWindow()
        {
            RunOnStaThread(() =>
            {
                EnsureAppInitialized();
                ThemeManager.ApplyDynamicAccent(null, animate: false);
                ThemeManager.ApplyTheme(AppTheme.Light);

                var errorLog = new FakeErrorLogService();
                var smtcService = new WindowsSmtcService(Dispatcher.CurrentDispatcher, errorLog);
                byte[] coverBytes = CreateSolidPngBytes(24, 24, 200, 90, 60);

                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService(),
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    new FakeSessionStateService(),
                    errorLog,
                    new FakeAppVersionProvider("0.19.0-beta.1"),
                    trayIcon: new FakeTrayIconService(),
                    smtcService: smtcService);

                var window = new MainWindow(vm)
                {
                    ShowInTaskbar = false,
                    Left = -3200,
                    Top = -3200
                };

                try
                {
                    window.Show();
                    FlushDispatcher();

                    smtcService.UpdateMediaState(new SmtcMediaState(
                        playbackState: PlaybackState.Playing,
                        hasTracks: true,
                        hasCurrentTrack: true,
                        canGoNext: true,
                        canGoPrevious: true,
                        title: "SMTC Smoke Track",
                        artist: "Simple Winamp",
                        albumTitle: "Test Album",
                        genres: new[] { "Synthwave" },
                        coverArtBytes: coverBytes,
                        coverArtKey: "smoke-cover-1"));

                    smtcService.UpdateTimeline(new SmtcTimelineState(
                        position: TimeSpan.FromSeconds(15),
                        duration: TimeSpan.FromSeconds(180),
                        forceUpdate: true));

                    FlushDispatcher();
                    Thread.Sleep(80);
                    FlushDispatcher();

                    smtcService.UpdateMediaState(new SmtcMediaState(
                        playbackState: PlaybackState.Paused,
                        hasTracks: true,
                        hasCurrentTrack: true,
                        canGoNext: true,
                        canGoPrevious: true,
                        title: "SMTC Smoke Track",
                        artist: "Simple Winamp",
                        albumTitle: "Test Album",
                        genres: new[] { "Synthwave" },
                        coverArtBytes: coverBytes,
                        coverArtKey: "smoke-cover-1"));

                    FlushDispatcher();
                }
                finally
                {
                    window.Close();
                    FlushDispatcher();
                    ThemeManager.ApplyDynamicAccent(null, animate: false);
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }

                Assert.AreEqual(0, errorLog.Entries.Count,
                    "WindowsSmtcService не должен логировать ошибок при штатном attach/update/dispose.");
            });
        }

        [TestMethod]
        public async Task SessionState_RoundTripsWindowModeAlwaysOnTopCloseToTray_AndMigratesLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                WindowMode = WindowViewMode.CompactArtwork,
                AlwaysOnTop = true,
                CloseToTray = true,
                MinimizeToTray = true,
                WindowBounds = new WindowBounds(120, 90, 480, 560)
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(WindowViewMode.CompactArtwork, loaded.State.WindowMode);
            Assert.IsTrue(loaded.State.IsCompactMode);
            Assert.IsTrue(loaded.State.AlwaysOnTop);
            Assert.IsTrue(loaded.State.CloseToTray);
            Assert.IsTrue(loaded.State.MinimizeToTray);

            // Невалидное enum-значение WindowMode нормализуется в Normal.
            var invalid = new SessionState { WindowMode = (WindowViewMode)777 }.Normalize();
            Assert.AreEqual(WindowViewMode.Normal, invalid.WindowMode);
            Assert.IsFalse(invalid.IsCompactMode);

            // Миграция legacy XML: <IsCompactMode>true</IsCompactMode> без <WindowMode> -> WindowViewMode.Shade.
            string legacyCompactPath = Path.Combine(_tempDir, "legacy_compact.xml");
            File.WriteAllText(
                legacyCompactPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><IsCompactMode>true</IsCompactMode></SessionState>");

            SessionStateLoadResult legacyCompact = await service.LoadAsync(legacyCompactPath);
            Assert.IsTrue(legacyCompact.FileExists);
            Assert.AreEqual(WindowViewMode.Shade, legacyCompact.State.WindowMode);
            Assert.IsTrue(legacyCompact.State.IsCompactMode);
            Assert.IsFalse(legacyCompact.State.AlwaysOnTop);
            Assert.IsFalse(legacyCompact.State.CloseToTray);

            // Защита ранних ручных правок до завершения InitializeAsync().
            var gate = new TaskCompletionSource<SessionStateLoadResult>();
            var delayedStorage = new FakeSessionStateService { OnLoadAsync = (p, ct) => gate.Task };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                delayedStorage))
            {
                Task initTask = vm.InitializeAsync();
                vm.WindowMode = WindowViewMode.CompactArtwork;
                vm.AlwaysOnTop = true;
                vm.CloseToTray = true;

                gate.SetResult(new SessionStateLoadResult(true, new SessionState
                {
                    WindowMode = WindowViewMode.Normal,
                    AlwaysOnTop = false,
                    CloseToTray = false
                }));

                await initTask;

                Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
                Assert.IsTrue(vm.AlwaysOnTop);
                Assert.IsTrue(vm.CloseToTray);
            }
        }

        [TestMethod]
        public async Task MainViewModel_TrayCloseToTraySmartClickAndModeSelection_WorkCorrectly()
        {
            var tray = new FakeTrayIconService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    CloseToTray = true,
                    WindowMode = WindowViewMode.Shade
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

            await vm.InitializeAsync();
            Assert.IsTrue(vm.CloseToTray);
            Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
            Assert.IsTrue(tray.LastState.CloseToTrayEnabled);
            Assert.AreEqual(WindowViewMode.Shade, tray.LastState.WindowMode);

            int smartToggleRequests = 0;
            vm.ToggleWindowActivationRequested += (s, e) => smartToggleRequests++;

            tray.RaiseToggleWindowActivation();
            Assert.AreEqual(1, smartToggleRequests);

            tray.RaiseToggleCloseToTray();
            Assert.IsFalse(vm.CloseToTray);
            Assert.IsFalse(tray.LastState.CloseToTrayEnabled);

            tray.RaiseWindowMode(WindowViewMode.CompactArtwork);
            Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
            Assert.AreEqual(WindowViewMode.CompactArtwork, tray.LastState.WindowMode);

            tray.RaiseWindowMode(WindowViewMode.Normal);
            Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
            Assert.AreEqual(WindowViewMode.Normal, tray.LastState.WindowMode);

            vm.Shutdown();
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.IsFalse(sessionStorage.SavedCalls[0].State.CloseToTray);
            Assert.AreEqual(WindowViewMode.Normal, sessionStorage.SavedCalls[0].State.WindowMode);
        }

        [TestMethod]
        public void WinFormsTrayIconService_WithStage2State_UpdatesAndDisposesCleanly()
        {
            RunOnStaThread(() =>
            {
                try
                {
                    using (var tray = new WinFormsTrayIconService())
                    {
                        foreach (WindowViewMode mode in new[] { WindowViewMode.Normal, WindowViewMode.Shade, WindowViewMode.CompactArtwork })
                        {
                            tray.UpdateState(new TrayIconState(
                                isVisible: true,
                                toolTipText: "Simple Winamp",
                                isWindowHiddenToTray: false,
                                isPlaying: mode == WindowViewMode.Shade,
                                hasTracks: true,
                                hasCurrentTrack: true,
                                isMuted: false,
                                minimizeToTrayEnabled: true,
                                trackNotificationsEnabled: true,
                                globalHotkeysEnabled: false,
                                closeToTrayEnabled: mode != WindowViewMode.Normal,
                                windowMode: mode));
                        }
                    }
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        [TestMethod]
        public void MainWindow_CloseToTrayHidesInsteadOfClosing_AndTrayExitClosesWithSavedBounds()
        {
            RunOnStaThread(() =>
            {
                EnsureAppInitialized();
                ThemeManager.ApplyDynamicAccent(null, animate: false);
                ThemeManager.ApplyTheme(AppTheme.Light);

                Rect workArea = SystemParameters.WorkArea;
                double normalHeight = Math.Min(520.0, workArea.Height);
                var tray = new FakeTrayIconService();
                var sessionStorage = new FakeSessionStateService
                {
                    StoredState = new SessionState
                    {
                        CloseToTray = true,
                        MinimizeToTray = false,
                        WindowMode = WindowViewMode.Normal,
                        WindowBounds = new WindowBounds(workArea.Left + 60, workArea.Top + 60, 460, normalHeight)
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
                    ShowInTaskbar = false
                };

                try
                {
                    window.Show();
                    FlushDispatcher();
                    vm.InitializeAsync().GetAwaiter().GetResult();
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.IsTrue(vm.CloseToTray);

                    // 1. Обычное закрытие окна (×) при CloseToTray=true прячет окно в трей, а не завершает работу.
                    window.Close();
                    FlushDispatcher();

                    Assert.IsTrue(vm.IsWindowHiddenToTray, "При CloseToTray=true закрытие окна должно прятать его в трей.");
                    Assert.IsFalse(window.IsVisible);
                    Assert.IsFalse(window.ShowInTaskbar);
                    Assert.AreEqual(0, sessionStorage.SavedCalls.Count, "Shutdown не должен вызываться при сворачивании в трей.");

                    // 2. Умный клик по иконке трея восстанавливает скрытое окно.
                    tray.RaiseToggleWindowActivation();
                    FlushDispatcher();

                    Assert.IsFalse(vm.IsWindowHiddenToTray);
                    Assert.IsTrue(window.IsVisible);
                    Assert.IsTrue(window.ShowInTaskbar);

                    // 3. Команда "Выход" из трея выполняет реальное закрытие и сохраняет сессию.
                    tray.RaiseExit();
                    FlushDispatcher();
                }
                finally
                {
                    if (window.IsLoaded)
                    {
                        vm.CloseToTray = false;
                        window.Close();
                    }

                    ThemeManager.ApplyDynamicAccent(null, animate: false);
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }

                Assert.AreEqual(1, sessionStorage.SavedCalls.Count, "Реальный выход из трея должен сохранить сессию.");
                Assert.IsTrue(sessionStorage.SavedCalls[0].State.CloseToTray);
                Assert.AreEqual(normalHeight, sessionStorage.SavedCalls[0].State.WindowBounds.Height, 2.0);
            });
        }

        [TestMethod]
        public void MainWindow_ThreeWindowModesAlwaysOnTopAndContextMenu_WorkAndPreserveBoundsInWpfUi()
        {
            RunOnStaThread(() =>
            {
                EnsureAppInitialized();
                ThemeManager.ApplyDynamicAccent(null, animate: false);
                ThemeManager.ApplyTheme(AppTheme.Light);

                Rect workArea = SystemParameters.WorkArea;
                double normalWidth = 460.0;
                double normalHeight = Math.Min(540.0, workArea.Height);
                var sessionStorage = new FakeSessionStateService
                {
                    StoredState = new SessionState
                    {
                        Theme = AppTheme.Light,
                        WindowMode = WindowViewMode.Normal,
                        AlwaysOnTop = false,
                        CloseToTray = false,
                        WindowBounds = new WindowBounds(workArea.Left + 70, workArea.Top + 70, normalWidth, normalHeight)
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
                    trayIcon: new FakeTrayIconService());

                var window = new MainWindow(vm)
                {
                    ShowInTaskbar = false
                };

                try
                {
                    window.Show();
                    FlushDispatcher();
                    vm.InitializeAsync().GetAwaiter().GetResult();
                    FlushDispatcher();
                    window.UpdateLayout();

                    var gridMain = (FrameworkElement)window.FindName("GridMain");
                    var shadeBar = (FrameworkElement)window.FindName("ShadeModeBar");
                    var compactCard = (FrameworkElement)window.FindName("CompactArtworkCard");
                    var shadeSpectrum = (SpectrumVisualizerControl)window.FindName("ShadeSpectrumVisualizer");
                    var btnToggleMode = (Button)window.FindName("BtnToggleCompactMode");
                    var btnShadePin = (Button)window.FindName("BtnShadePin");
                    var btnShadeMode = (Button)window.FindName("BtnShadeMode");
                    var btnCompactPin = (Button)window.FindName("BtnCompactPin");
                    var btnCompactMode = (Button)window.FindName("BtnCompactMode");
                    var btnCompactClose = (Button)window.FindName("BtnCompactClose");
                    var compactOverlay = (Border)window.FindName("CompactOverlayPanel");
                    var compactSlider = (Slider)window.FindName("SbCompactProgress");
                    var btnTrayOptions = (Button)window.FindName("BtnTrayOptions");

                    Assert.IsNotNull(gridMain);
                    Assert.IsNotNull(shadeBar);
                    Assert.IsNotNull(compactCard);
                    Assert.IsNotNull(shadeSpectrum);
                    Assert.IsNotNull(btnToggleMode);
                    Assert.IsNotNull(btnShadePin);
                    Assert.IsNotNull(btnShadeMode);
                    Assert.IsNotNull(btnCompactPin);
                    Assert.IsNotNull(btnCompactMode);
                    Assert.IsNotNull(btnCompactClose);
                    Assert.IsNotNull(compactOverlay);
                    Assert.IsNotNull(compactSlider);
                    Assert.IsNotNull(btnTrayOptions);

                    // 1. Старт в Normal-режиме с Topmost=false.
                    Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
                    Assert.AreEqual(Visibility.Visible, gridMain.Visibility);
                    Assert.AreEqual(Visibility.Collapsed, shadeBar.Visibility);
                    Assert.AreEqual(Visibility.Collapsed, compactCard.Visibility);
                    Assert.IsFalse(window.Topmost);
                    Assert.AreEqual(normalWidth, window.ActualWidth, 2.0);
                    Assert.AreEqual(normalHeight, window.ActualHeight, 2.0);

                    // 2. Переход в Shade Mode: высота ~36-38 px, ширина сохранена, мини-спектр работает.
                    btnToggleMode.Command.Execute(null);
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
                    Assert.AreEqual(Visibility.Collapsed, gridMain.Visibility);
                    Assert.AreEqual(Visibility.Visible, shadeBar.Visibility);
                    Assert.AreEqual(Visibility.Collapsed, compactCard.Visibility);
                    Assert.IsTrue(window.ActualHeight >= 34.0 && window.ActualHeight <= 44.0,
                        $"Ожидалась высота шторки ~36-38 px, получено {window.ActualHeight:F1} px.");
                    Assert.AreEqual(normalWidth, window.ActualWidth, 2.0);
                    Assert.IsFalse(window.Topmost, "Переход в Shade Mode не должен автоматически включать Topmost.");

                    float[] testBands = new float[AudioSpectrumSnapshot.DefaultBandCount];
                    testBands[0] = 0.8f;
                    Assert.IsTrue(shadeSpectrum.UpdateFrame(new AudioSpectrumSnapshot(testBands, 0.7f, 0.65f, true), true, 1.0 / 60.0));
                    Assert.IsTrue(shadeSpectrum.CurrentBandLevels[0] > 0.2f);

                    // 3. Явное закрепление поверх всех окон кнопкой Pin в Shade Mode.
                    btnShadePin.Command.Execute(null);
                    FlushDispatcher();
                    Assert.IsTrue(vm.AlwaysOnTop);
                    Assert.IsTrue(window.Topmost);

                    // 4. Переход из Shade в CompactArtwork Mode: квадрат ~260x260, Topmost сохранён.
                    btnShadeMode.Command.Execute(null);
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
                    Assert.AreEqual(Visibility.Collapsed, gridMain.Visibility);
                    Assert.AreEqual(Visibility.Collapsed, shadeBar.Visibility);
                    Assert.AreEqual(Visibility.Visible, compactCard.Visibility);
                    Assert.AreEqual(262.0, window.ActualWidth, 4.0);
                    Assert.AreEqual(262.0, window.ActualHeight, 4.0);
                    Assert.IsTrue(window.Topmost, "Topmost должен сохраняться при переключении между режимами.");

                    // 5. Прямой выбор режима из контекстного меню ПКМ (CompactArtwork -> Normal).
                    var modeMenu = (ContextMenu)btnCompactMode.ContextMenu;
                    Assert.IsNotNull(modeMenu);
                    modeMenu.DataContext = vm;
                    var normalMenuItem = (MenuItem)LogicalTreeHelper.FindLogicalNode(modeMenu, "MenuModeNormal");
                    Assert.IsNotNull(normalMenuItem);
                    normalMenuItem.Command.Execute(normalMenuItem.CommandParameter);
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
                    Assert.AreEqual(Visibility.Visible, gridMain.Visibility);
                    Assert.AreEqual(normalWidth, window.ActualWidth, 2.0);
                    Assert.AreEqual(normalHeight, window.ActualHeight, 2.0);
                    Assert.IsTrue(window.Topmost);

                    // 6. Отключаем AlwaysOnTop через меню опций окна и проверяем синхронизацию с Topmost.
                    var trayOptionsMenu = btnTrayOptions.ContextMenu;
                    Assert.IsNotNull(trayOptionsMenu);
                    var menuAlwaysOnTop = (MenuItem)LogicalTreeHelper.FindLogicalNode(trayOptionsMenu, "MenuAlwaysOnTop");
                    var menuCloseToTray = (MenuItem)LogicalTreeHelper.FindLogicalNode(trayOptionsMenu, "MenuCloseToTray");
                    Assert.IsNotNull(menuAlwaysOnTop);
                    Assert.IsNotNull(menuCloseToTray);
                    Assert.IsTrue(menuAlwaysOnTop.IsChecked);

                    vm.AlwaysOnTop = false;
                    FlushDispatcher();
                    Assert.IsFalse(window.Topmost);
                    Assert.IsFalse(menuAlwaysOnTop.IsChecked);

                    // 7. Переходим в CompactArtwork и закрываем окно -> в SessionState сохраняются WindowMode=CompactArtwork и ПОЛНЫЕ normalWidth × normalHeight!
                    vm.SetWindowModeCommand.Execute(WindowViewMode.CompactArtwork);
                    FlushDispatcher();
                    window.UpdateLayout();
                    Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
                }
                finally
                {
                    window.Close();
                    FlushDispatcher();
                    ThemeManager.ApplyDynamicAccent(null, animate: false);
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }

                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                SessionState saved = sessionStorage.SavedCalls[0].State;
                Assert.AreEqual(WindowViewMode.CompactArtwork, saved.WindowMode);
                Assert.IsFalse(saved.AlwaysOnTop);
                Assert.IsFalse(saved.CloseToTray);
                Assert.IsNotNull(saved.WindowBounds);
                Assert.AreEqual(normalWidth, saved.WindowBounds.Width, 2.0,
                    "При выходе из CompactArtwork должны сохраняться полные размеры обычного окна (Width).");
                Assert.AreEqual(normalHeight, saved.WindowBounds.Height, 2.0,
                    "При выходе из CompactArtwork должны сохраняться полные размеры обычного окна (Height).");
            });
        }

        private static byte[] CreateSolidPngBytes(int width, int height, byte r, byte g, byte b)
        {
            byte[] pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = 255;
            }

            BitmapSource bitmap = BitmapSource.Create(
                width,
                height,
                96,
                96,
                PixelFormats.Bgra32,
                null,
                pixels,
                width * 4);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                return ms.ToArray();
            }
        }

        private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 2000)
        {
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (predicate())
                    return;
                await Task.Delay(15);
            }
        }

        private static void EnsureAppInitialized()
        {
            if (Application.Current == null)
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
            }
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
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)), "STA-тест превысил таймаут ожидания.");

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
