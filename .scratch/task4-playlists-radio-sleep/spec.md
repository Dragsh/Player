# Task_4 Stage 3: Playlist Tabs, Queue Next, Drag-Reorder Visuals & Format Sorting, Internet Radio (ICY), and Long-Track Auto-Bookmarks

Status: ready-for-agent
Target Version: `0.20.0-beta.1` (`0.20.0.0` / `0.20.0.1` / `0.20.0-beta.1`)

---

## Problem Statement

Users listening to diverse collections (albums, workout mixes, long podcasts/audiobooks/DJ sets, and live online radio stations) currently have to manage everything inside a single flat playlist. Switching between collections requires manually clearing and reloading playlists; queueing a track to play next forces reordering the playlist; dragging tracks gives no visual feedback of the exact insertion slot; sorting lacks format/bitrate and ascending/descending toggling; live Icecast/Shoutcast internet radio streams cannot be added or decoded with live ICY track titles; and long recordings (> 15 minutes) lose their listening position when the user switches to another track and returns later.

## Solution

Extend Simple Winamp (`Task_4`, strictly within `HW2_Shvaiko_V2/Task_4/` and `HW2_Shvaiko_V2/Task_4.Tests/`) with five cohesive playback and playlist management capabilities:
1. **Multi-tab Playlists**: Independent persistent playlist tabs above the search bar (create, rename, duplicate, close with a minimum of one tab), with playback anchored to the playing tab until the user explicitly starts a track on another tab.
2. **Queue Next («Играть следующим»)**: A session-scoped global FIFO up-next queue without duplicates, accessible from the track context menu, displaying an ordered `#N` badge on queued tracks without mutating playlist order, and returning cleanly to the original playing tab once the queue drains.
3. **Drag & Drop Insertion Visual Indicator & Format/Bitrate Sorting**: A crisp horizontal insertion-line adorner and edge auto-scroll during internal track drag-and-drop, plus a new Format/Bitrate sort criterion and repeat-click ascending/descending toggling (`↑`/`↓`) with active menu indicators.
4. **Internet Radio (Icecast / Shoutcast + ICY Metadata)**: Direct URL entry and `.m3u`/`.m3u8`/`.pls` stream loading with live HTTP streaming (`MP3`, `AAC/ADTS`, `Ogg Vorbis`), ICY `StreamTitle` and station header (`icy-name`, `icy-genre`, `icy-br`) parsing, automatic reconnect (up to 3 attempts), `LIVE` indicator, elapsed listening timer, and live metadata propagation to the marquee, Now Playing card, system tray, and Windows SMTC.
5. **Sleep Timer Compatibility & Long-Track Auto-Bookmarks (> 15 min)**: Preserve the full existing Sleep Timer (countdown, after-current-track, Pause/Stop/Exit, smooth pre-fade) across tabs, queue, and live radio, and add automatic persistent position bookmarks for local files longer than 15 minutes with automatic resume, end-of-track auto-clear, context-menu reset («Начать сначала»), and a user toggle in settings.

## User Stories

1. As a listener, I want multiple playlist tabs above the search bar, so that I can organize separate collections (e.g., Rock, Podcasts, Radio) without overwriting my main playlist.
2. As a listener, I want to create a new playlist tab with a single click on `+`, so that I can quickly assemble a fresh playlist.
3. As a listener, I want to rename a tab by double-clicking its title or via its right-click context menu, so that my tabs have meaningful names.
4. As a listener, I want to close tabs I no longer need while being prevented from closing the very last tab, so that the player always has a valid workspace.
5. As a listener, I want my browsing of another playlist tab not to interrupt playback on the currently playing tab, so that I can curate playlists while listening.
6. As a listener, I want Next/Previous and auto-advance to stay anchored to the playing tab until I explicitly start a track in a different tab, so that browsing another tab never hijacks playback.
7. As a listener, I want closing the currently playing tab to stop playback cleanly and prune its tracks from the queue, so that no orphaned audio continues playing.
8. As a listener, I want all my playlist tabs and the selected tab to save automatically across restarts, migrating my existing single playlist into the first tab «Основной», so that I never lose existing tracks on upgrade.
9. As a listener, I want a «Играть следующим» context menu item on playlist tracks, so that I can line up specific songs without rearranging my playlist.
10. As a listener, I want queued tracks to display an ordered `#1`, `#2`, ... badge right in the playlist row, so that I can immediately see what plays next.
11. As a listener, I want to queue tracks from any tab without switching playback away from my current tab, and once the queue finishes, resume from the next position of my original playing tab.
12. As a listener, I want no duplicate entries in the queue and a «Убрать из очереди» / «Очистить очередь (N)» menu action, so that managing the queue stays clean and predictable.
13. As a listener, I want the up-next queue to take highest priority on auto-advance, auto-crossfade, and Next even when Shuffle or Repeat One is active, so that explicitly queued tracks always play next.
14. As a listener, I want removing a track or clearing/closing a tab to automatically remove affected entries from the queue and renumber remaining badges, so that queue numbering never drifts.
15. As a listener, I want to see a clear horizontal insertion line above or below hovered tracks while dragging tracks inside the playlist, so that I know the exact drop slot before releasing the mouse.
16. As a listener, I want the playlist to auto-scroll when I drag tracks near its top or bottom edge, so that I can reorder across long playlists smoothly.
17. As a listener, I want to sort my playlist by Format/Bitrate in addition to Title, Artist, Album, Duration, and Path, so that I can group lossless/high-bitrate tracks together.
18. As a listener, I want clicking the same sort criterion again to toggle between ascending (`↑`) and descending (`↓`) order with a clear visual indicator in the sort menu, so that I can invert any sort in one click.
19. As a listener, I want to add an internet radio station by pasting its direct `http://` or `https://` URL via a dialog, so that I can listen to Icecast/Shoutcast streams without manually crafting playlist files.
20. As a listener, I want `.m3u`, `.m3u8`, and `.pls` playlists containing `http://`/`https://` stream URLs to load and save without being discarded as missing local files, so that standard radio playlists work seamlessly.
21. As a listener, I want Icecast/Shoutcast streams in MP3, AAC/ADTS, and Ogg Vorbis formats to play through the full DSP pipeline (5-band EQ, Soft Fade, FFT spectrum visualizer), so that radio enjoys the same sound shaping and visuals as local files.
22. As a listener, I want live ICY `StreamTitle` and station headers (`icy-name`, `icy-br`, `icy-genre`) to update the marquee, Now Playing card, system tray tooltip/notifications, and Windows SMTC in real time, so that I always see what is currently on air.
23. As a listener, I want live radio streams to display `LIVE` instead of duration, count elapsed listening time, disable seeking and crossfade, and automatically attempt up to 3 reconnects on network drops, so that radio playback feels reliable and natural.
24. As a listener, I want the existing Sleep Timer (countdown, after current track, Pause/Stop/Exit, smooth fade-out) to continue working reliably across tabs, queue entries, and live radio streams, so that I can fall asleep to music or radio.
25. As a listener, I want local audio files longer than 15 minutes (podcasts, audiobooks, DJ sets) to automatically bookmark their playback position when I pause, switch tracks, stop, or exit, so that I never lose my place.
26. As a listener, I want returning to a bookmarked long file to automatically resume from the saved position (displaying a status notification like «Возобновлено с 24:15»), while automatically clearing the bookmark once the file is nearly finished, so that long-form listening is effortless.
27. As a listener, I want a «Начать сначала (сбросить закладку)» context menu item for local tracks (hidden for live streams) and a toggle in settings to enable/disable auto-bookmarks, so that I stay in full control.

## Implementation Decisions

- **Multi-tab Playlists & Persistence**:
  - Introduce serializable tab models (`PlaylistTabState`, `PlaylistTabsSnapshot`) and an observable tab view model (`PlaylistTabViewModel`) with `Id`, `Name`, `PlayList`, `IsSelected`, `IsPlayingTab`, `TrackCount`, and `CanClose`.
  - Extend `IPlaylistStorageService` / `XmlPlaylistStorageService` with `SaveTabsAsync` / `LoadTabsAsync` targeting atomic `%LocalAppData%\SimpleWinamp\playlistsState.xml` (XXE-safe, `.tmp` + `File.Replace`). On first load when `playlistsState.xml` does not exist, automatically migrate legacy `playListSave.xml` into a default tab named «Основной».
  - Extend `SessionState` with `PlayingTabId` and `AutoBookmarksEnabled` (default `true`), preserving full backwards compatibility with legacy `sessionState.xml`.
  - Keep `MainViewModel` distinguishing `ActiveTab` (viewed/edited in UI, target of Add/Sort/Search/Drag&Drop/Open/Save Playlist) and `PlayingTab` (anchored to `PlaybackSession` until the user explicitly plays a track in another tab). Preserve `PlayList` / `PlaybackSession` compatibility for existing tests and composition.
- **Global FIFO Queue Next**:
  - Add non-serialized `QueuePosition` and `QueueBadgeText` to `TrackItem`.
  - Manage a session-scoped global FIFO queue without duplicates (`QueueEntry` pairing `TabId` and `TrackItem`) coordinated between `PlaybackSession` and `MainViewModel`.
  - Queue entries take highest priority on `Next`, `HandleMediaEnded`, and auto-crossfade. When a queued track from another tab plays, keep `PlayingTab` and its return anchor intact so after the queue empties playback resumes from the next track of the original `PlayingTab`.
  - Prune queued entries and renumber badges automatically on track removal, playlist clear, duplicate removal, and tab closure.
- **Drag & Drop Insertion Adorner & Sorting**:
  - Add a lightweight WPF `Adorner` drawn on `LbxTreks`'s adorner layer during internal track drag-over, showing an accent-colored insertion line above or below the hovered `ListBoxItem` depending on vertical pointer half, plus edge auto-scrolling and exact index calculation (`insertBefore` vs `insertAfter`).
  - Add `PlaylistSortField.FormatBitrate` sorting by normalized format group (file extension uppercase or `STREAM` for radio) and numeric bitrate descending within format.
  - Track per-tab `LastSortField` and `LastSortDescending` so repeating a sort criterion flips `↑`/`↓` and updates sort menu indicators cleanly.
- **Internet Radio (Icecast / Shoutcast + ICY + `.pls`)**:
  - Detect streams via `TrackItem.IsStream` (`http://` / `https://` URI), format duration as `LIVE`, preserve stream URLs in `XmlPlaylistStorageService`, `M3uPlaylistCodec`, and a new `PlsPlaylistCodec` (`.pls` added to `SupportedExtensions` and playlist dialogs).
  - Add `IcyMetadataParser` / `IcyMetadataDemuxStream` to strip `icy-metaint` metadata blocks out of live HTTP streams, decode `StreamTitle` (UTF-8 with Windows-1251/Latin-1 fallback), parse `Artist - Title`, and expose `icy-name`, `icy-genre`, `icy-br`.
  - Add `InternetRadioStreamReader` (`IAudioStreamReader`) supporting HTTP/HTTPS streaming via `HttpClient` with `Icy-MetaData: 1`, decoding MP3 (NAudio `Mp3Frame` + `AcmMp3FrameDecompressor` into `BufferedWaveProvider`), AAC/ADTS (`MediaFoundationReader` / MF stream fallback), and Ogg Vorbis (buffered stream decoding), with up to 3 automatic reconnect attempts on network errors.
  - Extend `IAudioPlayerService` with `IsLiveStream` and `StreamMetadataChanged` event. Disable seeking and Dual-Deck Crossfade when `IsLiveStream` is active. Propagate live station/track updates to marquee, Now Playing details, system tray, and Windows SMTC.
  - Add «Добавить URL радио...» dialog flow via `IDialogService` / `WpfDialogService` (reusing themed `InputPromptWindow`).
- **Sleep Timer & Long-Track Auto-Bookmarks**:
  - Verify and maintain existing Sleep Timer compatibility across tabs, queued tracks, and live radio streams.
  - Introduce `TrackBookmark` and `ITrackBookmarkService` / `XmlTrackBookmarkService` storing up to 500 entries atomically in `%LocalAppData%\SimpleWinamp\bookmarks.xml` keyed by normalized canonical local file path.
  - Apply auto-bookmarks strictly to local non-stream files with duration `> 15 minutes` (`> 900 s`). Save bookmark when `position >= 10 s`, remaining time `> 30 s`, and progress `< 98%` (on pause, stop, track switch, periodic ~15 s tick, and shutdown). Clear bookmark automatically on EOF or when reaching `>= 98%` / `<= 30 s` remaining.
  - When `AutoBookmarksEnabled` is `true`, automatically seek to the saved bookmark when starting playback of a matching long file and update status text (`Возобновлено с MM:SS`). Provide «Начать сначала (сбросить закладку)» in the track context menu (hidden for streams) and toggle in `TrayOptionsMenu`.

## Testing Decisions

- **Testing Philosophy**: Test observable external behavior through service interfaces, ViewModel commands/properties, storage round-trips, local loopback HTTP mock streams, and STA WPF UI interaction rather than private implementation internals.
- **Modules Tested**:
  - Multi-tab playlists: tab creation, rename, duplicate, close (including last-tab guard and closing the playing tab), anchored playback across tab switches, `playlistsState.xml` round-trip, and migration from legacy `playListSave.xml`.
  - Queue Next: FIFO ordering, no-duplicate toggling, `#N` badge updates, priority over Shuffle/Repeat One/auto-crossfade, cross-tab queueing with return to original playing tab, and automatic pruning on delete/clear/tab close.
  - Drag & Drop & Sorting: exact above/below insertion index calculation, `FormatBitrate` sorting, and repeat-click `↑`/`↓` direction toggling.
  - Internet Radio: `PlsPlaylistCodec` & `M3uPlaylistCodec` stream URL round-trip without `File.Exists` filtering, `IcyMetadataDemuxStream` byte-accurate audio separation and `StreamTitle` UTF-8/CP1251 parsing, local `HttpListener` mock Icecast MP3 stream playback through `NAudioPlayerService` with live `StreamMetadataChanged` events and reconnect handling, `LIVE` UI/SMTC/tray propagation.
  - Long-Track Auto-Bookmarks & Sleep Timer: `XmlTrackBookmarkService` round-trip & 500-entry cap, > 15 min threshold enforcement, < 10 s / >= 98% / EOF auto-clear rules, automatic resume on play, context-menu reset, toggle persistence, and Sleep Timer interaction with live streams/tabs.
  - STA WPF UI smoke tests verifying tab strip, queue badges, insertion adorner lifecycle, sort menu indicators, radio URL dialog/LIVE UI, and bookmark menu visibility.
- **Prior Art**: Follow established patterns in `Stage2WindowsIntegrationAndModesTests.cs`, `PlaylistUxAndWindowGeometryTests.cs`, `PlaylistSortAndDedupTests.cs`, `M3uPlaylistTests.cs`, and `SleepTimerTests.cs` using `MSTestRunner` and `Fakes/TestServiceFakes.cs`.

## Out of Scope

- Online radio station directory/search APIs (e.g., Radio Browser external catalog) or recording radio streams to disk.
- Persisting the transient Queue Next list across app restarts.
- Editing ID3/Vorbis tags on remote internet radio streams.
- Any modifications inside reference projects `Task_1`, `Task_2`, `Task_3`, or `Task_3.Tests`.

## Further Notes

- Versioning Policy (`AGENTS.md`): Bump all three assembly version attributes synchronously in `HW2_Shvaiko_V2/Task_4/Properties/AssemblyInfo.cs` to `0.20.0.0` / `0.20.0.1` / `0.20.0-beta.1`.
- Verification gates: `dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release` (100% passing) and `dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64` (single standalone `Task_4.exe` in `bin\Release\publish\win-x64\` with `0.20.0.1` / `0.20.0-beta.1`).
