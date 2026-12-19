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
    /// Хранилище плейлиста с поддержкой XML (ArrayOfTrackItem), M3U и M3U8.
    /// Обеспечивает атомарную запись, безопасную десериализацию (XXE-защита) и фильтрацию отсутствующих файлов.
    /// </summary>
    public sealed class XmlPlaylistStorageService : IPlaylistStorageService
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(List<TrackItem>));

        private static readonly string[] SupportedExtensionsArray =
        {
            ".xml",
            ".m3u",
            ".m3u8"
        };

        private static readonly HashSet<string> SupportedExtensionSet =
            new HashSet<string>(SupportedExtensionsArray, StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyList<string> SupportedExtensions { get; } =
            Array.AsReadOnly(SupportedExtensionsArray);

        private readonly Func<string, bool> _fileExists;

        public string DefaultPlaylistPath { get; }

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

        public XmlPlaylistStorageService(string defaultPlaylistPath = null, Func<string, bool> fileExists = null)
        {
            DefaultPlaylistPath = string.IsNullOrWhiteSpace(defaultPlaylistPath)
                ? AppDataPathResolver.ResolveDataFilePath("playListSave.xml")
                : defaultPlaylistPath;
            _fileExists = fileExists ?? File.Exists;
        }

        public async Task SaveAsync(
            IEnumerable<TrackItem> tracks,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Путь к файлу плейлиста не может быть пустым.", nameof(filePath));

            string fullPath;
            try
            {
                if (filePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    throw new ArgumentException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", nameof(filePath));

                string fileNameOnly = Path.GetFileName(filePath);
                if (!string.IsNullOrEmpty(fileNameOnly) && fileNameOnly.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new ArgumentException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", nameof(filePath));

                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new ArgumentException($"Некорректный путь к файлу плейлиста: \"{filePath}\".", nameof(filePath), ex);
            }

            List<TrackItem> snapshot = (tracks ?? Enumerable.Empty<TrackItem>())
                .Where(t => t != null)
                .Select(t => t.CloneForPersistence())
                .ToList();

            string directory = Path.GetDirectoryName(fullPath);
            byte[] buffer = SerializeByExtension(snapshot, fullPath, directory);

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

            byte[] buffer;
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
                buffer = memoryStream.ToArray();
            }

            List<TrackItem> loaded = DeserializeByExtension(buffer, fullPath);
            var validTracks = new List<TrackItem>();
            var missingPaths = new List<string>();

            foreach (TrackItem item in loaded)
            {
                if (item == null) continue;

                item.IsPlaying = false;
                item.NormalizeMetadata();

                if (IsExistingAudioFile(item.Path))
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

            return new PlaylistLoadResult(fileExists: true, validTracks, missingPaths);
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

        private static byte[] SerializeByExtension(List<TrackItem> snapshot, string fullPath, string directory)
        {
            string extension = Path.GetExtension(fullPath);
            if (string.Equals(extension, ".m3u8", StringComparison.OrdinalIgnoreCase))
                return M3uPlaylistCodec.Serialize(snapshot, directory, emitUtf8Bom: false);

            if (string.Equals(extension, ".m3u", StringComparison.OrdinalIgnoreCase))
                return M3uPlaylistCodec.Serialize(snapshot, directory, emitUtf8Bom: true);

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
