# Task_3 (Simple Winamp WPF) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-19  
**Актуальная версия приложения:** `0.15.1-beta.1` (SemVer 2.0.0, единый источник — `HW2_Shvaiko_V2/Task_3/Properties/AssemblyInfo.cs`)  
**Актуальный коммит кода:** `3412db1` (`main`, `v0.15.1-beta.1` — предрелизный hardening-проход перед `1.0.0`)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_3/` и `HW2_Shvaiko_V2/Task_3/Task_3.Tests/` (`Task_1` и `Task_2` эталонные, не изменяются)  
**Платформа:** WPF / .NET Framework 4.8 (`Task_3.csproj`, `Task_3.Tests.csproj`), пакеты `NAudio 1.10.0`, `taglib-sharp 2.1.0`, `WindowsAPICodePack 1.1.0`  
**Статус сборки и тестов:** Debug и Release пересобираются с 0 ошибками и 0 предупреждениями; **182 / 182 тестов пройдено** (`vstest.console.exe` в Debug и Release).

---

## 1. Текущая архитектура (WPF MVVM)

```text
HW2_Shvaiko_V2/Task_3/
├── App.xaml / App.xaml.cs                  # Composition Root (OnStartup/OnExit) + глобальные стили (DynamicResource), TrackTemplate и стартовый словарь темы
├── Images/                                 # Иконки и графика UI (подключаются через /Task_3;component/Images/...)
├── Themes/
│   ├── LightTheme.xaml                     # Словарь ресурсов светлой темы (семантические кисти)
│   └── DarkWinampTheme.xaml                # Словарь ресурсов классической тёмной темы Winamp (графитовый корпус, зелёный LCD-дисплей, металлическая подложка под PNG-иконки)
├── Properties/
│   ├── AssemblyInfo.cs                     # Единый источник версии SemVer 2.0.0 (`0.15.1-beta.1`): синхронизация AssemblyVersion / AssemblyFileVersion / AssemblyInformationalVersion + Product/Title = "Simple Winamp" + InternalsVisibleTo("Task_3.Tests")
│   └── Resources.resx / .Designer.cs       # Единые русскоязычные строковые ресурсы статусов, заголовков, трея, глобальных клавиш, кроссфейда, редактора тегов, таймера сна, пресетов EQ, визуализатора и диалогов
├── Views/
│   ├── MainWindow.xaml / .xaml.cs          # View-слой (Task_3.Views): привязки MVVM (`Title="{Binding WindowTitle}"`), динамические темы, мини-режим Window Shade (`Ctrl+M`), таймер сна (`BtnSleepTimer`), меню трея/глобальных клавиш/Soft Fade/Crossfade (`BtnTrayOptions`), контекстное меню плейлиста и редактор тегов (`F2`, `TrackDetailsPopup`), LCD-визуализатор спектра/осциллографа (ЛКМ — цикл 4 режимов, ПКМ — выбор режима и стиля пиков)
│   ├── TagEditorWindow.xaml / .xaml.cs     # Модальное окно редактирования тегов трека (название, исполнитель, альбом, год, жанр) с валидацией и поддержкой светлой/тёмной темы Winamp
│   ├── InputPromptWindow.xaml / .xaml.cs   # Универсальное компактное темизированное окно ввода с живой валидацией (таймер сна и сохранение пресетов EQ)
│   ├── SpectrumVisualizerControl.cs        # Лёгкий FrameworkElement-визуализатор (20 лог-полос FFT, осциллограф с zero-crossing, L/R уровни, стили Classic / GradientPeaks / Fire), рисует в DrawingContext замороженными кистями с плавным затуханием
│   └── ThemeManager.cs                     # Переключение MergedDictionaries (LightTheme.xaml / DarkWinampTheme.xaml) в реальном времени
├── Models/
│   ├── AppTheme.cs                         # Перечисление тем оформления (`Light`, `Dark`)
│   ├── AudioFadePresets.cs                 # Пресеты длительности Soft Fade (`0 / 250 / 500 / 1000 мс`) и нормализация
│   ├── CrossfadePresets.cs                 # Пресеты длительности Dual-Deck Crossfade (`0 / 2 / 4 / 6 / 8 / 12 с`) и нормализация
│   ├── SleepTimerAction.cs / SleepTimerMode.cs # Действия (`Pause`, `Stop`, `Exit`) и режимы (`Off`, `Countdown`, `AfterCurrentTrack`) таймера сна
│   ├── GlobalHotkeyAction.cs / GlobalHotkeyBinding.cs / GlobalHotkeyRegistrationResult.cs # Действия, 12 дефолтных Win32-привязок (4 медиа-клавиши + 8 Ctrl+Alt сочетаний) и сводка регистрации глобальных клавиш
│   ├── VisualizerMode.cs / VisualizerStyle.cs # Режимы (`SpectrumAndLevel`, `Oscilloscope`, `LevelOnly`, `Off`) и стили пиков (`Classic`, `GradientPeaks`, `Fire`)
│   ├── AudioSpectrumSnapshot.cs            # Неизменяемый снимок 20 полос FFT, 128 точек волны осциллографа и стереоуровней L/R (`Empty` при простое)
│   ├── TrayIconState.cs                    # Неизменяемый снимок состояния системного трея + форматирование/усечение подсказки (<= 63 симв.) и текста уведомлений о треках
│   ├── TrackItem.cs                        # Доменная модель трека + Year/Genre, INotifyPropertyChanged для метаданных, ApplyEditedTags, DisplayTitle/DisplayHeader/ToolTipText/NormalizeMetadata
│   ├── TrackDetails.cs                     # Неизменяемый DTO расширенных тегов и встроенной обложки альбома (загружается по требованию)
│   ├── TrackTagEditData.cs                 # Неизменяемый DTO редактируемых тегов трека + валидация года (`1..9999`) и нормализация списков значений
│   ├── PlayList.cs                         # Инкапсулированная коллекция треков (ReadOnlyObservableCollection<TrackItem>) + пакетное удаление, переупорядочивание, сортировка (`PlaylistSortField`), инверсия (`Reverse`) и поиск/удаление дубликатов
│   ├── PlaybackSession.cs                  # Конечный автомат воспроизведения (Stopped/Playing/Paused, Shuffle, RepeatMode { Off, All, One }, RestoreTrack, TogglePlayPause, RemoveDuplicates, GetAutoAdvanceCandidates/CommitAutoAdvance)
│   ├── WindowBounds.cs                     # Сериализуемая геометрия окна + валидация видимости на мониторах (ConstrainToScreen)
│   ├── SessionState.cs                     # Сериализуемая модель состояния сессии (трек, индекс, позиция, RestorePaused, Volume, IsMuted, Balance, Shuffle, RepeatMode, WindowBounds, Theme, IsCompactMode, VisualizerMode, VisualizerStyle, MinimizeToTray, ShowTrackNotifications, GlobalHotkeysEnabled, FadeDurationMs, CrossfadeDurationSeconds, SleepTimerDefaultAction)
│   ├── EqualizerBandDefinition.cs          # Спецификация 5 полос эквалайзера (60, 230, 910, 3.6k, 14k Гц) и нормализация dB
│   ├── EqualizerPresets.cs                 # Каталог 8 встроенных пресетов + постоянный режим Custom + проверка зарезервированных имён (`IsReservedPresetName`)
│   ├── EqualizerSettings.cs                # Сериализуемая модель настроек эквалайзера (`IsEnabled`, `PresetName`, `BandGains`, `UserPresets` — `EqualizerUserPreset`)
│   └── DurationFormatter.cs                # Форматирование и парсинг длительности (mm:ss и hh:mm:ss для треков >= 1 часа)
├── Services/
│   ├── IAppVersionProvider.cs              # Контракт чтения отображаемой SemVer-версии приложения (`DisplayVersion`)
│   ├── AssemblyAppVersionProvider.cs       # Чтение и нормализация версии сборки (`AssemblyInformationalVersion` -> `AssemblyFileVersion` -> `AssemblyName.Version`, снятие `+build` и ведущей `v`)
│   ├── IAudioPlayerService.cs              # Контракт аудиодвижка (IDisposable, громкость, баланс, эквалайзер, `FadeDurationMs`, `FadeOut`, `SupportsCrossfade`, `TryCrossfadeTo`, `GetSpectrumSnapshot`, события MediaOpened/Ended/Failed/PositionChanged)
│   ├── DeckEnvelopeSampleProvider.cs       # Пофреймовая равномощностная огибающая деки (`cos`/`sin`) для Dual-Deck Crossfade с автозавершением уходящего потока
│   ├── DualDeckMixerSampleProvider.cs      # Единый двухдековый микшер (`MixingSampleProvider` 44.1 кГц стерео + `MonoToStereoSampleProvider` + `WdlResamplingSampleProvider`) с безопасным освобождением уходящей деки вне аудиопотока
│   ├── EqualizerSampleProvider.cs          # DSP-конвейер реального времени (5-полосный BiQuad PeakingEQ, плавное сглаживание Gain, пофреймовая огибающая Soft Fade, мягкий лимитер, Volume/Balance)
│   ├── AudioAnalyzerSampleProvider.cs      # Post-EQ потоковый анализатор (кольцевой буфер 1024 без аллокаций на аудиопотоке, FFT с окном Ханна, 20 лог-полос 40 Гц – 16 кГц, 128-точечный zero-crossing осциллограф и L/R пики по запросу UI)
│   ├── NAudioPlayerService.cs              # Активная реализация аудиодвижка (AudioFileReader -> AudioFormatNormalizer -> DeckEnvelopeSampleProvider -> DualDeckMixerSampleProvider -> EqualizerSampleProvider -> AudioAnalyzerSampleProvider -> WaveOutEvent + Soft Fade + Dual-Deck Crossfade + DispatcherTimer 200 мс)
│   ├── WpfAudioPlayerService.cs            # Резервная реализация на WPF MediaPlayer (сохранена для совместимости и тестов)
│   ├── IPlaylistStorageService.cs          # Контракт хранения плейлиста (IsSupportedPlaylistFile) + PlaylistLoadResult
│   ├── M3uPlaylistCodec.cs                 # Кодек чтения/записи M3U/M3U8 (#EXTM3U, #EXTINF, относительные пути, file:// URI, UTF-8/ANSI)
│   ├── XmlPlaylistStorageService.cs        # Атомарный адаптер плейлистов (XML ArrayOfTrackItem + M3U/M3U8), XXE-защита, фильтр отсутствующих файлов
│   ├── IEqualizerSettingsService.cs        # Контракт хранения настроек эквалайзера + EqualizerSettingsLoadResult
│   ├── XmlEqualizerSettingsService.cs      # Атомарный XML-адаптер (%LocalAppData%\SimpleWinamp\equalizerSettings.xml), XXE-защита
│   ├── ISessionStateService.cs             # Контракт хранения состояния сессии + SessionStateLoadResult
│   ├── XmlSessionStateService.cs           # Атомарный XML-адаптер (%LocalAppData%\SimpleWinamp\sessionState.xml), XXE-защита
│   ├── IErrorLogService.cs                 # Контракт опционального диагностического логирования ошибок
│   ├── FileErrorLogService.cs              # Потокобезопасный файловый логгер (%LocalAppData%\SimpleWinamp\logs\simplewinamp-YYYY-MM-DD.log)
│   ├── ITrackMetadataService.cs            # Контракт чтения и записи аудиометаданных (`SaveTrackTagsAsync`), обложек (`LoadTrackDetailsAsync`) + `IsSupportedAudioFile`
│   ├── TagLibTrackMetadataService.cs       # Единая точка истины поддерживаемых форматов (.mp3, .wav, .flac, .m4a), фоновое чтение и запись тегов и чтение встроенных обложек через TagLib#
│   ├── ITrayIconService.cs                 # Контракт системного трея (обновление состояния, всплывающие уведомления о треках, события управления окном/воспроизведением)
│   ├── WinFormsTrayIconService.cs          # Адаптер системного трея на базе встроенного System.Windows.Forms.NotifyIcon + ContextMenuStrip (songplaylist.ico, без внешних NuGet)
│   ├── IGlobalHotkeyService.cs             # Контракт глобальных системных горячих клавиш (включение/выключение, сводка конфликтов, событие нажатия)
│   ├── Win32GlobalHotkeyService.cs         # Реализация Win32 `RegisterHotKey`/`UnregisterHotKey` со скрытым окном `HWND_MESSAGE` (`HwndSource`) на UI-потоке и независимой регистрацией каждой клавиши
│   ├── IDialogService.cs                   # Контракт диалогов выбора файлов/папок, редактора тегов (`EditTrackTags`), текстового ввода (`PromptText`) и уведомлений
│   └── WpfDialogService.cs                 # WPF OpenFileDialog/SaveFileDialog (фильтр из TagLibTrackMetadataService) + CommonOpenFileDialog + TagEditorWindow + InputPromptWindow + MessageBox (строки из Resources)
├── ViewModels/
│   ├── ViewModelBase.cs                    # Базовый INotifyPropertyChanged (SetProperty)
│   ├── RelayCommand.cs                     # RelayCommand (с проверкой CanExecute) и AsyncRelayCommand (защита от реентера + `ExecuteAsync`)
│   ├── EqualizerBandViewModel.cs           # ViewModel одной полосы эквалайзера (GainDb, FormattedGain, ResetBandCommand)
│   ├── EqualizerViewModel.cs               # ViewModel панели эквалайзера (IsExpanded, IsEnabled, PresetNames, UserPresets, Custom, SavePresetCommand, DeletePresetCommand, ResetCommand)
│   ├── InputPromptViewModel.cs             # ViewModel универсального диалога текстового ввода с живой валидацией
│   ├── TagEditorViewModel.cs               # ViewModel модального редактора тегов с онлайн-валидацией года и нормализацией результата
│   └── MainViewModel.cs                    # Координация UI, команд, поиска/фильтрации, переупорядочивания, автопрокрутки, мультивыделения, редактирования тегов с разблокировкой активного файла, Soft Fade, Dual-Deck Crossfade, таймера сна, системного трея, глобальных клавиш, визуализатора, восстановления сессии и тихого автопропуска битых треков
└── Task_3.Tests/
    ├── Fakes/TestServiceFakes.cs           # Фейки IAudioPlayerService, ITrackMetadataService, IPlaylistStorageService, IDialogService, IEqualizerSettingsService, ISessionStateService, IErrorLogService, IAppVersionProvider, ITrayIconService, IGlobalHotkeyService
    ├── PlayListTests.cs                    # Индексация, пакетное удаление, DisplayNumber/DisplayHeader, NormalizeMetadata, снимки
    ├── PlaybackSessionTests.cs             # Переходы состояний, Pause/Stop, Shuffle-история, Repeat, пакетное удаление, HandleMediaFailed
    ├── MainViewModelTests.cs               # Команды, CanExecute, MediaFailed, Seek, мультивыделение, XML-предупреждения, STA UI-тесты
    ├── ServicesTests.cs                    # Интеграционные тесты XmlPlaylistStorageService, TagLibTrackMetadataService, WpfAudioPlayerService, DurationFormatter
    ├── EqualizerTests.cs                   # DSP-тесты EqualizerSampleProvider, XmlEqualizerSettingsService, NAudioPlayerService, EqualizerViewModel, STA UI-тест эквалайзера
    ├── SessionRestoreTests.cs              # Тесты SessionState, XmlSessionStateService, PlaybackSession.RestoreTrack, MainViewModel restore/shutdown, NAudio seek-before-play, STA UI-тест восстановления сессии
    ├── KeyboardShortcutsTests.cs           # Тесты TogglePlayPause, перемотки ±5 с, громкости ±5%, Window.InputBindings, медиа-клавиш и контекстного PreviewKeyDown (STA UI)
    ├── PlaylistUxAndWindowGeometryTests.cs # Тесты поиска/фильтрации, переупорядочивания (кнопки + Drag&Drop), автопрокрутки ScrollIntoView и сохранения/валидации WindowBounds (unit + STA UI)
    ├── PlaylistSortAndDedupTests.cs        # Тесты сортировки (Title/Artist/Album/Duration/Path), Reverse, удаления дубликатов по каноническому пути (с бесшовным переносом CurrentTrack) и STA UI-меню PlaylistActionsMenu
    ├── HygieneAndObservabilityTests.cs     # Тесты FileErrorLogService, тихого пропуска битых треков при автопереходе, логирования I/O, локализованных ресурсов и загрузки Views/MainWindow + /Images/
    ├── PlayerFeaturesTests.cs              # Тесты RepeatMode (Off/All/One + legacy XML), форматов .mp3/.wav/.flac/.m4a (включая реальный WAV + NAudio), обложки альбома и расширенных тегов (unit + STA UI)
    ├── MuteAndModeShortcutsTests.cs        # Тесты Mute (сохранение громкости, автоснятие, персистентность IsMuted, BtnMute), аппаратной клавиши VolumeMute и контекстных клавиш M/R/S (unit + STA UI)
    ├── M3uPlaylistTests.cs                 # Тесты DurationFormatter.TryParse, M3U/M3U8 save/load (относительные пути, #EXTINF, file://, ANSI), Drag&Drop плейлистов и фильтров диалогов
    ├── AppVersioningTests.cs               # Тесты синхронизации SemVer-атрибутов сборки `Task_3`, нормализации/фолбэков `AssemblyAppVersionProvider`, `MainViewModel.WindowTitle` и STA UI-привязки заголовка окна
    ├── AudioFadeTests.cs                   # Тесты пофреймовой DSP-огибающей Soft Fade (fade-in/out/reversal/cancel), персистентности FadeDurationMs (+ legacy XML), MainViewModel и STA UI-меню пресетов
    ├── CrossfadeTests.cs                   # Тесты равномощностной кривой sin/cos, DualDeckMixerSampleProvider (ресемплинг 22.05 кГц моно + 48 кГц стерео -> 44.1 кГц стерео, автоудаление уходящей деки), реального NAudioPlayerService на разноформатных WAV (включая разблокировку файлов), автокроссфейда MainViewModel и STA UI-меню MenuCrossfade
    ├── EqualizerUserPresetsTests.cs        # Тесты сохранения/перезаписи/удаления пользовательских пресетов EQ без скачка звука, защиты встроенных имён, XML round-trip и STA UI-кнопок в EqualizerBody
    ├── SleepTimerTests.cs                  # Тесты обратного отсчёта, 3-секундного pre-fade, действий Pause/Stop/Exit, режима «После текущего трека» с подавлением Repeat, InputPromptWindow и STA UI `BtnSleepTimer`
    ├── SpectrumVisualizerTests.cs          # Тесты FFT-разделения частот/баланса/громкости/Reset, персистентности VisualizerMode (включая legacy XML), 4-режимного цикла, плавного затухания контрола и STA UI-размещения/кликов
    ├── VisualizerStylesTests.cs            # Тесты zero-crossing осциллографа, персистентности Oscilloscope и VisualizerStyle (+ legacy XML), затухания волны и ПКМ-меню VisualizerContextMenu в STA UI
    ├── SystemTrayTests.cs                  # Тесты персистентности MinimizeToTray/ShowTrackNotifications (включая legacy XML), усечения подсказки 63 симв. и WinFormsTrayIconService, синхронизации/событий трея, уведомлений о смене трека и STA UI-сворачивания/восстановления/выхода с сохранением WindowBounds
    ├── GlobalHotkeysTests.cs               # Тесты персистентности GlobalHotkeysEnabled (+ legacy XML), Win32GlobalHotkeyService (12 привязок, частичные конфликты, WM_HOTKEY, снятие регистрации, live Win32 STA smoke), маршрутизации всех 8 действий в MainViewModel и STA UI-меню/Ctrl+Alt+W
    ├── TagEditorTests.cs                   # Тесты TrackItem/TagEditorViewModel, реальной записи/чтения тегов TagLib# на MP3, обновления дубликатов/поиска/подсказки трея, разблокировки и переоткрытия активного трека (включая реальный NAudioPlayerService) и STA UI-диалога/меню/F2
    ├── PreReleaseHardeningTests.cs         # Регрессионные тесты hardening-прохода v0.15.1-beta.1 (ранний Shutdown, merge пользовательских пресетов EQ, отмена/EOF при pre-fade таймера сна, NaN-фильтрация EQ, ReleaseInactiveFileLocks, multi-artist TagLib#, Shuffle skip без загрязнения истории, битые XML/M3U, Reset-батчинг, тёмная тема и Window Shade)
    └── ThemeAndWindowShadeTests.cs         # Тесты персистентности Theme/IsCompactMode (включая legacy XML), ранних правок, живого переключения Light/Dark Winamp, сжатия/разворачивания Window Shade и сохранения развёрнутой высоты (unit + STA UI)
```

### Ключевые архитектурные инварианты и швы
- **Composition Root в `App.xaml.cs`:** `Task_3.Views.MainWindow` принимает готовый `MainViewModel` через конструктор и не зависит от `Task_3.Services`, `System.Windows.Forms` и `System.IO`. В продакшене подключены `NAudioPlayerService`, `XmlPlaylistStorageService`, `XmlEqualizerSettingsService`, `XmlSessionStateService`, `FileErrorLogService`, `TagLibTrackMetadataService`, `WpfDialogService`, `AssemblyAppVersionProvider`, `WinFormsTrayIconService`, `Win32GlobalHotkeyService`.
- **Версионирование SemVer 2.0.0 и политика коммитов (`AGENTS.md` + `.scratch/app-versioning/spec.md`):** единый источник версии — `HW2_Shvaiko_V2/Task_3/Properties/AssemblyInfo.cs` (`0.MINOR.PATCH-beta.N`, сейчас `0.15.1-beta.1`, отображается в заголовке окна как `Simple Winamp — v0.15.1-beta.1`). Перед каждым коммитом с изменениями продакшн-кода `Task_3` синхронно обновляются все три атрибута (`AssemblyVersion`, `AssemblyFileVersion`, `AssemblyInformationalVersion`): `feat` → `0.(MINOR+1).0-beta.1`, `fix` → `0.MINOR.(PATCH+1)-beta.1`, `refactor`/`perf` → `0.MINOR.PATCH-beta.(N+1)`; `docs`/`test`/`chore` без правок продакшн-кода версию не меняют. Инвариант синхронности контролируется тестом `Task3Assembly_MetadataAndSemVerAttributes_AreValidAndSynchronized`.
- **Чистый автомат переходов (`PlaybackSession`):** вся логика выбора следующего/предыдущего трека, `Shuffle` (с ограниченной историей до 500 записей), `RepeatMode { Off, All, One }`, пакетного удаления треков, восстановления после `MediaFailed`, `RestoreTrack(track, paused)` и `TogglePlayPause` изолирована от WPF и тестируется детерминированно.
- **Защита коллекции (`PlayList`) и проекция поиска (`FilteredTracks`):** наружу отдаётся `ReadOnlyObservableCollection<TrackItem>`, что исключает изменение коллекции в обход переиндексации `Id`/`DisplayNumber` и `PlaybackSession`. Поиск работает поверх отдельной thread-safe проекции `FilteredTracks` (по названию, исполнителю, альбому, жанру и имени файла), не затрагивая основной список треков и не прерывая воспроизведение.
- **Единые точки истины форматов, атомарная персистентность и локализация:** поддерживаемые аудиоформаты (`.mp3`, `.wav`, `.flac`, `.m4a`) заданы в `TagLibTrackMetadataService.SupportedExtensions`, а форматы плейлистов (`.xml`, `.m3u`, `.m3u8`) — в `XmlPlaylistStorageService.SupportedExtensions` + `M3uPlaylistCodec`. Все три дефолтных XML-хранилища (`playListSave.xml`, `equalizerSettings.xml`, `sessionState.xml`) лежат в `%LocalAppData%\SimpleWinamp\`, пишут через `.tmp` + `File.Replace` и запрещают DTD/XXE. Пользовательские тексты статусов и диалогов централизованы в `Properties\Resources.resx` на русском языке.
- **Ленивая загрузка обложек и управление Mute:** встроенные обложки альбомов (`TagLib.Tag.Pictures`) и расширенные теги (`TrackDetails`) читаются асинхронно по требованию только для активного трека с отменой устаревших задач и кэшированием при `Repeat One`; `MainViewModel` хранит логическую громкость отдельно от `IsMuted`, обнуляя `IAudioPlayerService.Volume` при Mute и автоматически снимая Mute при увеличении громкости.
- **Наблюдаемость ошибок и устойчивость автоперехода:** все события `MediaFailed`, ошибки I/O и чтения метаданных пишутся через опциональный `IErrorLogService` в `%LocalAppData%\SimpleWinamp\logs\`; при автопереходе (`MediaEnded`) битые треки пропускаются без блокирующих `MessageBox` (с защитой от зацикливания при `Repeat`), тогда как ручной запуск неисправного файла по-прежнему предупреждает пользователя.
- **Клавиатурная и мультимедийная маршрутизация (`Views/MainWindow`):** глобальные комбинации (`Ctrl+O`, `Ctrl+A`, `Ctrl+T`, `Ctrl+M`, `Delete`, `MediaPlayPause`/`MediaNextTrack`/`MediaPreviousTrack`/`MediaStop`/`VolumeMute`, `Ctrl+Стрелки`) объявлены в `Window.InputBindings`, а контекстные клавиши (`Ctrl+F`, `Esc` в поиске, `Alt+↑`/`Alt+↓`, `Space`, `M`/`R`/`S`, `F2`, `Enter` в плейлисте, стрелки перемотки ±5 с и громкости ±5%) перехватываются в `Window_PreviewKeyDown` с защитой фокуса.
- **Аудиоанализатор без аллокаций на аудиопотоке (`AudioAnalyzerSampleProvider` + `SpectrumVisualizerControl`):** захват в кольцевой буфер `1024` и расчёт L/R пиков выполняются после `EqualizerSampleProvider` (post-EQ, post-Volume/Mute, post-Balance, post-Soft-Fade), а 1024-точечный FFT с окном Ханна и 128-точечный zero-crossing срез осциллографа считаются строго по запросу UI-таймера (~30 FPS), который полностью останавливается при паузе/остановке после плавного затухания, при минимизации/скрытии в трей и в режиме `VisualizerMode.Off`.
- **Бесшовный Soft Fade и Таймер сна (`EqualizerSampleProvider` + `NAudioPlayerService` + `MainViewModel`):** пофреймовая огибающая `FadeGain` с целочисленным счётчиком фреймов исключает щелчки при `Play`/`Pause`/`Stop`/переключении треков и переиспользуется 3-секундным pre-fade таймера сна; отсчёт таймера сна (`Countdown` / `AfterCurrentTrack`) управляется детерминированным тиком `TickSleepTimer` без фоновых потоков и сбрасывается при перезапуске (при сохранении действия по умолчанию в `sessionState.xml`).
- **Глобальные системные горячие клавиши (`IGlobalHotkeyService` + `Win32GlobalHotkeyService`):** opt-in (`GlobalHotkeysEnabled = false` по умолчанию) регистрация 12 раскладко-независимых клавиш (4 аппаратных медиа-клавиши + 8 `Ctrl+Alt` сочетаний, без перехвата системной громкости Windows) через Win32 `RegisterHotKey`/`UnregisterHotKey` и ленивое скрытое окно `HWND_MESSAGE` (`HwndSource`) прямо на WPF UI-потоке; каждая клавиша регистрируется независимо с логированием конфликтов и полным освобождением при выключении/`Dispose`.
- **Dual-Deck Crossfade с ресемплингом (`DualDeckMixerSampleProvider` + `DeckEnvelopeSampleProvider` + `NAudioPlayerService`):** единый выходной микшер `44100 Hz, 2ch IEEE float` (`MixingSampleProvider` + `MonoToStereoSampleProvider` + `WdlResamplingSampleProvider`) до мастер-эквалайзера и визуализатора обеспечивает наложение двух треков любого формата по равномощностной кривой (`cos`/`sin`) без переоткрытия `WaveOutEvent`, автоматическое освобождение уходящей деки вне аудиопотока, тихий пропуск битых кандидатов без обрыва играющего трека и совместимость с паузой, перемоткой, таймером сна и редактором тегов.

---

## 2. Выполненный прогресс (история ключевых изменений)

- `f9eeb87` — исправлен запуск трека двойным кликом и нумерация с 1.
- `ca41921` — комплексный аудит и рефакторинг (3 состояния `PlaybackState`, `DurationFormatter`, `ReadOnlyObservableCollection`, атомарный XML + XXE-защита + фильтр отсутствующих треков, `IDisposable`/`CancellationTokenSource`, перенос Composition Root в `App.xaml.cs`, адаптивная бегущая строка, расширение тестов до 51).
- `4121ebf` — точная перемотка по одиночному клику на `SbProgress` без двойного сдвига + STA UI-тест (`52 / 52`).
- `ae5ec91` — множественное выделение треков в плейлисте (`Ctrl+Click`, `Shift+Click`, `Ctrl+A`), отображение счётчика выбранных треков и пакетное удаление (`Delete` / кнопка удаления).
- `818c81b` — встроенный 5-полосный графический эквалайзер (`60`, `230`, `910`, `3.6k`, `14k` Гц) на базе `NAudio` (`EqualizerSampleProvider` + `NAudioPlayerService` + мягкий лимитер), 8 пресетов + `Custom`, Bypass, сохранение `equalizerSettings.xml`.
- `350370f` — плавные дробные ползунки эквалайзера с безударным сглаживанием Gain и постоянный пункт `Custom` в списке пресетов.
- `e1d7155` — автоматическое сохранение и восстановление сессии (`sessionState.xml`, `PlaybackSession.RestoreTrack`, восстановление трека/позиции в `Paused`/`Stopped`, `Volume`, `Balance`, `IsShuffle`, `IsRepeat`, итого `85 / 85`).
- `3ffd0cf` — горячие клавиши и мультимедиа-клавиши (`TogglePlayPause`, `Space`, `Enter`, `Ctrl+O`, `Media*`, стрелки перемотки ±5 с и громкости ±5%, итого `91 / 91`).
- `57c5c98` — Приоритет 1 (UX): поиск/фильтрация плейлиста (`Ctrl+F`, `Esc`), переупорядочивание треков (`▲`/`▼`, `Alt+↑`/`Alt+↓`, внутренний Drag&Drop), автопрокрутка `ScrollIntoView` и сохранение/валидация геометрии окна (`WindowBounds`, итого `101 / 101`).
- `325c6fa` — Приоритет 3 (Архитектурная полировка и гигиена, спецификация `.scratch/hygiene-and-observability/spec.md`):
  - Перенос `MainWindow.xaml`/`.xaml.cs` в `Views/` (`Task_3.Views`) и переименование `Imagies/` → `Images/` с компонентными pack-URI `/Task_3;component/Images/...`.
  - Унификация всех статусов и диалогов на русском языке через `Properties\Resources.resx` (`"Воспроизведение остановлено"`, `"Файл не выбран"`, русские фильтры `OpenFileDialog`).
  - Добавлен опциональный файловый логгер `IErrorLogService` / `FileErrorLogService` (`%LocalAppData%\SimpleWinamp\logs\`) и тихий пропуск битых треков при автопереходе (`MediaEnded`) без навязчивых `MessageBox`.
  - Добавлено 4 теста в `HygieneAndObservabilityTests.cs` (итого **105 / 105 тестов**).
- `ce8c6d9` — Приоритет 2 (Расширение функциональности плеера, спецификация `.scratch/player-features/spec.md`):
  - **Режим повтора одного трека (`RepeatMode { Off, All, One }`):** циклическое переключение `CycleRepeatMode`, приоритет `Repeat One` над `Shuffle` при автозавершении, обратно совместимая XML-сериализация в `SessionState` (`<IsRepeat>` + `<RepeatMode>`), 3-позиционная кнопка `BtnRepeatMode` с бейджем `1` и локализованными подписями/подсказками.
  - **Обложка альбома и расширенные теги (`Year`, `Genre`, `Album`):** расширена модель `TrackItem`, добавлен DTO `TrackDetails` и асинхронный `ITrackMetadataService.LoadTrackDetailsAsync` с отменой устаревших загрузок и защитой от битых изображений; в шапке `MainWindow` добавлена кликабельная миниатюра обложки (`BtnCoverArt`), строка метаданных (`TxbTrackSubtitle`) и всплывающая карточка `TrackDetailsPopup`.
  - **Мультиформатность (`.mp3`, `.wav`, `.flac`, `.m4a`):** единая точка истины `TagLibTrackMetadataService.SupportedExtensions` и `BuildAudioFilesDialogFilter()` для сканирования папок, Drag&Drop и `WpfDialogService` (подтверждено реальным `.wav` + `NAudioPlayerService`).
  - Добавлено 7 тестов в `PlayerFeaturesTests.cs` (итого **112 / 112 тестов**).
- `f53de66` — **Mute (`M` / `VolumeMute`) и быстрые клавиши режимов (`R`, `S`)** (спецификация `.scratch/mute-and-mode-shortcuts/spec.md`):
  - Добавлена кнопка `BtnMute` с векторной иконкой динамика, затемнением `VolumeSlider` при Mute, сохранением логической громкости, автоснятием Mute при увеличении громкости и персистентностью `IsMuted` в `sessionState.xml`.
  - Добавлены команды `ToggleMuteCommand` / `ToggleShuffleCommand`, аппаратный `KeyBinding` для `VolumeMute` и контекстные горячие клавиши `M` (Mute), `R` (`Repeat`), `S` (`Shuffle`) с защитой поля поиска и выпадающих списков.
  - Добавлено 3 теста в `MuteAndModeShortcutsTests.cs` (итого **115 / 115 тестов**).
- `0678519` — **Импорт/экспорт плейлистов `.m3u` / `.m3u8` и Drag&Drop плейлистов** (спецификация `.scratch/m3u-playlists/spec.md`):
  - Добавлен `DurationFormatter.TryParse` и кодек `M3uPlaylistCodec` (`#EXTM3U`, `#EXTINF`, переносимые относительные пути внутри каталога плейлиста, абсолютные пути вне каталога, `file://` URI, UTF-8 для `.m3u8` и UTF-8/ANSI-фолбэк для старых `.m3u`).
  - Расширен `IPlaylistStorageService` (`IsSupportedPlaylistFile`) и `XmlPlaylistStorageService` (маршрутизация `.xml` / `.m3u` / `.m3u8` с единой атомарной записью и фильтрацией отсутствующих файлов).
  - Обновлены фильтры `WpfDialogService` и `Resources.resx`, а также Drag&Drop в `MainViewModel` (перетаскивание `.m3u`/`.m3u8`/`.xml` добавляет треки в текущий плейлист без его сброса, поддерживает смешанный drop с аудиофайлами).
  - Добавлено 4 теста в `M3uPlaylistTests.cs` (итого **119 / 119 тестов**).
- `52c9999` / `4a34a31` / `9e2c6a0` — **Версионирование SemVer 2.0.0 (`0.4.0-beta.1`), отображение версии в заголовке окна и политика версионирования** (спецификация `.scratch/app-versioning/spec.md`, правила `## Versioning Policy` в `AGENTS.md`):
  - В `Properties/AssemblyInfo.cs` синхронизированы `AssemblyVersion("0.4.0.0")`, `AssemblyFileVersion("0.4.0.1")`, `AssemblyInformationalVersion("0.4.0-beta.1")`, `AssemblyTitle`/`AssemblyProduct = "Simple Winamp"`.
  - Добавлены `IAppVersionProvider` / `AssemblyAppVersionProvider`, свойства `AppVersion`/`WindowTitle` в `MainViewModel`, ресурсы `AppTitle`/`MainWindowTitleFormat` и привязка `Title="{Binding WindowTitle}"` в `Views/MainWindow.xaml`.
  - Добавлено 4 теста в `AppVersioningTests.cs` (включая live-проверку синхронности 3 версионных атрибутов и STA UI-тест заголовка окна, итого **123 / 123 тестов**).
- `3d91e0c` (**`0.5.0-beta.1`**) — **Сортировка плейлиста и удаление дубликатов** (спецификация `.scratch/playlist-sort-dedup/spec.md`):
  - Добавлены `PlaylistSortField { Title, Artist, Album, Duration, Path }`, стабильная сортировка `PlayList.Sort`, инверсия `PlayList.Reverse`, поиск/удаление дубликатов по каноническому пути (`FindDuplicateMappings` / `RemoveDuplicates`) и бесшовный перенос активного трека и истории перемешивания в `PlaybackSession.RemoveDuplicates`.
  - В `MainViewModel` добавлены команды `SortByTitle/Artist/Album/Duration/Path`, `ReversePlaylistCommand`, `RemoveDuplicatesCommand` с ремаппингом выделения и локализованным подтверждением количества удалённых дубликатов; в `PlaylistToolbar` добавлена кнопка `BtnPlaylistActions` (`↕`) с меню `PlaylistActionsMenu`.
  - Добавлено 6 тестов в `PlaylistSortAndDedupTests.cs` (итого **129 / 129 тестов**).
- `0d28f4a` (**`0.6.0-beta.1`**) — **Тёмная тема Winamp и компактный мини-режим (Window Shade)** (спецификация `.scratch/theme-and-window-shade/spec.md`):
  - Добавлены `AppTheme { Light, Dark }`, словари ресурсов `Themes/LightTheme.xaml` и `Themes/DarkWinampTheme.xaml`, менеджер тем `ThemeManager` и перевод всех кистей `App.xaml`/`MainWindow.xaml` на `{DynamicResource ...}` (плюс `Opacity`-анимация паузы).
  - Добавлены кнопки `BtnToggleTheme` (`Ctrl+T`) и `BtnToggleCompactMode` (`Ctrl+M`) в `PlaybackControlsBar`; мини-режим скрывает эквалайзер, плейлист и нижнюю панель, сжимает высоту окна и запоминает развёрнутую высоту (включая при закрытии в мини-режиме и при `Ctrl+F`).
  - Расширен `SessionState` полями `Theme` и `IsCompactMode` (обратно совместимо со старыми `sessionState.xml`).
  - Добавлено 3 теста в `ThemeAndWindowShadeTests.cs` (итого **132 / 132 тестов**).
- `cb4aeda` (**`0.7.0-beta.1`**) — **Визуализатор спектра (FFT) и стереоуровня в реальном времени** (спецификация `.scratch/spectrum-visualizer/spec.md`):
  - Добавлены `VisualizerMode { SpectrumAndLevel, LevelOnly, Off }`, `AudioSpectrumSnapshot`, `AudioAnalyzerSampleProvider` (post-`EqualizerSampleProvider` захват в кольцевой буфер 1024 без аллокаций на аудиопотоке, окно Ханна, 1024-точечный FFT в 20 логарифмических полос `40 Гц – 16 кГц` и L/R пики по запросу UI) и метод `IAudioPlayerService.GetSpectrumSnapshot()`.
  - Добавлен кастомный `SpectrumVisualizerControl` (`OnRender` через `DrawingContext` с замороженными кистями, классический градиент Winamp зелёный → жёлтый → красный, падающие пиковые индикаторы, плавное затухание при паузе/остановке с автоостановкой таймера ~30 FPS при простое, минимизации и в режиме `Off`).
  - В `MainWindow.xaml` встроена компактная LCD-полоса `VisualizerBorder` (`Height="36"`) над `SbProgress` (видна и в полном режиме, и в Window Shade); одиночный клик циклически переключает режимы, выбранный режим сохраняется в `sessionState.xml` с обратной совместимостью.
  - Добавлено 5 тестов в `SpectrumVisualizerTests.cs` (итого **137 / 137 тестов**).
- `3264811` (**`0.8.0-beta.1`**) — **Системный трей, сворачивание в трей и уведомления о смене трека** (спецификация `.scratch/system-tray/spec.md`):
  - Добавлены `TrayIconState`, контракт `ITrayIconService` и адаптер `WinFormsTrayIconService` на базе встроенного `System.Windows.Forms.NotifyIcon` + `ContextMenuStrip` (без внешних NuGet-зависимостей, загрузка `songplaylist.ico`, безопасное усечение подсказки до 63 символов Windows, полное освобождение иконки без «призрака» при выходе).
  - В `MainViewModel` добавлена синхронизация иконки и контекстного меню (`Показать окно` / `Свернуть в трей`, `Воспроизвести` / `Пауза`, `Предыдущий трек`, `Следующий трек`, `Остановить`, `Без звука`, `Сворачивать в трей`, `Уведомления о треках`, `Выход`), управление всплывающими уведомлениями о смене трека (без дубликатов при паузе/повторе одного трека и без ложных уведомлений при битых файлах), а также персистентность `MinimizeToTray` и `ShowTrackNotifications` в `SessionState` (обратно совместимо со старым `sessionState.xml`).
  - В `MainWindow` добавлена кнопка `BtnTrayOptions` с меню `TrayOptionsMenu` (доступна в полном режиме и Window Shade), перехват минимизации в трей при `MinimizeToTray = true`, автопауза таймера визуализатора при скрытии в трей, восстановление окна и сохранение корректной видимой `WindowBounds` при выходе из трея.
  - Добавлено 5 тестов в `SystemTrayTests.cs` (итого **142 / 142 тестов**).
- `2cb6304` (**`0.9.0-beta.1`**) — **Редактор тегов трека (ID3 / FLAC / M4A / WAV)** (спецификация `.scratch/tag-editor/spec.md`):
  - Добавлены `TrackTagEditData` (валидация года `1..9999`, нормализация списков значений) и поддержка `INotifyPropertyChanged` + `ApplyEditedTags` в `TrackItem` для мгновенного обновления `DisplayTitle`/`DisplayHeader`/`ToolTipText` в плейлисте.
  - Расширен `ITrackMetadataService` методом `SaveTrackTagsAsync` с реализацией в `TagLibTrackMetadataService` (сохранение `Title`, `Performers`/`AlbumArtists`, `Album`, `Year`, `Genres` через `TagLib#` с сохранением встроенных обложек и проверкой ReadOnly/формата/валидации).
  - Добавлены `TagEditorViewModel`, модальное окно `Views/TagEditorWindow.xaml` (поддержка светлой и тёмной темы Winamp, `Enter`/`Esc`, живая валидация) и метод `IDialogService.EditTrackTags` в `WpfDialogService`.
  - В `MainViewModel` добавлены `EditSelectedTrackTagsCommand` и `EditCurrentTrackTagsCommand` с бесшовным временным освобождением и переоткрытием файлового дескриптора `IAudioPlayerService` на прежней позиции/состоянии (без дублирования уведомлений трея), обновлением всех дубликатов пути, пересчётом поиска и немедленным обновлением шапки/попапа/трея; в `MainWindow` добавлены контекстное меню `LbxTreks`, пункт в `PlaylistActionsMenu`, кнопка в `TrackDetailsPopup` и горячая клавиша `F2`.
  - Добавлено 6 тестов в `TagEditorTests.cs` (включая реальную запись `TagLib#` на MP3 и интеграцию разблокировки файла `NAudioPlayerService`, итого **148 / 148 тестов**).
- `e2e2194` (**`0.10.0-beta.1`**) — **Плавное затухание и нарастание звука (`Soft Fade`)** (спецификация `.scratch/audio-fade/spec.md`):
  - В `EqualizerSampleProvider` добавлена пофреймовая огибающая `FadeGain` с точным счётчиком фреймов (`StartFadeIn`/`StartFadeOut`/`CancelFade`, плавный разворот при повторном `Play` во время fade-out).
  - В `IAudioPlayerService`/`NAudioPlayerService` добавлены `FadeDurationMs`, `FadeOut(durationMs)`, плавные `Play`/`Pause`/`Stop` и короткий отсоединяемый хвост fade-out при переключении трека с немедленным освобождением при быстром пропуске/`Unload`/`Dispose`.
  - В `SessionState` и `TrayOptionsMenu` добавлены пресеты `Выкл / 250 мс / 500 мс / 1000 мс` и 4 теста в `AudioFadeTests.cs` (итого **152 / 152 тестов**).
- `2fe4e5f` (**`0.11.0-beta.1`**) — **Таймер сна (`Sleep Timer`) и общий диалог ввода `InputPromptWindow`** (спецификация `.scratch/sleep-timer/spec.md`):
  - Добавлены `SleepTimerAction { Pause, Stop, Exit }`, `SleepTimerMode { Off, Countdown, AfterCurrentTrack }`, универсальное темизированное окно ввода `InputPromptWindow` / `InputPromptViewModel` (`IDialogService.PromptText`).
  - В `MainViewModel` и `MainWindow` добавлена кнопка `BtnSleepTimer` с живым отсчётом (видна и в Window Shade), пресеты `15–90 мин`, «Своё время...» (`1–480 мин`), режим «После текущего трека» с подавлением `Repeat`, 3-секундный pre-fade перед срабатыванием, сохранение действия по умолчанию в `SessionState` и 4 теста в `SleepTimerTests.cs` (итого **156 / 156 тестов**).
- `49736d8` (**`0.12.0-beta.1`**) — **Пользовательские пресеты эквалайзера** (спецификация `.scratch/equalizer-user-presets/spec.md`):
  - Расширен `EqualizerSettings` списком `UserPresets` (атомарная XML-персистентность, фильтрация встроенных/`Custom`/дубликатов, обратная совместимость).
  - В `EqualizerViewModel` и `EqualizerBody` добавлены кнопки `Сохранить...` и `Удалить` (через `InputPromptWindow`, защита встроенных пресетов, удаление без скачка живого звучания) и 4 теста в `EqualizerUserPresetsTests.cs` (итого **160 / 160 тестов**).
- `9f6c0a8` (**`0.13.0-beta.1`**) — **Визуализатор: Осциллограф и стили раскраски пиков** (спецификация `.scratch/visualizer-styles/spec.md`):
  - Расширены `AudioSpectrumSnapshot` и `AudioAnalyzerSampleProvider` захватом 128-точечной волны `Waveform` с синхронизацией по восходящему переходу через ноль (zero-crossing trigger).
  - Добавлены `VisualizerMode.Oscilloscope` и `VisualizerStyle { Classic, GradientPeaks, Fire }` (предрассчитанные замороженные LUT-кисти без аллокаций на кадр, плавное затухание волны), ЛКМ-цикл 4 режимов и ПКМ-меню `VisualizerContextMenu`, персистентность `VisualizerStyle` в `SessionState` и 4 теста в `VisualizerStylesTests.cs` (итого **164 / 164 тестов**).
- `fde529c` (**`0.14.0-beta.1`**) — **Глобальные системные горячие клавиши** (спецификация `.scratch/global-hotkeys/spec.md`):
  - Добавлены `GlobalHotkeyAction`, `GlobalHotkeyModifiers`, `GlobalHotkeyBinding` (12 дефолтных привязок: 4 аппаратных медиа-клавиши + 8 `Ctrl+Alt` сочетаний с `MOD_NOREPEAT` на дискретных действиях и повтором для громкости, без перехвата системных клавиш громкости Windows) и `GlobalHotkeyRegistrationResult`.
  - Добавлены `IGlobalHotkeyService` и `Win32GlobalHotkeyService` (Win32 `RegisterHotKey`/`UnregisterHotKey`, ленивое скрытое окно `HWND_MESSAGE` на WPF UI-потоке, устойчивость к частичным конфликтам с логированием в `IErrorLogService`, чистое снятие регистрации при выключении/`Dispose`, подключение в `App.xaml.cs`).
  - Расширены `SessionState` (`GlobalHotkeysEnabled`, по умолчанию `false`, обратно совместимо со старым XML), `TrayIconState`/`WinFormsTrayIconService` (пункт меню трея), `MainViewModel` (маршрутизация 8 действий, индикатор статуса/конфликтов, защита ранних правок) и `MainWindow` (переключатель `MenuGlobalHotkeys`, шпаргалка `MenuGlobalHotkeysReference` и умный `Ctrl+Alt+W` показ/скрытие окна).
  - Добавлено 5 тестов в `GlobalHotkeysTests.cs` (включая live Win32 STA smoke-тест и STA UI-тест, итого **169 / 169 тестов**).
- `e23d235` (**`0.15.0-beta.1`**) — **Полноценный Dual-Deck Crossfade с ресемплингом** (спецификация `.scratch/dual-deck-crossfade/spec.md`):
  - Добавлены `CrossfadePresets` (`Выкл / 2 / 4 / 6 / 8 / 12 с`), `DeckEnvelopeSampleProvider` (пофреймовая равномощностная кривая `cos`/`sin`, автозавершение уходящей деки) и `DualDeckMixerSampleProvider` (`MixingSampleProvider` 44.1 кГц стерео + `AudioFormatNormalizer` с `MonoToStereoSampleProvider` и `WdlResamplingSampleProvider` + безопасная утилизация уходящей деки вне аудиопотока).
  - Расширен `IAudioPlayerService` (`SupportsCrossfade`, `TryCrossfadeTo`) и переведён `NAudioPlayerService` на единый тракт `DualDeckMixerSampleProvider -> EqualizerSampleProvider -> AudioAnalyzerSampleProvider -> WaveOutEvent` без переоткрытия устройства вывода (с сохранением Deck A при ошибке открытия Deck B и синхронной разблокировкой обеих дек в `Unload`).
  - Расширены `PlaybackSession` (`HasNextTrackForAutoAdvance`, `GetAutoAdvanceCandidates`, `CommitAutoAdvance`), `SessionState` (`CrossfadeDurationSeconds`, по умолчанию `0`, обратно совместимо со старым XML), `MainViewModel` (автотриггер за N с до конца, ограничение <=45% длительности, пропуск битых треков, подавление в конце плейлиста и при `AfterCurrentTrack` таймере сна) и `MainWindow` (`MenuCrossfade` в `TrayOptionsMenu`).
  - Добавлено 5 тестов в `CrossfadeTests.cs` (включая реальный кроссфейд 22.05 кГц моно WAV -> 48 кГц стерео WAV в `NAudioPlayerService` и STA UI-тест, итого **174 / 174 тестов**).
- `3412db1` (**`0.15.1-beta.1`**) — **Предрелизный hardening-проход перед `1.0.0`** (спецификация `.scratch/pre-release-hardening/spec.md`):
  - Закрыты все **3 Critical + 16 Major** находки финального аудита: защита от потери данных при раннем закрытии до завершения `InitializeAsync()`, глобальная обработка исключений в `App.xaml.cs`, тематический `ThemedComboBoxStyle` и `PlaylistListBoxItemStyle` в Light/Dark темах (48 / 48 ключей), векторный `BtnRepeatMode`, восстановление/фиксация `Window Shade`, сохранение мультивыделения при Drag&Drop.
  - Аудио DSP и движок: `CancelFadeOut` / `ReleaseInactiveFileLocks`, подавление `MediaEnded` при отложенном Soft-Fade `Pause`/`Stop` и при `!_session.IsPlaying`, отмена/завершение pre-fade таймера сна, защита `BiQuadFilter` от `NaN`/`Infinity`, исправление стыка Soft Fade + Crossfade и `remainingOutgoing <= 100 мс`, синхронный flush отложенного освобождения дек, защита от shutdown-доступа к UI с аудиопотока и утечки `DetachedFadeOutTail`.
  - ViewModel, метаданные и упаковка: общий `_isEditingTags` и живое состояние в редакторе тегов, сохранение multi-artist в `TagLibTrackMetadataService`, раздельные флаги ранних правок и merge пресетов EQ + `forceNotify` в `ComboBox`, безопасный `Shuffle` автопереход через `GetAutoAdvanceCandidates`/`CommitAutoAdvance`, защита битых XML/M3U, `BatchObservableCollection<T>`, `<ApplicationIcon>`, очистка `<Content>` MP3 и бесхозных XML, локализация `PickFolder` и owner у `MessageBox`.
  - Добавлено 8 регрессионных тестов в `PreReleaseHardeningTests.cs` (итого **182 / 182 тестов** в Debug и Release, 0 предупреждений).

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

> **Напоминание о версионировании (`AGENTS.md`):** текущая версия — `0.15.1-beta.1`. Следующий `feat`-коммит в продакшн-код `Task_3` должен синхронно поднять версию до `0.16.0-beta.1`, а следующий `fix` — до `0.15.2-beta.1`. Выход из беты (`1.0.0`) выполняется только по явному запросу пользователя.

Возможные направления дальнейшего развития:
1. **Выпуск стабильного релиза `1.0.0`:** финальный ручной чеклист (воспроизведение, эквалайзер, кроссфейд, трей, глобальные клавиши, редактор тегов, Light/Dark темы, Window Shade) и переход с `0.15.1-beta.1` на `1.0.0` (строго по явному запросу пользователя).
