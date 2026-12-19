using System;
using System.Globalization;

namespace Task_4.Models
{
    /// <summary>
    /// Единообразное форматирование и разбор длительности треков (поддерживает треки длиннее 1 часа).
    /// </summary>
    public static class DurationFormatter
    {
        public static string Format(TimeSpan duration)
        {
            if (duration < TimeSpan.Zero)
                duration = TimeSpan.Zero;

            if (duration.TotalHours >= 1.0)
                return $"{(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}";

            return duration.ToString(@"mm\:ss");
        }

        /// <summary>
        /// Разбирает строку вида mm:ss или hh:mm:ss (включая часы >= 24) в TimeSpan.
        /// </summary>
        public static bool TryParse(string text, out TimeSpan duration)
        {
            duration = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string[] parts = text.Trim().Split(':');
            if (parts.Length == 2)
            {
                if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) &&
                    int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) &&
                    seconds < 60)
                {
                    duration = TimeSpan.FromSeconds((long)minutes * 60 + seconds);
                    return true;
                }

                return false;
            }

            if (parts.Length == 3)
            {
                if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int hours) &&
                    int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) &&
                    int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) &&
                    minutes < 60 &&
                    seconds < 60)
                {
                    duration = TimeSpan.FromSeconds((long)hours * 3600 + (long)minutes * 60 + seconds);
                    return true;
                }

                return false;
            }

            return false;
        }
    }
}
