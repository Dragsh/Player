# Playlist UX Improvements & Window Geometry Persistence

Status: ready-for-agent

## Problem Statement

With core playback, multi-band equalizer, multi-select deletion, session restore, and keyboard shortcuts in place, `Task_3` still lacks essential everyday playlist and window ergonomics:
1. Finding a specific track in a large playlist requires manual scrolling because there is no search/filter bar.
2. Users cannot reorder tracks in the playlist (neither via Move Up/Down controls nor via Drag&Drop inside the list).
3. Switching tracks via `Next`, `Previous`, or automatic `MediaEnded` advances playback without scrolling the playlist `ListBox` to reveal the newly active track.
4. Resizing or repositioning the player window is forgotten on restart; the window always reopens at its hardcoded `400×450` size at the OS default position.

## Solution

Implement Priority 1 (UX) from `.scratch/task3-progress.md` strictly inside `HW2_Shvaiko_V2/Task_3`:
1. **Playlist Search / Filter**: Add a compact search bar inside `PlaylistGroupBox` above `LbxTreks` (`SearchQuery`, `FilteredTracks`, `IsFiltering`, `ClearSearchCommand`, `Ctrl+F` focus, `Esc` clear) matching artist, title, album, or filename case-insensitively without altering the underlying `PlayList` or interrupting playback.
2. **Track Reordering**: Add `MoveTracksUp`, `MoveTracksDown`, `CanMoveTracksUp`, `CanMoveTracksDown`, and `MoveTracksToIndex` on `PlayList`; expose `MoveSelectedTracksUpCommand`, `MoveSelectedTracksDownCommand`, and `MoveTracksToIndex` on `MainViewModel`; provide compact `▲`/`▼` toolbar buttons, `Alt+Up`/`Alt+Down` shortcuts, and internal Drag&Drop reordering inside `LbxTreks` (coexisting cleanly with external `FileDrop`). Reordering is disabled while filtering is active to avoid ambiguous index mutations.
3. **Auto-Scroll to Active Track**: Raise `MainViewModel.ScrollToTrackRequested` whenever playback transitions to a new active track (`Next`, `Previous`, `MediaEnded`, `Play` from stopped/null, `SelectAndPlay`, `RestoreTrack`, or removal fallback), and call `LbxTreks.ScrollIntoView(track)` in `MainWindow` without overwriting the user's current selection.
4. **Window Geometry Persistence**: Extend `SessionState` (`sessionState.xml`) with optional `WindowBounds` (`Left`, `Top`, `Width`, `Height`) and pure screen-visibility validation (`WindowBounds.ConstrainToScreen`). Capture `RestoreBounds` (when maximized/minimized) or live bounds (when normal) on `Window_Closing` before `Shutdown()`, and restore validated visible bounds on startup when `SessionState` loads.

## User Stories

1. As a listener, I want to type in a compact search box above the playlist to filter tracks in real time by title, artist, album, or file name, so that I can find any song immediately.
2. As a listener, I want a one-click clear button (`×`) and `Esc` shortcut in the search box, plus `Ctrl+F` to jump straight to search, so that filtering feels fast and keyboard-friendly.
3. As a listener, while filtering the playlist, I want the playlist header to show how many tracks matched (e.g., `Плейлист (найдено: 3 из 25)`), `Ctrl+A` to select only visible filtered tracks, and `Delete` inside the search box to edit text rather than deleting tracks.
4. As a listener, I want to move one or multiple selected tracks up or down using compact `▲`/`▼` buttons or `Alt+↑`/`Alt+↓` shortcuts, with track numbers (`1.`, `2.`, ...) updating immediately and playback continuing uninterrupted.
5. As a listener, I want to drag and drop tracks within the playlist `ListBox` to reorder them directly, while dragging external `.mp3` files or folders from Explorer continues to add tracks as before.
6. As a listener, when tracks switch via `Next`, `Previous`, or `MediaEnded` (including Shuffle/Repeat), I want the playlist to scroll automatically to the newly playing track without disrupting my selection.
7. As a listener, I want the player window's size and position to be saved automatically when I close the app and restored on the next launch.
8. As a listener, if I disconnect an external monitor or a saved window coordinate would place the window off-screen, I want the restored window clamped/repositioned safely onto the visible screen area.

## Implementation Decisions

- **Workspace boundary**: Strictly within `HW2_Shvaiko_V2/Task_3` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests`. `Task_1` and `Task_2` remain untouched.
- **Playlist search (`MainViewModel` + `MainWindow`)**:
  - Maintain `ObservableCollection<TrackItem> _filteredTracks` exposed as `ReadOnlyObservableCollection<TrackItem> FilteredTracks` so filtering has no WPF `Dispatcher` thread-affinity issues and works identically in unit tests and WPF `ListBox`.
  - Preserve `public ReadOnlyObservableCollection<TrackItem> Tracks => _playList.Tracks` for full backward compatibility with persistence, playback, and existing tests.
  - Match `SearchQuery.Trim()` case-insensitively (`StringComparison.OrdinalIgnoreCase`) against `TrackItem.DisplayTitle`, `Title`, `Artist`, `Album`, and `Path` filename.
  - Prune hidden tracks from `_selectedTracks` when filter narrows, and scope `SelectAllCommand` to `FilteredTracks` so hidden tracks are never accidentally deleted.
  - Bind `LbxTreks.ItemsSource` to `{Binding FilteredTracks}`.
- **Track reordering (`PlayList` + `MainViewModel` + `MainWindow`)**:
  - Implement `CanMoveTracksUp`, `CanMoveTracksDown`, `MoveTracksUp`, `MoveTracksDown`, and `MoveTracksToIndex` on `PlayList`, preserving relative order for multi-selection and reindexing `Id` (`0..Count-1`) once per operation.
  - Expose `MoveSelectedTracksUpCommand`, `MoveSelectedTracksDownCommand`, and `MoveTracksToIndex(IEnumerable<TrackItem>, int)` on `MainViewModel`; disable reordering while `IsFiltering == true`; preserve selection on moved tracks and set `_hasUserModifiedPlaylist = true`.
  - Support internal Drag&Drop in `MainWindow` using a private format string (`"Task_3.InternalTrackDrag"`) initiated only after exceeding `SystemParameters.MinimumHorizontalDragDistance` / `MinimumVerticalDragDistance`, leaving `DataFormats.FileDrop` untouched.
- **Auto-scroll (`MainViewModel` + `MainWindow`)**:
  - Add `event EventHandler<TrackItem> ScrollToTrackRequested` on `MainViewModel`, fired in `ApplyTransition` whenever `transition.TrackChanged && transition.Track != null && _audioPlayer.HasMedia`.
  - Subscribe in `MainWindow` (unsubscribing in `Window_Closing`) and call `LbxTreks.ScrollIntoView(track)` if `LbxTreks.Items.Contains(track)`.
- **Window geometry (`Models/WindowBounds.cs`, `Models/SessionState.cs`, `MainViewModel`, `MainWindow`)**:
  - Create `[Serializable] public sealed class WindowBounds` (`Left`, `Top`, `Width`, `Height`) with `Normalize()` and pure `ConstrainToScreen(WindowBounds saved, Rect virtualScreen, Rect primaryWorkArea, double minWidth, double minHeight)`.
  - Add optional `public WindowBounds WindowBounds { get; set; }` to `SessionState` (serializes cleanly in `sessionState.xml`; older files without `<WindowBounds>` deserialize safely with `WindowBounds == null`).
  - Add `WindowBounds CurrentWindowBounds`, `UpdateWindowBounds(WindowBounds bounds)` and `event EventHandler<WindowBounds> WindowBoundsRestored` on `MainViewModel`.
  - In `MainWindow`: on `WindowBoundsRestored`, compute constrained bounds against `SystemParameters.VirtualScreen*` / `SystemParameters.WorkArea` and apply `Width`, `Height`, `Left`, `Top` (only when `WindowState == WindowState.Normal`); on `Window_Closing`, capture `WindowState == WindowState.Normal ? (Left, Top, Width, Height) : RestoreBounds` and pass to `_viewModel.UpdateWindowBounds(...)` before `_viewModel.Shutdown()`.

## Testing Decisions

- **Unit seams**:
  1. `PlayList`: single and multi-select `MoveTracksUp`, `MoveTracksDown`, `MoveTracksToIndex`, boundary no-ops, `Id`/`DisplayNumber` reindexing.
  2. `WindowBounds`: valid bounds preserved, oversized bounds clamped, off-screen/disconnected-monitor bounds repositioned into `primaryWorkArea`, invalid/NaN/zero bounds rejected (`null`), XML round-trip in `XmlSessionStateService` (including backward compatibility when `<WindowBounds>` is absent).
  3. `MainViewModel`: search filtering (`SearchQuery`, `FilteredTracks`, `IsFiltering`, `PlaylistHeaderText`, `ClearSearchCommand`, `SelectAll` scoped to filtered tracks), reorder commands & disabled state while filtering, `CurrentTrack` playback uninterrupted during reorder, `ScrollToTrackRequested` fired on `Next`/`Previous`/`MediaEnded`, and `WindowBounds` restored & persisted on `Shutdown()`.
  4. **WPF STA UI seam (`MainWindow`)**: verify search `TextBox` filtering & `Ctrl+F`/`Esc`/`Delete` text safety, Move Up/Down buttons, internal track Drag&Drop helper/drop behavior, `ScrollToTrackRequested` handler, and window bounds restore/save in `Window_Loaded` / `Window_Closing`.
