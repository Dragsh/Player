# Track Tag Editor (ID3 / FLAC / M4A / WAV)

Status: ready-for-agent

## Problem Statement

Simple Winamp (`Task_3`) already reads track metadata (`Title`, `Artist`, `Album`, `Year`, `Genre`) and embedded cover art across `.mp3`, `.wav`, `.flac`, and `.m4a` files, displays extended tags in the header and `TrackDetailsPopup`, and supports searching and sorting by those fields. However, listeners cannot fix missing, misspelled, or messy tags inside the player — they must leave the app, open an external tagger, and reload the playlist. Furthermore, editing tags of a currently playing or paused track on Windows fails with a file-sharing lock error unless the player releases and restores the audio stream seamlessly.

## Solution

Add a built-in themed modal **Track Tag Editor** (`TagEditorWindow` + `TagEditorViewModel`) backed by `ITrackMetadataService.SaveTrackTagsAsync` (`TagLib#`) and `IDialogService.EditTrackTags`. Listeners can edit `Title`, `Artist`, `Album`, `Year`, and `Genre` for any selected playlist track (via playlist context menu, `PlaylistActionsMenu`, or `F2`) or for the currently active track (via a button inside `TrackDetailsPopup`). Saving writes tags atomically through `TagLib#` (preserving embedded album cover art and untouched metadata), validates `Year` (`empty` or `1..9999`), seamlessly releases and reloads the `IAudioPlayerService` file handle at the exact playback position/state if the edited file is currently loaded, updates every matching `TrackItem` in the playlist in real time via `INotifyPropertyChanged`, refreshes active search filtering, marquee, subtitle, popup details, and tray tooltip immediately, and surfaces clear Russian error messages + diagnostic log entries on read-only/missing/corrupted files.

## User Stories

1. As a listener, I want to open a Tag Editor dialog for the selected track from the playlist right-click context menu, from the playlist actions menu (`↕`), or by pressing `F2`, so that I can quickly fix track metadata without leaving the player.
2. As a listener, I want a `Редактировать теги...` button inside the `TrackDetailsPopup` card, so that I can edit the currently playing or paused track directly from its details popup.
3. As a listener, I want to edit `Название` (`Title`), `Исполнитель` (`Artist`), `Альбом` (`Album`), `Год` (`Year`), and `Жанр` (`Genre`) while seeing the track's file path and format summary (`MP3 • 320 kbps • 44,1 kHz • 03:30`) for context.
4. As a listener, I want inline validation on the `Год` field (allowing either empty or a valid numeric year `1–9999`), disabling Save with a clear Russian hint if I type invalid text, so that invalid metadata is never written to disk.
5. As a listener, I want the Tag Editor dialog to automatically match the active Light or Dark Winamp theme and support `Enter` to save and `Esc` to cancel, so that editing feels native and fast.
6. As a listener, when I save edited tags, I want `TagLib#` to persist them directly to the audio file (`.mp3`, `.flac`, `.m4a`, `.wav`) while preserving embedded album art and audio properties untouched.
7. As a listener, when I edit tags of a track that is currently playing or paused, I want the player to release the file lock cleanly, save the tags, and automatically reload the track at its previous playback position and state (playing or paused) without triggering a duplicate "Now Playing" tray notification.
8. As a listener, after saving tags, I want the playlist item (`DisplayHeader`, `ToolTipText`), active search filter results, header marquee, subtitle, `TrackDetailsPopup`, and system tray tooltip to update immediately without restarting or reloading the playlist.
9. As a listener, if the same audio file appears more than once in the playlist, I want all matching entries to reflect the saved tags consistently.
10. As a listener, if saving fails (file missing, read-only, locked externally, or corrupted), I want the playlist metadata to remain unchanged, the audio stream to be safely restored if it was temporarily released, a clear Russian warning shown, and the error recorded to `IErrorLogService`.

## Implementation Decisions

- **Workspace boundary**: All production code, resources, tests, and version metadata live strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`. `Task_1` and `Task_2` remain untouched.
- **Editable metadata carrier & live `TrackItem` notifications**:
  - Introduce `Models/TrackTagEditData.cs` (immutable DTO carrying `FilePath`, `Title`, `Artist`, `Album`, `Year`, `Genre`, `FormatSummary`, plus `ValidateYear(string, out uint)` and `Normalize()` helpers).
  - Upgrade `TrackItem`'s `Title`, `Artist`, `Album`, `Year`, and `Genre` properties to raise `INotifyPropertyChanged` (cascading to `DisplayTitle`, `DisplayHeader`, and `ToolTipText`), and add `ApplyEditedTags(TrackTagEditData)` so WPF list items refresh immediately on save while keeping `XmlSerializer` compatibility 100% intact.
- **TagLib# persistence (`ITrackMetadataService` & `TagLibTrackMetadataService`)**:
  - Extend `ITrackMetadataService` with `Task<TrackTagEditData> SaveTrackTagsAsync(string filePath, TrackTagEditData tags, CancellationToken cancellationToken = default)`.
  - Implement in `TagLibTrackMetadataService` on a background thread (`Task.Run`):
    - Validate `filePath` exists, format is supported, file is not read-only, and `Year` is empty or `1..9999`.
    - Open via `TagLib.File.Create(filePath)`, update `tag.Title`, both `tag.Performers` and `tag.AlbumArtists` (matching `ReadTracks` precedence so reloaded artist always equals saved artist), `tag.Album`, `tag.Year`, and `tag.Genres`, and call `tagFile.Save()` without touching `tag.Pictures`.
    - Return normalized `TrackTagEditData` (preserving filename fallback for empty `Title` on `TrackItem` while writing `null` to disk when cleared).
- **Dialog abstraction & themed WPF Tag Editor**:
  - Extend `IDialogService` with `TrackTagEditData EditTrackTags(TrackTagEditData initialData)` (returns edited data on Save, or `null` on Cancel).
  - Add `ViewModels/TagEditorViewModel.cs` managing editable fields, `HasValidationError`, `ValidationMessage`, `CanSave`, `SaveCommand`, `CancelCommand`, and `BuildResult()`.
  - Add `Views/TagEditorWindow.xaml` + `.xaml.cs` styled exclusively with `{DynamicResource ...}` theme brushes and `EqualizerButtonStyle` so Light and Dark Winamp themes apply seamlessly.
  - Implement `WpfDialogService.EditTrackTags` creating `TagEditorWindow` centered on `Application.Current?.MainWindow`.
- **ViewModel orchestration & active-file lock handling (`MainViewModel`)**:
  - Add `EditSelectedTrackTagsCommand` (`AsyncRelayCommand`, enabled when `SelectedTrackCount == 1`) and `EditCurrentTrackTagsCommand` (`AsyncRelayCommand`, enabled when `HasCurrentTrack`).
  - Before opening the editor dialog, load the freshest file details if needed (falling back to current `TrackItem` fields) and pass `TrackTagEditData` to `_dialogService.EditTrackTags(...)`.
  - If the user confirms and edited data targets the currently loaded audio file (`_audioPlayer.HasMedia` and canonical path match):
    - Snapshot `wasPlaying`, `savedPosition`, and active `TrackItem`; call `_audioPlayer.Unload()` to release the OS file handle before `SaveTrackTagsAsync`.
    - In `finally`, reload `_audioPlayer.Load(activeTrack.Path)`, restore `savedPosition` (sync or deferred via `_pendingRestorePositionSeconds`), and resume `_audioPlayer.Play()` if `wasPlaying` — without emitting a duplicate tray track notification.
  - On successful save, apply updated tags to every `TrackItem` in `_playList.Tracks` matching the canonical path, rebuild `FilteredTracks` if filtering, refresh `UpdateTrackDisplay` + `UpdateTrayIconState` if the active track was edited, mark `_hasUserModifiedPlaylist = true`, and show/log errors cleanly on failure.
- **UI integration (`Views/MainWindow.xaml` & `.xaml.cs`)**:
  - Add a `ContextMenu` (`PlaylistItemContextMenu`) to `LbxTreks` with `Воспроизвести`, `Редактировать теги... (F2)`, and `Удалить из плейлиста`.
  - Add `Редактировать теги выбранного трека...` to `PlaylistActionsMenu`.
  - Add a compact `BtnEditCurrentTrackTags` button inside `TrackDetailsPopup` (closes popup and runs `EditCurrentTrackTagsCommand`).
  - Handle `Key.F2` in `Window_PreviewKeyDown` (when not in text input or menu) to execute `EditSelectedTrackTagsCommand`.
- **Versioning**:
  - Synchronously update `Properties/AssemblyInfo.cs` to `0.9.0-beta.1` (`AssemblyVersion("0.9.0.0")`, `AssemblyFileVersion("0.9.0.1")`, `AssemblyInformationalVersion("0.9.0-beta.1")`).

## Testing Decisions

- **Seams**:
  1. **TagLib# real file round-trip seam (`TagLibTrackMetadataService`)**: Copy a real `.mp3` fixture (and generate a real `.wav`) into a temp directory, save updated `Title`, `Artist`, `Album`, `Year`, `Genre` via `SaveTrackTagsAsync`, reload via `LoadFromFilesAsync` and `LoadTrackDetailsAsync`, assert all 5 fields persist accurately, verify clearing optional fields (`Year`, `Genre`, `Album`) works, and verify missing / read-only / invalid-year inputs throw descriptive errors.
  2. **Model & Editor VM seam (`TrackItem` + `TagEditorViewModel`)**: Verify `TrackItem.ApplyEditedTags` raises `PropertyChanged` for `Title`, `Artist`, `Album`, `Year`, `Genre`, `DisplayTitle`, `DisplayHeader`, and `ToolTipText`; verify `TagEditorViewModel` validates `Year`, disables `SaveCommand` on invalid input, trims values, and produces normalized `TrackTagEditData`.
  3. **ViewModel orchestration & active-file unlock seam (`MainViewModel` + fakes)**: Verify `EditSelectedTrackTagsCommand` updates matching duplicate tracks, refreshes active search filter, updates marquee/subtitle/tray tooltip, handles cancel as no-op, handles save failure without mutating `TrackItem` while logging + warning, and unloads/saves/reloads at saved position + resumes playback without duplicate tray notification when editing the currently playing track.
  4. **Real NAudio + TagLib# integration seam**: Load a real temp `.mp3` into `NAudioPlayerService`, verify `MainViewModel.EditCurrentTrackTagsCommand` releases the `AudioFileReader` lock, writes tags to disk via real `TagLibTrackMetadataService`, and reloads playback cleanly!
  5. **WPF STA UI seam (`TagEditorWindow` + `MainWindow`)**: Verify `TagEditorWindow` binds all 5 text boxes, reacts to validation, applies Dark/Light theme brushes, and `MainWindow` wires `LbxTreks` context menu, `PlaylistActionsMenu`, `BtnEditCurrentTrackTags`, and `F2` shortcut cleanly.

## Out of Scope

- Replacing or deleting embedded album cover art images from inside the tag editor.
- Batch multi-track tag editing (editing tags across multiple selected tracks simultaneously).
- Additional extended ID3 frames (composer, disc number, lyrics, BPM, comments).
- Changes to `Task_1` or `Task_2`.
