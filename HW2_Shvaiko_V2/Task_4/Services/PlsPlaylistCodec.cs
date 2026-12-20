using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Кодек чтения и записи стандартных плейлистов PLS (SHOUTcast / Winamp v2: FileN=, TitleN=, LengthN=).
    /// Поддерживает как локальные файлы, так и интернет-радиопотоки (http/https).
    /// </summary>
    internal static class PlsPlaylistCodec
    {
        public static byte[] Serialize(IEnumerable<TrackItem> tracks, string playlistDirectory)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[playlist]");

            var items = (tracks ?? Enumerable.Empty<TrackItem>())
                .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Path))
                .ToList();

            for (int i = 0; i < items.Count; i++)
            {
                TrackItem track = items[i];
                int index = i + 1;
                string entryPath = MakePortablePath(playlistDirectory, track.Path);
                string title = SanitizeSingleLine(track.IsStream && !string.IsNullOrWhiteSpace(track.StationName)
                    ? track.StationName
                    : track.DisplayTitle);
                int length = -1;
                if (!track.IsStream && DurationFormatter.TryParse(track.Duration, out TimeSpan parsed) && parsed > TimeSpan.Zero)
                    length = (int)Math.Round(parsed.TotalSeconds, MidpointRounding.AwayFromZero);

                sb.Append("File").Append(index.ToString(CultureInfo.InvariantCulture)).Append('=').AppendLine(entryPath);
                if (!string.IsNullOrEmpty(title))
                    sb.Append("Title").Append(index.ToString(CultureInfo.InvariantCulture)).Append('=').AppendLine(title);
                sb.Append("Length").Append(index.ToString(CultureInfo.InvariantCulture)).Append('=').AppendLine(length.ToString(CultureInfo.InvariantCulture));
            }

            sb.Append("NumberOfEntries=").AppendLine(items.Count.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Version=2");

            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(sb.ToString());
        }

        public static List<TrackItem> Parse(byte[] buffer, string playlistFullPath)
        {
            if (buffer == null || buffer.Length == 0)
                return new List<TrackItem>();

            string content = DecodeText(buffer);
            string baseDirectory = Path.GetDirectoryName(playlistFullPath);

            var files = new SortedDictionary<int, string>();
            var titles = new Dictionary<int, string>();
            var lengths = new Dictionary<int, int>();

            using (var reader = new StringReader(content))
            {
                string rawLine;
                while ((rawLine = reader.ReadLine()) != null)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[')
                        continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    string key = line.Substring(0, eq).Trim();
                    string value = line.Substring(eq + 1).Trim();
                    if (value.Length == 0)
                        continue;

                    if (TryParseIndexedKey(key, "File", out int fileIdx))
                    {
                        files[fileIdx] = value;
                    }
                    else if (TryParseIndexedKey(key, "Title", out int titleIdx))
                    {
                        titles[titleIdx] = value;
                    }
                    else if (TryParseIndexedKey(key, "Length", out int lengthIdx) &&
                             int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
                    {
                        lengths[lengthIdx] = seconds;
                    }
                }
            }

            var result = new List<TrackItem>();
            foreach (KeyValuePair<int, string> pair in files)
            {
                string resolvedPath = ResolveEntryPath(pair.Value, baseDirectory);
                if (string.IsNullOrWhiteSpace(resolvedPath))
                    continue;

                bool isStream = TrackItem.IsStreamUrl(resolvedPath);
                titles.TryGetValue(pair.Key, out string rawTitle);
                lengths.TryGetValue(pair.Key, out int rawSeconds);

                string artist = string.Empty;
                string title = rawTitle ?? string.Empty;
                string stationName = string.Empty;

                if (isStream)
                {
                    stationName = title;
                }
                else if (!string.IsNullOrWhiteSpace(rawTitle))
                {
                    int sep = rawTitle.IndexOf(" - ", StringComparison.Ordinal);
                    if (sep > 0)
                    {
                        artist = rawTitle.Substring(0, sep).Trim();
                        title = rawTitle.Substring(sep + 3).Trim();
                    }
                }

                string duration = isStream
                    ? TrackItem.LiveDurationLabel
                    : (rawSeconds > 0
                        ? DurationFormatter.Format(TimeSpan.FromSeconds(rawSeconds))
                        : "00:00");

                var item = new TrackItem(
                    path: resolvedPath,
                    artist: artist,
                    album: string.Empty,
                    title: title,
                    duration: duration,
                    bitRate: "000",
                    khz: "00,0",
                    stationName: stationName);
                item.NormalizeMetadata();
                result.Add(item);
            }

            return result;
        }

        private static bool TryParseIndexedKey(string key, string prefix, out int index)
        {
            index = 0;
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || key.Length <= prefix.Length)
                return false;

            string suffix = key.Substring(prefix.Length);
            return int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index > 0;
        }

        private static string DecodeText(byte[] buffer)
        {
            if (buffer.Length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
                return Encoding.UTF8.GetString(buffer, 3, buffer.Length - 3);

            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                return strictUtf8.GetString(buffer);
            }
            catch (DecoderFallbackException)
            {
                return M3uPlaylistCodec.LegacyAnsiEncoding.GetString(buffer);
            }
        }

        private static string ResolveEntryPath(string entry, string baseDirectory)
        {
            string cleaned = entry.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(cleaned))
                return string.Empty;

            if (cleaned.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(cleaned, UriKind.Absolute, out Uri fileUri) && fileUri.IsFile)
                    cleaned = fileUri.LocalPath;
            }
            else if (cleaned.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                return cleaned;
            }

            try
            {
                string normalized = cleaned.Replace('/', Path.DirectorySeparatorChar);
                if (!Path.IsPathRooted(normalized) && !string.IsNullOrWhiteSpace(baseDirectory))
                    return Path.GetFullPath(Path.Combine(baseDirectory, normalized));

                return Path.GetFullPath(normalized);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return cleaned;
            }
        }

        private static string MakePortablePath(string playlistDirectory, string trackPath)
        {
            if (string.IsNullOrWhiteSpace(trackPath) || TrackItem.IsStreamUrl(trackPath) || string.IsNullOrWhiteSpace(playlistDirectory))
                return trackPath ?? string.Empty;

            try
            {
                string fullBase = Path.GetFullPath(playlistDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string fullTrack = Path.GetFullPath(trackPath);

                if (fullTrack.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase))
                    return fullTrack.Substring(fullBase.Length);

                return fullTrack;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return trackPath;
            }
        }

        private static string SanitizeSingleLine(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            return value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
