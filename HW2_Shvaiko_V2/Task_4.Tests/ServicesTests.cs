using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;

namespace Task_4.Tests
{
    [TestClass]
    public class ServicesTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlPlaylistStorage_SaveAndLoad_FiltersMissingFilesAndNormalizesMetadata()
        {
            string existingMp3 = Path.Combine(_tempDir, "present.mp3");
            File.WriteAllBytes(existingMp3, new byte[] { 1, 2, 3 });
            string missingMp3 = Path.Combine(_tempDir, "disconnected_drive_song.mp3");
            string playlistFile = Path.Combine(_tempDir, "playlist.xml");

            var storage = new XmlPlaylistStorageService(playlistFile);

            TrackItem present = TestData.CreateTrack("Present Song", "Band", "03:45", existingMp3);
            present.IsPlaying = true;
            TrackItem missing = TestData.CreateTrack("Missing Song", "Band", "04:00", missingMp3);

            await storage.SaveAsync(new[] { present, missing }, playlistFile);

            // Атомарная запись не должна оставлять временные .tmp файлы.
            Assert.AreEqual(0, Directory.GetFiles(_tempDir, "*.tmp").Length);

            PlaylistLoadResult loaded = await storage.LoadAsync(playlistFile);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(1, loaded.Tracks.Count);
            Assert.AreEqual(existingMp3, loaded.Tracks[0].Path);
            Assert.IsFalse(loaded.Tracks[0].IsPlaying);
            Assert.AreEqual(1, loaded.MissingTrackPaths.Count);
            Assert.AreEqual(missingMp3, loaded.MissingTrackPaths[0]);
        }

        [TestMethod]
        public async Task XmlPlaylistStorage_MissingFile_ReturnsNotFound()
        {
            string nonExistent = Path.Combine(_tempDir, "does_not_exist.xml");
            var storage = new XmlPlaylistStorageService(nonExistent);

            PlaylistLoadResult result = await storage.LoadAsync(nonExistent);

            Assert.IsFalse(result.FileExists);
            Assert.AreEqual(0, result.Tracks.Count);
            Assert.AreEqual(0, result.MissingTrackPaths.Count);
        }

        [TestMethod]
        public async Task XmlPlaylistStorage_EmptyCorruptedAndDtdXml_ThrowInvalidDataException()
        {
            var storage = new XmlPlaylistStorageService();

            string emptyFile = Path.Combine(_tempDir, "empty.xml");
            File.WriteAllText(emptyFile, string.Empty);
            await AssertThrowsAsync<InvalidDataException>(() => storage.LoadAsync(emptyFile));

            string corruptedFile = Path.Combine(_tempDir, "corrupted.xml");
            File.WriteAllText(corruptedFile, "<ArrayOfTrackItem><TrackItem><Title>Broken");
            await AssertThrowsAsync<InvalidDataException>(() => storage.LoadAsync(corruptedFile));

            string wrongRootFile = Path.Combine(_tempDir, "wrong_root.xml");
            File.WriteAllText(wrongRootFile, "<?xml version=\"1.0\"?><OtherRoot/>");
            await AssertThrowsAsync<InvalidDataException>(() => storage.LoadAsync(wrongRootFile));

            string dtdFile = Path.Combine(_tempDir, "xxe.xml");
            File.WriteAllText(dtdFile, "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe \"test\">]><ArrayOfTrackItem/>");
            await AssertThrowsAsync<InvalidDataException>(() => storage.LoadAsync(dtdFile));
        }

        [TestMethod]
        public async Task XmlPlaylistStorage_InvalidPath_ThrowsArgumentExceptionOnSave()
        {
            var storage = new XmlPlaylistStorageService();
            await AssertThrowsAsync<ArgumentException>(() => storage.SaveAsync(Array.Empty<TrackItem>(), "   "));
            await AssertThrowsAsync<ArgumentException>(() => storage.SaveAsync(Array.Empty<TrackItem>(), "bad|path?.xml"));
        }

        [TestMethod]
        public void WpfAudioPlayerService_InvalidOrMissingPathsRaiseMediaFailedAndDisposeIsSafe()
        {
            using (var player = new WpfAudioPlayerService())
            {
                string lastError = null;
                player.MediaFailed += (s, e) => lastError = e.Message;

                player.Volume = 150;
                Assert.AreEqual(100, player.Volume, 0.001);
                player.Balance = -150;
                Assert.AreEqual(-100, player.Balance, 0.001);

                player.Load("relative_nonexistent.mp3");
                Assert.IsFalse(player.HasMedia);
                Assert.IsNotNull(lastError);

                lastError = null;
                player.Load("bad|path?.mp3");
                Assert.IsFalse(player.HasMedia);
                Assert.IsNotNull(lastError);

                player.Dispose();
                player.Dispose();
                player.Play();
                player.Pause();
                player.Stop();
                player.Unload();
                player.Load(Path.Combine(_tempDir, "anything.mp3"));
                Assert.IsFalse(player.HasMedia);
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

        [TestMethod]
        public async Task TagLibTrackMetadataService_HandlesMissingCorruptedAndUnsupportedFilesGracefully()
        {
            var service = new TagLibTrackMetadataService();

            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\song.mp3"));
            Assert.IsTrue(service.IsSupportedAudioFile(@"C:\Music\SONG.MP3"));
            Assert.IsFalse(service.IsSupportedAudioFile(@"C:\Music\cover.jpg"));
            Assert.IsFalse(service.IsSupportedAudioFile(null));

            string corruptedMp3 = Path.Combine(_tempDir, "corrupted.mp3");
            File.WriteAllBytes(corruptedMp3, new byte[] { 0x00, 0x01, 0x02, 0x03 });
            string textFile = Path.Combine(_tempDir, "readme.txt");
            File.WriteAllText(textFile, "not audio");
            string missingFile = Path.Combine(_tempDir, "missing.mp3");

            TrackLoadResult filesResult = await service.LoadFromFilesAsync(new[] { corruptedMp3, textFile, missingFile });
            Assert.AreEqual(0, filesResult.Tracks.Count);
            Assert.AreEqual(3, filesResult.Errors.Count);

            TrackLoadResult folderResult = await service.LoadFromFolderAsync(Path.Combine(_tempDir, "missing_folder"));
            Assert.AreEqual(0, folderResult.Tracks.Count);
            Assert.AreEqual(1, folderResult.Errors.Count);
        }

        [TestMethod]
        public void DurationFormatter_FormatsShortAndLongDurationsCorrectly()
        {
            Assert.AreEqual("00:00", DurationFormatter.Format(TimeSpan.FromSeconds(-5)));
            Assert.AreEqual("00:00", DurationFormatter.Format(TimeSpan.Zero));
            Assert.AreEqual("04:09", DurationFormatter.Format(new TimeSpan(0, 4, 9)));
            Assert.AreEqual("01:00:00", DurationFormatter.Format(TimeSpan.FromHours(1)));
            Assert.AreEqual("26:05:07", DurationFormatter.Format(new TimeSpan(26, 5, 7)));
        }
    }
}
