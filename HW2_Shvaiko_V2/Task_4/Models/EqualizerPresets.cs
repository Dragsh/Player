using System;
using System.Collections.Generic;
using System.Linq;

namespace Task_4.Models
{
    /// <summary>
    /// Встроенный пресет эквалайзера с фиксированными значениями усиления по 5 полосам.
    /// </summary>
    public sealed class EqualizerPreset
    {
        public string Name { get; }
        public IReadOnlyList<double> BandGains { get; }

        public EqualizerPreset(string name, params double[] bandGains)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Имя пресета не может быть пустым.", nameof(name));
            if (bandGains == null || bandGains.Length != EqualizerBands.Count)
                throw new ArgumentException($"Пресет должен содержать ровно {EqualizerBands.Count} полос.", nameof(bandGains));

            Name = name;
            BandGains = Array.AsReadOnly(EqualizerBands.NormalizeGains(bandGains));
        }
    }

    /// <summary>
    /// Каталог встроенных пресетов 5-полосного эквалайзера (60 Гц, 230 Гц, 910 Гц, 3.6 кГц, 14 кГц).
    /// </summary>
    public static class EqualizerPresets
    {
        public const string FlatPresetName = "Flat";
        public const string CustomPresetName = "Custom";

        public static IReadOnlyList<EqualizerPreset> BuiltIn { get; } =
            Array.AsReadOnly(new[]
            {
                new EqualizerPreset(FlatPresetName, 0, 0, 0, 0, 0),
                new EqualizerPreset("Rock",         5, 3, -1, 3, 5),
                new EqualizerPreset("Pop",         -1, 3, 5, 3, -1),
                new EqualizerPreset("Bass Boost",   8, 5, 0, 0, 0),
                new EqualizerPreset("Jazz",         3, 2, -1, 2, 4),
                new EqualizerPreset("Classical",    4, 2, 0, 2, 5),
                new EqualizerPreset("Electronic",   6, 3, -2, 3, 6),
                new EqualizerPreset("Vocal",       -2, 1, 5, 4, 1)
            });

        public static IReadOnlyList<string> BuiltInNames { get; } =
            Array.AsReadOnly(BuiltIn.Select(p => p.Name).ToArray());

        public static bool IsReservedPresetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            string trimmed = name.Trim();
            return string.Equals(trimmed, CustomPresetName, StringComparison.OrdinalIgnoreCase) ||
                   TryGetPreset(trimmed, out _);
        }

        public static bool TryGetPreset(string name, out EqualizerPreset preset)
        {
            preset = null;
            if (string.IsNullOrWhiteSpace(name))
                return false;

            for (int i = 0; i < BuiltIn.Count; i++)
            {
                if (string.Equals(BuiltIn[i].Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    preset = BuiltIn[i];
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Возвращает имя встроенного пресета, если все 5 полос совпадают с ним, иначе "Custom".
        /// </summary>
        public static string ResolvePresetName(IReadOnlyList<double> gains)
        {
            double[] normalized = EqualizerBands.NormalizeGains(gains);

            for (int i = 0; i < BuiltIn.Count; i++)
            {
                EqualizerPreset candidate = BuiltIn[i];
                bool matches = true;
                for (int b = 0; b < EqualizerBands.Count; b++)
                {
                    if (Math.Abs(candidate.BandGains[b] - normalized[b]) > EqualizerBands.GainComparisonTolerance)
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                    return candidate.Name;
            }

            return CustomPresetName;
        }
    }
}
