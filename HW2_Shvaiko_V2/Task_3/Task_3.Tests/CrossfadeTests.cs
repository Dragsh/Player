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
using NAudio.Wave;
using Task_3.Models;
using Task_3.Services;
using Task_3.Tests.Fakes;
using Task_3.ViewModels;
using Task_3.Views;

namespace Task_3.Tests
{
    [TestClass]
    public class CrossfadeTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampCrossfadeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void DualDeckMixer_EqualPowerCurvesResamplingAndAutoDispose_MixDifferentFormatsSmoothly()
        {
            // 1. Проверяем равномощностную кривую sin/cos на точном 1000 Гц стереосигнале (100 мс = 100 фреймов).
            var envOut = new DeckEnvelopeSampleProvider(new ConstantSignalProvider(1.0f, 1000, 2));
            var envIn = new DeckEnvelopeSampleProvider(new ConstantSignalProvider(1.0f, 1000, 2));
            envOut.StartEqualPowerFadeOut(100, stopStreamOnZero: true);
            envIn.StartEqualPowerFadeIn(100);

            float[] outBuf = new float[200];
            float[] inBuf = new float[200];
            int outRead = envOut.Read(outBuf, 0, outBuf.Length);
            int inRead = envIn.Read(inBuf, 0, inBuf.Length);
            Assert.AreEqual(200, outRead);
            Assert.AreEqual(200, inRead);

            // В середине (фрейм 50 -> индекс 98): cos(pi/4) ≈ sin(pi/4) ≈ 0.7071, сумма квадратов ≈ 1.0.
            float midOut = outBuf[98];
            float midIn = inBuf[98];
            Assert.AreEqual(0.7071f, midOut, 0.02f);
            Assert.AreEqual(0.7071f, midIn, 0.02f);
            Assert.AreEqual(1.0f, (midOut * midOut) + (midIn * midIn), 0.02f);

            Assert.IsTrue(envOut.HasCompletedFadeOut);
            Assert.AreEqual(0, envOut.Read(outBuf, 0, outBuf.Length), "После завершения fade-out поток должен возвращать 0.");
            Assert.AreEqual(1.0f, envIn.CurrentGain, 0.001f);

            // 2. Смешивание разных форматов через DualDeckMixerSampleProvider:
            // Deck A = 22050 Hz Mono (амплитуда 0.4), Deck B = 48000 Hz Stereo (амплитуда 0.2) -> микшер 44100 Hz Stereo.
            var disposedResources = new List<string>();
            var mixer = new DualDeckMixerSampleProvider(
                AudioFormatNormalizer.DefaultMixerSampleRate,
                disposeDeckAsync: d => d.Dispose());

            ISampleProvider deckASource = AudioFormatNormalizer.NormalizeToStereoFloat(
                new ConstantSignalProvider(0.4f, sampleRate: 22050, channels: 1),
                AudioFormatNormalizer.DefaultMixerSampleRate);
            var deckA = new CrossfadeDeck(
                deckASource,
                ownedResource: new TrackingDisposable(() => disposedResources.Add("DeckA")),
                fullPath: "A.wav");

            ISampleProvider deckBSource = AudioFormatNormalizer.NormalizeToStereoFloat(
                new ConstantSignalProvider(0.2f, sampleRate: 48000, channels: 2),
                AudioFormatNormalizer.DefaultMixerSampleRate);
            var deckB = new CrossfadeDeck(
                deckBSource,
                ownedResource: new TrackingDisposable(() => disposedResources.Add("DeckB")),
                fullPath: "B.wav");

            Assert.AreEqual(44100, deckA.Envelope.WaveFormat.SampleRate);
            Assert.AreEqual(2, deckA.Envelope.WaveFormat.Channels);
            Assert.AreEqual(44100, deckB.Envelope.WaveFormat.SampleRate);
            Assert.AreEqual(2, deckB.Envelope.WaveFormat.Channels);

            mixer.SetActiveDeck(deckA);
            Assert.IsFalse(mixer.HasActiveCrossfade);

            // Прогреваем ресемплер Deck A и запускаем кроссфейд 100 мс (4410 стереофреймов = 8820 сэмплов).
            float[] chunk = new float[2048];
            mixer.Read(chunk, 0, chunk.Length);

            mixer.CrossfadeToDeck(deckB, durationMs: 100);
            Assert.IsTrue(mixer.HasActiveCrossfade);
            Assert.AreSame(deckB, mixer.ActiveDeck);

            // Читаем середину кроссфейда — сумма вкладов обоих треков должна быть заметно выше каждого по отдельности на старте/середине.
            float[] midMix = new float[4410]; // ~50 мс
            int midRead = mixer.Read(midMix, 0, midMix.Length);
            Assert.AreEqual(midMix.Length, midRead);
            float midSample = midMix[midMix.Length - 2];
            Assert.IsTrue(midSample > 0.30f && midSample < 0.55f,
                $"В середине кроссфейда ожидается сумма вкладов DeckA (~0.28) + DeckB (~0.14), получено {midSample}.");

            // Дочитываем оставшуюся половину кроссфейда + один дополнительный буфер для автоснятия Deck A из MixingSampleProvider.
            for (int i = 0; i < 4; i++)
                mixer.Read(chunk, 0, chunk.Length);

            Assert.IsFalse(mixer.HasActiveCrossfade, "После окончания fade-out уходящая дека должна автоматически отключаться.");
            CollectionAssert.AreEqual(new[] { "DeckA" }, disposedResources);
            Assert.IsTrue(deckA.IsDisposed);
            Assert.IsFalse(deckB.IsDisposed);

            // После завершения кроссфейда звучит чистый Deck B (~0.2).
            mixer.Read(chunk, 0, chunk.Length);
            Assert.AreEqual(0.2f, chunk[chunk.Length - 2], 0.03f);

            // 3. Проверка немедленной отмены кроссфейда (CancelOutgoingDeck) при перемотке/стопе.
            ISampleProvider deckCSource = AudioFormatNormalizer.NormalizeToStereoFloat(
                new ConstantSignalProvider(0.3f, sampleRate: 44100, channels: 2),
                AudioFormatNormalizer.DefaultMixerSampleRate);
            var deckC = new CrossfadeDeck(
                deckCSource,
                ownedResource: new TrackingDisposable(() => disposedResources.Add("DeckC")),
                fullPath: "C.wav");

            mixer.CrossfadeToDeck(deckC, durationMs: 500);
            Assert.IsTrue(mixer.HasActiveCrossfade);
            mixer.CancelOutgoingDeck();
            Assert.IsFalse(mixer.HasActiveCrossfade);
            Assert.IsTrue(deckB.IsDisposed);
            Assert.AreEqual(1.0f, deckC.Envelope.CurrentGain, 0.001f);

            mixer.ClearAllDecks();
            Assert.IsTrue(deckC.IsDisposed);
            CollectionAssert.AreEqual(new[] { "DeckA", "DeckB", "DeckC" }, disposedResources);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsCrossfadeDuration_ClampsInvalidAndReadsLegacyXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            var state = new SessionState { CrossfadeDurationSeconds = CrossfadePresets.LongSeconds };
            await service.SaveAsync(state, sessionPath);

            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(6, loaded.State.CrossfadeDurationSeconds);

            // Границы нормализации: отрицательное -> 0, >12 -> 12.
            Assert.AreEqual(0, new SessionState { CrossfadeDurationSeconds = -5 }.Normalize().CrossfadeDurationSeconds);
            Assert.AreEqual(CrossfadePresets.MaxDurationSeconds, new SessionState { CrossfadeDurationSeconds = 99 }.Normalize().CrossfadeDurationSeconds);

            // Старый XML без <CrossfadeDurationSeconds> безопасно читается как 0 (Выкл).
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><SessionState><Volume>55</Volume><FadeDurationMs>250</FadeDurationMs></SessionState>");

            SessionStateLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual(0, legacy.State.CrossfadeDurationSeconds);
        }

        [TestMethod]
        public void NAudioPlayerService_CrossfadesRealDifferentFormatWavs_ProtectsDeckOnError_AndUnlocksFiles()
        {
            string wavA = Path.Combine(_tempDir, "deckA_22k_mono.wav");
            string wavB = Path.Combine(_tempDir, "deckB_48k_stereo.wav");
            CreateSineWavFile(wavA, sampleRate: 22050, channels: 1, durationSeconds: 3.0, frequencyHz: 440.0);
            CreateSineWavFile(wavB, sampleRate: 48000, channels: 2, durationSeconds: 3.0, frequencyHz: 880.0);

            RunOnStaThread(() =>
            {
                using (var player = new NAudioPlayerService(Dispatcher.CurrentDispatcher))
                {
                    Assert.IsTrue(player.SupportsCrossfade);
                    player.Volume = 35;
                    player.FadeDurationMs = 0;

                    player.Load(wavA);
                    Assert.IsTrue(player.HasMedia);
                    Assert.IsTrue(player.Duration.TotalSeconds >= 2.9);

                    player.Play();
                    Thread.Sleep(120);

                    // Битый / несуществующий файл для кроссфейда возвращает false и НЕ разрушает текущую деку A.
                    bool missingResult = player.TryCrossfadeTo(Path.Combine(_tempDir, "missing.wav"), 800, out string err);
                    Assert.IsFalse(missingResult);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(err));
                    Assert.IsTrue(player.HasMedia);
                    Assert.IsFalse(player.IsCrossfading);

                    // Кроссфейд с 22.05 кГц моно WAV на 48 кГц стерео WAV через единый WaveOutEvent и MixingSampleProvider.
                    int openedCount = 0;
                    player.MediaOpened += (s, e) => openedCount++;

                    bool crossfaded = player.TryCrossfadeTo(wavB, 800, out string okErr);
                    Assert.IsTrue(crossfaded, $"Кроссфейд должен запуститься без ошибки: {okErr}");
                    Assert.IsNull(okErr);
                    Assert.AreEqual(1, openedCount);
                    Assert.IsTrue(player.HasMedia);
                    Assert.IsTrue(player.IsCrossfading, "Во время наложения двух потоков должна быть активна уходящая дека.");

                    Thread.Sleep(180);
                    AudioSpectrumSnapshot snapshot = player.GetSpectrumSnapshot();
                    Assert.IsTrue(snapshot.HasSignal, "Анализатор после микшера должен видеть живой аудиосигнал во время кроссфейда.");

                    // Unload синхронно освобождает ОБЕ деки — оба WAV-файла должны быть полностью разблокированы.
                    player.Unload();
                    Assert.IsFalse(player.HasMedia);
                    Assert.IsFalse(player.IsCrossfading);

                    using (var fsA = new FileStream(wavA, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    using (var fsB = new FileStream(wavB, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        Assert.IsTrue(fsA.Length > 0);
                        Assert.IsTrue(fsB.Length > 0);
                    }
                }
            });
        }

        [TestMethod]
        public async Task MainViewModel_AutoCrossfade_TriggersBeforeEnd_SkipsBroken_RespectsRepeatSleepTimerAndSeek()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("Track 1", "Artist A", "01:00", path: @"C:\Music\t1.mp3");
            TrackItem t2Broken = TestData.CreateTrack("Track 2 Broken", "Artist B", "01:00", path: @"C:\Music\broken.mp3");
            TrackItem t3 = TestData.CreateTrack("Track 3", "Artist C", "01:00", path: @"C:\Music\t3.mp3");
            playList.AddTracks(new[] { t1, t2Broken, t3 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromSeconds(60),
                FailCrossfadeWithMessage = p => p.EndsWith("broken.mp3", StringComparison.OrdinalIgnoreCase) ? "Corrupt file" : null
            };
            var errorLog = new FakeErrorLogService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState { CrossfadeDurationSeconds = 4 }
            };

            var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage,
                errorLog);

            Assert.IsTrue(vm.IsCrossfadeSupported);
            Assert.AreEqual(0, vm.CrossfadeDurationSeconds);
            Assert.IsTrue(vm.IsCrossfadeOff);

            await vm.InitializeAsync();
            Assert.AreEqual(4, vm.CrossfadeDurationSeconds);
            Assert.IsTrue(vm.IsCrossfade4);
            StringAssert.Contains(vm.CrossfadeMenuHeader, "4 с");

            vm.PlayCommand.Execute(null);
            Assert.AreSame(t1, session.CurrentTrack);

            // За 10 секунд до конца кроссфейд ещё не срабатывает.
            audio.RaisePositionChanged(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60));
            Assert.AreSame(t1, session.CurrentTrack);
            Assert.AreEqual(0, audio.CrossfadeCalls.Count);

            // За 3.5 секунды до конца (<= 4 с): t2Broken пропускается тихо с записью в лог, выполняется кроссфейд на t3!
            audio.RaisePositionChanged(TimeSpan.FromSeconds(56.5), TimeSpan.FromSeconds(60));
            Assert.AreSame(t3, session.CurrentTrack);
            Assert.AreEqual(2, audio.CrossfadeCalls.Count);
            Assert.AreEqual(t2Broken.Path, audio.CrossfadeCalls[0].Path);
            Assert.AreEqual(t3.Path, audio.CrossfadeCalls[1].Path);
            Assert.IsTrue(audio.CrossfadeCalls[1].DurationMs >= 3400 && audio.CrossfadeCalls[1].DurationMs <= 3600);
            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "Crossfade"));

            // На последнем треке (t3) при RepeatMode=Off кроссфейд НЕ срабатывает — трек доигрывает до естественного конца.
            audio.RaisePositionChanged(TimeSpan.FromSeconds(58), TimeSpan.FromSeconds(60));
            Assert.AreSame(t3, session.CurrentTrack);
            Assert.AreEqual(2, audio.CrossfadeCalls.Count);

            // Включаем RepeatMode=One + SleepTimer AfterCurrentTrack -> таймер сна подавляет кроссфейд!
            vm.RepeatMode = RepeatMode.One;
            vm.StartSleepTimerAfterTrackCommand.Execute(null);
            audio.RaisePositionChanged(TimeSpan.FromSeconds(58.5), TimeSpan.FromSeconds(60));
            Assert.AreEqual(2, audio.CrossfadeCalls.Count);

            // Отменяем таймер сна и перематываем назад, затем подходим к концу -> Repeat One кроссфейдится сам в себя!
            vm.CancelSleepTimerCommand.Execute(null);
            vm.SeekTo(20);
            audio.RaisePositionChanged(TimeSpan.FromSeconds(57), TimeSpan.FromSeconds(60));
            Assert.AreSame(t3, session.CurrentTrack);
            Assert.AreEqual(3, audio.CrossfadeCalls.Count);
            Assert.AreEqual(t3.Path, audio.CrossfadeCalls[2].Path);

            // Изменяем пресет через команду и проверяем сохранение на Shutdown.
            vm.SetCrossfadeDurationCommand.Execute("8");
            Assert.AreEqual(8, vm.CrossfadeDurationSeconds);
            Assert.IsTrue(vm.IsCrossfade8);

            vm.Shutdown();
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.AreEqual(8, sessionStorage.SavedCalls[0].State.CrossfadeDurationSeconds);

            // Раннее ручное изменение CrossfadeDurationSeconds до завершения InitializeAsync не перезаписывается.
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
                vm2.CrossfadeDurationSeconds = 6;
                gate.SetResult(new SessionStateLoadResult(true, new SessionState { CrossfadeDurationSeconds = 2 }));
                await initTask;
                Assert.AreEqual(6, vm2.CrossfadeDurationSeconds);
            }
        }

        [TestMethod]
        public void MainWindow_CrossfadeMenu_UpdatesPresetsAndDynamicHeaderInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                var audio = new FakeAudioPlayerService { SupportsCrossfade = true };
                var sessionStorage = new FakeSessionStateService();
                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    audio,
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    sessionStorage);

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

                    var btnTrayOptions = (Button)window.FindName("BtnTrayOptions");
                    Assert.IsNotNull(btnTrayOptions?.ContextMenu);
                    btnTrayOptions.ContextMenu.DataContext = vm;

                    var menuCrossfade = btnTrayOptions.ContextMenu.Items
                        .OfType<MenuItem>()
                        .First(m => m.Name == "MenuCrossfade");
                    Assert.IsTrue(menuCrossfade.IsEnabled);
                    StringAssert.Contains(menuCrossfade.Header as string, "Выкл");

                    var menuOff = menuCrossfade.Items.OfType<MenuItem>().First(m => m.Name == "MenuCrossfadeOff");
                    var menu6 = menuCrossfade.Items.OfType<MenuItem>().First(m => m.Name == "MenuCrossfade6");
                    var menu12 = menuCrossfade.Items.OfType<MenuItem>().First(m => m.Name == "MenuCrossfade12");

                    Assert.IsTrue(menuOff.IsChecked);
                    Assert.IsFalse(menu6.IsChecked);

                    menu6.Command.Execute(menu6.CommandParameter);
                    FlushDispatcher();

                    Assert.AreEqual(6, vm.CrossfadeDurationSeconds);
                    Assert.IsTrue(menu6.IsChecked);
                    Assert.IsFalse(menuOff.IsChecked);
                    StringAssert.Contains(menuCrossfade.Header as string, "6 с");

                    menu12.Command.Execute(menu12.CommandParameter);
                    FlushDispatcher();
                    Assert.AreEqual(12, vm.CrossfadeDurationSeconds);
                    Assert.IsTrue(menu12.IsChecked);
                    StringAssert.Contains(menuCrossfade.Header as string, "12 с");
                }
                finally
                {
                    window.Close();
                    FlushDispatcher();
                }

                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                Assert.AreEqual(12, sessionStorage.SavedCalls[0].State.CrossfadeDurationSeconds);
            });
        }

        private static void CreateSineWavFile(
            string path,
            int sampleRate,
            int channels,
            double durationSeconds,
            double frequencyHz)
        {
            var format = new WaveFormat(sampleRate, 16, channels);
            int totalFrames = (int)(sampleRate * durationSeconds);
            using (var writer = new WaveFileWriter(path, format))
            {
                float[] frameBuf = new float[channels];
                for (int i = 0; i < totalFrames; i++)
                {
                    float sample = (float)(0.4 * Math.Sin(2.0 * Math.PI * frequencyHz * i / sampleRate));
                    for (int ch = 0; ch < channels; ch++)
                        frameBuf[ch] = sample;
                    writer.WriteSamples(frameBuf, 0, channels);
                }
            }
        }

        private sealed class ConstantSignalProvider : ISampleProvider
        {
            private readonly float _value;
            public WaveFormat WaveFormat { get; }

            public ConstantSignalProvider(float value, int sampleRate, int channels)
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

        private sealed class TrackingDisposable : IDisposable
        {
            private readonly Action _onDispose;
            private bool _disposed;

            public TrackingDisposable(Action onDispose)
            {
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                _onDispose?.Invoke();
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
