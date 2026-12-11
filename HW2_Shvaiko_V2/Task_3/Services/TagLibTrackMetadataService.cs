using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Task_2.Models;

namespace Task_2.Services
{
    /// <summary>
    /// Адаптер чтения ID3-тегов и аудиосвойств через TagLib# вне UI-потока.
    /// </summary>
    public sealed class TagLibTrackMetadataService : ITrackMetadataService
    {
        public Task<TrackLoadResult> LoadFromFilesAsync(
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default)
        {
            List<string> paths = (filePaths ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();

            return Task.Run(() => ReadTracks(paths, cancellationToken), cancellationToken);
        }

        public Task<TrackLoadResult> LoadFromFolderAsync(
            string folderPath,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                {
                    return new TrackLoadResult(
                        Array.Empty<TrackItem>(),
                        new[] { $"Папка не найдена: \"{folderPath}\"." });
                }

                var errors = new List<string>();
                List<string> files = CollectMp3Files(folderPath, errors, cancellationToken);
                TrackLoadResult readResult = ReadTracks(files, cancellationToken);

                if (errors.Count > 0)
                    errors.AddRange(readResult.Errors);
                else
                    errors = readResult.Errors.ToList();

                return new TrackLoadResult(readResult.Tracks, errors);
            }, cancellationToken);
        }

        private static TrackLoadResult ReadTracks(
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken)
        {
            var tracks = new List<TrackItem>();
            var errors = new List<string>();

            foreach (string path in filePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(path))
                {
                    errors.Add($"Файл не найден: \"{path}\".");
                    continue;
                }

                try
                {
                    using (TagLib.File tagFile = TagLib.File.Create(path))
                    {
                        string artist = string.IsNullOrWhiteSpace(tagFile.Tag.FirstAlbumArtist)
                            ? string.Join(", ", tagFile.Tag.Performers ?? Array.Empty<string>())
                            : tagFile.Tag.FirstAlbumArtist;

                        string title = string.IsNullOrWhiteSpace(tagFile.Tag.Title)
                            ? Path.GetFileNameWithoutExtension(path)
                            : tagFile.Tag.Title;

                        string album = tagFile.Tag.Album ?? string.Empty;
                        string duration = tagFile.Properties.Duration.ToString(@"mm\:ss");
                        string bitRate = tagFile.Properties.AudioBitrate.ToString();
                        string khz = (tagFile.Properties.AudioSampleRate / 1000.0).ToString("F1");

                        tracks.Add(new TrackItem(path, artist, album, title, duration, bitRate, khz));
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"\"{Path.GetFileName(path)}\": {ex.Message}");
                }
            }

            return new TrackLoadResult(tracks, errors);
        }

        private static List<string> CollectMp3Files(
            string rootFolder,
            List<string> errors,
            CancellationToken cancellationToken)
        {
            var result = new List<string>();
            var pending = new Stack<string>();
            pending.Push(rootFolder);

            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string currentDir = pending.Pop();

                try
                {
                    result.AddRange(Directory.EnumerateFiles(currentDir, "*.mp3"));

                    foreach (string subDir in Directory.EnumerateDirectories(currentDir))
                        pending.Push(subDir);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                {
                    errors.Add($"\"{currentDir}\": {ex.Message}");
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }
    }
}
