using System;
using System.Collections.Generic;

namespace Task_4.Models
{
    /// <summary>
    /// Пресеты и правила нормализации длительности Dual-Deck Crossfade (в секундах).
    /// </summary>
    public static class CrossfadePresets
    {
        public const int OffSeconds = 0;
        public const int MinEnabledSeconds = 1;
        public const int ShortSeconds = 2;
        public const int MediumSeconds = 4;
        public const int LongSeconds = 6;
        public const int ExtraLongSeconds = 8;
        public const int MaxPresetSeconds = 10;

        public const int DefaultDurationSeconds = OffSeconds;
        public const int MaxDurationSeconds = MaxPresetSeconds;
        public const double MaxTrackOverlapFraction = 0.45;
        public const double MinTrackDurationSecondsForCrossfade = 1.0;

        public static IReadOnlyList<int> StandardDurationsSeconds { get; } =
            Array.AsReadOnly(new[]
            {
                OffSeconds,
                ShortSeconds,
                MediumSeconds,
                LongSeconds,
                ExtraLongSeconds,
                MaxPresetSeconds
            });

        public static int NormalizeDurationSeconds(int durationSeconds)
        {
            if (durationSeconds <= 0)
                return OffSeconds;

            if (durationSeconds > MaxDurationSeconds)
                return MaxDurationSeconds;

            return durationSeconds;
        }
    }
}
