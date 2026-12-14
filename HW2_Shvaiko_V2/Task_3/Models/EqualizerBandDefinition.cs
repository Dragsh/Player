using System;
using System.Collections.Generic;

namespace Task_3.Models
{
    /// <summary>
    /// Неизменяемое описание одной частотной полосы эквалайзера.
    /// </summary>
    public sealed class EqualizerBandDefinition
    {
        public int Index { get; }
        public float FrequencyHz { get; }
        public string Label { get; }
        public float QFactor { get; }

        public EqualizerBandDefinition(int index, float frequencyHz, string label, float qFactor = 0.8f)
        {
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (frequencyHz <= 0)
                throw new ArgumentOutOfRangeException(nameof(frequencyHz));
            if (string.IsNullOrWhiteSpace(label))
                throw new ArgumentException("Подпись полосы не может быть пустой.", nameof(label));
            if (qFactor <= 0)
                throw new ArgumentOutOfRangeException(nameof(qFactor));

            Index = index;
            FrequencyHz = frequencyHz;
            Label = label;
            QFactor = qFactor;
        }
    }

    /// <summary>
    /// Фиксированная 5-полосная спецификация встроенного эквалайзера.
    /// </summary>
    public static class EqualizerBands
    {
        public const int Count = 5;
        public const double MinGainDb = -12.0;
        public const double MaxGainDb = 12.0;
        public const double GainComparisonTolerance = 0.05;

        public static IReadOnlyList<EqualizerBandDefinition> Default { get; } =
            Array.AsReadOnly(new[]
            {
                new EqualizerBandDefinition(0, 60f, "60"),
                new EqualizerBandDefinition(1, 230f, "230"),
                new EqualizerBandDefinition(2, 910f, "910"),
                new EqualizerBandDefinition(3, 3600f, "3.6k"),
                new EqualizerBandDefinition(4, 14000f, "14k")
            });

        public static double ClampGain(double gainDb)
        {
            if (double.IsNaN(gainDb) || double.IsInfinity(gainDb))
                return 0.0;

            if (gainDb < MinGainDb) return MinGainDb;
            if (gainDb > MaxGainDb) return MaxGainDb;
            return gainDb;
        }

        public static double[] CreateFlatGains()
        {
            return new double[Count];
        }

        public static double[] NormalizeGains(IReadOnlyList<double> gains)
        {
            var normalized = new double[Count];
            if (gains == null)
                return normalized;

            int copyCount = Math.Min(Count, gains.Count);
            for (int i = 0; i < copyCount; i++)
                normalized[i] = ClampGain(gains[i]);

            return normalized;
        }
    }
}
