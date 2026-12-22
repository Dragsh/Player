# Task_4 Stage 4: WASAPI Output Selection, Gapless Playback, Crossfade (1–10s), and ReplayGain

Status: ready-for-agent
Target Version: `0.21.0-beta.1` (`0.21.0.0` / `0.21.0.1` / `0.21.0-beta.1`)

---

## Problem Statement

Simple Winamp (`Task_4`) currently outputs exclusively through `WaveOutEvent` on the Windows default audio device at a fixed 44.1 kHz stereo float mixer rate, with no way to choose a specific sound card or WASAPI Shared/Exclusive mode. When crossfade is turned off, consecutive tracks stop and reopen the audio device between tracks, introducing an audible gap that breaks live albums and DJ mixes. Crossfade presets extend to 12 seconds without a continuous 1–10 s slider in a dedicated settings window. Finally, tracks from different albums and mastering eras vary wildly in loudness because ReplayGain tags and a global Preamp stage are not yet supported.

## Solution

Modernize the NAudio playback engine strictly inside `HW2_Shvaiko_V2/Task_4/` and `HW2_Shvaiko_V2/Task_4.Tests/` and expose its controls in a new themed Audio Settings window opened from a gear button in the main header:
1. **Audio Output Device & API Selection**: Enumerate active Windows render devices (`MMDeviceEnumerator`) and let users switch between `WaveOutEvent`, `WASAPI Shared`, and `WASAPI Exclusive` on the fly without losing playback position. Dynamically adapt the mixer sample rate and output encoding (Float → PCM16/24 when required) to the target device, falling back safely from busy/unsupported `WASAPI Exclusive` to `WASAPI Shared` and from unplugged saved devices to the Windows default device with status-bar notifications.
2. **Gapless Playback & Configurable Crossfade (1–10 s)**: Automatically preload the next eligible track (honoring queue, shuffle, repeat mode, and sleep timer) ~5–10 s before end of track and chain it at the exact sample boundary inside the dual-deck mixer without stopping the output device whenever crossfade is off and gapless is enabled. Provide a continuous 1–10 s crossfade slider with on/off toggle in Audio Settings (and align quick presets to 0/2/4/6/8/10 s, clamping legacy values > 10 s).
3. **ReplayGain & Global Preamp**: Read `REPLAYGAIN_TRACK_GAIN`, `REPLAYGAIN_ALBUM_GAIN`, peak tags, and Opus `R128_TRACK_GAIN` / `R128_ALBUM_GAIN` (+5.0 dB offset to -18 LUFS) via TagLibSharp, cache them optionally in `TrackItem` / `playlistsState.xml` with lazy background backfill for legacy playlists, apply per-deck peak-safe gain before mixing (so crossfades match loudness smoothly), and provide a global always-active Preamp (-12..+12 dB) before the 5-band BiQuad equalizer and soft limiter.

## User Stories

1. As a listener, I want a gear button in the player header that opens a dedicated Audio Settings window, so that I can configure output hardware, transitions, and loudness in one place.
2. As a listener, I want the Audio Settings window to follow the current Light or Dark theme with matching native window chrome, so that it feels cohesive with the main player.
3. As a listener, I want to see a list of all active Windows audio output devices (and a Refresh button), so that I can route playback to my headphones, DAC, or speakers independently of the system default.
4. As a listener, I want to choose between `WaveOutEvent`, `WASAPI Shared`, and `WASAPI Exclusive` output modes, so that I can balance compatibility, latency, and direct hardware output.
5. As a listener, I want the mixer sample rate to adapt dynamically to the selected device's format (with resampling and Float-to-PCM16/24 conversion when needed), so that WASAPI Shared and Exclusive work reliably across 44.1/48/96 kHz DACs.
6. As a listener, I want `WASAPI Exclusive` to fall back automatically to `WASAPI Shared` with a clear status notification if the device is busy or rejects exclusive formats, so that playback never crashes or goes silent.
7. As a listener, I want switching audio device or output API while a track is playing to hot-swap immediately without losing my playback position, so that I can compare devices or switch to headphones mid-song.
8. As a listener, I want playback to fall back automatically to the Windows default output device with a status notification if my previously saved sound card is unplugged, so that the player keeps working smoothly.
9. As a listener, I want Gapless Playback enabled by default when Crossfade is off, so that live albums, classical movements, and DJ mixes play continuously with zero audible silence between tracks.
10. As a listener, I want to toggle Gapless Playback on or off in Audio Settings, so that I can restore traditional discrete track transitions whenever I prefer.
11. As a listener, I want Gapless preloading to respect the global «Играть следующим» queue, Shuffle, Repeat Off/One/All, and Sleep Timer (`AfterCurrentTrack`), so that the preloaded track always matches playback rules.
12. As a listener, I want any change to the queue, shuffle, repeat mode, sleep timer, seek position, or playlist deletion to invalidate an outdated preloaded track safely, so that the wrong song never plays next.
13. As a listener, I want Gapless transitions to automatically update the Now Playing card, playlist highlight, bookmarks, Windows SMTC, and tray notifications, so that the UI stays synchronized with the seamlessly playing audio.
14. As a listener, I want a Crossfade on/off toggle and a continuous 1–10 second slider in Audio Settings (plus aligned 0/2/4/6/8/10 s quick presets in the header menu), so that I can fine-tune song blending.
15. As a listener, I want legacy crossfade settings above 10 seconds to clamp cleanly to 10 seconds on load, so that upgrading from `0.20.0-beta.1` preserves my preference without errors.
16. As a listener, I want ReplayGain mode selection (`Выкл`, `По треку`, `По альбому`) in Audio Settings, so that tracks from mixed playlists play at consistent perceived loudness.
17. As a listener, I want `По альбому` mode to fall back to Track gain when Album ReplayGain tags are missing, so that mixed albums still benefit from loudness normalization.
18. As a listener, I want ReplayGain to prevent digital clipping using peak tags (`gain * peak <= 1.0`), so that loud boosts never distort peak transients.
19. As a listener, I want ReplayGain applied per deck before crossfade/gapless mixing, so that transitions between quiet and loud tracks maintain matched volume throughout the overlap.
20. As a listener, I want Opus `R128_TRACK_GAIN` and `R128_ALBUM_GAIN` tags recognized with the standard +5.0 dB conversion to ReplayGain's -18 LUFS reference, so that modern Opus collections normalize alongside MP3/FLAC/Vorbis/M4A.
21. As a listener, I want a global Preamp slider (-12..+12 dB, default 0 dB, with reset button) that always applies before the 5-band equalizer and soft limiter, so that I can add headroom for heavy EQ boosts or amplify quiet untagged files.
22. As a listener, I want live internet radio streams to bypass ReplayGain and Gapless/Crossfade while still honoring Preamp, EQ, and output device selection, so that live audio behaves naturally.
23. As a listener, I want ReplayGain tags cached in playlist metadata and lazily read in the background for older playlists without blocking the UI, so that playback starts instantaneously.
24. As a listener, I want all new audio settings (`AudioOutputApi`, `AudioOutputDeviceId`, `GaplessPlaybackEnabled`, `ReplayGainMode`, `PreampDb`, `CrossfadeDurationSeconds`) saved automatically in `sessionState.xml` with full backwards compatibility for legacy XML files, so that my setup persists across restarts.

## Implementation Decisions

- **Audio Output Layer & Device Enumeration**:
  - Add output configuration types (`AudioOutputApi`, `AudioOutputDeviceInfo`, `AudioOutputBackendInfo`) and an injectable device-enumeration interface (`IAudioDeviceEnumerator` + `WasapiAudioDeviceEnumerator` wrapping `MMDeviceEnumerator` for active render devices).
  - Add `AudioOutputFactory` encapsulating creation of `WaveOutEvent`, `WasapiOut` Shared, and `WasapiOut` Exclusive:
    - Shared mode adopts the device `MixFormat.SampleRate` (stereo IEEE Float).
    - Exclusive mode probes supported device formats (Float32 / PCM24 / PCM16 across preferred sample rates including device mix rate, 48 kHz, and 44.1 kHz) and wraps the IEEE Float mixer pipeline in a matching PCM sample-to-wave converter when required.
    - If a saved `DeviceId` is missing or unavailable, fall back to the default render device and record a fallback reason.
    - If `WASAPI Exclusive` initialization throws (device in use, unsupported format, COM error), fall back cleanly to `WASAPI Shared` (and if needed, `WaveOutEvent`) and record the fallback reason.
- **Unified DSP Pipeline**:
  - Chain order: `IAudioStreamReader` → `AudioFormatNormalizer` (stereo IEEE Float at active output `SampleRate`) → `ReplayGainSampleProvider` (per deck, bypassed for live streams or `Off`) → `DeckEnvelopeSampleProvider` → `DualDeckMixerSampleProvider` → `EqualizerSampleProvider` (`PreampDb` → 5-band BiQuad EQ → Soft Fade → Volume/Balance → Soft Limiter at `0.90f`) → `AudioAnalyzerSampleProvider` (dynamic `SampleRate`) → output player.
  - `ReplayGainSampleProvider` is allocation-free in `Read()`, accepts a linear gain multiplier, and applies transparent bypass when gain is `1.0f`.
  - `EqualizerSampleProvider` gains a thread-safe `PreampDb` property clamped to `-12..+12 dB`, applied linearly (`10^(dB/20)`) immediately before BiQuad filtering and soft limiting so `AudioAnalyzerSampleProvider` reflects the adjusted spectrum and peaks.
- **Gapless Sample-Boundary Chaining & Preloading**:
  - Extend `DualDeckMixerSampleProvider` with `SetPreloadedNextDeck(deck)` and `CancelPreloadedNextDeck()`. When the active deck ends cleanly while a preloaded deck is present (and no crossfade is active), immediately splice samples from the preloaded deck inside the same `Read()` call to fill the remaining buffer frames with zero silence gap, promote it to the active deck, schedule asynchronous disposal of the finished deck off the audio thread, and notify `GaplessTransitioned`.
  - Extend `IAudioPlayerService` with output settings/events (`OutputApi`, `OutputDeviceId`, `ActiveOutputInfo`, `GaplessPlaybackEnabled`, `ReplayGainMode`, `PreampDb`, `ApplyOutputSettings(...)`, `SetCurrentTrackReplayGain(...)`, `TryPreloadNextTrack(...)`, `ClearPreloadedNextTrack()`, `TryCrossfadeTo(..., ReplayGainInfo?)`, `GaplessTransitioned`, `OutputDeviceFallback`). Keep `WpfAudioPlayerService` compiling cleanly with safe no-op/unsupported behavior.
  - Hot-swap in `NAudioPlayerService.ApplyOutputSettings(...)` saves current position and playing state, cancels active crossfade/preload onto the current track, rebuilds the mixer/EQ/analyzer pipeline at the new device's sample rate, restores position and ReplayGain/EQ/Preamp/Volume/Balance/Fade settings, resumes playback if previously playing, and raises `OutputDeviceFallback` when fallback occurs.
- **Crossfade Alignment (1–10 s)**:
  - Lower `CrossfadePresets.MaxPresetSeconds` and `MaxDurationSeconds` from `12` to `10` with standard presets `0, 2, 4, 6, 8, 10`. Normalize/clamp any persisted value `> 10` down to `10` and `< 0` to `0`.
  - Keep `Crossfade` mutually exclusive with `Gapless` at trigger time: `Gapless` preloads and chains only when `CrossfadeDurationSeconds == 0` and `GaplessPlaybackEnabled == true`.
- **ReplayGain Metadata & Persistence**:
  - Add `ReplayGainMode` (`Off`, `Track`, `Album`) and `ReplayGainInfo` (nullable `TrackGainDb`, `TrackPeak`, `AlbumGainDb`, `AlbumPeak`) with `ComputeLinearGain(mode, preventClipping)` handling `Album → Track` fallback, safe clamping, and peak limiting (`min(gain, 1 / peak)` when `peak > 0`).
  - Extend `TagLibTrackMetadataService` to parse standard TagLib# ReplayGain properties, fallback custom `TXXX` / Vorbis comments if present, and Opus `R128_TRACK_GAIN` / `R128_ALBUM_GAIN` (dividing Q7.8 integer by `256.0` and adding `+5.0 dB`). Provide `LoadReplayGainAsync(filePath)` for lazy background backfill of legacy playlist tracks.
  - Add optional serializable nullable ReplayGain fields to `TrackItem` (preserved in `CloneForPersistence()` and `playlistsState.xml`).
  - Add `AudioOutputApi`, `AudioOutputDeviceId`, `GaplessPlaybackEnabled` (default `true`), `ReplayGainMode` (default `Off`), and `PreampDb` (default `0.0`) to `SessionState` (`sessionState.xml`) with safe normalization and defaults for legacy XML files.
- **Audio Settings UI**:
  - Add a gear icon button (`BtnAudioSettings`) in the `MainWindow` header next to `BtnTrayOptions`.
  - Add `AudioSettingsViewModel` and `AudioSettingsWindow` (styled with `DynamicResource` Light/Dark brushes and `NativeWindowThemeHelper`, matching `TagEditorWindow` conventions).
  - Expose output API selector, device dropdown with refresh button, live active-backend status (including fallback notice), Gapless checkbox, Crossfade toggle + 1–10 s slider, ReplayGain mode selector, and Preamp -12..+12 dB slider with reset button.
  - Update `MainWindow` quick crossfade submenu to `0, 2, 4, 6, 8, 10 с`.
  - Localize new user-facing strings in `Properties/Resources.resx` and `Resources.Designer.cs`.
- **Versioning**:
  - Bump `Properties/AssemblyInfo.cs` synchronously to `0.21.0.0` / `0.21.0.1` / `0.21.0-beta.1`.

## Testing Decisions

- Prefer testing observable behavior at the highest practical seams: `AudioOutputFactory` (via fake enumerator/probe), `DualDeckMixerSampleProvider` (sample-level gapless splicing), `ReplayGainInfo` / `ReplayGainSampleProvider` / `EqualizerSampleProvider` (DSP gain math), `TagLibTrackMetadataService` (tag parsing helpers including Opus R128), `SessionState` / `XmlSessionStateService` / `XmlPlaylistStorageService` (XML round-trip and legacy compatibility), `AudioSettingsViewModel`, and `MainViewModel` (via `FakeAudioPlayerService`).
- New tests go in `Stage4AudioEngineTests.cs` inside `HW2_Shvaiko_V2/Task_4.Tests/`, and existing `CrossfadeTests.cs` / `TestServiceFakes.cs` are updated for the 10 s crossfade cap and expanded `IAudioPlayerService` / `ITrackMetadataService` contracts.
- Never alter `Task_1`, `Task_2`, or `Task_3` (including `Task_3.Tests`).

## Out of Scope

- Writing/editing ReplayGain tags back into audio files or computing LUFS loudness scans across albums.
- Per-track custom crossfade curves or beat-matching.
- Single-instance shell IPC / file associations or synchronized `.lrc` lyrics (future stages).
- Stable `1.0.0` release exit (beta stays `0.x.y-beta.N` until explicitly requested).

## Further Notes

- Existing `AudioAnalyzerSampleProvider` fills the role referenced as `FftSampleProvider` in the design brief and already adapts its FFT bin map to the active mixer sample rate.
- Live radio streams never participate in ReplayGain attenuation, Gapless preloading, or Crossfade, while Preamp, EQ, and output device/API selection continue to work uniformly.
