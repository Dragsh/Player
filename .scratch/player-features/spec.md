# Player Feature Expansion: Repeat One, Album Art & Extended Tags, Multi-Format Audio (Priority 2)

Status: ready-for-agent

## Problem Statement

After completing Priority 1 (Playlist UX & Window Geometry) and Priority 3 (Architectural Polish, Localization & Error Observability), three functional backlog items remain in Priority 2:
1. **Repeat One mode**: Playback currently supports only a boolean `IsRepeat` (playlist repeat on/off) with no way to repeat a single track continuously.
2. **Album cover art & extended tags**: `TrackItem` does not expose `Year` or `Genre`, embedded album artwork (`TagLib.Tag.Pictures`) is never extracted, and the UI displays only title/artist, duration, bitrate, and sample rate.
3. **Additional audio formats**: `TagLibTrackMetadataService` and the file picker filter only accept `.mp3`, even though `TagLib#` and `NAudio`'s `AudioFileReader` (Wave/MP3/Media Foundation) can also handle `.wav`, `.flac`, and `.m4a`.

## Solution

Implement Priority 2 strictly inside `HW2_Shvaiko_V2/Task_3`:

1. **`RepeatMode { Off, All, One }` & backward-compatible persistence**:
   - Add `RepeatMode` enum (`Off`, `All`, `One`) in `Models/PlaybackSession.cs`.
   - Extend `PlaybackSession` with `RepeatMode` property and `CycleRepeatMode()` (`Off -> All -> One -> Off`), while preserving `IsRepeat` (`RepeatMode != RepeatMode.Off`; setter maps `true -> All`, `false -> Off`) for backward compatibility.
   - Update `PlaybackSession.HandleMediaEnded()` so `RepeatMode.One` always replays the active track (even when `IsShuffle` is enabled), `RepeatMode.All` wraps the playlist or repeats a single track in shuffle, and `RepeatMode.Off` stops at playlist end. Manual `Next()` / `Previous()` continue to navigate normally.
   - Extend `SessionState` with `RepeatMode` while keeping `<IsRepeat>` synchronized and backward-compatible: legacy `sessionState.xml` files containing only `<IsRepeat>true</IsRepeat>` deserialize as `RepeatMode.All`, while new files persist both `<RepeatMode>` and `<IsRepeat>` with `<RepeatMode>` taking precedence.
   - Expose `RepeatMode`, `IsRepeatOne`, `RepeatModeLabel`, `RepeatModeToolTip`, and `CycleRepeatModeCommand` on `MainViewModel`.
   - Replace the 2-state repeat checkbox in `Views/MainWindow.xaml` with a 3-state repeat button (`BtnRepeatMode`) featuring active highlighting, a crisp `"1"` overlay badge (`RepeatOneBadge`) for `RepeatMode.One`, and a localized mode label (`Выкл` / `Все` / `1`).

2. **Album cover art & extended tags (`Year`, `Genre`, `Album`)**:
   - Add `Year` and `Genre` properties to `TrackItem` (optional constructor params with defaults, normalized in `NormalizeMetadata()`, persisted in `CloneForPersistence()`, and shown in `ToolTipText`).
   - Add `Models/TrackDetails.cs` (`CoverArtBytes`, `CoverArtMimeType`, `Album`, `Year`, `Genre`, `HasCoverArt`).
   - Extend `ITrackMetadataService` with `LoadTrackDetailsAsync(string filePath, CancellationToken cancellationToken = default)` implemented in `TagLibTrackMetadataService`: extracts front cover (falling back to first non-empty `TagLib.Tag.Pictures` entry, bounded by a safe size limit) and extended tags off the UI thread.
   - In `MainViewModel`, load cover art and extended details on demand for the active track with per-track cancellation (preventing races on rapid track switches and avoiding holding image blobs for every playlist item). Decode cover art into a frozen `BitmapImage` safely (invalid/corrupted image bytes log to `IErrorLogService` and degrade gracefully to no artwork).
   - Expose `CurrentCoverArt`, `HasCoverArt`, `CurrentTrackSubtitle` (`Album • Year • Genre`), `CurrentTrackDetailsToolTip`, and active extended tag properties (`CurrentTrackTitle`, `CurrentTrackArtist`, `CurrentTrackAlbum`, `CurrentTrackYear`, `CurrentTrackGenre`, `CurrentTrackFormatSummary`, `HasCurrentTrack`).
   - Update `Views/MainWindow.xaml` header with a compact clickable album art thumbnail (`BtnCoverArt` / `ImgTrackCoverArt`, using a `Style` fallback icon with `DataTrigger` so every `Image.Source` remains valid), a 1-line extended tag subtitle under the marquee, and a floating `TrackDetailsPopup` showing enlarged cover art and full tag breakdown on click.

3. **Multi-format audio support (`.mp3`, `.wav`, `.flac`, `.m4a`)**:
   - Define `TagLibTrackMetadataService.SupportedExtensions` (`.mp3`, `.wav`, `.flac`, `.m4a`) as the single source of truth for `IsSupportedAudioFile`, recursive folder scanning (`CollectAudioFiles`), Drag&Drop acceptance, and `BuildAudioFilesDialogFilter()`.
   - Update `Resources.resx` / `Resources.Designer.cs` with localized strings for repeat modes, extended tags, and the expanded audio filter, and wire `WpfDialogService` to use `TagLibTrackMetadataService.BuildAudioFilesDialogFilter()`.
   - Verify `NAudioPlayerService` playback/loading works with real `.wav` (in addition to `.mp3`) and gracefully reports `MediaFailed` if a file is corrupted or unsupported by local codecs.

## Testing Decisions

- Update `SessionRestoreTests.MainWindow_SessionRestore_UpdatesSlidersCheckBoxesProgressAndSelectionInWpfUi` to verify the upgraded 3-state `BtnRepeatMode` UI indicator (replacing the legacy `CheckBoxRepit`).
- Add dedicated tests in `PlayerFeaturesTests.cs` covering:
  1. `PlaybackSession` `RepeatMode` (`Off` / `All` / `One`), `CycleRepeatMode`, precedence of `RepeatMode.One` over `IsShuffle` on `HandleMediaEnded`, and normal manual `Next()`/`Previous()`.
  2. `SessionState` & `XmlSessionStateService` round-trip of `RepeatMode.One` and backward-compatible deserialization of legacy XML containing only `<IsRepeat>true</IsRepeat>` or `<IsRepeat>false</IsRepeat>`.
  3. `MainViewModel` repeat cycling, session restore/save of `RepeatMode.One`, and safe auto-advance termination if a `RepeatMode.One` track fails to reload.
  4. `TagLibTrackMetadataService` multi-format support (`.mp3`, `.wav`, `.flac`, `.m4a`), folder scanning across mixed formats, dialog filter generation from single source of truth, real `.wav` metadata + `NAudioPlayerService` loading, and embedded cover art + `Year`/`Genre` extraction (verified with a real generated MP3/WAV + embedded PNG via `TagLib#`).
  5. `MainViewModel` async cover art loading, cancellation/staleness protection, corrupted image resilience (logs to `IErrorLogService`), extended tag display properties, and STA WPF UI verification of `BtnRepeatMode`, `RepeatOneBadge`, `ImgTrackCoverArt`, `TxbTrackSubtitle`, and `TrackDetailsPopup`.
