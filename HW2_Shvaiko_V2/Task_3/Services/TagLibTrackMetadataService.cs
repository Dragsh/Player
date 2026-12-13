using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Адаптер чтения ID3-тегов и аудиосвойств через TagLib# вне UI-потока.
    /// </summary>
    public sealed class TagLibTrackMetadataService : ITrackMetadataService
    {
        private const string SupportedExtension = ".mp3";

        public bool IsSupportedAudioFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            try
            {
                return string.Equals(Path.GetExtension(filePath), SupportedExtension, StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public Task<TrackLoadResult> LoadFromFilesAsync(
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default)
        {
            List<string> paths = (filePaths ?? Enumerable.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();

            return Task.Run(() => ReadPaths(paths, cancellationToken), cancellationToken);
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

        private TrackLoadResult ReadPaths(
            IEnumerable<string> inputPaths,
            CancellationToken cancellationToken)
        {
            var filesToRead = new List<string>();
            var errors = new List<string>();

            foreach (string path in inputPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (Directory.Exists(path))
                {
                    filesToRead.AddRange(CollectMp3Files(path, errors, cancellationToken));
                }
                else if (File.Exists(path))
                {
                    if (!IsSupportedAudioFile(path))
                    {
                        errors.Add($"Неподдерживаемый формат файла: \"{Path.GetFileName(path)}\".");
                        continue;
                    }

                    filesToRead.Add(path);
                }
                else
                {
                    errors.Add($"Файл не найден: \"{path}\".");
                }
            }

            TrackLoadResult readResult = ReadTracks(filesToRead, cancellationToken);
            if (errors.Count > 0)
                errors.AddRange(readResult.Errors);
            else
                errors = readResult.Errors.ToList();

            return new TrackLoadResult(readResult.Tracks, errors);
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
                        TagLib.Tag tag = tagFile.Tag;
                        TagLib.Properties props = tagFile.Properties;

                        string artist = string.Empty;
                        if (tag != null)
                        {
                            artist = string.IsNullOrWhiteSpace(tag.FirstAlbumArtist)
                                ? string.Join(", ", tag.Performers ?? Array.Empty<string>())
                                : tag.FirstAlbumArtist;
                        }

                        string title = tag == null || string.IsNullOrWhiteSpace(tag.Title)
                            ? Path.GetFileNameWithoutExtension(path)
                            : tag.Title;

                        string album = tag?.Album ?? string.Empty;
                        TimeSpan rawDuration = props?.Duration ?? TimeSpan.Zero;
                        string duration = DurationFormatter.Format(rawDuration);
                        string bitRate = props != null ? props.AudioBitrate.ToString() : "000";
                        string khz = props != null
                            ? (props.AudioSampleRate / 1000.0).ToString("F1")
                            : "00,0";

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
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is SecurityException || ex is IOException)
                {
                    errors.Add($"\"{currentDir}\": {ex.Message}");
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }
    }
}
