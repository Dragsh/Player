# System Tray Icon, Minimize-to-Tray & Track Change Notifications

Status: ready-for-agent

## Problem Statement

Simple Winamp (`Task_3`) runs as a desktop audio player that listeners typically keep playing in the background while working in other applications. Currently, minimizing the window leaves it occupying space on the Windows taskbar, there is no quick notification-area menu to control playback (`Play/Pause`, `Previous`, `Next`, `Stop`, `Mute`, `Exit`) without restoring the window, and listeners get no non-intrusive popup notification when a new track starts playing automatically.

## Solution

Introduce a native Windows notification-area (system tray) integration behind a clean `ITrayIconService` abstraction implemented with `.NET Framework`'s built-in `System.Windows.Forms.NotifyIcon` (zero external NuGet packages) and wired in the `App.xaml.cs` Composition Root. The tray icon displays the player's `songplaylist.ico` with a live playback tooltip (safely clamped to the 63-character Windows `NotifyIcon.Text` limit), restores and activates the main window on left-click/double-click, and provides a localized Russian context menu (`Показать окно` / `Свернуть в трей`, `Воспроизвести` / `Пауза`, `Предыдущий трек`, `Следующий трек`, `Остановить`, `Без звука`, `Сворачивать в трей`, `Уведомления о треках`, `Выход`). Add a compact tray-menu button on the main playback deck (`BtnTrayOptions`) so users can hide to tray on demand or toggle both persistent preferences (`MinimizeToTray`, `ShowTrackNotifications`) from either the main window or the tray menu, with full backward-compatible persistence in `sessionState.xml` and balloon notifications on track changes.

## User Stories

1. As a listener, I want a Simple Winamp icon in the Windows system tray while the player is running, so that I can control playback and manage the window even when working in other applications.
2. As a listener, I want the tray icon tooltip to show the app name and the current track/playback state (safely truncated to Windows' 63-character limit), so that hovering over the icon tells me what is playing.
3. As a listener, I want to right-click the tray icon to open a localized Russian context menu with `Показать окно` / `Свернуть в трей`, `Воспроизвести` / `Пауза`, `Предыдущий трек`, `Следующий трек`, `Остановить`, `Без звука`, `Сворачивать в трей`, `Уведомления о треках`, and `Выход`, so that I can control everything without leaving my current app.
4. As a listener, I want playback menu items in the tray (`Воспроизвести` / `Пауза`, `Предыдущий трек`, `Следующий трек`, `Остановить`) to reflect current playlist and playback state dynamically (disabled when no tracks/media, switching label between `Воспроизвести` and `Пауза`, checked mark on `Без звука`).
5. As a listener, I want to click or double-click the tray icon to restore and activate the main player window from the tray or taskbar.
6. As a listener, I want an optional `Сворачивать в трей` setting (off by default) so that minimizing the window hides it from the taskbar into the system tray when enabled, while keeping normal taskbar minimizing when disabled.
7. As a listener, I want to be able to hide the window to the tray on demand via the playback deck tray menu (`BtnTrayOptions`) or the tray context menu (`Свернуть в трей`), even when automatic minimize-to-tray is off.
8. As a listener, I want the visualizer render timer to pause automatically while the window is hidden in the tray and resume cleanly when restored, so hidden playback wastes zero UI rendering CPU.
9. As a listener, I want optional popup notifications (`Уведомления о треках`, on by default) whenever a new track starts playing (manual switch, Play from Stopped, or automatic `MediaEnded` advance), without spamming notifications when merely resuming from pause, restoring a paused session on startup, or failing on a broken track.
10. As a listener, I want to exit the application cleanly from the tray context menu (`Выход`), saving my playlist, equalizer, session state, and last valid visible `WindowBounds` (even if exiting while hidden in the tray) and removing the tray icon cleanly with no ghost icon left behind.
11. As a listener, I want `MinimizeToTray` and `ShowTrackNotifications` to persist across restarts in `sessionState.xml`, with older session XML files safely defaulting to `MinimizeToTray = false` and `ShowTrackNotifications = true`, and early user edits before `InitializeAsync` finishes never overwritten.

## Implementation Decisions

- **Workspace boundary**: All production code, project references, resources, tests, and version metadata live strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`. `Task_1` and `Task_2` remain untouched.
- **Zero-NuGet WinForms encapsulation (`ITrayIconService` & `WinFormsTrayIconService`)**:
  - Add framework assembly references `System.Drawing` and `System.Windows.Forms` to `Task_3.csproj`.
  - Define `Models/TrayIconState.cs` (immutable snapshot of visibility, tooltip, hidden-to-tray flag, playback/track/mute flags, and tray toggle flags) and `Services/ITrayIconService.cs` (`IDisposable`, `UpdateState`, `ShowTrackNotification`, and action events).
  - Implement `Services/WinFormsTrayIconService.cs` wrapping `System.Windows.Forms.NotifyIcon` and `ContextMenuStrip` completely inside `Services/`, loading `pack://application:,,,/Task_3;component/Images/songplaylist.ico` with safe fallback to `SystemIcons.Application`, enforcing `MaxToolTipLength = 63` on `NotifyIcon.Text`, and ensuring `NotifyIcon.Visible = false` + `Dispose()` on teardown.
  - Wire `new WinFormsTrayIconService()` in `App.xaml.cs` and keep `ITrayIconService trayIcon = null` as an optional constructor parameter on `MainViewModel` so headless unit tests and existing STA UI tests remain unaffected and never leak real OS tray icons.
- **Session persistence (`SessionState`)**:
  - Extend `SessionState` with `bool MinimizeToTray` (default `false`) and `bool ShowTrackNotifications` (default `true`).
  - Include both in `CreateDefault()` and `Normalize()`. Because `ShowTrackNotifications` defaults to `true` in `SessionState`'s constructor, legacy `sessionState.xml` files omitting the element safely deserialize to `true`.
- **ViewModel coordination (`MainViewModel`)**:
  - Expose `IsTrayAvailable`, `MinimizeToTray`, `ShowTrackNotifications`, `IsWindowHiddenToTray`, `HideToTrayCommand`, `RestoreWindowCommand`, `RequestExitCommand`, and `TrayOptionsToolTip`.
  - Expose view events `HideToTrayRequested`, `RestoreWindowRequested`, and `ExitRequested` so `MainWindow` handles WPF window visibility/taskbar/closing cleanly without `MainViewModel` depending on `System.Windows.Window`.
  - Guard `MinimizeToTray` and `ShowTrackNotifications` with early-edit flags (`_hasUserModifiedMinimizeToTray`, `_hasUserModifiedShowTrackNotifications`) during `InitializeAsync`, and save them in `CreateSessionStateSnapshot()`.
  - Sync `ITrayIconService.UpdateState(...)` on initialization, playback/track/mute/playlist changes, window hidden state changes, and tray preference changes.
  - Trigger `ITrayIconService.ShowTrackNotification(...)` only when `ShowTrackNotifications == true`, `_audioPlayer.HasMedia == true`, playback transitions to `Playing` with a non-null track, and the track differs from `_lastNotifiedTrack` (cleared on `Stop`, `Clear`, `Unload`, or `MediaFailed`).
  - Unsubscribe from tray events and dispose `ITrayIconService` during `Dispose()` / `Shutdown()`.
- **MainWindow integration (`Views/MainWindow.xaml` & `.xaml.cs`)**:
  - Add a compact `BtnTrayOptions` button next to `BtnToggleCompactMode` in `PlaybackControlsBar` with a crisp vector tray icon (themed with `{DynamicResource ActionButtonForegroundBrush}`), visible in both full and Window Shade modes, opening `TrayOptionsMenu` (`Свернуть в трей`, `Сворачивать в трей при минимизации`, `Уведомления о треках`).
  - In `Window_StateChanged`, remember `_lastNonMinimizedWindowState` when not minimized; when `WindowState == WindowState.Minimized && _viewModel.MinimizeToTray && _viewModel.IsTrayAvailable`, capture valid `WindowBounds`, close `TrackDetailsPopup`, hide from taskbar (`ShowInTaskbar = false; Hide();`), mark `_viewModel.SetWindowHiddenToTray(true)`, and pause the visualizer timer.
  - Handle `HideToTrayRequested`, `RestoreWindowRequested` (restoring `ShowInTaskbar = true`, `Show()`, non-minimized `WindowState`, `Activate()`, visualizer timer sync), and `ExitRequested` (`Close()`).
  - Ensure `SyncVisualizerTimerState()` and `VisualizerTimer_Tick()` treat `!IsVisible || _viewModel.IsWindowHiddenToTray` identically to `WindowState == WindowState.Minimized`.
  - Ensure `Window_Closing` does not overwrite valid previously captured `WindowBounds` when closing while hidden in tray.
- **Localization (`Properties/Resources.resx` & `.Designer.cs`)**:
  - Centralize all Russian tray menu labels, tooltips, and notification titles in `Resources.resx`.
- **Versioning**:
  - Synchronously update `Properties/AssemblyInfo.cs` to `0.8.0-beta.1` (`AssemblyVersion("0.8.0.0")`, `AssemblyFileVersion("0.8.0.1")`, `AssemblyInformationalVersion("0.8.0-beta.1")`) per `AGENTS.md`.

## Testing Decisions

- **Seams**:
  1. **Persistence seam (`SessionState` & `XmlSessionStateService`)**: Verify `MinimizeToTray` and `ShowTrackNotifications` round-trip atomically and legacy XML without those elements defaults to `MinimizeToTray = false` and `ShowTrackNotifications = true`.
  2. **Formatting & WinForms tray adapter seam (`TrayIconState` & `WinFormsTrayIconService`)**: Verify tooltip formatting & 63-character truncation for long track titles, notification text formatting, and real `WinFormsTrayIconService` instantiation, state sync, and idempotent `Dispose()` without throwing.
  3. **ViewModel seam (`MainViewModel` + `FakeTrayIconService`)**: Verify tray state synchronization on play/pause/stop/mute/playlist changes, tray context-menu event handling (`PlayPause`, `Next`, `Previous`, `Stop`, `ToggleMute`, `ToggleMinimizeToTray`, `ToggleTrackNotifications`, `RestoreOrToggleWindow`, `Exit`), track-change notifications (fires on new track & auto-advance, suppressed on pause/resume, suppressed on broken track, suppressed when disabled), early user-edit preservation across `InitializeAsync`, and persistence + tray disposal on `Shutdown`.
  4. **WPF UI seam (`MainWindow` in STA + `FakeTrayIconService`)**: Verify `BtnTrayOptions` and `TrayOptionsMenu` bindings in full & Window Shade modes, minimizing with `MinimizeToTray = true` hides window from taskbar and updates `IsWindowHiddenToTray`, tray restore brings window back visible with `ShowInTaskbar = true`, and tray `ExitRequested` closes window cleanly while preserving valid `WindowBounds` in `SessionState`.

## Out of Scope

- Minimize/Close-button interception on clicking `X` ("Close to tray") — closing the window via `X` still exits the application predictably.
- Global system-wide hotkeys outside the app window (e.g., `RegisterHotKey` Win32 hooks).
- Custom toast notification templates with embedded album art via WinRT/UWP `ToastNotificationManager`.
- Changes to `Task_1` or `Task_2`.
