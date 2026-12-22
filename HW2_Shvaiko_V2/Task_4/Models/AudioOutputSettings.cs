using System;

namespace Task_4.Models
{
    /// <summary>
    /// Режим (API) аудиовывода NAudio.
    /// </summary>
    public enum AudioOutputApi
    {
        WaveOut = 0,
        WasapiShared = 1,
        WasapiExclusive = 2
    }

    /// <summary>
    /// Описание активного устройства вывода звука Windows.
    /// </summary>
    public sealed class AudioOutputDeviceInfo
    {
        public string Id { get; }
        public string Name { get; }
        public bool IsDefault { get; }

        public AudioOutputDeviceInfo(string id, string name, bool isDefault = false)
        {
            Id = (id ?? string.Empty).Trim();
            Name = string.IsNullOrWhiteSpace(name) ? "Устройство по умолчанию" : name.Trim();
            IsDefault = isDefault;
        }

        public static AudioOutputDeviceInfo SystemDefault { get; } =
            new AudioOutputDeviceInfo(string.Empty, "Системное устройство по умолчанию", isDefault: true);

        public override string ToString() => Name;
    }

    /// <summary>
    /// Фактические параметры активного бэкенда вывода (с учётом возможного отката Exclusive → Shared или default-устройства).
    /// </summary>
    public sealed class AudioOutputBackendInfo
    {
        public AudioOutputApi RequestedApi { get; }
        public AudioOutputApi EffectiveApi { get; }
        public string RequestedDeviceId { get; }
        public string EffectiveDeviceId { get; }
        public string EffectiveDeviceName { get; }
        public int SampleRate { get; }
        public int BitsPerSample { get; }
        public bool IsFallback { get; }
        public string FallbackReason { get; }

        public AudioOutputBackendInfo(
            AudioOutputApi requestedApi,
            AudioOutputApi effectiveApi,
            string requestedDeviceId,
            string effectiveDeviceId,
            string effectiveDeviceName,
            int sampleRate,
            int bitsPerSample = 32,
            bool isFallback = false,
            string fallbackReason = null)
        {
            RequestedApi = requestedApi;
            EffectiveApi = effectiveApi;
            RequestedDeviceId = (requestedDeviceId ?? string.Empty).Trim();
            EffectiveDeviceId = (effectiveDeviceId ?? string.Empty).Trim();
            EffectiveDeviceName = string.IsNullOrWhiteSpace(effectiveDeviceName)
                ? "Системное устройство по умолчанию"
                : effectiveDeviceName.Trim();
            SampleRate = sampleRate > 0 ? sampleRate : 44100;
            BitsPerSample = bitsPerSample > 0 ? bitsPerSample : 32;
            IsFallback = isFallback;
            FallbackReason = (fallbackReason ?? string.Empty).Trim();
        }

        public static AudioOutputBackendInfo CreateDefault(int sampleRate = 44100) =>
            new AudioOutputBackendInfo(
                AudioOutputApi.WaveOut,
                AudioOutputApi.WaveOut,
                string.Empty,
                string.Empty,
                "Системное устройство по умолчанию",
                sampleRate,
                32);

        public static string GetApiDisplayName(AudioOutputApi api)
        {
            switch (api)
            {
                case AudioOutputApi.WasapiShared:
                    return "WASAPI Shared";
                case AudioOutputApi.WasapiExclusive:
                    return "WASAPI Exclusive";
                default:
                    return "WaveOutEvent";
            }
        }

        public string BuildShortSummary()
        {
            string apiName = GetApiDisplayName(EffectiveApi);
            string formatPart = BitsPerSample == 32
                ? $"{SampleRate / 1000.0:0.#} кГц / 32-bit float"
                : $"{SampleRate / 1000.0:0.#} кГц / {BitsPerSample}-bit PCM";
            return $"{apiName} · {EffectiveDeviceName} ({formatPart})";
        }
    }

    /// <summary>
    /// Данные события отката аудиовывода (например, WASAPI Exclusive → Shared или отключённое устройство).
    /// </summary>
    public sealed class OutputDeviceFallbackEventArgs : EventArgs
    {
        public AudioOutputBackendInfo BackendInfo { get; }
        public string Message { get; }

        public OutputDeviceFallbackEventArgs(AudioOutputBackendInfo backendInfo, string message)
        {
            BackendInfo = backendInfo;
            Message = (message ?? string.Empty).Trim();
        }
    }

    /// <summary>
    /// Данные события бесшовного (gapless) перехода на предзагруженный трек.
    /// </summary>
    public sealed class GaplessTransitionEventArgs : EventArgs
    {
        public string PreviousFilePath { get; }
        public string NextFilePath { get; }

        public GaplessTransitionEventArgs(string previousFilePath, string nextFilePath)
        {
            PreviousFilePath = previousFilePath ?? string.Empty;
            NextFilePath = nextFilePath ?? string.Empty;
        }
    }
}
