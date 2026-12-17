# Smooth Audio Soft Fade (Fade-in / Fade-out)

Status: ready-for-agent

## Problem Statement

Currently, `NAudioPlayerService` starts, pauses, stops, and switches tracks instantaneously. Stopping or pausing mid-waveform creates audible clicks and abrupt cutoffs, while switching tracks manually drops the previous track dead before starting the next one.

## Solution

Add a sample-accurate, per-frame fade envelope (`FadeGain` in `[0..1]`) directly inside `EqualizerSampleProvider` and orchestrate smooth transitions inside `NAudioPlayerService`:
- **Play / Resume**: smooth fade-in over `FadeDurationMs` (reversing smoothly from the current gain if resuming mid-fade-out).
- **Pause / Stop**: smooth fade-out over `FadeDurationMs` before pausing/stopping `WaveOutEvent` (instant completion on repeated Stop or when already paused/stopped).
- **Track Switch (`Load` while playing)**: detach the outgoing stream into a single short-lived fade-out tail (capped at most one tail, immediately disposed on rapid skip, same-file reload, `Unload`, or `Dispose`) while synchronously opening the new track so it fades in seamlessly without breaking synchronous playback commands.
- **Explicit `FadeOut(int durationMs)`**: allow callers (such as Sleep Timer) to trigger a custom-duration fade-out cleanly.
- **User configuration & persistence**: expose presets (`Выкл / 250 мс (default) / 500 мс / 1000 мс`) inside the `BtnTrayOptions` menu (visible in both Full and Window Shade modes) and persist `FadeDurationMs` in `SessionState` with full backward compatibility for legacy `sessionState.xml`.

## Implementation Decisions

- **Workspace boundary**: Strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`.
- **`Models/AudioFadePresets.cs`**: Standard durations (`0`, `250`, `500`, `1000`), default `250 ms`, max `5000 ms`, `NormalizeDurationMs(int)`.
- **`Models/SessionState.cs`**: Add `FadeDurationMs` defaulting to `250` so legacy XML without `<FadeDurationMs>` loads cleanly as `250`.
- **`Services/EqualizerSampleProvider.cs`**: Per-frame linear envelope ramp synchronized cleanly across all channels, applied in both EQ-active and EQ-bypass code paths; completion callback invoked outside locks.
- **`Services/IAudioPlayerService.cs` & `NAudioPlayerService.cs`**: Add `int FadeDurationMs { get; set; }` and `void FadeOut(int durationMs)`. Guard deferred pause/stop callbacks with generation + operation IDs so stale callbacks are always ignored.
- **`ViewModels/MainViewModel.cs` & `Views/MainWindow.xaml`**: Expose `FadeDurationMs`, `SetFadeDurationCommand`, boolean preset indicators (`IsFadeOff`, `IsFade250`, `IsFade500`, `IsFade1000`), early-edit guard across `InitializeAsync`, persistence on `Shutdown`, and submenu inside `TrayOptionsMenu`.
- **Versioning**: Bump `Properties/AssemblyInfo.cs` to `0.10.0-beta.1`.

## Testing Decisions

- **DSP seam (`EqualizerSampleProvider`)**: Verify sample-level monotonic fade-in (`0 -> 1`), fade-out (`1 -> 0`) + completion callback, mid-fade reversal, immediate set/cancel, and bypass compatibility.
- **Persistence seam (`SessionState` & `XmlSessionStateService`)**: Verify `FadeDurationMs` round-trip, negative/overflow clamping, and legacy XML defaulting to `250`.
- **ViewModel & UI seam (`MainViewModel`, `NAudioPlayerService`, `MainWindow` STA)**: Verify `SetFadeDurationCommand` syncs `IAudioPlayerService.FadeDurationMs`, respects early edits before `InitializeAsync`, persists on `Shutdown`, and `TrayOptionsMenu` exposes all 4 presets cleanly in WPF UI.
