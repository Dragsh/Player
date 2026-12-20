using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace Task_4.Models
{
    /// <summary>
    /// Сохранённая авто-закладка позиции воспроизведения для длинного аудиофайла (> 15 минут).
    /// </summary>
    [Serializable]
    public sealed class TrackBookmark
    {
        /// <summary>
        /// Минимальная длительность аудиофайла (15 минут), начиная с которой активируются авто-закладки.
        /// </summary>
        public const double MinimumTrackDurationSeconds = 15.0 * 60.0;

        /// <summary>
        /// Минимальная позиция от начала трека, при которой имеет смысл сохранять закладку.
        /// </summary>
        public const double MinimumResumeSeconds = 10.0;

        /// <summary>
        /// Порог оставшегося времени до конца трека, после которого закладка считается завершённой и очищается.
        /// </summary>
        public const double EndClearRemainingSeconds = 30.0;

        /// <summary>
        /// Доля прослушивания (98%), после которой закладка очищается.
        /// </summary>
        public const double EndClearProgressRatio = 0.98;

        /// <summary>
        /// Максимальное число хранимых авто-закладок (LRU-вытеснение самых старых).
        /// </summary>
        public const int MaxBookmarks = 500;

        public string FilePath { get; set; } = string.Empty;

        public double PositionSeconds { get; set; }

        public double DurationSeconds { get; set; }

        public long UpdatedUtcTicks { get; set; }

        public TrackBookmark()
        {
        }

        public TrackBookmark(string filePath, double positionSeconds, double durationSeconds, DateTime? updatedUtc = null)
        {
            FilePath = NormalizePathKey(filePath);
            DurationSeconds = IsValidPositive(durationSeconds) ? durationSeconds : 0.0;
            PositionSeconds = IsValidPositive(positionSeconds)
                ? (DurationSeconds > 0.0 ? Math.Min(positionSeconds, DurationSeconds) : positionSeconds)
                : 0.0;
            UpdatedUtcTicks = (updatedUtc ?? DateTime.UtcNow).ToUniversalTime().Ticks;
        }

        public static bool IsEligibleLongTrack(string filePath, TimeSpan duration)
        {
            if (string.IsNullOrWhiteSpace(filePath) || TrackItem.IsStreamUrl(filePath))
                return false;

            return duration.TotalSeconds > MinimumTrackDurationSeconds;
        }

        public static bool ShouldSaveBookmark(string filePath, TimeSpan position, TimeSpan duration)
        {
            if (!IsEligibleLongTrack(filePath, duration))
                return false;

            double pos = position.TotalSeconds;
            double total = duration.TotalSeconds;
            if (pos < MinimumResumeSeconds)
                return false;

            double remaining = total - pos;
            if (remaining <= EndClearRemainingSeconds)
                return false;

            if (pos / total >= EndClearProgressRatio)
                return false;

            return true;
        }

        public static bool ShouldClearBookmark(string filePath, TimeSpan position, TimeSpan duration)
        {
            if (!IsEligibleLongTrack(filePath, duration))
                return false;

            double pos = position.TotalSeconds;
            double total = duration.TotalSeconds;
            if (pos <= 0.0)
                return false;

            double remaining = total - pos;
            return remaining <= EndClearRemainingSeconds || (pos / total) >= EndClearProgressRatio;
        }

        public static string NormalizePathKey(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return string.Empty;

            string trimmed = filePath.Trim();
            if (TrackItem.IsStreamUrl(trimmed))
                return string.Empty;

            try
            {
                return Path.GetFullPath(trimmed).TrimEnd('\\', '/');
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return trimmed.TrimEnd('\\', '/');
            }
        }

        private static bool IsValidPositive(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
    }

    /// <summary>
    /// Корневой контейнер XML-сериализации хранилища авто-закладок.
    /// </summary>
    [Serializable]
    [XmlRoot("TrackBookmarks")]
    public sealed class TrackBookmarkStore
    {
        public List<TrackBookmark> Bookmarks { get; set; } = new List<TrackBookmark>();
    }
}
