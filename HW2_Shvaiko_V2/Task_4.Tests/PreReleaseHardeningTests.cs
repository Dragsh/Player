using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class PreReleaseHardeningTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SimpleWinampHardening_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void MainViewModel_EarlyShutdownBeforeInitializeCompletes_DoesNotOverwritePersistedFiles()
        {
            var eqGate = new TaskCompletionSource<EqualizerSettingsLoadResult>();
            var sessionGate = new TaskCompletionSource<SessionStateLoadResult>();
            var playlistGate = new TaskCompletionSource<PlaylistLoadResult>();

            var eqStorage = new FakeEqualizerSettingsService
            {
                OnLoadAsync = (p, ct) => eqGate.Task
            };
            var sessionStorage = new FakeSessionStateService
            {
                OnLoadAsync = (p, ct) => sessionGate.Task
            };
            var playlistStorage = new FakePlaylistStorageService
            {
                OnLoadAsync = (p, ct) => playlistGate.Task
            };

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                eqStorage,
                sessionStorage);

            Task initTask = vm.InitializeAsync();
            Assert.IsFalse(initTask.IsCompleted);

            vm.Shutdown();

            Assert.AreEqual(0, playlistStorage.SavedCalls.Count, "Ранний Shutdown не должен перезаписывать незагруженный плейлист.");
            Assert.AreEqual(0, eqStorage.SavedCalls.Count, "Ранний Shutdown не должен перезаписывать незагруженные настройки эквалайзера.");
            Assert.AreEqual(0, sessionStorage.SavedCalls.Count, "Ранний Shutdown не должен перезаписывать незагруженную сессию.");

            // Завершаем висящие задачи, чтобы не оставлять незавершённых продолжений.
            eqGate.TrySetCanceled();
            sessionGate.TrySetCanceled();
            playlistGate.TrySetCanceled();

            // Если пользователь явно изменил настройку до завершения загрузки, сохраняется только изменённое хранилище.
            var eqGate2 = new TaskCompletionSource<EqualizerSettingsLoadResult>();
            var eqStorage2 = new FakeEqualizerSettingsService { OnLoadAsync = (p, ct) => eqGate2.Task };
            var sessionStorage2 = new FakeSessionStateService { OnLoadAsync = (p, ct) => new TaskCompletionSource<SessionStateLoadResult>().Task };
            var playlistStorage2 = new FakePlaylistStorageService { OnLoadAsync = (p, ct) => new TaskCompletionSource<PlaylistLoadResult>().Task };

            var vm2 = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage2,
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                eqStorage2,
                sessionStorage2);

            _ = vm2.InitializeAsync();
            vm2.Equalizer.IsEnabled = false;
            vm2.Shutdown();

            Assert.AreEqual(1, eqStorage2.SavedCalls.Count, "Изменённые пользователем настройки эквалайзера должны сохраниться.");
            Assert.AreEqual(0, sessionStorage2.SavedCalls.Count);
            Assert.AreEqual(0, playlistStorage2.SavedCalls.Count);
            eqGate2.TrySetCanceled();
        }

        [TestMethod]
        public async Task EqualizerViewModel_EarlyEditPreservesLoadedUserPresets_AndKeepsComboSelection()
        {
            var eqGate = new TaskCompletionSource<EqualizerSettingsLoadResult>();
            var eqStorage = new FakeEqualizerSettingsService { OnLoadAsync = (p, ct) => eqGate.Task };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                eqStorage,
                new FakeSessionStateService()))
            {
                Task initTask = vm.InitializeAsync();

                // Пользователь успевает переключить Bypass и сдвинуть ползунок до завершения чтения файла.
                vm.Equalizer.IsEnabled = false;
                vm.Equalizer.Bands[0].GainDb = 5.0;

                eqGate.SetResult(new EqualizerSettingsLoadResult(true, new EqualizerSettings
                {
                    IsEnabled = true,
                    PresetName = "Rock",
                    BandGains = new List<double> { 4, 2, 0, 2, 4 },
                    UserPresets = new List<EqualizerUserPreset>
                    {
                        new EqualizerUserPreset
                        {
                            Name = "Night Vocal",
                            BandGains = new List<double> { -2, 0, 3, 2, 1 }
                        }
                    }
                }));

                await initTask;

                Assert.IsFalse(vm.Equalizer.IsEnabled, "Ранний выбор Bypass не должен перезаписываться.");
                Assert.AreEqual(5.0, vm.Equalizer.Bands[0].GainDb, 0.001, "Раннее изменение полосы не должно перезаписываться.");
                Assert.AreEqual(1, vm.Equalizer.UserPresets.Count, "Пользовательские пресеты с диска не должны теряться при ранней правке.");
                Assert.AreEqual("Night Vocal", vm.Equalizer.UserPresets[0].Name);
                CollectionAssert.Contains(vm.Equalizer.PresetNames, "Night Vocal");

                // Перезапись уже выбранного пользовательского пресета обязана уведомить UI о SelectedPresetName.
                vm.Equalizer.SelectedPresetName = "Night Vocal";
                int selectedPresetNotifications = 0;
                vm.Equalizer.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(EqualizerViewModel.SelectedPresetName))
                        selectedPresetNotifications++;
                };

                Assert.IsTrue(vm.Equalizer.SaveUserPreset("Night Vocal"));
                Assert.IsTrue(selectedPresetNotifications > 0, "После RebuildPresetNames должно приходить уведомление SelectedPresetName.");
                Assert.AreEqual("Night Vocal", vm.Equalizer.SelectedPresetName);
            }
        }

        [TestMethod]
        public void SleepTimer_CancelAndTrackEndDuringPreFade_RestoreAudioAndStopCleanly()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("First", path: @"C:\Music\First.mp3");
            TrackItem t2 = TestData.CreateTrack("Second", path: @"C:\Music\Second.mp3");
            playList.AddTracks(new[] { t1, t2 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            using (var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService()))
            {
                vm.FadeDurationMs = 500;
                vm.PlayCommand.Execute(null);
                Assert.IsTrue(vm.IsPlaying);

                // 1. Отмена таймера сна во время 3-секундного pre-fade восстанавливает громкость.
                var t0 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
                vm.StartSleepTimer(TimeSpan.FromSeconds(10), t0);
                vm.TickSleepTimer(t0.AddSeconds(8));
                Assert.AreEqual(1, audio.FadeOutCalls.Count);

                vm.CancelSleepTimer();
                Assert.AreEqual(1, audio.CancelFadeOutCalls.Count, "Отмена таймера сна должна отменять активный pre-fade.");

                // 2. Окончание трека во время pre-fade не должно запускать следующий трек.
                vm.StartSleepTimer(TimeSpan.FromSeconds(10), t0);
                vm.TickSleepTimer(t0.AddSeconds(8));
                Assert.AreEqual(2, audio.FadeOutCalls.Count);

                audio.RaiseMediaEnded();
                Assert.AreSame(t1, session.CurrentTrack, "Окончание трека во время pre-fade не должно переключать на следующий трек.");
                Assert.IsFalse(vm.IsPlaying);
                Assert.AreEqual(SleepTimerMode.Off, vm.SleepTimerMode);

                // 3. Запоздалое MediaEnded при состоянии Paused игнорируется.
                vm.PlayCommand.Execute(null);
                vm.PauseCommand.Execute(null);
                Assert.AreEqual(Task_4.Models.PlaybackState.Paused, vm.PlaybackState);

                audio.RaiseMediaEnded();
                Assert.AreEqual(Task_4.Models.PlaybackState.Paused, vm.PlaybackState);
                Assert.AreSame(t1, session.CurrentTrack);
            }
        }

        [TestMethod]
        public void AudioDsp_NaNFiltering_CrossfadeGuards_AndReleaseInactiveLocks_WorkSafely()
        {
            // 1. NaN/Infinity сэмпл не отравляет BiQuadFilter в EqualizerSampleProvider.
            var source = new NaNThenSineSampleProvider(44100, 2);
            var eq = new EqualizerSampleProvider(source)
            {
                IsEnabled = true,
                Volume = 100
            };
            eq.SetBandGain(0, 6.0);
            eq.SetBandGain(2, 6.0);

            var buffer = new float[2048];
            int read = eq.Read(buffer, 0, buffer.Length);
            Assert.AreEqual(buffer.Length, read);

            bool hasNonZeroAfterNaN = false;
            for (int i = 100; i < buffer.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(buffer[i]) || float.IsInfinity(buffer[i]), $"Обнаружен NaN/Infinity на индексе {i}.");
                if (Math.Abs(buffer[i]) > 0.001f)
                    hasNonZeroAfterNaN = true;
            }
            Assert.IsTrue(hasNonZeroAfterNaN, "После одиночного NaN фильтр должен оставаться рабочим и выдавать сигнал.");

            // 2. Реальный NAudioPlayerService: CancelFadeOut, ReleaseInactiveFileLocks и clamp при остатке < 100 мс.
            string wavA = System.IO.Path.Combine(_tempDir, "deckA.wav");
            string wavB = System.IO.Path.Combine(_tempDir, "deckB.wav");
            GenerateSineWav(wavA, sampleRate: 44100, channels: 2, durationSeconds: 2.0, frequencyHz: 440.0);
            GenerateSineWav(wavB, sampleRate: 48000, channels: 2, durationSeconds: 2.0, frequencyHz: 660.0);

            using (var player = new NAudioPlayerService())
            {
                player.Load(wavA);
                Assert.IsTrue(player.HasMedia);
                player.Play();
                player.FadeOut(2000);
                player.CancelFadeOut(50);

                // Перематываем почти в конец (< 100 мс остаток) и запускаем кроссфейд.
                player.Position = TimeSpan.FromMilliseconds(1950);
                bool started = player.TryCrossfadeTo(wavB, 4000, out string err);
                Assert.IsTrue(started, err);

                // Синхронное освобождение неактивной деки позволяет открыть wavA на запись без Unload активного wavB.
                player.ReleaseInactiveFileLocks();
                Assert.IsTrue(player.HasMedia);
                using (FileStream fs = File.Open(wavA, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsTrue(fs.CanWrite);
                }

                player.Unload();
            }
        }

        [TestMethod]
        public async Task TagEditor_ConcurrencyGuard_LiveStateRestore_AndMultiArtistRoundTrip()
        {
            // 1. Multi-artist round-trip через реальный TagLibTrackMetadataService.
            string sourceMp3 = FindBundledSampleMp3();
            Assert.IsNotNull(sourceMp3, "Для интеграционного теста требуется эталонный MP3-файл в Task_4.");

            string tempMp3 = System.IO.Path.Combine(_tempDir, "multi_artist.mp3");
            File.Copy(sourceMp3, tempMp3);

            var realMetadata = new TagLibTrackMetadataService();
            var edit = new TrackTagEditData(tempMp3, "Collab Song", "Artist A, Artist B", "Split Album", "2024", "Rock");
            await realMetadata.SaveTrackTagsAsync(tempMp3, edit);

            TrackLoadResult reloaded = await realMetadata.LoadFromFilesAsync(new[] { tempMp3 });
            Assert.AreEqual(1, reloaded.Tracks.Count);
            Assert.AreEqual("Artist A, Artist B", reloaded.Tracks[0].Artist, "Нельзя обрезать многозначный список исполнителей до FirstAlbumArtist.");

            // 2. Пауза во время async SaveTrackTagsAsync не должна перебиваться устаревшим wasPlaying.
            var saveGate = new TaskCompletionSource<TrackTagEditData>();
            var playList = new PlayList();
            TrackItem active = TestData.CreateTrack("Active", "Old", "03:00", @"C:\Music\Active.mp3", album: "Alb", year: "2020", genre: "Rock");
            playList.AddTrack(active);

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var editedTags = new TrackTagEditData(active.Path, "Active New", "New Artist", "Alb", "2020", "Rock");
            var dialog = new FakeDialogService
            {
                OnEditTrackTags = _ => editedTags
            };
            var metadata = new FakeTrackMetadataService
            {
                OnSaveTrackTagsAsync = (path, tags, ct) => saveGate.Task
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService()))
            {
                vm.PlayCommand.Execute(null);
                vm.SelectedTrack = active;
                int playCallsBefore = audio.PlayCalls;

                Task editTask = ((AsyncRelayCommand)vm.EditCurrentTrackTagsCommand).ExecuteAsync(null);
                Assert.IsFalse(vm.EditSelectedTrackTagsCommand.CanExecute(null), "Общий флаг _isEditingTags должен блокировать параллельный запуск редактора.");
                Assert.AreEqual(1, audio.ReleaseInactiveFileLocksCalls, "Перед сохранением тегов должны освобождаться неактивные файловые дескрипторы.");

                // Пользователь ставит на паузу пока файл сохраняется.
                vm.PauseCommand.Execute(null);
                Assert.AreEqual(Task_4.Models.PlaybackState.Paused, vm.PlaybackState);

                saveGate.SetResult(editedTags);
                await editTask;

                Assert.AreEqual(Task_4.Models.PlaybackState.Paused, vm.PlaybackState);
                Assert.AreEqual(playCallsBefore, audio.PlayCalls, "finally в EditTrackTagsAsync не должен вызывать Play(), если трек поставили на паузу.");
            }
        }

        [TestMethod]
        public void AutoAdvance_ShuffleBrokenTracks_SkipsAllBrokenWithoutPollutingHistory()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("Good1", path: @"C:\Music\Good1.mp3");
            TrackItem t2Broken = TestData.CreateTrack("Broken2", path: @"C:\Music\Broken2.mp3");
            TrackItem t3Broken = TestData.CreateTrack("Broken3", path: @"C:\Music\Broken3.mp3");
            TrackItem t4Good = TestData.CreateTrack("Good4", path: @"C:\Music\Good4.mp3");
            playList.AddTracks(new[] { t1, t2Broken, t3Broken, t4Good });

            // RNG всегда выбирает индекс 0 (первый доступный битый трек Broken2 при игре Good1).
            var session = new PlaybackSession(playList, (min, max) => min);
            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromMinutes(3),
                FailLoadWithMessage = path => path.Contains("Broken") ? "Файл повреждён" : null
            };
            var errorLog = new FakeErrorLogService();

            using (var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                errorLog))
            {
                vm.IsShuffle = true;
                vm.PlayCommand.Execute(null);
                Assert.AreSame(t1, session.CurrentTrack);

                audio.RaiseMediaEnded();

                Assert.AreSame(t4Good, session.CurrentTrack, "Автопереход в Shuffle обязан найти единственный рабочий следующий трек.");
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreEqual(2, errorLog.Entries.Count);

                // История перемешивания не должна содержать битые треки.
                vm.PreviousCommand.Execute(null);
                Assert.AreSame(t1, session.CurrentTrack, "Кнопка Previous должна вернуть на Good1, минуя битые треки.");
            }
        }

        [TestMethod]
        public async Task MalformedPlaylists_AndPlayListBulkOperations_HandleSafelyAndEmitSingleReset()
        {
            // 1. XML с невалидными символами пути и пустым Title не выбрасывает ArgumentException.
            string xmlPath = System.IO.Path.Combine(_tempDir, "malformed.xml");
            File.WriteAllText(
                xmlPath,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<ArrayOfTrackItem>" +
                "<TrackItem><Path>C:\\bad|path\\&lt;illegal&gt;.mp3</Path><Title></Title></TrackItem>" +
                "</ArrayOfTrackItem>",
                Encoding.UTF8);

            var storage = new XmlPlaylistStorageService(xmlPath);
            PlaylistLoadResult xmlResult = await storage.LoadAsync(xmlPath);
            Assert.IsTrue(xmlResult.FileExists);
            Assert.AreEqual(0, xmlResult.Tracks.Count);
            Assert.AreEqual(1, xmlResult.MissingTrackPaths.Count);

            // 2. M3U с огромной длительностью #EXTINF не выбрасывает OverflowException.
            string m3uPath = System.IO.Path.Combine(_tempDir, "huge_duration.m3u8");
            File.WriteAllText(m3uPath, "#EXTM3U\n#EXTINF:1e15,Artist - Huge Track\nmissing.mp3\n", Encoding.UTF8);
            PlaylistLoadResult m3uResult = await storage.LoadAsync(m3uPath);
            Assert.IsTrue(m3uResult.FileExists);
            Assert.AreEqual(1, m3uResult.MissingTrackPaths.Count);

            // 3. M3U Serialize с невалидным путём и пустым Title не выбрасывает ArgumentException.
            byte[] serialized = M3uPlaylistCodec.Serialize(
                new[] { new TrackItem { Path = "bad|path?.mp3", Title = "", Artist = "" } },
                _tempDir,
                emitUtf8Bom: true);
            Assert.IsTrue(serialized.Length > 0);

            // 4. Пакетное добавление в PlayList генерирует ровно одно событие Reset.
            var playList = new PlayList();
            var events = new List<NotifyCollectionChangedAction>();
            ((INotifyCollectionChanged)playList.Tracks).CollectionChanged += (s, e) => events.Add(e.Action);

            List<TrackItem> batch = Enumerable.Range(0, 500)
                .Select(i => TestData.CreateTrack($"Track {i}", path: $@"C:\Music\T{i}.mp3"))
                .ToList();
            playList.AddTracks(batch);

            Assert.AreEqual(500, playList.Tracks.Count);
            Assert.AreEqual(1, events.Count, "AddTracks должен генерировать ровно одно пакетное уведомление Reset.");
            Assert.AreEqual(NotifyCollectionChangedAction.Reset, events[0]);
            Assert.AreEqual(0, playList.Tracks[0].Id);
            Assert.AreEqual(499, playList.Tracks[499].Id);
        }

        [TestMethod]
        public void MainWindow_DarkThemeControls_AndWindowShadeRestoredHeight_WorkInWpfUi()
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        app.InitializeComponent();
                    }

                    // 1. Полный паритет ключей словарей LightTheme и DarkWinampTheme.
                    var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Task_4;component/Themes/LightTheme.xaml") };
                    var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Task_4;component/Themes/DarkWinampTheme.xaml") };
                    var lightKeys = lightDict.Keys.Cast<object>().Select(k => k.ToString()).OrderBy(k => k).ToList();
                    var darkKeys = darkDict.Keys.Cast<object>().Select(k => k.ToString()).OrderBy(k => k).ToList();
                    CollectionAssert.AreEqual(lightKeys, darkKeys, "LightTheme.xaml и DarkWinampTheme.xaml должны содержать идентичный набор ключей.");

                    double expandedHeight = Math.Min(560.0, SystemParameters.WorkArea.Height);
                    var sessionStorage = new FakeSessionStateService
                    {
                        StoredState = new SessionState
                        {
                            Theme = AppTheme.Dark,
                            IsCompactMode = true,
                            WindowBounds = new WindowBounds(100, 80, 480, expandedHeight)
                        }
                    };

                    var vm = new MainViewModel(
                        new PlaybackSession(new PlayList()),
                        new FakeTrackMetadataService(),
                        new FakePlaylistStorageService(),
                        new FakeAudioPlayerService(),
                        new FakeDialogService(),
                        new FakeEqualizerSettingsService(),
                        sessionStorage);

                    var window = new MainWindow(vm);
                    try
                    {
                        window.Show();
                        FlushDispatcher();

                        vm.InitializeAsync().GetAwaiter().GetResult();
                        FlushDispatcher();
                        window.UpdateLayout();

                        // 2. Dark theme: CmbEqualizerPreset использует тематический стиль, BtnRepeatMode использует векторную иконку.
                        var presetCombo = (ComboBox)window.FindName("CmbEqualizerPreset");
                        var repeatButton = (Button)window.FindName("BtnRepeatMode");
                        var repeatIcon = window.FindName("RepeatIconPath") as System.Windows.Shapes.Path;
                        var expectedComboStyle = Application.Current.TryFindResource("ThemedComboBoxStyle") as Style;

                        Assert.IsNotNull(presetCombo);
                        Assert.IsNotNull(expectedComboStyle);
                        Assert.AreSame(expectedComboStyle, presetCombo.Style);
                        Assert.IsNotNull(repeatButton);
                        Assert.IsNotNull(repeatIcon);
                        Assert.IsNull(window.FindName("ImgRepeatIcon"));

                        // 3. В компактном режиме ResizeMode == CanMinimize, а выход в Normal восстанавливает сохранённые 560 px (а не XAML 450 px).
                        Assert.IsTrue(vm.IsCompactMode);
                        Assert.AreEqual(WindowViewMode.Shade, vm.WindowMode);
                        Assert.AreEqual(ResizeMode.CanMinimize, window.ResizeMode);

                        // Цикл: Shade -> CompactArtwork -> Normal.
                        vm.ToggleCompactModeCommand.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();
                        Assert.AreEqual(WindowViewMode.CompactArtwork, vm.WindowMode);
                        Assert.AreEqual(ResizeMode.CanMinimize, window.ResizeMode);

                        vm.ToggleCompactModeCommand.Execute(null);
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.IsFalse(vm.IsCompactMode);
                        Assert.AreEqual(WindowViewMode.Normal, vm.WindowMode);
                        Assert.AreEqual(ResizeMode.CanResize, window.ResizeMode);
                        Assert.AreEqual(expandedHeight, window.Height, 1.0, "Выход из компактного режима должен восстанавливать сохранённую высоту окна.");
                    }
                    finally
                    {
                        window.Close();
                        FlushDispatcher();
                        ThemeManager.ApplyTheme(AppTheme.Light);
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)), "STA UI-тест превысил таймаут ожидания.");
            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        private sealed class NaNThenSineSampleProvider : ISampleProvider
        {
            private readonly int _channels;
            private readonly WaveFormat _waveFormat;
            private int _sampleIndex;

            public WaveFormat WaveFormat => _waveFormat;

            public NaNThenSineSampleProvider(int sampleRate, int channels)
            {
                _channels = channels;
                _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++)
                {
                    if (_sampleIndex == 0)
                        buffer[offset + i] = float.NaN;
                    else if (_sampleIndex == 1)
                        buffer[offset + i] = float.PositiveInfinity;
                    else
                        buffer[offset + i] = (float)(0.25 * Math.Sin(2.0 * Math.PI * 220.0 * (_sampleIndex / _channels) / _waveFormat.SampleRate));

                    _sampleIndex++;
                }

                return count;
            }
        }

        private static void GenerateSineWav(string path, int sampleRate, int channels, double durationSeconds, double frequencyHz)
        {
            var format = new WaveFormat(sampleRate, 16, channels);
            int totalFrames = (int)Math.Round(sampleRate * durationSeconds);
            using (var writer = new WaveFileWriter(path, format))
            {
                for (int frame = 0; frame < totalFrames; frame++)
                {
                    float sample = (float)(0.3 * Math.Sin(2.0 * Math.PI * frequencyHz * frame / sampleRate));
                    for (int ch = 0; ch < channels; ch++)
                        writer.WriteSample(sample);
                }
            }
        }

        private static string FindBundledSampleMp3()
        {
            string baseDir = AppContext.BaseDirectory;
            string testDataPath = System.IO.Path.Combine(baseDir, "TestData", "02 Joga.mp3");
            if (File.Exists(testDataPath))
                return testDataPath;

            string dir = baseDir;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
            {
                string direct = System.IO.Path.Combine(dir, "TestData", "02 Joga.mp3");
                if (File.Exists(direct))
                    return direct;

                string flat = System.IO.Path.Combine(dir, "02 Joga.mp3");
                if (File.Exists(flat))
                    return flat;

                dir = System.IO.Path.GetDirectoryName(dir);
            }

            return null;
        }

        private static void FlushDispatcher()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }
}
