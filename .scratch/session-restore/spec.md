# Automatic Session Save & Restore

Status: ready-for-agent

## Problem Statement

Currently, `Task_3` persists only the playlist (`playListSave.xml`) and equalizer settings (`equalizerSettings.xml`) across restarts. Every time the listener reopens the MP3 player, playback resets completely: the active track is forgotten, playback position returns to `00:00`, volume snaps back to `50`, balance resets to `0`, and `Shuffle` / `Repeat` flags reset to off. Listeners working through long tracks, audiobooks, mixes, or large playlists have to manually relocate their track, scrub back to where they left off, and reconfigure audio controls on every launch.

## Solution

Add automatic session persistence strictly inside `HW2_Shvaiko_V2/Task_3` using a dedicated atomic XML storage service (`ISessionStateService` / `XmlSessionStateService`) storing `%LocalAppData%\SimpleWinamp\sessionState.xml` (mirroring `XmlEqualizerSettingsService` and leaving `playListSave.xml` format untouched).

On application close (`MainViewModel.Shutdown`), capture a session snapshot **before** stopping and disposing the audio engine: current track path and 0-based playlist index, exact playback position in seconds, whether playback should restore in `Paused` state (`Playing` or `Paused` at close) vs `Stopped`, plus `Volume`, `Balance`, `IsShuffle`, and `IsRepeat`.

On next launch (`MainViewModel.InitializeAsync`), restore `Volume`, `Balance`, `IsShuffle`, and `IsRepeat`, load the saved playlist, locate the saved track (preferring exact index + path match to handle duplicate entries, then falling back to first matching path), load the file into `IAudioPlayerService` **without starting audio playback**, seek to the saved position, highlight and scroll to the track in the playlist, and place the player in `Paused` state (or `Stopped` at `00:00` if the app was closed while stopped). Pressing `Play` immediately resumes audio from the restored second.

## User Stories

1. As a listener, I want the player to automatically save my current track, playback position, volume, balance, Shuffle, and Repeat settings when I close the application, so that I do not lose my place between sessions.
2. As a listener, I want the player on next launch to restore volume, balance, Shuffle, and Repeat even if the playlist is empty or my previous track was removed, so that my audio and playback preferences always persist.
3. As a listener, when I closed the player while a track was playing or paused, I want that track loaded at the exact saved second in the `Paused` state without any sound auto-playing, so that I can resume right where I left off when ready.
4. As a listener, when a session is restored in `Paused` state, I want the progress slider (`SbProgress`), status progress bar (`ProgressPosition`), time display (`CurrentTimeText`), status text (`MM:SS / MM:SS`), track metadata (`TrackInfoText`, bitrate, kHz), and pause-blink indicator (`IsPaused`) to all reflect the restored track and position immediately.
5. As a listener, after restoring a paused track, I want clicking `Play` to start playback directly from the restored second (and allow scrubbing the progress slider before clicking `Play`), so that resuming feels seamless.
6. As a listener, when I closed the player after clicking `Stop` (or after the playlist finished naturally in `Stopped` state with an active track), I want that track restored loaded at `00:00` in the `Stopped` state (without pause blinking), so that the restored state matches how I left the player.
7. As a listener, when I closed the player with no active track loaded, I want no track loaded on next launch while still restoring volume, balance, Shuffle, and Repeat.
8. As a listener, if my playlist contains duplicate entries of the same audio file, I want the player to restore the exact playlist item I was listening to by using both the saved index and file path (falling back to the first matching path if items above it were added or removed).
9. As a listener, if the saved track file was deleted or moved while the app was closed (and therefore removed during playlist load), I want the player to silently leave no active track (`00:00`, `Stopped`, progress slider disabled) while still restoring volume, balance, Shuffle, and Repeat.
10. As a listener, when a track is restored on startup, I want it to be both highlighted as the active track (bold dark-green) and selected/scrolled into view in the playlist `ListBox`, so that I can immediately see where I am even in a long playlist.
11. As a listener, if the saved playback position is negative, invalid (`NaN`/`Infinity`), or greater than or equal to the track's current duration (for example, if the file was replaced with a shorter one or closed at EOF), I want the position to reset safely to `00:00` so pressing `Play` starts cleanly from the beginning instead of skipping immediately.
12. As a listener, if `sessionState.xml` is missing, empty, or corrupted, I want the player to silently fall back to default session values (`Volume = 50`, `Balance = 0`, `IsShuffle = false`, `IsRepeat = false`, no active track) without crashing or blocking startup.
13. As a listener, if I adjust volume, balance, Shuffle, Repeat, modify the playlist, or start playback before asynchronous startup loading completes, I want my live actions never to be overwritten by the loaded session state.
14. As a listener, if saving `sessionState.xml` fails on shutdown (e.g., due to filesystem permissions or disk error), I want a warning message shown consistently with playlist and equalizer save errors while the app still exits cleanly.

## Implementation Decisions

- **Workspace boundary**: All production code, project file updates, and unit/UI tests live strictly within `HW2_Shvaiko_V2/Task_3` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests`. `Task_1` and `Task_2` remain completely untouched.
- **Session domain model (`Models/SessionState.cs`)**:
  - Create a `[Serializable]`, `[XmlRoot("SessionState")]` DTO `SessionState` containing:
    - `string TrackPath` (empty string when no active track)
    - `int TrackIndex` (`-1` when no active track)
    - `double PositionSeconds` (`0.0` default)
    - `bool RestorePaused` (`true` when closed in `Playing` or `Paused`; `false` when closed in `Stopped` or without a track)
    - `double Volume` (`50.0` default, range `0..100`)
    - `double Balance` (`0.0` default, range `-100..100`)
    - `bool IsShuffle` (`false` default)
    - `bool IsRepeat` (`false` default)
  - Provide `SessionState.CreateDefault()` and `SessionState.Normalize()`:
    - Clamp `Volume` to `[0, 100]` (`NaN`/`Infinity` -> `50`).
    - Clamp `Balance` to `[-100, 100]` (`NaN`/`Infinity` -> `0`).
    - Normalize `TrackPath` (`null` -> `string.Empty`, trimmed) and `TrackIndex` (`< -1` -> `-1`; if `string.IsNullOrEmpty(TrackPath)`, force `TrackIndex = -1`, `PositionSeconds = 0`, `RestorePaused = false`).
    - Normalize `PositionSeconds`: if `!RestorePaused`, `double.IsNaN`, `double.IsInfinity`, or `< 0`, normalize to `0`.
- **Session persistence service (`Services/ISessionStateService.cs`, `Services/XmlSessionStateService.cs`)**:
  - Mirror `IEqualizerSettingsService` / `XmlEqualizerSettingsService`:
    - `SessionStateLoadResult` (`bool FileExists`, `SessionState State`, `NotFound()`).
    - `string DefaultSessionPath { get; }` defaulting to `%LocalAppData%\SimpleWinamp\sessionState.xml`.
    - `Task SaveAsync(SessionState state, string filePath = null, CancellationToken cancellationToken = default)`.
    - `Task<SessionStateLoadResult> LoadAsync(string filePath = null, CancellationToken cancellationToken = default)`.
  - Implement atomic writes using a unique `*.tmp` sibling file + `File.Replace` (with `File.Copy` fallback) and `finally` temp cleanup.
  - Use `XmlReaderSettings` with `DtdProcessing = DtdProcessing.Prohibit` and `XmlResolver = null` to prevent XXE/DTD attacks, throwing `InvalidDataException` on empty, wrong-root, or malformed XML.
  - Keep `playListSave.xml` (`ArrayOfTrackItem`) completely unchanged and backward-compatible.
- **Playback state machine (`Models/PlaybackSession.cs`)**:
  - Add `PlaybackTransition RestoreTrack(TrackItem track, bool paused)` to `PlaybackSession`:
    - Validates `track != null && PlayList.IndexOf(track) >= 0` (otherwise returns `PlaybackTransition.None`).
    - Clears `_shuffleHistory`, sets `CurrentTrack = track` (which sets `track.IsPlaying = true`), and sets `State = paused ? PlaybackState.Paused : PlaybackState.Stopped`.
    - Returns a `PlaybackTransition` indicating `trackChanged: true`, `shouldPlay: false`, `shouldPause: paused`, `shouldStop: !paused`, `clearSource: false`.
  - Existing transitions (`Play`, `Pause`, `Stop`, `Next`, `Previous`, `SelectAndPlay`, `RemoveTracks`, `Clear`, `LoadTracks`) continue working cleanly from the restored `Paused` or `Stopped` state:
    - `Play()` from restored `Paused` keeps `CurrentTrack` (`trackChanged: false`, `shouldPlay: true`), so `MainViewModel` calls `_audioPlayer.Play()` directly without reloading from `00:00`.
    - `Pause()` is disabled when already `Paused` (`CanExecute` checks `IsPlaying`).
    - `Stop()` transitions to `Stopped` and resets position to `00:00`.
- **ViewModel orchestration (`ViewModels/MainViewModel.cs`) & Composition Root (`App.xaml.cs`)**:
  - Inject optional `ISessionStateService sessionState = null` into `MainViewModel` constructor (preserving compatibility with existing unit tests) and pass `new XmlSessionStateService()` in `App.OnStartup`.
  - Track early user modification guards: `_hasUserModifiedVolume`, `_hasUserModifiedBalance`, `_hasUserModifiedShuffle`, `_hasUserModifiedRepeat`, and `_hasUserInteractedWithPlayback` (set on user commands like Play/PlaySelected/Next/Previous/LoadPlaylist/Clear/Remove).
  - **Startup (`InitializeAsync`)**:
    1. Load equalizer settings (existing `LoadEqualizerSettingsAsync`).
    2. Load session state (`LoadSessionStateAsync`): catch `OperationCanceledException` and any load/parse `Exception` silently (falling back to defaults, never blocking startup). If loaded and not disposed:
       - Apply `Volume` (if `!_hasUserModifiedVolume`), `Balance` (if `!_hasUserModifiedBalance`), `IsShuffle` (if `!_hasUserModifiedShuffle`), and `IsRepeat` (if `!_hasUserModifiedRepeat`) immediately, without marking them as user-modified.
    3. Load default playlist (`_playlistStorage.LoadAsync`, existing behavior).
    4. If playlist loaded, `!_hasUserModifiedPlaylist`, `!_hasUserInteractedWithPlayback`, and the loaded `SessionState` specifies a non-empty `TrackPath`:
       - Resolve track via helper:
         1. If `TrackIndex >= 0 && TrackIndex < Tracks.Count` and `string.Equals(Tracks[TrackIndex].Path, TrackPath, StringComparison.OrdinalIgnoreCase)`, select `Tracks[TrackIndex]`.
         2. Else select first `TrackItem` in `Tracks` with `Path` matching `TrackPath` (`OrdinalIgnoreCase`).
         3. If not found, do nothing (leave clean `Stopped`, `00:00`, no active track).
       - Restore matched track:
         - Record pending restore position (`_pendingRestorePositionSeconds = state.RestorePaused ? state.PositionSeconds : (double?)null`) **before** calling `_audioPlayer.Load(track.Path)`.
         - Call `ApplyTransition(_session.RestoreTrack(track, state.RestorePaused))`.
         - Inside `ApplyTransition` for `TrackChanged && !ShouldPlay`:
           - Call `_audioPlayer.Load(track.Path)` without calling `_audioPlayer.Play()`.
           - If `_audioPlayer.HasMedia`: update track display (`TrackInfoText`, `BitRateText`, `KhzText`), apply pending restore position if not yet consumed by `MediaOpened`, or keep `00:00` when `Stopped`.
         - Inside `AudioPlayer_MediaOpened`:
           - Set `ProgressMaximum = _audioPlayer.Duration.TotalSeconds`.
           - If `_pendingRestorePositionSeconds.HasValue`: consume it; if value is finite, `> 0`, and `< _audioPlayer.Duration.TotalSeconds`, set `_audioPlayer.Position = TimeSpan.FromSeconds(value)` and sync `ProgressValue`, `CurrentTimeText`, and `StatusText`; otherwise reset to `0` (`ProgressValue = 0`, `StatusText` formatted as `00:00 / MM:SS`).
           - Clear `_pendingRestorePositionSeconds` on any subsequent track change, `Stop`, `Unload`, `Clear`, or `MediaFailed`.
           - This guarantees identical behavior across both synchronous `NAudioPlayerService.Load` and asynchronous `WpfAudioPlayerService.Load` / test fakes.
         - Set `SelectedTrack = matchedTrack` (raising `SelectionSyncRequested` so `MainWindow` highlights and calls `LbxTreks.ScrollIntoView(matchedTrack)`).
  - **Shutdown (`Shutdown`)**:
    - Capture `SessionState` snapshot strictly **before** `Dispose()`:
      - `TrackItem currentTrack = _session.CurrentTrack;`
      - `int trackIndex = currentTrack != null ? _playList.IndexOf(currentTrack) : -1;`
      - `bool hasValidTrack = currentTrack != null && trackIndex >= 0 && !string.IsNullOrWhiteSpace(currentTrack.Path);`
      - `bool restorePaused = hasValidTrack && (_session.State == PlaybackState.Playing || _session.State == PlaybackState.Paused);`
      - `double positionSeconds = 0;` when `restorePaused`: if `_audioPlayer.HasMedia`, take `_isDraggingProgress ? ProgressValue : _audioPlayer.Position.TotalSeconds` (clamped `>= 0` and finite).
      - Populate `Volume`, `Balance`, `IsShuffle`, `IsRepeat`.
    - After `Dispose()`, persist `sessionSnapshot` via `Task.Run(() => _sessionState.SaveAsync(sessionSnapshot, sessionPath)).GetAwaiter().GetResult()`, catching exceptions and showing `_dialogService.ShowWarning(ex.Message)` (matching playlist and equalizer saves).
- **View layer (`MainWindow.xaml` / `MainWindow.xaml.cs`)**:
  - No new UI controls or layout changes are required. Existing XAML bindings automatically reflect restored `Volume`, `Balance`, `IsShuffle`, `IsRepeat`, `ProgressMaximum`, `ProgressValue`, `CurrentTimeText`, `StatusText`, `TrackInfoText`, `BitRateText`, `KhzText`, `IsPaused` (pause-blink storyboard), `HasLoadedMedia` (`SbProgress.IsEnabled`), and `SelectionSyncRequested` (`LbxTreks` selection + `ScrollIntoView`).
  - Ensure `Task_3.csproj` includes all new `.cs` files (`Models\SessionState.cs`, `Services\ISessionStateService.cs`, `Services\XmlSessionStateService.cs`) and `Task_3.Tests.csproj` includes any new test files.

## Testing Decisions

- **Good tests**: Verify observable external behavior through public interfaces—XML round-trip & corruption resilience, `PlaybackSession` state transitions, `MainViewModel` startup restoration and shutdown snapshots, `NAudioPlayerService` seek-before-play fidelity, and real WPF `MainWindow` binding/UI state in STA—rather than private internals.
- **Seams**:
  1. **Model seam (`SessionState`)**: Verify `CreateDefault()` values and `Normalize()` clamping/sanitization for out-of-range Volume/Balance, `NaN`/`Infinity`, negative position, `RestorePaused == false` forcing position `0`, and empty `TrackPath` resetting `TrackIndex = -1` and `RestorePaused = false`.
  2. **Storage seam (`XmlSessionStateService`)**: Verify atomic save/load round-trip (no lingering `.tmp` files), missing file returns `FileExists == false`, clamping of out-of-range XML values on load, and `InvalidDataException` on empty, malformed, wrong-root, and DTD/XXE XML files.
  3. **Domain session seam (`PlaybackSession`)**: Verify `RestoreTrack(track, paused: true)` sets `CurrentTrack`, `IsPlaying = true` on the track, `State == PlaybackState.Paused`, and `Play()` afterward returns `trackChanged: false, shouldPlay: true`; verify `RestoreTrack(track, paused: false)` sets `State == PlaybackState.Stopped`; verify unknown/null track returns `PlaybackTransition.None`.
  4. **ViewModel seam (`MainViewModel` with fakes in `TestServiceFakes`)**:
     - Restores Volume, Balance, IsShuffle, IsRepeat even when playlist file does not exist or is empty.
     - Restores active track in `Paused` state at saved fractional second WITHOUT calling `IAudioPlayerService.Play()`; verifies `IsPaused == true`, `IsPlaying == false`, `HasLoadedMedia == true`, `ProgressValue`, `CurrentTimeText`, `StatusText`, `TrackInfoText`, `SelectedTrack`, and `SelectionSyncRequested`.
     - Pressing `PlayCommand` after paused restore calls `Play()` without reloading and preserves the restored position; seeking before `PlayCommand` updates position cleanly.
     - Restores active track in `Stopped` state at `00:00` when saved with `RestorePaused == false` (`IsPaused == false`, no play call).
     - Duplicate tracks in playlist resolve by `TrackIndex` + `TrackPath`; shifted playlist falls back to first matching `TrackPath`; missing track leaves clean `Stopped` / `00:00` state while still restoring Volume/Balance/Shuffle/Repeat.
     - Position `< 0`, `NaN`, or `>= Duration` resets safely to `00:00`.
     - Works for both synchronous `MediaOpened` (NAudio-like) and deferred/asynchronous `MediaOpened` (WPF-like) audio service fakes.
     - Corrupted/throwing `ISessionStateService.LoadAsync` falls back silently to defaults without showing a warning dialog.
     - Early user changes to Volume, Balance, Shuffle, Repeat, or playlist/playback during async startup are never overwritten.
     - `Shutdown()` captures active track, position, `RestorePaused` (for `Playing`, `Paused`, and `Stopped`), Volume, Balance, Shuffle, and Repeat **before** `Dispose()` resets the engine, persists them atomically, and shows a warning if `SaveAsync` throws.
  5. **Audio service seam (`NAudioPlayerService`)**: Verify loading a bundled MP3 and setting `Position` before calling `Play()` preserves the target `Position` and does not start playback until `Play()` is invoked.
  6. **WPF UI seam (`MainWindow` in STA thread)**: Instantiate `MainWindow` with fake services and a saved session, run `InitializeAsync`, and verify `VolumeSlider.Value`, `BalanceSlider.Value`, `CheckBoxShaffl.IsChecked`, `CheckBoxRepit.IsChecked`, `SbProgress.IsEnabled`, `SbProgress.Value`, `ProgressPosition.Value`, `LbxTreks.SelectedItem`, and `IsPaused == true` with zero `Play()` calls.
- **Prior art**: Existing MSTest suites (`PlaybackSessionTests`, `ServicesTests`, `MainViewModelTests`, `EqualizerTests`) and `TestServiceFakes`.

## Out of Scope

- Auto-playing audio on startup (the player must always start silently).
- Persisting shuffle playback history stack (`_shuffleHistory`).
- Persisting main window size/position or equalizer expanded/collapsed UI state.
- Storing session metadata inside `playListSave.xml` or changing the user-facing Save/Load playlist XML schema.
- Periodic background autosave on a timer during playback (saving happens on application shutdown).
- Any changes to `HW2_Shvaiko_V2/Task_1` or `HW2_Shvaiko_V2/Task_2`.

## Further Notes

- `Task_3` targets `.NET Framework 4.8` with manual `<Compile Include="..." />` entries in `Task_3.csproj` and `Task_3.Tests.csproj` — all newly added files must be explicitly registered in both `.csproj` files.
- Because `MainViewModel.Shutdown()` calls `Dispose()` (which invokes `_session.Stop()` and `_audioPlayer.Dispose()`), capturing the `SessionState` snapshot prior to `Dispose()` is critical; otherwise the saved position and active playback state would always be lost.
