# Task_3 (Simple Winamp WPF) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-13  
**Актуальный коммит кода:** `4121ebf` (`main`)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_3/` и `HW2_Shvaiko_V2/Task_3/Task_3.Tests/` (`Task_1` и `Task_2` эталонные, не изменяются)  
**Платформа:** WPF / .NET Framework 4.8 (`Task_3.csproj`, `Task_3.Tests.csproj`)  
**Статус сборки и тестов:** Debug и Release собираются без ошибок; **52 / 52 тестов пройдено** (`vstest.console.exe`).

---

## 1. Текущая архитектура (WPF MVVM)

```text
HW2_Shvaiko_V2/Task_3/
├── App.xaml / App.xaml.cs          # Composition Root (OnStartup/OnExit) + глобальные стили и TrackTemplate
├── MainWindow.xaml / .xaml.cs      # View-слой: привязки MVVM, UI-жесты (Drag&Drop, перемотка, бегущая строка)
├── Models/
│   ├── TrackItem.cs                # Доменная модель трека + DisplayTitle/DisplayHeader/ToolTipText/NormalizeMetadata
│   ├── PlayList.cs                 # Инкапсулированная коллекция треков (ReadOnlyObservableCollection<TrackItem>)
│   ├── PlaybackSession.cs          # Конечный автомат воспроизведения (Stopped/Playing/Paused, Shuffle, Repeat)
│   └── DurationFormatter.cs        # Форматирование длительности (mm:ss и hh:mm:ss для треков >= 1 часа)
├── Services/
│   ├── IAudioPlayerService.cs      # Контракт аудиодвижка (IDisposable, события MediaOpened/Ended/Failed/PositionChanged)
│   ├── WpfAudioPlayerService.cs    # Реализация на WPF MediaPlayer + DispatcherTimer (200 мс)
│   ├── IPlaylistStorageService.cs  # Контракт хранения плейлиста + PlaylistLoadResult
│   ├── XmlPlaylistStorageService.cs# Атомарный XML-адаптер (ArrayOfTrackItem), XXE-защита, фильтр отсутствующих файлов
│   ├── ITrackMetadataService.cs    # Контракт чтения аудиометаданных + IsSupportedAudioFile
│   ├── TagLibTrackMetadataService.cs# Фоновое чтение ID3/аудиосвойств через TagLib# (файлы и папки)
│   ├── IDialogService.cs           # Контракт диалогов выбора файлов/папок и уведомлений
│   └── WpfDialogService.cs         # WPF OpenFileDialog/SaveFileDialog + CommonOpenFileDialog + MessageBox
├── ViewModels/
│   ├── ViewModelBase.cs            # Базовый INotifyPropertyChanged (SetProperty)
│   ├── RelayCommand.cs             # RelayCommand (с проверкой CanExecute) и AsyncRelayCommand (защита от реентера)
│   └── MainViewModel.cs            # Координация UI, команд, жизненного цикла (IDisposable/Shutdown), поиска/перемотки
└── Task_3.Tests/
    ├── Fakes/TestServiceFakes.cs   # Фейки IAudioPlayerService, ITrackMetadataService, IPlaylistStorageService, IDialogService
    ├── PlayListTests.cs            # Индексация, DisplayNumber/DisplayHeader, NormalizeMetadata, снимки
    ├── PlaybackSessionTests.cs     # Переходы состояний, Pause/Stop, Shuffle-история, Repeat, HandleMediaFailed
    ├── MainViewModelTests.cs       # Команды, CanExecute, MediaFailed, Seek, XML-предупреждения, STA UI-тест клик-перемотки
    └── ServicesTests.cs            # Интеграционные тесты XmlPlaylistStorageService, TagLibTrackMetadataService, WpfAudioPlayerService, DurationFormatter
```

### Ключевые архитектурные инварианты и швы
- **Composition Root в `App.xaml.cs`:** `MainWindow` принимает готовый `MainViewModel` через конструктор и не зависит от `Task_3.Services` и `System.IO`.
- **Чистый автомат переходов (`PlaybackSession`):** вся логика выбора следующего/предыдущего трека, `Shuffle` (с ограниченной историей до 500 записей), `Repeat`, удаления текущего трека и восстановления после `MediaFailed` изолирована от WPF и тестируется детерминированно.
- **Защита коллекции (`PlayList`):** наружу отдаётся `ReadOnlyObservableCollection<TrackItem>`, что исключает изменение коллекции в обход переиндексации `Id`/`DisplayNumber` и `PlaybackSession`.
- **Управление жизненным циклом (`IDisposable` + `Shutdown`):** `MainViewModel` отменяет фоновые операции через `CancellationTokenSource`, отписывается от всех событий, освобождает `IAudioPlayerService` и идемпотентно сохраняет дефолтный плейлист через `Task.Run(...)` без риска deadlock UI-потока.
- **Контракт загрузки XML (`PlaylistLoadResult`):** разделяет отсутствие файла (`FileExists == false`), повреждённый XML (`InvalidDataException`) и отсутствующие на диске треки (`MissingTrackPaths`), позволяя тестировать сценарии без жёсткой привязки к реальным дискам.

---

## 2. Выполненный прогресс (история ключевых изменений)

- `f9eeb87` — исправлен запуск трека двойным кликом и нумерация с 1.
- `ca41921` — комплексный аудит и рефакторинг (все 5 этапов):
  - **Модели и аудиосервис:** 3 состояния (`PlaybackState`), `HandleMediaFailed`, `DurationFormatter`, `ReadOnlyObservableCollection`, защита `_disposed`, нормализация путей (`Path.GetFullPath` + `Uri.TryCreate`), clamping `Position`, поколение загрузок (`_loadGeneration`/`_isOpening`), повторное применение `Volume`/`Balance`.
  - **XML и метаданные:** атомарная запись через `.tmp`, `XmlReaderSettings` (`DtdProcessing.Prohibit`, `XmlResolver = null`), фильтрация отсутствующих на диске треков с предупреждением о неподключённом диске, null-safe TagLib#, `FilterIndex = 1` и `DefaultExt = ".xml"` в диалогах, починена битая ссылка `02 Joga.mp3` в `Task_3.csproj`.
  - **ViewModel и команды:** `IDisposable`, `CancellationTokenSource`, `CanExecute` на всех командах, перезагрузка трека при повторном `Play` после ошибки, защита от гонки `InitializeAsync` с действиями пользователя, защита `EndSeek` при смене трека во время drag.
  - **View и XAML:** перенос Composition Root в `App.xaml.cs`, удаление дискового I/O из `DragOver`, замена 5 `EventTrigger` на один `DataTrigger` по `IsPaused`, исправленная адаптивная бегущая строка (`ClipToBounds="True"`, прокрутка справа налево, `ToolTip`), `TextTrimming` + `ToolTip` в `TrackTemplate`, перестройка верхнего и нижнего баров на `Grid` без overflow и обрезки счётчика треков, засечка центра и сброс баланса двойным кликом.
  - **Тесты:** покрытие расширено с 30 до 51 теста (добавлен `ServicesTests.cs`).
- `4121ebf` — точная перемотка по одиночному клику на `SbProgress`:
  - `IsMoveToPointEnabled="True"` + `Background="Transparent"` на `SbProgress`.
  - `PreviewMouseLeftButtonDown` с `handledEventsToo: true`: используется уже вычисленное `Slider` значение `SbProgress.Value` без повторного `Track.ValueFromPoint` (устранён двойной сдвиг) + резервный прямой расчёт `TryCalculateExactTrackValue`; мгновенный `SeekTo` на `MouseDown` исключает гонку с 200-мс таймером; клик по `Thumb` сохраняет плавное перетаскивание без рывков звука.
  - Добавлен STA UI-тест `MainWindow_ProgressSliderTrackClick_SeeksImmediatelyOnMouseDown` (итого **52 / 52 тестов**).

---

## 3. Команды сборки и проверки

```powershell
$vs = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools"
& "$vs\MSBuild\Current\Bin\MSBuild.exe" "HW2_Shvaiko_V2\Task_3\Task_3.Tests\Task_3.Tests.csproj" /p:Configuration=Debug /t:Rebuild /nologo /v:minimal
& "$vs\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe" "HW2_Shvaiko_V2\Task_3\Task_3.Tests\bin\Debug\Task_3.Tests.dll" --nologo
```

---

## 4. Следующие шаги (Backlog)

### Приоритет 1 — Удобство использования (UX)
1. **Сохранение пользовательских настроек между запусками:** сохранять и восстанавливать `Volume`, `Balance`, `IsShuffle`, `IsRepeat` и размеры/позицию окна (в отдельном лёгком сервисе `IUserSettingsService`, например JSON/XML рядом с `playListSave.xml` в `%LocalAppData%\SimpleWinamp\`).
2. **Горячие клавиши и мультимедиа-клавиши:** `Space` (Play/Pause), `Delete` (удалить выбранный трек), `Ctrl+O` (добавить файлы), `MediaPlayPause` / `MediaNextTrack` / `MediaPreviousTrack` / `MediaStop`, стрелки для громкости и перемотки ±5 с.
3. **Улучшение работы со списком треков:**
   - поиск/фильтрация по названию/исполнителю в плейлисте;
   - переупорядочивание треков (кнопки Вверх/Вниз или Drag&Drop внутри `ListBox`);
   - автопрокрутка `ListBox` (`ScrollIntoView`) к текущему играющему треку при переключении `Next`/`Previous`/`MediaEnded`.

### Приоритет 2 — Расширение функциональности плеера
4. **Режим повтора одного трека (`Repeat One`):** расширить `IsRepeat` до перечисления `RepeatMode { Off, All, One }` с визуальным индикатором.
5. **Отображение обложки альбома и расширенных тегов:** чтение встроенной обложки `TagLib.Tag.Pictures` и отображение миниатюры/альбома в шапке или всплывающей панели.
6. **Поддержка дополнительных форматов (`.wav`, `.wma`, `.m4a`):** расширить список поддерживаемых форматов в `TagLibTrackMetadataService` (единая точка истины) и фильтре `WpfDialogService`.

### Приоритет 3 — Архитектурная полировка и гигиена
7. **Структура каталогов:** перенести `MainWindow.xaml` в `Views/MainWindow.xaml` и переименовать папку `Imagies/` → `Images/` (с обновлением `Task_3.csproj` и URI ресурсов).
8. **Локализация и единообразие текстов:** привести все статусы (`Not playing...`, `No file selected...`) и сообщения к единому языку (русскому) через ресурсы.
9. **Повышение наблюдаемости ошибок:** добавить опциональное логирование исключений `MediaFailed` / I/O в файл в `%LocalAppData%\SimpleWinamp\logs\` для диагностики без навязчивых `MessageBox` при автопереходе по списку.
