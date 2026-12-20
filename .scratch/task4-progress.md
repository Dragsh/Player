# Task_4 (Simple Winamp WPF, .NET 11) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-20  
**Актуальная версия приложения:** `0.20.0-beta.1` (SemVer 2.0.0, единый источник — `HW2_Shvaiko_V2/Task_4/Properties/AssemblyInfo.cs`: `0.20.0.0` / `0.20.0.1` / `0.20.0-beta.1`)  
**Актуальный коммит кода:** `c04c654` (`main`, после реализации Этапа 3)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_4/` и `HW2_Shvaiko_V2/Task_4.Tests/` (`Task_1`, `Task_2`, `Task_3` и `Task_3.Tests` — эталонные, не изменяются)  
**Платформа:** WPF / .NET 11 (`net11.0-windows10.0.19041.0`, полная совместимость с Windows 10 2004+ и Windows 11)  
**NuGet-зависимости (`Task_4.csproj`):** `NAudio 2.2.1`, `TagLibSharp 2.3.0`, `NAudio.Vorbis 1.5.0`, `Concentus.Oggfile 1.0.7` (транзитивно `Concentus 2.2.2`, чисто managed Ogg Opus)  
**Статус сборки, тестов и публикации:**
- `dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release`: **0 ошибок, 0 предупреждений**.
- `dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release`: **210 / 210 тестов пройдено** (`0` ошибок, `0` пропущено; используется нативный `MSTestRunner`).
- `dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64`: строго один автономный `HW2_Shvaiko_V2/Task_4/bin/Release/publish/win-x64/Task_4.exe` (~101.8 МБ, `FileVersion=0.20.0.1`, `ProductVersion=0.20.0-beta.1`).

---

## 1. Хронология выполненных этапов Task_4

| Версия | Коммит | Что реализовано | Спецификация |
| --- | --- | --- | --- |
| `0.16.0-beta.1` / `0.16.1-beta.1` | `da20bcb`, `493efd7` | Миграция `Task_3` → `Task_4` на .NET 11, современный редизайн WPF-интерфейса (векторные Path-иконки, светлая и тёмная темы), автономная Single-File публикация `PortableWin64` (`IncludeAllContentForSelfExtract=true`). | `.scratch/task4-dotnet11-migration/spec.md` |
| `0.17.0-beta.1` / `0.17.1-beta.1` | `3c4da01`, `56b26b2` | Бесшовный `WindowChrome` с кастомной шапкой и DWM-темой диалогов, 60+ FPS аппаратный `DrawingVisual`-визуализатор (`SpectrumVisualizerControl`) с дельта-временем и реакцией на бас, плавные анимации панели эквалайзера и бегущей строки. | `.scratch/task4-chrome-animations/spec.md` |
| `0.18.0-beta.1` | `c7d14f0`, `44e9195` | **Этап 1:** Lossless и дополнительные форматы (`.flac`, `.m4a` AAC/ALAC, `.ogg` Vorbis/Opus, `.opus`, `.wav`, `.aiff`/`.aif`), обложки альбомов (встроенные TagLib# + фолбэк на `cover`/`folder`/`front` в папке трека), опция **Dynamic Accent** с WCAG AA контрастом и 60 FPS плавной интерполяцией замороженных кистей. | `.scratch/task4-lossless-artwork/spec.md`, `.scratch/task4-lossless-artwork/status.md` |
| `0.19.0-beta.1` | `ce88657`, `0a718d3` | **Этап 2:** Переход на `net11.0-windows10.0.19041.0`, нативный **Windows SMTC** (метаданные, обложка, статус, `TimelineProperties` и seek, кнопки управления), расширение системного трея (`CloseToTray`, умный ЛКМ-клик, подменю режимов), **3 режима окна** (`Normal`, классическая Winamp-шторка `Shade` ~36 px с мини-спектром, квадратный мини-плеер с обложкой `CompactArtwork` 260×260), явное закрепление `AlwaysOnTop` (`Topmost`), постоянная папка публикации `bin\Release\publish\win-x64\`. | `.scratch/task4-windows-smtc-modes/spec.md` |
| `0.20.0-beta.1` | `c04c654` | **Этап 3:** **Несколько вкладок плейлистов** (`playlistsState.xml` с автомиграцией legacy `playListSave.xml`, привязка воспроизведения к играющей вкладке), глобальная **очередь «Играть следующим»** с бейджами `#N` и возвратом к исходной вкладке, **Drag & Drop индикатор вставки** (`PlaylistDropInsertionAdorner` + автопрокрутка) и сортировка **по формату/битрейту** с переключением `↑/↓`, **интернет-радио** (Icecast/Shoutcast MP3/AAC/Ogg + ICY `StreamTitle` + `.pls`/`.m3u` + автопереподключение + `LIVE` в UI/трее/SMTC), **авто-закладки позиции для длинных файлов (> 15 мин)** (`bookmarks.xml`, авто-продолжение, авто-очистка, ручной сброс) и полная совместимость с таймером сна. | `.scratch/task4-playlists-radio-sleep/spec.md` |

---

## 2. Текущая архитектура (WPF MVVM)

```text
HW2_Shvaiko_V2/Task_4/
├── Task_4.csproj                           # net11.0-windows10.0.19041.0, WPF + UseWindowsForms, NAudio/TagLibSharp/NAudio.Vorbis/Concentus.Oggfile
├── App.xaml / App.xaml.cs                  # Composition Root + глобальные стили (DynamicResource), TrackTemplate с бейджами #N и меткой LIVE, стартовый словарь темы
├── Images/                                 # songplaylist.ico и ресурсы окна
├── Themes/
│   ├── LightTheme.xaml                     # Словарь ресурсов светлой темы (100% паритет ключей с DarkWinampTheme.xaml)
│   └── DarkWinampTheme.xaml                # Словарь ресурсов классической тёмной темы Winamp
├── Properties/
│   ├── AssemblyInfo.cs                     # Единый источник SemVer 2.0.0 (`0.20.0-beta.1`), TargetPlatform/SupportedOSPlatform Windows10.0.19041.0, InternalsVisibleTo("Task_4.Tests")
│   ├── PublishProfiles/PortableWin64.pubxml# Self-contained single-file win-x64 → bin\Release\publish\win-x64\Task_4.exe
│   └── Resources.resx / .Designer.cs       # Централизованные русскоязычные строки статусов, меню, диалогов и фильтров
├── Models/
│   ├── PlaylistTabState.cs                 # Сериализуемое состояние вкладок (PlaylistTabState, PlaylistTabsSnapshot)
│   ├── TrackBookmark.cs                    # Авто-закладки для длинных файлов > 15 мин (пороги 15м / 10с / 98% / 30с, лимит 500 записей)
│   ├── StreamMetadataEventArgs.cs          # Живые ICY-метаданные интернет-радио (StationName, StreamTitle, Artist, Title, Genre, BitRateKbps, FormatName, StatusMessage)
│   ├── TrackItem.cs                        # Локальный трек / радиопоток (IsStream, StationName, DisplayDuration = LIVE, QueuePosition/QueueBadgeText, FileFormatTag, NumericBitRate)
│   ├── PlayList.cs                         # Коллекция треков: MoveTracksToInsertionSlot, Sort (+ PlaylistSortField.FormatBitrate), Reverse, RemoveDuplicates (URL-safe)
│   ├── PlaybackSession.cs                  # Автомат воспроизведения: SetPlayList (привязка к играющей вкладке), глобальная FIFO-очередь QueuedTrackEntry с кросс-вкладочным возвратом и авто-очисткой, Shuffle/RepeatMode
│   ├── WindowViewMode.cs / SmtcState.cs / DynamicAccentPalette.cs
│   ├── SessionState.cs                     # Персистентное состояние сессии (+ PlayingTabId, AutoBookmarksEnabled + обратная совместимость со старыми XML)
│   └── TrayIconState.cs / TrackDetails.cs / TrackTagEditData.cs / WindowBounds.cs / DurationFormatter.cs / Equalizer*.cs / AppTheme.cs / AudioFadePresets.cs / CrossfadePresets.cs / SleepTimer*.cs / GlobalHotkey*.cs / Visualizer*.cs / AudioSpectrumSnapshot.cs
├── Services/
│   ├── IcyMetadataParser.cs                # Парсер StreamTitle (UTF-8 / CP1251 / Latin-1) + потоковый IcyMetadataDemuxStream (icy-metaint)
│   ├── InternetRadioStreamReader.cs        # HTTP/HTTPS потоковый декодер (MP3 AcmMp3FrameDecompressor, AAC MF, Ogg Vorbis) → 44.1 кГц стерео Float + автопереподключение (до 3 попыток)
│   ├── AudioStreamReaderFactory.cs         # Единая фабрика локальных декодеров: MP3/WAV/FLAC/M4A/AIFF, Ogg Vorbis, managed Ogg Opus (Concentus)
│   ├── NAudioPlayerService.cs              # Единый DSP-конвейер (локальные файлы + живое радио): IAudioStreamReader → AudioFormatNormalizer → DualDeckMixerSampleProvider → EqualizerSampleProvider → AudioAnalyzerSampleProvider → WaveOutEvent; IsLiveStream + StreamMetadataChanged
│   ├── PlsPlaylistCodec.cs / M3uPlaylistCodec.cs
│   ├── XmlPlaylistStorageService.cs        # XML/M3U/M3U8/PLS + SaveTabsAsync/LoadTabsAsync (playlistsState.xml + автомиграция playListSave.xml) + сохранение http/https-потоков
│   ├── XmlTrackBookmarkService.cs          # Атомарное XML-хранилище закладок (%LocalAppData%\SimpleWinamp\bookmarks.xml, XXE-защита, LRU 500)
│   ├── WindowsSmtcService.cs / TagLibTrackMetadataService.cs / CoverColorExtractor.cs
│   ├── WinFormsTrayIconService.cs / Win32GlobalHotkeyService.cs
│   └── XmlEqualizerSettingsService.cs / XmlSessionStateService.cs / AppDataPathResolver.cs / FileErrorLogService.cs / AssemblyAppVersionProvider.cs / WpfDialogService.cs / WpfAudioPlayerService.cs
├── ViewModels/
│   ├── PlaylistTabViewModel.cs             # ViewModel одной вкладки плейлиста (Id, Name, PlayList, IsSelected, IsPlayingTab, TrackCount, CanClose, LastSortField/Descending)
│   ├── MainViewModel.cs                    # Центральная координация: вкладки (ActiveTab vs PlayingTab), глобальная очередь Queue Next, сортировка ↑/↓, интернет-радио + ICY (UI/Tray/SMTC), авто-закладки > 15 мин, таймер сна, Dynamic Accent, 3 режима окна, SMTC, трей, глобальные клавиши
│   └── EqualizerViewModel.cs / EqualizerBandViewModel.cs / TagEditorViewModel.cs / InputPromptViewModel.cs / RelayCommand.cs / ViewModelBase.cs
└── Views/
    ├── PlaylistDropInsertionAdorner.cs     # Акцентный Adorner-индикатор места вставки при Drag & Drop треков
    ├── MainWindow.xaml / .xaml.cs          # WindowChrome + 3 режима (Normal / Shade / CompactArtwork), лента вкладок PlaylistTabsStrip над поиском, Drag & Drop adorner + edge auto-scroll, меню сортировки ↑/↓, радио URL и сброса закладок
    ├── SpectrumVisualizerControl.cs / ThemeManager.cs / NativeWindowThemeHelper.cs
    └── TagEditorWindow.xaml / InputPromptWindow.xaml
```

### Ключевые архитектурные инварианты и технические заметки

1. **Composition Root (`App.xaml.cs`)**: `MainWindow` принимает готовый `MainViewModel` через конструктор и не конструирует сервисы напрямую. Все 13 сервисов собираются в `App.OnStartup`.
2. **Разделение `ActiveTab` и `PlayingTab`**: Переключение вкладок меняет `ActiveTab` (поиск, сортировка, Drag & Drop, добавление/удаление, импорт/экспорт), не прерывая звук и не сдвигая `PlayingTab` (`_session.PlayList`). Закрыть последнюю вкладку нельзя; при закрытии играющей вкладки воспроизведение останавливается, а её записи в очереди очищаются.
3. **Глобальная FIFO-очередь «Играть следующим»**: Работает поверх вкладок без дублей (`#1`, `#2`, ...), имеет наивысший приоритет при `Next`, `MediaEnded` и автокроссфейде. После проигрывания треков из очереди (даже из других вкладок) плеер возвращается к следующей позиции исходной `PlayingTab`.
4. **Единый аудиоконвейер для файлов и живого радио**: И локальные форматы (`MP3`, `FLAC`, `M4A/ALAC`, `OGG Vorbis`, `Opus`, `WAV`, `AIFF`), и живые потоки Icecast/Shoutcast (`InternetRadioStreamReader`) приводятся к `44.1 кГц / стерео / IEEE Float`, поэтому 5-band EQ, Soft Fade, Volume/Balance и 60 FPS FFT-визуализатор работают одинаково везде. Для живых потоков отключаются перемотка (`CanSeekCurrentTrack == false`) и Dual-Deck Crossfade.
5. **Заморозка ресурсов WPF и Dynamic Accent**: `ThemeManager` обновляет отдельный overlay-словарь замороженными (`Freeze()`) кистями через 60 FPS `DispatcherTimer` (300 мс `CubicEase`, 0% CPU в покое).
6. **WinRT SMTC без UWP-зависимостей**: `WindowsSmtcService` использует `combase.dll` `RoGetActivationFactory` + `ISystemMediaTransportControlsInterop` и работает внутри однофайлового `PortableWin64` `.exe` на Windows 10 (19041+) и Windows 11.
7. **Авто-закладки (`bookmarks.xml`)**: Активируются строго для локальных файлов длительностью `> 15 мин` (`> 900 с`), сохраняют позицию при `>= 10 с` и `> 30 с` до конца (`< 98%`), очищаются при дослушивании (`EOF` / `>= 98%`) и поддерживают ручной сброс через контекстное меню трека.
8. **Нативный `MSTestRunner` (`Task_4.Tests.csproj`) и стабильный `PublishDir`**: Все 210 тестов стабильно проходят за ~21 с через `dotnet test`; автономный `Task_4.exe` всегда публикуется в `bin\Release\publish\win-x64\`.

---

## 3. Команды сборки, тестов, публикации и запуска

```powershell
# Сборка (Release)
dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release

# Полный прогон тестов (210/210)
dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release

# Публикация в один автономный exe (win-x64)
dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64

# Запуск опубликованного плеера (постоянный путь)
Start-Process ".\HW2_Shvaiko_V2\Task_4\bin\Release\publish\win-x64\Task_4.exe" -WorkingDirectory ".\HW2_Shvaiko_V2\Task_4\bin\Release\publish\win-x64"
```

---

## 4. Следующие шаги (кандидаты на Этап 4+ и выход в `1.0.0`)

На текущий момент закрыты Этапы 1–3 (`v0.20.0-beta.1`): .NET 11 + WindowChrome + 60 FPS визуализатор, Lossless/Ogg/Opus, обложки, Dynamic Accent, Windows SMTC, системный трей, 3 режима окна (`Normal` / `Shade` / `CompactArtwork`), вкладки плейлистов, очередь «Играть следующим», Drag & Drop индикатор вставки, сортировка по формату/битрейту `↑/↓`, интернет-радио (Icecast/Shoutcast + ICY + `.pls`), таймер сна и авто-закладки для длинных файлов (> 15 мин).

Логичные направления на **Этап 4** (`v0.21.0-beta.1`) и финальную подготовку к **`1.0.0`**:

1. **Продвинутый аудиодвижок и DSP**:
   - Выбор аудиоустройства вывода и поддержка **WASAPI** (Shared / Exclusive режим, переключение устройств на лету, автопереподключение при смене наушников/колонок).
   - **10-полосный эквалайзер + Preamp + ReplayGain** (чтение `REPLAYGAIN_TRACK_GAIN` / `REPLAYGAIN_ALBUM_GAIN` с мягким лимитером и совместимостью пресетов).
2. **Интеграция с Windows Shell и текстами песен**:
   - **Single Instance IPC + аргументы командной строки**: открытие аудиофайлов и плейлистов двойным кликом из Проводника (или «Открыть с помощью») в уже запущенное окно Simple Winamp без создания второго процесса.
   - **Синхронизированные тексты песен (`.lrc` / встроенные теги `USLT`/`SYLT`)** с компактной панелью караоке-подсветки текущей строки.
3. **Подготовка к стабильному релизу `1.0.0`** (только по явному запросу пользователя):
   - Ручное приёмочное тестирование `PortableWin64` `.exe` на Windows 10 и Windows 11 (включая живые Icecast/Shoutcast станции, DPI 100%/125%/150%, SMTC, трей, 3 режима, вкладки, закладки).
   - Оценка предупреждения `NETSDK1244` (`IncludeAllContentForSelfExtract`) и финальные release notes.
   - Выход из беты (`0.x.y-beta.N` → `1.0.0`) в `Properties/AssemblyInfo.cs`.
