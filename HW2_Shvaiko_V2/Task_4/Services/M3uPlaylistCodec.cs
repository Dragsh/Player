using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Кодек чтения и записи стандартных плейлистов M3U / M3U8 (#EXTM3U, #EXTINF, относительные пути и file:// URI).
    /// </summary>
    internal static class M3uPlaylistCodec
    {
        private const string HeaderLine = "#EXTM3U";
        private const string ExtInfPrefix = "#EXTINF:";
        private const double MaxExtInfSeconds = 35999999.0;

        static M3uPlaylistCodec()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        internal static Encoding LegacyAnsiEncoding => GetLegacyAnsiEncoding();

        public static byte[] Serialize(
            IEnumerable<TrackItem> tracks,
            string playlistDirectory,
            bool emitUtf8Bom)
        {
            var sb = new StringBuilder();
            sb.AppendLine(HeaderLine);

            if (tracks != null)
            {
                foreach (TrackItem track in tracks)
                {
                    if (track == null || string.IsNullOrWhiteSpace(track.Path))
                        continue;

                    int durationSeconds = -1;
                    if (!track.IsStream && DurationFormatter.TryParse(track.Duration, out TimeSpan parsed) && parsed > TimeSpan.Zero)
                        durationSeconds = (int)Math.Round(parsed.TotalSeconds, MidpointRounding.AwayFromZero);

                    string displayTitle = SanitizeSingleLine(track.IsStream && !string.IsNullOrWhiteSpace(track.StationName)
                        ? track.StationName
                        : track.DisplayTitle);
                    if (string.IsNullOrEmpty(displayTitle))
                        displayTitle = SanitizeSingleLine(TryGetFileNameWithoutExtension(track.Path));

                    sb.Append(ExtInfPrefix)
                      .Append(durationSeconds.ToString(CultureInfo.InvariantCulture))
                      .Append(',')
                      .AppendLine(displayTitle);

                    string entryPath = MakePortablePath(playlistDirectory, track.Path);
                    sb.AppendLine(entryPath);
                }
            }

            Encoding encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: emitUtf8Bom);
            return encoding.GetBytes(sb.ToString());
        }

        public static List<TrackItem> Parse(byte[] buffer, string playlistFullPath, bool isUtf8Format)
        {
            if (buffer == null || buffer.Length == 0)
                return new List<TrackItem>();

            string content = DecodeText(buffer, isUtf8Format);
            string baseDirectory = Path.GetDirectoryName(playlistFullPath);

            var tracks = new List<TrackItem>();
            string pendingArtist = string.Empty;
            string pendingTitle = string.Empty;
            string pendingDuration = string.Empty;
            bool hasPendingExtInf = false;

            using (var reader = new StringReader(content))
            {
                string rawLine;
                while ((rawLine = reader.ReadLine()) != null)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0)
                        continue;

                    if (line.StartsWith(ExtInfPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        ParseExtInf(line, out pendingDuration, out pendingArtist, out pendingTitle);
                        hasPendingExtInf = true;
                        continue;
                    }

                    if (line[0] == '#')
                        continue;

                    string resolvedPath = ResolveEntryPath(line, baseDirectory);
                    if (string.IsNullOrWhiteSpace(resolvedPath))
                    {
                        hasPendingExtInf = false;
                        continue;
                    }

                    bool isStream = TrackItem.IsStreamUrl(resolvedPath);
                    string artist = !isStream && hasPendingExtInf ? pendingArtist : string.Empty;
                    string rawStreamStation = isStream && hasPendingExtInf
                        ? (!string.IsNullOrWhiteSpace(pendingArtist) && !string.IsNullOrWhiteSpace(pendingTitle)
                            ? $"{pendingArtist} - {pendingTitle}"
                            : (!string.IsNullOrWhiteSpace(pendingTitle) ? pendingTitle : pendingArtist))
                        : string.Empty;
                    string title = isStream
                        ? rawStreamStation
                        : (hasPendingExtInf && !string.IsNullOrWhiteSpace(pendingTitle)
                            ? pendingTitle
                            : TryGetFileNameWithoutExtension(resolvedPath));
                    string duration = isStream
                        ? TrackItem.LiveDurationLabel
                        : (hasPendingExtInf && !string.IsNullOrWhiteSpace(pendingDuration)
                            ? pendingDuration
                            : "00:00");

                    var item = new TrackItem(
                        path: resolvedPath,
                        artist: artist,
                        album: string.Empty,
                        title: title,
                        duration: duration,
                        bitRate: "000",
                        khz: "00,0",
                        stationName: rawStreamStation);
                    item.NormalizeMetadata();
                    tracks.Add(item);

                    hasPendingExtInf = false;
                    pendingArtist = string.Empty;
                    pendingTitle = string.Empty;
                    pendingDuration = string.Empty;
                }
            }

            return tracks;
        }

        private static string DecodeText(byte[] buffer, bool isUtf8Format)
        {
            if (buffer.Length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
                return Encoding.UTF8.GetString(buffer, 3, buffer.Length - 3);

            if (buffer.Length >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
                return Encoding.Unicode.GetString(buffer, 2, buffer.Length - 2);

            if (buffer.Length >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(buffer, 2, buffer.Length - 2);

            if (isUtf8Format)
                return Encoding.UTF8.GetString(buffer);

            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                return strictUtf8.GetString(buffer);
            }
            catch (DecoderFallbackException)
            {
                return GetLegacyAnsiEncoding().GetString(buffer);
            }
        }

        private static Encoding GetLegacyAnsiEncoding()
        {
            try
            {
                int ansiCodePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                if (ansiCodePage > 0)
                    return Encoding.GetEncoding(ansiCodePage);
            }
            catch
            {
            }

            try
            {
                return Encoding.GetEncoding(1251);
            }
            catch
            {
                return Encoding.UTF8;
            }
        }

        private static void ParseExtInf(string line, out string durationText, out string artist, out string title)
        {
            durationText = string.Empty;
            artist = string.Empty;
            title = string.Empty;

            string payload = line.Substring(ExtInfPrefix.Length);
            int commaIndex = payload.IndexOf(',');
            string durationPart = commaIndex >= 0 ? payload.Substring(0, commaIndex).Trim() : payload.Trim();
            string titlePart = commaIndex >= 0 ? payload.Substring(commaIndex + 1).Trim() : string.Empty;

            // В некоторых расширенных M3U перед запятой встречаются атрибуты (например "215 tvg-name=..."); берём первый токен.
            int spaceIndex = durationPart.IndexOf(' ');
            if (spaceIndex > 0)
                durationPart = durationPart.Substring(0, spaceIndex);

            if (double.TryParse(durationPart, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) &&
                !double.IsNaN(seconds) &&
                !double.IsInfinity(seconds) &&
                seconds > 0 &&
                seconds <= MaxExtInfSeconds)
            {
                durationText = DurationFormatter.Format(TimeSpan.FromSeconds(Math.Round(seconds, MidpointRounding.AwayFromZero)));
            }

            if (string.IsNullOrWhiteSpace(titlePart))
                return;

            int separatorIndex = titlePart.IndexOf(" - ", StringComparison.Ordinal);
            if (separatorIndex > 0)
            {
                artist = titlePart.Substring(0, separatorIndex).Trim();
                title = titlePart.Substring(separatorIndex + 3).Trim();
            }
            else
            {
                title = titlePart;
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
                // Сетевые потоки (http/https) возвращаем как есть — фильтр существования корректно отсеет их без падения.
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
            if (string.IsNullOrWhiteSpace(playlistDirectory) || string.IsNullOrWhiteSpace(trackPath) || TrackItem.IsStreamUrl(trackPath))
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

        private static string TryGetFileNameWithoutExtension(string path)
        {
            try
            {
                return Path.GetFileNameWithoutExtension(path) ?? string.Empty;
            }
            catch (ArgumentException)
            {
                return path ?? string.Empty;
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
