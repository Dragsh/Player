using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Task_3.Models
{
    /// <summary>
    /// Неизменяемая сводка результата регистрации набора глобальных горячих клавиш.
    /// </summary>
    public sealed class GlobalHotkeyRegistrationResult
    {
        private static readonly IReadOnlyList<GlobalHotkeyBinding> EmptyBindings =
            new ReadOnlyCollection<GlobalHotkeyBinding>(Array.Empty<GlobalHotkeyBinding>());

        public static GlobalHotkeyRegistrationResult Disabled { get; } =
            new GlobalHotkeyRegistrationResult(isEnabled: false, totalBindings: 0, registeredCount: 0, failedBindings: EmptyBindings);

        public GlobalHotkeyRegistrationResult(
            bool isEnabled,
            int totalBindings,
            int registeredCount,
            IEnumerable<GlobalHotkeyBinding> failedBindings = null)
        {
            IsEnabled = isEnabled;
            TotalBindings = Math.Max(0, totalBindings);
            RegisteredCount = Math.Max(0, Math.Min(registeredCount, TotalBindings));

            List<GlobalHotkeyBinding> failedList = failedBindings == null
                ? new List<GlobalHotkeyBinding>()
                : failedBindings.Where(b => b != null).ToList();
            FailedBindings = new ReadOnlyCollection<GlobalHotkeyBinding>(failedList);
        }

        public bool IsEnabled { get; }

        public int TotalBindings { get; }

        public int RegisteredCount { get; }

        public IReadOnlyList<GlobalHotkeyBinding> FailedBindings { get; }

        public bool HasConflicts => IsEnabled && FailedBindings.Count > 0;

        public bool AllRegistered => IsEnabled && TotalBindings > 0 && RegisteredCount == TotalBindings && FailedBindings.Count == 0;
    }
}
