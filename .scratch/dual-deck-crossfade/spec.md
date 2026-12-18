# Dual-Deck Crossfade with Resampling Mixer

Status: ready-for-agent

## Problem Statement

Simple Winamp (`Task_3`) currently supports short Soft Fade ramps (`0–1000 ms`) on Play/Pause/Stop and manual track switches, but automatic playlist transitions still wait until the current track completely ends (`MediaEnded`), tear down `WaveOutEvent`, and open the next track sequentially with an audible gap and no overlap. Listeners who want continuous DJ-style / Winamp-style album or party playback need true Dual-Deck Crossfade that overlaps the ending of Track A with the beginning of Track B for a configurable number of seconds — even when the two files have different sample rates (e.g., 44.1 kHz MP3 + 48 kHz FLAC/M4A) or channel counts (mono + stereo) — while keeping the 5-band Equalizer, Volume, Mute, Balance, Soft Limiter, and Spectrum/Oscilloscope Visualizer seamlessly unified.

## Solution

Introduce a single-output Dual-Deck DSP mixer (`DualDeckMixerSampleProvider` + `DeckEnvelopeSampleProvider` + `AudioFormatNormalizer`) built on NAudio 1.10.0's `MixingSampleProvider`, `WdlResamplingSampleProvider`, and `MonoToStereoSampleProvider` running at a canonical stereo float mixer format (`44100 Hz, 2ch IEEE float`) upstream of the master `EqualizerSampleProvider -> AudioAnalyzerSampleProvider -> WaveOutEvent` chain. When automatic crossfade is enabled (`CrossfadeDurationSeconds` presets: `Выкл / 2 / 4 / 6 / 8 / 12 с`, default `Выкл`), `MainViewModel` monitors remaining track time and triggers `IAudioPlayerService.TryCrossfadeTo(...)` N seconds before the end of Track A. Deck A smoothly fades out along an equal-power (`cos`) curve while Deck B fades in along a complementary equal-power (`sin`) curve on the same continuous `WaveOutEvent`, maintaining constant perceived loudness, unified post-mix EQ/Volume/Balance/Limiter, live blended FFT/oscilloscope visualization, and automatic disposal of Deck A's file handle as soon as its fade-out finishes.

## User Stories

1. As a listener, I want a `Кроссфейд треков` submenu in `BtnTrayOptions` (`Выкл`, `2 с`, `4 с`, `6 с`, `8 с`, `12 с`, off by default), available in both full mode and Window Shade mode, so that I can opt in to seamless track overlapping.
2. As a listener, I want the next track in my playlist (respecting sequential order, `Shuffle`, `Repeat All`, and `Repeat One`) to start fading in N seconds before the current track ends while the outgoing track fades out smoothly using an equal-power (`cos`/`sin`) curve with zero loudness dip and zero hardware glitch.
3. As a listener, I want crossfading to work seamlessly between files with different sample rates and channel counts (e.g., 22.05 kHz mono WAV into 48 kHz stereo WAV/MP3/FLAC/M4A) via automatic channel normalization and `WdlResamplingSampleProvider`.
4. As a listener, I want the master 5-band Equalizer, Volume, Mute, Balance, Soft Limiter, and Spectrum/Oscilloscope Visualizer to apply continuously to the blended crossfade output, and pausing/resuming mid-crossfade to pause/resume both decks together.
5. As a listener, I want short tracks to clamp effective overlap safely (at most 45% of each track's duration, and skipped for sub-1-second clips) so crossfading never cuts off short tracks prematurely or lets Deck B finish before Deck A finishes fading out.
6. As a listener, I want the last track of the playlist (when `RepeatMode == Off`) or a track governed by Sleep Timer `После текущего трека` / pre-fade countdown NOT to crossfade or cut short, playing cleanly to its natural end.
7. As a listener, I want broken/missing next tracks to be silently skipped during crossfade candidate resolution (logged via `IErrorLogService`, never killing the still-playing outgoing track if no valid next track exists).
8. As a listener, I want seeking, stopping, unloading (including Tag Editor file unlock), or manually switching tracks mid-crossfade to immediately release the outgoing deck's file handle with zero leaks.
9. As a listener, I want `CrossfadeDurationSeconds` to persist across restarts in `sessionState.xml`, with older XML files safely defaulting to `0` (`Выкл`), invalid values clamped to `[0, 12]`, and early user edits before `InitializeAsync` completes never overwritten.

## Implementation Decisions

- **Workspace boundary**: All production code, resources, tests, and version metadata stay strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`. `Task_1` and `Task_2` remain untouched.
- **Presets & Session persistence (`Models/CrossfadePresets.cs`, `Models/SessionState.cs`)**:
  - `CrossfadePresets`: `OffSeconds = 0`, `ShortSeconds = 2`, `MediumSeconds = 4`, `LongSeconds = 6`, `ExtraLongSeconds = 8`, `MaxPresetSeconds = 12`, `DefaultDurationSeconds = 0`, `MaxDurationSeconds = 12`, `NormalizeDurationSeconds(int)`.
  - Extend `SessionState` with `int CrossfadeDurationSeconds` (default `0`), included in `CreateDefault()` and `Normalize()`. Legacy `sessionState.xml` without `<CrossfadeDurationSeconds>` safely defaults to `0`.
- **DSP Pipeline (`Services/DeckEnvelopeSampleProvider.cs`, `Services/DualDeckMixerSampleProvider.cs`)**:
  - `DeckEnvelopeSampleProvider : ISampleProvider`: wraps a normalized stereo `ISampleProvider` with thread-safe equal-power fade-in (`sin(t * pi/2)`) and fade-out (`cos(t * pi/2)`) per stereo frame, instant reset/snap on seek or replay, and `CompleteOnFadeOutZero` mode so a fading-out deck naturally returns `0` once it reaches silence, prompting `MixingSampleProvider` to detach it cleanly.
  - `AudioFormatNormalizer` (helper inside `DualDeckMixerSampleProvider.cs`): converts mono via `MonoToStereoSampleProvider`, >2 channels via a lightweight stereo downmix provider, and mismatched sample rates via `WdlResamplingSampleProvider` to target `WaveFormat.CreateIeeeFloatWaveFormat(44100, 2)`.
  - `DualDeckMixerSampleProvider : ISampleProvider`: owns `MixingSampleProvider(targetFormat) { ReadFully = false }`, manages `_activeDeck` and `_outgoingDeck`, handles `SetActiveDeck(...)`, `CrossfadeToDeck(nextDeck, durationMs)`, `CancelOutgoingDeck()`, `ReattachActiveDeckIfNeeded()`, and `ClearAllDecks()`. Disposes completed outgoing decks off the audio thread via `MixerInputEnded` callback (never synchronously inside `Read`).
- **Audio Engine Contract & Implementations (`Services/IAudioPlayerService.cs`, `NAudioPlayerService.cs`, `WpfAudioPlayerService.cs`)**:
  - Add `bool SupportsCrossfade { get; }` and `bool TryCrossfadeTo(string filePath, int durationMs, out string errorMessage)` to `IAudioPlayerService`.
  - Refactor `NAudioPlayerService` to feed `DualDeckMixerSampleProvider -> EqualizerSampleProvider -> AudioAnalyzerSampleProvider -> WaveOutEvent`. Keep a single continuous `WaveOutEvent` across `TryCrossfadeTo` calls; validate and open the incoming `AudioFileReader` before touching the active deck so failures leave Deck A playing undisturbed; clamp effective crossfade duration against incoming track duration (`<= 45%`); re-attach active deck on replay or seek after EOF; and synchronously dispose both decks on `ReleasePlaybackResources()` / `Unload()` / `Dispose()`.
  - `WpfAudioPlayerService` reports `SupportsCrossfade => false` and returns `false` from `TryCrossfadeTo`.
- **Queue & ViewModel Coordination (`Models/PlaybackSession.cs`, `ViewModels/MainViewModel.cs`)**:
  - Add non-mutating `HasNextTrackForAutoAdvance()`, `GetAutoAdvanceCandidates()`, and atomic `CommitAutoAdvance(TrackItem nextTrack)` to `PlaybackSession`.
  - In `MainViewModel`: expose `CrossfadeDurationSeconds`, `IsCrossfadeEnabled`, `IsCrossfadeSupported`, `IsCrossfadeOff/2/4/6/8/12`, `CrossfadeMenuHeader`, and `SetCrossfadeDurationCommand`.
  - In `AudioPlayer_PositionChanged`, when `CrossfadeDurationSeconds > 0`, `IsCrossfadeSupported`, `IsPlaying`, `!_isDraggingProgress`, `!_isAutoAdvancing`, `!_isReloadingActiveTrackForTagEdit`, `!_crossfadeTriggeredForCurrentPlay`, Sleep Timer is neither `AfterCurrentTrack` nor in countdown pre-fade, `duration > 1 s`, and `remaining <= effectiveCrossfadeSec`: iterate `GetAutoAdvanceCandidates()`, invoke `_audioPlayer.TryCrossfadeTo(...)`, commit the first valid track with `_session.CommitAutoAdvance(...)`, update UI/cover art/tray notification/scroll, and silently log any skipped broken tracks.
  - Reset `_crossfadeTriggeredForCurrentPlay = false` on track transitions and manual seeks.
- **UI & Localization (`Views/MainWindow.xaml`, `Properties/Resources.resx` & `.Designer.cs`)**:
  - Add `MenuCrossfade` submenu (`Выкл / 2 с / 4 с / 6 с / 8 с / 12 с`) inside `TrayOptionsMenu` next to `MenuAudioFade`.
  - Add Russian menu header resources `CrossfadeMenuHeaderOff` and `CrossfadeMenuHeaderActiveFormat`.
- **Versioning**:
  - Synchronously bump `Properties/AssemblyInfo.cs` to `0.15.0-beta.1` (`AssemblyVersion("0.15.0.0")`, `AssemblyFileVersion("0.15.0.1")`, `AssemblyInformationalVersion("0.15.0-beta.1")`) per `AGENTS.md`.

## Testing Decisions

- **Seams**:
  1. **DSP Mixer & Equal-Power Resampling seam (`DeckEnvelopeSampleProvider` & `DualDeckMixerSampleProvider`)**: Verify equal-power constant loudness (`sqrt(out^2 + in^2) ≈ 1.0`) at midpoint, automatic mono->stereo + 22.05 kHz / 48 kHz -> 44.1 kHz resampling through `MixingSampleProvider`, automatic detachment & disposal callback of outgoing deck upon fade-out completion, and immediate cancellation on `CancelOutgoingDeck()` / `ClearAllDecks()`.
  2. **Persistence seam (`CrossfadePresets`, `SessionState`, `XmlSessionStateService`)**: Verify `CrossfadeDurationSeconds` round-trip, clamping/normalization (`-5 -> 0`, `99 -> 12`), and legacy XML fallback to `0`.
  3. **Real NAudio dual-WAV integration seam (`NAudioPlayerService`)**: Generate two real WAV files with different formats (e.g., 22050 Hz mono + 48000 Hz stereo), play Deck A, execute `TryCrossfadeTo` into Deck B, verify active crossfade produces non-zero blended audio/spectrum snapshot, verify invalid file leaves Deck A intact and returns `false`, and verify `Unload()` unlocks both files cleanly.
  4. **Queue & ViewModel seam (`PlaybackSession` & `MainViewModel` + `FakeAudioPlayerService`)**: Verify `GetAutoAdvanceCandidates` + `CommitAutoAdvance` (sequential, `Repeat All`, `Repeat One`, `Shuffle`), automatic trigger at `duration - CrossfadeDurationSeconds`, skipping broken candidate without killing Deck A, suppression at end-of-playlist (`Repeat Off`) and under Sleep Timer `AfterCurrentTrack`, re-arming after seek, early user-edit preservation across `InitializeAsync`, and persistence on `Shutdown`.
  5. **WPF UI seam (`MainWindow` in STA)**: Verify `MenuCrossfade` presets (`Выкл`, `2 с`..`12 с`) and dynamic header updates inside `TrayOptionsMenu`.

## Out of Scope

- Beat-matching / BPM detection or silence-stripping gapless analysis.
- Separate manual DJ A/B deck fader UI sliders.
- Changes to `Task_1` or `Task_2`.
