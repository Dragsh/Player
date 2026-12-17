# Real-Time Winamp Spectrum (FFT) & Level Visualizer

Status: ready-for-agent

## Problem Statement

While Simple Winamp in Task_3 already plays multi-format audio through an NAudio-powered real-time equalizer with Light and Dark Winamp themes and Window Shade compact mode, the player still lacks live visual feedback of the audio signal. Listeners adjusting equalizer bands, stereo balance, or volume cannot immediately see frequency energy distribution, stereo channel balance, or clipping headroom, and the classic Winamp aesthetic feels incomplete without a responsive spectrum analyzer and level meter.

## Solution

Add a compact, classic Winamp-style real-time FFT spectrum analyzer and stereo L/R level meter directly inside the top playback deck above the progress slider so it stays visible in both full mode and Window Shade compact mode without taking height from the playlist. The visualizer taps the post-equalizer, post-volume/balance audio stream, computes a 1024-point Hann-windowed FFT into 20 logarithmically spaced frequency bands plus stereo L/R peak levels on demand, and renders directly through a lightweight WPF `DrawingContext` control at ~30 FPS. Single-clicking the visualizer screen cycles through three modes—`Spectrum + Level` (FFT bars with classic green-to-yellow-to-red Winamp gradient, falling peak caps, and L/R meter), `Level Only` (wide stereo L/R VU bars with peak-hold), and `Off` (0% CPU)—with smooth decay to zero on pause/stop and backward-compatible persistence of the chosen mode across restarts.

## User Stories

1. As a listener, I want to see a compact LCD-style audio visualizer bar in the top playback deck directly above the progress slider, so that live frequency and level activity are always easy to see without shrinking my playlist.
2. As a listener, I want the visualizer to remain visible when I collapse the player into Window Shade compact mode, so that the mini-player retains the authentic Winamp look and live playback feedback.
3. As a listener, I want the default visualizer mode to display 20 logarithmically spaced FFT frequency bars (~40 Hz to 16 kHz) with a classic Winamp green-to-yellow-to-red color gradient, so that bass, mids, and treble energy are clearly readable across the audible spectrum.
4. As a listener, I want falling peak-hold caps above each frequency bar, so that transient drum hits and vocal peaks remain visible for a moment before dropping smoothly.
5. As a listener, I want a stereo L/R level indicator alongside the FFT spectrum in the default mode, so that I can monitor left and right channel activity and balance at a glance.
6. As a listener, I want to click directly on the visualizer display (just like in classic Winamp) to cycle between `Spectrum + Level`, `Level Only` (wide stereo L/R VU meters), and `Off`, so that I can pick my preferred visual style or disable visualization in one click.
7. As a listener, I want a clear Russian tooltip on the visualizer explaining the current mode and that clicking switches modes, so that click-to-cycle discovery is effortless.
8. As a listener, I want the `Level Only` mode to show wide horizontal Left and Right stereo VU meters with peak-hold indicators, so that I have a clean studio-style level display when I do not want FFT bars.
9. As a listener, I want the `Off` mode to show a subtle dimmed LCD label and completely halt FFT computation and the render timer, so that the visualizer consumes zero CPU when turned off while still letting me click it back on.
10. As a listener, I want the visualizer to reflect the post-equalizer audio signal, so that boosting bass or treble in the 5-band equalizer visibly raises the corresponding spectrum bands in real time.
11. As a listener, I want the visualizer to reflect volume, Mute, and stereo balance, so that muting or lowering volume reduces bar levels to zero and panning left/right visibly shifts the L/R meter.
12. As a listener, when I pause or stop playback, I want the spectrum bars and peak caps to decay smoothly to zero over roughly 0.4 seconds rather than freezing abruptly, and then stop the UI timer completely so idle CPU usage drops to zero.
13. As a listener, when the player window is minimized, I want the visualizer render timer to pause automatically and resume when restored, so that the app never wastes CPU rendering off-screen frames.
14. As a listener, I want the visualizer to look crisp and high-contrast in both Light and Dark Winamp themes, so that switching themes preserves legibility and visual cohesion.
15. As a listener, I want my selected visualizer mode (`Spectrum + Level`, `Level Only`, or `Off`) to persist automatically across restarts in the session state file, while older session files without a saved visualizer mode fall back safely to `Spectrum + Level`.
16. As a listener, if I click the visualizer to change its mode before asynchronous startup loading finishes, I want my live click never to be overwritten by the loaded session state.
17. As a listener, I want the visualizer to have smooth ~30 FPS rendering without UI stutter or audio dropouts even on long playback sessions, so that audio playback stays glitch-free.

## Implementation Decisions

- **Workspace boundary**: All production code, resources, tests, and version metadata updates live strictly within Task_3 and Task_3.Tests; Task_1 and Task_2 remain completely untouched.
- **Visualizer domain models**:
  - Introduce a serializable `VisualizerMode` enum (`SpectrumAndLevel = 0`, `LevelOnly = 1`, `Off = 2`).
  - Introduce an immutable `AudioSpectrumSnapshot` value carrier exposing `IReadOnlyList<float> Bands` (normalized `[0..1]`, 20 bands), `float LeftLevel` (`[0..1]`), `float RightLevel` (`[0..1]`), `bool HasSignal`, and a shared `AudioSpectrumSnapshot.Empty` instance.
  - Extend `SessionState` with `VisualizerMode` (defaulting to `VisualizerMode.SpectrumAndLevel`) and enum validation in `Normalize()`, preserving full backward compatibility with legacy session XML files that omit the element.
- **Audio DSP tap (`AudioAnalyzerSampleProvider`) & `IAudioPlayerService` contract**:
  - Extend `IAudioPlayerService` with a pull-based `AudioSpectrumSnapshot GetSpectrumSnapshot()` method rather than pushing high-frequency audio events across the UI dispatcher, preventing dispatcher queue backpressure.
  - Implement `AudioAnalyzerSampleProvider` (`ISampleProvider`) wrapping `EqualizerSampleProvider` inside `NAudioPlayerService` (`AudioFileReader -> EqualizerSampleProvider -> AudioAnalyzerSampleProvider -> WaveOutEvent`), capturing post-EQ, post-volume/Mute, and post-balance audio samples.
  - On the audio thread (`Read()`), perform zero-allocation capture only: write downmixed mono samples into a fixed 1024-sample ring buffer and accumulate per-channel `Left` and `Right` peak magnitudes under a brief lock.
  - On UI demand (`CaptureSnapshot()`), copy the ring buffer and reset the accumulated peaks, apply a precomputed Hann window, run `NAudio.Dsp.FastFourierTransform.FFT(true, 10, ...)`, map bins into 20 logarithmically spaced frequency bands (`~40 Hz – 16 kHz`) converted from decibels (`-60 dB .. 0 dB`) into `[0..1]`, and return an `AudioSpectrumSnapshot`. Provide `Reset()` invoked on `Stop`, `Unload`, `Load`, and seek so stale audio energy never lingers.
  - Implement `GetSpectrumSnapshot()` in `WpfAudioPlayerService` and test fakes cleanly (returning `AudioSpectrumSnapshot.Empty` by default).
- **ViewModel & localization (`MainViewModel` + `Resources`)**:
  - Expose `VisualizerMode`, `VisualizerModeToolTip`, `CycleVisualizerModeCommand`, and `AudioSpectrumSnapshot CaptureVisualizerSnapshot()` on `MainViewModel` (returning `AudioSpectrumSnapshot.Empty` when `!IsPlaying` or `VisualizerMode == VisualizerMode.Off`).
  - Guard startup restoration with a user-modification flag so early clicks on the visualizer before `InitializeAsync` finishes are never overwritten; persist `VisualizerMode` in `Shutdown()`.
  - Add Russian tooltips and dimmed off-state label text to application resources.
- **Custom WPF rendering control (`SpectrumVisualizerControl`) & `MainWindow` integration**:
  - Implement a lightweight `FrameworkElement` rendering directly in `OnRender(DrawingContext)` using frozen brushes and pens (zero dynamic visual-tree child creation per frame).
  - Maintain per-band smoothed display values (`barValues`), peak-hold caps (`peakValues`) with short hold counters and gravity drop, plus smoothed stereo `L/R` display values and peak caps. Expose `bool UpdateFrame(AudioSpectrumSnapshot snapshot, bool isPlaying)` returning `true` while any bar or peak cap still holds visible energy above a tiny epsilon (`> 0.002f`), allowing the window to stop the render timer once decay completes.
  - Place `SpectrumVisualizerControl` inside a compact clickable border (`~36 px` height) in Row 0 of `MainWindow` directly above `SbProgress`, keeping it visible in Window Shade mode.
  - Drive rendering with a `DispatcherTimer` (~33 ms / ~30 FPS) managed by `MainWindow`: active only while playing or decaying to zero, and immediately stopped when `VisualizerMode == Off`, `WindowState == Minimized`, decay finishes, or `Window_Closing` runs.
  - Add semantic theme brushes in both Light and Dark Winamp theme dictionaries so the LCD display frame, subtle grid, peak caps, and muted label match both themes seamlessly.
- **Versioning**: Synchronously increment the three SemVer assembly attributes of Task_3 from `0.6.0-beta.1` to `0.7.0-beta.1` before the `feat` commit.

## Testing Decisions

- **Good tests**: Verify observable external behavior through public seams—real FFT frequency-band separation on synthetic sine waves, stereo L/R balance reflection, XML persistence round-trip and legacy fallback, ViewModel state/command synchronization, deterministic decay physics, and live WPF STA UI placement/click cycling—without coupling to private internals.
- **Seams**:
  1. **DSP seam (`AudioAnalyzerSampleProvider`)**: Feed deterministic synthetic sine waves (`100 Hz`, `1 kHz`, `8 kHz`) and silence/stereo-panned signals through `EqualizerSampleProvider -> AudioAnalyzerSampleProvider`; assert low/mid/high energy concentrates in the corresponding lower/middle/upper spectrum bands, stereo balance shifts `LeftLevel`/`RightLevel`, Mute/Volume=0 yields zero, and `Reset()` clears energy.
  2. **Persistence seam (`SessionState` & `XmlSessionStateService`)**: Verify `VisualizerMode` round-trips atomically, invalid enum values normalize to `SpectrumAndLevel`, and legacy XML without `<VisualizerMode>` loads cleanly as `SpectrumAndLevel`.
  3. **ViewModel seam (`MainViewModel`)**: Verify `CycleVisualizerModeCommand` cycles `SpectrumAndLevel -> LevelOnly -> Off -> SpectrumAndLevel`, `CaptureVisualizerSnapshot()` honors `IsPlaying` and `Off`, early user edits survive `InitializeAsync`, and `Shutdown` persists the selected mode.
  4. **Decay & UI seam (`SpectrumVisualizerControl` + `MainWindow` in STA)**: Verify smooth decay returns `hasActiveEnergy == false` after playback stops, and instantiate `MainWindow` in STA to confirm the visualizer sits above `SbProgress`, stays visible in Window Shade compact mode, and cycles all three modes on click.
- **Prior art**: Existing MSTest suites (`EqualizerTests`, `ThemeAndWindowShadeTests`, `SessionRestoreTests`) using `TestServiceFakes` and STA UI harnesses.

## Out of Scope

- Time-domain oscilloscope waveform mode (may be added as a future mode if desired).
- Configurable FFT window size, band count, or custom visualizer color pickers in UI.
- Full-screen visualization plugins (MilkDrop-style shaders).
- Changes to Task_1 or Task_2.

## Further Notes

- Pull-based snapshots (`GetSpectrumSnapshot()`) ensure audio thread execution stays deterministic and free of UI dispatcher contention regardless of playback duration or UI load.
- Stopping the 30 FPS `DispatcherTimer` automatically after smooth decay finishes and while the window is minimized keeps idle CPU overhead at zero.
