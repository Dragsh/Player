# Task_4 (Simple Winamp WPF, .NET 11) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-22  
**Актуальная версия приложения:** `0.21.0-beta.1` (SemVer 2.0.0, единый источник — `HW2_Shvaiko_V2/Task_4/Properties/AssemblyInfo.cs`: `0.21.0.0` / `0.21.0.1` / `0.21.0-beta.1`)  
**Актуальный коммит кода:** `72d5677` (`main`, после реализации Этапа 4)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_4/` и `HW2_Shvaiko_V2/Task_4.Tests/` (`Task_1`, `Task_2`, `Task_3` и `Task_3.Tests` — эталонные, не изменяются)  
**Платформа:** WPF / .NET 11 (`net11.0-windows10.0.19041.0`, полная совместимость с Windows 10 2004+ и Windows 11)  
**NuGet-зависимости (`Task_4.csproj`):** `NAudio 2.2.1`, `TagLibSharp 2.3.0`, `NAudio.Vorbis 1.5.0`, `Concentus.Oggfile 1.0.7` (транзитивно `Concentus 2.2.2`, чисто managed Ogg Opus)  
**Статус сборки, тестов и публикации:**
- `dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release`: **0 ошибок, 0 предупреждений**.
- `dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release`: **219 / 219 тестов пройдено** (`0` ошибок, `0` пропущено; используется нативный `MSTestRunner`).
- `dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64`: строго один автономный `HW2_Shvaiko_V2/Task_4/bin/Release/publish/win-x64/Task_4.exe` (~101.8 МБ, `FileVersion=0.21.0.1`, `ProductVersion=0.21.0-beta.1`).

---

## 1. Хронология выполненных этапов Task_4

| Версия | Коммит | Что реализовано | Спецификация |
| --- | --- | --- | --- |
| `0.16.0-beta.1` / `0.16.1-beta.1` | `da20bcb`, `493efd7` | Миграция `Task_3` → `Task_4` на .NET 11, современный редизайн WPF-интерфейса (векторные Path-иконки, светлая и тёмная темы), автономная Single-File публикация `PortableWin64` (`IncludeAllContentForSelfExtract=true`). | `.scratch/task4-dotnet11-migration/spec.md` |
| `0.17.0-beta.1` / `0.17.1-beta.1` | `3c4da01`, `56b26b2` | Бесшовный `WindowChrome` с кастомной шапкой и DWM-темой диалогов, 60+ FPS аппаратный `DrawingVisual`-визуализатор (`SpectrumVisualizerControl`) с дельта-временем и реакцией на бас, плавные анимации панели эквалайзера и бегущей строки. | `.scratch/task4-chrome-animations/spec.md` |
| `0.18.0-beta.1` | `c7d14f0`, `44e9195` | **Этап 1:** Lossless и дополнительные форматы (`.flac`, `.m4a` AAC/ALAC, `.ogg` Vorbis/Opus, `.opus`, `.wav`, `.aiff`/`.aif`), обложки альбомов (встроенные TagLib# + фолбэк на `cover`/`folder`/`front` в папке трека), опция **Dynamic Accent** с WCAG AA контрастом и 60 FPS плавной интерполяцией замороженных кистей. | `.scratch/task4-lossless-artwork/spec.md`, `.scratch/task4-lossless-artwork/status.md` |
| `0.19.0-beta.1` | `ce88657`, `0a718d3` | **Этап 2:** Переход на `net11.0-windows10.0.19041.0`, нативный **Windows SMTC** (метаданные, обложка, статус, `TimelineProperties` и seek, кнопки управления), расширение системного трея (`CloseToTray`, умный ЛКМ-клик, подменю режимов), **3 режима окна** (`Normal`, классическая Winamp-шторка `Shade` ~36 px с мини-спектром, квадратный мини-плеер с обложкой `CompactArtwork` 260×260), явное закрепление `AlwaysOnTop` (`Topmost`), постоянная папка публикации `bin\Release\publish\win-x64\`. | `.scratch/task4-windows-smtc-modes/spec.md` |
| `0.20.0-beta.1` | `c04c654` | **Этап 3:** **Несколько вкладок плейлистов** (`playlistsState.xml` с автомиграцией legacy `playListSave.xml`, привязка воспроизведения к играющей вкладке), глобальная **очередь «Играть следующим»** с бейджами `#N` и возвратом к исходной вкладке, **Drag & Drop индикатор вставки** (`PlaylistDropInsertionAdorner` + автопрокрутка) и сортировка **по формату/битрейту** с переключением `↑/↓`, **интернет-радио** (Icecast/Shoutcast MP3/AAC/Ogg + ICY `StreamTitle` + `.pls`/`.m3u` + автопереподключение + `LIVE` в UI/трее/SMTC), **авто-закладки позиции для длинных файлов (> 15 мин)** (`bookmarks.xml`, авто-продолжение, авто-очистка, ручной сброс) и полная совместимость с таймером сна. | `.scratch/task4-playlists-radio-sleep/spec.md` |
| `0.21.0-beta.1` | `72d5677` | **Этап 4:** **Модернизация звукового движка NAudio и окно настроек звука (`BtnAudioSettings` / `AudioSettingsWindow`)**: выбор конкретной звуковой карты Windows (`MMDeviceEnumerator`) и режима вывода (**WaveOutEvent / WASAPI Shared / WASAPI Exclusive** с динамической частотой микшера, конвертацией Float→PCM16/24, горячим переключением на лету без потери позиции и безопасным откатом Exclusive→Shared / отключённой карты на default), **Gapless Playback** (фоновая предзагрузка за ~8 с до конца и стыковка прямо на аудиопотоке на границе сэмпла без пауз), настраиваемый **Crossfade 1–10 с** (ползунок + выключатель + выровненные быстрые пресеты `0/2/4/6/8/10 с` и зажим legacy `> 10`), **ReplayGain** (`Выкл` / `По треку` / `По альбому` с откатом Album→Track, peak-защитой `gain * peak <= 1.0`, поддержкой ID3v2 TXXX / Xiph / Opus `R128_*` +5 дБ, кэшированием в `TrackItem` и фоновым дочитыванием) и глобальный **Preamp (-12..+12 дБ)**. | `.scratch/task4-wasapi-gapless-replaygain/spec.md` |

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
│   ├── AssemblyInfo.cs                     # Единый источник SemVer 2.0.0 (`0.21.0-beta.1`), TargetPlatform/SupportedOSPlatform Windows10.0.19041.0, InternalsVisibleTo("Task_4.Tests")
│   ├── PublishProfiles/PortableWin64.pubxml# Self-contained single-file win-x64 → bin\Release\publish\win-x64\Task_4.exe
│   └── Resources.resx / .Designer.cs       # Централизованные русскоязычные строки статусов, меню, диалогов и фильтров
├── Models/
│   ├── AudioOutputSettings.cs              # AudioOutputApi (WaveOut/WasapiShared/WasapiExclusive), AudioOutputDeviceInfo, AudioOutputBackendInfo, OutputDeviceFallbackEventArgs, GaplessTransitionEventArgs
│   ├── ReplayGainModels.cs                 # ReplayGainMode (Off/Track/Album), ReplayGainDefaults (-12..+12 dB Preamp), ReplayGainInfo (peak-limiting, Album→Track fallback, парсеры dB/Peak/Opus R128)
│   ├── CrossfadePresets.cs                 # Пресеты и нормализация Crossfade (0, 2, 4, 6, 8, 10 с; MinEnabled=1, Max=10 с)
│   ├── PlaylistTabState.cs                 # Сериализуемое состояние вкладок (PlaylistTabState, PlaylistTabsSnapshot)
│   ├── TrackBookmark.cs                    # Авто-закладки для длинных файлов > 15 мин (пороги 15м / 10с / 98% / 30с, лимит 500 записей)
│   ├── StreamMetadataEventArgs.cs          # Живые ICY-метаданные интернет-радио (StationName, StreamTitle, Artist, Title, Genre, BitRateKbps, FormatName, StatusMessage)
│   ├── TrackItem.cs                        # Локальный трек / радиопоток (+ опциональные поля ReplayGain Track/Album Gain & Peak, IsStream, DisplayDuration = LIVE, QueuePosition/QueueBadgeText, FileFormatTag, NumericBitRate)
│   ├── PlayList.cs                         # Коллекция треков: MoveTracksToInsertionSlot, Sort (+ PlaylistSortField.FormatBitrate), Reverse, RemoveDuplicates (URL-safe)
│   ├── PlaybackSession.cs                  # Автомат воспроизведения: SetPlayList (привязка к играющей вкладке), глобальная FIFO-очередь QueuedTrackEntry с кросс-вкладочным возвратом и авто-очисткой, Shuffle/RepeatMode
│   ├── SessionState.cs                     # Персистентное состояние сессии (+ AudioOutputApi, AudioOutputDeviceId, GaplessPlaybackEnabled, ReplayGainMode, PreampDb, PlayingTabId, AutoBookmarksEnabled + обратная совместимость со старыми XML)
│   └── WindowViewMode.cs / SmtcState.cs / DynamicAccentPalette.cs / TrayIconState.cs / TrackDetails.cs / TrackTagEditData.cs / WindowBounds.cs / DurationFormatter.cs / Equalizer*.cs / AppTheme.cs / AudioFadePresets.cs / SleepTimer*.cs / GlobalHotkey*.cs / Visualizer*.cs / AudioSpectrumSnapshot.cs
├── Services/
│   ├── IAudioDeviceEnumerator.cs / WasapiAudioDeviceEnumerator.cs # Перечисление активных устройств вывода Windows (MMDeviceEnumerator) с откатом на default
│   ├── AudioOutputFactory.cs               # Фабрика WaveOutEvent / WasapiOut Shared / WasapiOut Exclusive: подбор формата, Float→PCM16/24 и безопасный откат Exclusive→Shared→WaveOut
│   ├── ReplayGainSampleProvider.cs         # Per-deck провайдер усиления ReplayGain без аллокаций в Read() (до микшера)
│   ├── DualDeckMixerSampleProvider.cs      # Двухдековый микшер с динамическим SampleRate, Crossfade и sample-accurate Gapless стыковкой (SetPreloadedNextDeck / CancelPreloadedNextDeck)
│   ├── EqualizerSampleProvider.cs          # Потоковый DSP: PreampDb (-12..+12 дБ) → 5-band BiQuad EQ → Soft Fade → Volume/Balance → мягкий лимитер 0.90f
│   ├── AudioAnalyzerSampleProvider.cs      # Post-EQ/Preamp/Volume FFT (1024, окно Ханна, 20 лог-полос) + L/R пики + осциллограф с динамическим SampleRate
│   ├── NAudioPlayerService.cs              # Единый DSP-конвейер (файлы + радио): горячее переключение устройств/API, Gapless preload/transition, Dual-Deck Crossfade, ReplayGain, Preamp, OutputDeviceFallback
│   ├── IcyMetadataParser.cs / InternetRadioStreamReader.cs / AudioStreamReaderFactory.cs
│   ├── TagLibTrackMetadataService.cs       # Теги, обложки, + парсинг ReplayGain (TagLib#, ID3v2 TXXX, Xiph, Opus R128 +5 дБ) и LoadReplayGainAsync
│   ├── PlsPlaylistCodec.cs / M3uPlaylistCodec.cs / XmlPlaylistStorageService.cs / XmlTrackBookmarkService.cs
│   └── WindowsSmtcService.cs / CoverColorExtractor.cs / WinFormsTrayIconService.cs / Win32GlobalHotkeyService.cs / XmlEqualizerSettingsService.cs / XmlSessionStateService.cs / AppDataPathResolver.cs / FileErrorLogService.cs / AssemblyAppVersionProvider.cs / WpfDialogService.cs / WpfAudioPlayerService.cs
├── ViewModels/
│   ├── AudioSettingsViewModel.cs           # ViewModel окна настроек звука (API, устройства + Обновить, статус/откат, Gapless, Crossfade 1–10 с, ReplayGain, Preamp + сброс)
│   ├── PlaylistTabViewModel.cs             # ViewModel одной вкладки плейлиста
│   ├── MainViewModel.cs                    # Центральная координация: настройки звука и горячее переключение, Gapless preload/инвалидация/transition, фоновое дочитывание ReplayGain, вкладки, очередь Queue Next, сортировка ↑/↓, интернет-радио + ICY, авто-закладки > 15 мин, таймер сна, Dynamic Accent, 3 режима окна, SMTC, трей, глобальные клавиши
│   └── EqualizerViewModel.cs / EqualizerBandViewModel.cs / TagEditorViewModel.cs / InputPromptViewModel.cs / RelayCommand.cs / ViewModelBase.cs
└── Views/
    ├── AudioSettingsWindow.xaml / .xaml.cs # Темизируемое окно настроек звука (Light/Dark, NativeWindowThemeHelper)
    ├── PlaylistDropInsertionAdorner.cs     # Акцентный Adorner-индикатор места вставки при Drag & Drop треков
    ├── MainWindow.xaml / .xaml.cs          # WindowChrome + кнопка-шестерёнка BtnAudioSettings + 3 режима (Normal / Shade / CompactArtwork), лента вкладок, Drag & Drop adorner, меню сортировки ↑/↓, кроссфейд 0/2/4/6/8/10 с, радио URL и сброс закладок
    ├── SpectrumVisualizerControl.cs / ThemeManager.cs / NativeWindowThemeHelper.cs
    └── TagEditorWindow.xaml / InputPromptWindow.xaml
```

### Ключевые архитектурные инварианты и технические заметки

1. **Composition Root (`App.xaml.cs`)**: `MainWindow` принимает готовый `MainViewModel` через конструктор и не конструирует сервисы напрямую.
2. **Единый DSP-конвейер (локальные файлы + живое радио)**:
   `IAudioStreamReader` → `AudioFormatNormalizer` (stereo IEEE Float @ `deviceSampleRate`) → `ReplayGainSampleProvider` (per-deck, peak-safe `gain * peak <= 1.0`, байпас для радио) → `DeckEnvelopeSampleProvider` → `DualDeckMixerSampleProvider` (Crossfade / sample-accurate Gapless) → `EqualizerSampleProvider` (`PreampDb` → 5-band BiQuad EQ → Soft Fade → Volume/Balance → Soft Limiter `0.90f`) → `AudioAnalyzerSampleProvider` (FFT + L/R пики) → `IWavePlayer` (`WaveOutEvent` | `WasapiOut Shared` | `WasapiOut Exclusive` + `Float → PCM16/24`).
3. **Безопасные откаты аудиовывода**:
   - `WASAPI Exclusive` автоматически подбирает ближайший поддерживаемый формат (`Float32 / PCM24 / PCM16`, `mixRate / 48 kHz / 44.1 kHz`) и при занятом устройстве или несовместимости откатывается на `WASAPI Shared` (а при сбое WASAPI — на `WaveOutEvent`) с уведомлением через `OutputDeviceFallback` в статусную строку и журнал.
   - При отключении ранее выбранной звуковой карты выполняется авто-откат на системное устройство по умолчанию.
   - Переключение устройства/API во время воспроизведения выполняется на лету с сохранением позиции и состояния.
4. **Gapless vs Crossfade**:
   - При `Crossfade == 0` и `GaplessPlaybackEnabled == true` следующий трек предзагружается за ~8 с до конца и стыкуется на точной границе сэмпла прямо в `DualDeckMixerSampleProvider.Read()` без остановки `IWavePlayer`.
   - При изменении очереди, `Shuffle`, `RepeatMode`, `Seek`, включении `Crossfade > 0` или таймера сна `AfterCurrentTrack` предзагруженная дека безопасно сбрасывается.
   - Живые радиопотоки не участвуют в Gapless, Crossfade и ReplayGain, но проходят через Preamp, EQ, анализатор и выбранный вывод WASAPI/WaveOut.
5. **Разделение `ActiveTab` и `PlayingTab` + глобальная очередь FIFO**: Переключение вкладок не прерывает воспроизведение; глобальная очередь `#1..#N` работает поверх вкладок и корректно возвращает воспроизведение к исходной `PlayingTab`.
6. **Заморозка ресурсов WPF и Dynamic Accent**: `ThemeManager` обновляет overlay-словарь замороженными (`Freeze()`) кистями через 60 FPS `DispatcherTimer` (300 мс `CubicEase`, 0% CPU в покое).
7. **WinRT SMTC без UWP-зависимостей**: `WindowsSmtcService` работает внутри однофайлового `PortableWin64` `.exe` на Windows 10 (19041+) и Windows 11.
8. **Авто-закладки (`bookmarks.xml`)**: Активируются строго для локальных файлов длительностью `> 15 мин` (`> 900 с`), сохраняют позицию при `>= 10 с` и `> 30 с` до конца (`< 98%`) и очищаются при дослушивании.
9. **Нативный `MSTestRunner` (`Task_4.Tests.csproj`) и стабильный `PublishDir`**: Все 219 тестов проходят за ~39 с через `dotnet test`; автономный `Task_4.exe` всегда публикуется в `bin\Release\publish\win-x64\`.

---

## 3. Команды сборки, тестов, публикации и запуска

```powershell
# Сборка (Release)
dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release

# Полный прогон тестов (219/219)
dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release

# Публикация в один автономный exe (win-x64)
dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64

# Запуск опубликованного плеера (постоянный путь)
Start-Process ".\HW2_Shvaiko_V2\Task_4\bin\Release\publish\win-x64\Task_4.exe" -WorkingDirectory ".\HW2_Shvaiko_V2\Task_4\bin\Release\publish\win-x64"
```

---

## 4. Следующие шаги (кандидаты на Этап 5+ и выход в `1.0.0`)

На текущий момент закрыты Этапы 1–4 (`v0.21.0-beta.1`): .NET 11 + WindowChrome + 60 FPS визуализатор, Lossless/Ogg/Opus, обложки, Dynamic Accent, Windows SMTC, системный трей, 3 режима окна (`Normal` / `Shade` / `CompactArtwork`), вкладки плейлистов, очередь «Играть следующим», Drag & Drop индикатор вставки, сортировка по формату/битрейту `↑/↓`, интернет-радио (Icecast/Shoutcast + ICY + `.pls`), таймер сна, авто-закладки (> 15 мин), выбор устройства и API вывода (WaveOutEvent / WASAPI Shared / WASAPI Exclusive), Gapless Playback, Crossfade 1–10 с, ReplayGain (включая Opus R128 и peak-защиту) и Preamp.

Логичные направления на **Этап 5** (`v0.22.0-beta.1`) и финальную подготовку к **`1.0.0`**:

1. **Интеграция с Windows Shell и текстами песен**:
   - **Single Instance IPC + аргументы командной строки**: открытие аудиофайлов и плейлистов двойным кликом из Проводника («Открыть с помощью» / перетаскивание на `.exe`) в уже запущенное окно Simple Winamp без создания второго процесса.
   - **Синхронизированные тексты песен (`.lrc` / встроенные теги `USLT`/`SYLT`)**: компактная панель с автопрокруткой и подсветкой текущей строки.
2. **Расширение эквалайзера и аудиоудобств**:
   - **10-полосный эквалайзер** (с автомиграцией пользовательских 5-полосных пресетов из `equalizerSettings.xml`).
   - Автопереключение вывода по событию `IMMNotificationClient` (горячее подключение/отключение USB-наушников или Bluetooth-гарнитуры).
3. **Подготовка к стабильному релизу `1.0.0`** (только по явному запросу пользователя):
   - Ручное приёмочное тестирование `PortableWin64` `.exe` на Windows 10 и Windows 11 (включая WASAPI Shared/Exclusive на разных ЦАП/наушниках, Gapless на live-альбомах, ReplayGain на MP3/FLAC/Opus, живые Icecast/Shoutcast станции, DPI 100%/125%/150%, SMTC, трей, 3 режима, вкладки, закладки).
   - Оценка предупреждения `NETSDK1244` (`IncludeAllContentForSelfExtract`) и финальные release notes.
   - Выход из беты (`0.x.y-beta.N` → `1.0.0`) в `Properties/AssemblyInfo.cs`.
