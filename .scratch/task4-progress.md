# Task_4 (Simple Winamp WPF, .NET 11) — Прогресс, архитектура и следующие шаги

**Дата фиксации:** 2026-12-20  
**Актуальная версия приложения:** `0.19.0-beta.1` (SemVer 2.0.0, единый источник — `HW2_Shvaiko_V2/Task_4/Properties/AssemblyInfo.cs`: `0.19.0.0` / `0.19.0.1` / `0.19.0-beta.1`)  
**Актуальный коммит кода:** `0a718d3` (`main`, после реализации Этапа 2 `ce88657` и фиксации стабильной папки публикации)  
**Область разработки:** строго `HW2_Shvaiko_V2/Task_4/` и `HW2_Shvaiko_V2/Task_4.Tests/` (`Task_1`, `Task_2`, `Task_3` и `Task_3.Tests` — эталонные, не изменяются)  
**Платформа:** WPF / .NET 11 (`net11.0-windows10.0.19041.0`, полная совместимость с Windows 10 2004+ и Windows 11)  
**NuGet-зависимости (`Task_4.csproj`):** `NAudio 2.2.1`, `TagLibSharp 2.3.0`, `NAudio.Vorbis 1.5.0`, `Concentus.Oggfile 1.0.7` (транзитивно `Concentus 2.2.2`, чисто managed Ogg Opus)  
**Статус сборки, тестов и публикации:**
- `dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release`: **0 ошибок, 0 предупреждений**.
- `dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release`: **203 / 203 тестов пройдено** (`0` ошибок, `0` пропущено; используется нативный `MSTestRunner`).
- `dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64`: строго один автономный `HW2_Shvaiko_V2/Task_4/bin/Release/publish/win-x64/Task_4.exe` (~101.6 МБ, `FileVersion=0.19.0.1`, `ProductVersion=0.19.0-beta.1`).

---

## 1. Хронология выполненных этапов Task_4

| Версия | Коммит | Что реализовано | Спецификация |
| --- | --- | --- | --- |
| `0.16.0-beta.1` / `0.16.1-beta.1` | `da20bcb`, `493efd7` | Миграция `Task_3` → `Task_4` на .NET 11, современный редизайн WPF-интерфейса (векторные Path-иконки, светлая и тёмная темы), автономная Single-File публикация `PortableWin64` (`IncludeAllContentForSelfExtract=true`). | `.scratch/task4-dotnet11-migration/spec.md` |
| `0.17.0-beta.1` / `0.17.1-beta.1` | `3c4da01`, `56b26b2` | Бесшовный `WindowChrome` с кастомной шапкой и DWM-темой диалогов, 60+ FPS аппаратный `DrawingVisual`-визуализатор (`SpectrumVisualizerControl`) с дельта-временем и реакцией на бас, плавные анимации панели эквалайзера и бегущей строки. | `.scratch/task4-chrome-animations/spec.md` |
| `0.18.0-beta.1` | `c7d14f0`, `44e9195` | **Этап 1:** Lossless и дополнительные форматы (`.flac`, `.m4a` AAC/ALAC, `.ogg` Vorbis/Opus, `.opus`, `.wav`, `.aiff`/`.aif`), обложки альбомов (встроенные TagLib# + фолбэк на `cover`/`folder`/`front` в папке трека), опция **Dynamic Accent** с WCAG AA контрастом и 60 FPS плавной интерполяцией замороженных кистей. | `.scratch/task4-lossless-artwork/spec.md`, `.scratch/task4-lossless-artwork/status.md` |
| `0.19.0-beta.1` | `ce88657`, `0a718d3` | **Этап 2:** Переход на `net11.0-windows10.0.19041.0`, нативный **Windows SMTC** (метаданные, обложка, статус, `TimelineProperties` и seek, кнопки управления), расширение системного трея (`CloseToTray`, умный ЛКМ-клик, подменю режимов), **3 режима окна** (`Normal`, классическая Winamp-шторка `Shade` ~36 px с мини-спектром, квадратный мини-плеер с обложкой `CompactArtwork` 260×260), явное закрепление `AlwaysOnTop` (`Topmost`), постоянная папка публикации `bin\Release\publish\win-x64\`. | `.scratch/task4-windows-smtc-modes/spec.md` |

---

## 2. Текущая архитектура (WPF MVVM)

```text
HW2_Shvaiko_V2/Task_4/
├── Task_4.csproj                           # net11.0-windows10.0.19041.0, WPF + UseWindowsForms, NAudio/TagLibSharp/NAudio.Vorbis/Concentus.Oggfile
├── App.xaml / App.xaml.cs                  # Composition Root + глобальные стили (DynamicResource), стартовый словарь темы
├── Images/                                 # songplaylist.ico и ресурсы окна
├── Themes/
│   ├── LightTheme.xaml                     # Словарь ресурсов светлой темы (100% паритет ключей с DarkWinampTheme.xaml)
│   └── DarkWinampTheme.xaml                # Словарь ресурсов классической тёмной темы Winamp
├── Properties/
│   ├── AssemblyInfo.cs                     # Единый источник SemVer 2.0.0 (`0.19.0-beta.1`), TargetPlatform/SupportedOSPlatform Windows10.0.19041.0, InternalsVisibleTo("Task_4.Tests")
│   ├── PublishProfiles/PortableWin64.pubxml# Self-contained single-file win-x64 → bin\Release\publish\win-x64\Task_4.exe
│   └── Resources.resx / .Designer.cs       # Централизованные русскоязычные строки статусов, меню, диалогов и фильтров
├── Models/
│   ├── WindowViewMode.cs                   # Режимы окна: Normal, Shade, CompactArtwork
│   ├── SmtcState.cs                        # Неизменяемые снимки SmtcMediaState и SmtcTimelineState для Windows SMTC
│   ├── DynamicAccentPalette.cs             # Расчёт WCAG AA контрастной акцентной палитры отдельно для Light и Dark тем
│   ├── SessionState.cs                     # Персистентное состояние сессии (трек, позиция, громкость/Mute/баланс, Shuffle/Repeat, WindowBounds, Theme, DynamicAccentEnabled, WindowMode + legacy IsCompactMode, AlwaysOnTop, VisualizerMode/Style, MinimizeToTray, CloseToTray, ShowTrackNotifications, GlobalHotkeysEnabled, FadeDurationMs, CrossfadeDurationSeconds, SleepTimerDefaultAction)
│   ├── TrayIconState.cs                    # Снимок состояния трея (подсказка <= 63 симв., Play/Mute/Hidden, MinimizeToTray, CloseToTray, WindowMode, форматирование уведомлений)
│   ├── TrackItem.cs / TrackDetails.cs / TrackTagEditData.cs
│   ├── PlayList.cs / PlaybackSession.cs / WindowBounds.cs / DurationFormatter.cs
│   ├── EqualizerBandDefinition.cs / EqualizerPresets.cs / EqualizerSettings.cs
│   └── AppTheme.cs / AudioFadePresets.cs / CrossfadePresets.cs / SleepTimer*.cs / GlobalHotkey*.cs / Visualizer*.cs / AudioSpectrumSnapshot.cs
├── Services/
│   ├── WindowsSmtcService.cs               # Нативный WinRT SystemMediaTransportControls через combase.dll RoGetActivationFactory + ISystemMediaTransportControlsInterop (vtable slot 6), async InMemoryRandomAccessStream для обложек, 1s throttle для Timeline, Dispatcher marshalling, no-op fallback
│   ├── ISystemMediaTransportControlsService.cs
│   ├── AudioStreamReaderFactory.cs         # Единая фабрика декодеров (IAudioStreamReader): StandardAudioStreamReader (MP3/WAV/FLAC/M4A/AIFF), VorbisAudioStreamReader (Ogg Vorbis), OggOpusAudioStreamReader (managed Concentus Opus + автодетект OpusHead для .ogg)
│   ├── NAudioPlayerService.cs              # DSP-движок: IAudioStreamReader → AudioFormatNormalizer → DeckEnvelopeSampleProvider → DualDeckMixerSampleProvider (Crossfade) → EqualizerSampleProvider (5-band EQ + Soft Fade + limiter) → AudioAnalyzerSampleProvider (FFT/VU/Oscilloscope) → WaveOutEvent
│   ├── TagLibTrackMetadataService.cs       # Единая точка истины SupportedExtensions (.mp3/.wav/.flac/.m4a/.ogg/.opus/.aiff/.aif), чтение/запись тегов TagLib#, извлечение обложки с фолбэком на cover/folder/front (.jpg/.jpeg/.png) в папке трека (<= 10 МБ, проверка сигнатур)
│   ├── CoverColorExtractor.cs              # Извлечение доминирующего акцентного цвета из обложки (24 сектора оттенка, фильтрация ахроматики/крайних яркостей, null для Ч/Б обложек)
│   ├── WinFormsTrayIconService.cs          # NotifyIcon + ContextMenuStrip (умный ЛКМ, Двойной ЛКМ, Play/Pause/Next/Prev/Stop/Mute, MinimizeToTray, CloseToTray, подменю «Режим окна», уведомления, Выход)
│   ├── Win32GlobalHotkeyService.cs         # 12 глобальных Win32-клавиш (медиа + Ctrl+Alt) через скрытое HWND_MESSAGE окно
│   ├── XmlPlaylistStorageService.cs / M3uPlaylistCodec.cs / XmlEqualizerSettingsService.cs / XmlSessionStateService.cs
│   ├── AppDataPathResolver.cs / FileErrorLogService.cs / AssemblyAppVersionProvider.cs / WpfDialogService.cs / WpfAudioPlayerService.cs
├── ViewModels/
│   ├── MainViewModel.cs                    # Центральная координация: воспроизведение, поиск/фильтрация, мультивыделение, сортировка/дедупликация, редактор тегов, Soft Fade, Crossfade, таймер сна, обложка + Dynamic Accent, SMTC, трей, глобальные клавиши, 3 режима окна + AlwaysOnTop, асинхронное восстановление сессии с защитой ранних правок
│   ├── EqualizerViewModel.cs / EqualizerBandViewModel.cs / TagEditorViewModel.cs / InputPromptViewModel.cs / RelayCommand.cs / ViewModelBase.cs
└── Views/
    ├── MainWindow.xaml / .xaml.cs          # WindowChrome + WindowModeHost: GridMain (Normal), ShadeModeBar (~36 px с мини-спектром ShadeSpectrumVisualizer и бегущей строкой), CompactArtworkCard (260×260 обложка + градиентный scrim + перемотка); контекстное меню ПКМ WindowModeSelectMenu; CloseToTray в Closing; Topmost-синхронизация; сохранение полных размеров обычного окна
    ├── SpectrumVisualizerControl.cs        # Аппаратный 60+ FPS DrawingVisual-визуализатор (используется и в Normal, и в Shade Mode; отключается в CompactArtwork)
    ├── ThemeManager.cs                     # Переключение Light/Dark + слой-словарь DynamicAccent с 60 FPS плавной интерполяцией замороженных кистей (300 мс, CubicEase)
    ├── NativeWindowThemeHelper.cs          # DWM immersive dark mode для заголовков диалогов и расчёт отступов Maximized-окна
    └── TagEditorWindow.xaml / InputPromptWindow.xaml
```

### Ключевые архитектурные инварианты и технические заметки

1. **Composition Root (`App.xaml.cs`)**: `MainWindow` принимает готовый `MainViewModel` через конструктор и не конструирует сервисы напрямую.
2. **Аудиоконвейер и форматы**: `TagLibTrackMetadataService.SupportedExtensions` — единственный источник поддерживаемых расширений для `OpenFileDialog`, Drag & Drop, рекурсивного сканера папок и декодера `AudioStreamReaderFactory`. Все форматы нормализуются в общий поток `DualDeckMixerSampleProvider` (44.1 кГц стерео), поэтому Dual-Deck Crossfade, 5-band EQ, Soft Fade и FFT-визуализатор работают одинаково для MP3, FLAC, ALAC/M4A, Ogg Vorbis, Opus, WAV и AIFF.
3. **Заморозка ресурсов WPF и Dynamic Accent**: `Application.Current.Resources` автоматически замораживает `Freezable`-кисти. `ThemeManager` не анимирует кисти через `BeginAnimation`, а заменяет отдельный overlay-словарь замороженными (`Freeze()`) кистями по 60 FPS `DispatcherTimer` (300 мс `CubicEase`, 0% CPU в покое).
4. **WinRT SMTC без UWP-зависимостей**: `WindowsSmtcService` получает `SystemMediaTransportControls` через `combase.dll` `RoGetActivationFactory` + `ISystemMediaTransportControlsInterop` для HWND главного окна WPF и корректно работает внутри однофайлового `PortableWin64` `.exe` на Windows 10 (19041+) и Windows 11.
5. **Сохранение геометрии окна**: При переходе `Normal → Shade → CompactArtwork` и выходе из приложения в любом компактном режиме сохраняются полные размеры обычного окна (`_expandedWindowWidth` / `_expandedWindowHeight`), а `AlwaysOnTop` управляется исключительно пользователем и не сбрасывается при смене режимов.
6. **Нативный `MSTestRunner` в `Task_4.Tests.csproj`**: Используются `<OutputType>Exe</OutputType>`, `<EnableMSTestRunner>true</EnableMSTestRunner>` и `<TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>` — обходит проблемы TCP loopback handshake классического `vstest` на .NET 11; все 203 теста стабильно проходят через `dotnet test` за ~20 с.
7. **Стабильный путь Single-File публикации**: `<PublishDir>bin\Release\publish\win-x64\</PublishDir>` в `PortableWin64.pubxml` не зависит от смены TFM / Windows SDK.

---

## 3. Команды сборки, тестов, публикации и запуска

```powershell
# Сборка (Release)
dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release

# Полный прогон тестов (203/203)
dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release

# Публикация в один автономный exe (win-x64)
dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64

# Запуск опубликованного плеера (постоянный путь)
Start-Process ".\HW2_Shvaiko_V2\Task_4\bin\Release\publish\win-x64\Task_4.exe" -WorkingDirectory ".\HW2_Shvaiko_V2\Task_4\bin\Release\publish\win-x64"
```

---

## 4. Следующие шаги (кандидаты на Этап 3+ и выход в `1.0.0`)

На текущий момент закрыты миграция на .NET 11, современный UI/WindowChrome, 60 FPS визуализатор, Lossless/Ogg/Opus форматы, обложки, Dynamic Accent, Windows SMTC, системный трей и 3 режима окна (`v0.19.0-beta.1`). Логичные следующие направления развития:

1. **Этап 3 — Расширение аудиодвижка и библиотеки (предлагаемые варианты для выбора):**
   - **Выбор устройства вывода и WASAPI** (Shared / Exclusive режим, переключение аудиоустройств на лету, автопереподключение при смене наушников/колонок).
   - **10-полосный эквалайзер + Preamp + ReplayGain** (чтение тегов `REPLAYGAIN_TRACK_GAIN` / `REPLAYGAIN_ALBUM_GAIN` для выравнивания громкости между треками, сохранение совместимости с пресетами).
   - **Мульти-плейлисты (вкладки плейлистов) и медиатека / очередь воспроизведения ("Play Next" / Queue)** для удобной работы с большими коллекциями.
   - **Синхронизированные тексты песен (`.lrc` / встроенные `USLT`/`SYLT` теги)** с панелью караоке-подсветки текущей строки.
   - **Ассоциация аудиофайлов и передача аргументов командной строки (Single Instance IPC)**: открытие треков двойным кликом из Проводника в уже запущенный экземпляр плеера без создания второго окна.
2. **Подготовка к стабильному релизу `1.0.0`** (только по явному запросу пользователя):
   - Ручная проверка всех сценариев на чистой Windows 10 и Windows 11 (включая `PortableWin64` single-file `.exe`, SMTC, трей, 3 режима, DPI scaling 100%/125%/150%).
   - Оценка предупреждения `NETSDK1244` (`IncludeAllContentForSelfExtract` в `PortableWin64.pubxml` vs совместимость WPF single-file) и финальная полировка README/release notes.
   - Выход из беты (`0.x.y-beta.N` → `1.0.0`) в `Properties/AssemblyInfo.cs`.
