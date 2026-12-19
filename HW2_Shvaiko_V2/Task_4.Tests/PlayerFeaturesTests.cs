using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class PlayerFeaturesTests
    {
        // Минимальный валидный 1x1 PNG (красный пиксель) для детерминированных тестов обложки.
        private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");

        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampFeaturesTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void PlaybackSession_RepeatModeOne_ReplaysCurrentTrackEvenWithShuffle_WhileManualNextAdvances()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("First");
            TrackItem t1 = TestData.CreateTrack("Second");
            TrackItem t2 = TestData.CreateTrack("Third");
            playlist.AddTracks(new[] { t0, t1, t2 });

            var session = new PlaybackSession(playlist, (min, max) => 0);

            Assert.AreEqual(RepeatMode.Off, session.RepeatMode);
            Assert.IsFalse(session.IsRepeat);

            Assert.AreEqual(RepeatMode.All, session.CycleRepeatMode());
            Assert.IsTrue(session.IsRepeat);

            Assert.AreEqual(RepeatMode.One, session.CycleRepeatMode());
            Assert.IsTrue(session.IsRepeat);

            session.IsShuffle = true;
            session.SelectAndPlay(t1);

            // При RepeatMode.One автозавершение всегда повторяет текущий трек, даже если включён Shuffle.
            PlaybackTransition repeated = session.HandleMediaEnded();
            Assert.AreSame(t1, repeated.Track);
            Assert.AreSame(t1, session.CurrentTrack);
            Assert.IsTrue(repeated.TrackChanged);
            Assert.IsTrue(repeated.ShouldPlay);
            Assert.IsTrue(session.IsPlaying);

            // Ручное нажатие Next по-прежнему переходит к другому треку.
            PlaybackTransition manualNext = session.Next();
            Assert.AreNotSame(t1, manualNext.Track);
            Assert.IsTrue(manualNext.ShouldPlay);

            Assert.AreEqual(RepeatMode.Off, session.CycleRepeatMode());
            Assert.IsFalse(session.IsRepeat);
        }

        [TestMethod]
        public async Task XmlSessionStateService_RoundTripsRepeatModeOne_AndReadsLegacyIsRepeatXml()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            // 1. Round-trip RepeatMode.One.
            var repeatOneState = new SessionState
            {
                TrackPath = @"C:\Music\Solo.flac",
                TrackIndex = 0,
                RepeatMode = RepeatMode.One,
                IsShuffle = true
            };

            await service.SaveAsync(repeatOneState, sessionPath);
            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(RepeatMode.One, loaded.State.RepeatMode);
            Assert.IsTrue(loaded.State.IsRepeat);
            Assert.IsTrue(loaded.State.IsShuffle);

            // 2. Обратная совместимость со старым XML, где есть только <IsRepeat>true</IsRepeat> без <RepeatMode>.
            string legacyRepeatTruePath = Path.Combine(_tempDir, "legacy_repeat_true.xml");
            File.WriteAllText(
                legacyRepeatTruePath,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<SessionState>" +
                "<TrackPath>C:\\Music\\Old.mp3</TrackPath>" +
                "<TrackIndex>0</TrackIndex>" +
                "<PositionSeconds>12.5</PositionSeconds>" +
                "<RestorePaused>true</RestorePaused>" +
                "<Volume>65</Volume>" +
                "<Balance>0</Balance>" +
                "<IsShuffle>false</IsShuffle>" +
                "<IsRepeat>true</IsRepeat>" +
                "</SessionState>");

            SessionStateLoadResult legacyTrue = await service.LoadAsync(legacyRepeatTruePath);
            Assert.IsTrue(legacyTrue.FileExists);
            Assert.AreEqual(RepeatMode.All, legacyTrue.State.RepeatMode);
            Assert.IsTrue(legacyTrue.State.IsRepeat);

            // 3. Обратная совместимость со старым XML с <IsRepeat>false</IsRepeat>.
            string legacyRepeatFalsePath = Path.Combine(_tempDir, "legacy_repeat_false.xml");
            File.WriteAllText(
                legacyRepeatFalsePath,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<SessionState><Volume>50</Volume><IsRepeat>false</IsRepeat></SessionState>");

            SessionStateLoadResult legacyFalse = await service.LoadAsync(legacyRepeatFalsePath);
            Assert.AreEqual(RepeatMode.Off, legacyFalse.State.RepeatMode);
            Assert.IsFalse(legacyFalse.State.IsRepeat);
        }

        [TestMethod]
        public async Task MainViewModel_RepeatModeCycle_PersistsRepeatOne_AndStopsSafelyIfBrokenOnRepeatOne()
        {
            TrackItem t1 = TestData.CreateTrack("First", path: @"C:\Music\First.mp3");
            TrackItem t2 = TestData.CreateTrack("Second", path: @"C:\Music\Second.mp3");

            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { t1, t2 };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    RepeatMode = RepeatMode.One,
                    Volume = 60
                }
            };

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var dialog = new FakeDialogService();
            var errorLog = new FakeErrorLogService();

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                sessionStorage,
                errorLog);

            await vm.InitializeAsync();

            Assert.AreEqual(RepeatMode.One, vm.RepeatMode);
            Assert.IsTrue(vm.IsRepeat);
            Assert.IsTrue(vm.IsRepeatOne);
            Assert.AreEqual("1", vm.RepeatModeLabel);

            // Цикл: One -> Off -> All -> One.
            vm.CycleRepeatModeCommand.Execute(null);
            Assert.AreEqual(RepeatMode.Off, vm.RepeatMode);
            Assert.IsFalse(vm.IsRepeat);
            Assert.IsFalse(vm.IsRepeatOne);

            vm.CycleRepeatModeCommand.Execute(null);
            Assert.AreEqual(RepeatMode.All, vm.RepeatMode);
            Assert.IsTrue(vm.IsRepeat);
            Assert.IsFalse(vm.IsRepeatOne);

            vm.CycleRepeatModeCommand.Execute(null);
            Assert.AreEqual(RepeatMode.One, vm.RepeatMode);
            Assert.IsTrue(vm.IsRepeatOne);

            // Играем t1 -> MediaEnded повторяет t1.
            vm.PlayCommand.Execute(null);
            Assert.AreSame(t1, vm.Tracks[0]);
            audio.RaiseMediaEnded();
            Assert.AreEqual(2, audio.LoadedPaths.Count);
            Assert.AreEqual(t1.Path, audio.LoadedPaths[1]);
            Assert.IsTrue(vm.IsPlaying);

            // Если файл внезапно сломался при Repeat One -> остановка без бесконечного цикла и без MessageBox.
            audio.FailLoadWithMessage = _ => "Файл удалён";
            audio.RaiseMediaEnded();
            Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
            Assert.AreEqual(0, dialog.WarningMessages.Count);
            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "MediaFailed"));

            vm.Shutdown();
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            Assert.AreEqual(RepeatMode.One, sessionStorage.SavedCalls[0].State.RepeatMode);
        }

        [TestMethod]
        public async Task TagLibTrackMetadataService_SupportsMp3WavFlacM4a_BuildsUnifiedFilter_AndReadsRealWavWithNAudio()
        {
            var service = new TagLibTrackMetadataService();

            CollectionAssert.AreEquivalent(
                new[] { ".mp3", ".wav", ".flac", ".m4a", ".ogg", ".opus", ".aiff", ".aif" },
                TagLibTrackMetadataService.SupportedExtensions.ToArray());

            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.mp3"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.WAV"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.flac"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.M4A"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.ogg"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.OPUS"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.aiff"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\track.AIF"));
            Assert.IsFalse(service.IsSupportedAudioFile(@"C:\Music\notes.txt"));

            string filter = TagLibTrackMetadataService.BuildAudioFilesDialogFilter();
            StringAssert.Contains(filter, "*.mp3");
            StringAssert.Contains(filter, "*.wav");
            StringAssert.Contains(filter, "*.flac");
            StringAssert.Contains(filter, "*.m4a");
            StringAssert.Contains(filter, "*.ogg");
            StringAssert.Contains(filter, "*.opus");
            StringAssert.Contains(filter, "*.aiff");
            StringAssert.Contains(filter, "*.aif");

            // Создаём реальный валидный PCM WAV-файл и кладём рядом неподдерживаемый .txt.
            string wavPath = Path.Combine(_tempDir, "TestTone.wav");
            CreateTestWavFile(wavPath, sampleRate: 44100, durationSeconds: 1.0);
            File.WriteAllText(Path.Combine(_tempDir, "ignore.txt"), "not audio");

            TrackLoadResult folderResult = await service.LoadFromFolderAsync(_tempDir);
            Assert.AreEqual(0, folderResult.Errors.Count, string.Join("; ", folderResult.Errors));
            Assert.AreEqual(1, folderResult.Tracks.Count);
            Assert.AreEqual(wavPath, folderResult.Tracks[0].Path);
            Assert.AreEqual("TestTone", folderResult.Tracks[0].Title);
            Assert.AreEqual("44,1", folderResult.Tracks[0].Khz);

            // Проверяем, что NAudioPlayerService открывает реальный .wav без ошибок.
            using (var player = new NAudioPlayerService())
            {
                string mediaError = null;
                player.MediaFailed += (s, e) => mediaError = e.Message;

                player.Load(wavPath);
                Assert.IsNull(mediaError, mediaError);
                Assert.IsTrue(player.HasMedia);
                Assert.IsTrue(player.Duration.TotalSeconds >= 0.9);
            }
        }

        [TestMethod]
        public async Task TagLibTrackMetadataService_ReadsEmbeddedCoverArtAndExtendedTagsFromRealMp3()
        {
            string sampleMp3 = FindBundledSampleMp3();
            if (sampleMp3 == null)
                Assert.Inconclusive("Эталонный MP3-файл не найден рядом со сборкой.");

            string taggedMp3 = Path.Combine(_tempDir, "WithCoverAndTags.mp3");
            File.Copy(sampleMp3, taggedMp3, overwrite: true);

            using (TagLib.File file = TagLib.File.Create(taggedMp3))
            {
                file.Tag.Album = "Homogenic";
                file.Tag.Year = 1997;
                file.Tag.Genres = new[] { "Electronic", "Art Pop" };
                file.Tag.Pictures = new TagLib.IPicture[]
                {
                    new TagLib.Picture(new TagLib.ByteVector(ValidPngBytes))
                    {
                        Type = TagLib.PictureType.FrontCover,
                        MimeType = "image/png",
                        Description = "Front"
                    }
                };
                file.Save();
            }

            var service = new TagLibTrackMetadataService();

            TrackLoadResult loaded = await service.LoadFromFilesAsync(new[] { taggedMp3 });
            Assert.AreEqual(1, loaded.Tracks.Count);
            TrackItem track = loaded.Tracks[0];
            Assert.AreEqual("Homogenic", track.Album);
            Assert.AreEqual("1997", track.Year);
            Assert.AreEqual("Electronic, Art Pop", track.Genre);
            StringAssert.Contains(track.ToolTipText, "Альбом: Homogenic");
            StringAssert.Contains(track.ToolTipText, "Год: 1997");
            StringAssert.Contains(track.ToolTipText, "Жанр: Electronic, Art Pop");

            TrackDetails details = await service.LoadTrackDetailsAsync(taggedMp3);
            Assert.IsTrue(details.HasCoverArt);
            CollectionAssert.AreEqual(ValidPngBytes, details.CoverArtBytes);
            Assert.AreEqual("image/png", details.CoverArtMimeType);
            Assert.AreEqual("Homogenic", details.Album);
            Assert.AreEqual("1997", details.Year);
            Assert.AreEqual("Electronic, Art Pop", details.Genre);
        }

        [TestMethod]
        public async Task MainViewModel_LoadsCoverArtAsynchronously_DiscardsStaleResults_AndHandlesCorruptedCoverSafely()
        {
            var tcsSlow = new TaskCompletionSource<TrackDetails>();
            TrackItem t1 = TestData.CreateTrack("First", artist: "Artist1", path: @"C:\Music\First.flac", album: "FirstAlbum", year: "2001", genre: "Rock");
            TrackItem t2 = TestData.CreateTrack("Second", artist: "Artist2", path: @"C:\Music\Second.m4a", album: "", year: "", genre: "");
            TrackItem t3BadCover = TestData.CreateTrack("BadCover", artist: "Artist3", path: @"C:\Music\Bad.mp3");

            var metadata = new FakeTrackMetadataService
            {
                OnLoadTrackDetailsAsync = (path, token) =>
                {
                    if (path == t1.Path)
                        return tcsSlow.Task;
                    if (path == t2.Path)
                        return Task.FromResult(new TrackDetails(ValidPngBytes, "image/png", "LoadedAlbum", "2020", "Jazz"));
                    return Task.FromResult(new TrackDetails(new byte[] { 1, 2, 3, 4 }, "image/png"));
                }
            };

            var playList = new PlayList();
            playList.AddTracks(new[] { t1, t2, t3BadCover });
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var errorLog = new FakeErrorLogService();

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                errorLog))
            {
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Drop\song.flac" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Drop\song.wav" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Drop\song.m4a" }));

                // Запускаем t1 (обложка грузится медленно) и сразу переключаемся на t2.
                vm.PlaySelectedCommand.Execute(t1);
                Assert.AreEqual("FirstAlbum • 2001 • Rock", vm.CurrentTrackSubtitle);
                Assert.IsFalse(vm.HasCoverArt);

                vm.PlaySelectedCommand.Execute(t2);
                await Task.Delay(30);

                // t2 получил обложку и дозаполнил теги из TrackDetails.
                Assert.IsTrue(vm.HasCoverArt);
                Assert.IsNotNull(vm.CurrentCoverArt);
                Assert.AreEqual("LoadedAlbum", vm.CurrentTrackAlbum);
                Assert.AreEqual("2020", vm.CurrentTrackYear);
                Assert.AreEqual("Jazz", vm.CurrentTrackGenre);
                Assert.AreEqual("LoadedAlbum • 2020 • Jazz", vm.CurrentTrackSubtitle);
                StringAssert.Contains(vm.CurrentTrackFormatSummary, "M4A");

                // Запоздалый ответ для t1 не должен перезаписать обложку или теги t2.
                tcsSlow.SetResult(new TrackDetails(null, "", "StaleAlbum", "1999", "Stale"));
                await Task.Delay(20);
                Assert.AreEqual("LoadedAlbum", vm.CurrentTrackAlbum);
                Assert.IsTrue(vm.HasCoverArt);

                // Повреждённые байты обложки безопасно логируются и не ломают плеер.
                vm.PlaySelectedCommand.Execute(t3BadCover);
                await Task.Delay(30);
                Assert.IsFalse(vm.HasCoverArt);
                Assert.IsNull(vm.CurrentCoverArt);
                Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "CoverArt"));
            }
        }

        [TestMethod]
        public void MainWindow_RepeatModeButtonCoverArtAndDetailsPopup_WorkInWpfUi()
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

                    TrackItem t1 = TestData.CreateTrack(
                        "Bohemian Rhapsody",
                        artist: "Queen",
                        duration: "05:55",
                        path: @"C:\Music\Queen.flac",
                        album: "A Night at the Opera",
                        year: "1975",
                        genre: "Rock");

                    var playList = new PlayList();
                    playList.AddTrack(t1);

                    var metadata = new FakeTrackMetadataService
                    {
                        OnLoadTrackDetailsAsync = (path, ct) =>
                            Task.FromResult(new TrackDetails(ValidPngBytes, "image/png", t1.Album, t1.Year, t1.Genre))
                    };
                    var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromSeconds(355) };

                    var vm = new MainViewModel(
                        new PlaybackSession(playList),
                        metadata,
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

                        var repeatButton = (Button)window.FindName("BtnRepeatMode");
                        var repeatLabel = (TextBlock)window.FindName("TxbRepeatModeLabel");
                        var repeatBadge = (Border)window.FindName("RepeatOneBadge");
                        var coverButton = (Button)window.FindName("BtnCoverArt");
                        var coverImage = (Image)window.FindName("ImgTrackCoverArt");
                        var subtitle = (TextBlock)window.FindName("TxbTrackSubtitle");
                        var popup = (Popup)window.FindName("TrackDetailsPopup");

                        // 1. Исходно Repeat Off, бейдж "1" скрыт, вместо растрового PNG показана векторная заглушка обложки.
                        Assert.AreEqual("Выкл", repeatLabel.Text);
                        Assert.AreEqual(Visibility.Collapsed, repeatBadge.Visibility);
                        Assert.AreEqual(Visibility.Collapsed, coverImage.Visibility);
                        Assert.AreEqual(Visibility.Collapsed, subtitle.Visibility);

                        // 2. Циклические клики по кнопке Repeat: Off -> All -> One -> Off.
                        repeatButton.Command.Execute(null);
                        FlushDispatcher();
                        Assert.AreEqual("Все", repeatLabel.Text);
                        Assert.AreEqual(Visibility.Collapsed, repeatBadge.Visibility);

                        repeatButton.Command.Execute(null);
                        FlushDispatcher();
                        Assert.AreEqual("1", repeatLabel.Text);
                        Assert.AreEqual(Visibility.Visible, repeatBadge.Visibility);

                        // 3. Запуск трека обновляет обложку и подзаголовок с альбомом/годом/жанром.
                        vm.PlayCommand.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.IsTrue(vm.HasCoverArt);
                        Assert.AreEqual(Visibility.Visible, coverImage.Visibility);
                        Assert.IsInstanceOfType(coverImage.Source, typeof(BitmapImage));
                        Assert.AreEqual(Visibility.Visible, subtitle.Visibility);
                        Assert.AreEqual("A Night at the Opera • 1975 • Rock", subtitle.Text);

                        // 4. Клик по миниатюре открывает и закрывает карточку расширенных тегов.
                        Assert.IsFalse(popup.IsOpen);
                        coverButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        FlushDispatcher();
                        Assert.IsTrue(popup.IsOpen);

                        coverButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        FlushDispatcher();
                        Assert.IsFalse(popup.IsOpen);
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

        private static void CreateTestWavFile(string path, int sampleRate, double durationSeconds)
        {
            var format = new NAudio.Wave.WaveFormat(sampleRate, 16, 2);
            int totalSamples = (int)(sampleRate * durationSeconds) * format.Channels;
            var samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
                samples[i] = (float)(0.2 * Math.Sin(2.0 * Math.PI * 440.0 * (i / 2) / sampleRate));

            using (var writer = new NAudio.Wave.WaveFileWriter(path, format))
            {
                writer.WriteSamples(samples, 0, samples.Length);
            }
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
