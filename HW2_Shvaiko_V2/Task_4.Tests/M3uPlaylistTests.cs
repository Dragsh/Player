using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;

namespace Task_4.Tests
{
    [TestClass]
    public class M3uPlaylistTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampM3uTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void DurationFormatter_TryParse_HandlesShortLongAndInvalidFormats()
        {
            Assert.IsTrue(DurationFormatter.TryParse("03:45", out TimeSpan shortDur));
            Assert.AreEqual(TimeSpan.FromSeconds(225), shortDur);

            Assert.IsTrue(DurationFormatter.TryParse("01:02:03", out TimeSpan hourDur));
            Assert.AreEqual(new TimeSpan(1, 2, 3), hourDur);

            Assert.IsTrue(DurationFormatter.TryParse("26:05:07", out TimeSpan multiDayDur));
            Assert.AreEqual(new TimeSpan(26, 5, 7), multiDayDur);

            Assert.IsFalse(DurationFormatter.TryParse("", out _));
            Assert.IsFalse(DurationFormatter.TryParse("03:75", out _));
            Assert.IsFalse(DurationFormatter.TryParse("invalid", out _));
        }

        [TestMethod]
        public async Task XmlPlaylistStorage_M3u8SaveAndLoad_UsesRelativePathsInsideFolderPreservesExtInfAndFiltersMissing()
        {
            string playlistDir = Path.Combine(_tempDir, "Music");
            string subDir = Path.Combine(playlistDir, "Queen #1 %20");
            string outsideDir = Path.Combine(_tempDir, "External");
            Directory.CreateDirectory(subDir);
            Directory.CreateDirectory(outsideDir);

            string insideTrackPath = Path.Combine(subDir, "Богемская рапсодия.flac");
            string outsideTrackPath = Path.Combine(outsideDir, "Outside.wav");
            string missingTrackPath = Path.Combine(playlistDir, "Deleted.mp3");
            File.WriteAllBytes(insideTrackPath, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(outsideTrackPath, new byte[] { 4, 5, 6 });

            string m3u8Path = Path.Combine(playlistDir, "favorites.m3u8");
            var storage = new XmlPlaylistStorageService();

            Assert.IsTrue(storage.IsSupportedPlaylistFile("list.xml"));
            Assert.IsTrue(storage.IsSupportedPlaylistFile("list.m3u"));
            Assert.IsTrue(storage.IsSupportedPlaylistFile("LIST.M3U8"));
            Assert.IsFalse(storage.IsSupportedPlaylistFile("song.mp3"));

            TrackItem tInside = TestData.CreateTrack("Богемская рапсодия", "Queen", "05:55", insideTrackPath);
            TrackItem tOutside = TestData.CreateTrack("Outside", "", "01:02:03", outsideTrackPath);
            TrackItem tMissing = TestData.CreateTrack("Deleted", "Ghost", "03:00", missingTrackPath);

            await storage.SaveAsync(new[] { tInside, tOutside, tMissing }, m3u8Path);

            // Проверяем формат файла: без UTF-8 BOM, с #EXTM3U, #EXTINF и относительным путём для вложенного трека.
            byte[] rawBytes = File.ReadAllBytes(m3u8Path);
            Assert.IsFalse(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
                ".m3u8 должен сохраняться в UTF-8 без BOM.");

            string text = Encoding.UTF8.GetString(rawBytes);
            StringAssert.StartsWith(text, "#EXTM3U");
            StringAssert.Contains(text, "#EXTINF:355,Queen - Богемская рапсодия");
            StringAssert.Contains(text, Path.Combine("Queen #1 %20", "Богемская рапсодия.flac"));
            StringAssert.Contains(text, "#EXTINF:3723,Outside");
            StringAssert.Contains(text, outsideTrackPath);

            // Загружаем обратно -> относительный путь разрешается, символы #/%/кириллица сохранены, отсутствующий трек отфильтрован.
            PlaylistLoadResult loaded = await storage.LoadAsync(m3u8Path);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(2, loaded.Tracks.Count);
            Assert.AreEqual(1, loaded.MissingTrackPaths.Count);
            Assert.AreEqual(missingTrackPath, loaded.MissingTrackPaths[0]);

            Assert.AreEqual(insideTrackPath, loaded.Tracks[0].Path);
            Assert.AreEqual("Queen", loaded.Tracks[0].Artist);
            Assert.AreEqual("Богемская рапсодия", loaded.Tracks[0].Title);
            Assert.AreEqual("05:55", loaded.Tracks[0].Duration);

            Assert.AreEqual(outsideTrackPath, loaded.Tracks[1].Path);
            Assert.AreEqual(string.Empty, loaded.Tracks[1].Artist);
            Assert.AreEqual("Outside", loaded.Tracks[1].Title);
            Assert.AreEqual("01:02:03", loaded.Tracks[1].Duration);
        }

        [TestMethod]
        public async Task XmlPlaylistStorage_M3uLoad_HandlesFileUrisParentRelativePathsAndLegacyAnsiEncoding()
        {
            string playlistsDir = Path.Combine(_tempDir, "Playlists");
            string tracksDir = Path.Combine(_tempDir, "Tracks");
            Directory.CreateDirectory(playlistsDir);
            Directory.CreateDirectory(tracksDir);

            string song1 = Path.Combine(tracksDir, "TrackOne.mp3");
            string song2 = Path.Combine(tracksDir, "Кириллица.mp3");
            File.WriteAllBytes(song1, new byte[] { 1 });
            File.WriteAllBytes(song2, new byte[] { 2 });

            string fileUri = new Uri(song1).AbsoluteUri;
            string m3uContent =
                "#EXTM3U\r\n" +
                "#PLAYLIST:Retro\r\n" +
                "#EXTINF:180 tvg-id=\"1\",Band - First Track\r\n" +
                fileUri + "\r\n" +
                "..\\Tracks\\Кириллица.mp3\r\n";

            // Сохраняем в системной ANSI-кодировке (без BOM), имитируя старый Winamp .m3u.
            string legacyM3uPath = Path.Combine(playlistsDir, "legacy.m3u");
            File.WriteAllBytes(legacyM3uPath, M3uPlaylistCodec.LegacyAnsiEncoding.GetBytes(m3uContent));

            var storage = new XmlPlaylistStorageService();
            PlaylistLoadResult loaded = await storage.LoadAsync(legacyM3uPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(2, loaded.Tracks.Count);
            Assert.AreEqual(0, loaded.MissingTrackPaths.Count);

            Assert.AreEqual(song1, loaded.Tracks[0].Path);
            Assert.AreEqual("Band", loaded.Tracks[0].Artist);
            Assert.AreEqual("First Track", loaded.Tracks[0].Title);
            Assert.AreEqual("03:00", loaded.Tracks[0].Duration);

            Assert.AreEqual(song2, loaded.Tracks[1].Path);
            Assert.AreEqual("Кириллица", loaded.Tracks[1].Title);
            Assert.AreEqual("00:00", loaded.Tracks[1].Duration);
        }

        [TestMethod]
        public async Task MainViewModel_DragDropPlaylistsAndMixedFiles_AppendsTracksWarnsMissingAndLogsErrors()
        {
            var playList = new PlayList();
            TrackItem existing = TestData.CreateTrack("Existing", path: @"C:\Music\Existing.mp3");
            playList.AddTrack(existing);

            TrackItem fromM3u = TestData.CreateTrack("FromM3u", path: @"C:\Music\FromM3u.flac");
            TrackItem fromAudio = TestData.CreateTrack("FromAudio", path: @"C:\Music\Direct.wav");

            var storage = new FakePlaylistStorageService();
            string droppedM3u = @"C:\Playlists\rock.m3u8";
            string brokenXml = @"C:\Playlists\broken.xml";
            storage.StoredPlaylists[droppedM3u] = new[] { fromM3u };
            storage.MissingPathsByPlaylist[droppedM3u] = new[] { @"Z:\Missing\Gone.mp3" };
            storage.OnLoadAsync = (path, ct) =>
            {
                if (path == brokenXml)
                    return Task.FromException<PlaylistLoadResult>(new InvalidDataException("Повреждённый плейлист"));

                if (storage.StoredPlaylists.TryGetValue(path, out var tracks))
                {
                    storage.MissingPathsByPlaylist.TryGetValue(path, out var missing);
                    return Task.FromResult(new PlaylistLoadResult(true, tracks, missing));
                }

                return Task.FromResult(PlaylistLoadResult.NotFound());
            };

            var metadata = new FakeTrackMetadataService
            {
                OnLoadFromFilesAsync = paths => Task.FromResult(new TrackLoadResult(new[] { fromAudio }, Array.Empty<string>()))
            };
            var dialog = new FakeDialogService();
            var errorLog = new FakeErrorLogService();

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                storage,
                new FakeAudioPlayerService(),
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                errorLog))
            {
                // CanAcceptDroppedPaths принимает .m3u, .m3u8 и .xml без дискового I/O.
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Drop\list.m3u8" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Drop\list.m3u" }));
                Assert.IsTrue(vm.CanAcceptDroppedPaths(new[] { @"Z:\Drop\list.xml" }));

                // Смешанный Drag&Drop: существующий трек сохраняется, треки из .m3u8 и аудиофайл добавляются в конец.
                await vm.AddFilesAsync(new[] { droppedM3u, @"C:\Music\Direct.wav" });

                Assert.AreEqual(3, vm.TotalTracks);
                Assert.AreSame(existing, vm.Tracks[0]);
                Assert.AreSame(fromM3u, vm.Tracks[1]);
                Assert.AreSame(fromAudio, vm.Tracks[2]);
                Assert.AreEqual(1, dialog.WarningMessages.Count, "Должно показаться предупреждение об отсутствующем файле из .m3u8.");

                // Повреждённый перетащенный плейлист логируется и предупреждает пользователя без падения.
                await vm.AddFilesAsync(new[] { brokenXml });
                Assert.AreEqual(2, dialog.WarningMessages.Count);
                Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "PlaylistIO"));
            }

            // Фильтры диалогов открытия и сохранения включают XML, M3U и M3U8.
            StringAssert.Contains(Resources.PlaylistFilesDialogFilter, "*.m3u8");
            StringAssert.Contains(Resources.PlaylistFilesDialogFilter, "*.m3u");
            StringAssert.Contains(Resources.PlaylistFilesDialogFilter, "*.xml");
            StringAssert.Contains(Resources.SavePlaylistFilesDialogFilter, "*.m3u8");
            StringAssert.Contains(Resources.SavePlaylistFilesDialogFilter, "*.m3u");
            StringAssert.Contains(Resources.SavePlaylistFilesDialogFilter, "*.xml");
        }
    }
}
