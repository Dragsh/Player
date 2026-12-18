# Global System Hotkeys (Background & Tray Playback Control)

Status: ready-for-agent

## Problem Statement

Simple Winamp (`Task_3`) already supports in-window keyboard shortcuts and system tray background playback (`v0.8.0-beta.1`), but keyboard controls stop working as soon as the player loses focus, is minimized to the taskbar, or is hidden in the system tray. Listeners working in other applications must switch windows or open the tray context menu to pause, skip tracks, adjust volume, mute, or summon the player window.

## Solution

Add opt-in global system-wide hotkeys via the native Win32 `RegisterHotKey` / `UnregisterHotKey` API (`user32.dll`, zero external NuGet packages) encapsulated behind an `IGlobalHotkeyService` abstraction (`Win32GlobalHotkeyService`) with a dedicated hidden `HWND_MESSAGE` (`HwndSource`) message window running on the WPF UI thread. This keeps `MainWindow` free of Win32 P/Invoke and ensures global shortcuts work identically whether the window is focused, unfocused, minimized, or hidden in the tray. Expose a persistent `GlobalHotkeysEnabled` toggle (off by default to avoid hijacking keys unexpectedly) in both `TrayOptionsMenu` (with a built-in shortcut cheat-sheet and live registration status) and the system tray context menu, persisted with backward compatibility in `sessionState.xml`.

## User Stories

1. As a listener, I want an opt-in `Глобальные горячие клавиши` toggle (off by default) in both the playback deck options menu (`BtnTrayOptions`) and the system tray context menu, so that Simple Winamp only claims system-wide shortcuts when I explicitly enable them.
2. As a listener, I want hardware multimedia keys (`Media Play/Pause`, `Media Next`, `Media Prev`, `Media Stop`) and layout-independent `Ctrl+Alt` shortcuts (`Ctrl+Alt+Space`, `Ctrl+Alt+→`, `Ctrl+Alt+←`, `Ctrl+Alt+S`, `Ctrl+Alt+↑`, `Ctrl+Alt+↓`, `Ctrl+Alt+M`, `Ctrl+Alt+W`) to control playback, volume, mute, and window visibility even while Simple Winamp is minimized or hidden in the tray.
3. As a listener, I want holding `Ctrl+Alt+↑` or `Ctrl+Alt+↓` to smoothly repeat volume adjustments, while discrete playback/toggle shortcuts (`Play/Pause`, `Next`, `Prev`, `Stop`, `Mute`, `Show/Hide`) use `MOD_NOREPEAT` so holding a key does not trigger rapid double toggles.
4. As a listener, I want `Ctrl+Alt+W` to bring Simple Winamp to the foreground whenever it is hidden in the tray, minimized, or behind other windows, and hide it to the tray (or minimize it if no tray is available) when it is already active in the foreground.
5. As a listener, I want global hotkey registration to stay resilient when another application (e.g., a browser or another media player) has already claimed one or more shortcuts: remaining bindings still register cleanly, conflicts are logged via `IErrorLogService` without blocking popups, and the menu status/tooltip clearly shows how many hotkeys are active.
6. As a listener, I want hardware `VolumeMute` / `VolumeUp` / `VolumeDown` keys NOT to be hijacked globally so Windows master volume keys continue working normally outside the player.
7. As a listener, I want `GlobalHotkeysEnabled` to persist across restarts in `sessionState.xml`, with older XML files safely defaulting to `false`, early user edits before `InitializeAsync` completes never overwritten, and all OS hotkeys cleanly unregistered when disabling the option or closing the app.

## Implementation Decisions

- **Workspace boundary**: All production code, tests, resources, and version updates stay strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`. `Task_1` and `Task_2` are untouched.
- **Models (`Models/GlobalHotkeyAction.cs`, `GlobalHotkeyBinding.cs`, `GlobalHotkeyRegistrationResult.cs`)**:
  - `GlobalHotkeyAction`: `PlayPause`, `NextTrack`, `PreviousTrack`, `Stop`, `VolumeUp`, `VolumeDown`, `ToggleMute`, `ToggleWindowVisibility`.
  - `GlobalHotkeyModifiers` (`[Flags] uint`): `None = 0x0000`, `Alt = 0x0001`, `Control = 0x0002`, `Shift = 0x0004`, `Win = 0x0008`, `NoRepeat = 0x4000`.
  - `GlobalHotkeyBinding`: immutable binding descriptor (`Id`, `Action`, `Modifiers`, `VirtualKey`, `DisplayGesture`) plus static `DefaultBindings` (12 bindings across 8 actions: 4 hardware media keys + 8 `Ctrl+Alt` shortcuts).
  - `GlobalHotkeyRegistrationResult`: immutable registration summary (`IsEnabled`, `TotalBindings`, `RegisteredCount`, `FailedBindings`, `HasConflicts`, `AllRegistered`, `Disabled`).
- **Service contract & Win32 implementation (`Services/IGlobalHotkeyService.cs`, `Services/Win32GlobalHotkeyService.cs`)**:
  - `IGlobalHotkeyService : IDisposable` exposes `IsEnabled`, `LastRegistrationResult`, `event EventHandler<GlobalHotkeyPressedEventArgs> HotkeyPressed`, and `GlobalHotkeyRegistrationResult SetEnabled(bool enabled)`.
  - `Win32GlobalHotkeyService` lazily creates a message-only `HwndSource` (`ParentWindow = new IntPtr(-3)` `HWND_MESSAGE`) on the WPF UI thread when enabled for the first time, registers each binding independently via `user32.dll` `RegisterHotKey`, unregisters only registered IDs on disable/dispose, and dispatches `WM_HOTKEY` (`0x0312`) directly on the UI thread.
  - Injects an internal `IWin32HotkeyApi` seam (backed by `NativeMethods.RegisterHotKey`/`UnregisterHotKey` in production) and internal `ProcessHotkeyMessage(int)` so unit tests can deterministically test registration, partial conflicts, `WM_HOTKEY` dispatch, toggle off/on, and teardown without fighting real OS-wide hotkey occupancy.
  - Logs partial/failed registrations via optional `IErrorLogService` (`"GlobalHotkeys"` category).
  - Wired in `App.xaml.cs` Composition Root alongside a shared `FileErrorLogService`; kept as an optional constructor parameter (`IGlobalHotkeyService globalHotkeys = null`) on `MainViewModel` so existing unit/STA tests remain isolated and never touch real OS hotkeys.
- **Session persistence (`Models/SessionState.cs`)**:
  - Add `public bool GlobalHotkeysEnabled { get; set; }` (defaults to `false`), preserved in `CreateDefault()` and `Normalize()`. Legacy `sessionState.xml` without the element deserializes to `false`.
- **Tray icon integration (`Models/TrayIconState.cs`, `Services/ITrayIconService.cs`, `Services/WinFormsTrayIconService.cs`)**:
  - Extend `TrayIconState` with `bool GlobalHotkeysEnabled` (default `false` in constructor for backward compatibility).
  - Extend `ITrayIconService` with `event EventHandler ToggleGlobalHotkeysRequested` and add a checkable `Глобальные горячие клавиши` menu item in `WinFormsTrayIconService`.
- **ViewModel & MainWindow (`ViewModels/MainViewModel.cs`, `Views/MainWindow.xaml` & `.xaml.cs`)**:
  - Expose `IsGlobalHotkeysAvailable`, `GlobalHotkeysEnabled`, `GlobalHotkeysRegistrationResult`, `HasGlobalHotkeyConflicts`, `GlobalHotkeysStatusText`, `GlobalHotkeysToolTip`, and `event EventHandler ToggleWindowActivationRequested`.
  - Guard `GlobalHotkeysEnabled` with `_hasUserModifiedGlobalHotkeys` during `InitializeAsync`, persist it in `CreateSessionStateSnapshot()`, and unsubscribe + dispose `_globalHotkeys` during `Dispose()`.
  - Route `HotkeyPressed` actions to existing commands (`TogglePlayPauseCommand`, `NextCommand`, `PreviousCommand`, `StopCommand`, `VolumeUpCommand`, `VolumeDownCommand`, `ToggleMuteCommand`) and `ToggleWindowActivationRequested`.
  - In `MainWindow`, handle `ToggleWindowActivationRequested`: if hidden in tray, not visible, minimized, or not active -> `RestoreWindowFromTray()`; otherwise -> `HideWindowToTray()` (if tray available) or `WindowState = WindowState.Minimized`.
  - In `MainWindow.xaml` (`TrayOptionsMenu`), add checkable `MenuGlobalHotkeys` (`Глобальные горячие клавиши`) and a compact `MenuGlobalHotkeysInfo` submenu showing the live registration status (`MenuGlobalHotkeysStatus`) and shortcut cheat-sheet.
- **Localization (`Properties/Resources.resx` & `.Designer.cs`)**:
  - Centralize Russian strings for global hotkey menu items, tooltips, and status/conflict summaries in `Resources.resx`.
- **Versioning**:
  - Synchronously bump `Properties/AssemblyInfo.cs` to `0.14.0-beta.1` (`AssemblyVersion("0.14.0.0")`, `AssemblyFileVersion("0.14.0.1")`, `AssemblyInformationalVersion("0.14.0-beta.1")`) per `AGENTS.md`.

## Testing Decisions

- **Seams**:
  1. **Persistence seam (`SessionState` & `XmlSessionStateService`)**: Verify `GlobalHotkeysEnabled` round-trips atomically and legacy XML without `<GlobalHotkeysEnabled>` defaults to `false`.
  2. **Win32 service seam (`Win32GlobalHotkeyService` + mock `IWin32HotkeyApi` + real Win32 STA smoke test)**: Verify all 12 default bindings (correct VK codes, `MOD_NOREPEAT` vs repeatable volume keys), partial conflict resilience + `IErrorLogService` logging, `WM_HOTKEY` routing, clean unregistration of only registered IDs on disable/dispose, idempotency, and a live STA Win32 `RegisterHotKey`/`UnregisterHotKey` smoke test with an isolated non-conflicting key (`Ctrl+Alt+Shift+F23`).
  3. **ViewModel seam (`MainViewModel` + `FakeGlobalHotkeyService` + `FakeTrayIconService`)**: Verify toggle on/off, all 8 hotkey actions routing cleanly (respecting empty playlist `CanExecute` and volume clamping), conflict status text/tooltip reporting, tray menu toggle synchronization, early user-edit preservation across `InitializeAsync`, and persistence + disposal on `Shutdown`.
  4. **WPF UI seam (`MainWindow` in STA + `FakeGlobalHotkeyService` + `FakeTrayIconService`)**: Verify `MenuGlobalHotkeys` binding and `MenuGlobalHotkeysStatus` updates in `TrayOptionsMenu`, plus `ToggleWindowVisibility` global hotkey restoring a hidden/minimized window and hiding an active visible window.

## Out of Scope

- User-customizable remapping of individual global key combinations (fixed safe default set is provided first).
- Low-level global keyboard hooks (`WH_KEYBOARD_LL`) or hijacking Windows system master volume keys (`VK_VOLUME_UP`, `VK_VOLUME_DOWN`, `VK_VOLUME_MUTE`).
- Changes to `Task_1` or `Task_2`.
