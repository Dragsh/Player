using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Task_3.Models
{
    /// <summary>
    /// Сериализуемая модель сохранённых настроек эквалайзера (активный пресет, 5 полос в dB и Вкл/Выкл).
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

        public static EqualizerSettings CreateDefault()
        {
            return new EqualizerSettings
            {
                IsEnabled = true,
                PresetName = EqualizerPresets.FlatPresetName,
                BandGains = new List<double>(EqualizerBands.CreateFlatGains())
            };
        }

        /// <summary>
        /// Приводит загруженные значения к валидному диапазону и согласовывает имя пресета.
        /// </summary>
        public EqualizerSettings Normalize()
        {
            double[] normalizedGains = EqualizerBands.NormalizeGains(BandGains);
            string resolvedPreset;

            if (string.Equals(PresetName?.Trim(), EqualizerPresets.CustomPresetName, StringComparison.OrdinalIgnoreCase))
            {
                resolvedPreset = EqualizerPresets.CustomPresetName;
            }
            else if (EqualizerPresets.TryGetPreset(PresetName, out EqualizerPreset namedPreset))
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
                BandGains = new List<double>(normalizedGains)
            };
        }
    }
}
