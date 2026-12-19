# Task_4 Stage 1 — Handoff Status (v0.18.0-beta.1)

- **Статус**: Этап 1 завершён и верифицирован (`Release` build, 196/196 тестов, `PortableWin64` single-file publish).
- **Версия сборки**: `0.18.0-beta.1` (`AssemblyVersion("0.18.0.0")`, `AssemblyFileVersion("0.18.0.1")`, `AssemblyInformationalVersion("0.18.0-beta.1")`) в `HW2_Shvaiko_V2/Task_4/Properties/AssemblyInfo.cs`.
- **Базовый коммит реализации**: `c7d14f0` (`feat(Task_4): add lossless formats, album artwork and dynamic accent (v0.18.0-beta.1)`).
- **Спецификация**: `.scratch/task4-lossless-artwork/spec.md`.
- **Границы репозитория**: вся разработка ведётся строго в `HW2_Shvaiko_V2/Task_4/` и `HW2_Shvaiko_V2/Task_4.Tests/`. Эталонные `Task_1`, `Task_2`, `Task_3` и `Task_3.Tests` не изменялись.

---

## 1. Поддерживаемые аудиоформаты и декодеры

- **Единый источник истины**: `TagLibTrackMetadataService.SupportedExtensions` (используется в `OpenFileDialog`, Drag & Drop `CanAcceptDroppedPaths`, рекурсивном сканере папок `LoadFromFolderAsync` и синхронизирован в `Properties/Resources.resx`):
  - `.mp3`, `.wav`, `.flac`, `.m4a` (AAC и ALAC), `.ogg` (Vorbis и Opus-in-Ogg), `.opus`, `.aiff`, `.aif`.
- **NuGet-зависимости (`Task_4.csproj`, .NET 11 `net11.0-windows`)**:
  - `NAudio` `2.2.1`
  - `TagLibSharp` `2.3.0`
  - `NAudio.Vorbis` `1.5.0` (managed Ogg Vorbis через `NVorbis`)
  - `Concentus.Oggfile` `1.0.7` (транзитивно `Concentus` `2.2.2`, чисто managed Ogg Opus без нативных DLL; `OpusCodecFactory.AttemptToUseNativeLibrary = false`)
- **Аудиодвижок (`Services/AudioStreamReaderFactory.cs` + `Services/NAudioPlayerService.cs`)**:
  - Введена внутренняя абстракция `IAudioStreamReader : ISampleProvider, IDisposable` (`CurrentTime` get/set, `TotalTime`).
  - `StandardAudioStreamReader` — обёртка над `NAudio.Wave.AudioFileReader` (`.mp3`, `.wav`, `.flac`, `.m4a`, `.aiff`, `.aif`).
  - `VorbisAudioStreamReader` — обёртка над `NAudio.Vorbis.VorbisWaveReader` с явным владением `FileStream` и гарантированным `Dispose()` при ошибке конструктора на повреждённом `.ogg`.
  - `OggOpusAudioStreamReader` — managed-декодер Ogg Opus (48 kHz IEEE Float, парсинг `OpusHead` для числа каналов и `preSkip`, оценка `TotalTime` через `OpusOggReadStream.TotalTime` с фолбэком на granule position последней Ogg-страницы, поддержка `CurrentTime` / seek).
  - Для `.ogg` выполняется автоопределение кодека по сигнатуре первой Ogg-страницы (`OpusHead` → `OggOpusAudioStreamReader`, иначе `VorbisAudioStreamReader`).
  - Все форматы проходят через единый DSP-конвейер: `AudioFormatNormalizer` → `DualDeckMixerSampleProvider` (Dual-Deck Crossfade) → `EqualizerSampleProvider` (5-band EQ + Soft Fade) → `AudioAnalyzerSampleProvider` (FFT/VU/Oscilloscope) → `WaveOutEvent`.

## 2. Обложки альбомов

- **Приоритет загрузки в `TagLibTrackMetadataService.ReadTrackDetails()`**:
  1. Встроенная картинка из тегов TagLib# (`PictureType.FrontCover` → первая валидная картинка).
  2. Фолбэк-поиск в папке трека по приоритету имён `cover` → `folder` → `front` и расширений `.jpg` → `.jpeg` → `.png` (без учёта регистра на Windows).
- **Защита и краевые случаи**:
  - Проверка лимита размера (`MaxCoverArtBytes = 10 МБ`) и валидация сигнатуры изображения (`JPEG`, `PNG`, `GIF`, `BMP`, `WebP`).
  - Фолбэк на папку срабатывает при отсутствии встроенной обложки, для файлов без тегов (например, чистый `.wav`), при ошибке чтения тегов и при повреждённой встроенной картинке.
- **UI**: макет карточки «Сейчас играет» сохранён (`BtnCoverArt` 52×52 + всплывающий `TrackDetailsPopup` 92×92 + SVG-заглушка ноты при `HasCoverArt == false` + аудио-реактивное свечение).

## 3. Dynamic Accent (динамический акцент из обложки)

- **Настройка и сохранение**:
  - Чекбокс-пункт `MenuDynamicAccent` («Динамический акцент из обложки») в выпадающем меню шапки `TrayOptionsMenu` (`Views/MainWindow.xaml`).
  - По умолчанию `false` (opt-in), сохраняется в `SessionState.DynamicAccentEnabled` (`sessionState.xml`, обратная совместимость со старыми XML + защита `_hasUserModifiedDynamicAccent` при асинхронной загрузке в `MainViewModel`).
- **Извлечение цвета (`Services/CoverColorExtractor.cs`)**:
  - Анализирует декодированную обложку (уменьшенную до ~48×48), отбрасывая прозрачные, почти чёрные/белые и тусклые пиксели; выбирает доминирующий насыщенный цветовой кластер (24 сектора оттенка со сглаживанием по окну).
  - Для монохромных / чёрно-белых / ахроматических обложек возвращает `null` (плавный откат к базовому акценту темы).
- **Контрастная палитра (`Models/DynamicAccentPalette.cs`)**:
  - Строится отдельно для `AppTheme.Dark` и `AppTheme.Light` с гарантией **WCAG AA**: ≥ 4.5:1 для текста/иконок (`AccentForegroundBrush`, `CheckBoxCheckBrush`, `TrackPlayingForegroundBrush` на фоне списка и выделения) и ≥ 3.0:1 для контролов/ползунков/рамок. Проверено тестами по всему цветовому кругу 0°–360° (шаг 10°).
  - Окрашивается сбалансированный набор токенов (`Accent*`, `CheckBoxCheckBrush`, `SliderAccent/Fill/ThumbBorder`, `ActiveToggle*`, `ActionButtonHoverBorderBrush`, `IconButtonHoverBorderBrush`, `PopupBorderBrush`, `ListSelection*`, `CoverPlayingBorderBrush`, `CoverReactiveGlowColor`, `PlayButtonGlowEffect`, `TrackPlayingForeground/Glow`).
  - LCD-таймер (`DisplayTimeForegroundBrush`) и палитры FFT-визуализатора (`Visualizer*`) остаются нетронутыми.
- **Плавное обновление и жизненный цикл (`Views/ThemeManager.cs`, `MainViewModel.cs`, `MainWindow.xaml.cs`)**:
  - Базовые словари `LightTheme.xaml` и `DarkWinampTheme.xaml` остаются замороженными и со 100% паритетом ключей.
  - Поверх базовой темы подключается отдельный слой-словарь `DynamicAccent` с замороженными (`Freeze()`) кистями, который плавно интерполируется за 300 мс (`CubicEase`, 60 FPS `DispatcherTimer`, 0% CPU в покое). Такой подход гарантирует отсутствие `InvalidOperationException` от авто-заморозки ресурсов в `Application.Current.Resources`.
  - `MainViewModel.CurrentCoverAccentSeedColor` кэширует извлечённый цвет текущей обложки; `EffectiveDynamicAccentSeedColor` возвращает цвет только когда `DynamicAccentEnabled == true` и `PlaybackState != Stopped`.
  - При смене темы `Light ↔ Dark` цвет текущей обложки мгновенно переадаптируется под новую тему без повторного чтения файла. При `Stop`, `Unload`, отсутствии/монохромности обложки или выключении опции выполняется плавный возврат к базовому акценту темы.

## 4. Текущее состояние сборки, тестов и публикации

- `Task_4.Tests.csproj` использует нативный `MSTestRunner` (`EnableMSTestRunner=true`, `TestingPlatformDotnetTestSupport=true`, `OutputType=Exe`) — работает через named pipes без проблем TCP-сокета VSTest на .NET 11.
- Тесты: **196/196 пройдено** (`LosslessArtworkAndDynamicAccentTests.cs` + обновлённый `PlayerFeaturesTests.cs` + все существующие наборы).
- Публикация `PortableWin64`: один автономный `HW2_Shvaiko_V2/Task_4/bin/Release/net11.0-windows/win-x64/publish/Task_4.exe` (~88.1 МБ, `FileVersion=0.18.0.1`, `ProductVersion=0.18.0-beta.1`).

### Команды для быстрого продолжения на втором ПК

```powershell
git pull origin main
dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release
dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release
dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64
```
