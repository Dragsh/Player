using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Services;

namespace Task_4.Tests
{
    [TestClass]
    public class AppDataPathResolverTests
    {
        private string _tempRoot;
        private string _baseDir;
        private string _localAppDataDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "SimpleWinampPathResolver_" + Guid.NewGuid().ToString("N"));
            _baseDir = Path.Combine(_tempRoot, "app");
            _localAppDataDir = Path.Combine(_tempRoot, "localappdata");
            Directory.CreateDirectory(_baseDir);
            Directory.CreateDirectory(_localAppDataDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }

        [TestMethod]
        public void ResolveDataDirectory_DefaultsToLocalAppDataSimpleWinamp_WhenNotPortable()
        {
            Assert.IsFalse(AppDataPathResolver.IsPortableMode(_baseDir));

            string expectedDataDir = Path.Combine(_localAppDataDir, AppDataPathResolver.DefaultAppFolderName);
            Assert.AreEqual(expectedDataDir, AppDataPathResolver.ResolveDataDirectory(_baseDir, _localAppDataDir));
            Assert.AreEqual(
                Path.Combine(expectedDataDir, "playListSave.xml"),
                AppDataPathResolver.ResolveDataFilePath("playListSave.xml", _baseDir, _localAppDataDir));
            Assert.AreEqual(
                Path.Combine(expectedDataDir, AppDataPathResolver.LogsFolderName),
                AppDataPathResolver.ResolveLogsDirectory(_baseDir, _localAppDataDir));
        }

        [TestMethod]
        public void ResolveDataDirectory_UsesLocalDataFolder_WhenPortableMarkerFileExists()
        {
            string markerPath = Path.Combine(_baseDir, AppDataPathResolver.PortableMarkerFileName);
            File.WriteAllText(markerPath, string.Empty);

            Assert.IsTrue(AppDataPathResolver.IsPortableMode(_baseDir));

            string expectedDataDir = Path.Combine(_baseDir, AppDataPathResolver.PortableDataFolderName);
            Assert.AreEqual(expectedDataDir, AppDataPathResolver.ResolveDataDirectory(_baseDir, _localAppDataDir));
            Assert.AreEqual(
                Path.Combine(expectedDataDir, "sessionState.xml"),
                AppDataPathResolver.ResolveDataFilePath("sessionState.xml", _baseDir, _localAppDataDir));
            Assert.AreEqual(
                Path.Combine(expectedDataDir, AppDataPathResolver.LogsFolderName),
                AppDataPathResolver.ResolveLogsDirectory(_baseDir, _localAppDataDir));
        }

        [TestMethod]
        public void ResolveDataDirectory_UsesLocalDataFolder_WhenDataDirectoryExists()
        {
            string dataDir = Path.Combine(_baseDir, AppDataPathResolver.PortableDataFolderName);
            Directory.CreateDirectory(dataDir);

            Assert.IsTrue(AppDataPathResolver.IsPortableMode(_baseDir));
            Assert.AreEqual(dataDir, AppDataPathResolver.ResolveDataDirectory(_baseDir, _localAppDataDir));
            Assert.AreEqual(
                Path.Combine(dataDir, "equalizerSettings.xml"),
                AppDataPathResolver.ResolveDataFilePath("equalizerSettings.xml", _baseDir, _localAppDataDir));
        }

        [TestMethod]
        public void ResolveDataFilePath_ThrowsOnBlankFileName()
        {
            Assert.ThrowsException<ArgumentException>(() =>
                AppDataPathResolver.ResolveDataFilePath("   ", _baseDir, _localAppDataDir));
        }
    }
}
