using System.Collections.Generic;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Абстракция перечисления активных аудиоустройств вывода Windows (MMDeviceEnumerator).
    /// </summary>
    public interface IAudioDeviceEnumerator
    {
        /// <summary>
        /// Возвращает список активных устройств вывода звука (первым всегда идёт «Системное устройство по умолчанию»).
        /// </summary>
        IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices();

        /// <summary>
        /// Возвращает идентификатор текущего системного устройства вывода по умолчанию (или пустую строку при ошибке).
        /// </summary>
        string GetDefaultDeviceId();
    }
}
