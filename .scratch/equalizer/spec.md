# Built-In Multi-Band Equalizer

Status: ready-for-agent

## Problem Statement

Currently, the MP3 player in Task_3 plays audio through WPF's `MediaPlayer`, which offers only volume and channel balance controls with no way to shape frequency response. Listeners who want to boost bass, highlight vocals, or match their headphones and music genre have to rely on external system tools. Adding an equalizer must also preserve the player's compact 400px minimalist layout without crowding or hiding the playlist.

## Solution

Add a built-in 5-band graphic equalizer (`60 Hz`, `230 Hz`, `910 Hz`, `3.6 kHz`, `14 kHz`) directly between the playback control bar and the playlist `GroupBox`. The equalizer runs real-time frequency filtering through an NAudio-based implementation of `IAudioPlayerService` using per-band peaking biquad filters and a built-in soft limiter to prevent clipping at high boost levels. A compact single-row header sits neatly above the playlist—collapsed by default—exposing expand/collapse (`▼/▲`), an On/Off bypass switch, and an 8-preset selector (`Flat`, `Rock`, `Pop`, `Bass Boost`, `Jazz`, `Classical`, `Electronic`, `Vocal`, plus automatic `Custom`). Expanding reveals 5 vertical sliders (`-12 dB` to `+12 dB`, double-click to reset a band to `0 dB`) and a Reset (`0 dB`) button without resizing the window. Active preset, band gains, and enabled state persist atomically across sessions.

## User Stories

1. As a listener, I want to see a compact equalizer bar strictly between the playback buttons and the playlist GroupBox, so that equalizer controls are always easy to find without disrupting the player layout.
2. As a listener, I want the equalizer panel to start collapsed on every launch, so that my playlist has maximum vertical space by default.
3. As a listener, I want to expand and collapse the equalizer slider panel with a single click on the header toggle button, so that I can reveal sliders when tuning and hide them immediately afterward.
4. As a listener, I want expanding or collapsing the equalizer not to jump or resize the main window height, so that the player stays within its current window bounds.
5. As a listener, I want to switch presets right from the compact equalizer header even while the sliders are collapsed, so that I can quickly change sound profiles without taking space from the playlist.
6. As a listener, I want to toggle the equalizer On and Off (bypass) from the compact header, so that I can A/B compare equalized audio against the original unprocessed signal without losing my slider positions.
7. As a listener, I want the equalizer to be enabled by default on a fresh install with the `Flat` (`0 dB`) preset, so that moving a slider or picking a preset takes effect immediately without an extra enable step.
8. As a listener, I want 5 well-spaced vertical sliders (`60 Гц`, `230 Гц`, `910 Гц`, `3.6 кГц`, `14 кГц`) with readable frequency and dB labels, so that the equalizer fits cleanly inside the 400px minimalist window and is comfortable to adjust with a mouse.
9. As a listener, I want each band slider to adjust gain between `-12 dB` and `+12 dB` in `1 dB` increments, so that I have meaningful tonal control across the audible spectrum.
10. As a listener, I want adjustments to sliders, presets, and the bypass switch to alter the playing audio in real time without restarting or stuttering the track, so that tuning is responsive and immediate.
11. As a listener, I want double-clicking an individual band slider to reset that band to `0 dB` (consistent with the balance slider), so that I can zero out a single frequency quickly.
12. As a listener, I want to select from 8 built-in presets (`Flat`, `Rock`, `Pop`, `Bass Boost`, `Jazz`, `Classical`, `Electronic`, `Vocal`), so that I can apply common sound profiles in one click.
13. As a listener, I want manually moving any band slider to automatically switch the preset indicator to `Custom` (unless the resulting gains match a built-in preset), so that the displayed preset name always reflects the actual slider state.
14. As a listener, I want a Reset button inside the expanded equalizer panel that sets all 5 bands to `0 dB` and selects the `Flat` preset, so that I can return to neutral sound in one click.
15. As a listener, I want an automatic soft limiter in the audio pipeline when bands are boosted, so that strong boosts (such as Bass Boost) do not produce harsh digital clipping distortion.
16. As a listener, I want existing playback features—Play, Pause, Stop, Next, Previous, Seek, Volume (`0..100`), Balance (`-100..100`), Shuffle, Repeat, Track End auto-advance, and Error handling—to work seamlessly with the NAudio-powered engine.
17. As a listener, I want my equalizer settings (enabled state, selected preset, and all 5 band gains) to persist automatically across application restarts, so that my sound profile is restored on next launch.
18. As a listener, I want corrupted or missing equalizer settings files to fall back safely to default `Flat` (`0 dB`, enabled) without crashing or blocking startup, so that the player remains resilient.
19. As a listener, I want the equalizer controls to match the existing minimalist light visual style (`#FFF4F4F4`, `#FFD0D0D0` / `Blue` borders, `Aqua` slider accent, `Verdana` typography), so that the equalizer looks native to Simple Winamp.
20. As a listener, I want switching tracks or pausing and resuming playback to retain my current equalizer configuration, so that my sound profile applies consistently across the whole playlist.

## Implementation Decisions

- **Workspace boundary**: All production code, packages, and test changes live strictly within the `Task_3` project and its test project; `Task_1` and `Task_2` remain completely untouched.
- **Equalizer domain model**:
  - Define a fixed 5-band specification (`EqualizerBands`): `60 Hz` (`"60"`), `230 Hz` (`"230"`), `910 Hz` (`"910"`), `3600 Hz` (`"3.6k"`), `14000 Hz` (`"14k"`), each with gain clamped to `[-12, +12]` dB and a reasonable filter bandwidth/Q suitable for 5-band octave spacing.
  - Define built-in preset catalog (`EqualizerPresets`) containing 8 presets (`Flat`, `Rock`, `Pop`, `Bass Boost`, `Jazz`, `Classical`, `Electronic`, `Vocal`) plus the synthetic `"Custom"` preset name for manual adjustments. Selecting a preset updates all 5 gains atomically; manual band edits detect whether the resulting 5-band vector matches a built-in preset and otherwise switch the active preset name to `"Custom"`.
  - Provide a serializable settings DTO (`EqualizerSettings`) carrying `IsEnabled`, `PresetName`, and `BandGains` (5 doubles) with normalization/clamping for invalid or out-of-range persisted data.
- **Audio engine interface (`IAudioPlayerService`)**:
  - Extend `IAudioPlayerService` with equalizer controls: `bool EqualizerEnabled { get; set; }`, `IReadOnlyList<double> EqualizerBandGains { get; }`, `void SetEqualizerBandGain(int bandIndex, double gainDb)`, and `void SetEqualizerBandGains(IReadOnlyList<double> gainsDb)`.
  - Keep existing `WpfAudioPlayerService` compiling and passing existing unit tests by implementing the equalizer members as state-tracking no-op passthroughs.
- **Real-time NAudio DSP pipeline (`NAudioPlayerService` + `EqualizerSampleProvider`)**:
  - Add the NAudio NuGet package to `Task_3` and register `NAudioPlayerService` as the active `IAudioPlayerService` in the Composition Root (`App`).
  - Implement a dedicated `EqualizerSampleProvider` (`ISampleProvider`) that maintains per-channel, per-band peaking biquad filters (`BiQuadFilter.PeakingEQ`), updates filter coefficients thread-safely whenever gains change, supports instantaneous zero-overhead bypass when `EqualizerEnabled == false` (or all gains are `0 dB`), applies Volume (`0..100`) and stereo Balance (`-100..100`, attenuating left/right channel smoothly like WPF `MediaPlayer`), and applies a smooth soft limiter (`tanh` soft-clip above a high headroom threshold) to prevent digital clipping.
  - Implement `NAudioPlayerService` using `AudioFileReader` -> `EqualizerSampleProvider` -> `WaveOutEvent` with a UI-dispatched position polling timer (`200 ms`), generation tracking to prevent stale stop/end callbacks during track switching, natural end-of-stream detection (`MediaEnded` raised only when playback reaches EOF, never on explicit `Stop`/`Unload`/`Load`), safe seeking while playing/paused/stopped, and clean `IDisposable` lifecycle.
- **Equalizer settings persistence (`IEqualizerSettingsService` / `XmlEqualizerSettingsService`)**:
  - Mirror the architecture of `IPlaylistStorageService` / `XmlPlaylistStorageService`: store settings atomically via temp-file replacement in `%LocalAppData%\SimpleWinamp\equalizerSettings.xml` with DTD prohibition and safe fallback to defaults on missing or invalid files.
  - Inject `IEqualizerSettingsService` into `MainViewModel` (with an optional default/parameter or explicit injection so existing tests stay clean and new tests can inject fakes). Load settings during `InitializeAsync()` (without overriding changes if the user already touched EQ controls before load finishes) and save during `Shutdown()`.
- **ViewModel layer (`EqualizerBandViewModel`, `EqualizerViewModel`, `MainViewModel`)**:
  - Create a cohesive `EqualizerViewModel` owned by `MainViewModel` exposing:
    - `IsExpanded` (always initialized to `false` on launch), `ToggleExpandedCommand`
    - `IsEnabled` (synchronized with `IAudioPlayerService.EqualizerEnabled`)
    - `Bands` (5 `EqualizerBandViewModel` items exposing `Index`, `FrequencyHz`, `Label`, `GainDb`, `FormattedGain` such as `"+4 dB"` / `"0 dB"`, and `ResetBandCommand`)
    - `PresetNames` (the 8 built-in presets, plus `"Custom"` shown when manually modified), `SelectedPresetName`
    - `ResetCommand` (resets all bands to `0 dB` and selects `"Flat"`)
  - Synchronize every band/preset/enabled change immediately with `IAudioPlayerService` and mark user-modified state so async startup loading never overwrites user edits.
- **View layer (`MainWindow`)**:
  - Insert a dedicated `Auto` row in `GridMain` strictly between Row 0 (top info + playback buttons) and the playlist `GroupBox` row.
  - Render a minimalist `Border` matching the playback bar (`#FFF4F4F4` header, `#FFD0D0D0` border, `Blue` or `#FFD0D0D0` inner framing) containing:
    - Compact single-line header: expand/collapse button with `▼`/`▲` indicator and `"Эквалайзер"` label, compact `Вкл` checkbox/toggle, and preset `ComboBox`.
    - Collapsible body (`Visibility` bound to `IsExpanded`): 5 equal-width columns (`UniformGrid` with `Columns="5"`), each showing current dB value, vertical `Slider` (`Minimum="-12"`, `Maximum="12"`, `TickFrequency="1"`, `IsSnapToTickEnabled="True"`, `Foreground="Aqua"`, double-click to reset band to `0 dB`), and frequency label (`60`, `230`, `910`, `3.6k`, `14k`), plus a compact `"Сброс"` button.
  - Keep window height unchanged on expand/collapse; ensure `MinHeight` keeps the playlist usable even when expanded.

## Testing Decisions

- **Good tests**: Verify observable external behavior through public interfaces—actual DSP frequency response changes, clipping protection, bypass fidelity, preset/custom transitions, XML persistence round-trips and corruption resilience, ViewModel-to-AudioPlayer synchronization, and real WPF UI controls in STA—rather than internal private implementation details.
- **Seams**:
  1. **DSP seam (`EqualizerSampleProvider`)**: Feed deterministic synthetic sine waves at band center frequencies (`60 Hz`, `910 Hz`, `14 kHz`) through `EqualizerSampleProvider` and assert RMS amplitude increases on boost (`+12 dB`), decreases on cut (`-12 dB`), stays bit-identical when bypassed (`IsEnabled = false`), stays within `[-1, 1]` under extreme boost (soft limiter), and honors Volume and stereo Balance attenuation.
  2. **Storage seam (`XmlEqualizerSettingsService`)**: Verify atomic save/load round-trip (no lingering `.tmp` files), clamping of out-of-range gains, missing file default handling, and safe handling of empty, corrupted, wrong-root, and XXE/DTD XML files.
  3. **ViewModel seam (`MainViewModel` + `EqualizerViewModel`)**: Verify initial state (collapsed, enabled, `Flat`), preset selection updates all 5 bands and pushes gains to `IAudioPlayerService`, manual band edit switches preset to `Custom` (and back to matching preset if aligned), single-band reset and full Reset return to `0 dB` / `Flat`, `IsEnabled` bypass propagates to `IAudioPlayerService`, and `InitializeAsync` / `Shutdown` load and persist equalizer settings without overwriting early user edits.
  4. **Audio service seam (`NAudioPlayerService`)**: Verify invalid/missing paths raise `MediaFailed`, volume/balance/EQ clamping works before and after load, loading a real bundled MP3 exposes duration and allows seeking/EQ updates without throwing, and repeated `Dispose` is safe.
  5. **WPF UI seam (`MainWindow` in STA thread)**: Instantiate `MainWindow` with fake services and verify the equalizer panel is placed between the playback controls and `PlaylistGroupBox`, starts collapsed, toggles visibility via the header button without changing window `Height`, renders 5 vertical sliders, resets a band on double-click, and applies presets and Reset through bindings.
- **Prior art**: Existing MSTest suites (`ServicesTests`, `MainViewModelTests`) using `TestServiceFakes` and STA UI tests.

## Out of Scope

- Saving, renaming, or deleting user-created named presets beyond the single automatic `Custom` state.
- Separate manual `Preamp` slider (clipping protection is handled automatically by the soft limiter).
- Spectrum analyzer / live FFT frequency visualizer.
- Persisting the expanded/collapsed state of the equalizer panel across restarts.
- Supporting additional audio file formats beyond `.mp3` in metadata/playlist loading.
- Changes to `Task_1` or `Task_2`.

## Further Notes

- `Task_3` targets `.NET Framework 4.8` with `packages.config`; using `NAudio` keeps the audio pipeline pure managed/WinMM with no external native codec installers required on Windows.
- Retaining `WpfAudioPlayerService` as a valid `IAudioPlayerService` implementation ensures all existing tests continue passing without regressions while `App` uses `NAudioPlayerService` at runtime.
