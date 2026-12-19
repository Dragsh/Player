using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    public class EqualizerTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampEqTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void EqualizerSampleProvider_BoostAndCut_ChangeRmsAmplitudeAtBandFrequencies()
        {
            // Проверяем низкую (60 Гц), среднюю (910 Гц) и высокую (14 кГц) полосы на синусоидах.
            AssertBandRespondsToBoostAndCut(bandIndex: 0, frequencyHz: 60f);
            AssertBandRespondsToBoostAndCut(bandIndex: 2, frequencyHz: 910f);
            AssertBandRespondsToBoostAndCut(bandIndex: 4, frequencyHz: 14000f);
        }

        [TestMethod]
        public void EqualizerSampleProvider_BypassMode_LeavesSamplesBitIdentical()
        {
            var sourceA = new SineWaveSampleProvider(910f, amplitude: 0.35f, sampleRate: 44100, channels: 2);
            var sourceB = new SineWaveSampleProvider(910f, amplitude: 0.35f, sampleRate: 44100, channels: 2);

            var eq = new EqualizerSampleProvider(sourceA)
            {
                Volume = 100,
                Balance = 0,
                IsEnabled = false
            };
            eq.SetBandGains(new double[] { 12, 12, 12, 12, 12 });

            float[] actual = new float[4096];
            float[] expected = new float[4096];
            int readActual = eq.Read(actual, 0, actual.Length);
            int readExpected = sourceB.Read(expected, 0, expected.Length);

            Assert.AreEqual(readExpected, readActual);
            for (int i = 0; i < readActual; i++)
                Assert.AreEqual(expected[i], actual[i], 0.0f, $"Сэмпл {i} изменился в режиме Bypass.");
        }

        [TestMethod]
        public void EqualizerSampleProvider_SoftLimiter_PreventsClippingUnderExtremeBoost()
        {
            var source = new SineWaveSampleProvider(60f, amplitude: 0.85f, sampleRate: 44100, channels: 2);
            var eq = new EqualizerSampleProvider(source)
            {
                Volume = 100,
                Balance = 0,
                IsEnabled = true
            };
            eq.SetBandGains(new double[] { 12, 12, 0, 0, 0 });

            float[] buffer = new float[8192];
            int read = eq.Read(buffer, 0, buffer.Length);
            Assert.AreEqual(buffer.Length, read);

            float peak = 0f;
            for (int i = 0; i < read; i++)
            {
                Assert.IsFalse(float.IsNaN(buffer[i]) || float.IsInfinity(buffer[i]));
                float abs = Math.Abs(buffer[i]);
                Assert.IsTrue(abs <= 1.0f, $"Ожидалось ограничение пиков <= 1.0, получено {abs}.");
                if (abs > peak)
                    peak = abs;
            }

            Assert.IsTrue(peak > 0.92f, "При сильном усилении мягкий лимитер должен плавно задействоваться выше порога 0.90.");
        }

        [TestMethod]
        public void EqualizerSampleProvider_VolumeAndBalance_ScaleStereoChannelsAccurately()
        {
            var source = new ConstantSampleProvider(0.5f, sampleRate: 44100, channels: 2);
            var eq = new EqualizerSampleProvider(source)
            {
                Volume = 50,
                Balance = -100, // Полностью влево: правый канал = 0
                IsEnabled = true
            };

            float[] leftOnly = new float[16];
            eq.Read(leftOnly, 0, leftOnly.Length);
            Assert.AreEqual(0.25f, leftOnly[0], 0.0001f);
            Assert.AreEqual(0.0f, leftOnly[1], 0.0001f);

            eq.Balance = 100; // Полностью вправо: левый канал = 0
            float[] rightOnly = new float[16];
            eq.Read(rightOnly, 0, rightOnly.Length);
            Assert.AreEqual(0.0f, rightOnly[0], 0.0001f);
            Assert.AreEqual(0.25f, rightOnly[1], 0.0001f);
        }

        [TestMethod]
        public void EqualizerSampleProvider_LiveGainJump_RampsSmoothlyWithoutAbruptDiscontinuity()
        {
            var source = new SineWaveSampleProvider(230f, amplitude: 0.15f, sampleRate: 44100, channels: 2);
            var eq = new EqualizerSampleProvider(source)
            {
                Volume = 100,
                Balance = 0,
                IsEnabled = true
            };

            float[] before = new float[2048];
            eq.Read(before, 0, before.Length);
            float lastLeftBefore = before[before.Length - 2];

            // Резкий скачок Gain на 12 dB в реальном времени должен сглаживаться по подблокам без резкого щелчка.
            eq.SetBandGain(1, 12.0);

            float[] transition = new float[4096];
            eq.Read(transition, 0, transition.Length);

            float maxChannelStep = Math.Abs(transition[0] - lastLeftBefore);
            for (int i = 2; i < transition.Length; i += 2)
            {
                float step = Math.Abs(transition[i] - transition[i - 2]);
                if (step > maxChannelStep)
                    maxChannelStep = step;
            }

            Assert.IsTrue(maxChannelStep < 0.15f,
                $"Обнаружен резкий скачок между соседними сэмплами при изменении Gain: {maxChannelStep:F4}.");

            // После завершения плавного перехода усиление достигает целевого уровня.
            float[] steady = new float[8192];
            eq.Read(steady, 0, steady.Length);
            double steadyRms = Math.Sqrt(steady.Sum(s => (double)s * s) / steady.Length);
            double inputRms = 0.15 / Math.Sqrt(2.0);
            Assert.IsTrue(steadyRms > inputRms * 2.5,
                $"Ожидалось достижение целевого усиления после сглаживания (steadyRms={steadyRms:F4}).");
        }

        [TestMethod]
        public async Task XmlEqualizerSettingsService_SaveLoadClampAndCorruptionHandling()
        {
            string settingsPath = Path.Combine(_tempDir, "equalizerSettings.xml");
            var service = new XmlEqualizerSettingsService(settingsPath);

            // Отсутствующий файл -> NotFound с дефолтными настройками.
            EqualizerSettingsLoadResult missing = await service.LoadAsync(settingsPath);
            Assert.IsFalse(missing.FileExists);
            Assert.IsTrue(missing.Settings.IsEnabled);
            Assert.AreEqual(EqualizerPresets.FlatPresetName, missing.Settings.PresetName);
            CollectionAssert.AreEqual(new double[] { 0, 0, 0, 0, 0 }, missing.Settings.BandGains);

            // Сохранение с выходом за границы ±12 dB -> нормализация и атомарная запись без .tmp.
            var custom = new EqualizerSettings
            {
                IsEnabled = false,
                PresetName = "Custom",
                BandGains = new List<double> { 25, -20, 4, 2, -3 }
            };
            await service.SaveAsync(custom, settingsPath);
            Assert.AreEqual(0, Directory.GetFiles(_tempDir, "*.tmp").Length);

            EqualizerSettingsLoadResult loaded = await service.LoadAsync(settingsPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.IsFalse(loaded.Settings.IsEnabled);
            Assert.AreEqual(EqualizerPresets.CustomPresetName, loaded.Settings.PresetName);
            CollectionAssert.AreEqual(new double[] { 12, -12, 4, 2, -3 }, loaded.Settings.BandGains);

            // Пустой, битый, чужой XML и DTD/XXE -> InvalidDataException.
            string emptyFile = Path.Combine(_tempDir, "empty.xml");
            File.WriteAllText(emptyFile, string.Empty);
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(emptyFile));

            string corruptedFile = Path.Combine(_tempDir, "corrupted.xml");
            File.WriteAllText(corruptedFile, "<EqualizerSettings><IsEnabled>true");
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(corruptedFile));

            string wrongRootFile = Path.Combine(_tempDir, "wrong_root.xml");
            File.WriteAllText(wrongRootFile, "<?xml version=\"1.0\"?><OtherRoot/>");
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(wrongRootFile));

            string dtdFile = Path.Combine(_tempDir, "xxe.xml");
            File.WriteAllText(dtdFile, "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe \"test\">]><EqualizerSettings/>");
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(dtdFile));
        }

        [TestMethod]
        public void NAudioPlayerService_HandlesInvalidPathsRealMp3EqualizerUpdatesAndDispose()
        {
            using (var player = new NAudioPlayerService())
            {
                string lastError = null;
                int openedCount = 0;
                player.MediaFailed += (s, e) => lastError = e.Message;
                player.MediaOpened += (s, e) => openedCount++;

                player.Volume = 150;
                Assert.AreEqual(100, player.Volume, 0.001);
                player.Balance = -150;
                Assert.AreEqual(-100, player.Balance, 0.001);
                player.SetEqualizerBandGain(0, 20);
                Assert.AreEqual(12, player.EqualizerBandGains[0], 0.001);

                player.Load("nonexistent_track.mp3");
                Assert.IsFalse(player.HasMedia);
                Assert.IsNotNull(lastError);

                lastError = null;
                player.Load("bad|path?.mp3");
                Assert.IsFalse(player.HasMedia);
                Assert.IsNotNull(lastError);

                // Если в проекте есть эталонный MP3-файл, проверяем реальную загрузку, seek и обновление EQ.
                string sampleMp3 = FindBundledSampleMp3();
                if (sampleMp3 != null)
                {
                    lastError = null;
                    player.Load(sampleMp3);
                    Assert.IsNull(lastError);
                    Assert.IsTrue(player.HasMedia);
                    Assert.AreEqual(1, openedCount);
                    Assert.IsTrue(player.Duration > TimeSpan.Zero);

                    player.Position = TimeSpan.FromSeconds(1);
                    Assert.IsTrue(player.Position >= TimeSpan.FromMilliseconds(500));

                    player.EqualizerEnabled = false;
                    Assert.IsFalse(player.EqualizerEnabled);
                    player.SetEqualizerBandGains(new double[] { 8, 5, 0, 0, 0 });
                    CollectionAssert.AreEqual(new double[] { 8, 5, 0, 0, 0 }, player.EqualizerBandGains.ToArray());

                    player.Unload();
                    Assert.IsFalse(player.HasMedia);
                }

                player.Dispose();
                player.Dispose();
                player.Play();
                player.Pause();
                player.Stop();
                player.Unload();
                Assert.IsFalse(player.HasMedia);
            }
        }

        [TestMethod]
        public void EqualizerViewModel_PresetsCustomModeBypassAndReset_SynchronizeWithAudioPlayer()
        {
            var audio = new FakeAudioPlayerService();
            var eq = new EqualizerViewModel(audio);

            Assert.IsFalse(eq.IsExpanded);
            Assert.IsTrue(eq.IsEnabled);
            Assert.AreEqual(EqualizerPresets.FlatPresetName, eq.SelectedPresetName);
            Assert.AreEqual(9, eq.PresetNames.Count);
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.PresetNames[0]);
            Assert.AreEqual(5, eq.Bands.Count);

            // Выбор встроенного пресета Bass Boost -> все 5 полос и аудиосервис обновляются, Custom остаётся в списке.
            eq.SelectedPresetName = "Bass Boost";
            Assert.AreEqual("Bass Boost", eq.SelectedPresetName);
            CollectionAssert.Contains(eq.PresetNames, EqualizerPresets.CustomPresetName);
            CollectionAssert.AreEqual(new double[] { 8, 5, 0, 0, 0 }, audio.EqualizerBandGains.ToArray());
            Assert.AreEqual("+8 dB", eq.Bands[0].FormattedGain);

            // Дробное ручное изменение полосы -> аккуратное форматирование (0.1 dB) и автопереход в Custom.
            eq.Bands[2].GainDb = 3.5;
            Assert.AreEqual(3.5, eq.Bands[2].GainDb, 0.001);
            Assert.AreEqual("+3.5 dB", eq.Bands[2].FormattedGain);
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.SelectedPresetName);
            Assert.AreEqual(3.5, audio.EqualizerBandGains[2], 0.001);

            // Переключение на Rock и обратно на Custom -> Custom остаётся в списке и восстанавливает ручные положения ползунков.
            eq.SelectedPresetName = "Rock";
            Assert.AreEqual("Rock", eq.SelectedPresetName);
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.PresetNames[0]);
            CollectionAssert.AreEqual(new double[] { 5, 3, -1, 3, 5 }, audio.EqualizerBandGains.ToArray());

            eq.SelectedPresetName = EqualizerPresets.CustomPresetName;
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.SelectedPresetName);
            CollectionAssert.AreEqual(new double[] { 8, 5, 3.5, 0, 0 }, audio.EqualizerBandGains.ToArray());

            // Сброс одной полосы в 0 dB -> ручная правка, пресет остаётся Custom.
            eq.Bands[2].ResetBandCommand.Execute(null);
            Assert.AreEqual(0, eq.Bands[2].GainDb, 0.001);
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.SelectedPresetName);

            // Bypass (Вкл/Выкл) не теряет позиции полос.
            eq.IsEnabled = false;
            Assert.IsFalse(audio.EqualizerEnabled);
            Assert.AreEqual(8, eq.Bands[0].GainDb, 0.001);

            // Полный сброс -> 0 dB и Flat, при этом Custom остаётся в списке пресетов.
            eq.ResetCommand.Execute(null);
            Assert.AreEqual(EqualizerPresets.FlatPresetName, eq.SelectedPresetName);
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.PresetNames[0]);
            CollectionAssert.AreEqual(new double[] { 0, 0, 0, 0, 0 }, audio.EqualizerBandGains.ToArray());

            // Выбор Custom после сброса/готового пресета без предварительных ручных правок сохраняет текущие ползунки.
            eq.SelectedPresetName = "Pop";
            eq.SelectedPresetName = EqualizerPresets.CustomPresetName;
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.SelectedPresetName);
            CollectionAssert.AreEqual(new double[] { -1, 3, 5, 3, -1 }, audio.EqualizerBandGains.ToArray());

            // Переключение раскрытия панели.
            eq.ToggleExpandedCommand.Execute(null);
            Assert.IsTrue(eq.IsExpanded);
            Assert.AreEqual("▲", eq.ExpandToggleGlyph);
            eq.ToggleExpandedCommand.Execute(null);
            Assert.IsFalse(eq.IsExpanded);
            Assert.AreEqual("▼", eq.ExpandToggleGlyph);
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAndShutdown_PersistEqualizerAndHandleCorruptedSettings()
        {
            var playList = new PlayList();
            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService();
            var eqStorage = new FakeEqualizerSettingsService
            {
                StoredSettings = new EqualizerSettings
                {
                    IsEnabled = false,
                    PresetName = "Rock",
                    BandGains = new List<double> { 5, 3, -1, 3, 5 }
                }
            };

            var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                eqStorage);

            await vm.InitializeAsync();

            Assert.IsFalse(vm.Equalizer.IsExpanded, "При запуске панель всегда должна стартовать свёрнутой.");
            Assert.IsFalse(vm.Equalizer.IsEnabled);
            Assert.AreEqual("Rock", vm.Equalizer.SelectedPresetName);
            CollectionAssert.AreEqual(new double[] { 5, 3, -1, 3, 5 }, audio.EqualizerBandGains.ToArray());
            Assert.IsFalse(audio.EqualizerEnabled);

            vm.Equalizer.IsEnabled = true;
            vm.Equalizer.SelectedPresetName = "Vocal";
            vm.Shutdown();

            Assert.AreEqual(1, eqStorage.SavedCalls.Count);
            Assert.IsTrue(eqStorage.SavedCalls[0].Settings.IsEnabled);
            Assert.AreEqual("Vocal", eqStorage.SavedCalls[0].Settings.PresetName);
            CollectionAssert.AreEqual(new double[] { -2, 1, 5, 4, 1 }, eqStorage.SavedCalls[0].Settings.BandGains);

            // Повреждённый файл настроек при старте не должен ронять InitializeAsync или сбрасывать в ошибку.
            var failingStorage = new FakeEqualizerSettingsService
            {
                LoadException = new InvalidDataException("Broken EQ XML")
            };
            var dialog = new FakeDialogService();
            using (var vm2 = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                dialog,
                failingStorage))
            {
                await vm2.InitializeAsync();
                Assert.AreEqual(EqualizerPresets.FlatPresetName, vm2.Equalizer.SelectedPresetName);
                Assert.IsTrue(vm2.Equalizer.IsEnabled);
                Assert.AreEqual(0, dialog.WarningMessages.Count);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_DoesNotOverwriteEarlyUserEqualizerEdits()
        {
            var loadGate = new TaskCompletionSource<EqualizerSettingsLoadResult>();
            var eqStorage = new FakeEqualizerSettingsService
            {
                OnLoadAsync = (path, ct) => loadGate.Task
            };
            var audio = new FakeAudioPlayerService();

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                eqStorage))
            {
                Task initTask = vm.InitializeAsync();
                vm.Equalizer.SelectedPresetName = "Pop";

                loadGate.SetResult(new EqualizerSettingsLoadResult(true, new EqualizerSettings
                {
                    IsEnabled = true,
                    PresetName = "Rock",
                    BandGains = new List<double> { 5, 3, -1, 3, 5 }
                }));

                await initTask;

                Assert.AreEqual("Pop", vm.Equalizer.SelectedPresetName);
                CollectionAssert.AreEqual(new double[] { -1, 3, 5, 3, -1 }, audio.EqualizerBandGains.ToArray());
            }
        }

        [TestMethod]
        public void MainWindow_EqualizerPlacementCollapsePresetsDoubleClickAndReset_WorkInWpfUi()
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        var app = new App
                        {
                            ShutdownMode = ShutdownMode.OnExplicitShutdown
                        };
                        app.InitializeComponent();
                    }

                    var playList = new PlayList();
                    var session = new PlaybackSession(playList);
                    var audio = new FakeAudioPlayerService();
                    var vm = new MainViewModel(
                        session,
                        new FakeTrackMetadataService(),
                        new FakePlaylistStorageService(),
                        audio,
                        new FakeDialogService(),
                        new FakeEqualizerSettingsService());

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

                        var playbackBar = (FrameworkElement)window.FindName("PlaybackControlsBar");
                        var eqPanel = (FrameworkElement)window.FindName("EqualizerPanel");
                        var playlistGroup = (FrameworkElement)window.FindName("PlaylistGroupBox");
                        var toggleButton = (Button)window.FindName("BtnToggleEqualizer");
                        var eqBody = (FrameworkElement)window.FindName("EqualizerBody");
                        var presetCombo = (ComboBox)window.FindName("CmbEqualizerPreset");
                        var bandsControl = (ItemsControl)window.FindName("EqualizerBandsControl");
                        var resetButton = (Button)window.FindName("BtnResetEqualizer");

                        Assert.IsNotNull(playbackBar);
                        Assert.IsNotNull(eqPanel);
                        Assert.IsNotNull(playlistGroup);

                        // Проверяем расположение строго между панелью кнопок и GroupBox "Плейлист".
                        Assert.AreEqual(1, Grid.GetRow(eqPanel));
                        Assert.AreEqual(2, Grid.GetRow(playlistGroup));

                        Point playbackBottom = playbackBar.TranslatePoint(new Point(0, playbackBar.ActualHeight), window);
                        Point eqTop = eqPanel.TranslatePoint(new Point(0, 0), window);
                        Point eqBottom = eqPanel.TranslatePoint(new Point(0, eqPanel.ActualHeight), window);
                        Point playlistTop = playlistGroup.TranslatePoint(new Point(0, 0), window);

                        Assert.IsTrue(eqTop.Y >= playbackBottom.Y - 1.0, "Эквалайзер должен располагаться ниже панели кнопок воспроизведения.");
                        Assert.IsTrue(playlistTop.Y >= eqBottom.Y - 1.0, "Эквалайзер должен располагаться выше GroupBox 'Плейлист'.");

                        // По умолчанию свёрнут.
                        Assert.AreEqual(Visibility.Collapsed, eqBody.Visibility);
                        double heightBeforeExpand = window.ActualHeight;

                        // Раскрываем кнопкой — высота окна не меняется, появляются 5 вертикальных ползунков.
                        toggleButton.Command.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.AreEqual(Visibility.Visible, eqBody.Visibility);
                        Assert.AreEqual(heightBeforeExpand, window.ActualHeight, 0.5);

                        List<Slider> sliders = FindVisualDescendants<Slider>(bandsControl);
                        Assert.AreEqual(5, sliders.Count);
                        Assert.IsTrue(sliders.All(s => s.Orientation == Orientation.Vertical));
                        Assert.IsTrue(sliders.All(s => !s.IsSnapToTickEnabled));
                        Assert.IsTrue(sliders.All(s => Math.Abs(s.SmallChange - 0.5) < 0.001));
                        Assert.IsTrue(sliders.All(s => Math.Abs(s.LargeChange - 1.0) < 0.001));
                        Assert.IsTrue(sliders.All(s => s.IsMoveToPointEnabled));

                        // Пункт Custom всегда присутствует первым в ComboBox.
                        Assert.AreEqual(EqualizerPresets.CustomPresetName, presetCombo.Items[0]);

                        // Выбираем пресет Bass Boost в ComboBox — Custom не исчезает.
                        presetCombo.SelectedItem = "Bass Boost";
                        FlushDispatcher();
                        Assert.AreEqual(EqualizerPresets.CustomPresetName, presetCombo.Items[0]);
                        Assert.AreEqual(8.0, sliders[0].Value, 0.001);
                        Assert.AreEqual(5.0, sliders[1].Value, 0.001);
                        CollectionAssert.AreEqual(new double[] { 8, 5, 0, 0, 0 }, audio.EqualizerBandGains.ToArray());

                        // Плавное дробное перемещение ползунка -> пресет автоматически переключается на Custom.
                        sliders[2].Value = 2.5;
                        FlushDispatcher();
                        Assert.AreEqual(2.5, vm.Equalizer.Bands[2].GainDb, 0.001);
                        Assert.AreEqual("+2.5 dB", vm.Equalizer.Bands[2].FormattedGain);
                        Assert.AreEqual(EqualizerPresets.CustomPresetName, presetCombo.SelectedItem);

                        // Переключаемся на Rock, затем обратно на Custom -> восстанавливаются ручные положения.
                        presetCombo.SelectedItem = "Rock";
                        FlushDispatcher();
                        Assert.AreEqual(EqualizerPresets.CustomPresetName, presetCombo.Items[0]);
                        Assert.AreEqual(-1.0, sliders[2].Value, 0.001);

                        presetCombo.SelectedItem = EqualizerPresets.CustomPresetName;
                        FlushDispatcher();
                        Assert.AreEqual(2.5, sliders[2].Value, 0.001);

                        // Двойной клик по первому слайдеру -> сбрасывает 1-ю полосу в 0 dB, пресет остаётся Custom.
                        sliders[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                        {
                            RoutedEvent = Control.MouseDoubleClickEvent
                        });
                        FlushDispatcher();
                        Assert.AreEqual(0.0, sliders[0].Value, 0.001);
                        Assert.AreEqual(EqualizerPresets.CustomPresetName, vm.Equalizer.SelectedPresetName);

                        // Кнопка "Сброс (0 dB)" -> все ползунки в 0 dB, пресет Flat.
                        resetButton.Command.Execute(null);
                        FlushDispatcher();
                        Assert.IsTrue(sliders.All(s => Math.Abs(s.Value) < 0.001));
                        Assert.AreEqual(EqualizerPresets.FlatPresetName, vm.Equalizer.SelectedPresetName);

                        // Сворачиваем обратно — плавная анимация завершается в Collapsed, высота окна прежняя.
                        toggleButton.Command.Execute(null);
                        WaitUntil(() => eqBody.Visibility == Visibility.Collapsed, TimeSpan.FromSeconds(1));
                        Assert.AreEqual(Visibility.Collapsed, eqBody.Visibility);
                        Assert.AreEqual(heightBeforeExpand, window.ActualHeight, 0.5);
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

        private static void AssertBandRespondsToBoostAndCut(int bandIndex, float frequencyHz)
        {
            double flatRms = MeasureSteadyStateRms(frequencyHz, bandIndex, gainDb: 0.0);
            double boostRms = MeasureSteadyStateRms(frequencyHz, bandIndex, gainDb: 12.0);
            double cutRms = MeasureSteadyStateRms(frequencyHz, bandIndex, gainDb: -12.0);

            Assert.IsTrue(boostRms > flatRms * 2.2,
                $"Полоса {bandIndex} ({frequencyHz} Гц): ожидался заметный подъём RMS при +12 dB (flat={flatRms:F4}, boost={boostRms:F4}).");
            Assert.IsTrue(cutRms < flatRms * 0.45,
                $"Полоса {bandIndex} ({frequencyHz} Гц): ожидалось заметное ослабление RMS при -12 dB (flat={flatRms:F4}, cut={cutRms:F4}).");
        }

        private static double MeasureSteadyStateRms(float frequencyHz, int bandIndex, double gainDb)
        {
            var source = new SineWaveSampleProvider(frequencyHz, amplitude: 0.1f, sampleRate: 44100, channels: 2);
            var eq = new EqualizerSampleProvider(source)
            {
                Volume = 100,
                Balance = 0,
                IsEnabled = true
            };
            eq.SetBandGain(bandIndex, gainDb);

            // Пропускаем переходный процесс фильтра (~0.25 с) и измеряем установившийся RMS.
            float[] warmup = new float[22050];
            eq.Read(warmup, 0, warmup.Length);

            float[] measure = new float[16384];
            int read = eq.Read(measure, 0, measure.Length);

            double sumSquares = 0;
            for (int i = 0; i < read; i++)
                sumSquares += measure[i] * measure[i];

            return Math.Sqrt(sumSquares / read);
        }

        private static string FindBundledSampleMp3()
        {
            string baseDir = AppContext.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "TestData", "02 Joga.mp3"),
                Path.Combine(baseDir, "02 Joga.mp3"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\TestData\02 Joga.mp3"))
            };

            return candidates.FirstOrDefault(File.Exists);
        }

        private static List<T> FindVisualDescendants<T>(DependencyObject root) where T : DependencyObject
        {
            var result = new List<T>();
            if (root == null)
                return result;

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T typed)
                    result.Add(typed);

                result.AddRange(FindVisualDescendants<T>(child));
            }

            return result;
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

        private static void WaitUntil(Func<bool> predicate, TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (!predicate() && DateTime.UtcNow < deadline)
            {
                FlushDispatcher();
                Thread.Sleep(15);
            }
        }

        private static async Task AssertThrowsAsync<TException>(Func<Task> action) where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException)
            {
                return;
            }

            Assert.Fail($"Ожидалось исключение типа {typeof(TException).Name}, но оно не было выброшено.");
        }

        private sealed class SineWaveSampleProvider : ISampleProvider
        {
            private readonly float _frequencyHz;
            private readonly float _amplitude;
            private readonly int _channels;
            private long _frameIndex;

            public WaveFormat WaveFormat { get; }

            public SineWaveSampleProvider(float frequencyHz, float amplitude, int sampleRate, int channels)
            {
                _frequencyHz = frequencyHz;
                _amplitude = amplitude;
                _channels = channels;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                double phaseStep = 2.0 * Math.PI * _frequencyHz / WaveFormat.SampleRate;
                int frames = count / _channels;
                int index = offset;
                for (int f = 0; f < frames; f++)
                {
                    float sample = _amplitude * (float)Math.Sin(phaseStep * _frameIndex++);
                    for (int ch = 0; ch < _channels; ch++)
                        buffer[index++] = sample;
                }

                return frames * _channels;
            }
        }

        private sealed class ConstantSampleProvider : ISampleProvider
        {
            private readonly float _value;

            public WaveFormat WaveFormat { get; }

            public ConstantSampleProvider(float value, int sampleRate, int channels)
            {
                _value = value;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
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
