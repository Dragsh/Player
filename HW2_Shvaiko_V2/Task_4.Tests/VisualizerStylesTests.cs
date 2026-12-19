using System;
using System.IO;
using System.Linq;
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
    public class VisualizerStylesTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampVisStylesTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void AudioAnalyzerSampleProvider_CapturesTriggeredWaveform_AndResetsCleanly()
        {
            var source = new SineWaveSampleProvider(frequencyHz: 440f, amplitude: 0.8f, sampleRate: 44100);
            var analyzer = new AudioAnalyzerSampleProvider(source);

            float[] buffer = new float[4096];
            analyzer.Read(buffer, 0, buffer.Length);

            AudioSpectrumSnapshot snap = analyzer.CaptureSnapshot();
            Assert.IsTrue(snap.HasSignal);
            Assert.AreEqual(AudioSpectrumSnapshot.DefaultWaveformCount, snap.Waveform.Count);
            Assert.IsTrue(snap.Waveform[0] > 0f, "Триггер zero-crossing должен начинать волну с положительной полуволны.");
            Assert.IsTrue(snap.Waveform.Max() > 0.65f, "Положительная амплитуда волны должна сохраняться.");
            Assert.IsTrue(snap.Waveform.Min() < -0.65f, "Отрицательная амплитуда волны должна сохраняться.");

            analyzer.Reset();
            AudioSpectrumSnapshot empty = analyzer.CaptureSnapshot();
            Assert.IsFalse(empty.HasSignal);
            Assert.IsTrue(empty.Waveform.All(w => w == 0f));
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsOscilloscopeModeAndVisualizerStyle_AndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                VisualizerMode = VisualizerMode.Oscilloscope,
                VisualizerStyle = VisualizerStyle.GradientPeaks
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(VisualizerMode.Oscilloscope, loaded.State.VisualizerMode);
            Assert.AreEqual(VisualizerStyle.GradientPeaks, loaded.State.VisualizerStyle);

            Assert.AreEqual(VisualizerStyle.Classic, new SessionState { VisualizerStyle = (VisualizerStyle)999 }.Normalize().VisualizerStyle);

            // Старый XML без <VisualizerStyle> безопасно читается как Classic.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><VisualizerMode>LevelOnly</VisualizerMode></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual(VisualizerMode.LevelOnly, legacy.State.VisualizerMode);
            Assert.AreEqual(VisualizerStyle.Classic, legacy.State.VisualizerStyle);
        }

        [TestMethod]
        public async Task MainViewModel_VisualizerStyleAndDirectModeCommands_RespectEarlyEditsAndPersistOnShutdown()
        {
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    VisualizerMode = VisualizerMode.Oscilloscope,
                    VisualizerStyle = VisualizerStyle.Fire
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

            Assert.AreEqual(VisualizerStyle.Classic, vm.VisualizerStyle);
            Assert.IsTrue(vm.IsVisualizerStyleClassic);

            await vm.InitializeAsync();
            Assert.AreEqual(VisualizerMode.Oscilloscope, vm.VisualizerMode);
            Assert.IsTrue(vm.IsVisualizerOscilloscope);
            Assert.AreEqual(VisualizerStyle.Fire, vm.VisualizerStyle);
            Assert.IsTrue(vm.IsVisualizerStyleFire);

            vm.SetVisualizerStyleCommand.Execute("GradientPeaks");
            Assert.AreEqual(VisualizerStyle.GradientPeaks, vm.VisualizerStyle);
            Assert.IsTrue(vm.IsVisualizerStyleGradientPeaks);

            vm.SetVisualizerModeCommand.Execute("SpectrumAndLevel");
            Assert.AreEqual(VisualizerMode.SpectrumAndLevel, vm.VisualizerMode);
            Assert.IsTrue(vm.IsVisualizerSpectrum);

            vm.Shutdown();
            Assert.AreEqual(VisualizerMode.SpectrumAndLevel, sessionStorage.SavedCalls[0].State.VisualizerMode);
            Assert.AreEqual(VisualizerStyle.GradientPeaks, sessionStorage.SavedCalls[0].State.VisualizerStyle);

            // Раннее ручное переключение стиля до завершения InitializeAsync не перезаписывается.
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
                vm2.VisualizerStyle = VisualizerStyle.GradientPeaks;
                gate.SetResult(new SessionStateLoadResult(true, new SessionState { VisualizerStyle = VisualizerStyle.Fire }));
                await initTask;

                Assert.AreEqual(VisualizerStyle.GradientPeaks, vm2.VisualizerStyle);
            }
        }

        [TestMethod]
        public void SpectrumVisualizerControl_OscilloscopeDecayAndMainWindowContextMenu_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                // 1. Осциллограф плавно затухает до нуля при остановке воспроизведения.
                var control = new SpectrumVisualizerControl
                {
                    Width = 320,
                    Height = 36,
                    Mode = VisualizerMode.Oscilloscope,
                    VisualStyle = VisualizerStyle.GradientPeaks
                };

                float[] wave = Enumerable.Range(0, AudioSpectrumSnapshot.DefaultWaveformCount)
                    .Select(i => (float)Math.Sin(i * 0.25) * 0.9f)
                    .ToArray();
                var snap = new AudioSpectrumSnapshot(new float[AudioSpectrumSnapshot.DefaultBandCount], 0.7f, 0.7f, true, wave);

                Assert.IsTrue(control.UpdateFrame(snap, isPlaying: true));
                Assert.IsTrue(control.CurrentWaveformSamples.Max() > 0.5f);

                bool stillActive = true;
                for (int frame = 0; frame < 40; frame++)
                {
                    stillActive = control.UpdateFrame(AudioSpectrumSnapshot.Empty, isPlaying: false);
                    if (!stillActive)
                        break;
                }

                Assert.IsFalse(stillActive);
                Assert.IsTrue(control.CurrentWaveformSamples.All(v => v == 0f));

                // 2. Контекстное меню VisualizerContextMenu в MainWindow переключает режим и стиль пиков.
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

                    var border = (Border)window.FindName("VisualizerBorder");
                    var visControl = (SpectrumVisualizerControl)window.FindName("SpectrumVisualizer");
                    Assert.IsNotNull(border?.ContextMenu);
                    border.ContextMenu.DataContext = vm;

                    var menuOsc = (MenuItem)LogicalTreeHelper.FindLogicalNode(border.ContextMenu, "MenuVisOscilloscope");
                    var menuGrad = (MenuItem)LogicalTreeHelper.FindLogicalNode(border.ContextMenu, "MenuVisStyleGradientPeaks");
                    var menuFire = (MenuItem)LogicalTreeHelper.FindLogicalNode(border.ContextMenu, "MenuVisStyleFire");
                    Assert.IsNotNull(menuOsc);
                    Assert.IsNotNull(menuGrad);
                    Assert.IsNotNull(menuFire);

                    menuOsc.Command.Execute(menuOsc.CommandParameter);
                    menuGrad.Command.Execute(menuGrad.CommandParameter);
                    FlushDispatcher();
                    Assert.AreEqual(VisualizerMode.Oscilloscope, visControl.Mode);
                    Assert.AreEqual(VisualizerStyle.GradientPeaks, visControl.VisualStyle);

                    menuFire.Command.Execute(menuFire.CommandParameter);
                    FlushDispatcher();
                    Assert.AreEqual(VisualizerStyle.Fire, visControl.VisualStyle);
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

        private sealed class SineWaveSampleProvider : ISampleProvider
        {
            private readonly float _frequencyHz;
            private readonly float _amplitude;
            private long _frame;
            public WaveFormat WaveFormat { get; }

            public SineWaveSampleProvider(float frequencyHz, float amplitude, int sampleRate)
            {
                _frequencyHz = frequencyHz;
                _amplitude = amplitude;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                double step = 2.0 * Math.PI * _frequencyHz / WaveFormat.SampleRate;
                int frames = count / 2;
                for (int i = 0; i < frames; i++)
                {
                    float s = (float)(Math.Sin(_frame * step) * _amplitude);
                    buffer[offset + i * 2] = s;
                    buffer[offset + i * 2 + 1] = s;
                    _frame++;
                }
                return frames * 2;
            }
        }
    }
}
