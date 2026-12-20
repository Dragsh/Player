using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class SpectrumVisualizerTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampVisualizerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void AudioAnalyzerSampleProvider_SeparatesLowMidHighFrequencies_ReflectsStereoBalanceVolumeAndReset()
        {
            AudioSpectrumSnapshot lowSnap = CaptureSineSnapshot(frequencyHz: 100f, volume: 100, balance: 0);
            AudioSpectrumSnapshot midSnap = CaptureSineSnapshot(frequencyHz: 1000f, volume: 100, balance: 0);
            AudioSpectrumSnapshot highSnap = CaptureSineSnapshot(frequencyHz: 8000f, volume: 100, balance: 0);

            Assert.IsTrue(lowSnap.HasSignal);
            Assert.IsTrue(midSnap.HasSignal);
            Assert.IsTrue(highSnap.HasSignal);
            Assert.AreEqual(AudioSpectrumSnapshot.DefaultBandCount, lowSnap.Bands.Count);

            int lowPeakBand = IndexOfMax(lowSnap.Bands);
            int midPeakBand = IndexOfMax(midSnap.Bands);
            int highPeakBand = IndexOfMax(highSnap.Bands);

            Assert.IsTrue(lowPeakBand < midPeakBand && midPeakBand < highPeakBand,
                $"Ожидалось монотонное смещение пиковой полосы по частоте: low={lowPeakBand}, mid={midPeakBand}, high={highPeakBand}.");
            Assert.IsTrue(lowSnap.Bands[lowPeakBand] > 0.6f, $"Низкочастотный пик слишком слабый: {lowSnap.Bands[lowPeakBand]:F3}");
            Assert.IsTrue(midSnap.Bands[midPeakBand] > 0.6f, $"Среднечастотный пик слишком слабый: {midSnap.Bands[midPeakBand]:F3}");
            Assert.IsTrue(highSnap.Bands[highPeakBand] > 0.6f, $"Высокочастотный пик слишком слабый: {highSnap.Bands[highPeakBand]:F3}");

            // Баланс влево (-100) и вправо (+100) отражается в L/R уровнях post-EQ цепочки.
            AudioSpectrumSnapshot leftOnly = CaptureSineSnapshot(frequencyHz: 1000f, volume: 100, balance: -100);
            Assert.IsTrue(leftOnly.LeftLevel > 0.5f, $"Ожидался высокий левый уровень, получено {leftOnly.LeftLevel:F3}.");
            Assert.AreEqual(0f, leftOnly.RightLevel, 0.001f);

            AudioSpectrumSnapshot rightOnly = CaptureSineSnapshot(frequencyHz: 1000f, volume: 100, balance: 100);
            Assert.AreEqual(0f, rightOnly.LeftLevel, 0.001f);
            Assert.IsTrue(rightOnly.RightLevel > 0.5f, $"Ожидался высокий правый уровень, получено {rightOnly.RightLevel:F3}.");

            // Громкость 0 (или Mute) обнуляет уровни и спектр.
            AudioSpectrumSnapshot muted = CaptureSineSnapshot(frequencyHz: 1000f, volume: 0, balance: 0);
            Assert.AreEqual(0f, muted.LeftLevel, 0.001f);
            Assert.AreEqual(0f, muted.RightLevel, 0.001f);
            Assert.IsFalse(muted.HasSignal);

            // Reset полностью сбрасывает накопленный кольцевой буфер и уровни.
            var source = new StereoSineSampleProvider(1000f, amplitude: 0.7f, sampleRate: 44100);
            var eq = new EqualizerSampleProvider(source) { Volume = 100, Balance = 0, IsEnabled = false };
            var analyzer = new AudioAnalyzerSampleProvider(eq);
            float[] buffer = new float[4096];
            analyzer.Read(buffer, 0, buffer.Length);

            Assert.IsTrue(analyzer.CaptureSnapshot().HasSignal);
            analyzer.Reset();

            AudioSpectrumSnapshot afterReset = analyzer.CaptureSnapshot();
            Assert.IsFalse(afterReset.HasSignal);
            Assert.AreEqual(0f, afterReset.LeftLevel, 0.0001f);
            Assert.AreEqual(0f, afterReset.RightLevel, 0.0001f);
            Assert.IsTrue(afterReset.Bands.All(b => b == 0f));
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsVisualizerMode_AndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                Volume = 70,
                VisualizerMode = VisualizerMode.LevelOnly
            };

            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(VisualizerMode.LevelOnly, loaded.State.VisualizerMode);

            state.VisualizerMode = VisualizerMode.Off;
            await service.SaveAsync(state, sessionPath);
            SessionStateLoadResult loadedOff = await service.LoadAsync(sessionPath);
            Assert.AreEqual(VisualizerMode.Off, loadedOff.State.VisualizerMode);

            // Невалидное enum-значение нормализуется в SpectrumAndLevel.
            var invalid = new SessionState { VisualizerMode = (VisualizerMode)999 }.Normalize();
            Assert.AreEqual(VisualizerMode.SpectrumAndLevel, invalid.VisualizerMode);

            // Старый XML без <VisualizerMode> безопасно читается со значением по умолчанию SpectrumAndLevel.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><Balance>0</Balance><IsShuffle>false</IsShuffle><IsRepeat>false</IsRepeat></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual(VisualizerMode.SpectrumAndLevel, legacy.State.VisualizerMode);
        }

        [TestMethod]
        public async Task MainViewModel_VisualizerMode_CyclesSnapshotsRespectsEarlyEditsAndPersistsOnShutdown()
        {
            var fakeAudio = new FakeAudioPlayerService
            {
                SpectrumSnapshotToReturn = new AudioSpectrumSnapshot(
                    Enumerable.Repeat(0.65f, AudioSpectrumSnapshot.DefaultBandCount).ToArray(),
                    0.8f,
                    0.6f,
                    true)
            };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    VisualizerMode = VisualizerMode.LevelOnly
                }
            };

            var playList = new PlayList();
            var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                fakeAudio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage);

            Assert.AreEqual(VisualizerMode.SpectrumAndLevel, vm.VisualizerMode);
            Assert.AreEqual(Resources.VisualizerModeSpectrumToolTip, vm.VisualizerModeToolTip);

            await vm.InitializeAsync();
            Assert.AreEqual(VisualizerMode.LevelOnly, vm.VisualizerMode);
            Assert.AreEqual(Resources.VisualizerModeLevelToolTip, vm.VisualizerModeToolTip);

            // Пока плеер на паузе/остановлен, снимок пустой и сервис не дёргается.
            AudioSpectrumSnapshot idleSnapshot = vm.CaptureVisualizerSnapshot();
            Assert.IsFalse(idleSnapshot.HasSignal);
            Assert.AreEqual(0, fakeAudio.GetSpectrumSnapshotCalls);

            // Запускаем воспроизведение (добавляем трек в плейлист и жмём Play).
            string trackPath = Path.Combine(_tempDir, "sample.mp3");
            File.WriteAllBytes(trackPath, new byte[] { 0x01, 0x02 });
            TrackItem track = TestData.CreateTrack("Sample", "Artist", "02:00", trackPath);
            playList.AddTracks(new[] { track });
            vm.PlayCommand.Execute(null);
            Assert.IsTrue(vm.IsPlaying);

            AudioSpectrumSnapshot liveSnapshot = vm.CaptureVisualizerSnapshot();
            Assert.IsTrue(liveSnapshot.HasSignal);
            Assert.AreEqual(0.8f, liveSnapshot.LeftLevel, 0.001f);
            Assert.AreEqual(1, fakeAudio.GetSpectrumSnapshotCalls);

            // Цикл: LevelOnly -> Off -> SpectrumAndLevel -> Oscilloscope -> LevelOnly.
            vm.CycleVisualizerModeCommand.Execute(null);
            Assert.AreEqual(VisualizerMode.Off, vm.VisualizerMode);
            Assert.AreEqual(Resources.VisualizerModeOffToolTip, vm.VisualizerModeToolTip);

            // В режиме Off снимок не запрашивается у аудиосервиса даже при IsPlaying == true.
            AudioSpectrumSnapshot offSnapshot = vm.CaptureVisualizerSnapshot();
            Assert.IsFalse(offSnapshot.HasSignal);
            Assert.AreEqual(1, fakeAudio.GetSpectrumSnapshotCalls);

            vm.CycleVisualizerModeCommand.Execute(null);
            Assert.AreEqual(VisualizerMode.SpectrumAndLevel, vm.VisualizerMode);
            Assert.AreEqual(Resources.VisualizerModeSpectrumToolTip, vm.VisualizerModeToolTip);

            vm.CycleVisualizerModeCommand.Execute(null);
            Assert.AreEqual(VisualizerMode.Oscilloscope, vm.VisualizerMode);
            Assert.AreEqual(Resources.VisualizerModeOscilloscopeToolTip, vm.VisualizerModeToolTip);

            vm.CycleVisualizerModeCommand.Execute(null);
            Assert.AreEqual(VisualizerMode.LevelOnly, vm.VisualizerMode);

            vm.Shutdown();
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.AreEqual(VisualizerMode.LevelOnly, sessionStorage.SavedCalls[0].State.VisualizerMode);

            // Раннее ручное переключение режима до завершения async-загрузки не перезаписывается.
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
                vm2.VisualizerMode = VisualizerMode.Off;

                gate.SetResult(new SessionStateLoadResult(true, new SessionState
                {
                    VisualizerMode = VisualizerMode.LevelOnly
                }));

                await initTask;
                Assert.AreEqual(VisualizerMode.Off, vm2.VisualizerMode);
            }
        }

        [TestMethod]
        public void SpectrumVisualizerControl_SmoothDecay_ReachesZeroAndStopsEnergyAfterPlaybackStops()
        {
            RunOnStaThread(() =>
            {
                var control = new SpectrumVisualizerControl
                {
                    Width = 320,
                    Height = 36,
                    Mode = VisualizerMode.SpectrumAndLevel
                };

                float[] highBands = Enumerable.Repeat(0.95f, AudioSpectrumSnapshot.DefaultBandCount).ToArray();
                var loud = new AudioSpectrumSnapshot(highBands, 0.95f, 0.85f, true);

                // Несколько кадров активного воспроизведения поднимают столбцы и пики.
                for (int i = 0; i < 4; i++)
                    Assert.IsTrue(control.UpdateFrame(loud, isPlaying: true));

                float initialBar = control.CurrentBandLevels[5];
                float initialPeak = control.CurrentPeakLevels[5];
                Assert.IsTrue(initialBar > 0.85f, $"Ожидался высокий уровень столбца, получено {initialBar:F3}.");
                Assert.IsTrue(initialPeak >= initialBar);

                // После паузы первый кадр плавно уменьшает столбец, но пик задерживается выше столбца.
                bool stillActive = control.UpdateFrame(AudioSpectrumSnapshot.Empty, isPlaying: false);
                Assert.IsTrue(stillActive);
                Assert.IsTrue(control.CurrentBandLevels[5] < initialBar, "Столбец должен начать плавно затухать.");
                Assert.IsTrue(control.CurrentPeakLevels[5] > control.CurrentBandLevels[5],
                    "Пиковый индикатор должен удерживаться выше затухающего столбца.");

                // За ~30 кадров все столбцы и пики должны полностью дойти до нуля (таймер останавливается).
                bool activeAfterDecay = true;
                for (int frame = 0; frame < 35; frame++)
                {
                    activeAfterDecay = control.UpdateFrame(AudioSpectrumSnapshot.Empty, isPlaying: false);
                    if (!activeAfterDecay)
                        break;
                }

                Assert.IsFalse(activeAfterDecay, "После серии кадров без сигнала энергия должна обнулиться.");
                Assert.IsFalse(control.HasActiveEnergy);
                Assert.AreEqual(0f, control.CurrentBandLevels[5], 0.0001f);
                Assert.AreEqual(0f, control.CurrentPeakLevels[5], 0.0001f);
                Assert.AreEqual(0f, control.CurrentLeftLevel, 0.0001f);
                Assert.AreEqual(0f, control.CurrentRightLevel, 0.0001f);
            });
        }

        [TestMethod]
        public void MainWindow_VisualizerPlacementWindowShadeAndClickCycle_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                var sessionStorage = new FakeSessionStateService
                {
                    StoredState = new SessionState
                    {
                        VisualizerMode = VisualizerMode.SpectrumAndLevel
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

                    var visualizerBorder = (Border)window.FindName("VisualizerBorder");
                    var visualizerControl = (SpectrumVisualizerControl)window.FindName("SpectrumVisualizer");
                    var progressSlider = (Slider)window.FindName("SbProgress");
                    var btnCompact = (Button)window.FindName("BtnToggleCompactMode");

                    Assert.IsNotNull(visualizerBorder);
                    Assert.IsNotNull(visualizerControl);
                    Assert.IsNotNull(progressSlider);
                    Assert.IsNotNull(btnCompact);

                    // Визуализатор виден и расположен строго над ползунком перемотки SbProgress.
                    Assert.AreEqual(Visibility.Visible, visualizerBorder.Visibility);
                    Point visTopLeft = visualizerBorder.TranslatePoint(new Point(0, 0), window);
                    Point progressTopLeft = progressSlider.TranslatePoint(new Point(0, 0), window);
                    Assert.IsTrue(visTopLeft.Y < progressTopLeft.Y,
                        $"Визуализатор (Y={visTopLeft.Y:F1}) должен находиться выше SbProgress (Y={progressTopLeft.Y:F1}).");

                    // В компактном режиме (Window Shade) активен мини-визуализатор ShadeSpectrumVisualizer.
                    var shadeVisualizerBorder = (Border)window.FindName("ShadeVisualizerBorder");
                    var shadeVisualizerControl = (SpectrumVisualizerControl)window.FindName("ShadeSpectrumVisualizer");
                    Assert.IsNotNull(shadeVisualizerBorder);
                    Assert.IsNotNull(shadeVisualizerControl);

                    btnCompact.Command.Execute(null);
                    FlushDispatcher();
                    window.UpdateLayout();

                    Assert.IsTrue(vm.IsCompactMode);
                    Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
                    Assert.AreEqual(Visibility.Visible, shadeVisualizerBorder.Visibility);
                    Assert.IsTrue(shadeVisualizerControl.IsVisible);
                    Assert.IsTrue(shadeVisualizerControl.ActualHeight >= 16.0);

                    // Клик по области визуализатора переключает режимы по кругу: SpectrumAndLevel -> Oscilloscope -> LevelOnly -> Off -> SpectrumAndLevel.
                    Assert.AreEqual(VisualizerMode.SpectrumAndLevel, vm.VisualizerMode);
                    Assert.AreEqual(VisualizerMode.SpectrumAndLevel, shadeVisualizerControl.Mode);

                    RaiseLeftClick(shadeVisualizerBorder);
                    FlushDispatcher();
                    Assert.AreEqual(VisualizerMode.Oscilloscope, vm.VisualizerMode);
                    Assert.AreEqual(VisualizerMode.Oscilloscope, visualizerControl.Mode);
                    Assert.AreEqual(VisualizerMode.Oscilloscope, shadeVisualizerControl.Mode);

                    RaiseLeftClick(shadeVisualizerBorder);
                    FlushDispatcher();
                    Assert.AreEqual(VisualizerMode.LevelOnly, vm.VisualizerMode);
                    Assert.AreEqual(VisualizerMode.LevelOnly, visualizerControl.Mode);
                    Assert.AreEqual(VisualizerMode.LevelOnly, shadeVisualizerControl.Mode);

                    RaiseLeftClick(shadeVisualizerBorder);
                    FlushDispatcher();
                    Assert.AreEqual(VisualizerMode.Off, vm.VisualizerMode);
                    Assert.AreEqual(VisualizerMode.Off, visualizerControl.Mode);
                    Assert.AreEqual(VisualizerMode.Off, shadeVisualizerControl.Mode);

                    RaiseLeftClick(shadeVisualizerBorder);
                    FlushDispatcher();
                    Assert.AreEqual(VisualizerMode.SpectrumAndLevel, vm.VisualizerMode);
                    Assert.AreEqual(VisualizerMode.SpectrumAndLevel, visualizerControl.Mode);
                    Assert.AreEqual(VisualizerMode.SpectrumAndLevel, shadeVisualizerControl.Mode);
                }
                finally
                {
                    window.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        private static AudioSpectrumSnapshot CaptureSineSnapshot(float frequencyHz, double volume, double balance)
        {
            var source = new StereoSineSampleProvider(frequencyHz, amplitude: 0.75f, sampleRate: 44100);
            var eq = new EqualizerSampleProvider(source)
            {
                Volume = volume,
                Balance = balance,
                IsEnabled = false
            };
            var analyzer = new AudioAnalyzerSampleProvider(eq);

            // Прогоняем достаточно сэмплов, чтобы заполнить окно FFT 1024 полностью (2048 стерео-сэмплов = 1024 фрейма).
            float[] buffer = new float[4096];
            analyzer.Read(buffer, 0, buffer.Length);

            return analyzer.CaptureSnapshot();
        }

        private static int IndexOfMax(System.Collections.Generic.IReadOnlyList<float> values)
        {
            int bestIndex = 0;
            float bestValue = float.MinValue;
            for (int i = 0; i < values.Count; i++)
            {
                if (values[i] > bestValue)
                {
                    bestValue = values[i];
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private static void RaiseLeftClick(UIElement target)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
                Source = target
            };
            target.RaiseEvent(args);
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

        private sealed class StereoSineSampleProvider : ISampleProvider
        {
            private readonly float _frequencyHz;
            private readonly float _amplitude;
            private long _frameIndex;

            public WaveFormat WaveFormat { get; }

            public StereoSineSampleProvider(float frequencyHz, float amplitude, int sampleRate)
            {
                _frequencyHz = frequencyHz;
                _amplitude = amplitude;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                double phaseStep = 2.0 * Math.PI * _frequencyHz / WaveFormat.SampleRate;
                int frames = count / 2;
                for (int i = 0; i < frames; i++)
                {
                    float sample = (float)(Math.Sin(_frameIndex * phaseStep) * _amplitude);
                    int idx = offset + (i * 2);
                    buffer[idx] = sample;
                    buffer[idx + 1] = sample;
                    _frameIndex++;
                }

                return frames * 2;
            }
        }
    }
}
