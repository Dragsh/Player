using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class ChromeAndAnimationsTests
    {
        [TestMethod]
        public void ThemeDictionaries_LightAndDark_HaveExactKeyAndTypeParity()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                try
                {
                    var light = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Light) };
                    var dark = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Dark) };

                    var lightKeys = light.Keys.Cast<object>().Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal).ToList();
                    var darkKeys = dark.Keys.Cast<object>().Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal).ToList();

                    var missingInDark = lightKeys.Except(darkKeys, StringComparer.Ordinal).ToList();
                    var missingInLight = darkKeys.Except(lightKeys, StringComparer.Ordinal).ToList();

                    Assert.AreEqual(0, missingInDark.Count, "Отсутствуют ключи в DarkWinampTheme.xaml: " + string.Join(", ", missingInDark));
                    Assert.AreEqual(0, missingInLight.Count, "Отсутствуют ключи в LightTheme.xaml: " + string.Join(", ", missingInLight));
                    Assert.IsTrue(lightKeys.Count >= 65, $"Ожидался полный набор тематических токенов, найдено {lightKeys.Count}.");

                    // Проверяем совместимость типов значений по каждому ключу (например, Brush vs Color vs double).
                    foreach (string key in lightKeys)
                    {
                        object lightVal = light[key];
                        object darkVal = dark[key];
                        Assert.IsNotNull(lightVal, $"Ключ '{key}' в LightTheme.xaml равен null.");
                        Assert.IsNotNull(darkVal, $"Ключ '{key}' в DarkWinampTheme.xaml равен null.");
                        bool bothBrushes = lightVal is Brush && darkVal is Brush;
                        Assert.IsTrue(
                            bothBrushes || lightVal.GetType() == darkVal.GetType(),
                            $"Несовпадение типов по ключу '{key}': Light={lightVal.GetType().Name}, Dark={darkVal.GetType().Name}.");
                    }
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        [TestMethod]
        public void SpectrumVisualizerControl_UsesDrawingVisual_SupportsDeltaTimeAndTracksBassEnergy()
        {
            RunOnStaThread(() =>
            {
                try
                {
                    var control = new SpectrumVisualizerControl
                    {
                        Width = 360,
                        Height = 48,
                        Mode = VisualizerMode.SpectrumAndLevel
                    };

                    // Контрол использует аппаратный DrawingVisual внутри VisualCollection.
                    Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(control));
                    Assert.IsInstanceOfType(VisualTreeHelper.GetChild(control, 0), typeof(DrawingVisual));

                    // Низкочастотный импульс поднимает CurrentBassEnergy.
                    float[] bassBands = new float[AudioSpectrumSnapshot.DefaultBandCount];
                    bassBands[0] = 0.95f;
                    bassBands[1] = 0.90f;
                    bassBands[2] = 0.70f;
                    var bassSnapshot = new AudioSpectrumSnapshot(bassBands, 0.85f, 0.80f, true);

                    for (int i = 0; i < 6; i++)
                        Assert.IsTrue(control.UpdateFrame(bassSnapshot, isPlaying: true, deltaTimeSeconds: 1.0 / 60.0));

                    Assert.IsTrue(control.CurrentBassEnergy > 0.45f,
                        $"Ожидалась выраженная энергия низких частот, получено {control.CurrentBassEnergy:F3}.");
                    Assert.IsTrue(control.CurrentBandLevels[0] > 0.75f);

                    // Frame-rate-независимое затухание при 60 FPS доходит до нуля.
                    bool active = true;
                    for (int frame = 0; frame < 90; frame++)
                    {
                        active = control.UpdateFrame(AudioSpectrumSnapshot.Empty, isPlaying: false, deltaTimeSeconds: 1.0 / 60.0);
                        if (!active)
                            break;
                    }

                    Assert.IsFalse(active, "При 60 FPS после остановки энергия должна полностью обнулиться.");
                    Assert.AreEqual(0f, control.CurrentBassEnergy, 0.0001f);
                    Assert.AreEqual(0f, control.CurrentOverallEnergy, 0.0001f);
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        [TestMethod]
        public void MainWindow_WindowChromeHeaderShuffleMarqueeAndDialogDwm_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService(),
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    new FakeSessionStateService(),
                    new FakeErrorLogService(),
                    new FakeAppVersionProvider("0.17.0-beta.1"));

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

                    // 1. Проверяем конфигурацию WindowChrome.
                    WindowChrome chrome = WindowChrome.GetWindowChrome(window);
                    Assert.IsNotNull(chrome, "MainWindow должен использовать WindowChrome.");
                    Assert.AreEqual(36.0, chrome.CaptionHeight, 0.001);
                    Assert.AreEqual(new Thickness(6), chrome.ResizeBorderThickness);
                    Assert.AreEqual(new Thickness(0), chrome.GlassFrameThickness);

                    // 2. Проверяем интерактивные кнопки шапки и бейдж версии.
                    var btnTheme = (Button)window.FindName("BtnToggleTheme");
                    var btnCompact = (Button)window.FindName("BtnToggleCompactMode");
                    var btnSleep = (Button)window.FindName("BtnSleepTimer");
                    var btnTray = (Button)window.FindName("BtnTrayOptions");
                    var btnMin = (Button)window.FindName("BtnMinimize");
                    var btnMax = (Button)window.FindName("BtnMaximizeRestore");
                    var btnClose = (Button)window.FindName("BtnClose");
                    var versionBadge = (TextBlock)window.FindName("TxbVersionBadge");

                    Assert.IsNotNull(btnMin);
                    Assert.IsNotNull(btnMax);
                    Assert.IsNotNull(btnClose);
                    Assert.IsNotNull(versionBadge);
                    Assert.AreEqual("v0.17.0-beta.1", versionBadge.Text);

                    foreach (Button headerBtn in new[] { btnTheme, btnCompact, btnSleep, btnTray, btnMin, btnMax, btnClose })
                    {
                        Assert.IsTrue(
                            WindowChrome.GetIsHitTestVisibleInChrome(headerBtn),
                            $"Кнопка '{headerBtn.Name}' в шапке должна иметь WindowChrome.IsHitTestVisibleInChrome=True.");
                    }

                    // В Shade и CompactArtwork кнопка Maximize отключена, а при возврате в Normal снова активна.
                    Assert.IsTrue(btnMax.IsEnabled);
                    btnCompact.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
                    Assert.IsFalse(btnMax.IsEnabled, "В компактном режиме Window Shade кнопка Maximize должна быть отключена.");
                    btnCompact.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
                    Assert.IsFalse(btnMax.IsEnabled, "В мини-плеере с обложкой кнопка Maximize должна быть отключена.");
                    btnCompact.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
                    Assert.IsTrue(btnMax.IsEnabled);

                    // 3. Проверяем компенсацию отступов Maximized-окна и DWM-вызов для диалогов.
                    Thickness maxPadding = NativeWindowThemeHelper.GetMaximizedWindowPadding(window);
                    Assert.IsTrue(maxPadding.Left >= 4.0 && maxPadding.Top >= 4.0);

                    vm.Theme = AppTheme.Dark;
                    FlushDispatcher();
                    Assert.AreEqual(AppTheme.Dark, ThemeManager.CurrentTheme);

                    var promptWindow = new InputPromptWindow(new InputPromptViewModel("Тест", "Введите имя", "OK"))
                    {
                        ShowInTaskbar = false,
                        Left = -3000,
                        Top = -3000
                    };
                    try
                    {
                        promptWindow.Show();
                        FlushDispatcher();
                        NativeWindowThemeHelper.ApplyWindowTheme(promptWindow, true);
                    }
                    finally
                    {
                        promptWindow.Close();
                    }

                    // 4. Проверяем кнопку Shuffle (CheckBoxShaffl) — единый стиль без квадратного чекбокса.
                    var chkShuffle = (CheckBox)window.FindName("CheckBoxShaffl");
                    Assert.IsNotNull(chkShuffle);
                    Assert.AreSame(Application.Current.TryFindResource("ShuffleToggleCheckBoxStyle"), chkShuffle.Style);
                    Assert.IsNull(chkShuffle.Template.FindName("CheckBorder", chkShuffle), "У кнопки Shuffle не должно быть квадратного чекбокса.");
                    Assert.IsNotNull(chkShuffle.Template.FindName("ShuffleIcon", chkShuffle), "У кнопки Shuffle должна быть векторная иконка.");

                    // 5. Проверяем умную бегущую строку и OpacityMask.
                    var marqueeCanvas = (Canvas)window.FindName("MarqueeCanvas");
                    var txbTrackInfo = (TextBlock)window.FindName("TxbTrekInfo");
                    Assert.IsNotNull(marqueeCanvas);
                    Assert.IsNotNull(txbTrackInfo);

                    txbTrackInfo.Text = "Short";
                    window.UpdateLayout();
                    FlushDispatcher();
                    Assert.IsNull(marqueeCanvas.OpacityMask, "Для короткого названия трека OpacityMask не должен применяться.");

                    txbTrackInfo.Text = "Very Long Track Title That Definitely Exceeds The Visible LCD Display Width In Simple Winamp";
                    window.UpdateLayout();
                    FlushDispatcher();
                    Assert.IsInstanceOfType(marqueeCanvas.OpacityMask, typeof(LinearGradientBrush),
                        "Для длинного названия трека должен применяться LinearGradientBrush OpacityMask.");
                }
                finally
                {
                    window.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        [TestMethod]
        public void MainWindow_EqualizerToggle_ExpandsHeightOpacityChevronAndCollapsesCleanly()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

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
                    window.UpdateLayout();

                    var btnToggle = (Button)window.FindName("BtnToggleEqualizer");
                    var eqBody = (Border)window.FindName("EqualizerBody");
                    var eqScale = (ScaleTransform)window.FindName("EqualizerBodyScale");
                    var chevronRotate = (RotateTransform)window.FindName("EqualizerChevronRotate");
                    var bandsControl = (ItemsControl)window.FindName("EqualizerBandsControl");
                    var btnReset = (Button)window.FindName("BtnResetEqualizer");

                    Assert.IsNotNull(btnToggle);
                    Assert.IsNotNull(eqBody);
                    Assert.AreEqual(Visibility.Collapsed, eqBody.Visibility);

                    // Имитируем реальный клик по кнопке "> Эквалайзер" через UI Automation Invoke.
                    var togglePeer = new System.Windows.Automation.Peers.ButtonAutomationPeer(btnToggle);
                    var invokeProvider = (System.Windows.Automation.Provider.IInvokeProvider)togglePeer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
                    invokeProvider.Invoke();
                    FlushDispatcher();
                    Assert.IsTrue(vm.Equalizer.IsExpanded, "Клик по BtnToggleEqualizer должен выставить IsExpanded=true.");

                    DateTime deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(800);
                    while (DateTime.UtcNow < deadline && (eqBody.ActualHeight < 80.0 || eqScale.ScaleY < 0.99 || eqBody.Opacity < 0.99 || chevronRotate.Angle < 89.0))
                    {
                        FlushDispatcher();
                        window.UpdateLayout();
                        Thread.Sleep(20);
                    }

                    Assert.AreEqual(Visibility.Visible, eqBody.Visibility, "EqualizerBody должен стать Visible.");
                    Assert.IsTrue(eqBody.ActualHeight >= 80.0,
                        $"Ожидалась раскрытая высота EqualizerBody >= 80 px, получено {eqBody.ActualHeight:F1} px (ScaleY={eqScale?.ScaleY:F3}, Opacity={eqBody.Opacity:F3}, Angle={chevronRotate?.Angle:F1}).");
                    Assert.IsTrue(eqScale.ScaleY > 0.99, $"Ожидался ScaleY ~1.0, получено {eqScale.ScaleY:F3}.");
                    Assert.IsTrue(eqBody.Opacity > 0.95, $"Ожидалась Opacity > 0.95, получено {eqBody.Opacity:F3}.");
                    Assert.IsTrue(chevronRotate.Angle > 85.0, $"Ожидался поворот шеврона ~90°, получено {chevronRotate.Angle:F1}°.");
                    Assert.IsTrue(bandsControl.ActualHeight >= 70.0, $"Полосы эквалайзера должны быть видны (ActualHeight={bandsControl.ActualHeight:F1}).");
                    Assert.IsTrue(btnReset.IsHitTestVisible && btnReset.ActualHeight > 10.0, "Кнопка сброса должна быть доступна для клика.");

                    // Проверяем интерактивность полос и кнопки сброса в раскрытом состоянии.
                    vm.Equalizer.Bands[0].GainDb = 6.0;
                    FlushDispatcher();
                    Assert.AreEqual(6.0, vm.Equalizer.Bands[0].GainDb, 0.001);

                    var resetPeer = new System.Windows.Automation.Peers.ButtonAutomationPeer(btnReset);
                    var resetInvoke = (System.Windows.Automation.Provider.IInvokeProvider)resetPeer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
                    resetInvoke.Invoke();
                    FlushDispatcher();
                    Assert.AreEqual(0.0, vm.Equalizer.Bands[0].GainDb, 0.001, "Кнопка сброса должна сбрасывать полосу в 0 dB.");

                    // Повторный клик сворачивает панель обратно.
                    invokeProvider.Invoke();
                    FlushDispatcher();
                    Assert.IsFalse(vm.Equalizer.IsExpanded);

                    DateTime collapseDeadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(600);
                    while (DateTime.UtcNow < collapseDeadline && eqBody.Visibility != Visibility.Collapsed)
                    {
                        FlushDispatcher();
                        window.UpdateLayout();
                        Thread.Sleep(20);
                    }

                    Assert.AreEqual(Visibility.Collapsed, eqBody.Visibility, "После сворачивания EqualizerBody должен стать Collapsed.");
                    Assert.IsTrue(chevronRotate.Angle < 5.0, $"После сворачивания шеврон должен вернуться к 0°, получено {chevronRotate.Angle:F1}°.");

                    // Быстрое переключение: раскрыть -> свернуть -> снова раскрыть — финальное состояние остаётся раскрытым.
                    invokeProvider.Invoke();
                    invokeProvider.Invoke();
                    invokeProvider.Invoke();
                    FlushDispatcher();
                    Assert.IsTrue(vm.Equalizer.IsExpanded);

                    DateTime reopenDeadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(800);
                    while (DateTime.UtcNow < reopenDeadline && (eqScale.ScaleY < 0.99 || eqBody.ActualHeight < 80.0 || chevronRotate.Angle < 89.0))
                    {
                        FlushDispatcher();
                        window.UpdateLayout();
                        Thread.Sleep(20);
                    }

                    Assert.AreEqual(Visibility.Visible, eqBody.Visibility);
                    Assert.IsTrue(eqBody.ActualHeight >= 80.0, $"После повторного раскрытия ожидалась высота >= 80 px, получено {eqBody.ActualHeight:F1} px.");
                    Assert.IsTrue(eqScale.ScaleY > 0.99);
                    Assert.IsTrue(chevronRotate.Angle > 85.0);
                }
                finally
                {
                    window.Close();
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
