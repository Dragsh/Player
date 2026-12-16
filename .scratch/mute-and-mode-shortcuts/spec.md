# Mute Toggle & Quick Mode Shortcuts (`M`, `R`, `S`, `VolumeMute`)

Status: ready-for-agent

## Problem Statement

While `Task_3` supports volume stepping (`Up`/`Down`, `Ctrl+Up`/`Ctrl+Down`), `Shuffle`, and 3-state `RepeatMode` (`Off`/`All`/`One`), users still lack:
1. A quick **Mute** toggle button and `M` / `VolumeMute` hotkey that silences output while remembering the user's volume level across toggles and app restarts.
2. Single-key shortcuts for **Repeat** (`R`) and **Shuffle** (`S`) that work anywhere outside text inputs, menus, and open dropdowns.

## Solution

Implement strictly inside `HW2_Shvaiko_V2/Task_3`:

1. **Session persistence & localized resources**:
   - Add `IsMuted` (`bool`, default `false`) to `Models/SessionState.cs` (backward-compatible with existing `sessionState.xml` files that omit `<IsMuted>`).
   - Add localized Russian strings in `Properties/Resources.resx` / `Properties/Resources.Designer.cs` for `MuteButtonToolTipMuted`, `MuteButtonToolTipUnmuted`, and include `(R)` hints in repeat mode tooltips.

2. **Mute & mode commands in `MainViewModel`**:
   - Track logical `_volume` (`0..100`) and `_lastNonZeroVolume` alongside `_isMuted`.
   - When `IsMuted` is `true`, set `_audioPlayer.Volume = 0` while preserving logical `Volume`.
   - When `IsMuted` transitions to `false`, restore `_audioPlayer.Volume` to `_volume` (or `_lastNonZeroVolume` if `_volume == 0`).
   - Raising/setting `Volume > 0` while muted automatically unmutes and applies the new volume to `_audioPlayer.Volume`.
   - Add `ToggleMuteCommand`, `ToggleShuffleCommand`, and `MuteButtonToolTip`.
   - Persist and restore `IsMuted` in `ApplyLoadedSessionPreferences` / `CreateSessionStateSnapshot` (respecting early user edits via `_hasUserModifiedMute`).

3. **UI & keyboard routing in `Views/MainWindow.xaml` / `.xaml.cs`**:
   - Add compact vector speaker button `BtnMute` next to `VolumeSlider` (with active muted highlight and dimmed `VolumeSlider` opacity when muted).
   - Register `<KeyBinding Key="VolumeMute" Command="{Binding ToggleMuteCommand}"/>` in `Window.InputBindings`.
   - Handle `Key.M` (`ToggleMuteCommand`), `Key.R` (`CycleRepeatModeCommand`), and `Key.S` (`ToggleShuffleCommand`) in `Window_PreviewKeyDown` / `TryHandleShortcutKey` with existing focus protection (ignored inside `TxbPlaylistSearch`, menus, and open `ComboBox` dropdowns).

## Testing Decisions

Add dedicated unit and STA WPF UI tests in `MuteAndModeShortcutsTests.cs`:
1. `MainViewModel` mute/unmute lifecycle: silences `IAudioPlayerService.Volume` while preserving logical `Volume`, unmutes automatically on `Volume > 0` / `VolumeUpCommand`, restores `_lastNonZeroVolume` when unmuting from `0`, and `ToggleShuffleCommand` toggles `IsShuffle`.
2. `XmlSessionStateService` & `MainViewModel`: round-trips `IsMuted` in `sessionState.xml`, reads legacy XML without `<IsMuted>` as `false`, restores muted state with `audio.Volume == 0` while keeping saved `Volume`, and preserves early user mute edits during startup.
3. STA WPF UI test: verifies `BtnMute` toggle, `VolumeMute` `KeyBinding`, `M`/`R`/`S` keys in `Window_PreviewKeyDown`, and confirms typing `M`/`R`/`S` inside `TxbPlaylistSearch` or open `CmbEqualizerPreset` dropdown is NOT intercepted.
