using System;
using NAudio.Wave;

namespace Task_4.Services
{
    /// <summary>
    /// Лёгкий per-deck провайдер усиления ReplayGain без аллокаций в Read().
    /// Размещается до DualDeckMixerSampleProvider, чтобы во время Crossfade/Gapless
    /// громкость каждого трека выравнивалась независимо.
    /// </summary>
    public sealed class ReplayGainSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private volatile float _linearGain = 1.0f;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public float LinearGain
        {
            get => _linearGain;
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                    _linearGain = 1.0f;
                else
                    _linearGain = value;
            }
        }

        public ReplayGainSampleProvider(ISampleProvider source, float initialLinearGain = 1.0f)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            LinearGain = initialLinearGain;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int samplesRead = _source.Read(buffer, offset, count);
            if (samplesRead <= 0)
                return samplesRead;

            float gain = _linearGain;
            if (Math.Abs(gain - 1.0f) <= 0.0001f)
                return samplesRead;

            int end = offset + samplesRead;
            for (int i = offset; i < end; i++)
                buffer[i] *= gain;

            return samplesRead;
        }
    }
}
