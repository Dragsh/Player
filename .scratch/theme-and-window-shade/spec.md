# Dark Winamp Theme & Window Shade Compact Mode

Status: ready-for-agent

## Problem Statement

Simple Winamp (`Task_3`) currently uses a single hardcoded light color palette and a fixed full-size layout (`MinHeight = 400`) that always shows the equalizer header, playlist, and bottom status bar. Listeners who prefer a dark desktop experience or the classic Winamp green-on-black aesthetic have no dark theme, and users who want to keep the player tucked unobtrusively at the top of the screen while working cannot collapse it into a compact mini-bar (Window Shade).

## Solution

Add dynamic theme switching (Light & Dark Winamp) and a toggleable Window Shade compact mode strictly inside `HW2_Shvaiko_V2/Task_3`:
1. **Dynamic Theme Resource Dictionaries (`Themes/LightTheme.xaml`, `Themes/DarkWinampTheme.xaml`, `Views/ThemeManager.cs`, `Models/AppTheme.cs`)**:
   - Define `AppTheme { Light, Dark }` and semantic brush keys in two XAML resource dictionaries loaded via component pack URIs (`/Task_3;component/Themes/...`).
   - Classic Dark Winamp theme provides dark slate-charcoal panels, obsidian LCD displays with glowing phosphor-green time/marquee text, brushed metallic plates for PNG icon buttons, high-contrast cyan sliders, dark playlist/search/equalizer/popup styling, and opacity-based pause blinking that works seamlessly in both themes.
   - Switch themes instantaneously at runtime via `ThemeManager.ApplyTheme(...)` without restarting the app.
2. **Window Shade Compact Mode (`MainViewModel` + `Views/MainWindow`)**:
   - Toggle `IsCompactMode` via a compact button `BtnToggleCompactMode` in `PlaybackControlsBar` (or `Ctrl+M`), hiding `EqualizerPanel`, `PlaylistGroupBox`, and `BottomStatusBar` while keeping the top deck (cover art, time, marquee, volume/mute/balance, progress slider, and playback/mode controls) visible and interactive.
   - Dynamically shrink window height (`SizeToContent = Height`, lowered `MinHeight`) while remembering the expanded window height (`_expandedWindowHeight`) so un-shading restores the previous full height cleanly.
3. **Backward-Compatible Session Persistence (`Models/SessionState.cs`)**:
   - Persist `Theme` (`AppTheme`) and `IsCompactMode` (`bool`) in `sessionState.xml`; older XML files without these elements safely default to `AppTheme.Light` and `IsCompactMode = false`.
   - When closing in Window Shade mode, persist the saved expanded height in `WindowBounds` alongside `IsCompactMode = true` so the next launch restores compact mode and remembers the expanded height upon un-shading.
4. **SemVer Bump (`AGENTS.md` Versioning Policy)**:
   - Bump `HW2_Shvaiko_V2/Task_3/Properties/AssemblyInfo.cs` synchronously from `0.5.0-beta.1` to `0.6.0-beta.1`.

## Testing Decisions

- **Unit seams**:
  1. `SessionState` & `XmlSessionStateService`: round-trip `Theme` (`Dark`/`Light`) and `IsCompactMode`, normalize invalid enum values to `AppTheme.Light`, and confirm backward compatibility with legacy XML lacking `<Theme>` / `<IsCompactMode>`.
  2. `MainViewModel`: `ToggleThemeCommand` & `ToggleCompactModeCommand`, derived labels/tooltips/glyphs, startup restoration from `SessionState`, early user modification protection (`_hasUserModifiedTheme`, `_hasUserModifiedCompactMode`), and `Shutdown()` persistence.
  3. **WPF STA UI seam (`MainWindow` + `ThemeManager`)**:
     - Verify `ThemeManager.ApplyTheme` swaps `LightTheme.xaml` and `DarkWinampTheme.xaml` dynamically and updates `Window.Background` and `TxbTimeTrekStatus.Foreground` live.
     - Verify `BtnToggleCompactMode` collapses `EqualizerPanel`, `PlaylistGroupBox`, and `BottomStatusBar`, shrinks `window.ActualHeight` below normal `MinHeight`, and un-shading restores the previous expanded height and panel visibilities.
     - Verify closing in Window Shade persists `IsCompactMode = true`, `Theme = Dark`, and expanded `WindowBounds.Height`.
