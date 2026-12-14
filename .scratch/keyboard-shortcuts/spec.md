# Keyboard Shortcuts & Multimedia Keys

Status: ready-for-agent

## Problem Statement

Currently, `Task_3` only supports `Ctrl+A` (select all tracks) and `Delete` (remove selected tracks) as keyboard shortcuts. Common playback and library operations — toggling Play/Pause with `Space`, adding audio files with `Ctrl+O`, controlling playback via hardware multimedia keys (`MediaPlayPause`, `MediaNextTrack`, `MediaPreviousTrack`, `MediaStop`), seeking ±5 seconds with arrow keys, and adjusting volume with arrow keys — require mouse interaction. Additionally, without context-aware keyboard routing in WPF, naive window-level bindings either get swallowed by focused controls (`ListBox`, `Button`, `CheckBox`, `Slider`, `KeyboardNavigation`) or break native control interactions (such as navigating tracks in `LbxTreks` with `Up`/`Down`, adjusting equalizer sliders, or switching presets in `CmbEqualizerPreset`).

## Solution

Add complete keyboard shortcut and multimedia-key support strictly inside `HW2_Shvaiko_V2/Task_3`:

1. **Domain & ViewModel commands (`PlaybackSession`, `MainViewModel`)**:
   - Add `PlaybackSession.TogglePlayPause()` (pauses when `Playing`, starts/resumes when `Paused` or `Stopped`).
   - Expose `TogglePlayPauseCommand`, `SeekForwardCommand` (+5 s), `SeekBackwardCommand` (−5 s), `VolumeUpCommand` (+5%), and `VolumeDownCommand` (−5%) on `MainViewModel`, backed by `SeekBy(double deltaSeconds)` and `AdjustVolume(double delta)` with `DefaultSeekStepSeconds = 5.0` and `DefaultVolumeStep = 5.0`.
   - Update `SeekTo(double seconds)` so `StatusText` (`MM:SS / MM:SS`) stays immediately synchronized even when seeking while paused/stopped, and refresh command `CanExecute` state on `MediaOpened`.
2. **Window-level `InputBindings` (`MainWindow.xaml`)**:
   - Keep `Ctrl+A` (`SelectAllCommand`) and `Delete` (`RemoveSelectedTrackCommand`).
   - Add `Ctrl+O` (`OpenFilesCommand`), `MediaPlayPause` (`TogglePlayPauseCommand`), `MediaNextTrack` (`NextCommand`), `MediaPreviousTrack` (`PreviousCommand`), `MediaStop` (`StopCommand`), plus `Ctrl+Up` (`VolumeUpCommand`), `Ctrl+Down` (`VolumeDownCommand`), `Ctrl+Right` (`SeekForwardCommand`), `Ctrl+Left` (`SeekBackwardCommand`).
3. **Context-aware shortcut handling in `MainWindow.xaml.cs` (`Window_PreviewKeyDown`)**:
   - `Space` (no modifiers): toggles Play/Pause globally across the window (including when `LbxTreks`, playback buttons, checkboxes, or sliders have focus), except inside text inputs (`TextBoxBase`/`PasswordBox`), open `ComboBox` dropdowns, or `ContextMenu`/`MenuItem`.
   - `Left` / `Right` (no modifiers): seeks −5 s / +5 s when media is loaded (including on `SbProgress`, `LbxTreks`, buttons, checkboxes, and vertical equalizer sliders), while preserving native horizontal adjustment on `VolumeSlider`, `BalanceSlider`, `ComboBox`, text inputs, and menus.
   - `Up` / `Down` (no modifiers): adjusts volume +5% / −5% globally (including on `VolumeSlider`, `BalanceSlider`, `SbProgress`, buttons, checkboxes), while preserving native navigation on `LbxTreks` (`ListBox`), `ComboBox`, vertical equalizer `Slider`s, text inputs, and menus.
   - `Ctrl+Up` / `Ctrl+Down` and `Ctrl+Left` / `Ctrl+Right`: always adjust volume (±5%) and seek (±5 s) even when focus is inside `LbxTreks`, `ComboBox`, or sliders (except text inputs and menus), preventing `ListBox` from swallowing `Ctrl+Up`/`Ctrl+Down`.
   - `Enter` (no modifiers) inside `LbxTreks`: starts playback of the selected track via `PlaySelectedCommand`.
   - Update `SbProgress_PreviewKeyUp` to keep `Home`/`End`/`PageUp`/`PageDown` keyboard seek without double-seeking `Left`/`Right`.
   - Add concise Russian keyboard hints to relevant tooltips (preserving existing `BtnRemoveTrack` tooltip strings unchanged).

## Testing Decisions

- **Domain seam (`PlaybackSessionTests`)**: verify `TogglePlayPause()` across empty playlist, stopped without current track, playing -> paused, paused -> resumed, and stopped with current track.
- **ViewModel seam (`MainViewModelTests`)**: verify `TogglePlayPauseCommand`, `SeekForwardCommand`, `SeekBackwardCommand`, `VolumeUpCommand`, `VolumeDownCommand`, `SeekBy`, `AdjustVolume`, clamping at `0`/`Duration` and `0`/`100`, `StatusText` sync when seeking while paused, `CanExecute` when empty/no media, and `NaN`/`Infinity` safety.
- **WPF UI seam (`MainWindow` in STA thread)**:
  - Verify `Window.InputBindings` for `Ctrl+O`, `MediaPlayPause`, `MediaNextTrack`, `MediaPreviousTrack`, `MediaStop`, `Ctrl+Up/Down/Left/Right` (plus existing `Ctrl+A` and `Delete`).
  - Raise real `KeyDownEvent` for `MediaPlayPause`, `MediaNextTrack`, `MediaPreviousTrack`, `MediaStop` on focused child controls.
  - Raise real `PreviewKeyDownEvent` for `Space`, `Left`/`Right`, `Up`/`Down`, and `Enter` across `LbxTreks`, playback `Button`, `SbProgress`, `VolumeSlider`, `BalanceSlider`, `CmbEqualizerPreset` (closed & open dropdown), and Equalizer vertical `Slider`, asserting both shortcut execution and native control preservation.

## Out of Scope

- System-wide global hotkeys (Win32 `RegisterHotKey`) when the application window is unfocused/minimized.
- User-customizable keybinding editor.
- Any changes outside `HW2_Shvaiko_V2/Task_3/`.
