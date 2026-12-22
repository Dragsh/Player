using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Результат создания и инициализации аудиовыхода (player + фактический формат + информация об откате).
    /// </summary>
    internal sealed class AudioOutputSession : IDisposable
    {
        public IWavePlayer Player { get; }
        public AudioOutputBackendInfo Info { get; }
        private readonly IDisposable _ownedDevice;
        private bool _disposed;

        public AudioOutputSession(IWavePlayer player, AudioOutputBackendInfo info, IDisposable ownedDevice = null)
        {
            Player = player ?? throw new ArgumentNullException(nameof(player));
            Info = info ?? AudioOutputBackendInfo.CreateDefault();
            _ownedDevice = ownedDevice;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try
            {
                Player.Stop();
            }
            catch
            {
            }

            try
            {
                Player.Dispose();
            }
            catch
            {
            }

            try
            {
                _ownedDevice?.Dispose();
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Фабрика аудиовыходов NAudio: WaveOutEvent, WASAPI Shared и WASAPI Exclusive
    /// с подбором поддерживаемого формата, конвертацией Float → PCM16/24 и безопасным откатом.
    /// </summary>
    internal static class AudioOutputFactory
    {
        public const int DefaultLatencyMs = 100;

        /// <summary>
        /// Вычисляет предпочтительную частоту дискретизации и разрядность для заданных настроек вывода.
        /// </summary>
        public static AudioOutputBackendInfo ResolveTargetFormat(
            AudioOutputApi requestedApi,
            string requestedDeviceId,
            IAudioDeviceEnumerator deviceEnumerator = null)
        {
            string normalizedId = (requestedDeviceId ?? string.Empty).Trim();

            if (requestedApi == AudioOutputApi.WaveOut)
            {
                string deviceName = AudioOutputDeviceInfo.SystemDefault.Name;
                bool fellBack = false;
                string effectiveId = normalizedId;
                string fallbackReason = null;

                if (!string.IsNullOrEmpty(normalizedId) && deviceEnumerator != null)
                {
                    IReadOnlyList<AudioOutputDeviceInfo> devices = deviceEnumerator.GetOutputDevices();
                    AudioOutputDeviceInfo found = devices.FirstOrDefault(d =>
                        string.Equals(d.Id, normalizedId, StringComparison.OrdinalIgnoreCase));
                    if (found != null)
                    {
                        deviceName = found.Name;
                    }
                    else
                    {
                        fellBack = true;
                        effectiveId = string.Empty;
                        fallbackReason = "Выбранное аудиоустройство отключено. Используется системное устройство по умолчанию.";
                    }
                }

                return new AudioOutputBackendInfo(
                    requestedApi,
                    AudioOutputApi.WaveOut,
                    normalizedId,
                    effectiveId,
                    deviceName,
                    AudioFormatNormalizer.DefaultMixerSampleRate,
                    32,
                    fellBack,
                    fallbackReason);
            }

            try
            {
                using (var enumerator = new MMDeviceEnumerator())
                using (MMDevice device = WasapiAudioDeviceEnumerator.ResolveMmDevice(
                    enumerator,
                    normalizedId,
                    out bool fellBackToDefault,
                    out string effectiveId,
                    out string effectiveName))
                {
                    if (device == null)
                    {
                        return new AudioOutputBackendInfo(
                            requestedApi,
                            AudioOutputApi.WaveOut,
                            normalizedId,
                            string.Empty,
                            AudioOutputDeviceInfo.SystemDefault.Name,
                            AudioFormatNormalizer.DefaultMixerSampleRate,
                            32,
                            isFallback: true,
                            fallbackReason: "Активные устройства WASAPI не найдены. Используется WaveOutEvent.");
                    }

                    int mixSampleRate = GetSafeMixSampleRate(device);
                    string deviceFallbackReason = fellBackToDefault
                        ? "Выбранное аудиоустройство отключено. Используется системное устройство по умолчанию."
                        : null;

                    if (requestedApi == AudioOutputApi.WasapiExclusive)
                    {
                        if (TryNegotiateExclusiveFormat(device, mixSampleRate, out int excRate, out int excBits))
                        {
                            return new AudioOutputBackendInfo(
                                requestedApi,
                                AudioOutputApi.WasapiExclusive,
                                normalizedId,
                                effectiveId,
                                effectiveName,
                                excRate,
                                excBits,
                                fellBackToDefault,
                                deviceFallbackReason);
                        }

                        // Не удалось подобрать Exclusive формат — откатываемся на WASAPI Shared.
                        string reason = fellBackToDefault
                            ? $"{deviceFallbackReason} WASAPI Exclusive недоступен для формата устройства — выполнен откат на WASAPI Shared."
                            : "WASAPI Exclusive недоступен для формата устройства — выполнен откат на WASAPI Shared.";

                        return new AudioOutputBackendInfo(
                            requestedApi,
                            AudioOutputApi.WasapiShared,
                            normalizedId,
                            effectiveId,
                            effectiveName,
                            mixSampleRate,
                            32,
                            isFallback: true,
                            fallbackReason: reason);
                    }

                    return new AudioOutputBackendInfo(
                        requestedApi,
                        AudioOutputApi.WasapiShared,
                        normalizedId,
                        effectiveId,
                        effectiveName,
                        mixSampleRate,
                        32,
                        fellBackToDefault,
                        deviceFallbackReason);
                }
            }
            catch (Exception ex)
            {
                return new AudioOutputBackendInfo(
                    requestedApi,
                    AudioOutputApi.WaveOut,
                    normalizedId,
                    string.Empty,
                    AudioOutputDeviceInfo.SystemDefault.Name,
                    AudioFormatNormalizer.DefaultMixerSampleRate,
                    32,
                    isFallback: true,
                    fallbackReason: $"WASAPI недоступен ({ex.Message}). Выполнен откат на WaveOutEvent.");
            }
        }

        /// <summary>
        /// Создаёт и инициализирует IWavePlayer для готового ISampleProvider-графа с поддержкой безопасного отката.
        /// </summary>
        public static AudioOutputSession CreateAndInitOutput(
            AudioOutputApi requestedApi,
            string requestedDeviceId,
            ISampleProvider sampleProvider,
            AudioOutputBackendInfo targetInfo,
            IAudioDeviceEnumerator deviceEnumerator = null)
        {
            if (sampleProvider == null)
                throw new ArgumentNullException(nameof(sampleProvider));

            string normalizedId = (requestedDeviceId ?? string.Empty).Trim();
            int actualRate = sampleProvider.WaveFormat.SampleRate;
            AudioOutputApi attemptApi = targetInfo?.EffectiveApi ?? requestedApi;
            bool priorFallback = targetInfo?.IsFallback ?? false;
            string priorReason = targetInfo?.FallbackReason;

            if (attemptApi == AudioOutputApi.WasapiExclusive)
            {
                if (TryCreateWasapiOutput(
                    AudioClientShareMode.Exclusive,
                    normalizedId,
                    sampleProvider,
                    targetInfo?.BitsPerSample ?? 32,
                    requestedApi,
                    priorFallback,
                    priorReason,
                    out AudioOutputSession exclusiveSession,
                    out string exclusiveError))
                {
                    return exclusiveSession;
                }

                priorFallback = true;
                priorReason = string.IsNullOrWhiteSpace(exclusiveError)
                    ? "WASAPI Exclusive занят или недоступен — выполнен откат на WASAPI Shared."
                    : $"WASAPI Exclusive недоступен ({exclusiveError}) — выполнен откат на WASAPI Shared.";
                attemptApi = AudioOutputApi.WasapiShared;
            }

            if (attemptApi == AudioOutputApi.WasapiShared)
            {
                if (TryCreateWasapiOutput(
                    AudioClientShareMode.Shared,
                    normalizedId,
                    sampleProvider,
                    32,
                    requestedApi,
                    priorFallback,
                    priorReason,
                    out AudioOutputSession sharedSession,
                    out string sharedError))
                {
                    return sharedSession;
                }

                priorFallback = true;
                priorReason = string.IsNullOrWhiteSpace(sharedError)
                    ? "WASAPI Shared недоступен — выполнен откат на WaveOutEvent."
                    : $"WASAPI Shared недоступен ({sharedError}) — выполнен откат на WaveOutEvent.";
            }

            return CreateWaveOutSession(
                requestedApi,
                normalizedId,
                sampleProvider,
                actualRate,
                priorFallback,
                priorReason,
                deviceEnumerator);
        }

        /// <summary>
        /// Оборачивает стерео IEEE Float ISampleProvider в IWaveProvider заданной битности (32f / 24 / 16).
        /// </summary>
        public static IWaveProvider WrapSampleProviderForBitDepth(ISampleProvider source, int bitsPerSample)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            switch (bitsPerSample)
            {
                case 16:
                    return new SampleToWaveProvider16(source);
                case 24:
                    return new SampleToWaveProvider24(source);
                default:
                    return new SampleToWaveProvider(source);
            }
        }

        /// <summary>
        /// Определяет лучший поддерживаемый формат среди кандидатов (используется и в тестах).
        /// </summary>
        public static bool TrySelectBestExclusiveCandidate(
            IEnumerable<(int SampleRate, int BitsPerSample)> candidates,
            Func<int, int, bool> isFormatSupported,
            out int selectedRate,
            out int selectedBits)
        {
            selectedRate = AudioFormatNormalizer.DefaultMixerSampleRate;
            selectedBits = 32;

            if (candidates == null || isFormatSupported == null)
                return false;

            foreach (var candidate in candidates)
            {
                if (candidate.SampleRate <= 0 || candidate.BitsPerSample <= 0)
                    continue;

                if (isFormatSupported(candidate.SampleRate, candidate.BitsPerSample))
                {
                    selectedRate = candidate.SampleRate;
                    selectedBits = candidate.BitsPerSample;
                    return true;
                }
            }

            return false;
        }

        private static bool TryNegotiateExclusiveFormat(
            MMDevice device,
            int preferredRate,
            out int selectedRate,
            out int selectedBits)
        {
            var rates = new List<int>();
            AddDistinctPositive(rates, preferredRate);
            AddDistinctPositive(rates, 48000);
            AddDistinctPositive(rates, 44100);

            var candidates = new List<(int SampleRate, int BitsPerSample)>();
            foreach (int rate in rates)
            {
                candidates.Add((rate, 32));
                candidates.Add((rate, 24));
                candidates.Add((rate, 16));
            }

            return TrySelectBestExclusiveCandidate(
                candidates,
                (rate, bits) =>
                {
                    try
                    {
                        WaveFormat fmt = CreateCandidateWaveFormat(rate, bits);
                        return device.AudioClient.IsFormatSupported(AudioClientShareMode.Exclusive, fmt);
                    }
                    catch
                    {
                        return false;
                    }
                },
                out selectedRate,
                out selectedBits);
        }

        private static WaveFormat CreateCandidateWaveFormat(int sampleRate, int bitsPerSample)
        {
            if (bitsPerSample == 32)
                return WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, AudioFormatNormalizer.MixerChannels);

            return new WaveFormat(sampleRate, bitsPerSample, AudioFormatNormalizer.MixerChannels);
        }

        private static bool TryCreateWasapiOutput(
            AudioClientShareMode shareMode,
            string requestedDeviceId,
            ISampleProvider sampleProvider,
            int bitsPerSample,
            AudioOutputApi requestedApi,
            bool priorFallback,
            string priorReason,
            out AudioOutputSession session,
            out string errorMessage)
        {
            session = null;
            errorMessage = null;

            MMDeviceEnumerator enumerator = null;
            MMDevice device = null;
            try
            {
                enumerator = new MMDeviceEnumerator();
                device = WasapiAudioDeviceEnumerator.ResolveMmDevice(
                    enumerator,
                    requestedDeviceId,
                    out bool fellBackToDefault,
                    out string effectiveId,
                    out string effectiveName);

                if (device == null)
                {
                    device?.Dispose();
                    enumerator.Dispose();
                    errorMessage = "Устройство вывода не найдено.";
                    return false;
                }

                bool[] eventSyncAttempts = shareMode == AudioClientShareMode.Exclusive
                    ? new[] { true, false }
                    : new[] { true, false };

                Exception lastEx = null;
                IWaveProvider waveProvider = shareMode == AudioClientShareMode.Exclusive
                    ? WrapSampleProviderForBitDepth(sampleProvider, bitsPerSample)
                    : new SampleToWaveProvider(sampleProvider);

                foreach (bool useEventSync in eventSyncAttempts)
                {
                    WasapiOut wasapi = null;
                    try
                    {
                        wasapi = new WasapiOut(device, shareMode, useEventSync, DefaultLatencyMs);
                        wasapi.Init(waveProvider);

                        bool isFallback = priorFallback || fellBackToDefault;
                        string reason = priorReason;
                        if (fellBackToDefault && string.IsNullOrWhiteSpace(reason))
                            reason = "Выбранное аудиоустройство отключено. Используется системное устройство по умолчанию.";

                        var effectiveApi = shareMode == AudioClientShareMode.Exclusive
                            ? AudioOutputApi.WasapiExclusive
                            : AudioOutputApi.WasapiShared;

                        var info = new AudioOutputBackendInfo(
                            requestedApi,
                            effectiveApi,
                            requestedDeviceId,
                            effectiveId,
                            effectiveName,
                            sampleProvider.WaveFormat.SampleRate,
                            shareMode == AudioClientShareMode.Exclusive ? bitsPerSample : 32,
                            isFallback,
                            reason);

                        session = new AudioOutputSession(wasapi, info, new CompositeDisposable(device, enumerator));
                        return true;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        try
                        {
                            wasapi?.Dispose();
                        }
                        catch
                        {
                        }
                    }
                }

                device.Dispose();
                enumerator.Dispose();
                errorMessage = lastEx?.Message ?? "Ошибка инициализации WASAPI.";
                return false;
            }
            catch (Exception ex)
            {
                device?.Dispose();
                enumerator?.Dispose();
                errorMessage = ex.Message;
                return false;
            }
        }

        private static AudioOutputSession CreateWaveOutSession(
            AudioOutputApi requestedApi,
            string requestedDeviceId,
            ISampleProvider sampleProvider,
            int sampleRate,
            bool isFallback,
            string fallbackReason,
            IAudioDeviceEnumerator deviceEnumerator)
        {
            int deviceNumber = -1;
            string effectiveId = string.Empty;
            string effectiveName = AudioOutputDeviceInfo.SystemDefault.Name;

            if (!string.IsNullOrWhiteSpace(requestedDeviceId) && deviceEnumerator != null)
            {
                IReadOnlyList<AudioOutputDeviceInfo> devices = deviceEnumerator.GetOutputDevices();
                AudioOutputDeviceInfo target = devices.FirstOrDefault(d =>
                    string.Equals(d.Id, requestedDeviceId, StringComparison.OrdinalIgnoreCase));

                if (target != null)
                {
                    effectiveId = target.Id;
                    effectiveName = target.Name;
                    deviceNumber = MatchWaveOutDeviceNumber(target.Name);
                }
                else
                {
                    isFallback = true;
                    if (string.IsNullOrWhiteSpace(fallbackReason))
                        fallbackReason = "Выбранное аудиоустройство отключено. Используется системное устройство по умолчанию.";
                }
            }

            var waveOut = new WaveOutEvent
            {
                DesiredLatency = DefaultLatencyMs,
                DeviceNumber = deviceNumber
            };

            try
            {
                waveOut.Init(sampleProvider);
            }
            catch
            {
                waveOut.Dispose();
                throw;
            }

            var info = new AudioOutputBackendInfo(
                requestedApi,
                AudioOutputApi.WaveOut,
                requestedDeviceId,
                effectiveId,
                effectiveName,
                sampleRate,
                32,
                isFallback,
                fallbackReason);

            return new AudioOutputSession(waveOut, info);
        }

        private static int MatchWaveOutDeviceNumber(string friendlyName)
        {
            if (string.IsNullOrWhiteSpace(friendlyName))
                return -1;

            string cleaned = friendlyName.Replace(" (по умолчанию)", string.Empty).Trim();
            int count = WaveOut.DeviceCount;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    WaveOutCapabilities caps = WaveOut.GetCapabilities(i);
                    string product = caps.ProductName ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(product) &&
                        (cleaned.StartsWith(product, StringComparison.OrdinalIgnoreCase) ||
                         product.StartsWith(cleaned.Substring(0, Math.Min(cleaned.Length, 20)), StringComparison.OrdinalIgnoreCase)))
                    {
                        return i;
                    }
                }
                catch
                {
                }
            }

            return -1;
        }

        private static int GetSafeMixSampleRate(MMDevice device)
        {
            try
            {
                int rate = device?.AudioClient?.MixFormat?.SampleRate ?? 0;
                return rate >= 8000 ? rate : AudioFormatNormalizer.DefaultMixerSampleRate;
            }
            catch
            {
                return AudioFormatNormalizer.DefaultMixerSampleRate;
            }
        }

        private static void AddDistinctPositive(List<int> list, int value)
        {
            if (value >= 8000 && !list.Contains(value))
                list.Add(value);
        }

        private sealed class CompositeDisposable : IDisposable
        {
            private readonly IDisposable _first;
            private readonly IDisposable _second;
            private bool _disposed;

            public CompositeDisposable(IDisposable first, IDisposable second)
            {
                _first = first;
                _second = second;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                try { _first?.Dispose(); } catch { }
                try { _second?.Dispose(); } catch { }
            }
        }
    }
}
