using System;
using System.Collections.Generic;
using NAudio.Dsp;
using NAudio.Wave;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Потоковый DSP-провайдер для NAudio: 5-полосный BiQuad peaking-эквалайзер,
    /// громкость, стереобаланс и мягкий лимитер против клиппинга.
    /// </summary>
    public sealed class EqualizerSampleProvider : ISampleProvider
    {
        private const float SoftClipThreshold = 0.90f;
        private const float SoftClipHeadroom = 0.10f;
        private const int SmoothingSubBlockFrames = 64;
        private const double MaxGainStepDbPerSubBlock = 0.75;

        private readonly ISampleProvider _source;
        private readonly IReadOnlyList<EqualizerBandDefinition> _bands;
        private readonly object _streamLock;
        private readonly object _eqLock = new object();
        private readonly int _channels;
        private readonly float _sampleRate;
        private readonly double[] _targetGains;
        private readonly double[] _currentGains;
        private readonly BiQuadFilter[,] _filters;

        private volatile bool _isEnabled = true;
        private volatile bool _hasActiveGain;
        private volatile bool _filtersDirty;
        private volatile bool _endOfStreamReached;
        private float _volumeScale = 1.0f;
        private float _leftBalanceScale = 1.0f;
        private float _rightBalanceScale = 1.0f;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public bool IsEnabled
        {
            get => _isEnabled;
            set => _isEnabled = value;
        }

        public bool EndOfStreamReached => _endOfStreamReached;

        /// <summary>
        /// Громкость в диапазоне от 0 до 100.
        /// </summary>
        public double Volume
        {
            get => _volumeScale * 100.0;
            set
            {
                double clamped = Clamp(value, 0, 100);
                _volumeScale = (float)(clamped / 100.0);
            }
        }

        /// <summary>
        /// Баланс каналов в диапазоне от -100 (левый) до +100 (правый).
        /// </summary>
        public double Balance
        {
            get => (_rightBalanceScale - _leftBalanceScale) * 100.0;
            set
            {
                double clamped = Clamp(value, -100, 100);
                if (clamped < 0)
                {
                    _leftBalanceScale = 1.0f;
                    _rightBalanceScale = (float)(1.0 + clamped / 100.0);
                }
                else if (clamped > 0)
                {
                    _leftBalanceScale = (float)(1.0 - clamped / 100.0);
                    _rightBalanceScale = 1.0f;
                }
                else
                {
                    _leftBalanceScale = 1.0f;
                    _rightBalanceScale = 1.0f;
                }
            }
        }

        public EqualizerSampleProvider(
            ISampleProvider source,
            object streamLock = null,
            IReadOnlyList<EqualizerBandDefinition> bands = null)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _streamLock = streamLock ?? new object();
            _bands = bands ?? EqualizerBands.Default;
            if (_bands.Count == 0)
                throw new ArgumentException("Список частотных полос эквалайзера не может быть пустым.", nameof(bands));

            _channels = Math.Max(1, _source.WaveFormat.Channels);
            _sampleRate = Math.Max(1, _source.WaveFormat.SampleRate);
            _targetGains = new double[_bands.Count];
            _currentGains = new double[_bands.Count];
            _filters = new BiQuadFilter[_channels, _bands.Count];

            InitializeFilters();
        }

        public IReadOnlyList<double> GetBandGains()
        {
            lock (_eqLock)
            {
                return Array.AsReadOnly((double[])_targetGains.Clone());
            }
        }

        public void SetBandGain(int bandIndex, double gainDb)
        {
            if (bandIndex < 0 || bandIndex >= _bands.Count)
                throw new ArgumentOutOfRangeException(nameof(bandIndex));

            double clamped = EqualizerBands.ClampGain(gainDb);
            lock (_eqLock)
            {
                if (Math.Abs(_targetGains[bandIndex] - clamped) < 0.0001)
                    return;

                _targetGains[bandIndex] = clamped;
                _hasActiveGain = ComputeHasActiveGain();
                _filtersDirty = true;
            }
        }

        public void SetBandGains(IReadOnlyList<double> gainsDb)
        {
            lock (_eqLock)
            {
                int copyCount = gainsDb != null ? Math.Min(_targetGains.Length, gainsDb.Count) : 0;
                for (int i = 0; i < _targetGains.Length; i++)
                    _targetGains[i] = i < copyCount ? EqualizerBands.ClampGain(gainsDb[i]) : 0.0;

                _hasActiveGain = ComputeHasActiveGain();
                _filtersDirty = true;
            }
        }

        public void ResetFilterState()
        {
            lock (_eqLock)
            {
                Array.Copy(_targetGains, _currentGains, _targetGains.Length);
                InitializeFilters();
                _hasActiveGain = ComputeHasActiveGain();
                _filtersDirty = false;
            }
        }

        public void ResetEndOfStream()
        {
            _endOfStreamReached = false;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int samplesRead;
            lock (_streamLock)
            {
                samplesRead = _source.Read(buffer, offset, count);
            }

            if (samplesRead == 0)
            {
                _endOfStreamReached = true;
                return 0;
            }

            bool applyEq = _isEnabled && _hasActiveGain;
            float volume = _volumeScale;
            float leftScale = _leftBalanceScale;
            float rightScale = _rightBalanceScale;
            bool applyGainOrBalance =
                Math.Abs(volume - 1.0f) > 0.0001f ||
                Math.Abs(leftScale - 1.0f) > 0.0001f ||
                Math.Abs(rightScale - 1.0f) > 0.0001f;

            if (applyEq)
            {
                lock (_eqLock)
                {
                    int bandCount = _bands.Count;
                    int subBlockSamples = SmoothingSubBlockFrames * _channels;
                    int processed = 0;

                    while (processed < samplesRead)
                    {
                        if (_filtersDirty)
                            StepFilterCoefficientsSmoothly();

                        int chunkLength = _filtersDirty
                            ? Math.Min(subBlockSamples, samplesRead - processed)
                            : (samplesRead - processed);

                        int end = processed + chunkLength;
                        for (int n = processed; n < end; n++)
                        {
                            int channel = n % _channels;
                            float sample = buffer[offset + n];

                            for (int band = 0; band < bandCount; band++)
                            {
                                if (Math.Abs(_currentGains[band]) > 0.001 || Math.Abs(_targetGains[band]) > 0.001)
                                    sample = _filters[channel, band].Transform(sample);
                            }

                            sample = ApplyVolumeAndBalance(sample, channel, volume, leftScale, rightScale);
                            buffer[offset + n] = ApplySoftLimiter(sample);
                        }

                        processed = end;
                    }

                    if (!_filtersDirty)
                        _hasActiveGain = ComputeHasActiveGain();
                }
            }
            else if (applyGainOrBalance)
            {
                for (int n = 0; n < samplesRead; n++)
                {
                    int channel = n % _channels;
                    float sample = ApplyVolumeAndBalance(buffer[offset + n], channel, volume, leftScale, rightScale);
                    buffer[offset + n] = ApplySoftLimiter(sample);
                }
            }
            else
            {
                // Прозрачный байпас: сэмплы в пределах [-0.90, 0.90] проходят без изменений.
                for (int n = 0; n < samplesRead; n++)
                {
                    float sample = buffer[offset + n];
                    if (Math.Abs(sample) > SoftClipThreshold || float.IsNaN(sample))
                        buffer[offset + n] = ApplySoftLimiter(sample);
                }
            }

            return samplesRead;
        }

        private float ApplyVolumeAndBalance(
            float sample,
            int channel,
            float volume,
            float leftScale,
            float rightScale)
        {
            if (_channels == 2)
                return sample * volume * (channel == 0 ? leftScale : rightScale);

            return sample * volume;
        }

        private static float ApplySoftLimiter(float sample)
        {
            if (float.IsNaN(sample) || float.IsInfinity(sample))
                return 0f;

            float abs = Math.Abs(sample);
            if (abs <= SoftClipThreshold)
                return sample;

            float excess = (abs - SoftClipThreshold) / SoftClipHeadroom;
            float compressed = SoftClipThreshold + SoftClipHeadroom * (float)Math.Tanh(excess);
            return sample >= 0f ? compressed : -compressed;
        }

        private void InitializeFilters()
        {
            for (int ch = 0; ch < _channels; ch++)
            {
                for (int band = 0; band < _bands.Count; band++)
                {
                    EqualizerBandDefinition def = _bands[band];
                    float safeFreq = GetSafeFrequency(def.FrequencyHz);
                    _filters[ch, band] = BiQuadFilter.PeakingEQ(_sampleRate, safeFreq, def.QFactor, (float)_currentGains[band]);
                }
            }
        }

        /// <summary>
        /// Плавно приближает коэффициенты BiQuad-фильтров к целевому Gain без щелчков и сброса состояния задержек.
        /// </summary>
        private void StepFilterCoefficientsSmoothly()
        {
            bool anyRemaining = false;

            for (int band = 0; band < _bands.Count; band++)
            {
                double delta = _targetGains[band] - _currentGains[band];
                if (Math.Abs(delta) <= 0.0001)
                    continue;

                if (Math.Abs(delta) <= MaxGainStepDbPerSubBlock)
                {
                    _currentGains[band] = _targetGains[band];
                }
                else
                {
                    _currentGains[band] += Math.Sign(delta) * MaxGainStepDbPerSubBlock;
                    anyRemaining = true;
                }

                EqualizerBandDefinition def = _bands[band];
                float safeFreq = GetSafeFrequency(def.FrequencyHz);
                float gain = (float)_currentGains[band];

                for (int ch = 0; ch < _channels; ch++)
                    _filters[ch, band].SetPeakingEq(_sampleRate, safeFreq, def.QFactor, gain);
            }

            _filtersDirty = anyRemaining;
        }

        private float GetSafeFrequency(float requestedHz)
        {
            // Ограничиваем частоту ниже порога Найквиста (45% от sampleRate) для стабильности BiQuad-фильтра.
            float maxSafeHz = _sampleRate * 0.45f;
            if (requestedHz > maxSafeHz)
                return maxSafeHz;
            return Math.Max(20f, requestedHz);
        }

        private bool ComputeHasActiveGain()
        {
            for (int i = 0; i < _targetGains.Length; i++)
            {
                if (Math.Abs(_targetGains[i]) > 0.001 || Math.Abs(_currentGains[i]) > 0.001)
                    return true;
            }

            return false;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
