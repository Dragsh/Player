using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    public class ThemeAndWindowShadeTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampThemeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsThemeAndCompactMode_AndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                Volume = 60,
                Theme = AppTheme.Dark,
                IsCompactMode = true,
                WindowBounds = new WindowBounds(100, 80, 480, 560)
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(AppTheme.Dark, loaded.State.Theme);
            Assert.IsTrue(loaded.State.IsCompactMode);
            Assert.IsNotNull(loaded.State.WindowBounds);
            Assert.AreEqual(560, loaded.State.WindowBounds.Height, 0.001);

            // Невалидное enum-значение нормализуется в Light.
            var invalid = new SessionState { Theme = (AppTheme)999 }.Normalize();
            Assert.AreEqual(AppTheme.Light, invalid.Theme);

            // Старый XML без <Theme> и <IsCompactMode> безопасно читается с Light и false.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><Balance>0</Balance><IsShuffle>false</IsShuffle><IsRepeat>false</IsRepeat></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual(AppTheme.Light, legacy.State.Theme);
            Assert.IsFalse(legacy.State.IsCompactMode);
        }

        [TestMethod]
        public async Task MainViewModel_ThemeAndCompactMode_ToggleRestoreRespectEarlyEditsAndPersistOnShutdown()
        {
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    Theme = AppTheme.Dark,
                    IsCompactMode = true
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

            Assert.AreEqual(AppTheme.Light, vm.Theme);
            Assert.IsFalse(vm.IsDarkTheme);
            Assert.IsFalse(vm.IsCompactMode);
            Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
            Assert.AreEqual(Resources.ThemeButtonToolTipLight, vm.ThemeButtonToolTip);
            StringAssert.Contains(vm.CompactModeButtonToolTip, "Полный");

            await vm.InitializeAsync();

            Assert.AreEqual(AppTheme.Dark, vm.Theme);
            Assert.IsTrue(vm.IsDarkTheme);
            Assert.IsTrue(vm.IsCompactMode);
            Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
            Assert.AreEqual(Resources.ThemeButtonToolTipDark, vm.ThemeButtonToolTip);
            StringAssert.Contains(vm.CompactModeButtonToolTip, "Шторка");

            vm.ToggleThemeCommand.Execute(null);
            Assert.AreEqual(AppTheme.Light, vm.Theme);
            Assert.IsFalse(vm.IsDarkTheme);

            // Цикл из Shade -> CompactArtwork -> Normal -> Shade.
            vm.ToggleCompactModeCommand.Execute(null);
            Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
            Assert.IsTrue(vm.IsCompactMode);
            StringAssert.Contains(vm.CompactModeButtonToolTip, "Мини-плеер");

            vm.ToggleCompactModeCommand.Execute(null);
            Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
            Assert.IsFalse(vm.IsCompactMode);

            vm.ToggleThemeCommand.Execute(null);
            vm.ToggleCompactModeCommand.Execute(null);
            Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
            vm.Shutdown();

            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.AreEqual(AppTheme.Dark, sessionStorage.SavedCalls[0].State.Theme);
            Assert.IsTrue(sessionStorage.SavedCalls[0].State.IsCompactMode);
            Assert.AreEqual(WindowViewMode.Shade, sessionStorage.SavedCalls[0].State.WindowMode);

            // Раннее ручное переключение темы/мини-режима до завершения async-загрузки не перезаписывается.
            var gate = new TaskCompletionSource<SessionStateLoadResult>();
            var delayedStorage = new FakeSessionStateService
            {
                OnLoadAsync = (p, ct) => gate.Task
            };

            using (var vm2 = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                delayedStorage))
            {
                Task initTask = vm2.InitializeAsync();
                vm2.Theme = AppTheme.Light;
                vm2.IsCompactMode = false;

                gate.SetResult(new SessionStateLoadResult(true, new SessionState
                {
                    Theme = AppTheme.Dark,
                    IsCompactMode = true
                }));

                await initTask;

                Assert.AreEqual(AppTheme.Light, vm2.Theme);
                Assert.IsFalse(vm2.IsCompactMode);
            }
        }

        [TestMethod]
        public void MainWindow_DarkThemeAndWindowShade_SwitchLiveShrinkRestoreHeightAndPersistInWpfUi()
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        app.InitializeComponent();
                    }

                    Rect workArea = SystemParameters.WorkArea;
                    double expandedHeight = Math.Min(540.0, workArea.Height);

                    var sessionStorage = new FakeSessionStateService
                    {
                        StoredState = new SessionState
                        {
                            Theme = AppTheme.Light,
                            IsCompactMode = false,
                            WindowBounds = new WindowBounds(workArea.Left + 80, workArea.Top + 60, 460, expandedHeight)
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

                        var eqPanel = (FrameworkElement)window.FindName("EqualizerPanel");
                        var playlistGroup = (FrameworkElement)window.FindName("PlaylistGroupBox");
                        var statusBar = (FrameworkElement)window.FindName("BottomStatusBar");
                        var timeDisplay = (TextBlock)window.FindName("TxbTimeTrekStatus");
                        var btnTheme = (Button)window.FindName("BtnToggleTheme");
                        var btnCompact = (Button)window.FindName("BtnToggleCompactMode");

                        Assert.IsNotNull(eqPanel);
                        Assert.IsNotNull(playlistGroup);
                        Assert.IsNotNull(statusBar);
                        Assert.IsNotNull(btnTheme);
                        Assert.IsNotNull(btnCompact);

                        // Проверяем стартовую светлую тему и полный режим.
                        var lightDict = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Light) };
                        var darkDict = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Dark) };
                        var spectrum = (SpectrumVisualizerControl)window.FindName("SpectrumVisualizer");
                        Assert.IsNotNull(spectrum);

                        Assert.AreEqual(((SolidColorBrush)lightDict["WindowBackgroundBrush"]).Color, ((SolidColorBrush)window.Background).Color);
                        Assert.AreEqual(((SolidColorBrush)lightDict["DisplayTimeForegroundBrush"]).Color, ((SolidColorBrush)timeDisplay.Foreground).Color);
                        Assert.AreEqual(((SolidColorBrush)lightDict["VisualizerBackgroundBrush"]).Color, ((SolidColorBrush)spectrum.VisualizerBackground).Color);
                        Assert.AreEqual(Visibility.Visible, eqPanel.Visibility);
                        Assert.AreEqual(Visibility.Visible, playlistGroup.Visibility);
                        Assert.AreEqual(Visibility.Visible, statusBar.Visibility);
                        double heightBeforeCompact = window.ActualHeight;
                        Assert.AreEqual(expandedHeight, heightBeforeCompact, 2.0);

                        // Переключаемся на тёмную тему Winamp -> фон окна, LCD-дисплей и FFT-визуализатор обновляются в реальном времени.
                        btnTheme.Command.Execute(null);
                        FlushDispatcher();
                        Assert.AreEqual(AppTheme.Dark, vm.Theme);
                        Assert.AreEqual(((SolidColorBrush)darkDict["WindowBackgroundBrush"]).Color, ((SolidColorBrush)window.Background).Color);
                        Assert.AreEqual(((SolidColorBrush)darkDict["DisplayTimeForegroundBrush"]).Color, ((SolidColorBrush)timeDisplay.Foreground).Color);
                        Assert.AreEqual(((SolidColorBrush)darkDict["VisualizerBackgroundBrush"]).Color, ((SolidColorBrush)spectrum.VisualizerBackground).Color);
                        Assert.AreNotEqual(
                            ((SolidColorBrush)lightDict["VisualizerBackgroundBrush"]).Color,
                            ((SolidColorBrush)darkDict["VisualizerBackgroundBrush"]).Color);

                        // Включаем компактный режим (Window Shade) -> GridMain скрывается, показывается узкая полоска ShadeModeBar (~36-38 px).
                        var gridMain = (FrameworkElement)window.FindName("GridMain");
                        var shadeBar = (FrameworkElement)window.FindName("ShadeModeBar");
                        var compactCard = (FrameworkElement)window.FindName("CompactArtworkCard");
                        Assert.IsNotNull(gridMain);
                        Assert.IsNotNull(shadeBar);
                        Assert.IsNotNull(compactCard);

                        btnCompact.Command.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.IsTrue(vm.IsCompactMode);
                        Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
                        Assert.AreEqual(Visibility.Collapsed, gridMain.Visibility);
                        Assert.AreEqual(Visibility.Visible, shadeBar.Visibility);
                        Assert.IsFalse(eqPanel.IsVisible);
                        Assert.IsFalse(playlistGroup.IsVisible);
                        Assert.IsFalse(statusBar.IsVisible);
                        Assert.IsTrue(window.ActualHeight <= 44.0,
                            $"Ожидалась высота шторки <= 44 px, получено {window.ActualHeight:F1} px.");

                        // Второй клик -> мини-плеер с обложкой (CompactArtwork ~260x260).
                        btnCompact.Command.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
                        Assert.AreEqual(Visibility.Visible, compactCard.Visibility);
                        Assert.AreEqual(Visibility.Collapsed, shadeBar.Visibility);

                        // Третий клик -> возвращаемся в обычный режим, восстанавливаются прежняя полная высота и видимость панелей.
                        btnCompact.Command.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.IsFalse(vm.IsCompactMode);
                        Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
                        Assert.AreEqual(Visibility.Visible, gridMain.Visibility);
                        Assert.AreEqual(Visibility.Collapsed, shadeBar.Visibility);
                        Assert.AreEqual(Visibility.Collapsed, compactCard.Visibility);
                        Assert.AreEqual(Visibility.Visible, eqPanel.Visibility);
                        Assert.AreEqual(Visibility.Visible, playlistGroup.Visibility);
                        Assert.AreEqual(Visibility.Visible, statusBar.Visibility);
                        Assert.AreEqual(heightBeforeCompact, window.ActualHeight, 2.0);

                        // Снова сворачиваем в Window Shade и закрываем -> сохраняется IsCompactMode=true (WindowMode=Shade), Dark и полная высота!
                        btnCompact.Command.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();
                    }
                    finally
                    {
                        window.Close();
                        // Возвращаем светлую тему в Application.Current для чистоты последующих тестов.
                        ThemeManager.ApplyTheme(AppTheme.Light);
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }

                    Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                    SessionState saved = sessionStorage.SavedCalls[0].State;
                    Assert.AreEqual(AppTheme.Dark, saved.Theme);
                    Assert.IsTrue(saved.IsCompactMode);
                    Assert.IsNotNull(saved.WindowBounds);
                    Assert.AreEqual(expandedHeight, saved.WindowBounds.Height, 2.0);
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
