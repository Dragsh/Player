using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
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
    public class LosslessArtworkAndDynamicAccentTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampStage1Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task MultiFormat_AiffOpusOggAndWav_ScanMetadataDecodeSeekAndCrossfade()
        {
            string aiffPath = Path.Combine(_tempDir, "StudioTone.aiff");
            string aifPath = Path.Combine(_tempDir, "ShortAlias.aif");
            string opusPath = Path.Combine(_tempDir, "ManagedCodec.opus");
            string oggOpusPath = Path.Combine(_tempDir, "OpusInOggContainer.ogg");
            string wavPath = Path.Combine(_tempDir, "Reference.wav");
            string ignoredPath = Path.Combine(_tempDir, "readme.txt");

            CreateTestAiffFile(aiffPath, sampleRate: 44100, durationSeconds: 1.5);
            File.Copy(aiffPath, aifPath, overwrite: true);
            CreateTestOggOpusFile(opusPath, durationSeconds: 1.6);
            File.Copy(opusPath, oggOpusPath, overwrite: true);
            CreateTestWavFile(wavPath, sampleRate: 44100, durationSeconds: 1.5);
            File.WriteAllText(ignoredPath, "ignore me");

            // 1. Проверяем определение кодека Ogg-потока (OpusHead vs \x01vorbis).
            Assert.AreEqual(
                AudioStreamReaderFactory.OggCodecKind.Opus,
                AudioStreamReaderFactory.DetectOggCodec(oggOpusPath));
            Assert.AreEqual(
                AudioStreamReaderFactory.OggCodecKind.Vorbis,
                AudioStreamReaderFactory.DetectOggCodec(new MemoryStream(CreateSyntheticVorbisHeaderPage())));

            // 2. Проверяем рекурсивное сканирование папки и Drag & Drop для всех расширений.
            var metadataService = new TagLibTrackMetadataService();
            TrackLoadResult scanResult = await metadataService.LoadFromFolderAsync(_tempDir);
            Assert.AreEqual(0, scanResult.Errors.Count, string.Join("; ", scanResult.Errors));
            Assert.AreEqual(5, scanResult.Tracks.Count);
            CollectionAssert.AreEquivalent(
                new[] { aiffPath, aifPath, opusPath, oggOpusPath, wavPath },
                scanResult.Tracks.Select(t => t.Path).ToArray());

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                metadataService,
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService()))
            {
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\song.ogg" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\song.opus" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\song.aiff" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\song.aif" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\song.flac" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\song.m4a" }));
                Assert.IsFalse(vm.CanAcceptDroppedPaths(new[] { @"Z:\Audio\cover.jpg" }));
            }

            // 3. Проверяем прямое чтение семплов из AIFF, Opus и Ogg(Opus) через AudioStreamReaderFactory.
            foreach (string path in new[] { aiffPath, aifPath, opusPath, oggOpusPath })
            {
                using (IAudioStreamReader reader = AudioStreamReaderFactory.Open(path))
                {
                    Assert.IsTrue(reader.TotalTime.TotalSeconds >= 1.2, $"Ожидалась длительность >= 1.2с для {Path.GetFileName(path)}, получено {reader.TotalTime.TotalSeconds:F2}с.");
                    float[] buffer = new float[4096];
                    int read = reader.Read(buffer, 0, buffer.Length);
                    Assert.IsTrue(read > 0, $"Ожидались декодированные семплы для {Path.GetFileName(path)}.");
                    Assert.IsTrue(buffer.Take(read).Any(s => Math.Abs(s) > 0.01f),
                        $"Ожидался ненулевой аудиосигнал для {Path.GetFileName(path)}.");

                    // Перемотка вперёд и возврат в начало.
                    reader.CurrentTime = TimeSpan.FromSeconds(0.6);
                    Assert.IsTrue(reader.CurrentTime.TotalSeconds >= 0.35,
                        $"После перемотки CurrentTime для {Path.GetFileName(path)} должен сместиться вперед.");

                    reader.CurrentTime = TimeSpan.Zero;
                    Assert.IsTrue(reader.CurrentTime.TotalSeconds <= 0.05);
                }
            }

            // 4. Проверяем загрузку, перемотку и Dual-Deck Crossfade (44.1 kHz WAV -> 48 kHz Opus -> 44.1 kHz AIFF) в NAudioPlayerService.
            using (var player = new NAudioPlayerService())
            {
                string lastError = null;
                player.MediaFailed += (_, e) => lastError = e.Message;

                player.Load(wavPath);
                Assert.IsNull(lastError, lastError);
                Assert.IsTrue(player.HasMedia);
                Assert.IsTrue(player.Duration.TotalSeconds >= 1.3);

                bool crossfadeToOpus = player.TryCrossfadeTo(opusPath, durationMs: 300, out string cfErr1);
                Assert.IsTrue(crossfadeToOpus, cfErr1);
                Assert.IsTrue(player.HasMedia);
                Assert.IsTrue(player.Duration.TotalSeconds >= 1.2);

                player.Position = TimeSpan.FromSeconds(0.5);
                Assert.IsTrue(player.Position.TotalSeconds >= 0.25);

                bool crossfadeToAiff = player.TryCrossfadeTo(aiffPath, durationMs: 300, out string cfErr2);
                Assert.IsTrue(crossfadeToAiff, cfErr2);
                Assert.IsTrue(player.HasMedia);
                Assert.IsTrue(player.Duration.TotalSeconds >= 1.3);

                // Повреждённый .ogg не роняет движок и сообщает через MediaFailed.
                string brokenOgg = Path.Combine(_tempDir, "Broken.ogg");
                File.WriteAllBytes(brokenOgg, Encoding.ASCII.GetBytes("not an ogg file"));
                player.Load(brokenOgg);
                Assert.IsFalse(player.HasMedia);
                Assert.IsFalse(string.IsNullOrWhiteSpace(lastError));
            }
        }

        [TestMethod]
        public async Task FolderCoverFallback_RespectsPriorityCaseInsensitivityAndCorruptedEmbeddedFallback()
        {
            var service = new TagLibTrackMetadataService();

            byte[] redJpg = CreateSolidImageBytes(Color.FromRgb(220, 40, 40), asJpeg: true);
            byte[] greenPng = CreateSolidImageBytes(Color.FromRgb(30, 190, 70), asJpeg: false);
            byte[] blueJpg = CreateSolidImageBytes(Color.FromRgb(30, 90, 230), asJpeg: true);

            // 1. Приоритет: cover > folder > front и .jpg > .jpeg > .png (на tagless WAV).
            string dirPriority = Path.Combine(_tempDir, "priority");
            Directory.CreateDirectory(dirPriority);
            string wavTrack = Path.Combine(dirPriority, "Track01.wav");
            CreateTestWavFile(wavTrack, 44100, 0.5);

            // Только front.png -> подхватывается.
            File.WriteAllBytes(Path.Combine(dirPriority, "FRONT.PNG"), greenPng);
            TrackDetails dFront = await service.LoadTrackDetailsAsync(wavTrack);
            Assert.IsTrue(dFront.HasCoverArt);
            CollectionAssert.AreEqual(greenPng, dFront.CoverArtBytes);
            Assert.AreEqual("image/png", dFront.CoverArtMimeType);

            // Добавляем folder.jpg -> побеждает front.png.
            File.WriteAllBytes(Path.Combine(dirPriority, "Folder.JPG"), blueJpg);
            TrackDetails dFolder = await service.LoadTrackDetailsAsync(wavTrack);
            Assert.IsTrue(dFolder.HasCoverArt);
            CollectionAssert.AreEqual(blueJpg, dFolder.CoverArtBytes);
            Assert.AreEqual("image/jpeg", dFolder.CoverArtMimeType);

            // Добавляем cover.jpg -> побеждает folder.jpg.
            File.WriteAllBytes(Path.Combine(dirPriority, "Cover.jpg"), redJpg);
            TrackDetails dCover = await service.LoadTrackDetailsAsync(wavTrack);
            Assert.IsTrue(dCover.HasCoverArt);
            CollectionAssert.AreEqual(redJpg, dCover.CoverArtBytes);

            // Повреждённый cover.jpg пропускается в пользу валидного folder.jpg.
            File.WriteAllBytes(Path.Combine(dirPriority, "Cover.jpg"), new byte[] { 1, 2, 3, 4, 5 });
            TrackDetails dFallbackSkipCorrupt = await service.LoadTrackDetailsAsync(wavTrack);
            Assert.IsTrue(dFallbackSkipCorrupt.HasCoverArt);
            CollectionAssert.AreEqual(blueJpg, dFallbackSkipCorrupt.CoverArtBytes);

            // 2. Валидная встроенная обложка в MP3 приоритетнее cover.jpg; повреждённая встроенная откатывается к cover.png.
            string sampleMp3 = FindBundledSampleMp3();
            if (sampleMp3 != null)
            {
                string dirMp3 = Path.Combine(_tempDir, "mp3_fallback");
                Directory.CreateDirectory(dirMp3);
                string mp3Path = Path.Combine(dirMp3, "Song.mp3");
                File.Copy(sampleMp3, mp3Path, overwrite: true);
                File.WriteAllBytes(Path.Combine(dirMp3, "cover.png"), greenPng);

                // Валидная встроенная обложка (redJpg) побеждает cover.png.
                using (TagLib.File f = TagLib.File.Create(mp3Path))
                {
                    f.Tag.Pictures = new TagLib.IPicture[]
                    {
                        new TagLib.Picture(new TagLib.ByteVector(redJpg))
                        {
                            Type = TagLib.PictureType.FrontCover,
                            MimeType = "image/jpeg"
                        }
                    };
                    f.Save();
                }

                TrackDetails dEmbedded = await service.LoadTrackDetailsAsync(mp3Path);
                Assert.IsTrue(dEmbedded.HasCoverArt);
                CollectionAssert.AreEqual(redJpg, dEmbedded.CoverArtBytes);

                // Повреждённая встроенная обложка откатывается к cover.png в папке трека.
                using (TagLib.File f = TagLib.File.Create(mp3Path))
                {
                    f.Tag.Pictures = new TagLib.IPicture[]
                    {
                        new TagLib.Picture(new TagLib.ByteVector(new byte[] { 9, 8, 7, 6, 5 }))
                        {
                            Type = TagLib.PictureType.FrontCover,
                            MimeType = "image/png"
                        }
                    };
                    f.Save();
                }

                TrackDetails dCorruptEmbedded = await service.LoadTrackDetailsAsync(mp3Path);
                Assert.IsTrue(dCorruptEmbedded.HasCoverArt);
                CollectionAssert.AreEqual(greenPng, dCorruptEmbedded.CoverArtBytes);
            }

            // 3. Папка без обложек и трек без встроенной обложки -> HasCoverArt == false.
            string dirEmpty = Path.Combine(_tempDir, "no_cover");
            Directory.CreateDirectory(dirEmpty);
            string plainWav = Path.Combine(dirEmpty, "Plain.wav");
            CreateTestWavFile(plainWav, 44100, 0.3);
            TrackDetails dEmpty = await service.LoadTrackDetailsAsync(plainWav);
            Assert.IsFalse(dEmpty.HasCoverArt);
        }

        [TestMethod]
        public void CoverColorExtractor_ExtractsDominantVibrantColor_AndReturnsNullForMonochrome()
        {
            byte[] vibrantOrange = CreateSolidImageBytes(Color.FromRgb(235, 110, 20), asJpeg: false);
            Color? extractedOrange = CoverColorExtractor.ExtractDominantColor(vibrantOrange);
            Assert.IsTrue(extractedOrange.HasValue);
            Assert.IsTrue(extractedOrange.Value.R > 200 && extractedOrange.Value.G > 80 && extractedOrange.Value.B < 50);

            byte[] vibrantPurple = CreateSolidImageBytes(Color.FromRgb(140, 45, 220), asJpeg: false);
            Color? extractedPurple = CoverColorExtractor.ExtractDominantColor(vibrantPurple);
            Assert.IsTrue(extractedPurple.HasValue);
            Assert.IsTrue(extractedPurple.Value.B > 180 && extractedPurple.Value.R > 100 && extractedPurple.Value.G < 80);

            // Монохромные обложки (чёрная, белая, серая) -> null (откат к базовому акценту темы).
            Assert.IsNull(CoverColorExtractor.ExtractDominantColor(CreateSolidImageBytes(Colors.Black, asJpeg: false)));
            Assert.IsNull(CoverColorExtractor.ExtractDominantColor(CreateSolidImageBytes(Colors.White, asJpeg: false)));
            Assert.IsNull(CoverColorExtractor.ExtractDominantColor(CreateSolidImageBytes(Color.FromRgb(128, 128, 128), asJpeg: false)));
            Assert.IsNull(CoverColorExtractor.ExtractDominantColor((byte[])null));
            Assert.IsNull(CoverColorExtractor.ExtractDominantColor(new byte[] { 1, 2, 3, 4 }));
        }

        [TestMethod]
        public void DynamicAccentPalette_GuaranteesWcagAaContrastAcrossFullHueSpectrumInDarkAndLightThemes()
        {
            for (int hueDeg = 0; hueDeg < 360; hueDeg += 10)
            {
                Color seed = CoverColorExtractor.HslToRgb(hueDeg, 0.85, 0.50);

                // Dark theme checks.
                DynamicAccentPalette dark = DynamicAccentPalette.Create(seed, AppTheme.Dark);
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(dark.Accent, dark.AccentForeground) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Dark Hue={hueDeg}°: Accent/Foreground contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(dark.Accent, DynamicAccentPalette.DarkButtonSurfaceReference) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Dark Hue={hueDeg}°: Accent/ButtonSurface contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(dark.SliderAccent, DynamicAccentPalette.DarkButtonSurfaceReference) >= DynamicAccentPalette.MinUiControlContrastAa,
                    $"Dark Hue={hueDeg}°: SliderAccent/Surface contrast < 3.0.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(dark.TrackPlayingForeground, DynamicAccentPalette.DarkListReference) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Dark Hue={hueDeg}°: TrackPlaying/ListBg contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(dark.TrackPlayingForeground, dark.ListSelectionBackground) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Dark Hue={hueDeg}°: TrackPlaying/ListSelection contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(dark.ActiveToggleBorder, DynamicAccentPalette.DarkPanelReference) >= DynamicAccentPalette.MinUiControlContrastAa,
                    $"Dark Hue={hueDeg}°: ActiveToggleBorder/Panel contrast < 3.0.");

                // Light theme checks.
                DynamicAccentPalette light = DynamicAccentPalette.Create(seed, AppTheme.Light);
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(light.Accent, light.AccentForeground) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Light Hue={hueDeg}°: Accent/Foreground contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(light.Accent, DynamicAccentPalette.LightWindowReference) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Light Hue={hueDeg}°: Accent/WindowSurface contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(light.SliderAccent, DynamicAccentPalette.LightWindowReference) >= DynamicAccentPalette.MinUiControlContrastAa,
                    $"Light Hue={hueDeg}°: SliderAccent/Surface contrast < 3.0.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(light.TrackPlayingForeground, DynamicAccentPalette.LightListReference) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Light Hue={hueDeg}°: TrackPlaying/ListBg contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(light.TrackPlayingForeground, light.ListSelectionBackground) >= DynamicAccentPalette.MinTextContrastAa,
                    $"Light Hue={hueDeg}°: TrackPlaying/ListSelection contrast < 4.5.");
                Assert.IsTrue(
                    DynamicAccentPalette.ComputeContrastRatio(light.ActiveToggleBorder, DynamicAccentPalette.LightWindowReference) >= DynamicAccentPalette.MinUiControlContrastAa,
                    $"Light Hue={hueDeg}°: ActiveToggleBorder/Window contrast < 3.0.");
            }
        }

        [TestMethod]
        public async Task SessionStateAndViewModel_PersistDynamicAccentRespectEarlyEditsAndResetOnStopOrMonochrome()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var xmlService = new XmlSessionStateService(sessionPath);

            // Round-trip true.
            await xmlService.SaveAsync(new SessionState { DynamicAccentEnabled = true, Theme = AppTheme.Dark }, sessionPath);
            SessionStateLoadResult loaded = await xmlService.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.IsTrue(loaded.State.DynamicAccentEnabled);

            // Legacy XML без <DynamicAccentEnabled> -> false.
            string legacyPath = Path.Combine(_tempDir, "legacy.xml");
            File.WriteAllText(legacyPath, "<?xml version=\"1.0\"?><SessionState><Volume>50</Volume></SessionState>");
            SessionStateLoadResult legacy = await xmlService.LoadAsync(legacyPath);
            Assert.IsFalse(legacy.State.DynamicAccentEnabled);

            // ViewModel lifecycle: play colorful -> pause -> stop -> replay -> monochrome -> toggle off -> persist.
            byte[] crimsonPng = CreateSolidImageBytes(Color.FromRgb(220, 30, 75), asJpeg: false);
            byte[] grayPng = CreateSolidImageBytes(Color.FromRgb(120, 120, 120), asJpeg: false);

            TrackItem colorfulTrack = TestData.CreateTrack("Crimson", path: @"C:\Music\Crimson.flac");
            TrackItem monoTrack = TestData.CreateTrack("Mono", path: @"C:\Music\Mono.wav");

            var metadata = new FakeTrackMetadataService
            {
                OnLoadTrackDetailsAsync = (p, ct) =>
                {
                    if (p == colorfulTrack.Path)
                        return Task.FromResult(new TrackDetails(crimsonPng, "image/png"));
                    return Task.FromResult(new TrackDetails(grayPng, "image/png"));
                }
            };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState { DynamicAccentEnabled = true }
            };

            var playList = new PlayList();
            playList.AddTracks(new[] { colorfulTrack, monoTrack });
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                Assert.IsFalse(vm.DynamicAccentEnabled);
                await vm.InitializeAsync();
                Assert.IsTrue(vm.DynamicAccentEnabled);

                vm.PlaySelectedCommand.Execute(colorfulTrack);
                await Task.Delay(40);
                Assert.IsTrue(vm.CurrentCoverAccentSeedColor.HasValue);
                Assert.IsTrue(vm.EffectiveDynamicAccentSeedColor.HasValue);

                // Пауза сохраняет динамический акцент активного трека.
                vm.PauseCommand.Execute(null);
                Assert.IsTrue(vm.EffectiveDynamicAccentSeedColor.HasValue);

                // Stop сбрасывает эффективный акцент в null (откат к базовому акценту темы), но кэш обложки сохраняется.
                vm.StopCommand.Execute(null);
                Assert.IsNull(vm.EffectiveDynamicAccentSeedColor);
                Assert.IsTrue(vm.CurrentCoverAccentSeedColor.HasValue);

                // Повторный Play мгновенно возвращает динамический акцент из кэша.
                vm.PlayCommand.Execute(null);
                Assert.IsTrue(vm.EffectiveDynamicAccentSeedColor.HasValue);

                // Монохромная обложка -> null.
                vm.PlaySelectedCommand.Execute(monoTrack);
                await Task.Delay(40);
                Assert.IsNull(vm.CurrentCoverAccentSeedColor);
                Assert.IsNull(vm.EffectiveDynamicAccentSeedColor);

                // Возвращаемся на цветной трек и выключаем опцию -> эффективный акцент сбрасывается.
                vm.PlaySelectedCommand.Execute(colorfulTrack);
                await Task.Delay(40);
                Assert.IsTrue(vm.EffectiveDynamicAccentSeedColor.HasValue);

                vm.DynamicAccentEnabled = false;
                Assert.IsNull(vm.EffectiveDynamicAccentSeedColor);

                vm.Shutdown();
                Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
                Assert.IsFalse(sessionStorage.SavedCalls[0].State.DynamicAccentEnabled);
            }

            // Защита раннего ручного переключения до завершения async-загрузки SessionState.
            var gate = new TaskCompletionSource<SessionStateLoadResult>();
            var delayedStorage = new FakeSessionStateService { OnLoadAsync = (_, __) => gate.Task };
            using (var vmEarly = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                delayedStorage))
            {
                Task initTask = vmEarly.InitializeAsync();
                vmEarly.DynamicAccentEnabled = false;
                gate.SetResult(new SessionStateLoadResult(true, new SessionState { DynamicAccentEnabled = true }));
                await initTask;
                Assert.IsFalse(vmEarly.DynamicAccentEnabled);
            }
        }

        [TestMethod]
        public void MainWindow_DynamicAccent_UpdatesBrushesLiveReAdaptsOnThemeSwitchAndRestoresBaseOnDisable()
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

                    byte[] magentaPng = CreateSolidImageBytes(Color.FromRgb(215, 35, 130), asJpeg: false);
                    TrackItem track = TestData.CreateTrack("Magenta", path: @"C:\Music\Magenta.opus");
                    var playList = new PlayList();
                    playList.AddTracks(new[] { track });

                    var metadata = new FakeTrackMetadataService
                    {
                        OnLoadTrackDetailsAsync = (_, __) => Task.FromResult(new TrackDetails(magentaPng, "image/png"))
                    };

                    var vm = new MainViewModel(
                        new PlaybackSession(playList),
                        metadata,
                        new FakePlaylistStorageService(),
                        new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(2) },
                        new FakeDialogService(),
                        new FakeEqualizerSettingsService(),
                        new FakeSessionStateService());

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
                        ThemeManager.ApplyDynamicAccent(null, animate: false);
                        ThemeManager.ApplyTheme(AppTheme.Light);
                        FlushDispatcher();

                        var lightDict = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Light) };
                        var darkDict = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Dark) };
                        Color lightBaseAccent = ((SolidColorBrush)lightDict["AccentBrush"]).Color;
                        Color darkBaseAccent = ((SolidColorBrush)darkDict["AccentBrush"]).Color;
                        Color lightLcdTime = ((SolidColorBrush)lightDict["DisplayTimeForegroundBrush"]).Color;
                        Color lightVisBg = ((SolidColorBrush)lightDict["VisualizerBackgroundBrush"]).Color;

                        var menuDynamicAccent = (MenuItem)window.FindName("MenuDynamicAccent");
                        var btnPlay = (Button)window.FindName("BtnPlay");
                        var timeDisplay = (TextBlock)window.FindName("TxbTimeTrekStatus");
                        var spectrum = (SpectrumVisualizerControl)window.FindName("SpectrumVisualizer");

                        Assert.IsNotNull(menuDynamicAccent);
                        Assert.IsFalse(menuDynamicAccent.IsChecked);

                        // Запускаем трек с яркой обложкой (пока Dynamic Accent выключен -> базовый акцент Light).
                        vm.PlaySelectedCommand.Execute(track);
                        WaitUntil(() => vm.CurrentCoverAccentSeedColor.HasValue, 600);
                        Assert.AreEqual(lightBaseAccent, ((SolidColorBrush)btnPlay.Background).Color);

                        // Включаем Dynamic Accent через пункт меню -> AccentBrush, SliderFillBrush и CoverReactiveGlowColor плавно меняются.
                        menuDynamicAccent.IsChecked = true;
                        FlushDispatcher();
                        Assert.IsTrue(vm.DynamicAccentEnabled);
                        DynamicAccentPalette expectedLight = DynamicAccentPalette.Create(vm.CurrentCoverAccentSeedColor.Value, AppTheme.Light);

                        WaitUntil(() => ((SolidColorBrush)btnPlay.Background).Color == expectedLight.Accent, 900);
                        Assert.AreEqual(expectedLight.Accent, ((SolidColorBrush)btnPlay.Background).Color);
                        Assert.AreEqual(expectedLight.CoverReactiveGlow, (Color)Application.Current.Resources["CoverReactiveGlowColor"]);
                        Assert.AreEqual(expectedLight.PlayButtonGlow, ((DropShadowEffect)Application.Current.Resources["PlayButtonGlowEffect"]).Color);

                        // LCD-таймер и фон FFT-визуализатора остаются нетронутыми.
                        Assert.AreEqual(lightLcdTime, ((SolidColorBrush)timeDisplay.Foreground).Color);
                        Assert.AreEqual(lightVisBg, ((SolidColorBrush)spectrum.VisualizerBackground).Color);

                        // Переключаемся на тёмную тему -> динамический акцент переадаптируется под Dark.
                        vm.Theme = AppTheme.Dark;
                        FlushDispatcher();
                        DynamicAccentPalette expectedDark = DynamicAccentPalette.Create(vm.CurrentCoverAccentSeedColor.Value, AppTheme.Dark);
                        WaitUntil(() => ((SolidColorBrush)btnPlay.Background).Color == expectedDark.Accent, 900);
                        Assert.AreEqual(expectedDark.Accent, ((SolidColorBrush)btnPlay.Background).Color);
                        Assert.AreNotEqual(expectedLight.Accent, expectedDark.Accent);

                        // Stop -> плавный возврат к базовому акценту темы Dark; Play -> возврат к акценту обложки.
                        vm.StopCommand.Execute(null);
                        FlushDispatcher();
                        WaitUntil(() => ((SolidColorBrush)btnPlay.Background).Color == darkBaseAccent, 900);
                        Assert.AreEqual(darkBaseAccent, ((SolidColorBrush)btnPlay.Background).Color);

                        vm.PlayCommand.Execute(null);
                        FlushDispatcher();
                        WaitUntil(() => ((SolidColorBrush)btnPlay.Background).Color == expectedDark.Accent, 900);
                        Assert.AreEqual(expectedDark.Accent, ((SolidColorBrush)btnPlay.Background).Color);

                        // Выключаем Dynamic Accent -> плавный возврат к базовому акценту Dark темы.
                        menuDynamicAccent.IsChecked = false;
                        FlushDispatcher();
                        Assert.IsFalse(vm.DynamicAccentEnabled);
                        WaitUntil(() => ((SolidColorBrush)btnPlay.Background).Color == darkBaseAccent, 900);
                        Assert.AreEqual(darkBaseAccent, ((SolidColorBrush)btnPlay.Background).Color);
                    }
                    finally
                    {
                        window.Close();
                        ThemeManager.ApplyDynamicAccent(null, animate: false);
                        ThemeManager.ApplyTheme(AppTheme.Light);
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

        private static void CreateTestWavFile(string path, int sampleRate, double durationSeconds)
        {
            var format = new WaveFormat(sampleRate, 16, 2);
            int totalFrames = (int)(sampleRate * durationSeconds);
            using (var writer = new WaveFileWriter(path, format))
            {
                for (int i = 0; i < totalFrames; i++)
                {
                    float sample = (float)(0.25 * Math.Sin(2.0 * Math.PI * 440.0 * i / sampleRate));
                    writer.WriteSample(sample);
                    writer.WriteSample(sample);
                }
            }
        }

        private static void CreateTestAiffFile(string path, int sampleRate, double durationSeconds)
        {
            const short channels = 2;
            const short bitsPerSample = 16;
            int totalFrames = (int)(sampleRate * durationSeconds);
            int soundDataBytes = totalFrames * channels * (bitsPerSample / 8);
            int ssndChunkSize = 8 + soundDataBytes;
            int commChunkSize = 18;
            int formSize = 4 + (8 + commChunkSize) + (8 + ssndChunkSize);

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                bw.Write(Encoding.ASCII.GetBytes("FORM"));
                WriteBigEndianInt32(bw, formSize);
                bw.Write(Encoding.ASCII.GetBytes("AIFF"));

                bw.Write(Encoding.ASCII.GetBytes("COMM"));
                WriteBigEndianInt32(bw, commChunkSize);
                WriteBigEndianInt16(bw, channels);
                WriteBigEndianInt32(bw, totalFrames);
                WriteBigEndianInt16(bw, bitsPerSample);
                WriteIeee80SampleRate(bw, sampleRate);

                bw.Write(Encoding.ASCII.GetBytes("SSND"));
                WriteBigEndianInt32(bw, ssndChunkSize);
                WriteBigEndianInt32(bw, 0); // offset
                WriteBigEndianInt32(bw, 0); // blockSize

                for (int i = 0; i < totalFrames; i++)
                {
                    short sample = (short)(Math.Sin(2.0 * Math.PI * 523.25 * i / sampleRate) * 9000.0);
                    WriteBigEndianInt16(bw, sample);
                    WriteBigEndianInt16(bw, sample);
                }
            }
        }

        private static void CreateTestOggOpusFile(string path, double durationSeconds)
        {
            const int sampleRate = 48000;
            const int channels = 2;
            OpusCodecFactory.AttemptToUseNativeLibrary = false;

            int totalFrames = (int)(sampleRate * durationSeconds);
            short[] pcm = new short[totalFrames * channels];
            for (int i = 0; i < totalFrames; i++)
            {
                short sample = (short)(Math.Sin(2.0 * Math.PI * 330.0 * i / sampleRate) * 10000.0);
                pcm[i * 2] = sample;
                pcm[i * 2 + 1] = sample;
            }

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                IOpusEncoder encoder = OpusCodecFactory.CreateEncoder(sampleRate, channels, OpusApplication.OPUS_APPLICATION_AUDIO);
                encoder.Bitrate = 64000;
                var tags = new OpusTags();
                tags.Fields[OpusTagName.Title] = "Opus Test Tone";
                tags.Fields[OpusTagName.Artist] = "Simple Winamp Tests";

                var oggWriter = new OpusOggWriteStream(encoder, fs, tags, inputSampleRate: sampleRate);
                oggWriter.WriteSamples(pcm, 0, pcm.Length);
                oggWriter.Finish();
            }
        }

        private static byte[] CreateSyntheticVorbisHeaderPage()
        {
            byte[] page = new byte[64];
            Encoding.ASCII.GetBytes("OggS").CopyTo(page, 0);
            page[26] = 1; // 1 segment
            page[27] = 30;
            page[28] = 0x01;
            Encoding.ASCII.GetBytes("vorbis").CopyTo(page, 29);
            return page;
        }

        private static byte[] CreateSolidImageBytes(Color color, bool asJpeg)
        {
            const int size = 32;
            int stride = size * 4;
            byte[] pixels = new byte[stride * size];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = color.B;
                pixels[i + 1] = color.G;
                pixels[i + 2] = color.R;
                pixels[i + 3] = color.A;
            }

            BitmapSource bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            BitmapEncoder encoder = asJpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                return ms.ToArray();
            }
        }

        private static string FindBundledSampleMp3()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string direct = Path.Combine(baseDir, "TestData", "02 Joga.mp3");
            if (File.Exists(direct))
                return direct;

            DirectoryInfo dir = new DirectoryInfo(baseDir);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "TestData", "02 Joga.mp3");
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            return null;
        }

        private static void WriteBigEndianInt16(BinaryWriter bw, short value)
        {
            bw.Write((byte)((value >> 8) & 0xFF));
            bw.Write((byte)(value & 0xFF));
        }

        private static void WriteBigEndianInt32(BinaryWriter bw, int value)
        {
            bw.Write((byte)((value >> 24) & 0xFF));
            bw.Write((byte)((value >> 16) & 0xFF));
            bw.Write((byte)((value >> 8) & 0xFF));
            bw.Write((byte)(value & 0xFF));
        }

        private static void WriteIeee80SampleRate(BinaryWriter bw, int sampleRate)
        {
            // Кодируем целую частоту дискретизации в 80-битный big-endian IEEE 754 extended float (AIFF COMM).
            if (sampleRate <= 0)
            {
                bw.Write(new byte[10]);
                return;
            }

            ulong mantissa = (ulong)sampleRate;
            int exponent = 16383 + 63;
            while ((mantissa & (1UL << 63)) == 0)
            {
                mantissa <<= 1;
                exponent--;
            }

            bw.Write((byte)((exponent >> 8) & 0xFF));
            bw.Write((byte)(exponent & 0xFF));
            for (int shift = 56; shift >= 0; shift -= 8)
                bw.Write((byte)((mantissa >> shift) & 0xFF));
        }

        private static void WaitUntil(Func<bool> condition, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                FlushDispatcher();
                if (condition())
                    return;
                Thread.Sleep(20);
            }

            FlushDispatcher();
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
