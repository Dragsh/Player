using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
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
    public class MuteAndModeShortcutsTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SimpleWinampMuteTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void MainViewModel_MuteLifecycle_SilencesAudioPreservesVolumeAutoUnmutesAndTogglesShuffle()
        {
            var audio = new FakeAudioPlayerService { Volume = 70 };
            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService()))
            {
                Assert.IsFalse(vm.IsMuted);
                Assert.AreEqual(70.0, vm.Volume, 0.001);
                Assert.AreEqual(70.0, audio.Volume, 0.001);
                Assert.AreEqual(Resources.MuteButtonToolTipUnmuted, vm.MuteButtonToolTip);

                // 1. Включаем Mute -> audio.Volume = 0, но логическая громкость 70 сохранена.
                vm.ToggleMuteCommand.Execute(null);
                Assert.IsTrue(vm.IsMuted);
                Assert.AreEqual(70.0, vm.Volume, 0.001);
                Assert.AreEqual(0.0, audio.Volume, 0.001);
                Assert.AreEqual(Resources.MuteButtonToolTipMuted, vm.MuteButtonToolTip);

                // 2. Снимаем Mute -> audio.Volume возвращается на 70.
                vm.ToggleMuteCommand.Execute(null);
                Assert.IsFalse(vm.IsMuted);
                Assert.AreEqual(70.0, vm.Volume, 0.001);
                Assert.AreEqual(70.0, audio.Volume, 0.001);

                // 3. Повышение громкости при активном Mute автоматически снимает Mute.
                vm.IsMuted = true;
                Assert.AreEqual(0.0, audio.Volume, 0.001);
                vm.VolumeUpCommand.Execute(null);
                Assert.IsFalse(vm.IsMuted);
                Assert.AreEqual(75.0, vm.Volume, 0.001);
                Assert.AreEqual(75.0, audio.Volume, 0.001);

                // 4. Снятие Mute при нулевой громкости восстанавливает последнюю ненулевую громкость (75).
                vm.Volume = 0.0;
                Assert.AreEqual(0.0, audio.Volume, 0.001);
                vm.IsMuted = true;
                vm.IsMuted = false;
                Assert.IsFalse(vm.IsMuted);
                Assert.AreEqual(75.0, vm.Volume, 0.001);
                Assert.AreEqual(75.0, audio.Volume, 0.001);

                // 5. ToggleShuffleCommand переключает IsShuffle.
                Assert.IsFalse(vm.IsShuffle);
                vm.ToggleShuffleCommand.Execute(null);
                Assert.IsTrue(vm.IsShuffle);
                vm.ToggleShuffleCommand.Execute(null);
                Assert.IsFalse(vm.IsShuffle);
            }
        }

        [TestMethod]
        public async Task XmlSessionStateService_AndMainViewModel_PersistRestoreIsMutedAndSupportLegacyXml()
        {
            string sessionPath = System.IO.Path.Combine(_tempDir, "sessionState.xml");
            var xmlService = new XmlSessionStateService(sessionPath);

            // 1. Round-trip IsMuted = true с громкостью 64.
            await xmlService.SaveAsync(new SessionState { Volume = 64, IsMuted = true }, sessionPath);
            SessionStateLoadResult loaded = await xmlService.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(64.0, loaded.State.Volume, 0.001);
            Assert.IsTrue(loaded.State.IsMuted);

            // 2. Старый XML без <IsMuted> читается как IsMuted = false.
            string legacyPath = System.IO.Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(legacyPath, "<?xml version=\"1.0\" encoding=\"utf-8\"?><SessionState><Volume>42</Volume></SessionState>");
            SessionStateLoadResult legacy = await xmlService.LoadAsync(legacyPath);
            Assert.AreEqual(42.0, legacy.State.Volume, 0.001);
            Assert.IsFalse(legacy.State.IsMuted);

            // 3. MainViewModel восстанавливает IsMuted = true (audio.Volume == 0, vm.Volume == 64) и сохраняет обратно.
            var audio = new FakeAudioPlayerService();
            var sessionFake = new FakeSessionStateService
            {
                StoredState = new SessionState { Volume = 64, IsMuted = true }
            };

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionFake);

            await vm.InitializeAsync();
            Assert.IsTrue(vm.IsMuted);
            Assert.AreEqual(64.0, vm.Volume, 0.001);
            Assert.AreEqual(0.0, audio.Volume, 0.001);

            // Снятие Mute после перезапуска возвращает громкость 64 на аудиодвижок.
            vm.ToggleMuteCommand.Execute(null);
            Assert.IsFalse(vm.IsMuted);
            Assert.AreEqual(64.0, audio.Volume, 0.001);

            vm.IsMuted = true;
            vm.Shutdown();
            Assert.AreEqual(1, sessionFake.SavedCalls.Count);
            Assert.IsTrue(sessionFake.SavedCalls[0].State.IsMuted);
            Assert.AreEqual(64.0, sessionFake.SavedCalls[0].State.Volume, 0.001);
        }

        [TestMethod]
        public void MainWindow_MuteButtonAndMRSAndVolumeMuteShortcuts_RespectFocusInWpfUi()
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

                    var audio = new FakeAudioPlayerService { Volume = 60 };
                    var vm = new MainViewModel(
                        new PlaybackSession(new PlayList()),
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

                        var muteButton = (Button)window.FindName("BtnMute");
                        var volumeSlider = (Slider)window.FindName("VolumeSlider");
                        var muteWaves = (System.Windows.Shapes.Path)window.FindName("MuteWavesPath");
                        var muteCross = (System.Windows.Shapes.Path)window.FindName("MuteCrossPath");
                        var listBox = (ListBox)window.FindName("LbxTreks");
                        var searchBox = (TextBox)window.FindName("TxbPlaylistSearch");
                        var presetCombo = (ComboBox)window.FindName("CmbEqualizerPreset");

                        // 1. Проверяем регистрацию аппаратной клавиши VolumeMute.
                        bool hasVolumeMuteBinding = window.InputBindings
                            .OfType<KeyBinding>()
                            .Any(kb => kb.Key == Key.VolumeMute && ReferenceEquals(kb.Command, vm.ToggleMuteCommand));
                        Assert.IsTrue(hasVolumeMuteBinding, "KeyBinding для VolumeMute должен быть зарегистрирован.");

                        Assert.IsNotNull(muteButton);
                        Assert.AreEqual(Visibility.Visible, muteWaves.Visibility);
                        Assert.AreEqual(Visibility.Collapsed, muteCross.Visibility);
                        Assert.AreEqual(1.0, volumeSlider.Opacity, 0.001);

                        // 2. Клавиша M в ListBox включает Mute и обновляет визуальное состояние кнопки и слайдера.
                        KeyEventArgs mKey = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.M);
                        FlushDispatcher();
                        Assert.IsTrue(mKey.Handled);
                        Assert.IsTrue(vm.IsMuted);
                        Assert.AreEqual(0.0, audio.Volume, 0.001);
                        Assert.AreEqual(Visibility.Collapsed, muteWaves.Visibility);
                        Assert.AreEqual(Visibility.Visible, muteCross.Visibility);
                        Assert.AreEqual(0.45, volumeSlider.Opacity, 0.001);

                        // 3. Клавиша R циклически переключает Repeat: Off -> All -> One.
                        KeyEventArgs rKey1 = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.R);
                        Assert.IsTrue(rKey1.Handled);
                        Assert.AreEqual(RepeatMode.All, vm.RepeatMode);

                        KeyEventArgs rKey2 = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.R);
                        Assert.IsTrue(rKey2.Handled);
                        Assert.AreEqual(RepeatMode.One, vm.RepeatMode);

                        // 4. Клавиша S переключает Shuffle.
                        KeyEventArgs sKey = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.S);
                        Assert.IsTrue(sKey.Handled);
                        Assert.IsTrue(vm.IsShuffle);

                        // 5. В поле поиска (TextBox) клавиши M, R, S НЕ перехватываются (можно вводить текст).
                        Assert.IsFalse(RaiseKeyEvent(window, searchBox, UIElement.PreviewKeyDownEvent, Key.M).Handled);
                        Assert.IsFalse(RaiseKeyEvent(window, searchBox, UIElement.PreviewKeyDownEvent, Key.R).Handled);
                        Assert.IsFalse(RaiseKeyEvent(window, searchBox, UIElement.PreviewKeyDownEvent, Key.S).Handled);
                        Assert.IsTrue(vm.IsMuted);
                        Assert.AreEqual(RepeatMode.One, vm.RepeatMode);
                        Assert.IsTrue(vm.IsShuffle);

                        // 6. При открытом списке пресетов эквалайзера M/R/S также не перехватываются.
                        presetCombo.IsDropDownOpen = true;
                        FlushDispatcher();
                        Assert.IsFalse(RaiseKeyEvent(window, presetCombo, UIElement.PreviewKeyDownEvent, Key.M).Handled);
                        Assert.IsFalse(RaiseKeyEvent(window, presetCombo, UIElement.PreviewKeyDownEvent, Key.R).Handled);
                        Assert.IsFalse(RaiseKeyEvent(window, presetCombo, UIElement.PreviewKeyDownEvent, Key.S).Handled);
                        presetCombo.IsDropDownOpen = false;

                        // 7. Клик по кнопке BtnMute снимает Mute.
                        muteButton.Command.Execute(null);
                        FlushDispatcher();
                        Assert.IsFalse(vm.IsMuted);
                        Assert.AreEqual(60.0, audio.Volume, 0.001);
                        Assert.AreEqual(1.0, volumeSlider.Opacity, 0.001);
                    }
                    finally
                    {
                        window.Close();
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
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
