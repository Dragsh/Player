# Task_4: Seamless WindowChrome, 60+ FPS Visualizer & Flagship UI Animations

Status: ready-for-agent

## Problem Statement

Although the .NET 11 edition of Simple Winamp (`Task_4`) already provides a modern Light and Dark theme system, custom control templates, and an FFT visualizer, the application still suffers from several visual and ergonomic gaps compared to a contemporary flagship desktop audio player:

- The main window and modal dialogs display a stark white Windows system title bar even when the Dark Winamp theme is active, breaking visual immersion.
- The spectrum visualizer runs on a fixed ~30 FPS `DispatcherTimer` via `OnRender`, limiting visual fluidity on 60/120/144+ Hz displays and missing subtle bloom glow and calibrated VU meter markings.
- Panel transitions (expanding/collapsing the equalizer), button presses, and track title scrolling feel abrupt rather than smooth and tactile; short track titles scroll unnecessarily while long titles clip harshly at display edges.
- The Shuffle control renders an extraneous empty checkbox square beside its shuffle icon instead of matching the unified pill toggle aesthetic of the Repeat control.
- Card surfaces in both Light and Dark themes look overly flat without clear elevation, subtle contrast layering, or audio-reactive feedback during playback.

## Solution

Upgrade `Task_4` to a cohesive, flagship-grade .NET 11 WPF visual experience while preserving full Windows 10 and Windows 11 compatibility and single-file portable publishing:

- Replace the system title bar on the main window with a seamless edge-to-edge custom `WindowChrome` header unified with the `SIMPLE WINAMP` branding, compact version badge, mode controls, and styled Minimize / Maximize-Restore / Close caption buttons, complete with `Maximized` margin compensation on Windows 10 and Windows 11.
- Integrate Win32 `DwmSetWindowAttribute` (`DWMWA_USE_IMMERSIVE_DARK_MODE` with attribute 20 and fallback to 19, plus optional Windows 11 rounded corners) on initialization and every live theme switch across both the main window and secondary dialogs (Tag Editor and Input Prompt).
- Migrate the spectrum visualizer to GPU-accelerated `DrawingVisual` rendering driven by `CompositionTarget.Rendering` with frame-rate-independent delta time, subtle neon bloom, falling peak caps, calibrated dual-channel Peak VU L/R display, and zero idle CPU usage when paused or hidden.
- Introduce crisp Fluent-paced XAML animations: smooth `Storyboard` + `CubicEase` equalizer expansion/collapse with animated chevron rotation, smart marquee scrolling with soft `OpacityMask` edge fade-out only when text overflows, `ScaleTransform` hover/press micro-animations on buttons, soft LCD/active-track glow, and bass-reactive cover-art pulsing during playback.
- Redesign the Shuffle control into a clean icon-only pill toggle matching the Repeat button, elevate card contrast and depth across both theme dictionaries at 100% key parity, and bump the beta version to `0.17.0-beta.1`.

## User Stories

1. As a Dark theme user, I want the white Windows system title bar eliminated from the main window and replaced with a unified dark header bar, so that the player feels completely seamless from edge to edge.
2. As a Dark theme user opening the Tag Editor or Input Prompt dialog, I want those secondary windows to adopt native dark Windows title bars via DWM attributes, so that no jarring white title bar appears anywhere in the application.
3. As a user switching between Light and Dark themes live, I want window chrome borders, DWM immersive dark mode, card surfaces, glows, and visualizer palettes to update immediately without restarting the player.
4. As a user interacting with the custom header bar, I want to drag the window by any empty area of the header, double-click to maximize/restore in normal mode, use Windows Aero Snap, and click all interactive controls (theme toggle, Window Shade toggle, sleep timer, tray options, minimize, maximize/restore, close) reliably.
5. As a Windows 10 or Windows 11 user maximizing the player, I want the window content margins compensated automatically so that borders and caption buttons are never clipped off-screen or hidden behind the taskbar.
6. As a user in Window Shade compact mode, I want the custom Maximize button disabled to reflect non-maximizable compact sizing while keeping Minimize, Close, and Window Shade restore accessible and keeping compact window height well below 300 px.
7. As a user checking the current build, I want a subtle, compact version badge visible next to the `SIMPLE WINAMP` title in the custom header while preserving the full `WindowTitle` binding for the taskbar and window metadata.
8. As a user on a 60 Hz, 120 Hz, or 144+ Hz monitor, I want the spectrum visualizer to render via hardware-accelerated `DrawingVisual` synchronized to `CompositionTarget.Rendering` with frame-rate-independent decay, so that motion is silky smooth at native refresh rates.
9. As a laptop user concerned about battery life, I want the 60+ FPS visualizer rendering loop to detach completely once bars, peaks, and waveform decay to zero on pause/stop, when minimized, when hidden to tray, or when switched to Off.
10. As a user watching the visualizer, I want a balanced medium-height canvas (~48 px) displaying subtle bloom glow, falling peak caps with peak hold, smooth oscilloscope glow, and a crisp dual-channel Peak VU L/R meter across Classic, Gradient Peaks, and Fire styles in both themes.
11. As a user clicking or right-clicking the visualizer, I want to cycle modes (`SpectrumAndLevel`, `Oscilloscope`, `LevelOnly`, `Off`) and switch visual styles seamlessly with all existing shortcuts and persistence preserved.
12. As a user toggling the built-in equalizer, I want the equalizer body to expand and collapse smoothly with eased height/opacity animation and a rotating chevron indicator rather than snapping abruptly.
13. As a user reading track titles in the Now Playing LCD display, I want short titles to sit cleanly static without needless scrolling, and long titles to scroll smoothly with soft left/right edge fading via `OpacityMask`.
14. As a user clicking transport, header, and action buttons, I want subtle, responsive Fluent-paced hover and press scale micro-animations that make the player feel tactile and modern.
15. As a user listening to music, I want the album cover frame to gently pulse in sync with low-frequency audio energy (with a soft breathing fallback when the visualizer is Off), alongside soft glow on the LCD timer and active playing track in the playlist.
16. As a user toggling Shuffle, I want a clean icon-only pill toggle button visually aligned with the Repeat button instead of a stray empty checkbox square next to the shuffle icon, while keeping the `S` shortcut and session persistence intact.
17. As a user viewing the player in either Light or Dark theme, I want cards, headers, popups, and controls to show clear depth, refined border contrast, and subtle elevation shadows with 100% theme key parity.
18. As a maintainer and beta tester, I want `Task_1`, `Task_2`, `Task_3`, and `Task_3.Tests` completely untouched, the version bumped to `0.17.0-beta.1` per SemVer policy, all tests green, and `PortableWin64` publishing strictly one standalone `Task_4.exe`.

## Implementation Decisions

- **Workspace & Scope Guardrails**: Restrict all production and test edits strictly to `Task_4` and `Task_4.Tests`, plus this local specification. Leave `Task_1`, `Task_2`, `Task_3`, and `Task_3.Tests` completely untouched.
- **Native DWM Window Theme Helper**: Encapsulate Win32 `dwmapi.dll` and `user32.dll` P/Invoke calls in a dedicated internal helper inside the Views layer. Apply `DWMWA_USE_IMMERSIVE_DARK_MODE` using attribute `20` first with automatic fallback to `19` for earlier Windows 10 builds; request Windows 11 rounded corners (`DWMWA_WINDOW_CORNER_PREFERENCE = 33`, `DWMWCP_ROUND = 2`) on a best-effort basis without failing on Windows 10. Expose a safe DPI-aware maximized frame padding calculation (`SM_CXSIZEFRAME` + `SM_CXPADDEDBORDER`) for exact Win10/Win11 maximize compensation. Track the currently active theme in `ThemeManager` so secondary dialogs (`TagEditorWindow`, `InputPromptWindow`) automatically synchronize their DWM dark title bars upon `SourceInitialized`.
- **Seamless MainWindow Chrome**: Configure `WindowChrome` on `MainWindow` with `GlassFrameThickness="0"`, `ResizeBorderThickness="6"`, `CaptionHeight="36"`, and `UseAeroCaptionButtons="False"`. Integrate a full-width top header bar directly at the top edge of the window containing the app icon, `SIMPLE WINAMP` label, compact version badge (`v{AppVersion}`), existing utility buttons (`BtnToggleTheme`, `BtnToggleCompactMode`, `BtnSleepTimer`, `BtnTrayOptions`), a vertical divider, and custom caption buttons (`BtnMinimize`, `BtnMaximizeRestore`, `BtnClose` with red hover feedback). Set `WindowChrome.IsHitTestVisibleInChrome="True"` on every interactive element in the header. Synchronize root container padding and maximize/restore icon state on `StateChanged` and `SourceInitialized`, and disable `BtnMaximizeRestore` while `IsCompactMode` is active.
- **60+ FPS `DrawingVisual` Spectrum Visualizer**: Refactor `SpectrumVisualizerControl` to host a `DrawingVisual` inside a `VisualCollection` (overriding `VisualChildrenCount` and `GetVisualChild`) instead of `OnRender`. Drive live animation in `MainWindow` via `CompositionTarget.Rendering` paired with a high-resolution `Stopwatch` computing clamped delta time (`dt`). Keep `UpdateFrame(AudioSpectrumSnapshot, bool)` deterministic using a reference 30 FPS step for backward-compatible synchronous unit tests, while providing an overload accepting `dt` for frame-rate-independent smoothing at 60–144+ Hz. Render multi-pass subtle bloom under spectrum bars, peak caps, and oscilloscope traces, plus calibrated L/R Peak VU meter tick marks. Expose smoothed bass energy (`CurrentBassEnergy`) and overall energy (`CurrentOverallEnergy`) for reactive UI effects. Increase the visualizer host height to `48 px`.
- **XAML Animations & Reactive Effects**:
  - **Equalizer Panel**: Animate `EqualizerBody` expansion and collapse using a `LayoutTransform` `ScaleTransform` (`ScaleY`) and `Opacity` over ~220 ms with `CubicEase`, setting `Visibility.Visible` immediately upon expansion and `Visibility.Collapsed` on collapse completion so synchronous UI tests observe deterministic visibility states. Rotate a vector chevron `Path` smoothly between `0°` and `90°` using `RotateTransform`.
  - **Smart Marquee**: Compare `TxbTrekInfo.ActualWidth` against `MarqueeCanvas.ActualWidth`. When the text fits, stop animation, align cleanly at the left edge, and clear `OpacityMask`. When the text overflows, apply a soft horizontal `LinearGradientBrush` `OpacityMask` (~10% fade at both edges) and run continuous marquee scrolling.
  - **Button Micro-Animations**: Add Fluent-paced `ScaleTransform` animations (`RenderTransformOrigin="0.5,0.5"`, hover `1.05`, press `0.94`, ~100–120 ms `CubicEase`) to button control templates in `App.xaml`.
  - **Glow & Audio-Reactive Cover Frame**: Apply subtle theme-aware `DropShadowEffect` glow to the LCD time readout and active playlist track text. Add a glow border/effect around the album cover thumbnail whose opacity and blur radius smoothly track low-frequency energy during playback (falling back to a gentle breathing `Storyboard` when `VisualizerMode.Off`, and decaying smoothly to zero on pause/stop), alongside a subtle active highlight on the Play button.
- **Shuffle Control Polish**: Keep `x:Name="CheckBoxShaffl"` as a `CheckBox` bound to `IsShuffle` (preserving existing test contracts) while assigning a custom pill toggle `ControlTemplate` visually matching `BtnRepeatMode` (compact `32×28`, rounded `CornerRadius="5"`, centered vector shuffle icon with no checkbox square, active accent fill/border when checked, and hover/press scale feedback).
- **Theme Depth & 100% Key Parity**: Deepen canvas-to-card contrast in both `DarkWinampTheme.xaml` and `LightTheme.xaml`, add subtle surface gradients/highlights, caption button state brushes, glow colors, and card elevation shadow resources while enforcing 100% identical key sets across both dictionaries.
- **Versioning**: Synchronize all three assembly version attributes to `0.17.0-beta.1` (`0.17.0.0`, `0.17.0.1`, `0.17.0-beta.1`) per `AGENTS.md` `feat` rules.

## Testing Decisions

- **Testing philosophy**: Test observable behavior, public contracts, resource invariants, and live WPF UI seams rather than fragile internal animation frame timings.
- **Seams & Coverage**:
  - **Theme parity seam**: Automated verification that `LightTheme.xaml` and `DarkWinampTheme.xaml` contain strictly identical resource keys and valid brush/color types.
  - **WindowChrome & DWM seam**: STA WPF tests verifying `WindowChrome` configuration (`GlassFrameThickness=0`, `ResizeBorderThickness=6`, `CaptionHeight=36`), presence and hit-testability of custom caption buttons, Maximize button disabling in Window Shade, version badge visibility, maximized padding compensation helper, and non-throwing DWM application on `MainWindow`, `TagEditorWindow`, and `InputPromptWindow`.
  - **Visualizer 60+ FPS seam**: Unit and STA tests confirming `DrawingVisual` child hosting, deterministic `UpdateFrame` decay, frame-rate-independent `dt` step behavior, reactive bass energy tracking, and zero-energy reset.
  - **Smart Marquee, Equalizer & Shuffle seam**: STA WPF tests confirming short track titles remain static without `OpacityMask` while long titles animate with `OpacityMask`, equalizer expands/collapses cleanly with `Visibility` invariants, and `CheckBoxShaffl` toggles `IsShuffle` using the custom pill template without any stray default checkbox visual.
  - **Versioning & Single-File Publish seam**: Live assembly SemVer verification (`0.17.0-beta.1`) plus real `dotnet test` and `dotnet publish -p:PublishProfile=PortableWin64` verifying strictly one `Task_4.exe` in `publish/`.
- **Prior art**: Extends existing MSTest suites (`ThemeAndWindowShadeTests`, `SpectrumVisualizerTests`, `VisualizerStylesTests`, `EqualizerTests`, `AppVersioningTests`, `PreReleaseHardeningTests`).

## Out of Scope

- Any edits or deletions in `Task_1`, `Task_2`, `Task_3`, or `Task_3.Tests`.
- Windows 11-exclusive translucent backdrops (Mica/Acrylic) that degrade Windows 10 parity or break solid theme background assertions.
- Promoting the application out of beta (`1.0.0`) or altering audio DSP / playlist persistence formats.

## Further Notes

- The `Task_4` baseline prior to this feature is `0.16.1-beta.1`.
- All Win32 interop calls are defensive and degrade gracefully on headless CI or older Windows 10 builds.
