# Task_3 (Simple Winamp WPF) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-16  
**Ветка:** `main` (предыдущий коммит `3ffd0cf`, текущие изменения — UX плейлиста и сохранение геометрии окна)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_3/` и `HW2_Shvaiko_V2/Task_3/Task_3.Tests/` (`Task_1` и `Task_2` эталонные, не изменяются)  
**Платформа:** WPF / .NET Framework 4.8 (`Task_3.csproj`, `Task_3.Tests.csproj`), пакеты `NAudio 1.10.0`, `taglib-sharp 2.1.0`, `WindowsAPICodePack 1.1.0`  
**Статус сборки и тестов:** Debug и Release собираются без ошибок; **101 / 101 тестов пройдено** (`vstest.console.exe`).

---

## 1. Текущая архитектура (WPF MVVM)

```text
HW2_Shvaiko_V2/Task_3/
├── App.xaml / App.xaml.cs                  # Composition Root (OnStartup/OnExit) + глобальные стили и TrackTemplate
├── MainWindow.xaml / .xaml.cs              # View-слой: привязки MVVM, UI-жесты (Drag&Drop файлов и треков, поиск/переупорядочивание, автопрокрутка, геометрия окна, эквалайзер, горячие и мультимедиа-клавиши)
├── Models/
│   ├── TrackItem.cs                        # Доменная модель трека + DisplayTitle/DisplayHeader/ToolTipText/NormalizeMetadata
│   ├── PlayList.cs                         # Инкапсулированная коллекция треков (ReadOnlyObservableCollection<TrackItem>) + пакетное удаление и переупорядочивание (MoveTracksUp/Down/ToIndex)
│   ├── PlaybackSession.cs                  # Конечный автомат воспроизведения (Stopped/Playing/Paused, Shuffle, Repeat, RestoreTrack, TogglePlayPause)
│   ├── WindowBounds.cs                     # Сериализуемая геометрия окна + валидация видимости на мониторах (ConstrainToScreen)
│   ├── SessionState.cs                     # Сериализуемая модель состояния сессии (трек, индекс, позиция, RestorePaused, Volume, Balance, Shuffle, Repeat, WindowBounds)
│   ├── EqualizerBandDefinition.cs          # Спецификация 5 полос эквалайзера (60, 230, 910, 3.6k, 14k Гц) и нормализация dB
│   ├── EqualizerPresets.cs                 # Каталог 8 встроенных пресетов + постоянный режим Custom
│   ├── EqualizerSettings.cs                # Сериализуемая модель настроек эквалайзера (IsEnabled, PresetName, BandGains)
│   └── DurationFormatter.cs                # Форматирование длительности (mm:ss и hh:mm:ss для треков >= 1 часа)
├── Services/
│   ├── IAudioPlayerService.cs              # Контракт аудиодвижка (IDisposable, громкость, баланс, эквалайзер, события MediaOpened/Ended/Failed/PositionChanged)
│   ├── EqualizerSampleProvider.cs          # DSP-конвейер реального времени (5-полосный BiQuad PeakingEQ, плавное сглаживание Gain, мягкий лимитер, Volume/Balance)
│   ├── NAudioPlayerService.cs              # Активная реализация аудиодвижка (AudioFileReader -> EqualizerSampleProvider -> WaveOutEvent + DispatcherTimer 200 мс)
│   ├── WpfAudioPlayerService.cs            # Резервная реализация на WPF MediaPlayer (сохранена для совместимости и тестов)
│   ├── IPlaylistStorageService.cs          # Контракт хранения плейлиста + PlaylistLoadResult
│   ├── XmlPlaylistStorageService.cs        # Атомарный XML-адаптер (ArrayOfTrackItem), XXE-защита, фильтр отсутствующих файлов
│   ├── IEqualizerSettingsService.cs        # Контракт хранения настроек эквалайзера + EqualizerSettingsLoadResult
│   ├── XmlEqualizerSettingsService.cs      # Атомарный XML-адаптер (%LocalAppData%\SimpleWinamp\equalizerSettings.xml), XXE-защита
│   ├── ISessionStateService.cs             # Контракт хранения состояния сессии + SessionStateLoadResult
│   ├── XmlSessionStateService.cs           # Атомарный XML-адаптер (%LocalAppData%\SimpleWinamp\sessionState.xml), XXE-защита
│   ├── ITrackMetadataService.cs            # Контракт чтения аудиометаданных + IsSupportedAudioFile
│   ├── TagLibTrackMetadataService.cs       # Фоновое чтение ID3/аудиосвойств через TagLib# (файлы и папки)
│   ├── IDialogService.cs                   # Контракт диалогов выбора файлов/папок и уведомлений
│   └── WpfDialogService.cs                 # WPF OpenFileDialog/SaveFileDialog + CommonOpenFileDialog + MessageBox
├── ViewModels/
│   ├── ViewModelBase.cs                    # Базовый INotifyPropertyChanged (SetProperty)
│   ├── RelayCommand.cs                     # RelayCommand (с проверкой CanExecute) и AsyncRelayCommand (защита от реентера)
│   ├── EqualizerBandViewModel.cs           # ViewModel одной полосы эквалайзера (GainDb, FormattedGain, ResetBandCommand)
│   ├── EqualizerViewModel.cs               # ViewModel панели эквалайзера (IsExpanded, IsEnabled, PresetNames, Custom, ResetCommand)
│   └── MainViewModel.cs                    # Координация UI, команд, поиска/фильтрации, переупорядочивания, автопрокрутки, мультивыделения, жизненного цикла и восстановления сессии/геометрии окна
└── Task_3.Tests/
    ├── Fakes/TestServiceFakes.cs           # Фейки IAudioPlayerService (с поддержкой sync/async MediaOpened), ITrackMetadataService, IPlaylistStorageService, IDialogService, IEqualizerSettingsService, ISessionStateService
    ├── PlayListTests.cs                    # Индексация, пакетное удаление, DisplayNumber/DisplayHeader, NormalizeMetadata, снимки
    ├── PlaybackSessionTests.cs             # Переходы состояний, Pause/Stop, Shuffle-история, Repeat, пакетное удаление, HandleMediaFailed
    ├── MainViewModelTests.cs               # Команды, CanExecute, MediaFailed, Seek, мультивыделение, XML-предупреждения, STA UI-тесты
    ├── ServicesTests.cs                    # Интеграционные тесты XmlPlaylistStorageService, TagLibTrackMetadataService, WpfAudioPlayerService, DurationFormatter
    ├── EqualizerTests.cs                   # DSP-тесты EqualizerSampleProvider, XmlEqualizerSettingsService, NAudioPlayerService, EqualizerViewModel, STA UI-тест эквалайзера
    ├── SessionRestoreTests.cs              # Тесты SessionState, XmlSessionStateService, PlaybackSession.RestoreTrack, MainViewModel restore/shutdown, NAudio seek-before-play, STA UI-тест восстановления сессии
    ├── KeyboardShortcutsTests.cs           # Тесты TogglePlayPause, перемотки ±5 с, громкости ±5%, Window.InputBindings, медиа-клавиш и контекстного PreviewKeyDown (STA UI)
    └── PlaylistUxAndWindowGeometryTests.cs # Тесты поиска/фильтрации, переупорядочивания (кнопки + Drag&Drop), автопрокрутки ScrollIntoView и сохранения/валидации WindowBounds (unit + STA UI)
```

### Ключевые архитектурные инварианты и швы
- **Composition Root в `App.xaml.cs`:** `MainWindow` принимает готовый `MainViewModel` через конструктор и не зависит от `Task_3.Services` и `System.IO`. В продакшене подключены `NAudioPlayerService`, `XmlPlaylistStorageService`, `XmlEqualizerSettingsService`, `XmlSessionStateService`, `TagLibTrackMetadataService`, `WpfDialogService`.
- **Чистый автомат переходов (`PlaybackSession`):** вся логика выбора следующего/предыдущего трека, `Shuffle` (с ограниченной историей до 500 записей), `Repeat`, пакетного удаления треков, восстановления после `MediaFailed`, `RestoreTrack(track, paused)` и `TogglePlayPause` изолирована от WPF и тестируется детерминированно.
- **Защита коллекции (`PlayList`) и проекция поиска (`FilteredTracks`):** наружу отдаётся `ReadOnlyObservableCollection<TrackItem>`, что исключает изменение коллекции в обход переиндексации `Id`/`DisplayNumber` и `PlaybackSession`. Поиск работает поверх отдельной thread-safe проекции `FilteredTracks`, не затрагивая основной список треков и не прерывая воспроизведение.
- **Единый паттерн атомарной XML-персистентности:** все три хранилища (`playListSave.xml`, `equalizerSettings.xml`, `sessionState.xml`) лежат в `%LocalAppData%\SimpleWinamp\`, пишут через временный `.tmp`-файл с атомарной заменой `File.Replace` (с fallback на `File.Copy`), запрещают DTD/XXE (`DtdProcessing.Prohibit`, `XmlResolver = null`) и сохраняют полную обратную совместимость (`playListSave.xml` — `ArrayOfTrackItem`, старые `sessionState.xml` без `<WindowBounds>`).
- **Управление жизненным циклом (`InitializeAsync` / `Shutdown` / `IDisposable`):**
  - При старте `InitializeAsync()` асинхронно загружает настройки эквалайзера, состояние сессии (включая геометрию окна с проверкой видимости через `WindowBounds.ConstrainToScreen`) и дефолтный плейлист, не перезаписывая ранние действия пользователя до завершения загрузки.
  - Восстановление активного трека и позиции работает единообразно для синхронного `MediaOpened` (`NAudioPlayerService`) и отложенного (`WpfAudioPlayerService`/фейки) через `_pendingRestorePositionSeconds`, без автозапуска звука.
  - В `Shutdown()` снимки плейлиста, эквалайзера, сессии и актуальных `WindowBounds` (`RestoreBounds` при свёрнутом/развёрнутом окне) снимаются **строго до** `Dispose()`, после чего ресурсы освобождаются, а сохранение выполняется через `Task.Run(...)` без риска deadlock UI-потока.
- **Клавиатурная и мультимедийная маршрутизация (`MainWindow`):** глобальные комбинации (`Ctrl+O`, `Ctrl+A`, `Delete`, `MediaPlayPause`/`MediaNextTrack`/`MediaPreviousTrack`/`MediaStop`, `Ctrl+Стрелки`) объявлены в `Window.InputBindings`, а контекстные клавиши (`Ctrl+F`, `Esc` в поиске, `Alt+↑`/`Alt+↓` для переупорядочивания, `Space`, `Enter` в плейлисте, стрелки перемотки ±5 с и громкости ±5%) перехватываются в `Window_PreviewKeyDown` с защитой нативного поведения текстовых полей, меню, `ComboBox`, `LbxTreks` и ползунков.

---

## 2. Выполненный прогресс (история ключевых изменений)

- `f9eeb87` — исправлен запуск трека двойным кликом и нумерация с 1.
- `ca41921` — комплексный аудит и рефакторинг (3 состояния `PlaybackState`, `DurationFormatter`, `ReadOnlyObservableCollection`, атомарный XML + XXE-защита + фильтр отсутствующих треков, `IDisposable`/`CancellationTokenSource`, перенос Composition Root в `App.xaml.cs`, адаптивная бегущая строка, расширение тестов до 51).
- `4121ebf` — точная перемотка по одиночному клику на `SbProgress` без двойного сдвига + STA UI-тест (`52 / 52`).
- `ae5ec91` — множественное выделение треков в плейлисте (`Ctrl+Click`, `Shift+Click`, `Ctrl+A`), отображение счётчика выбранных треков в заголовке/подсказке и пакетное удаление (`Delete` / кнопка удаления) с корректным сохранением выделения и фокуса + тесты.
- `818c81b` — встроенный 5-полосный графический эквалайзер (`60`, `230`, `910`, `3.6k`, `14k` Гц) между панелью управления и плейлистом: реальный DSP на базе `NAudio` (`EqualizerSampleProvider` + `NAudioPlayerService` + мягкий лимитер), 8 пресетов + `Custom`, Bypass, сброс отдельной полосы двойным кликом и полный сброс в `Flat`, атомарная XML-персистентность `equalizerSettings.xml` + тесты.
- `350370f` — плавные дробные ползунки эквалайзера с безударным сглаживанием Gain в реальном времени и постоянный пункт `Custom` в списке пресетов.
- `e1d7155` — автоматическое сохранение и восстановление сессии (`sessionState.xml`, `PlaybackSession.RestoreTrack`, восстановление активного трека/позиции в `Paused`/`Stopped`, `Volume`, `Balance`, `IsShuffle`, `IsRepeat` + 14 тестов в `SessionRestoreTests.cs`, итого `85 / 85`).
- `3ffd0cf` — горячие клавиши и мультимедиа-клавиши (`TogglePlayPause`, `Space`, `Enter`, `Ctrl+O`, `Media*`, стрелки перемотки ±5 с и громкости ±5% с контекстной защитой фокуса + 6 тестов в `KeyboardShortcutsTests.cs`, итого `91 / 91`).
- **Текущая фича (Priority 1 UX — Playlist Search, Reorder, Auto-Scroll & Window Geometry, спецификация `.scratch/playlist-ux-and-window-geometry/spec.md`):**
  - Компактная панель поиска/фильтрации внутри `PlaylistGroupBox` (`SearchQuery`, `FilteredTracks`, `ClearSearchCommand`, `Ctrl+F`, `Esc`, защита `Delete`, счётчик совпадений в заголовке, `Ctrl+A` по видимым трекам).
  - Переупорядочивание одного или нескольких выделенных треков: `PlayList.MoveTracksUp/Down/ToIndex`, кнопки `▲`/`▼`, горячие клавиши `Alt+↑`/`Alt+↓` и внутренний Drag&Drop в `LbxTreks` (совместимый с внешним `FileDrop`, без прерывания текущего воспроизведения, отключён при активном фильтре).
  - Автопрокрутка `LbxTreks` (`ScrollToTrackRequested` → `ScrollIntoView`) к активному треку при `Next`/`Previous`/`MediaEnded`/`Play` без сброса пользовательского выделения.
  - Сохранение и восстановление геометрии окна (`WindowBounds` в `sessionState.xml`, захват `RestoreBounds` на `Window_Closing`, валидация видимости на текущих мониторах через `WindowBounds.ConstrainToScreen`).
  - Добавлено 10 unit- и STA UI-тестов в `PlaylistUxAndWindowGeometryTests.cs` (итого **101 / 101 тестов**).

---

## 3. Команды сборки и проверки

```powershell
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsRoot = & $vswhere -latest -products * -property installationPath
& (Join-Path $vsRoot 'MSBuild\Current\Bin\MSBuild.exe') "HW2_Shvaiko_V2\Task_3\Task_3.Tests\Task_3.Tests.csproj" /p:Configuration=Debug /t:Build /nologo /v:minimal
& (Join-Path $vsRoot 'Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe') "HW2_Shvaiko_V2\Task_3\Task_3.Tests\bin\Debug\Task_3.Tests.dll" --nologo
```

---

## 4. Следующие шаги (Backlog)

### Приоритет 2 — Расширение функциональности плеера
1. **Режим повтора одного трека (`Repeat One`):** расширить `IsRepeat` до перечисления `RepeatMode { Off, All, One }` с визуальным индикатором (и обратной совместимостью при чтении `sessionState.xml`).
2. **Отображение обложки альбома и расширенных тегов:** чтение встроенной обложки `TagLib.Tag.Pictures` и отображение миниатюры/альбома в шапке или всплывающей панели.
3. **Поддержка дополнительных форматов (`.wav`, `.flac`, `.m4a`):** расширить список поддерживаемых форматов в `TagLibTrackMetadataService` (единая точка истины) и фильтре `WpfDialogService` (с учётом возможностей `NAudio` `AudioFileReader`).

### Приоритет 3 — Архитектурная полировка и гигиена
4. **Структура каталогов:** перенести `MainWindow.xaml` в `Views/MainWindow.xaml` и переименовать папку `Imagies/` → `Images/` (с обновлением `Task_3.csproj` и URI ресурсов).
5. **Локализация и единообразие текстов:** привести все статусы (`Not playing...`, `No file selected...`) и сообщения к единому языку (русскому) через ресурсы.
6. **Повышение наблюдаемости ошибок:** добавить опциональное логирование исключений `MediaFailed` / I/O в файл в `%LocalAppData%\SimpleWinamp\logs\` для диагностики без навязчивых `MessageBox` при автопереходе по списку.
