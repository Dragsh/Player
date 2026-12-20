using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Хранилище плейлистов с поддержкой XML (ArrayOfTrackItem), M3U, M3U8, PLS и многовкладочного состояния playlistsState.xml.
    /// Обеспечивает атомарную запись, безопасную десериализацию (XXE-защита), сохранение http/https-потоков и фильтрацию отсутствующих локальных файлов.
    /// </summary>
    public sealed class XmlPlaylistStorageService : IPlaylistStorageService
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(List<TrackItem>));
        private static readonly XmlSerializer TabsSerializer = new XmlSerializer(typeof(PlaylistTabsSnapshot));

        private static readonly string[] SupportedExtensionsArray =
        {
            ".xml",
            ".m3u",
            ".m3u8",
            ".pls"
        };

        private static readonly HashSet<string> SupportedExtensionSet =
            new HashSet<string>(SupportedExtensionsArray, StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<string> SupportedExtensions { get; } =
            Array.AsReadOnly(SupportedExtensionsArray);

        private readonly Func<string, bool> _fileExists;

        public string DefaultPlaylistPath { get; }

        public string DefaultTabsPath { get; }

        public static bool IsSupportedPlaylistExtension(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            try
            {
                string extension = Path.GetExtension(filePath);
                return !string.IsNullOrEmpty(extension) && SupportedExtensionSet.Contains(extension);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public bool IsSupportedPlaylistFile(string filePath) => IsSupportedPlaylistExtension(filePath);

        public XmlPlaylistStorageService(
            string defaultPlaylistPath = null,
            Func<string, bool> fileExists = null,
            string defaultTabsPath = null)
        {
            DefaultPlaylistPath = string.IsNullOrWhiteSpace(defaultPlaylistPath)
                ? AppDataPathResolver.ResolveDataFilePath("playListSave.xml")
                : defaultPlaylistPath;

            if (!string.IsNullOrWhiteSpace(defaultTabsPath))
            {
                DefaultTabsPath = defaultTabsPath;
            }
            else if (!string.IsNullOrWhiteSpace(defaultPlaylistPath))
            {
                string dir = Path.GetDirectoryName(defaultPlaylistPath);
                DefaultTabsPath = !string.IsNullOrWhiteSpace(dir)
                    ? Path.Combine(dir, "playlistsState.xml")
                    : AppDataPathResolver.ResolveDataFilePath("playlistsState.xml");
            }
            else
            {
                DefaultTabsPath = AppDataPathResolver.ResolveDataFilePath("playlistsState.xml");
            }

            _fileExists = fileExists ?? File.Exists;
        }

        public async Task SaveAsync(
            IEnumerable<TrackItem> tracks,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            string fullPath = ValidateAndResolvePath(filePath);

            List<TrackItem> snapshot = (tracks ?? Enumerable.Empty<TrackItem>())
                .Where(t => t != null)
                .Select(t => t.CloneForPersistence())
                .ToList();

            string directory = Path.GetDirectoryName(fullPath);
            byte[] buffer = SerializeByExtension(snapshot, fullPath, directory);

            await WriteBytesAtomicallyAsync(fullPath, buffer, cancellationToken).ConfigureAwait(false);
        }

        public async Task<PlaylistLoadResult> LoadAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return PlaylistLoadResult.NotFound();

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new InvalidDataException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", ex);
            }

            if (!File.Exists(fullPath))
                return PlaylistLoadResult.NotFound();

            var info = new FileInfo(fullPath);
            if (info.Length == 0)
                throw new InvalidDataException($"Файл плейлиста \"{Path.GetFileName(fullPath)}\" пуст или повреждён.");

            byte[] buffer = await ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            List<TrackItem> loaded = DeserializeByExtension(buffer, fullPath);
            List<TrackItem> validTracks = FilterValidTracks(loaded, out List<string> missingPaths);

            return new PlaylistLoadResult(fileExists: true, validTracks, missingPaths);
        }

        public async Task SaveTabsAsync(
            PlaylistTabsSnapshot snapshot,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultTabsPath : filePath;
            string fullPath = ValidateAndResolvePath(targetPath);

            var cleanTabs = new List<PlaylistTabState>();
            if (snapshot?.Tabs != null)
            {
                foreach (PlaylistTabState tab in snapshot.Tabs)
                {
                    if (tab == null)
                        continue;

                    cleanTabs.Add(new PlaylistTabState(tab.Id, tab.Name, tab.Tracks));
                }
            }

            if (cleanTabs.Count == 0)
                cleanTabs.Add(new PlaylistTabState(null, "Основной", Array.Empty<TrackItem>()));

            string activeId = snapshot?.ActiveTabId ?? string.Empty;
            if (!cleanTabs.Any(t => string.Equals(t.Id, activeId, StringComparison.OrdinalIgnoreCase)))
                activeId = cleanTabs[0].Id;

            var normalized = new PlaylistTabsSnapshot(activeId, cleanTabs);
            byte[] buffer;
            using (var memoryStream = new MemoryStream())
            {
                TabsSerializer.Serialize(memoryStream, normalized);
                buffer = memoryStream.ToArray();
            }

            await WriteBytesAtomicallyAsync(fullPath, buffer, cancellationToken).ConfigureAwait(false);
        }

        public async Task<PlaylistTabsLoadResult> LoadTabsAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultTabsPath : filePath;
            if (string.IsNullOrWhiteSpace(targetPath))
                return PlaylistTabsLoadResult.NotFound();

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new InvalidDataException($"Некорректный путь к файлу вкладок плейлистов: \"{targetPath}\".", ex);
            }

            if (!File.Exists(fullPath))
            {
                // Автомиграция: если playlistsState.xml ещё не создан, пробуем импортировать legacy playListSave.xml.
                if (string.IsNullOrWhiteSpace(filePath) && !string.IsNullOrWhiteSpace(DefaultPlaylistPath) && File.Exists(DefaultPlaylistPath))
                {
                    PlaylistLoadResult legacy = await LoadAsync(DefaultPlaylistPath, cancellationToken).ConfigureAwait(false);
                    if (legacy.FileExists)
                    {
                        var migratedTab = new PlaylistTabState("default", "Основной", legacy.Tracks);
                        return new PlaylistTabsLoadResult(
                            fileExists: true,
                            activeTabId: migratedTab.Id,
                            tabs: new[] { migratedTab },
                            missingTrackPaths: legacy.MissingTrackPaths,
                            migratedFromLegacyPlaylist: true);
                    }
                }

                return PlaylistTabsLoadResult.NotFound();
            }

            var info = new FileInfo(fullPath);
            if (info.Length == 0)
                throw new InvalidDataException($"Файл вкладок плейлистов \"{Path.GetFileName(fullPath)}\" пуст или повреждён.");

            byte[] buffer = await ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            PlaylistTabsSnapshot snapshot = DeserializeTabs(buffer, Path.GetFileName(fullPath));

            var loadedTabs = new List<PlaylistTabState>();
            var allMissing = new List<string>();
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (snapshot.Tabs != null)
            {
                int fallbackIndex = 1;
                foreach (PlaylistTabState rawTab in snapshot.Tabs)
                {
                    if (rawTab == null)
                        continue;

                    string id = !string.IsNullOrWhiteSpace(rawTab.Id) ? rawTab.Id.Trim() : Guid.NewGuid().ToString("N");
                    while (!usedIds.Add(id))
                        id = Guid.NewGuid().ToString("N");

                    string name = PlaylistTabState.NormalizeTabName(rawTab.Name, fallbackIndex == 1 ? "Основной" : $"Плейлист {fallbackIndex}");
                    fallbackIndex++;

                    List<TrackItem> validTracks = FilterValidTracks(rawTab.Tracks ?? new List<TrackItem>(), out List<string> tabMissing);
                    allMissing.AddRange(tabMissing);

                    loadedTabs.Add(new PlaylistTabState(id, name, validTracks));
                }
            }

            if (loadedTabs.Count == 0)
                loadedTabs.Add(new PlaylistTabState("default", "Основной", Array.Empty<TrackItem>()));

            string activeTabId = (snapshot.ActiveTabId ?? string.Empty).Trim();
            if (!loadedTabs.Any(t => string.Equals(t.Id, activeTabId, StringComparison.OrdinalIgnoreCase)))
                activeTabId = loadedTabs[0].Id;

            return new PlaylistTabsLoadResult(
                fileExists: true,
                activeTabId: activeTabId,
                tabs: loadedTabs,
                missingTrackPaths: allMissing,
                migratedFromLegacyPlaylist: false);
        }

        private List<TrackItem> FilterValidTracks(List<TrackItem> loaded, out List<string> missingPaths)
        {
            var validTracks = new List<TrackItem>();
            missingPaths = new List<string>();

            foreach (TrackItem item in loaded)
            {
                if (item == null) continue;

                item.IsPlaying = false;
                item.QueuePosition = 0;
                item.NormalizeMetadata();

                if (TrackItem.IsStreamUrl(item.Path) || IsExistingAudioFile(item.Path))
                {
                    validTracks.Add(item);
                }
                else
                {
                    string displayMissing = !string.IsNullOrWhiteSpace(item.Path)
                        ? item.Path
                        : (!string.IsNullOrWhiteSpace(item.Title) ? item.Title : "(путь не указан)");
                    missingPaths.Add(displayMissing);
                }
            }

            return validTracks;
        }

        private bool IsExistingAudioFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            try
            {
                return _fileExists(path);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is IOException)
            {
                return false;
            }
        }

        private static string ValidateAndResolvePath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Путь к файлу плейлиста не может быть пустым.", nameof(filePath));

            try
            {
                if (filePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    throw new ArgumentException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", nameof(filePath));

                string fileNameOnly = Path.GetFileName(filePath);
                if (!string.IsNullOrEmpty(fileNameOnly) && fileNameOnly.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new ArgumentException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", nameof(filePath));

                return Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new ArgumentException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", nameof(filePath), ex);
            }
        }

        private static async Task<byte[]> ReadAllBytesAsync(string fullPath, CancellationToken cancellationToken)
        {
            using (var fs = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true))
            using (var memoryStream = new MemoryStream())
            {
                await fs.CopyToAsync(memoryStream, 4096, cancellationToken).ConfigureAwait(false);
                return memoryStream.ToArray();
            }
        }

        private static async Task WriteBytesAtomicallyAsync(string fullPath, byte[] buffer, CancellationToken cancellationToken)
        {
            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var fs = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    useAsync: true))
                {
                    await fs.WriteAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                    await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                ReplaceFileAtomically(tempPath, fullPath);
            }
            finally
            {
                TryDeleteTempFile(tempPath);
            }
        }

        private static byte[] SerializeByExtension(List<TrackItem> snapshot, string fullPath, string directory)
        {
            string extension = Path.GetExtension(fullPath);
            if (string.Equals(extension, ".m3u8", StringComparison.OrdinalIgnoreCase))
                return M3uPlaylistCodec.Serialize(snapshot, directory, emitUtf8Bom: false);

            if (string.Equals(extension, ".m3u", StringComparison.OrdinalIgnoreCase))
                return M3uPlaylistCodec.Serialize(snapshot, directory, emitUtf8Bom: true);

            if (string.Equals(extension, ".pls", StringComparison.OrdinalIgnoreCase))
                return PlsPlaylistCodec.Serialize(snapshot, directory);

            using (var memoryStream = new MemoryStream())
            {
                Serializer.Serialize(memoryStream, snapshot);
                return memoryStream.ToArray();
            }
        }

        private static List<TrackItem> DeserializeByExtension(byte[] buffer, string fullPath)
        {
            string extension = Path.GetExtension(fullPath);
            if (string.Equals(extension, ".m3u8", StringComparison.OrdinalIgnoreCase))
                return M3uPlaylistCodec.Parse(buffer, fullPath, isUtf8Format: true);

            if (string.Equals(extension, ".m3u", StringComparison.OrdinalIgnoreCase))
                return M3uPlaylistCodec.Parse(buffer, fullPath, isUtf8Format: false);

            if (string.Equals(extension, ".pls", StringComparison.OrdinalIgnoreCase))
                return PlsPlaylistCodec.Parse(buffer, fullPath);

            return DeserializeTracks(buffer, Path.GetFileName(fullPath));
        }

        private static List<TrackItem> DeserializeTracks(byte[] buffer, string fileName)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            try
            {
                using (var memoryStream = new MemoryStream(buffer))
                using (XmlReader reader = XmlReader.Create(memoryStream, settings))
                {
                    if (!Serializer.CanDeserialize(reader))
                        throw new InvalidDataException($"Файл \"{fileName}\" не является корректным плейлистом Simple Winamp.");

                    var loaded = Serializer.Deserialize(reader) as List<TrackItem>;
                    return loaded ?? new List<TrackItem>();
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException)
            {
                throw new InvalidDataException(
                    $"Не удалось прочитать плейлист \"{fileName}\": файл повреждён или имеет неверный формат XML.",
                    ex);
            }
        }

        private static PlaylistTabsSnapshot DeserializeTabs(byte[] buffer, string fileName)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            try
            {
                using (var memoryStream = new MemoryStream(buffer))
                using (XmlReader reader = XmlReader.Create(memoryStream, settings))
                {
                    if (!TabsSerializer.CanDeserialize(reader))
                        throw new InvalidDataException($"Файл \"{fileName}\" не является корректным списком вкладок Simple Winamp.");

                    var loaded = TabsSerializer.Deserialize(reader) as PlaylistTabsSnapshot;
                    return loaded ?? new PlaylistTabsSnapshot();
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException)
            {
                throw new InvalidDataException(
                    $"Не удалось прочитать вкладки плейлистов \"{fileName}\": файл повреждён или имеет неверный формат XML.",
                    ex);
            }
        }

        private static void ReplaceFileAtomically(string tempPath, string destinationPath)
        {
            if (File.Exists(destinationPath))
            {
                try
                {
                    File.Replace(tempPath, destinationPath, destinationBackupFileName: null);
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is PlatformNotSupportedException || ex is UnauthorizedAccessException)
                {
                    File.Copy(tempPath, destinationPath, overwrite: true);
                    return;
                }
            }

            File.Move(tempPath, destinationPath);
        }

        private static void TryDeleteTempFile(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
