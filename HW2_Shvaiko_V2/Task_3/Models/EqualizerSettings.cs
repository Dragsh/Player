using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Task_3.Models
{
    /// <summary>
    /// Сериализуемый пользовательский пресет 5-полосного эквалайзера.
    /// </summary>
    [Serializable]
    public sealed class EqualizerUserPreset
    {
        public string Name { get; set; } = string.Empty;

        [XmlArray("BandGains")]
        [XmlArrayItem("GainDb")]
        public List<double> BandGains { get; set; } = new List<double>();
    }

    /// <summary>
    /// Сериализуемая модель сохранённых настроек эквалайзера (активный пресет, 5 полос в dB, пользовательские пресеты и Вкл/Выкл).
    /// </summary>
    [Serializable]
    [XmlRoot("EqualizerSettings")]
    public sealed class EqualizerSettings
    {
        public bool IsEnabled { get; set; } = true;

        public string PresetName { get; set; } = EqualizerPresets.FlatPresetName;

        [XmlArray("BandGains")]
        [XmlArrayItem("GainDb")]
        public List<double> BandGains { get; set; } = new List<double>();

        [XmlArray("UserPresets")]
        [XmlArrayItem("Preset")]
        public List<EqualizerUserPreset> UserPresets { get; set; } = new List<EqualizerUserPreset>();

        public static EqualizerSettings CreateDefault()
        {
            return new EqualizerSettings
            {
                IsEnabled = true,
                PresetName = EqualizerPresets.FlatPresetName,
                BandGains = new List<double>(EqualizerBands.CreateFlatGains()),
                UserPresets = new List<EqualizerUserPreset>()
            };
        }

        /// <summary>
        /// Приводит загруженные значения к валидному диапазону и согласовывает имя пресета и список пользовательских пресетов.
        /// </summary>
        public EqualizerSettings Normalize()
        {
            double[] normalizedGains = EqualizerBands.NormalizeGains(BandGains);
            List<EqualizerUserPreset> sanitizedUserPresets = NormalizeUserPresets(UserPresets);

            string trimmedPreset = PresetName?.Trim();
            string resolvedPreset;

            if (string.Equals(trimmedPreset, EqualizerPresets.CustomPresetName, StringComparison.OrdinalIgnoreCase))
            {
                resolvedPreset = EqualizerPresets.CustomPresetName;
            }
            else if (TryFindUserPreset(sanitizedUserPresets, trimmedPreset, out EqualizerUserPreset matchedUser) &&
                     AreGainsMatching(matchedUser.BandGains, normalizedGains))
            {
                resolvedPreset = matchedUser.Name;
            }
            else if (EqualizerPresets.TryGetPreset(trimmedPreset, out EqualizerPreset namedPreset))
            {
                // Если в файле указан встроенный пресет, но полосы изменены — доверяем фактическим полосам.
                resolvedPreset = EqualizerPresets.ResolvePresetName(normalizedGains);
                if (string.Equals(resolvedPreset, namedPreset.Name, StringComparison.OrdinalIgnoreCase))
                    resolvedPreset = namedPreset.Name;
            }
            else
            {
                resolvedPreset = EqualizerPresets.ResolvePresetName(normalizedGains);
            }

            return new EqualizerSettings
            {
                IsEnabled = IsEnabled,
                PresetName = resolvedPreset,
                BandGains = new List<double>(normalizedGains),
                UserPresets = sanitizedUserPresets
            };
        }

        private static List<EqualizerUserPreset> NormalizeUserPresets(List<EqualizerUserPreset> rawPresets)
        {
            var result = new List<EqualizerUserPreset>();
            if (rawPresets == null || rawPresets.Count == 0)
                return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (EqualizerUserPreset raw in rawPresets)
            {
                if (raw == null || string.IsNullOrWhiteSpace(raw.Name))
                    continue;

                string name = raw.Name.Trim();
                if (EqualizerPresets.IsReservedPresetName(name) || !seen.Add(name))
                    continue;

                result.Add(new EqualizerUserPreset
                {
                    Name = name,
                    BandGains = new List<double>(EqualizerBands.NormalizeGains(raw.BandGains))
                });
            }

            return result;
        }

        private static bool TryFindUserPreset(
            List<EqualizerUserPreset> userPresets,
            string name,
            out EqualizerUserPreset preset)
        {
            preset = null;
            if (string.IsNullOrWhiteSpace(name))
                return false;

            for (int i = 0; i < userPresets.Count; i++)
            {
                if (string.Equals(userPresets[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    preset = userPresets[i];
                    return true;
                }
            }

            return false;
        }

        private static bool AreGainsMatching(IReadOnlyList<double> left, double[] right)
        {
            if (left == null || right == null || left.Count != right.Length)
                return false;

            for (int i = 0; i < right.Length; i++)
            {
                if (Math.Abs(left[i] - right[i]) > EqualizerBands.GainComparisonTolerance)
                    return false;
            }

            return true;
        }
    }
}
