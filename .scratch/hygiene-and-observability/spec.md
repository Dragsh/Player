# Architectural Polish, Localization & Error Observability (Priority 3)

Status: ready-for-agent

## Problem Statement

While `Task_3` has full playback, equalizer, session restore, keyboard shortcuts, and playlist UX functionality, three architectural and hygiene items remain from the backlog:
1. **Directory layout**: `MainWindow.xaml` / `MainWindow.xaml.cs` still sit at the project root instead of `Views/`, and the icon folder is misspelled `Imagies/` instead of `Images/`.
2. **Mixed localization**: Some user-visible strings are still in English (`"Not playing..."`, `"No file selected..."`, `"Media files (*.mp3)|*.mp3|All files (*.*)|*.*"`) and UI strings are hardcoded across ViewModels and services instead of coming from centralized resources.
3. **Error observability**: `MediaFailed` and file I/O exceptions are not logged to disk for diagnostics, and encountering a broken/missing file during automatic track progression (`MediaEnded`) triggers a blocking `MessageBox` instead of logging quietly and skipping to the next playable track.

## Solution

Implement Priority 3 strictly inside `HW2_Shvaiko_V2/Task_3`:
1. **Directory cleanup**:
   - Move `MainWindow.xaml` and `MainWindow.xaml.cs` into `Views/` under namespace `Task_3.Views`.
   - Rename `Imagies/` to `Images/` and update all XAML URIs to root-relative `/Images/...` paths plus all `<Resource>` entries in `Task_3.csproj`.
2. **Unified Russian localization via `Properties\Resources.resx`**:
   - Populate `Properties\Resources.resx` and strongly typed public `Properties\Resources.Designer.cs` with all user-facing status, header, tooltip, and dialog strings in consistent Russian (`"Воспроизведение остановлено"`, `"Файл не выбран"`, `"Аудиофайлы (*.mp3)|*.mp3|Все файлы (*.*)|*.*"`, etc.).
   - Wire `MainViewModel` and `WpfDialogService` to read localized strings from `Task_3.Properties.Resources`.
3. **Optional file error logging & quiet auto-advance error recovery**:
   - Add `IErrorLogService` and `FileErrorLogService` writing UTF-8 daily log files (`simplewinamp-yyyy-MM-dd.log`) to `%LocalAppData%\SimpleWinamp\logs\` with thread-safe append, optional `IsEnabled` toggle, and fail-safe I/O handling (never throws).
   - Inject optional `IErrorLogService` into `MainViewModel` (wired in `App.OnStartup`) and log all `MediaFailed` events, playlist/equalizer/session I/O exceptions, and metadata errors.
   - During automatic track progression (`AudioPlayer_MediaEnded`), suppress blocking `MessageBox` warnings on `MediaFailed`, log errors to `IErrorLogService`, skip broken tracks automatically (bounded to prevent infinite loops), and display a concise Russian status message if playback stops after encountering errors. Manual playback errors still log and show warnings as before.

## Testing Decisions

- Update existing test imports for `Task_3.Views.MainWindow` and the localized `StatusNotPlaying` assertion in `MainViewModelTests`.
- Add dedicated unit and integration tests (`HygieneAndObservabilityTests.cs`) covering:
  1. `FileErrorLogService`: creates log directory and daily log file, formats category/message/exception, respects `IsEnabled = false`, and handles invalid/unwritable paths safely without throwing.
  2. `MainViewModel` observability & auto-advance: logs `MediaFailed` and I/O failures (playlist, equalizer, session, metadata) to `IErrorLogService`; skips broken track silently on `MediaEnded` without showing `MessageBox`; halts cleanly without infinite loop when all tracks fail under `Repeat`; manual playback failure still logs and warns via `IDialogService`.
  3. Resource localization & `Views/MainWindow` + `/Images/` verification: verifies Russian resource strings and confirms `Task_3.Views.MainWindow` loads with all `/Images/...` resources cleanly in STA.
