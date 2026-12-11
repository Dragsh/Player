using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Task_2.Models;

namespace Task_2.Services
{
    /// <summary>
    /// XML-хранилище плейлиста, совместимое с форматом ArrayOfTrackItem.
    /// </summary>
    public sealed class XmlPlaylistStorageService : IPlaylistStorageService
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(List<TrackItem>));

        public string DefaultPlaylistPath { get; }

        public XmlPlaylistStorageService(string defaultPlaylistPath = null)
        {
            DefaultPlaylistPath = string.IsNullOrWhiteSpace(defaultPlaylistPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SimpleWinamp",
                    "playListSave.xml")
                : defaultPlaylistPath;
        }

        public async Task SaveAsync(
            IEnumerable<TrackItem> tracks,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Путь к файлу плейлиста не может быть пустым.", nameof(filePath));

            List<TrackItem> snapshot = (tracks ?? Enumerable.Empty<TrackItem>())
                .Where(t => t != null)
                .Select(t => t.CloneForPersistence())
                .ToList();

            byte[] buffer;
            using (var memoryStream = new MemoryStream())
            {
                Serializer.Serialize(memoryStream, snapshot);
                buffer = memoryStream.ToArray();
            }

            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            using (var fs = new FileStream(
                filePath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            {
                await fs.WriteAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
            }
        }

        public async Task<IReadOnlyList<TrackItem>> LoadAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return Array.Empty<TrackItem>();

            var info = new FileInfo(filePath);
            if (info.Length == 0)
                return Array.Empty<TrackItem>();

            byte[] buffer;
            using (var fs = new FileStream(
                filePath,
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

            using (var memoryStream = new MemoryStream(buffer))
            {
                var loaded = Serializer.Deserialize(memoryStream) as List<TrackItem>;
                if (loaded == null)
                    return Array.Empty<TrackItem>();

                foreach (TrackItem item in loaded)
                {
                    if (item != null)
                        item.IsPlaying = false;
                }

                return loaded.Where(t => t != null).ToList();
            }
        }
    }
}
