# Playlist Sorting & Duplicate Removal

Status: ready-for-agent

## Problem Statement

As playlists grow through folder imports, drag-and-drop batches, and merged M3U/XML playlists, two common playlist hygiene problems arise:
1. Tracks accumulate in arbitrary addition order with no way to sort by title, artist, album, duration, or file path, or to reverse the order.
2. Dropping overlapping folders or playlists creates duplicate entries pointing to the same audio file on disk, forcing manual selection and deletion.

## Solution

Add deterministic playlist sorting, list reversal, and canonical-path duplicate removal strictly inside `HW2_Shvaiko_V2/Task_3`:
1. **Playlist Sorting & Reversal (`PlayList`)**:
   - Define `PlaylistSortField { Title, Artist, Album, Duration, Path }` and implement stable `PlayList.Sort(PlaylistSortField field, bool descending = false)` and `PlayList.Reverse()`.
   - Reindex `TrackItem.Id` / `DisplayNumber` once per operation, preserve `PlaybackSession.CurrentTrack` uninterrupted (no audio reload), and keep `FilteredTracks` and `SelectedTracks` synchronized.
2. **Duplicate Removal (`PlayList` + `PlaybackSession` + `MainViewModel`)**:
   - Identify duplicates by normalized canonical file path (`Path.GetFullPath(...).TrimEnd('\\', '/')`, case-insensitive `OrdinalIgnoreCase`), always retaining the first occurrence and ignoring tracks with empty paths.
   - Implement `PlaybackSession.RemoveDuplicates()`: if the currently active track is itself a duplicate, seamlessly transfer `CurrentTrack` (and `IsPlaying` / `_shuffleHistory` references) to the retained first occurrence without interrupting audio playback or reloading media; remove duplicate entries from `PlayList` and return the count of removed duplicates.
   - Show localized confirmation feedback via `IDialogService.ShowInfo` reporting how many duplicates were removed (or that no duplicates were found).
3. **Compact Playlist Actions Menu (`Views/MainWindow.xaml` + `Properties/Resources.resx`)**:
   - Add a compact `BtnPlaylistActions` button on `PlaylistToolbar` next to `▲` / `▼` opening `PlaylistActionsMenu` with commands for all 5 sort criteria, `Обратный порядок`, and `Удалить дубликаты`.
4. **SemVer Bump (`AGENTS.md` Versioning Policy)**:
   - Bump `HW2_Shvaiko_V2/Task_3/Properties/AssemblyInfo.cs` synchronously from `0.4.0-beta.1` to `0.5.0-beta.1` (`0.5.0.0` / `0.5.0.1` / `0.5.0-beta.1`).

## Testing Decisions

- **Unit seams**:
  1. `PlayList`: sorting by Title, Artist, Album, Duration (including `hh:mm:ss` > 1h via `DurationFormatter.TryParse`), Path, descending & `Reverse()`, no-op return `false` when already sorted or `< 2` tracks, `Id`/`DisplayNumber` reindexing.
  2. `PlaybackSession.RemoveDuplicates`: canonical path matching (case differences, `..` segments, trailing slashes), retaining first occurrence, seamless `CurrentTrack` transfer when the active track is a duplicate (zero audio reload, `IsPlaying` transferred, `_shuffleHistory` updated), empty-path safety, and zero-duplicate no-op.
  3. `MainViewModel`: all 7 commands (`SortByTitle/Artist/Album/Duration/Path`, `ReversePlaylist`, `RemoveDuplicates`), `CanExecute` disabled when `TotalTracks <= 1`, playback uninterrupted during sort/reverse/dedup, selection remapped/preserved cleanly, filtered view refreshed, and localized `ShowInfo` confirmation messages.
  4. **WPF STA UI seam (`MainWindow`)**: verify `BtnPlaylistActions` and `PlaylistActionsMenu` menu items bind to all sort/reverse/dedup commands and update `LbxTreks` cleanly.
