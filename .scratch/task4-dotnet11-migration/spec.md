# Task_4: Migration to .NET 11, UI Redesign & Single-File Portable Publish

Status: ready-for-agent

## Problem Statement

The Simple Winamp desktop audio player currently lives in the reference .NET Framework 4.8 project (`Task_3`) and depends on legacy MSBuild project formats, `packages.config`, and deprecated third-party Windows API Code Pack dialogs. To keep `Task_3` intact as a frozen baseline while modernizing the player, the developer needs an isolated successor project running on .NET 11 (`net11.0-windows`) with refreshed, modern visuals across both Light and Dark themes, identical compatibility on Windows 10 and Windows 11, and zero-dependency distribution as a single self-contained executable.

## Solution

Freeze the existing .NET Framework 4.8 player (`Task_3` and its test suite) and establish an isolated sibling workspace (`Task_4` and `Task_4.Tests`) built on SDK-style .NET 11 projects with PackageReference dependencies, native WPF folder picking, reliable legacy ANSI playlist decoding, hybrid portable/`LocalAppData` storage, a refreshed Fluent-inspired Winamp visual design with custom control templates and vector icons in both Light and Dark themes, theme-adaptive FFT spectrum visualization, continued SemVer 2.0.0 beta versioning (`0.16.0-beta.1`), and a single-file self-contained `win-x64` publish profile.

## User Stories

1. As a maintainer, I want `Task_1`, `Task_2`, `Task_3`, and `Task_3.Tests` kept completely unmodified as immutable reference baselines, so that the original .NET Framework 4.8 player can always be built, compared, or referenced without regression risk.
2. As a developer, I want all ongoing work confined strictly to `Task_4` and `Task_4.Tests`, codified in the root agent instructions, so that automated agents and contributors respect the new workspace boundary automatically.
3. As a developer, I want `Task_4` and `Task_4.Tests` laid out as sibling SDK-style projects inside the existing solution with unique project GUIDs, so that `dotnet build`, `dotnet test`, and `dotnet publish` operate cleanly without SDK globbing conflicts.
4. As a Windows 10 user, I want the .NET 11 player to run identically to Windows 11 without relying on Windows 11-exclusive APIs, so that I experience the full feature set and visual polish on both operating systems.
5. As a user adding a music folder, I want the player to open the built-in WPF folder picker dialog without requiring legacy Windows API Code Pack assemblies, so that folder selection is fast, native, and dependency-free.
6. As a user importing legacy `.m3u` playlists encoded in regional ANSI (such as Windows-1251), I want Cyrillic and non-ASCII track names decoded accurately under .NET 11, so that older playlists remain readable.
7. As a user running the player from a standard protected directory (such as Program Files), I want playlists, session state, equalizer presets, and logs stored in `%LocalAppData%\SimpleWinamp`, so that the app seamlessly shares existing user data with `Task_3` and avoids write-permission errors.
8. As a user running a portable copy from a USB drive or folder containing a `data` directory or a `portable.mode` marker file next to the executable, I want all settings, playlists, equalizer presets, and logs stored inside that local `data` directory resolved from the application base directory, so that the player stays completely self-contained.
9. As a beta tester, I want the version lineage continued cleanly at `0.16.0-beta.1` with synchronized assembly metadata (`0.16.0.0`, `0.16.0.1`, `0.16.0-beta.1`) sourced from the assembly attributes rather than `Assembly.Location`, so that version display and executable properties remain accurate inside a single-file bundle.
10. As a user, I want the standard Windows title bar preserved with live `WindowTitle` binding and an inline top header bar inside the window hosting the Light/Dark theme switcher, Window Shade toggle, sleep timer, and tray/options menu, so that key actions are immediately accessible while maintaining full Windows 10 and 11 compatibility.
11. As a user switching between Light and Dark themes, I want every control, surface, border, scroll bar, dropdown, menu, checkbox, and text input to update immediately via dynamic resources without unstyled system-gray artifacts, so that both themes feel cohesive and modern.
12. As a user, I want custom control templates for horizontal and vertical sliders, buttons, combo boxes, scroll bars, checkboxes, text boxes, progress bars, and context menus, so that the player looks like a contemporary Fluent + Winamp hybrid rather than default WPF chrome.
13. As a user on high-DPI displays, I want transport and toolbar buttons rendered with crisp theme-aware vector icons instead of legacy raster PNG images (retaining the `.ico` icon for the window, executable, and system tray), so that icons stay sharp at any scaling factor in both themes.
14. As a user viewing the Now Playing section, I want a refreshed card featuring rounded album art with a vector placeholder, monospace LCD playback time with pause blinking, bitrate/sample-rate readout, marquee title, subtitle, mute button, volume slider, and balance slider, so that track information and quick audio controls are effortless to read and use.
15. As a user viewing the equalizer panel, I want a clean collapsible header with enable toggle and themed preset selector, plus five modern vertical sliders with reset/save/delete preset actions, so that sound shaping is intuitive and visually aligned with the player.
16. As a user watching the FFT spectrum, oscilloscope, and L/R level visualizer, I want the Light theme to display a bright, high-contrast canvas with saturated bars and the Dark theme to display a deep OLED-style dark canvas with vibrant neon accents, adapting all three visual styles (Classic, Gradient Peaks, Fire) automatically when switching themes.
17. As a user using Window Shade compact mode, I want the player to collapse cleanly while keeping the header bar, Now Playing block, visualizer, seek bar, and transport controls visible under a compact height, and restore the saved expanded height upon exit.
18. As a user distributing or backing up the app, I want a dedicated `PortableWin64` publish profile producing a single self-contained, compressed, ReadyToRun `win-x64` executable with native libraries embedded for self-extraction, no trimming, and no stray `.pdb` or `.dll` files alongside the executable.
19. As a developer maintaining the repository, I want all build, test, and single-file publish commands documented in the root agent instructions for `Task_4`, so that future sessions immediately use the right .NET CLI workflows.
20. As a user of secondary dialogs (Tag Editor and Input Prompt), I want those windows styled with the same modern typography, spacing, input styling, and theme support as the main window.

## Implementation Decisions

- **Project Isolation & Structure**: Clone the production source from the reference `Task_3` project into a new `Task_4` project and clone the test suite into a sibling `Task_4.Tests` project. Register both new projects in the existing solution with unique GUIDs while leaving `Task_1`, `Task_2`, `Task_3`, and `Task_3.Tests` untouched. Update all namespaces, resource URIs, internal drag format identifiers, `InternalsVisibleTo`, and strongly typed resource manager names to `Task_4`.
- **SDK-Style .NET 11 Migration**: Target `net11.0-windows` with WPF and Windows Forms enabled (preserving built-in `NotifyIcon` tray support without external packages). Consume `NAudio`, `TagLibSharp`, `System.Text.Encoding.CodePages`, and MSTest SDK via `PackageReference`. Drop legacy configuration and settings files (`App.config`, `packages.config`, unused settings designers) and place the sample MP3 fixture inside the test project's test-data folder so tests do not depend on `Task_3`.
- **Native Folder Dialog**: Replace the obsolete Windows API Code Pack `CommonOpenFileDialog` with the built-in WPF `OpenFolderDialog` for native Windows 10 and 11 support.
- **Legacy ANSI Playlist Decoding**: Register the code pages encoding provider during M3U codec initialization and resolve legacy ANSI encoding via the current culture's ANSI code page (falling back to Windows-1251 and UTF-8) instead of relying on `Encoding.Default`, which resolves to UTF-8 on .NET 11.
- **Hybrid Storage & Single-File Compatibility**: Introduce a centralized path resolver keyed off `AppContext.BaseDirectory` (zero usage of `Assembly.Location`). When a `data` directory or `portable.mode` marker file exists beside the executable, store playlist, session state, equalizer settings, and logs under that local `data` directory; otherwise default to `%LocalAppData%\SimpleWinamp`. Wire this resolver into all XML storage services and the file error logger while preserving constructor overrides for deterministic testing.
- **Single-File Publish Configuration**: Configure the `PortableWin64` publish profile for `win-x64`, self-contained, single-file output with native library self-extraction, single-file compression, ReadyToRun enabled, trimming disabled, and debug symbols excluded so the publish folder contains strictly one executable.
- **Versioning Continuation**: Continue SemVer 2.0.0 beta numbering from `0.15.1-beta.1` to `0.16.0-beta.1` (`AssemblyVersion` `0.16.0.0`, `AssemblyFileVersion` `0.16.0.1`, `AssemblyInformationalVersion` `0.16.0-beta.1`) inside the assembly metadata file with automatic SDK assembly info generation disabled, preserving the single source of truth rule.
- **Modern Fluent + Winamp Theme Architecture**: Keep both Light and Dark resource dictionaries at strict 100% key parity using `DynamicResource`. Use `Segoe UI` for interface text and `Consolas` for monospace LCD time, bitrate, and counter readouts. Provide complete custom control templates for horizontal and vertical sliders (preserving `PART_Track` for click-to-seek and drag events), rounded buttons (header, icon, primary play, action), combo boxes and popups, thin rounded scroll bars, checkboxes, text boxes, progress bars, group boxes, and context menus. Replace all raster PNG toolbar/transport icons with vector `Path` graphics while keeping the `.ico` application icon.
- **Header & Now Playing Layout**: Keep the native OS window title bar with bound `WindowTitle` and add a compact inline header bar at the top of the main layout housing the app badge and theme toggle, Window Shade toggle, sleep timer button, and tray/options menu button so it stays visible in compact mode. Refresh the Now Playing card, equalizer card, playlist toolbar/list, and bottom status bar while preserving every existing control name relied on by automation and UI tests.
- **Theme-Adaptive Visualizer**: Extend the spectrum visualizer control with theme-bindable dependency properties for spectrum bars, level meters, fire gradients, wave traces/glows, segment masks, and meter track backgrounds (retaining classic frozen defaults for headless construction). Adapt peak cap and gradient oscilloscope colors to match light or dark canvas brightness across Classic, Gradient Peaks, and Fire styles.
- **Governance Documentation**: Update the root agent instructions to lock down `Task_1`–`Task_3`, direct all future development to `Task_4` and `Task_4.Tests`, point versioning policy at `Task_4` assembly metadata, and document the `dotnet build`, `dotnet test`, and `dotnet publish` commands.

## Testing Decisions

- **Testing philosophy**: Verify observable contracts, UI bindings, theme dictionary invariants, storage mode resolution, and live single-file-safe metadata without coupling tests to fragile visual internals or hardcoded transient version strings.
- **Seams**:
  - **Highest WPF UI seam**: Off-screen STA window tests confirming live theme toggling (updating window surfaces, LCD displays, and visualizer brushes dynamically), Window Shade collapse/expand height preservation, compact height threshold, preserved named controls, and themed control styles.
  - **Theme parity seam**: Automated comparison confirming identical resource key sets between Light and Dark theme dictionaries, including all newly added control and visualizer tokens.
  - **Storage & codec seams**: Unit tests for the hybrid path resolver (default `%LocalAppData%`, `portable.mode` marker, existing `data` folder, log subdirectory) and legacy ANSI `.m3u` decoding on .NET 11 using non-UTF-8 code page bytes.
  - **Versioning & assembly seam**: Live assembly invariant test verifying SemVer 2.0.0 formatting and synchronization across all three assembly version attributes plus `AppVersion` / `WindowTitle` bindings.
  - **Distribution verification**: Executing the real `dotnet publish` with the `PortableWin64` profile and verifying strictly one output executable carrying synchronized file/product version metadata.
- **Prior art**: Builds directly on the migrated MSTest suite (`Fake*` doubles, ViewModel unit tests, audio DSP tests, XML storage tests, and STA WPF window tests).

## Out of Scope

- Modifying, refactoring, or removing any file in `Task_1`, `Task_2`, `Task_3`, or `Task_3.Tests`.
- Windows 11-only visual effects (Mica/Acrylic DWM backdrops, WinUI 3, WPF Fluent `ThemeMode`).
- Custom chromeless window frames (`WindowChrome`) replacing native Windows caption buttons.
- Migrating from MSTest to another test framework or replacing WinForms `NotifyIcon` with third-party tray libraries.
- IL trimming, NativeAOT compilation, or promoting the version to stable `1.0.0`.
- CI/CD release automation or automatic Git tag creation.

## Further Notes

- The existing `Task_3` baseline remains frozen at `0.15.1-beta.1` (.NET Framework 4.8).
- Sample audio test fixture is stored inside `Task_4.Tests` test data so the test suite runs independently without reaching back into `Task_3`.
