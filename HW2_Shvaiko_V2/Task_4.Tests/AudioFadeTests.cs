using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class AudioFadeTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampFadeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void EqualizerSampleProvider_SoftFadeInOutReversalAndCancel_RampSmoothlyPerFrame()
        {
            // Постоянный стереосигнал 0.5 на 1000 Гц -> 100 мс = ровно 100 стереофреймов (200 сэмплов).
            var source = new ConstantStereoProvider(0.5f, sampleRate: 1000);
            var provider = new EqualizerSampleProvider(source)
            {
                Volume = 100,
                Balance = 0,
                IsEnabled = false
            };

            // 1. Fade-in от 0 до 1 за 100 мс (100 фреймов): сигнал монотонно нарастает, L и R равны.
            provider.SetFadeGainImmediate(0f);
            provider.StartFadeIn(100);
            Assert.IsTrue(provider.IsFading);

            float[] buf = new float[200];
            provider.Read(buf, 0, buf.Length);

            Assert.IsFalse(provider.IsFading);
            Assert.AreEqual(1.0f, provider.CurrentFadeGain, 0.001f);
            Assert.IsTrue(buf[0] < 0.05f, "Начальный сэмпл fade-in должен быть близок к нулю.");
            Assert.AreEqual(buf[0], buf[1], 0.0001f, "Левый и правый каналы фрейма должны получать одинаковый FadeGain.");
            Assert.IsTrue(buf[100] > buf[20] && buf[198] > buf[100], "Огибающая fade-in должна расти монотонно.");
            Assert.AreEqual(0.5f, buf[198], 0.01f, "В конце fade-in амплитуда должна достичь исходных 0.5.");

            // 2. Fade-out от 1 до 0 за 100 мс: на половине пути разворачиваем обратно в fade-in -> callback не вызывается!
            int fadeOutCompleted = 0;
            provider.StartFadeOut(100, () => fadeOutCompleted++);

            float[] half = new float[100]; // 50 фреймов
            provider.Read(half, 0, half.Length);
            Assert.AreEqual(0, fadeOutCompleted);
            Assert.IsTrue(provider.CurrentFadeGain > 0.4f && provider.CurrentFadeGain < 0.6f);

            // Разворот огибающей обратно к 1.0:
            provider.StartFadeIn(100);
            provider.Read(buf, 0, buf.Length);
            Assert.AreEqual(0, fadeOutCompleted, "Отменённый fade-out не должен вызывать callback.");
            Assert.AreEqual(1.0f, provider.CurrentFadeGain, 0.001f);

            // 3. Полный fade-out до 0 вызывает callback ровно один раз.
            provider.StartFadeOut(100, () => fadeOutCompleted++);
            provider.Read(buf, 0, buf.Length);
            Assert.AreEqual(1, fadeOutCompleted);
            Assert.AreEqual(0.0f, provider.CurrentFadeGain, 0.0001f);
            Assert.AreEqual(0.0f, buf[198], 0.001f);

            // 4. CancelFade сбрасывает огибающую без вызова callback.
            provider.SetFadeGainImmediate(1f);
            provider.StartFadeOut(100, () => fadeOutCompleted++);
            provider.CancelFade(resetGain: 1f);
            Assert.IsFalse(provider.IsFading);
            Assert.AreEqual(1.0f, provider.CurrentFadeGain, 0.0001f);
            provider.Read(buf, 0, buf.Length);
            Assert.AreEqual(1, fadeOutCompleted);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsFadeDuration_NormalizesInvalidAndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState { FadeDurationMs = AudioFadePresets.LongMs };
            await service.SaveAsync(state, sessionPath);

            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(1000, loaded.State.FadeDurationMs);

            // Явное отключение (0 мс) сохраняется как 0.
            state.FadeDurationMs = 0;
            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loadedOff = await service.LoadAsync(sessionPath);
            Assert.AreEqual(0, loadedOff.State.FadeDurationMs);

            // Отрицательное значение нормализуется в 250 мс, слишком большое — в MaxDurationMs.
            Assert.AreEqual(AudioFadePresets.DefaultDurationMs, new SessionState { FadeDurationMs = -50 }.Normalize().FadeDurationMs);
            Assert.AreEqual(AudioFadePresets.MaxDurationMs, new SessionState { FadeDurationMs = 99999 }.Normalize().FadeDurationMs);

            // Старый XML без <FadeDurationMs> безопасно читается со значением по умолчанию 250 мс.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><Balance>0</Balance><IsShuffle>false</IsShuffle><IsRepeat>false</IsRepeat></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual(AudioFadePresets.DefaultDurationMs, legacy.State.FadeDurationMs);
        }

        [TestMethod]
        public async Task MainViewModel_FadeDuration_SyncsAudioPlayerRespectsEarlyEditsAndPersistsOnShutdown()
        {
            var audio = new FakeAudioPlayerService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState { FadeDurationMs = AudioFadePresets.MediumMs }
            };

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage);

            Assert.AreEqual(250, vm.FadeDurationMs);
            Assert.IsTrue(vm.IsFade250);
            Assert.AreEqual(250, audio.FadeDurationMs);

            await vm.InitializeAsync();
            Assert.AreEqual(500, vm.FadeDurationMs);
            Assert.IsTrue(vm.IsFade500);
            Assert.AreEqual(500, audio.FadeDurationMs);

            vm.SetFadeDurationCommand.Execute("1000");
            Assert.AreEqual(1000, vm.FadeDurationMs);
            Assert.IsTrue(vm.IsFade1000);
            Assert.AreEqual(1000, audio.FadeDurationMs);

            vm.SetFadeDurationCommand.Execute("0");
            Assert.AreEqual(0, vm.FadeDurationMs);
            Assert.IsTrue(vm.IsFadeOff);
            Assert.AreEqual(0, audio.FadeDurationMs);

            vm.Shutdown();
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.AreEqual(0, sessionStorage.SavedCalls[0].State.FadeDurationMs);

            // Раннее ручное изменение FadeDurationMs до завершения InitializeAsync не перезаписывается.
            var gate = new TaskCompletionSource<SessionStateLoadResult>();
            var delayedStorage = new FakeSessionStateService { OnLoadAsync = (p, ct) => gate.Task };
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
                vm2.FadeDurationMs = AudioFadePresets.LongMs;
                gate.SetResult(new SessionStateLoadResult(true, new SessionState { FadeDurationMs = 0 }));
                await initTask;

                Assert.AreEqual(AudioFadePresets.LongMs, vm2.FadeDurationMs);
            }
        }

        [TestMethod]
        public void MainWindow_TrayOptionsMenu_ExposesFadePresetsAndUpdatesViewModelInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                var audio = new FakeAudioPlayerService();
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

                    var btnTray = (Button)window.FindName("BtnTrayOptions");
                    Assert.IsNotNull(btnTray?.ContextMenu);
                    btnTray.ContextMenu.DataContext = vm;

                    var menuFadeOff = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuFadeOff");
                    var menuFade250 = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuFade250");
                    var menuFade500 = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuFade500");
                    var menuFade1000 = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTray.ContextMenu, "MenuFade1000");

                    Assert.IsNotNull(menuFadeOff);
                    Assert.IsNotNull(menuFade250);
                    Assert.IsNotNull(menuFade500);
                    Assert.IsNotNull(menuFade1000);

                    menuFade500.Command.Execute(menuFade500.CommandParameter);
                    FlushDispatcher();
                    Assert.AreEqual(500, vm.FadeDurationMs);
                    Assert.AreEqual(500, audio.FadeDurationMs);

                    menuFadeOff.Command.Execute(menuFadeOff.CommandParameter);
                    FlushDispatcher();
                    Assert.AreEqual(0, vm.FadeDurationMs);
                    Assert.AreEqual(0, audio.FadeDurationMs);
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

        private sealed class ConstantStereoProvider : ISampleProvider
        {
            private readonly float _value;
            public WaveFormat WaveFormat { get; }

            public ConstantStereoProvider(float value, int sampleRate)
            {
                _value = value;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++)
                    buffer[offset + i] = _value;
                return count;
            }
        }
    }
}
