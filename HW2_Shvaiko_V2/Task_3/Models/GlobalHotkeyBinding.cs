using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Task_3.Models
{
    /// <summary>
    /// Флаги модификаторов Win32 RegisterHotKey (user32.dll).
    /// </summary>
    [Flags]
    public enum GlobalHotkeyModifiers : uint
    {
        None = 0x0000,
        Alt = 0x0001,
        Control = 0x0002,
        Shift = 0x0004,
        Win = 0x0008,
        NoRepeat = 0x4000
    }

    /// <summary>
    /// Неизменяемое описание одной глобальной горячей клавиши (Win32 VK + модификаторы + действие плеера).
    /// </summary>
    public sealed class GlobalHotkeyBinding
    {
        public const uint VkSpace = 0x20;
        public const uint VkLeft = 0x25;
        public const uint VkUp = 0x26;
        public const uint VkRight = 0x27;
        public const uint VkDown = 0x28;
        public const uint VkM = 0x4D;
        public const uint VkS = 0x53;
        public const uint VkW = 0x57;
        public const uint VkMediaNextTrack = 0xB0;
        public const uint VkMediaPrevTrack = 0xB1;
        public const uint VkMediaStop = 0xB2;
        public const uint VkMediaPlayPause = 0xB3;

        private const GlobalHotkeyModifiers CtrlAlt = GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Alt;
        private const GlobalHotkeyModifiers CtrlAltNoRepeat = CtrlAlt | GlobalHotkeyModifiers.NoRepeat;

        /// <summary>
        /// Стандартный набор глобальных клавиш Simple Winamp:
        /// аппаратные медиа-клавиши (без перехвата системной громкости) + раскладко-независимые Ctrl+Alt сочетания.
        /// </summary>
        public static IReadOnlyList<GlobalHotkeyBinding> DefaultBindings { get; } =
            new ReadOnlyCollection<GlobalHotkeyBinding>(new[]
            {
                new GlobalHotkeyBinding(1001, GlobalHotkeyAction.PlayPause, GlobalHotkeyModifiers.NoRepeat, VkMediaPlayPause, "Media Play/Pause"),
                new GlobalHotkeyBinding(1002, GlobalHotkeyAction.NextTrack, GlobalHotkeyModifiers.NoRepeat, VkMediaNextTrack, "Media Next"),
                new GlobalHotkeyBinding(1003, GlobalHotkeyAction.PreviousTrack, GlobalHotkeyModifiers.NoRepeat, VkMediaPrevTrack, "Media Prev"),
                new GlobalHotkeyBinding(1004, GlobalHotkeyAction.Stop, GlobalHotkeyModifiers.NoRepeat, VkMediaStop, "Media Stop"),
                new GlobalHotkeyBinding(1005, GlobalHotkeyAction.PlayPause, CtrlAltNoRepeat, VkSpace, "Ctrl+Alt+Space"),
                new GlobalHotkeyBinding(1006, GlobalHotkeyAction.NextTrack, CtrlAltNoRepeat, VkRight, "Ctrl+Alt+→"),
                new GlobalHotkeyBinding(1007, GlobalHotkeyAction.PreviousTrack, CtrlAltNoRepeat, VkLeft, "Ctrl+Alt+←"),
                new GlobalHotkeyBinding(1008, GlobalHotkeyAction.Stop, CtrlAltNoRepeat, VkS, "Ctrl+Alt+S"),
                new GlobalHotkeyBinding(1009, GlobalHotkeyAction.VolumeUp, CtrlAlt, VkUp, "Ctrl+Alt+↑"),
                new GlobalHotkeyBinding(1010, GlobalHotkeyAction.VolumeDown, CtrlAlt, VkDown, "Ctrl+Alt+↓"),
                new GlobalHotkeyBinding(1011, GlobalHotkeyAction.ToggleMute, CtrlAltNoRepeat, VkM, "Ctrl+Alt+M"),
                new GlobalHotkeyBinding(1012, GlobalHotkeyAction.ToggleWindowVisibility, CtrlAltNoRepeat, VkW, "Ctrl+Alt+W")
            });

        public GlobalHotkeyBinding(
            int id,
            GlobalHotkeyAction action,
            GlobalHotkeyModifiers modifiers,
            uint virtualKey,
            string displayGesture)
        {
            if (id <= 0)
                throw new ArgumentOutOfRangeException(nameof(id), "Идентификатор глобальной клавиши должен быть положительным.");

            if (virtualKey == 0)
                throw new ArgumentOutOfRangeException(nameof(virtualKey), "Код виртуальной клавиши не может быть нулевым.");

            Id = id;
            Action = action;
            Modifiers = modifiers;
            VirtualKey = virtualKey;
            DisplayGesture = string.IsNullOrWhiteSpace(displayGesture)
                ? $"0x{virtualKey:X2}"
                : displayGesture.Trim();
        }

        public int Id { get; }

        public GlobalHotkeyAction Action { get; }

        public GlobalHotkeyModifiers Modifiers { get; }

        public uint VirtualKey { get; }

        public string DisplayGesture { get; }
    }
}
