using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Task_3.Models
{
    /// <summary>
    /// Неизменяемый DTO редактируемых тегов трека (название, исполнитель, альбом, год, жанр).
    /// </summary>
    public sealed class TrackTagEditData
    {
        public const uint MinValidYear = 1;
        public const uint MaxValidYear = 9999;

        public TrackTagEditData(
            string filePath,
            string title,
            string artist,
            string album,
            string year,
            string genre,
            string formatSummary = null)
        {
            FilePath = (filePath ?? string.Empty).Trim();
            Title = (title ?? string.Empty).Trim();
            Artist = (artist ?? string.Empty).Trim();
            Album = (album ?? string.Empty).Trim();
            Year = (year ?? string.Empty).Trim();
            Genre = (genre ?? string.Empty).Trim();
            FormatSummary = (formatSummary ?? string.Empty).Trim();
        }

        public string FilePath { get; }

        public string FileName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(FilePath))
                    return string.Empty;

                try
                {
                    return Path.GetFileName(FilePath);
                }
                catch (ArgumentException)
                {
                    return FilePath;
                }
            }
        }

        public string Title { get; }

        public string Artist { get; }

        public string Album { get; }

        public string Year { get; }

        public string Genre { get; }

        public string FormatSummary { get; }

        public static bool TryValidateYear(string rawYear, out uint parsedYear)
        {
            parsedYear = 0;
            string trimmed = (rawYear ?? string.Empty).Trim();
            if (trimmed.Length == 0)
                return true;

            if (trimmed.Length > 4 || !trimmed.All(char.IsDigit))
                return false;

            if (!uint.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out uint value))
                return false;

            if (value < MinValidYear || value > MaxValidYear)
                return false;

            parsedYear = value;
            return true;
        }

        public static string[] SplitMultiValueTag(string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
                return Array.Empty<string>();

            return rawValue
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(v => v.Trim())
                .Where(v => v.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public TrackTagEditData Normalize()
        {
            string normalizedYear = TryValidateYear(Year, out uint parsedYear) && parsedYear > 0
                ? parsedYear.ToString(CultureInfo.InvariantCulture)
                : string.Empty;

            string normalizedArtist = string.Join(", ", SplitMultiValueTag(Artist));
            string normalizedGenre = string.Join(", ", SplitMultiValueTag(Genre));

            return new TrackTagEditData(
                FilePath,
                Title,
                normalizedArtist,
                Album,
                normalizedYear,
                normalizedGenre,
                FormatSummary);
        }
    }
}
