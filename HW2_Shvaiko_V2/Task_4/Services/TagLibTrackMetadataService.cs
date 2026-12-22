using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using Task_4.Models;
using Task_4.Properties;

namespace Task_4.Services
{
    /// <summary>
    /// Адаптер чтения тегов, обложек альбомов и аудиосвойств через TagLib# вне UI-потока.
    /// Является единой точкой истины для поддерживаемых аудиоформатов.
    /// </summary>
    public sealed class TagLibTrackMetadataService : ITrackMetadataService
    {
        private const int MaxCoverArtBytes = 10 * 1024 * 1024;

        private static readonly string[] SupportedExtensionsArray =
        {
            ".mp3",
            ".wav",
            ".flac",
            ".m4a",
            ".ogg",
            ".opus",
            ".aiff",
            ".aif"
        };

        private static readonly string[] FolderCoverBaseNames =
        {
            "cover",
            "folder",
            "front"
        };

        private static readonly string[] FolderCoverExtensions =
        {
            ".jpg",
            ".jpeg",
            ".png"
        };

        private static readonly HashSet<string> SupportedExtensionSet =
            new HashSet<string>(SupportedExtensionsArray, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Единый список поддерживаемых расширений аудиофайлов (совместим с TagLib#, NAudio AudioFileReader, NAudio.Vorbis и Concentus).
        /// </summary>
        public static IReadOnlyList<string> SupportedExtensions { get; } =
            Array.AsReadOnly(SupportedExtensionsArray);

        /// <summary>
        /// Формирует строку фильтра для OpenFileDialog из единого списка SupportedExtensions.
        /// </summary>
        public static string BuildAudioFilesDialogFilter()
        {
            string patterns = string.Join(";", SupportedExtensionsArray.Select(ext => "*" + ext));
            string audioLabel = string.IsNullOrWhiteSpace(Resources.AudioFilesFilterLabel)
                ? "Аудиофайлы"
                : Resources.AudioFilesFilterLabel;
            string allLabel = string.IsNullOrWhiteSpace(Resources.AllFilesFilterLabel)
                ? "Все файлы"
                : Resources.AllFilesFilterLabel;

            return $"{audioLabel} ({patterns})|{patterns}|{allLabel} (*.*)|*.*";
        }

        public static bool IsSupportedAudioExtension(string filePath)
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

        public bool IsSupportedAudioFile(string filePath) => IsSupportedAudioExtension(filePath);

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
                List<string> files = CollectAudioFiles(folderPath, errors, cancellationToken);
                TrackLoadResult readResult = ReadTracks(files, cancellationToken);

                if (errors.Count > 0)
                    errors.AddRange(readResult.Errors);
                else
                    errors = readResult.Errors.ToList();

                return new TrackLoadResult(readResult.Tracks, errors);
            }, cancellationToken);
        }

        public Task<TrackDetails> LoadTrackDetailsAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() => ReadTrackDetails(filePath, cancellationToken), cancellationToken);
        }

        public Task<ReplayGainInfo> LoadReplayGainAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() => ReadReplayGain(filePath, cancellationToken), cancellationToken);
        }

        public Task<TrackTagEditData> SaveTrackTagsAsync(
            string filePath,
            TrackTagEditData tags,
            CancellationToken cancellationToken = default)
        {
            if (tags == null)
                throw new ArgumentNullException(nameof(tags));

            return Task.Run(() => WriteTrackTags(filePath, tags, cancellationToken), cancellationToken);
        }

        private static TrackTagEditData WriteTrackTags(
            string filePath,
            TrackTagEditData tags,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    string.Format(Resources.TagEditorFileNotFoundMessageFormat, filePath),
                    filePath);
            }

            if (!IsSupportedAudioExtension(filePath))
            {
                throw new NotSupportedException(
                    string.Format(Resources.TagEditorUnsupportedFormatMessageFormat, Path.GetFileName(filePath)));
            }

            if (!TrackTagEditData.TryValidateYear(tags.Year, out uint parsedYear))
                throw new ArgumentException(Resources.TagEditorInvalidYearMessage, nameof(tags));

            FileAttributes attributes = File.GetAttributes(filePath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                throw new UnauthorizedAccessException(
                    string.Format(Resources.TagEditorFileReadOnlyMessageFormat, Path.GetFileName(filePath)));
            }

            TrackTagEditData normalized = tags.Normalize();
            string[] artists = TrackTagEditData.SplitMultiValueTag(normalized.Artist);
            string[] genres = TrackTagEditData.SplitMultiValueTag(normalized.Genre);

            cancellationToken.ThrowIfCancellationRequested();

            using (TagLib.File tagFile = TagLib.File.Create(filePath))
            {
                TagLib.Tag tag = tagFile.Tag;
                if (tag == null)
                {
                    throw new InvalidOperationException(
                        string.Format(Resources.TagEditorUnsupportedFormatMessageFormat, Path.GetFileName(filePath)));
                }

                tag.Title = string.IsNullOrWhiteSpace(normalized.Title) ? null : normalized.Title;
                tag.Performers = artists;
                tag.AlbumArtists = artists;
                tag.Album = string.IsNullOrWhiteSpace(normalized.Album) ? null : normalized.Album;
                tag.Year = parsedYear;
                tag.Genres = genres;

                tagFile.Save();
            }

            return new TrackTagEditData(
                filePath,
                normalized.Title,
                normalized.Artist,
                normalized.Album,
                normalized.Year,
                normalized.Genre,
                normalized.FormatSummary);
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
                    filesToRead.AddRange(CollectAudioFiles(path, errors, cancellationToken));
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
                            artist = JoinNonEmptyTagValues(tag.Performers);
                            if (string.IsNullOrWhiteSpace(artist))
                                artist = JoinNonEmptyTagValues(tag.AlbumArtists);
                        }

                        string title = tag == null || string.IsNullOrWhiteSpace(tag.Title)
                            ? Path.GetFileNameWithoutExtension(path)
                            : tag.Title;

                        string album = tag?.Album ?? string.Empty;
                        string year = ExtractYear(tag);
                        string genre = ExtractGenre(tag);
                        TimeSpan rawDuration = props?.Duration ?? TimeSpan.Zero;
                        string duration = DurationFormatter.Format(rawDuration);
                        string bitRate = props != null && props.AudioBitrate > 0
                            ? props.AudioBitrate.ToString()
                            : "000";
                        string khz = props != null && props.AudioSampleRate > 0
                            ? (props.AudioSampleRate / 1000.0).ToString("F1")
                            : "00,0";

                        var trackItem = new TrackItem(path, artist, album, title, duration, bitRate, khz, year, genre);
                        ReplayGainInfo replayGain = ExtractReplayGain(tagFile);
                        if (replayGain.HasAnyData)
                            trackItem.ApplyReplayGainInfo(replayGain);

                        tracks.Add(trackItem);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"\"{Path.GetFileName(path)}\": {ex.Message}");
                }
            }

            return new TrackLoadResult(tracks, errors);
        }

        private static TrackDetails ReadTrackDetails(
            string filePath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return TrackDetails.Empty;

            byte[] imageBytes = null;
            string mimeType = string.Empty;
            string album = string.Empty;
            string year = string.Empty;
            string genre = string.Empty;

            try
            {
                using (TagLib.File tagFile = TagLib.File.Create(filePath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    TagLib.Tag tag = tagFile.Tag;
                    if (tag != null)
                    {
                        album = tag.Album ?? string.Empty;
                        year = ExtractYear(tag);
                        genre = ExtractGenre(tag);

                        TagLib.IPicture selectedPicture = SelectCoverPicture(tag.Pictures);
                        byte[] embeddedBytes = selectedPicture?.Data?.Data;
                        if (IsValidCoverImageBytes(embeddedBytes))
                        {
                            imageBytes = embeddedBytes;
                            mimeType = selectedPicture.MimeType ?? string.Empty;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Даже если теги не прочитались (например, нестандартный контейнер), пробуем фолбэк обложки в папке трека.
            }

            if (imageBytes == null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (TryLoadFolderCoverArt(filePath, out byte[] folderBytes, out string folderMimeType))
                {
                    imageBytes = folderBytes;
                    mimeType = folderMimeType;
                }
            }

            if (imageBytes == null &&
                string.IsNullOrWhiteSpace(album) &&
                string.IsNullOrWhiteSpace(year) &&
                string.IsNullOrWhiteSpace(genre))
            {
                return TrackDetails.Empty;
            }

            return new TrackDetails(
                coverArtBytes: imageBytes,
                coverArtMimeType: mimeType,
                album: album,
                year: year,
                genre: genre);
        }

        private static ReplayGainInfo ReadReplayGain(
            string filePath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(filePath) || TrackItem.IsStreamUrl(filePath) || !File.Exists(filePath))
                return ReplayGainInfo.Empty;

            try
            {
                using (TagLib.File tagFile = TagLib.File.Create(filePath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return ExtractReplayGain(tagFile);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return ReplayGainInfo.Empty;
            }
        }

        internal static ReplayGainInfo ExtractReplayGain(TagLib.File tagFile)
        {
            if (tagFile == null)
                return ReplayGainInfo.Empty;

            double? trackGain = null;
            double? trackPeak = null;
            double? albumGain = null;
            double? albumPeak = null;

            TagLib.Tag tag = tagFile.Tag;
            if (tag != null)
            {
                if (!double.IsNaN(tag.ReplayGainTrackGain) && !double.IsInfinity(tag.ReplayGainTrackGain))
                    trackGain = tag.ReplayGainTrackGain;
                if (!double.IsNaN(tag.ReplayGainTrackPeak) && !double.IsInfinity(tag.ReplayGainTrackPeak) && tag.ReplayGainTrackPeak > 0)
                    trackPeak = tag.ReplayGainTrackPeak;
                if (!double.IsNaN(tag.ReplayGainAlbumGain) && !double.IsInfinity(tag.ReplayGainAlbumGain))
                    albumGain = tag.ReplayGainAlbumGain;
                if (!double.IsNaN(tag.ReplayGainAlbumPeak) && !double.IsInfinity(tag.ReplayGainAlbumPeak) && tag.ReplayGainAlbumPeak > 0)
                    albumPeak = tag.ReplayGainAlbumPeak;
            }

            // Фолбэк для Xiph / Vorbis / Opus (включая R128_TRACK_GAIN / R128_ALBUM_GAIN).
            try
            {
                if (tagFile.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
                {
                    TryApplyXiphReplayGain(xiph, ref trackGain, ref trackPeak, ref albumGain, ref albumPeak);
                }
            }
            catch
            {
            }

            // Фолбэк для ID3v2 TXXX-фреймов (используются foobar2000/MP3Gain/MusicBrainz).
            if (!trackGain.HasValue || !trackPeak.HasValue || !albumGain.HasValue || !albumPeak.HasValue)
            {
                try
                {
                    if (tagFile.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3v2)
                    {
                        foreach (TagLib.Id3v2.Frame frame in id3v2.GetFrames("TXXX"))
                        {
                            if (!(frame is TagLib.Id3v2.UserTextInformationFrame txxx))
                                continue;

                            string desc = (txxx.Description ?? string.Empty).Trim();
                            string val = txxx.Text != null && txxx.Text.Length > 0 ? txxx.Text[0] : null;
                            if (string.IsNullOrWhiteSpace(val))
                                continue;

                            ApplyKeyValueReplayGain(desc, val, ref trackGain, ref trackPeak, ref albumGain, ref albumPeak);
                        }
                    }
                }
                catch
                {
                }
            }

            return new ReplayGainInfo(trackGain, trackPeak, albumGain, albumPeak);
        }

        private static void TryApplyXiphReplayGain(
            TagLib.Ogg.XiphComment xiph,
            ref double? trackGain,
            ref double? trackPeak,
            ref double? albumGain,
            ref double? albumPeak)
        {
            string[] rgKeys =
            {
                "REPLAYGAIN_TRACK_GAIN",
                "REPLAYGAIN_TRACK_PEAK",
                "REPLAYGAIN_ALBUM_GAIN",
                "REPLAYGAIN_ALBUM_PEAK"
            };

            foreach (string key in rgKeys)
            {
                string val = xiph.GetFirstField(key);
                if (!string.IsNullOrWhiteSpace(val))
                    ApplyKeyValueReplayGain(key, val, ref trackGain, ref trackPeak, ref albumGain, ref albumPeak);
            }

            if (!trackGain.HasValue)
            {
                string r128Track = xiph.GetFirstField("R128_TRACK_GAIN");
                if (ReplayGainInfo.TryParseR128GainToReplayGainDb(r128Track, out double convertedTrack))
                    trackGain = convertedTrack;
            }

            if (!albumGain.HasValue)
            {
                string r128Album = xiph.GetFirstField("R128_ALBUM_GAIN");
                if (ReplayGainInfo.TryParseR128GainToReplayGainDb(r128Album, out double convertedAlbum))
                    albumGain = convertedAlbum;
            }
        }

        private static void ApplyKeyValueReplayGain(
            string key,
            string rawValue,
            ref double? trackGain,
            ref double? trackPeak,
            ref double? albumGain,
            ref double? albumPeak)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(rawValue))
                return;

            if (!trackGain.HasValue && string.Equals(key, "REPLAYGAIN_TRACK_GAIN", StringComparison.OrdinalIgnoreCase))
            {
                if (ReplayGainInfo.TryParseGainDb(rawValue, out double parsed))
                    trackGain = parsed;
            }
            else if (!trackPeak.HasValue && string.Equals(key, "REPLAYGAIN_TRACK_PEAK", StringComparison.OrdinalIgnoreCase))
            {
                if (ReplayGainInfo.TryParsePeak(rawValue, out double parsed))
                    trackPeak = parsed;
            }
            else if (!albumGain.HasValue && string.Equals(key, "REPLAYGAIN_ALBUM_GAIN", StringComparison.OrdinalIgnoreCase))
            {
                if (ReplayGainInfo.TryParseGainDb(rawValue, out double parsed))
                    albumGain = parsed;
            }
            else if (!albumPeak.HasValue && string.Equals(key, "REPLAYGAIN_ALBUM_PEAK", StringComparison.OrdinalIgnoreCase))
            {
                if (ReplayGainInfo.TryParsePeak(rawValue, out double parsed))
                    albumPeak = parsed;
            }
        }

        private static TagLib.IPicture SelectCoverPicture(TagLib.IPicture[] pictures)
        {
            if (pictures == null || pictures.Length == 0)
                return null;

            TagLib.IPicture fallback = null;
            foreach (TagLib.IPicture picture in pictures)
            {
                byte[] data = picture?.Data?.Data;
                if (!IsValidCoverImageBytes(data))
                    continue;

                if (picture.Type == TagLib.PictureType.FrontCover)
                    return picture;

                if (fallback == null)
                    fallback = picture;
            }

            return fallback;
        }

        internal static bool TryLoadFolderCoverArt(string trackFilePath, out byte[] imageBytes, out string mimeType)
        {
            imageBytes = null;
            mimeType = string.Empty;

            if (string.IsNullOrWhiteSpace(trackFilePath))
                return false;

            string directory;
            try
            {
                directory = Path.GetDirectoryName(trackFilePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return false;

            foreach (string baseName in FolderCoverBaseNames)
            {
                foreach (string ext in FolderCoverExtensions)
                {
                    string candidatePath = Path.Combine(directory, baseName + ext);
                    try
                    {
                        if (!File.Exists(candidatePath))
                            continue;

                        var info = new FileInfo(candidatePath);
                        if (info.Length <= 0 || info.Length > MaxCoverArtBytes)
                            continue;

                        byte[] bytes = File.ReadAllBytes(candidatePath);
                        if (!IsValidCoverImageBytes(bytes))
                            continue;

                        imageBytes = bytes;
                        mimeType = GetImageMimeType(ext, bytes);
                        return true;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
                    {
                    }
                }
            }

            return false;
        }

        internal static bool IsValidCoverImageBytes(byte[] data)
        {
            if (data == null || data.Length < 4 || data.Length > MaxCoverArtBytes)
                return false;

            // JPEG: FF D8 FF
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
                return true;

            // PNG: 89 50 4E 47 0D 0A 1A 0A
            if (data.Length >= 8 &&
                data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
                data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
                return true;

            // GIF: GIF8
            if (data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38)
                return true;

            // BMP: BM
            if (data[0] == 0x42 && data[1] == 0x4D)
                return true;

            // WebP: RIFF....WEBP
            if (data.Length >= 12 &&
                data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46 &&
                data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50)
                return true;

            return false;
        }

        private static string GetImageMimeType(string extension, byte[] data)
        {
            if (data != null && data.Length >= 8 &&
                data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
                return "image/png";

            if (data != null && data.Length >= 3 &&
                data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
                return "image/jpeg";

            return string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase)
                ? "image/png"
                : "image/jpeg";
        }

        private static string ExtractYear(TagLib.Tag tag) =>
            tag != null && tag.Year > 0 ? tag.Year.ToString() : string.Empty;

        private static string JoinNonEmptyTagValues(string[] values)
        {
            if (values == null || values.Length == 0)
                return string.Empty;

            return string.Join(", ", values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim()));
        }

        private static string ExtractGenre(TagLib.Tag tag)
        {
            if (tag == null || tag.Genres == null || tag.Genres.Length == 0)
                return string.Empty;

            return string.Join(", ", tag.Genres
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Select(g => g.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }

        private static List<string> CollectAudioFiles(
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
                    foreach (string file in Directory.EnumerateFiles(currentDir))
                    {
                        if (IsSupportedAudioExtension(file))
                            result.Add(file);
                    }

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
