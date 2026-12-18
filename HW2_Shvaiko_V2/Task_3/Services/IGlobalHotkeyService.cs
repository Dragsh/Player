using System;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Аргументы события срабатывания глобальной системной горячей клавиши.
    /// </summary>
    public sealed class GlobalHotkeyPressedEventArgs : EventArgs
    {
        public GlobalHotkeyPressedEventArgs(GlobalHotkeyBinding binding)
        {
            Binding = binding ?? throw new ArgumentNullException(nameof(binding));
        }

        public GlobalHotkeyBinding Binding { get; }

        public GlobalHotkeyAction Action => Binding.Action;
    }

    /// <summary>
    /// Контракт регистрации и обработки глобальных системных горячих клавиш Windows.
    /// </summary>
    public interface IGlobalHotkeyService : IDisposable
    {
        bool IsEnabled { get; }

        GlobalHotkeyRegistrationResult LastRegistrationResult { get; }

        event EventHandler<GlobalHotkeyPressedEventArgs> HotkeyPressed;

        GlobalHotkeyRegistrationResult SetEnabled(bool enabled);
    }
}
