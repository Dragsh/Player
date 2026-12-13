using System;

namespace Task_3.Models
{
    /// <summary>
    /// Единообразное форматирование длительности треков (поддерживает треки длиннее 1 часа).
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
    }
}
