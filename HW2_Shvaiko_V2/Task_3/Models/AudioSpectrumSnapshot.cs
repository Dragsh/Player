using System;
using System.Collections.Generic;

namespace Task_3.Models
{
    /// <summary>
    /// Неизменяемый снимок спектра FFT (20 полос в [0..1]), временной волны осциллографа (128 точек в [-1..1]) и стереоуровней L/R.
    /// </summary>
    public sealed class AudioSpectrumSnapshot
    {
        public const int DefaultBandCount = 20;
        public const int DefaultWaveformCount = 128;

        public static readonly AudioSpectrumSnapshot Empty =
            new AudioSpectrumSnapshot(new float[DefaultBandCount], 0f, 0f, hasSignal: false, waveform: new float[DefaultWaveformCount]);

        public IReadOnlyList<float> Bands { get; }
        public IReadOnlyList<float> Waveform { get; }
        public float LeftLevel { get; }
        public float RightLevel { get; }
        public bool HasSignal { get; }

        public AudioSpectrumSnapshot(
            IReadOnlyList<float> bands,
            float leftLevel,
            float rightLevel,
            bool hasSignal = true,
            IReadOnlyList<float> waveform = null)
        {
            int count = bands != null && bands.Count > 0 ? bands.Count : DefaultBandCount;
            float[] copy = new float[count];
            if (bands != null)
            {
                for (int i = 0; i < count; i++)
                    copy[i] = Clamp01(bands[i]);
            }

            int waveCount = waveform != null && waveform.Count > 0 ? waveform.Count : DefaultWaveformCount;
            float[] waveCopy = new float[waveCount];
            if (waveform != null)
            {
                for (int i = 0; i < waveCount; i++)
                    waveCopy[i] = ClampSigned(waveform[i]);
            }

            Bands = Array.AsReadOnly(copy);
            Waveform = Array.AsReadOnly(waveCopy);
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

        private static float ClampSigned(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return 0f;
            if (value < -1f)
                return -1f;
            if (value > 1f)
                return 1f;
            return value;
        }
    }
}
