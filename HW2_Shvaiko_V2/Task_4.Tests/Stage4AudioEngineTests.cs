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
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class Stage4AudioEngineTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampStage4Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void CrossfadePresets_ClampsLegacyValuesTo10Seconds()
        {
            Assert.AreEqual(10, CrossfadePresets.MaxPresetSeconds);
            Assert.AreEqual(10, CrossfadePresets.MaxDurationSeconds);
            CollectionAssert.AreEqual(
                new[] { 0, 2, 4, 6, 8, 10 },
                CrossfadePresets.StandardDurationsSeconds.ToArray());

            Assert.AreEqual(0, CrossfadePresets.NormalizeDurationSeconds(-4));
            Assert.AreEqual(10, CrossfadePresets.NormalizeDurationSeconds(12));
            Assert.AreEqual(10, CrossfadePresets.NormalizeDurationSeconds(99));
            Assert.AreEqual(5, CrossfadePresets.NormalizeDurationSeconds(5));
        }

        [TestMethod]
        public void AudioOutputFactory_NegotiatesExclusiveCandidateAndWrapsBitDepths()
        {
            var candidates = new[]
            {
                (48000, 32),
                (48000, 24),
                (48000, 16),
                (44100, 24),
                (44100, 16)
            };

            bool ok = AudioOutputFactory.TrySelectBestExclusiveCandidate(
                candidates,
                (rate, bits) => rate == 44100 && bits == 24,
                out int selectedRate,
                out int selectedBits);
            Assert.IsTrue(ok);
            Assert.AreEqual(44100, selectedRate);
            Assert.AreEqual(24, selectedBits);

            bool none = AudioOutputFactory.TrySelectBestExclusiveCandidate(
                candidates,
                (rate, bits) => false,
                out _,
                out _);
            Assert.IsFalse(none);

            var floatSrc = new FiniteConstantProvider(0.25f, 48000, 2, totalFrames: 64);
            Assert.AreEqual(16, AudioOutputFactory.WrapSampleProviderForBitDepth(floatSrc, 16).WaveFormat.BitsPerSample);
            Assert.AreEqual(24, AudioOutputFactory.WrapSampleProviderForBitDepth(floatSrc, 24).WaveFormat.BitsPerSample);
            Assert.AreEqual(32, AudioOutputFactory.WrapSampleProviderForBitDepth(floatSrc, 32).WaveFormat.BitsPerSample);

            var info = new AudioOutputBackendInfo(
                AudioOutputApi.WasapiExclusive,
                AudioOutputApi.WasapiShared,
                "dev-1",
                "dev-1",
                "USB DAC",
                48000,
                32,
                isFallback: true,
                fallbackReason: "Busy");
            StringAssert.Contains(info.BuildShortSummary(), "WASAPI Shared");
            StringAssert.Contains(info.BuildShortSummary(), "USB DAC");
            StringAssert.Contains(info.BuildShortSummary(), "48");
        }

        [TestMethod]
        public void ReplayGainInfo_ComputesTrackAlbumFallbackPeakLimitAndOpusR128()
        {
            // +6 dB ≈ 1.99526x, но peak=0.8 ограничивает максимум до 1.0/0.8 = 1.25x.
            var info = new ReplayGainInfo(trackGainDb: 6.0, trackPeak: 0.8, albumGainDb: null, albumPeak: null);
            Assert.AreEqual(1.0f, info.ComputeLinearGain(ReplayGainMode.Off), 0.0001f);
            Assert.AreEqual(1.25f, info.ComputeLinearGain(ReplayGainMode.Track, preventClipping: true), 0.001f);
            Assert.AreEqual((float)Math.Pow(10.0, 6.0 / 20.0), info.ComputeLinearGain(ReplayGainMode.Track, preventClipping: false), 0.001f);
            // Album при отсутствии album-тега откатывается на track.
            Assert.AreEqual(1.25f, info.ComputeLinearGain(ReplayGainMode.Album, preventClipping: true), 0.001f);

            var albumInfo = new ReplayGainInfo(trackGainDb: -3.0, trackPeak: 0.9, albumGainDb: -6.0, albumPeak: 0.95);
            Assert.AreEqual((float)Math.Pow(10.0, -6.0 / 20.0), albumInfo.ComputeLinearGain(ReplayGainMode.Album), 0.001f);
            Assert.AreEqual((float)Math.Pow(10.0, -3.0 / 20.0), albumInfo.ComputeLinearGain(ReplayGainMode.Track), 0.001f);

            Assert.IsTrue(ReplayGainInfo.TryParseGainDb("-6.42 dB", out double g1));
            Assert.AreEqual(-6.42, g1, 0.001);
            Assert.IsTrue(ReplayGainInfo.TryParseGainDb("+1,5 dB", out double g2));
            Assert.AreEqual(1.5, g2, 0.001);
            Assert.IsFalse(ReplayGainInfo.TryParseGainDb("invalid", out _));

            Assert.IsTrue(ReplayGainInfo.TryParsePeak("0.988123", out double peak));
            Assert.AreEqual(0.988123, peak, 0.00001);
            Assert.IsFalse(ReplayGainInfo.TryParsePeak("-0.5", out _));

            // Opus R128 Q7.8: -1280 => -5.0 dB относительно -23 LUFS => 0.0 dB в шкале ReplayGain (-18 LUFS).
            Assert.IsTrue(ReplayGainInfo.TryParseR128GainToReplayGainDb("-1280", out double r128Zero));
            Assert.AreEqual(0.0, r128Zero, 0.001);

            Assert.IsTrue(ReplayGainInfo.TryParseR128GainToReplayGainDb("-256", out double r128Plus));
            Assert.AreEqual(4.0, r128Plus, 0.001);
        }

        [TestMethod]
        public void ReplayGainSampleProvider_And_EqualizerPreamp_ScaleSignalAccurately()
        {
            var src = new FiniteConstantProvider(0.25f, 44100, 2, totalFrames: 256);
            var rg = new ReplayGainSampleProvider(src, 2.0f);
            float[] buf = new float[64];
            int read = rg.Read(buf, 0, buf.Length);
            Assert.AreEqual(64, read);
            Assert.AreEqual(0.5f, buf[0], 0.0001f);

            // Прозрачный байпас при 1.0f.
            rg.LinearGain = 1.0f;
            rg.Read(buf, 0, buf.Length);
            Assert.AreEqual(0.25f, buf[0], 0.0001f);

            // EqualizerSampleProvider.PreampDb действует до BiQuad и мягкого лимитера.
            var eqSrc = new FiniteConstantProvider(0.2f, 44100, 2, totalFrames: 512);
            var eq = new EqualizerSampleProvider(eqSrc) { Volume = 100, PreampDb = 6.0 };
            Assert.AreEqual(6.0, eq.PreampDb, 0.01);
            float[] eqBuf = new float[64];
            eq.Read(eqBuf, 0, eqBuf.Length);
            float expected = 0.2f * (float)Math.Pow(10.0, 6.0 / 20.0);
            Assert.AreEqual(expected, eqBuf[0], 0.002f);

            // Ограничение диапазона Preamp [-12, +12].
            eq.PreampDb = 50;
            Assert.AreEqual(12.0, eq.PreampDb, 0.001);
            eq.PreampDb = -50;
            Assert.AreEqual(-12.0, eq.PreampDb, 0.001);
        }

        [TestMethod]
        public void DualDeckMixer_GaplessTransition_SplicesAtExactSampleBoundaryWithoutSilence()
        {
            var disposed = new List<string>();
            string transitionedFrom = null;
            string transitionedTo = null;

            var mixer = new DualDeckMixerSampleProvider(
                44100,
                disposeDeckAsync: d => d.Dispose(),
                onGaplessTransition: (oldDeck, newDeck) =>
                {
                    transitionedFrom = oldDeck.FullPath;
                    transitionedTo = newDeck.FullPath;
                });

            // Deck A: ровно 10 стереофреймов (20 сэмплов) со значением 0.3.
            var deckA = new CrossfadeDeck(
                new FiniteConstantProvider(0.3f, 44100, 2, totalFrames: 10),
                ownedResource: new TrackingDisposable(() => disposed.Add("A")),
                fullPath: "A.flac",
                replayGain: ReplayGainInfo.Empty,
                initialReplayGainLinear: 1.0f);

            // Deck B: 40 стереофреймов со значением 0.7 (с ReplayGain 0.5 => 0.35).
            var deckB = new CrossfadeDeck(
                new FiniteConstantProvider(0.7f, 44100, 2, totalFrames: 40),
                ownedResource: new TrackingDisposable(() => disposed.Add("B")),
                fullPath: "B.flac",
                replayGain: new ReplayGainInfo(-6.0),
                initialReplayGainLinear: 0.5f);

            mixer.SetActiveDeck(deckA);
            mixer.SetPreloadedNextDeck(deckB);
            Assert.IsTrue(mixer.HasPreloadedNextDeck);

            // Запрашиваем 50 сэмплов (25 фреймов): первые 20 сэмплов должны прийти из A (0.3),
            // следующие 30 сэмплов — мгновенно из B (0.7 * 0.5 = 0.35) без единого нулевого сэмпла!
            float[] buffer = new float[50];
            int read = mixer.Read(buffer, 0, buffer.Length);
            Assert.AreEqual(50, read);

            for (int i = 0; i < 20; i++)
                Assert.AreEqual(0.3f, buffer[i], 0.0001f, $"Индекс {i} должен принадлежать Deck A.");
            for (int i = 20; i < 50; i++)
                Assert.AreEqual(0.35f, buffer[i], 0.0001f, $"Индекс {i} должен бесшовно принадлежать Deck B с учётом ReplayGain.");

            Assert.AreEqual("A.flac", transitionedFrom);
            Assert.AreEqual("B.flac", transitionedTo);
            Assert.AreSame(deckB, mixer.ActiveDeck);
            Assert.IsFalse(mixer.HasPreloadedNextDeck);
            CollectionAssert.AreEqual(new[] { "A" }, disposed);

            // Проверка отмены предзагрузки.
            var deckC = new CrossfadeDeck(
                new FiniteConstantProvider(0.2f, 44100, 2, totalFrames: 20),
                ownedResource: new TrackingDisposable(() => disposed.Add("C")),
                fullPath: "C.flac");
            mixer.SetPreloadedNextDeck(deckC);
            Assert.IsTrue(mixer.HasPreloadedNextDeck);
            mixer.CancelPreloadedNextDeck();
            Assert.IsFalse(mixer.HasPreloadedNextDeck);
            Assert.IsTrue(deckC.IsDisposed);

            mixer.ClearAllDecks();
        }

        [TestMethod]
        public async Task XmlPersistence_RoundTripsStage4SessionAndTrackReplayGain_WithLegacyCompatibility()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var sessionService = new XmlSessionStateService(sessionPath);

            var state = new SessionState
            {
                AudioOutputApi = AudioOutputApi.WasapiExclusive,
                AudioOutputDeviceId = "{0.0.0.00000000}.{test-id}",
                GaplessPlaybackEnabled = false,
                CrossfadeDurationSeconds = 12, // legacy > 10 -> clamp to 10
                ReplayGainMode = ReplayGainMode.Album,
                PreampDb = -3.5
            };
            await sessionService.SaveAsync(state, sessionPath);

            SessionStateLoadResult loaded = await sessionService.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(AudioOutputApi.WasapiExclusive, loaded.State.AudioOutputApi);
            Assert.AreEqual("{0.0.0.00000000}.{test-id}", loaded.State.AudioOutputDeviceId);
            Assert.IsFalse(loaded.State.GaplessPlaybackEnabled);
            Assert.AreEqual(10, loaded.State.CrossfadeDurationSeconds);
            Assert.AreEqual(ReplayGainMode.Album, loaded.State.ReplayGainMode);
            Assert.AreEqual(-3.5, loaded.State.PreampDb, 0.01);

            // Legacy XML без новых полей.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(legacyPath, "<?xml version=\"1.0\"?><SessionState><Volume>70</Volume></SessionState>");
            SessionStateLoadResult legacy = await sessionService.LoadAsync(legacyPath);
            Assert.AreEqual(AudioOutputApi.WaveOut, legacy.State.AudioOutputApi);
            Assert.AreEqual(string.Empty, legacy.State.AudioOutputDeviceId);
            Assert.IsTrue(legacy.State.GaplessPlaybackEnabled);
            Assert.AreEqual(ReplayGainMode.Off, legacy.State.ReplayGainMode);
            Assert.AreEqual(0.0, legacy.State.PreampDb, 0.001);

            // Roundtrip ReplayGain-полей в TrackItem / playlistsState.xml.
            string tabsPath = Path.Combine(_tempDir, "playlistsState.xml");
            var storage = new XmlPlaylistStorageService(Path.Combine(_tempDir, "legacy_pl.xml"), defaultTabsPath: tabsPath);
            var track = TestData.CreateTrack("GainTrack", path: "https://example.com/stream.mp3");
            track.ApplyReplayGainInfo(new ReplayGainInfo(-5.25, 0.94, -4.1, 0.99));
            var snapshot = new PlaylistTabsSnapshot("tab1", new[] { new PlaylistTabState("tab1", "Main", new[] { track }) });
            await storage.SaveTabsAsync(snapshot, tabsPath);

            PlaylistTabsLoadResult tabsLoaded = await storage.LoadTabsAsync(tabsPath);
            Assert.IsTrue(tabsLoaded.FileExists);
            TrackItem restored = tabsLoaded.Tabs[0].Tracks[0];
            Assert.IsTrue(restored.HasReplayGainData);
            Assert.AreEqual(-5.25, restored.ReplayGainTrackGainDb.Value, 0.001);
            Assert.AreEqual(0.94, restored.ReplayGainTrackPeak.Value, 0.001);
            Assert.AreEqual(-4.1, restored.ReplayGainAlbumGainDb.Value, 0.001);
            Assert.AreEqual(0.99, restored.ReplayGainAlbumPeak.Value, 0.001);
        }

        [TestMethod]
        public void AudioSettingsViewModel_UpdatesOutputGaplessCrossfadeReplayGainAndPreamp()
        {
            var enumerator = new FakeAudioDeviceEnumerator();
            AudioOutputApi appliedApi = AudioOutputApi.WaveOut;
            string appliedDevice = "";
            bool gapless = true;
            int crossfadeSec = 0;
            ReplayGainMode rgMode = ReplayGainMode.Off;
            double preamp = 0;

            var backendInfo = new AudioOutputBackendInfo(
                AudioOutputApi.WasapiExclusive,
                AudioOutputApi.WasapiShared,
                "dev-2",
                "dev-2",
                "Headphones (USB)",
                48000,
                32,
                isFallback: true,
                fallbackReason: "Устройство занято — откат на Shared.");

            var vm = new AudioSettingsViewModel(
                enumerator,
                AudioOutputApi.WaveOut,
                string.Empty,
                true,
                0,
                ReplayGainMode.Off,
                0.0,
                (api, dev) => { appliedApi = api; appliedDevice = dev; },
                g => gapless = g,
                cf => crossfadeSec = cf,
                m => rgMode = m,
                p => preamp = p,
                () => backendInfo);

            Assert.AreEqual(3, vm.OutputDevices.Count);
            Assert.IsTrue(vm.HasFallbackNotice);

            vm.SelectedApi = AudioOutputApi.WasapiExclusive;
            Assert.AreEqual(AudioOutputApi.WasapiExclusive, appliedApi);

            vm.SelectedDevice = vm.OutputDevices.First(d => d.Id == "dev-2");
            Assert.AreEqual("dev-2", appliedDevice);

            vm.GaplessPlaybackEnabled = false;
            Assert.IsFalse(gapless);

            vm.CrossfadeEnabled = true;
            Assert.AreEqual(4, crossfadeSec);
            vm.CrossfadeSeconds = 15; // clamp to 10
            Assert.AreEqual(10, vm.CrossfadeSeconds);
            Assert.AreEqual(10, crossfadeSec);
            vm.CrossfadeEnabled = false;
            Assert.AreEqual(0, crossfadeSec);

            vm.SelectedReplayGainMode = ReplayGainMode.Album;
            Assert.AreEqual(ReplayGainMode.Album, rgMode);

            vm.PreampDb = 4.5;
            Assert.AreEqual(4.5, preamp, 0.01);
            StringAssert.Contains(vm.PreampDisplayText, "+4");

            vm.ResetPreampCommand.Execute(null);
            Assert.AreEqual(0.0, vm.PreampDb, 0.001);
            Assert.AreEqual(0.0, preamp, 0.001);
        }

        [TestMethod]
        public async Task MainViewModel_GaplessPreloadInvalidationTransitionFallbackAndBackfill()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("First", path: @"C:\Music\1.mp3");
            TrackItem t2 = TestData.CreateTrack("Second", path: @"C:\Music\2.mp3");
            t2.ApplyReplayGainInfo(new ReplayGainInfo(-4.0, 0.9));
            TrackItem t3 = TestData.CreateTrack("Third", path: @"C:\Music\3.mp3");
            playList.AddTracks(new[] { t1, t2, t3 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromSeconds(60) };
            var metadata = new FakeTrackMetadataService
            {
                OnLoadReplayGainAsync = (path, ct) =>
                    Task.FromResult(path.EndsWith("1.mp3", StringComparison.OrdinalIgnoreCase)
                        ? new ReplayGainInfo(-3.0, 0.95)
                        : ReplayGainInfo.Empty)
            };
            var errorLog = new FakeErrorLogService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    AudioOutputApi = AudioOutputApi.WasapiShared,
                    AudioOutputDeviceId = "dev-1",
                    GaplessPlaybackEnabled = true,
                    ReplayGainMode = ReplayGainMode.Track,
                    PreampDb = -2.0
                }
            };

            using (var vm = new MainViewModel(
                session,
                metadata,
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage,
                errorLog,
                deviceEnumerator: new FakeAudioDeviceEnumerator()))
            {
                await vm.InitializeAsync();
                Assert.AreEqual(AudioOutputApi.WasapiShared, vm.AudioOutputApi);
                Assert.AreEqual("dev-1", vm.AudioOutputDeviceId);
                Assert.IsTrue(vm.GaplessPlaybackEnabled);
                Assert.AreEqual(ReplayGainMode.Track, vm.ReplayGainMode);
                Assert.AreEqual(-2.0, vm.PreampDb, 0.01);
                Assert.AreEqual(1, audio.ApplyOutputCalls.Count);

                vm.PlayCommand.Execute(null);
                await Task.Delay(50);

                // Фоновое дочитывание ReplayGain для t1, у которого тегов ещё не было.
                Assert.IsTrue(t1.HasReplayGainData);
                Assert.AreEqual(-3.0, t1.ReplayGainTrackGainDb.Value, 0.01);
                Assert.IsTrue(audio.CurrentTrackReplayGainUpdates.Count >= 1);

                // За 15 секунд до конца предзагрузка ещё не запускается.
                audio.RaisePositionChanged(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(60));
                Assert.AreEqual(0, audio.PreloadCalls.Count);

                // За 5 секунд до конца предзагружается t2 с его кэшированным ReplayGain.
                audio.RaisePositionChanged(TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(60));
                Assert.AreEqual(1, audio.PreloadCalls.Count);
                Assert.AreEqual(t2.Path, audio.PreloadCalls[0].Path);
                Assert.AreEqual(-4.0, audio.PreloadCalls[0].ReplayGain.TrackGainDb.Value, 0.01);

                // Изменение Shuffle / Seek сбрасывает предзагрузку.
                int clearsBefore = audio.ClearPreloadCalls;
                vm.IsShuffle = true;
                Assert.IsTrue(audio.ClearPreloadCalls > clearsBefore);
                vm.IsShuffle = false;

                // Повторная предзагрузка t2 и бесшовный переход.
                audio.RaisePositionChanged(TimeSpan.FromSeconds(56), TimeSpan.FromSeconds(60));
                Assert.AreEqual(2, audio.PreloadCalls.Count);
                audio.RaiseGaplessTransitioned(t1.Path, t2.Path);
                Assert.AreSame(t2, session.CurrentTrack);

                // Откат аудиоустройства попадает в StatusText и лог ошибок.
                audio.RaiseOutputDeviceFallback(
                    new AudioOutputBackendInfo(AudioOutputApi.WasapiExclusive, AudioOutputApi.WasapiShared, "d", "d", "Speakers", 48000, 32, true, "Fallback notice"),
                    "Fallback notice");
                Assert.AreEqual("Fallback notice", vm.StatusText);
                Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "AudioOutput"));

                // Crossfade > 0 подавляет Gapless-предзагрузку.
                vm.CrossfadeDurationSeconds = 4;
                int preloadsBeforeCf = audio.PreloadCalls.Count;
                audio.RaisePositionChanged(TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(60));
                Assert.AreEqual(preloadsBeforeCf, audio.PreloadCalls.Count);

                vm.Shutdown();
                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                Assert.AreEqual(AudioOutputApi.WasapiShared, sessionStorage.SavedCalls[0].State.AudioOutputApi);
                Assert.AreEqual(-2.0, sessionStorage.SavedCalls[0].State.PreampDb, 0.01);
            }
        }

        [TestMethod]
        public void MainWindow_HeaderHasAudioSettingsGearButtonAndOpensWindow()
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
                    deviceEnumerator: new FakeAudioDeviceEnumerator());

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

                    var btnGear = window.FindName("BtnAudioSettings") as Button;
                    Assert.IsNotNull(btnGear, "Кнопка-шестерёнка настроек звука должна быть в шапке MainWindow.");

                    var settingsVm = vm.CreateAudioSettingsViewModel();
                    var settingsWindow = new AudioSettingsWindow(settingsVm)
                    {
                        ShowInTaskbar = false,
                        Left = -3000,
                        Top = -3000
                    };
                    try
                    {
                        settingsWindow.Show();
                        FlushDispatcher();
                        Assert.IsNotNull(settingsWindow.FindName("CmbOutputApi"));
                        Assert.IsNotNull(settingsWindow.FindName("CmbOutputDevice"));
                        Assert.IsNotNull(settingsWindow.FindName("ChkGapless"));
                        Assert.IsNotNull(settingsWindow.FindName("SldCrossfadeSeconds"));
                        Assert.IsNotNull(settingsWindow.FindName("CmbReplayGainMode"));
                        Assert.IsNotNull(settingsWindow.FindName("SldPreampDb"));
                    }
                    finally
                    {
                        settingsWindow.Close();
                        FlushDispatcher();
                    }
                }
                finally
                {
                    window.Close();
                    FlushDispatcher();
                }
            });
        }

        private sealed class FiniteConstantProvider : ISampleProvider
        {
            private readonly float _value;
            private readonly int _channels;
            private int _remainingFrames;

            public WaveFormat WaveFormat { get; }

            public FiniteConstantProvider(float value, int sampleRate, int channels, int totalFrames)
            {
                _value = value;
                _channels = channels;
                _remainingFrames = totalFrames;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                if (_remainingFrames <= 0 || count <= 0)
                    return 0;

                int requestedFrames = count / _channels;
                int framesToWrite = Math.Min(requestedFrames, _remainingFrames);
                int samplesToWrite = framesToWrite * _channels;

                for (int i = 0; i < samplesToWrite; i++)
                    buffer[offset + i] = _value;

                _remainingFrames -= framesToWrite;
                return samplesToWrite;
            }
        }

        private sealed class TrackingDisposable : IDisposable
        {
            private readonly Action _onDispose;
            private bool _disposed;

            public TrackingDisposable(Action onDispose) => _onDispose = onDispose;

            public void Dispose()
            {
                if (_disposed) return;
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
