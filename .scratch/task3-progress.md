# Task_3 (Simple Winamp WPF) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-14  
**Ветка:** `main` (предыдущий коммит `e1d7155`, текущие изменения — горячие клавиши и мультимедиа-клавиши)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_3/` и `HW2_Shvaiko_V2/Task_3/Task_3.Tests/` (`Task_1` и `Task_2` эталонные, не изменяются)  
**Платформа:** WPF / .NET Framework 4.8 (`Task_3.csproj`, `Task_3.Tests.csproj`), пакеты `NAudio 1.10.0`, `taglib-sharp 2.1.0`, `WindowsAPICodePack 1.1.0`  
**Статус сборки и тестов:** Release собирается без ошибок (Debug компилируется, но копирование `bin\Debug\Task_3.exe` было заблокировано запущенным экземпляром `Task_3.exe`); **91 / 91 тестов пройдено** (`vstest.console.exe`).

---

## 1. Текущая архитектура (WPF MVVM)

```text
HW2_Shvaiko_V2/Task_3/
├── App.xaml / App.xaml.cs                  # Composition Root (OnStartup/OnExit) + глобальные стили и TrackTemplate
├── MainWindow.xaml / .xaml.cs              # View-слой: привязки MVVM, UI-жесты (Drag&Drop, перемотка, бегущая строка, мультивыделение, эквалайзер, горячие и мультимедиа-клавиши)
├── Models/
│   ├── TrackItem.cs                        # Доменная модель трека + DisplayTitle/DisplayHeader/ToolTipText/NormalizeMetadata
│   ├── PlayList.cs                         # Инкапсулированная коллекция треков (ReadOnlyObservableCollection<TrackItem>) + пакетное удаление
│   ├── PlaybackSession.cs                  # Конечный автомат воспроизведения (Stopped/Playing/Paused, Shuffle, Repeat, RestoreTrack, TogglePlayPause)
│   ├── SessionState.cs                     # Сериализуемая модель состояния сессии (трек, индекс, позиция, RestorePaused, Volume, Balance, Shuffle, Repeat)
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
│   └── MainViewModel.cs                    # Координация UI, команд, мультивыделения, жизненного цикла (InitializeAsync/Shutdown/Dispose), восстановления сессии
└── Task_3.Tests/
    ├── Fakes/TestServiceFakes.cs           # Фейки IAudioPlayerService (с поддержкой sync/async MediaOpened), ITrackMetadataService, IPlaylistStorageService, IDialogService, IEqualizerSettingsService, ISessionStateService
    ├── PlayListTests.cs                    # Индексация, пакетное удаление, DisplayNumber/DisplayHeader, NormalizeMetadata, снимки
    ├── PlaybackSessionTests.cs             # Переходы состояний, Pause/Stop, Shuffle-история, Repeat, пакетное удаление, HandleMediaFailed
    ├── MainViewModelTests.cs               # Команды, CanExecute, MediaFailed, Seek, мультивыделение, XML-предупреждения, STA UI-тесты
    ├── ServicesTests.cs                    # Интеграционные тесты XmlPlaylistStorageService, TagLibTrackMetadataService, WpfAudioPlayerService, DurationFormatter
    ├── EqualizerTests.cs                   # DSP-тесты EqualizerSampleProvider, XmlEqualizerSettingsService, NAudioPlayerService, EqualizerViewModel, STA UI-тест эквалайзера
    ├── SessionRestoreTests.cs              # Тесты SessionState, XmlSessionStateService, PlaybackSession.RestoreTrack, MainViewModel restore/shutdown, NAudio seek-before-play, STA UI-тест восстановления сессии
    └── KeyboardShortcutsTests.cs           # Тесты TogglePlayPause, перемотки ±5 с, громкости ±5%, Window.InputBindings, медиа-клавиш и контекстного PreviewKeyDown (STA UI)
```

### Ключевые архитектурные инварианты и швы
- **Composition Root в `App.xaml.cs`:** `MainWindow` принимает готовый `MainViewModel` через конструктор и не зависит от `Task_3.Services` и `System.IO`. В продакшене подключены `NAudioPlayerService`, `XmlPlaylistStorageService`, `XmlEqualizerSettingsService`, `XmlSessionStateService`, `TagLibTrackMetadataService`, `WpfDialogService`.
- **Чистый автомат переходов (`PlaybackSession`):** вся логика выбора следующего/предыдущего трека, `Shuffle` (с ограниченной историей до 500 записей), `Repeat`, пакетного удаления треков, восстановления после `MediaFailed` и `RestoreTrack(track, paused)` изолирована от WPF и тестируется детерминированно.
- **Защита коллекции (`PlayList`):** наружу отдаётся `ReadOnlyObservableCollection<TrackItem>`, что исключает изменение коллекции в обход переиндексации `Id`/`DisplayNumber` и `PlaybackSession`.
- **Единый паттерн атомарной XML-персистентности:** все три хранилища (`playListSave.xml`, `equalizerSettings.xml`, `sessionState.xml`) лежат в `%LocalAppData%\SimpleWinamp\`, пишут через временный `.tmp`-файл с атомарной заменой `File.Replace` (с fallback на `File.Copy`), запрещают DTD/XXE (`DtdProcessing.Prohibit`, `XmlResolver = null`) и не ломают обратную совместимость формата плейлиста `ArrayOfTrackItem`.
- **Управление жизненным циклом (`InitializeAsync` / `Shutdown` / `IDisposable`):**
  - При старте `InitializeAsync()` асинхронно загружает настройки эквалайзера, состояние сессии и дефолтный плейлист, не перезаписывая ранние действия пользователя до завершения загрузки; повреждённые файлы настроек эквалайзера и сессии безопасно откатываются к дефолтам.
  - Восстановление активного трека и позиции работает единообразно и для синхронного `MediaOpened` (`NAudioPlayerService`), и для отложенного (`WpfAudioPlayerService`/фейки) через `_pendingRestorePositionSeconds`, без автозапуска звука.
  - В `Shutdown()` снимки плейлиста, эквалайзера и сессии (включая активный трек, состояние `Playing`/`Paused` vs `Stopped` и точную позицию) снимаются **строго до** `Dispose()`, после чего ресурсы освобождаются, а сохранение выполняется через `Task.Run(...)` без риска deadlock UI-потока.
- **Клавиатурная и мультимедийная маршрутизация (`MainWindow`):** глобальные комбинации (`Ctrl+O`, `Ctrl+A`, `Delete`, `MediaPlayPause`/`MediaNextTrack`/`MediaPreviousTrack`/`MediaStop`, `Ctrl+Стрелки`) объявлены в `Window.InputBindings`, а контекстные клавиши (`Space`, `Enter` в плейлисте, стрелки перемотки ±5 с и громкости ±5%, а также `Ctrl+Стрелки` поверх `ListBox`) перехватываются в `Window_PreviewKeyDown` с защитой нативного поведения текстовых полей, меню, `ComboBox`, `LbxTreks` и ползунков баланса/эквалайзера.

---

## 2. Выполненный прогресс (история ключевых изменений)

- `f9eeb87` — исправлен запуск трека двойным кликом и нумерация с 1.
- `ca41921` — комплексный аудит и рефакторинг (3 состояния `PlaybackState`, `DurationFormatter`, `ReadOnlyObservableCollection`, атомарный XML + XXE-защита + фильтр отсутствующих треков, `IDisposable`/`CancellationTokenSource`, перенос Composition Root в `App.xaml.cs`, адаптивная бегущая строка, расширение тестов до 51).
- `4121ebf` — точная перемотка по одиночному клику на `SbProgress` без двойного сдвига + STA UI-тест (`52 / 52`).
- `ae5ec91` — множественное выделение треков в плейлисте (`Ctrl+Click`, `Shift+Click`, `Ctrl+A`), отображение счётчика выбранных треков в заголовке/подсказке и пакетное удаление (`Delete` / кнопка удаления) с корректным сохранением выделения и фокуса + тесты.
- `818c81b` — встроенный 5-полосный графический эквалайзер (`60`, `230`, `910`, `3.6k`, `14k` Гц) между панелью управления и плейлистом: реальный DSP на базе `NAudio` (`EqualizerSampleProvider` + `NAudioPlayerService` + мягкий лимитер), 8 пресетов + `Custom`, Bypass, сброс отдельной полосы двойным кликом и полный сброс в `Flat`, атомарная XML-персистентность `equalizerSettings.xml` + тесты.
- `350370f` — плавные дробные ползунки эквалайзера с безударным сглаживанием Gain в реальном времени и постоянный пункт `Custom` в списке пресетов.
- `e1d7155` — автоматическое сохранение и восстановление сессии (`sessionState.xml`, `PlaybackSession.RestoreTrack`, восстановление активного трека/позиции в `Paused`/`Stopped`, `Volume`, `Balance`, `IsShuffle`, `IsRepeat` + 14 тестов в `SessionRestoreTests.cs`, итого `85 / 85`).
- **Текущая фича (Keyboard Shortcuts & Multimedia Keys, спецификация `.scratch/keyboard-shortcuts/spec.md`):**
  - Добавлены `PlaybackSession.TogglePlayPause()` и команды `MainViewModel`: `TogglePlayPauseCommand`, `SeekForwardCommand` (+5 с), `SeekBackwardCommand` (−5 с), `VolumeUpCommand` (+5%), `VolumeDownCommand` (−5%), плюс мгновенная синхронизация `StatusText` при `SeekTo` на паузе.
  - В `MainWindow.xaml` добавлены `Window.InputBindings` для `Ctrl+O`, `MediaPlayPause`, `MediaNextTrack`, `MediaPreviousTrack`, `MediaStop`, `Ctrl+Up/Down/Left/Right` и подсказки горячих клавиш в `ToolTip`.
  - В `MainWindow.xaml.cs` реализована контекстная обработка `Window_PreviewKeyDown`: `Space` (Play/Pause везде кроме текстовых полей/меню/открытого `ComboBox`), `Left`/`Right` (±5 с, не мешая `VolumeSlider`/`BalanceSlider`/`ComboBox`), `Up`/`Down` (громкость ±5%, не мешая навигации `LbxTreks`, `ComboBox` и вертикальным ползункам эквалайзера), `Ctrl+Стрелки` (громкость и перемотка из любого элемента, включая `LbxTreks`), `Enter` в `LbxTreks` (запуск выбранного трека).
  - Добавлено 6 тестов в `KeyboardShortcutsTests.cs` (итого **91 / 91 тестов**).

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

### Приоритет 1 — Удобство использования (UX)
1. **Улучшение работы со списком треков:**
   - поиск/фильтрация по названию/исполнителю в плейлисте;
   - переупорядочивание треков (кнопки Вверх/Вниз или Drag&Drop внутри `ListBox`);
   - автопрокрутка `ListBox` (`ScrollIntoView`) к текущему играющему треку при переключении `Next`/`Previous`/`MediaEnded`.
2. **Сохранение геометрии окна:** опциональное сохранение размеров и положения главного окна (`Width`, `Height`, `Left`, `Top` с проверкой видимости на текущих мониторах).

### Приоритет 2 — Расширение функциональности плеера
3. **Режим повтора одного трека (`Repeat One`):** расширить `IsRepeat` до перечисления `RepeatMode { Off, All, One }` с визуальным индикатором.
4. **Отображение обложки альбома и расширенных тегов:** чтение встроенной обложки `TagLib.Tag.Pictures` и отображение миниатюры/альбома в шапке или всплывающей панели.
5. **Поддержка дополнительных форматов (`.wav`, `.flac`, `.m4a`):** расширить список поддерживаемых форматов в `TagLibTrackMetadataService` (единая точка истины) и фильтре `WpfDialogService` (с учётом возможностей `NAudio` `AudioFileReader`).

### Приоритет 3 — Архитектурная полировка и гигиена
6. **Структура каталогов:** перенести `MainWindow.xaml` в `Views/MainWindow.xaml` и переименовать папку `Imagies/` → `Images/` (с обновлением `Task_3.csproj` и URI ресурсов).
7. **Локализация и единообразие текстов:** привести все статусы (`Not playing...`, `No file selected...`) и сообщения к единому языку (русскому) через ресурсы.
8. **Повышение наблюдаемости ошибок:** добавить опциональное логирование исключений `MediaFailed` / I/O в файл в `%LocalAppData%\SimpleWinamp\logs\` для диагностики без навязчивых `MessageBox` при автопереходе по списку.
