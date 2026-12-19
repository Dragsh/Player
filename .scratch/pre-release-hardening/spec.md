# Pre-1.0.0 Release Hardening (`v0.15.1-beta.1`)

Status: done

## Scope

Closed all **3 Critical + 16 Major** findings from the pre-1.0.0 audit strictly inside `HW2_Shvaiko_V2/Task_3/` (and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`), leaving `Task_1` and `Task_2` untouched and staying on beta (`0.15.1-beta.1`).

## Summary of Fixes

### Critical (3)
1. **Prevent data loss on early shutdown (`MainViewModel`):** tracked per-store initialization flags (`_initializeStarted`, `_equalizerLoaded`, `_sessionLoaded`, `_playlistLoaded`) and only persist each XML store in `Shutdown()` when initialization never started, that store finished loading, or the user explicitly modified it.
2. **Global unhandled exception handling (`App.xaml.cs`):** wired `DispatcherUnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, and `TaskScheduler.UnobservedTaskException` with `FileErrorLogService` logging, idempotent fatal shutdown, and localized Russian error dialog (`Resources.UnhandledErrorTitle` / `UnhandledErrorMessageFormat`).
3. **Dark Theme readability for `CmbEqualizerPreset` (`App.xaml`, `Views/MainWindow.xaml`):** added `ThemedComboBoxStyle` / `ThemedComboBoxItemStyle` bound to theme resources (`InputBackgroundBrush`, `InputForegroundBrush`, `InputBorderBrush`, `PopupBackgroundBrush`, `ListHoverBackgroundBrush`, `ListSelectionBackgroundBrush`).

### Major (16)
- **Audio DSP & Playback (`Services/`):**
  - Added `CancelFadeOut(int restoreDurationMs = 150)` and `ReleaseInactiveFileLocks()` to `IAudioPlayerService` (+ `WpfAudioPlayerService`, `NAudioPlayerService`, `FakeAudioPlayerService`).
  - Suppressed `MediaEnded` on deferred Soft-Fade `Pause`/`Stop` and ignored stale `MediaEnded` when `!_session.IsPlaying`.
  - Cancelled active Sleep Timer pre-fade on `CancelSleepTimer()` / restart and handled track EOF during pre-fade cleanly.
  - Cancelled master fade-out in `TryCrossfadeTo` even while `CurrentFadeGain >= 0.999f`.
  - Guarded `DeckEnvelopeSampleProvider.Read()` with `_disposed`, tracked `transferredToMixer` in `TryCrossfadeTo`, clamped `effectiveMs` when `remainingOutgoing <= 100 ms`, and added synchronous flushing (`FlushPendingDisposeDecks`) for queued async deck disposals.
  - Sanitized `NaN`/`Infinity` samples in `EqualizerSampleProvider.Read()` before `BiQuadFilter.Transform`.
  - Split `MarshalToDispatcher` into `MarshalUiCallback` (skip during Dispatcher shutdown) and `MarshalOffAudioThread` (fallback to `ThreadPool` during shutdown); attached `PlaybackStopped` cleanup and atomic `Interlocked` disposal guard to `DetachedFadeOutTail`.
- **ViewModels, Metadata & Playlist (`Models/`, `ViewModels/`, `Services/`):**
  - Shared `_isEditingTags` guard across `EditSelectedTrackTagsCommand` and `EditCurrentTrackTagsCommand`, released inactive file locks before `SaveTrackTagsAsync`, guarded `ApplyTransition` during active reload, and checked live `_session.State` instead of stale `wasPlaying`.
  - Joined all non-empty `tag.Performers` (falling back to `tag.AlbumArtists`) in `TagLibTrackMetadataService.ReadTracks` instead of truncating to `FirstAlbumArtist`.
  - Split `EqualizerViewModel` modification flags (`_hasUserModifiedEnabled`, `_hasUserModifiedGainsOrPreset`, `_hasUserModifiedUserPresets`) to merge non-conflicting saved user presets on early edits, and forced `SelectedPresetName` notification after `RebuildPresetNames()`.
  - Switched `AudioPlayer_MediaEnded` to `_session.GetAutoAdvanceCandidates()` / `CommitAutoAdvance()` with `_autoAdvancingCandidateTrack` logging so Shuffle skips all broken tracks without polluting `_shuffleHistory`.
  - Fixed malformed playlist guards (`TrackItem.NormalizeMetadata` -> `GetFileNameFallback`, `M3uPlaylistCodec.Serialize` -> `TryGetFileNameWithoutExtension`, `MaxExtInfSeconds` clamp in `ParseExtInf`).
  - Added internal `BatchObservableCollection<T>` for `PlayList` and `MainViewModel._filteredTracks`, and collapsed `RaiseCommandsCanExecuteChanged()` to a single `CommandManager.InvalidateRequerySuggested()`.
  - Added `_hasUserModifiedWindowBounds` early-edit guard.
- **WPF UI, Themes, Window Shade, Drag&Drop & Packaging:**
  - Added 4 list selection/hover theme brushes to both `LightTheme.xaml` and `DarkWinampTheme.xaml` (48 / 48 key parity), applied `PlaylistListBoxItemStyle` to `LbxTreks`, and converted `BtnRepeatMode` to `EqualizerButtonStyle` + vector `RepeatIconPath`.
  - Fixed Window Shade to read `RestoreBounds.Height` when entering from `Maximized`, prefer `Height` over stale `ActualHeight` on startup restore, and lock `ResizeMode = ResizeMode.CanMinimize` while compact.
  - Preserved multi-selection during internal Drag&Drop via deferred single-selection on `PreviewMouseLeftButtonUp` and cleared drag candidate state on `PreviewMouseLeftButtonUp` / `LostMouseCapture`.
  - Set `<ApplicationIcon>Images\songplaylist.ico</ApplicationIcon>`, removed 6 `<Content Include="...mp3" />` entries and obsolete `.NET 3.5 SP1` bootstrapper from `Task_3.csproj`, deleted orphan `playListSave.xml` and `Music\playlist.xml`, updated `AssemblyInfo.cs` metadata (`0.15.1-beta.1`), localized `PickFolder` title, removed `InitialDirectory = Environment.CurrentDirectory`, and passed owner window to `MessageBox.Show`.

## Verification

- `MSBuild /t:Rebuild` (`Debug` and `Release`): exit code `0`, 0 warnings.
- `vstest.console.exe` (`Debug` and `Release`): **182 / 182 passed**, 0 failed, 0 skipped (including 8 new regression test methods in `PreReleaseHardeningTests.cs`).
- `git status --short -- HW2_Shvaiko_V2/Task_1 HW2_Shvaiko_V2/Task_2`: empty.
- `bin\Release`: clean (no `.mp3`, no `playListSave.xml`).
