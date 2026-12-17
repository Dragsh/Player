using System;
using System.Collections.Generic;

namespace Task_3.Models
{
    /// <summary>
    /// Неизменяемый снимок спектра FFT (20 полос в [0..1]) и стереоуровней L/R для отрисовки в UI.
    /// </summary>
    public sealed class AudioSpectrumSnapshot
    {
        public const int DefaultBandCount = 20;

        public static readonly AudioSpectrumSnapshot Empty =
            new AudioSpectrumSnapshot(new float[DefaultBandCount], 0f, 0f, hasSignal: false);

        public IReadOnlyList<float> Bands { get; }
        public float LeftLevel { get; }
        public float RightLevel { get; }
        public bool HasSignal { get; }

        public AudioSpectrumSnapshot(
            IReadOnlyList<float> bands,
            float leftLevel,
            float rightLevel,
            bool hasSignal = true)
        {
            int count = bands != null && bands.Count > 0 ? bands.Count : DefaultBandCount;
            float[] copy = new float[count];
            if (bands != null)
            {
                for (int i = 0; i < count; i++)
                    copy[i] = Clamp01(bands[i]);
            }

            Bands = Array.AsReadOnly(copy);
            LeftLevel = Clamp01(leftLevel);
            RightLevel = Clamp01(rightLevel);
            HasSignal = hasSignal;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                return 0f;
            if (value >= 1f)
                return 1f;
            return value;
        }
    }
}
