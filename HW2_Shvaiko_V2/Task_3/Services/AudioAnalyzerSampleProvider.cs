using System;
using NAudio.Dsp;
using NAudio.Wave;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Потоковый анализатор аудиосигнала (post-EQ / post-Volume / post-Balance):
    /// на аудиопотоке выполняет лишь лёгкий захват в кольцевой буфер и расчёт L/R пиков без аллокаций,
    /// а FFT (1024, окно Ханна, 20 логарифмических полос) вычисляется строго по запросу UI в CaptureSnapshot().
    /// </summary>
    public sealed class AudioAnalyzerSampleProvider : ISampleProvider
    {
        public const int FftLength = 1024;
        public const int BandCount = AudioSpectrumSnapshot.DefaultBandCount;

        private const int FftLog2 = 10;
        private const double MinFrequencyHz = 40.0;
        private const double MaxFrequencyHz = 16000.0;
        private const double MinDb = -60.0;
        private const double MaxDb = 0.0;

        private static readonly float[] HannWindow = BuildHannWindow(FftLength);

        private readonly ISampleProvider _source;
        private readonly object _captureLock = new object();
        private readonly int _channels;
        private readonly int _sampleRate;
        private readonly float[] _ringBuffer = new float[FftLength];
        private readonly float[] _workSamples = new float[FftLength];
        private readonly Complex[] _fftBuffer = new Complex[FftLength];
        private readonly int[] _bandBinStart = new int[BandCount];
        private readonly int[] _bandBinEnd = new int[BandCount];

        private int _writeIndex;
        private float _leftLevel;
        private float _rightLevel;
        private bool _hasCapturedSamples;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public AudioAnalyzerSampleProvider(ISampleProvider source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _channels = Math.Max(1, _source.WaveFormat.Channels);
            _sampleRate = Math.Max(8000, _source.WaveFormat.SampleRate);
            BuildLogBandBinMap();
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int samplesRead = _source.Read(buffer, offset, count);
            if (samplesRead <= 0)
                return samplesRead;

            float chunkLeftPeak = 0f;
            float chunkRightPeak = 0f;

            lock (_captureLock)
            {
                int mask = FftLength - 1;
                if (_channels == 1)
                {
                    for (int i = 0; i < samplesRead; i++)
                    {
                        float sample = SanitizeSample(buffer[offset + i]);
                        float abs = Math.Abs(sample);
                        if (abs > chunkLeftPeak)
                            chunkLeftPeak = abs;

                        _ringBuffer[_writeIndex] = sample;
                        _writeIndex = (_writeIndex + 1) & mask;
                    }

                    chunkRightPeak = chunkLeftPeak;
                }
                else
                {
                    int limit = samplesRead - (samplesRead % _channels);
                    for (int i = 0; i < limit; i += _channels)
                    {
                        float left = SanitizeSample(buffer[offset + i]);
                        float right = SanitizeSample(buffer[offset + i + 1]);

                        float absLeft = Math.Abs(left);
                        float absRight = Math.Abs(right);
                        if (absLeft > chunkLeftPeak)
                            chunkLeftPeak = absLeft;
                        if (absRight > chunkRightPeak)
                            chunkRightPeak = absRight;

                        _ringBuffer[_writeIndex] = 0.5f * (left + right);
                        _writeIndex = (_writeIndex + 1) & mask;
                    }
                }

                _leftLevel = Clamp01(chunkLeftPeak);
                _rightLevel = Clamp01(chunkRightPeak);
                _hasCapturedSamples = true;
            }

            return samplesRead;
        }

        public void Reset()
        {
            lock (_captureLock)
            {
                Array.Clear(_ringBuffer, 0, _ringBuffer.Length);
                _writeIndex = 0;
                _leftLevel = 0f;
                _rightLevel = 0f;
                _hasCapturedSamples = false;
            }
        }

        public AudioSpectrumSnapshot CaptureSnapshot()
        {
            float leftLevel;
            float rightLevel;

            lock (_captureLock)
            {
                if (!_hasCapturedSamples)
                    return AudioSpectrumSnapshot.Empty;

                int tailLength = FftLength - _writeIndex;
                Array.Copy(_ringBuffer, _writeIndex, _workSamples, 0, tailLength);
                if (_writeIndex > 0)
                    Array.Copy(_ringBuffer, 0, _workSamples, tailLength, _writeIndex);

                leftLevel = _leftLevel;
                rightLevel = _rightLevel;
            }

            for (int i = 0; i < FftLength; i++)
            {
                _fftBuffer[i].X = _workSamples[i] * HannWindow[i];
                _fftBuffer[i].Y = 0f;
            }

            FastFourierTransform.FFT(forward: true, m: FftLog2, data: _fftBuffer);

            float[] bands = new float[BandCount];
            bool hasSignal = leftLevel > 0.0005f || rightLevel > 0.0005f;

            for (int b = 0; b < BandCount; b++)
            {
                int start = _bandBinStart[b];
                int end = _bandBinEnd[b];
                double maxMagnitude = 0.0;

                for (int bin = start; bin < end; bin++)
                {
                    double re = _fftBuffer[bin].X;
                    double im = _fftBuffer[bin].Y;
                    double magnitude = Math.Sqrt(re * re + im * im);
                    if (magnitude > maxMagnitude)
                        maxMagnitude = magnitude;
                }

                // С учётом нормировки NAudio FFT (/N) и когерентного усиления окна Ханна (0.5 / 2 = 0.25)
                // умножение на 4.0 приводит полномасштабную синусоиду (amplitude=1.0) к ~0 dBFS.
                double scaled = maxMagnitude * 4.0;
                float normalized;
                if (scaled <= 1e-6)
                {
                    normalized = 0f;
                }
                else
                {
                    double db = 20.0 * Math.Log10(scaled);
                    double ratio = (db - MinDb) / (MaxDb - MinDb);
                    normalized = Clamp01((float)ratio);
                }

                bands[b] = normalized;
                if (normalized > 0.0005f)
                    hasSignal = true;
            }

            float[] waveform = BuildTriggeredWaveform(_workSamples);
            return new AudioSpectrumSnapshot(bands, leftLevel, rightLevel, hasSignal, waveform);
        }

        private static float[] BuildTriggeredWaveform(float[] samples)
        {
            const int pointCount = AudioSpectrumSnapshot.DefaultWaveformCount;
            const int stride = 2;
            int requiredSpan = pointCount * stride;
            int maxTriggerStart = Math.Max(0, samples.Length - requiredSpan);
            int triggerIndex = 0;

            // Синхронизация по восходящему переходу через ноль (rising zero-crossing) стабилизирует волну осциллографа.
            for (int i = 1; i < maxTriggerStart; i++)
            {
                if (samples[i - 1] <= 0f && samples[i] > 0.005f)
                {
                    triggerIndex = i;
                    break;
                }
            }

            float[] waveform = new float[pointCount];
            for (int i = 0; i < pointCount; i++)
            {
                int sampleIdx = triggerIndex + (i * stride);
                waveform[i] = sampleIdx < samples.Length ? samples[sampleIdx] : 0f;
            }

            return waveform;
        }

        private void BuildLogBandBinMap()
        {
            int halfFft = FftLength / 2;
            double nyquist = _sampleRate * 0.5;
            double minHz = Math.Min(MinFrequencyHz, nyquist * 0.25);
            double maxHz = Math.Min(MaxFrequencyHz, nyquist * 0.95);
            double hzPerBin = (double)_sampleRate / FftLength;

            int previousEnd = 1;
            for (int b = 0; b < BandCount; b++)
            {
                double t0 = (double)b / BandCount;
                double t1 = (double)(b + 1) / BandCount;
                double lowHz = minHz * Math.Pow(maxHz / minHz, t0);
                double highHz = minHz * Math.Pow(maxHz / minHz, t1);

                int binStart = (int)Math.Floor(lowHz / hzPerBin);
                int binEnd = (int)Math.Ceiling(highHz / hzPerBin);

                if (binStart < 1)
                    binStart = 1;

                // Гарантируем, что нижние полосы не схлопываются в один и тот же пустой диапазон.
                if (b > 0 && binStart < previousEnd && previousEnd < halfFft - 1)
                    binStart = previousEnd;

                if (binEnd <= binStart)
                    binEnd = binStart + 1;

                if (binStart >= halfFft)
                    binStart = halfFft - 1;
                if (binEnd > halfFft)
                    binEnd = halfFft;

                _bandBinStart[b] = binStart;
                _bandBinEnd[b] = binEnd;
                previousEnd = binEnd;
            }
        }

        private static float[] BuildHannWindow(int length)
        {
            float[] window = new float[length];
            for (int i = 0; i < length; i++)
                window[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (length - 1))));
            return window;
        }

        private static float SanitizeSample(float sample) =>
            float.IsNaN(sample) || float.IsInfinity(sample) ? 0f : sample;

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
