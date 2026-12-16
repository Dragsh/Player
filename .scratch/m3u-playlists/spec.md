# M3U / M3U8 Playlist Import, Export & Drag&Drop Support

Status: ready-for-agent

## Problem Statement

Currently `Task_3` only supports saving and loading playlists in its proprietary XML (`ArrayOfTrackItem`) format. Users cannot import or export standard `.m3u` / `.m3u8` playlists (used by Winamp, VLC, foobar2000, AIMP) or drag-and-drop playlist files onto the player window.

## Solution

Implement strictly inside `HW2_Shvaiko_V2/Task_3`:

1. **Duration parsing helper (`Models/DurationFormatter.cs`)**:
   - Add `TryParse(string text, out TimeSpan duration)` supporting both `mm:ss` and `hh:mm:ss` (including hours >= 24) so M3U `#EXTINF` seconds can be emitted cleanly from `TrackItem.Duration`.

2. **M3U / M3U8 codec (`Services/M3uPlaylistCodec.cs`)**:
   - `Serialize(IEnumerable<TrackItem> tracks, string playlistDirectory, bool emitUtf8Bom)`:
     - Writes `#EXTM3U`, `#EXTINF:<seconds>,<DisplayTitle>` (sanitizing newlines), and portable relative path when the track resides inside `playlistDirectory` (preserving absolute paths outside or across drives without `Uri` escaping bugs on `#`/`%`/Unicode).
     - Uses UTF-8 without BOM for `.m3u8` and UTF-8 with BOM for `.m3u`.
   - `Parse(byte[] buffer, string playlistFullPath, bool isUtf8Format)`:
     - Detects UTF-8/UTF-16 BOM; for `.m3u` without BOM, attempts strict UTF-8 first and falls back to system ANSI (`Encoding.Default`) for legacy Winamp playlists.
     - Parses `#EXTINF:<seconds>,<artist> - <title>` (and title-only `#EXTINF`), ignores other `#` directives, decodes `file://` URIs, and resolves relative paths against `Path.GetDirectoryName(playlistFullPath)`.

3. **Storage & Dialog integration (`IPlaylistStorageService`, `XmlPlaylistStorageService`, `WpfDialogService`, `Resources`)**:
   - Add `bool IsSupportedPlaylistFile(string filePath)` to `IPlaylistStorageService` (with `XmlPlaylistStorageService.SupportedExtensions` = `.xml`, `.m3u`, `.m3u8` as the single source of truth).
   - Route `XmlPlaylistStorageService.SaveAsync` and `LoadAsync` by extension (`.m3u` / `.m3u8` -> `M3uPlaylistCodec`, otherwise existing XML with DTD/XXE protection), preserving atomic `.tmp` + `File.Replace` writes and missing-file filtering (`MissingTrackPaths`).
   - Update `Resources.resx` / `Resources.Designer.cs` and `WpfDialogService` so Open and Save playlist dialogs offer `.xml`, `.m3u8`, and `.m3u`.

4. **Playlist Drag&Drop (`MainViewModel`)**:
   - Extend `CanAcceptDroppedPaths` to accept supported playlist files (`.xml`, `.m3u`, `.m3u8`) without disk I/O.
   - Extend `AddFilesAsync` to detect dropped playlist files, load them via `IPlaylistStorageService.LoadAsync`, append valid tracks, report missing tracks via `NotifyMissingTracksIfAny`, and log/warn on corrupted playlist files while still processing any co-dropped audio files/folders.

## Testing Decisions

Add dedicated unit and integration tests in `M3uPlaylistTests.cs`:
1. `DurationFormatter.TryParse` for `mm:ss`, `hh:mm:ss`, `26:05:07`, and invalid inputs.
2. `XmlPlaylistStorageService` `.m3u8` and `.m3u` save/load round-trip: `#EXTM3U`/`#EXTINF`, relative paths inside playlist directory vs absolute paths outside, missing-file filtering, `file://` URI resolution, special characters (`#`, `%`, Cyrillic), and legacy ANSI `.m3u` fallback.
3. `MainViewModel`: `LoadPlaylistCommand` / `SavePlaylistCommand` with `.m3u8`, `CanAcceptDroppedPaths` for `.xml`/`.m3u`/`.m3u8`, `AddFilesAsync` appending tracks from dropped `.m3u8` (including mixed drop with audio files, missing tracks warning, and corrupted playlist error logging).
4. `Resources` / filter verification for `.xml`, `.m3u`, `.m3u8`.
