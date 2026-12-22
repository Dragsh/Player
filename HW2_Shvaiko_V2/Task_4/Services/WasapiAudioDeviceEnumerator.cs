using System;
using System.Collections.Generic;
using NAudio.CoreAudioApi;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Реализация перечисления активных устройств вывода Windows поверх NAudio MMDeviceEnumerator.
    /// </summary>
    public sealed class WasapiAudioDeviceEnumerator : IAudioDeviceEnumerator
    {
        public IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices()
        {
            var result = new List<AudioOutputDeviceInfo>
            {
                AudioOutputDeviceInfo.SystemDefault
            };

            try
            {
                using (var enumerator = new MMDeviceEnumerator())
                {
                    string defaultId = TryGetDefaultDeviceId(enumerator);
                    MMDeviceCollection devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

                    for (int i = 0; i < devices.Count; i++)
                    {
                        using (MMDevice device = devices[i])
                        {
                            if (device == null)
                                continue;

                            bool isDefault = !string.IsNullOrEmpty(defaultId) &&
                                             string.Equals(device.ID, defaultId, StringComparison.OrdinalIgnoreCase);
                            string label = isDefault ? $"{device.FriendlyName} (по умолчанию)" : device.FriendlyName;
                            result.Add(new AudioOutputDeviceInfo(device.ID, label, isDefault));
                        }
                    }
                }
            }
            catch
            {
                // Возвращаем хотя бы системное устройство по умолчанию при сбое MMDevice API.
            }

            return result.AsReadOnly();
        }

        public string GetDefaultDeviceId()
        {
            try
            {
                using (var enumerator = new MMDeviceEnumerator())
                {
                    return TryGetDefaultDeviceId(enumerator);
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        internal static MMDevice ResolveMmDevice(
            MMDeviceEnumerator enumerator,
            string requestedDeviceId,
            out bool fellBackToDefault,
            out string effectiveDeviceId,
            out string effectiveDeviceName)
        {
            fellBackToDefault = false;
            effectiveDeviceId = string.Empty;
            effectiveDeviceName = AudioOutputDeviceInfo.SystemDefault.Name;

            if (!string.IsNullOrWhiteSpace(requestedDeviceId))
            {
                try
                {
                    MMDevice requested = enumerator.GetDevice(requestedDeviceId.Trim());
                    if (requested != null && requested.State == DeviceState.Active && requested.DataFlow == DataFlow.Render)
                    {
                        effectiveDeviceId = requested.ID ?? string.Empty;
                        effectiveDeviceName = requested.FriendlyName ?? effectiveDeviceName;
                        return requested;
                    }

                    requested?.Dispose();
                }
                catch
                {
                    // Устройство отключено или недоступно — откатываемся на устройство по умолчанию.
                }

                fellBackToDefault = true;
            }

            MMDevice defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (defaultDevice != null)
            {
                effectiveDeviceId = defaultDevice.ID ?? string.Empty;
                effectiveDeviceName = defaultDevice.FriendlyName ?? effectiveDeviceName;
            }

            return defaultDevice;
        }

        private static string TryGetDefaultDeviceId(MMDeviceEnumerator enumerator)
        {
            try
            {
                using (MMDevice def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    return def?.ID ?? string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
