using System;
using System.Collections.Generic;

namespace Task_4.Models
{
    /// <summary>
    /// Пресеты и правила нормализации длительности плавного нарастания/затухания звука (Soft Fade).
    /// </summary>
    public static class AudioFadePresets
    {
        public const int OffMs = 0;
        public const int ShortMs = 250;
        public const int MediumMs = 500;
        public const int LongMs = 1000;
        public const int DefaultDurationMs = ShortMs;
        public const int MaxDurationMs = 5000;

        public static IReadOnlyList<int> StandardDurationsMs { get; } =
            Array.AsReadOnly(new[] { OffMs, ShortMs, MediumMs, LongMs });

        public static int NormalizeDurationMs(int durationMs)
        {
            if (durationMs < 0)
                return DefaultDurationMs;

            if (durationMs > MaxDurationMs)
                return MaxDurationMs;

            return durationMs;
        }
    }
}
