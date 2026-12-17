# Sleep Timer & Reusable Themed Input Prompt

Status: ready-for-agent

## Problem Statement

Listeners often play music before falling asleep and want the player to automatically pause, stop, or exit after a chosen duration or once the current track ends, with a gentle audio fade-out instead of a jarring abrupt stop. Additionally, both Sleep Timer ("Своё время...") and the upcoming User EQ Presets ("Сохранить пресет...") need a compact, themed modal text-input dialog.

## Solution

Add a full-featured **Sleep Timer** (`Countdown` with presets `15 / 30 / 45 / 60 / 90 min` or custom `1–480 min`, plus `AfterCurrentTrack` mode that temporarily overrides `Repeat`) with three selectable expiration actions (`Pause`, `Stop`, `Exit`), a 3-second smooth fade-out via `IAudioPlayerService.FadeOut` before expiration (when Soft Fade is enabled), live countdown display on a compact `BtnSleepTimer` deck button (visible in both Full and Window Shade modes) and in the system tray tooltip, and persistence of the default action in `SessionState`. Introduce a reusable themed `InputPromptWindow` + `InputPromptViewModel` behind `IDialogService.PromptText(...)`.

## Implementation Decisions

- **Workspace boundary**: Strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`.
- **Models**: `SleepTimerAction { Pause, Stop, Exit }`, `SleepTimerMode { Off, Countdown, AfterCurrentTrack }`, and `SessionState.SleepTimerDefaultAction` (default `Pause`, backward compatible with legacy XML).
- **Reusable Input Dialog**: `InputPromptViewModel`, `Views/InputPromptWindow.xaml` (styled with `{DynamicResource ...}` theme brushes, `Enter`/`Esc`, inline validation), exposed via `IDialogService.PromptText(...)`.
- **Deterministic tick seam (`MainViewModel.TickSleepTimer`)**: Driven by a 1-second `DispatcherTimer` in `MainWindow` only while `IsSleepTimerCountdown` is true; triggers 3-second fade-out once before expiration, executes `Pause`/`Stop`/`Exit` at zero, cancels `AfterCurrentTrack` on manual `Stop`/`ClearPlaylist`, and never persists an active countdown across restarts.
- **Versioning**: Bump `Properties/AssemblyInfo.cs` to `0.11.0-beta.1`.

## Testing Decisions

- Verify countdown ticks, 3-second fade-out trigger, all 3 actions (`Pause`/`Stop`/`Exit`), `AfterCurrentTrack` suppressing `RepeatMode.All`/`One`, auto-cancel on manual `Stop`/`Clear`, custom minutes validation (`1–480`), `SessionState` round-trip & legacy fallback, `InputPromptWindow` validation & Dark theme, and `MainWindow` `BtnSleepTimer` + `SleepTimerMenu` in STA UI.
