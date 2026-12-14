# Multi-Select and Bulk Deletion in Playlist

Status: ready-for-agent

## Problem Statement

Currently, the playlist in the MP3 player only supports selecting a single track at a time. Removing several unwanted tracks requires selecting and deleting them one by one, or clearing the entire playlist and rebuilding it from scratch. Additionally, there is no keyboard shortcut for deleting tracks or selecting all tracks from anywhere in the window, which slows down routine playlist management.

## Solution

Enable standard multi-selection in the playlist (range selection via `Shift+Click`, individual toggle selection via `Ctrl+Click`, and full selection via `Ctrl+A`) and support immediate bulk deletion of all selected tracks using both the bottom toolbar trash button and the `Delete` key. Both `Ctrl+A` and `Delete` work across the entire main window regardless of which control currently holds focus. When more than one track is selected, the playlist header and trash button tooltip show the selected count. After bulk deletion, playback transitions gracefully if the active track was removed, and selection moves to the nearest surviving track so the user can continue navigating or deleting effortlessly.

## User Stories

1. As a listener, I want to click a track in the playlist to select only that track, so that single-track selection continues to work as expected.
2. As a listener, I want to hold `Shift` and click another track in the playlist to select the contiguous range of tracks between the anchor track and the clicked track, so that I can quickly select an album or block of songs.
3. As a listener, I want to hold `Ctrl` and click individual tracks to add or remove them from the current selection without clearing other selected tracks, so that I can cherry-pick non-contiguous tracks.
4. As a listener, I want to press `Ctrl+A` from anywhere in the player window to select all tracks in the playlist, so that I do not have to click back into the playlist first.
5. As a listener, I want `Ctrl+A` on an empty playlist to do nothing safely, so that no errors occur when there are no tracks.
6. As a listener, I want to double-click a track without modifier keys to start playing it immediately, so that normal double-click playback remains unchanged.
7. As a listener, I want rapid `Ctrl+Click` or `Shift+Click` gestures not to accidentally trigger double-click playback, so that toggling selection quickly never interrupts what I am listening to.
8. As a listener, I want to see how many tracks are currently selected in the playlist GroupBox header when more than one track is selected (`Плейлист — выбрано: N`), so that I have clear visual feedback before taking action.
9. As a listener, I want the playlist GroupBox header to stay simply `Плейлист` when zero or one track is selected, so that the UI stays uncluttered during ordinary single-track use.
10. As a listener, I want the trash button tooltip to reflect the number of selected tracks when more than one track is selected (`Удалить выбранные треки (N) (ПКМ — очистить плейлист)`), so that it is obvious the button will delete all selected tracks.
11. As a listener, I want the trash button tooltip to remain `Удалить трек (ПКМ — очистить плейлист)` when zero or one track is selected, so that single-track ergonomics are unchanged.
12. As a listener, I want the trash button to be disabled when no tracks are selected and enabled whenever one or more tracks are selected, so that I cannot invoke an invalid delete action.
13. As a listener, I want clicking the trash button to immediately remove all currently selected tracks without a confirmation prompt, so that playlist editing is fast and consistent with existing single-track deletion and clear-playlist behavior.
14. As a listener, I want pressing the `Delete` key from anywhere in the main window to immediately remove all currently selected tracks, so that I can clean up the playlist via keyboard even if focus is on a toolbar button or slider.
15. As a listener, I want pressing `Delete` when nothing is selected (or when the playlist is empty) to do nothing safely, so that stray key presses never cause errors.
16. As a listener, I want right-clicking the trash button to still offer the "Очистить плейлист" context menu item, so that existing functionality is preserved.
17. As a listener, I want deleting tracks that do not include the currently playing track to leave playback completely uninterrupted, so that I can curate the playlist while listening.
18. As a listener, I want all deleted tracks to be purged from shuffle history, so that pressing Previous in shuffle mode never tries to revisit deleted tracks.
19. As a listener, I want deleting a batch of tracks that includes the currently playing track (when other tracks remain) to automatically switch to and keep playing the nearest surviving track at or after the deleted current track's original position (or the last surviving track if the tail was removed), so that playback behaves consistently with single-track deletion.
20. As a listener, I want deleting a batch of tracks that includes the currently paused or stopped track (when other tracks remain) to load the nearest surviving track in a stopped state without starting playback unexpectedly, so that silence is preserved.
21. As a listener, I want deleting all tracks in the playlist (for example via `Ctrl+A` followed by `Delete`) to stop and unload media playback and reset the track display, so that the player returns cleanly to its idle state.
22. As a listener, I want the track numbering (`DisplayNumber` / `Id`) of all remaining tracks to stay strictly sequential starting from 1 after bulk deletion, so that playlist numbering never has gaps.
23. As a listener, I want the nearest surviving track at the position of the first deleted track (or the last track if the tail was deleted) to become the sole selected track after deletion, so that I can immediately press `Delete` again or navigate with arrow keys.
24. As a listener, I want keyboard focus to stay on the newly selected playlist item after deleting via keyboard while the playlist was focused, so that repeated `Delete` and `Shift+Arrow` / `Arrow` navigation work seamlessly.
25. As a listener, I want selection to become empty after deleting the last remaining track(s), so that no stale selection state remains.
26. As a listener, I want clearing or loading a new playlist to clear any prior multi-selection state cleanly, so that counters and delete availability reset properly.

## Implementation Decisions

- **Workspace boundary**: All code and test changes are confined strictly to the `Task_3` project and its test project; `Task_1` and `Task_2` remain untouched.
- **Playlist batch removal (`PlayList`)**: Add a batch removal method (`RemoveTracks`) that accepts an `IEnumerable<TrackItem>`, resolves unique matching indices present in the playlist, removes them in descending index order so earlier indices stay valid, and reindexes `TrackItem.Id` once at the end. Return the count (or removed items / indices) needed by callers. Keep existing single-track `RemoveAt` working identically.
- **Playback session batch removal (`PlaybackSession`)**: Add a `RemoveTracks(IEnumerable<TrackItem>)` method returning a `PlaybackTransition`.
  - Deduplicate targets by reference and ignore tracks not in the playlist; return `PlaybackTransition.None` if nothing matches.
  - Purge all removed tracks from `_shuffleHistory`.
  - Determine whether `CurrentTrack` is in the removal set and record its original index before mutating `PlayList`.
  - Remove all target tracks via `PlayList.RemoveTracks`.
  - If `CurrentTrack` was not removed, return `PlaybackTransition.None`.
  - If `CurrentTrack` was removed and the playlist is now empty, clear `CurrentTrack`, set `State = PlaybackState.Stopped`, and return a `ClearSource = true` transition.
  - If `CurrentTrack` was removed and tracks remain, compute the surviving index by counting how many removed tracks had an original index strictly less than `CurrentTrack`'s original index: `survivingIndex = currentOriginalIndex - removedBeforeCurrent`, clamped to `PlayList.Tracks.Count - 1`. This selects the first surviving track at or after `CurrentTrack`'s former position (or the last surviving track if none remained after it). Preserve `wasPlaying` (`Playing` stays `Playing`, `Paused`/`Stopped` transitions to `Stopped`), matching single-track `RemoveTrack`.
  - Existing `RemoveTrack(TrackItem)` can delegate to or share behavior with `RemoveTracks` while preserving its exact contract.
- **ViewModel multi-selection state (`MainViewModel`)**:
  - Maintain a synchronized collection/list of currently selected tracks (`SelectedTracks` exposed as `IReadOnlyList<TrackItem>`), updated from the View via a dedicated method (e.g., `UpdateSelectedTracks(IEnumerable<TrackItem>)`) as well as direct `SelectedTrack` updates for backwards compatibility with existing commands and unit tests.
  - Expose `SelectedTrackCount`, `PlaylistHeaderText` (`"Плейлист"` when `<= 1`, `"Плейлист — выбрано: N"` when `> 1`), and `RemoveButtonToolTip` (`"Удалить трек (ПКМ — очистить плейлист)"` when `<= 1`, `"Удалить выбранные треки (N) (ПКМ — очистить плейлист)"` when `> 1`).
  - Keep `RemoveSelectedTrackCommand` (reusing the existing command property name to preserve backwards compatibility with existing callers/tests) enabled whenever `SelectedTrackCount > 0` (or `SelectedTrack != null`).
  - When `RemoveSelectedTrackCommand` executes:
    - Collect the distinct selected tracks currently present in `_playList` (falling back to `SelectedTrack` if `SelectedTracks` is empty but `SelectedTrack` is set).
    - Record the minimum original index among the tracks to be removed (`firstRemovedIndex`).
    - Mark `_hasUserModifiedPlaylist = true` and apply `_session.RemoveTracks(targets)`.
    - After removal, if `_playList.Tracks.Count > 0`, compute `nextSelectionIndex = Math.Min(firstRemovedIndex, _playList.Tracks.Count - 1)` and set selection to that single surviving track (`_playList.Tracks[nextSelectionIndex]`). If the playlist is empty, clear selection (`SelectedTrack = null`, empty `SelectedTracks`).
    - Raise a selection-sync notification/event (or let the View observe `SelectedTracks` changes) so the `ListBox` updates its visual `SelectedItems` cleanly without re-entrant feedback loops.
  - Provide a `SelectAllCommand` (enabled when `TotalTracks > 0`) that selects all tracks in `_playList.Tracks` and triggers View sync, so `Ctrl+A` can work cleanly through the ViewModel as well as direct `ListBox` sync.
  - Ensure `ClearPlaylist`, `LoadTracks` (`ApplyTransition` with `ClearSource`), and collection changes prune any removed tracks from `SelectedTracks` and update `SelectedTrackCount`, `PlaylistHeaderText`, and `RemoveButtonToolTip`.
- **View layer (`MainWindow`)**:
  - Set `SelectionMode="Extended"` on `LbxTreks`.
  - Bind the `GroupBox.Header` to `PlaylistHeaderText` and the trash `Button.ToolTip` to `RemoveButtonToolTip`.
  - Subscribe to `LbxTreks.SelectionChanged` to push `LbxTreks.SelectedItems` into `_viewModel.UpdateSelectedTracks(...)` (guarded by an `_isSyncingSelection` flag to prevent re-entrancy when syncing ViewModel -> ListBox).
  - Subscribe to the ViewModel's selection-change sync mechanism to mirror programmatic selection updates (e.g., after deletion, `SelectAll`, `Clear`, `PlaySelected`) back onto `LbxTreks.SelectedItems`, and if `LbxTreks` had keyboard focus before deletion, focus the newly selected `ListBoxItem` container and scroll it into view.
  - Add Window-level `KeyBinding`s (or `PreviewKeyDown` handling) for `Ctrl+A` (`SelectAllCommand`) and `Delete` (`RemoveSelectedTrackCommand`) so both shortcuts work anywhere in the window.
  - In `LbxTreksItem_MouseDoubleClick`, ignore double-clicks when `Keyboard.Modifiers` includes `Control` or `Shift`, so fast modifier-clicks do not accidentally start playback.

## Testing Decisions

- **Good tests**: Verify observable external behavior through public APIs and UI interactions (remaining tracks, sequential `Id`/`DisplayNumber`, `CurrentTrack`, `PlaybackState`, `PlaybackTransition`, `IAudioPlayerService` calls, `SelectedTracks`/`SelectedTrack`, `PlaylistHeaderText`, `RemoveButtonToolTip`, `CanExecute`, and real WPF `ListBox` selection/key events) rather than asserting on private fields.
- **Seams**:
  1. **Domain seam (`PlayList` and `PlaybackSession`)**: Directly test batch removal of contiguous/non-contiguous subsets, duplicate/null/absent items, single reindex invariant, shuffle history cleanup, removal of non-current tracks, removal of playing/paused/stopped `CurrentTrack` (middle, head, tail, and full playlist).
  2. **ViewModel seam (`MainViewModel`)**: Test multi-selection state updates, header/tooltip formatting for 0/1/N selected tracks, `SelectAllCommand`, `RemoveSelectedTrackCommand` `CanExecute` and execution, post-deletion selection of the nearest surviving track (first deleted index or tail clamp), empty-playlist cleanup, and playback continuation via fake services.
  3. **WPF UI seam (`MainWindow` in STA thread)**: Following the prior art of `MainWindow_ProgressSliderTrackClick_SeeksImmediatelyOnMouseDown`, instantiate a real `MainWindow` with fake services and test `SelectionMode == Extended`, multi-item selection syncing to ViewModel, `GroupBox.Header` and trash button `ToolTip` updates, Window-level `Ctrl+A` and `Delete` key handling even when focus is on a toolbar button, post-deletion visual selection in `LbxTreks`, and ignoring `Ctrl`/`Shift` double-click.
- **Prior art**: Existing MSTest suites (`PlayListTests`, `PlaybackSessionTests`, `MainViewModelTests`) using `TestData` and `TestServiceFakes`.

## Out of Scope

- Confirmation dialogs before deleting tracks or clearing the playlist.
- Deleting underlying audio files from disk (removal only affects the in-memory playlist).
- Undo/Redo for deleted tracks.
- Drag-and-drop reordering of multiple selected tracks inside the playlist.
- Context menu actions directly on playlist items (e.g., right-click track -> Delete).
- Changes to `Task_1` or `Task_2`.

## Further Notes

- Existing `MainViewModelTests` set `_viewModel.SelectedTrack = t1` directly and execute `RemoveSelectedTrackCommand`; keeping `SelectedTrack` setter synchronized with `SelectedTracks` guarantees full backwards compatibility with existing tests and single-item callers.
