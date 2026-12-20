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
    /// Сервис хранения авто-закладок позиции воспроизведения для длинных файлов (> 15 минут).
    /// </summary>
    public interface ITrackBookmarkService
    {
        string DefaultBookmarksPath { get; }

        Task<IReadOnlyDictionary<string, TrackBookmark>> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default);

        Task SaveAsync(
            IEnumerable<TrackBookmark> bookmarks,
            string filePath = null,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Атомарное XML-хранилище авто-закладок (%LocalAppData%\SimpleWinamp\bookmarks.xml) с защитой от XXE и LRU-ограничением.
    /// </summary>
    public sealed class XmlTrackBookmarkService : ITrackBookmarkService
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(TrackBookmarkStore));

        public string DefaultBookmarksPath { get; }

        public XmlTrackBookmarkService(string defaultBookmarksPath = null)
        {
            DefaultBookmarksPath = string.IsNullOrWhiteSpace(defaultBookmarksPath)
                ? AppDataPathResolver.ResolveDataFilePath("bookmarks.xml")
                : defaultBookmarksPath;
        }

        public async Task<IReadOnlyDictionary<string, TrackBookmark>> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultBookmarksPath : filePath;
            var empty = new Dictionary<string, TrackBookmark>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(targetPath))
                return empty;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return empty;
            }

            if (!File.Exists(fullPath))
                return empty;

            var info = new FileInfo(fullPath);
            if (info.Length == 0)
                return empty;

            byte[] buffer;
            using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true))
            using (var ms = new MemoryStream())
            {
                await fs.CopyToAsync(ms, 4096, cancellationToken).ConfigureAwait(false);
                buffer = ms.ToArray();
            }

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            TrackBookmarkStore store;
            try
            {
                using (var ms = new MemoryStream(buffer))
                using (XmlReader reader = XmlReader.Create(ms, settings))
                {
                    if (!Serializer.CanDeserialize(reader))
                        return empty;

                    store = Serializer.Deserialize(reader) as TrackBookmarkStore;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException)
            {
                throw new InvalidDataException($"Не удалось прочитать закладки \"{Path.GetFileName(fullPath)}\": файл повреждён.", ex);
            }

            var result = new Dictionary<string, TrackBookmark>(StringComparer.OrdinalIgnoreCase);
            if (store?.Bookmarks != null)
            {
                foreach (TrackBookmark item in store.Bookmarks)
                {
                    if (item == null)
                        continue;

                    string key = TrackBookmark.NormalizePathKey(item.FilePath);
                    if (string.IsNullOrEmpty(key) || item.PositionSeconds <= 0.0 || double.IsNaN(item.PositionSeconds) || double.IsInfinity(item.PositionSeconds))
                        continue;

                    if (item.DurationSeconds > 0.0 && item.DurationSeconds <= TrackBookmark.MinimumTrackDurationSeconds)
                        continue;

                    result[key] = new TrackBookmark(
                        key,
                        item.PositionSeconds,
                        item.DurationSeconds,
                        item.UpdatedUtcTicks > 0 ? new DateTime(item.UpdatedUtcTicks, DateTimeKind.Utc) : DateTime.UtcNow);
                }
            }

            return result;
        }

        public async Task SaveAsync(
            IEnumerable<TrackBookmark> bookmarks,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultBookmarksPath : filePath;
            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("Путь к файлу закладок не может быть пустым.", nameof(targetPath));

            string fullPath = Path.GetFullPath(targetPath);

            var normalizedMap = new Dictionary<string, TrackBookmark>(StringComparer.OrdinalIgnoreCase);
            if (bookmarks != null)
            {
                foreach (TrackBookmark bookmark in bookmarks)
                {
                    if (bookmark == null)
                        continue;

                    string key = TrackBookmark.NormalizePathKey(bookmark.FilePath);
                    if (string.IsNullOrEmpty(key) || bookmark.PositionSeconds <= 0.0)
                        continue;

                    normalizedMap[key] = new TrackBookmark(
                        key,
                        bookmark.PositionSeconds,
                        bookmark.DurationSeconds,
                        bookmark.UpdatedUtcTicks > 0 ? new DateTime(bookmark.UpdatedUtcTicks, DateTimeKind.Utc) : DateTime.UtcNow);
                }
            }

            List<TrackBookmark> capped = normalizedMap.Values
                .OrderByDescending(b => b.UpdatedUtcTicks)
                .Take(TrackBookmark.MaxBookmarks)
                .ToList();

            var store = new TrackBookmarkStore { Bookmarks = capped };
            byte[] buffer;
            using (var ms = new MemoryStream())
            {
                Serializer.Serialize(ms, store);
                buffer = ms.ToArray();
            }

            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await fs.WriteAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                    await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (File.Exists(fullPath))
                {
                    try
                    {
                        File.Replace(tempPath, fullPath, destinationBackupFileName: null);
                    }
                    catch (Exception ex) when (ex is IOException || ex is PlatformNotSupportedException || ex is UnauthorizedAccessException)
                    {
                        File.Copy(tempPath, fullPath, overwrite: true);
                    }
                }
                else
                {
                    File.Move(tempPath, fullPath);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }
    }
}
