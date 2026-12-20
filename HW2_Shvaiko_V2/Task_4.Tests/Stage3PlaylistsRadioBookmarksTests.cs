using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class Stage3PlaylistsRadioBookmarksTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampStage3Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlPlaylistStorageService_TabsRoundTripAndLegacyMigration_WorkAndKeepStreamUrls()
        {
            string localTrack1 = Path.Combine(_tempDir, "song1.mp3");
            string localTrack2 = Path.Combine(_tempDir, "song2.flac");
            File.WriteAllBytes(localTrack1, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(localTrack2, new byte[] { 4, 5, 6 });

            string legacyPath = Path.Combine(_tempDir, "playListSave.xml");
            string tabsPath = Path.Combine(_tempDir, "playlistsState.xml");
            var storage = new XmlPlaylistStorageService(legacyPath, defaultTabsPath: tabsPath);

            // 1. Автомиграция из legacy playListSave.xml при отсутствии playlistsState.xml.
            var legacyTracks = new[]
            {
                TestData.CreateTrack("Legacy Song", path: localTrack1),
                new TrackItem("https://radio.example.com/stream.mp3", "", "", "Example FM", "LIVE", "128", "44,1", stationName: "Example FM")
            };
            await storage.SaveAsync(legacyTracks, legacyPath);

            PlaylistTabsLoadResult migrated = await storage.LoadTabsAsync();
            Assert.IsTrue(migrated.FileExists);
            Assert.IsTrue(migrated.MigratedFromLegacyPlaylist);
            Assert.AreEqual(1, migrated.Tabs.Count);
            Assert.AreEqual("Основной", migrated.Tabs[0].Name);
            Assert.AreEqual(2, migrated.Tabs[0].Tracks.Count);
            Assert.IsTrue(migrated.Tabs[0].Tracks[1].IsStream);

            // 2. Многовкладочное сохранение и загрузка (включая потоки и фильтрацию отсутствующих локальных файлов).
            var tab1 = new PlaylistTabState("tab-main", "Основной", new[] { TestData.CreateTrack("Song 1", path: localTrack1) });
            var tab2 = new PlaylistTabState("tab-radio", "Радио и FLAC", new[]
            {
                TestData.CreateTrack("Song 2", path: localTrack2),
                new TrackItem("http://icecast.test/live", "", "", "Synth FM", "LIVE", "192", "44,1", stationName: "Synth FM"),
                TestData.CreateTrack("Missing", path: Path.Combine(_tempDir, "deleted.mp3"))
            });

            await storage.SaveTabsAsync(new PlaylistTabsSnapshot("tab-radio", new[] { tab1, tab2 }));
            PlaylistTabsLoadResult loaded = await storage.LoadTabsAsync();

            Assert.IsTrue(loaded.FileExists);
            Assert.IsFalse(loaded.MigratedFromLegacyPlaylist);
            Assert.AreEqual("tab-radio", loaded.ActiveTabId);
            Assert.AreEqual(2, loaded.Tabs.Count);
            Assert.AreEqual("Основной", loaded.Tabs[0].Name);
            Assert.AreEqual("Радио и FLAC", loaded.Tabs[1].Name);
            Assert.AreEqual(2, loaded.Tabs[1].Tracks.Count, "Поток http:// должен сохраняться, а удалённый локальный файл — отфильтровываться.");
            Assert.AreEqual(1, loaded.MissingTrackPaths.Count);
            Assert.AreEqual("LIVE", loaded.Tabs[1].Tracks[1].DisplayDuration);
        }

        [TestMethod]
        public async Task MainViewModel_PlaylistTabs_AnchorPlaybackRenameCloseGuardAndPersist()
        {
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var storage = new FakePlaylistStorageService();
            var sessionStorage = new FakeSessionStateService();

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                storage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage);

            Assert.AreEqual(1, vm.PlaylistTabs.Count);
            Assert.IsFalse(vm.ActiveTab.CanClose, "Последнюю вкладку закрыть нельзя.");
            Assert.IsFalse(vm.ClosePlaylistTab(vm.ActiveTab));

            PlaylistTabViewModel tabA = vm.ActiveTab;
            TrackItem a1 = TestData.CreateTrack("A1", path: @"C:\Music\a1.mp3");
            TrackItem a2 = TestData.CreateTrack("A2", path: @"C:\Music\a2.mp3");
            tabA.PlayList.AddTracks(new[] { a1, a2 });

            PlaylistTabViewModel tabB = vm.CreatePlaylistTab("Рок");
            TrackItem b1 = TestData.CreateTrack("B1", path: @"C:\Music\b1.mp3");
            TrackItem b2 = TestData.CreateTrack("B2", path: @"C:\Music\b2.mp3");
            tabB.PlayList.AddTracks(new[] { b1, b2 });

            Assert.AreEqual(2, vm.PlaylistTabs.Count);
            Assert.IsTrue(tabA.CanClose);
            Assert.IsTrue(tabB.CanClose);

            // Запускаем трек на вкладке A, затем переключаемся на вкладку B -> воспроизведение остаётся привязано к A!
            vm.SelectPlaylistTab(tabA);
            vm.PlaySelectedCommand.Execute(a1);
            Assert.IsTrue(vm.IsPlaying);
            Assert.AreSame(tabA, vm.PlayingTab);
            Assert.IsTrue(a1.IsPlaying);

            vm.SelectPlaylistTab(tabB);
            Assert.AreSame(tabB, vm.ActiveTab);
            Assert.AreSame(tabA, vm.PlayingTab, "Просмотр вкладки B не должен менять играющую вкладку A.");
            Assert.IsTrue(vm.IsPlaying);

            vm.NextCommand.Execute(null);
            Assert.IsTrue(a2.IsPlaying, "Next должен идти по играющей вкладке A.");
            Assert.IsFalse(b1.IsPlaying);

            // Переименование вкладки B.
            vm.RenamePlaylistTab(tabB, "Классика рока");
            Assert.AreEqual("Классика рока", tabB.Name);

            // Явный запуск трека на вкладке B делает её новой играющей вкладкой.
            vm.PlaySelectedCommand.Execute(b1);
            Assert.AreSame(tabB, vm.PlayingTab);
            Assert.IsTrue(b1.IsPlaying);
            Assert.IsFalse(a2.IsPlaying);

            // Закрытие играющей вкладки B останавливает воспроизведение и возвращает на вкладку A.
            Assert.IsTrue(vm.ClosePlaylistTab(tabB));
            Assert.AreEqual(1, vm.PlaylistTabs.Count);
            Assert.AreSame(tabA, vm.ActiveTab);
            Assert.AreSame(tabA, vm.PlayingTab);
            Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
            Assert.IsFalse(tabA.CanClose);

            // Создаём ещё вкладку и проверяем сохранение/восстановление через Shutdown -> новый VM.
            PlaylistTabViewModel tabC = vm.CreatePlaylistTab("Подкасты");
            tabC.PlayList.AddTrack(TestData.CreateTrack("Podcast 1", path: @"C:\Music\pod1.mp3"));
            vm.Shutdown();

            Assert.AreEqual(1, storage.SavedTabsCalls.Count);
            Assert.AreEqual(2, storage.SavedTabsCalls[0].Snapshot.Tabs.Count);

            using (var vmRestored = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                storage,
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                await vmRestored.InitializeAsync();
                Assert.AreEqual(2, vmRestored.PlaylistTabs.Count);
                Assert.AreEqual("Подкасты", vmRestored.ActiveTab.Name);
                Assert.AreEqual(1, vmRestored.ActiveTab.TrackCount);
            }
        }

        [TestMethod]
        public void PlaybackSessionAndViewModel_QueueNext_RespectsPriorityCrossTabBadgesAndReturnAnchor()
        {
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService());

            PlaylistTabViewModel tabA = vm.ActiveTab;
            TrackItem a1 = TestData.CreateTrack("A1", path: @"C:\Music\a1.mp3");
            TrackItem a2 = TestData.CreateTrack("A2", path: @"C:\Music\a2.mp3");
            TrackItem a3 = TestData.CreateTrack("A3", path: @"C:\Music\a3.mp3");
            tabA.PlayList.AddTracks(new[] { a1, a2, a3 });

            PlaylistTabViewModel tabB = vm.CreatePlaylistTab("Другая");
            TrackItem b1 = TestData.CreateTrack("B1", path: @"C:\Music\b1.mp3");
            TrackItem b2 = TestData.CreateTrack("B2", path: @"C:\Music\b2.mp3");
            tabB.PlayList.AddTracks(new[] { b1, b2 });

            // Запускаем A1 на вкладке A, включаем Repeat One для проверки приоритета очереди.
            vm.SelectPlaylistTab(tabA);
            vm.PlaySelectedCommand.Execute(a1);
            vm.RepeatMode = RepeatMode.One;

            // Ставим в очередь B2 из вкладки B и A3 из вкладки A (без дублей).
            vm.SelectPlaylistTab(tabB);
            vm.SelectedTrack = b2;
            Assert.AreEqual("Играть следующим", vm.QueueSelectedTrackMenuHeader);
            vm.ToggleQueueSelectedTracksCommand.Execute(null);
            Assert.AreEqual(1, b2.QueuePosition);
            Assert.AreEqual("#1", b2.QueueBadgeText);
            Assert.AreEqual("Убрать из очереди", vm.QueueSelectedTrackMenuHeader);

            vm.SelectPlaylistTab(tabA);
            vm.SelectedTrack = a3;
            vm.ToggleQueueSelectedTracksCommand.Execute(null);
            Assert.AreEqual(2, a3.QueuePosition);
            Assert.AreEqual("#2", a3.QueueBadgeText);
            Assert.AreEqual(2, vm.QueueCount);

            // По окончании A1 играет B2 (#1), а A3 перенумеровывается в #1.
            audio.RaiseMediaEnded();
            Assert.IsTrue(b2.IsPlaying);
            Assert.AreEqual(0, b2.QueuePosition);
            Assert.AreEqual(1, a3.QueuePosition);
            Assert.AreEqual("#1", a3.QueueBadgeText);
            Assert.AreSame(tabA, vm.PlayingTab, "Очередь из вкладки B не подменяет исходную играющую вкладку A.");

            // Отключаем Repeat One -> после B2 играет A3, а после исчерпания очереди возвращаемся к A2 на вкладке A!
            vm.RepeatMode = RepeatMode.Off;
            audio.RaiseMediaEnded();
            Assert.IsTrue(a3.IsPlaying);
            Assert.AreEqual(0, vm.QueueCount);

            audio.RaiseMediaEnded();
            Assert.IsTrue(a2.IsPlaying, "После завершения очереди воспроизведение должно вернуться к следующему треку (A2) исходной вкладки A.");

            // Удаление трека из вкладки очищает его из очереди и перенумеровывает оставшиеся бейджи.
            vm.SelectPlaylistTab(tabB);
            vm.SelectedTrack = b1;
            vm.ToggleQueueSelectedTracksCommand.Execute(null);
            vm.SelectedTrack = b2;
            vm.ToggleQueueSelectedTracksCommand.Execute(null);
            Assert.AreEqual(1, b1.QueuePosition);
            Assert.AreEqual(2, b2.QueuePosition);

            vm.SelectedTrack = b1;
            vm.RemoveSelectedTrackCommand.Execute(null);
            Assert.AreEqual(1, b2.QueuePosition);
            Assert.AreEqual("#1", b2.QueueBadgeText);

            vm.ClearQueueCommand.Execute(null);
            Assert.AreEqual(0, vm.QueueCount);
            Assert.AreEqual(0, b2.QueuePosition);
        }

        [TestMethod]
        public void PlayList_InsertionSlotReorderAndFormatBitrateSortingWithDirectionToggle_WorkCorrectly()
        {
            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService());

            TrackItem mp3Low = TestData.CreateTrack("Zeta", bitRate: "128", path: @"C:\Music\zeta.mp3");
            TrackItem flacHigh = TestData.CreateTrack("Alpha", bitRate: "1050", path: @"C:\Music\alpha.flac");
            TrackItem mp3High = TestData.CreateTrack("Beta", bitRate: "320", path: @"C:\Music\beta.mp3");
            TrackItem radio = new TrackItem("https://live.radio/stream", "", "", "Radio", "LIVE", "192", "44,1");
            vm.ActiveTab.PlayList.AddTracks(new[] { mp3Low, flacHigh, mp3High, radio });

            // 1. Сортировка по формату / битрейту (↑): FLAC -> MP3 (320 затем 128) -> STREAM.
            vm.SortByFormatBitrateCommand.Execute(null);
            Assert.IsTrue(vm.IsSortedByFormatBitrate);
            StringAssert.EndsWith(vm.SortByFormatBitrateHeader, "↑");
            CollectionAssert.AreEqual(
                new[] { flacHigh, mp3High, mp3Low, radio },
                vm.Tracks.ToArray());

            // 2. Повторный клик инвертирует направление на ↓: STREAM -> MP3 (128 затем 320) -> FLAC.
            vm.SortByFormatBitrateCommand.Execute(null);
            StringAssert.EndsWith(vm.SortByFormatBitrateHeader, "↓");
            CollectionAssert.AreEqual(
                new[] { radio, mp3Low, mp3High, flacHigh },
                vm.Tracks.ToArray());

            // 3. Точный слот вставки Drag & Drop (MoveTracksToInsertionSlot).
            Assert.IsTrue(vm.MoveTracksToInsertionSlot(new[] { flacHigh }, insertionSlot: 1));
            CollectionAssert.AreEqual(
                new[] { radio, flacHigh, mp3Low, mp3High },
                vm.Tracks.ToArray());
            Assert.IsFalse(vm.IsSortedByFormatBitrate, "Ручной Drag & Drop сбрасывает маркер активной сортировки.");
        }

        [TestMethod]
        public async Task InternetRadio_PlsM3uIcyDemuxerLiveStreamAndViewModelMetadata_WorkEndToEnd()
        {
            // 1. PLS round-trip с http/https и локальным файлом.
            string localFile = Path.Combine(_tempDir, "local.mp3");
            File.WriteAllBytes(localFile, new byte[] { 1, 2 });
            string plsPath = Path.Combine(_tempDir, "stations.pls");
            var storage = new XmlPlaylistStorageService(Path.Combine(_tempDir, "p.xml"));
            Assert.IsTrue(storage.IsSupportedPlaylistFile(plsPath));

            var radioTrack = new TrackItem("https://stream.synth.fm/radio.mp3", "", "", "Synth FM", "LIVE", "128", "44,1", stationName: "Synth FM");
            await storage.SaveAsync(new[] { radioTrack, TestData.CreateTrack("Local", path: localFile) }, plsPath);
            PlaylistLoadResult loadedPls = await storage.LoadAsync(plsPath);
            Assert.AreEqual(2, loadedPls.Tracks.Count);
            Assert.IsTrue(loadedPls.Tracks[0].IsStream);
            Assert.AreEqual("Synth FM", loadedPls.Tracks[0].StationName);
            Assert.AreEqual("LIVE", loadedPls.Tracks[0].DisplayDuration);

            // 2. ICY-демультиплексор: строгое отделение аудио от блоков метаданных (UTF-8 и CP1251).
            byte[] audioPart1 = { 0xAA, 0xBB, 0xCC, 0xDD };
            byte[] audioPart2 = { 0x11, 0x22, 0x33, 0x44 };
            byte[] icyBlockUtf8 = BuildIcyMetaBlock("StreamTitle='Daft Punk - Voyager';", Encoding.UTF8);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            byte[] icyBlockCp1251 = BuildIcyMetaBlock("StreamTitle='Кино - Группа крови';", Encoding.GetEncoding(1251));

            byte[] wireBytes = audioPart1.Concat(icyBlockUtf8).Concat(audioPart2).Concat(icyBlockCp1251).ToArray();
            var titles = new List<string>();
            byte[] extractedAudio;
            using (var raw = new MemoryStream(wireBytes))
            using (var demux = new IcyMetadataDemuxStream(raw, metaInt: 4, t => titles.Add(t)))
            using (var outMs = new MemoryStream())
            {
                demux.CopyTo(outMs);
                extractedAudio = outMs.ToArray();
            }

            CollectionAssert.AreEqual(audioPart1.Concat(audioPart2).ToArray(), extractedAudio);
            CollectionAssert.AreEqual(new[] { "Daft Punk - Voyager", "Кино - Группа крови" }, titles);

            // 3. Проверка InternetRadioStreamReader с mock HTTP-потоком (ICY headers + inline StreamTitle).
            byte[] mp3Frame = CreateValidMp3SilenceFrame();
            byte[] mockBody = mp3Frame.Concat(BuildIcyMetaBlock("StreamTitle='Kavinsky - Nightcall';", Encoding.UTF8)).Concat(mp3Frame).ToArray();
            var handler = new FakeRadioHttpMessageHandler(
                bodyBytes: mockBody,
                metaInt: mp3Frame.Length,
                stationName: "Nightwave Radio",
                genre: "Synthwave",
                bitRate: "128");

            var receivedMeta = new List<StreamMetadataEventArgs>();
            var gotStreamTitle = new ManualResetEventSlim(false);
            using (var reader = new InternetRadioStreamReader("http://mock.radio/live.mp3", handler))
            {
                reader.MetadataChanged += (s, meta) =>
                {
                    receivedMeta.Add(meta);
                    if (meta.StreamTitle == "Kavinsky - Nightcall")
                        gotStreamTitle.Set();
                };

                Assert.IsTrue(gotStreamTitle.Wait(TimeSpan.FromSeconds(5)), "InternetRadioStreamReader должен получить ICY StreamTitle из HTTP-потока.");
                Assert.IsTrue(receivedMeta.Any(m => m.StationName == "Nightwave Radio" && m.Genre == "Synthwave" && m.BitRateKbps == 128));
                StreamMetadataEventArgs lastMeta = receivedMeta.Last(m => m.StreamTitle == "Kavinsky - Nightcall");
                Assert.AreEqual("Kavinsky", lastMeta.Artist);
                Assert.AreEqual("Nightcall", lastMeta.Title);
            }

            // 4. Интеграция радио в MainViewModel + Tray + SMTC (LIVE, запрет перемотки, ICY-метаданные).
            var audio = new FakeAudioPlayerService();
            var tray = new FakeTrayIconService();
            var smtc = new FakeSmtcService();
            var dialog = new FakeDialogService
            {
                OnPromptText = (t, p, init, val) => "https://stream.nightwave.fm/live"
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                new FakeErrorLogService(),
                new FakeAppVersionProvider("0.20.0-beta.1"),
                trayIcon: tray,
                smtcService: smtc))
            {
                vm.AddRadioStreamCommand.Execute(null);
                Assert.AreEqual(1, vm.TotalTracks);
                Assert.IsTrue(vm.Tracks[0].IsStream);
                Assert.IsFalse(vm.ShowResetSelectedTrackBookmark, "Для радиопотока пункт сброса закладки должен быть скрыт.");

                vm.PlayCommand.Execute(null);
                Assert.IsTrue(vm.IsLiveStream);
                Assert.IsFalse(vm.CanSeekCurrentTrack, "Перемотка должна быть отключена для живого радио.");
                Assert.IsFalse(vm.SeekForwardCommand.CanExecute(null));

                audio.RaisePositionChanged(TimeSpan.FromSeconds(75), TimeSpan.Zero);
                Assert.AreEqual("01:15", vm.CurrentTimeText);
                Assert.AreEqual("LIVE • 01:15", vm.StatusText);

                audio.RaiseStreamMetadataChanged(new StreamMetadataEventArgs(
                    stationName: "Nightwave FM",
                    streamTitle: "Perturbator - Future Club",
                    artist: "Perturbator",
                    title: "Future Club",
                    genre: "Synthwave",
                    bitRateKbps: 192,
                    formatName: "MP3"));

                StringAssert.Contains(vm.TrackInfoText, "Nightwave FM");
                StringAssert.Contains(vm.TrackInfoText, "Perturbator - Future Club");
                Assert.AreEqual("Future Club", vm.CurrentTrackTitle);
                Assert.AreEqual("Perturbator", vm.CurrentTrackArtist);
                Assert.AreEqual("Future Club", smtc.LastMediaState.Title);
                Assert.AreEqual("Perturbator", smtc.LastMediaState.Artist);
                Assert.AreEqual("Nightwave FM", smtc.LastMediaState.AlbumTitle);
                StringAssert.Contains(tray.LastState.ToolTipText, "LIVE");
                Assert.IsTrue(tray.Notifications.Any(n => n.Message.Contains("Perturbator - Future Club")));
            }
        }

        [TestMethod]
        public async Task AutoBookmarks_LongTracksOver15Min_SaveResumeAutoClearResetAndPersist()
        {
            // 1. XmlTrackBookmarkService round-trip + лимит 500 записей.
            string bookmarksPath = Path.Combine(_tempDir, "bookmarks.xml");
            var xmlBookmarks = new XmlTrackBookmarkService(bookmarksPath);
            var many = Enumerable.Range(0, 520)
                .Select(i => new TrackBookmark(
                    Path.Combine(_tempDir, $"pod_{i}.mp3"),
                    positionSeconds: 120 + i,
                    durationSeconds: 3600,
                    updatedUtc: DateTime.UtcNow.AddMinutes(-i)))
                .ToList();
            await xmlBookmarks.SaveAsync(many, bookmarksPath);
            IReadOnlyDictionary<string, TrackBookmark> loadedMap = await xmlBookmarks.LoadAsync(bookmarksPath);
            Assert.AreEqual(TrackBookmark.MaxBookmarks, loadedMap.Count);

            // 2. Порог > 15 мин, авто-сохранение, авто-продолжение, сброс и EOF-очистка в MainViewModel.
            string shortPath = Path.Combine(_tempDir, "short_4m.mp3");
            string longPath = Path.Combine(_tempDir, "podcast_60m.mp3");
            TrackItem shortTrack = TestData.CreateTrack("Short Song", duration: "04:00", path: shortPath);
            TrackItem longTrack = TestData.CreateTrack("Long Podcast", duration: "01:00:00", path: longPath);

            var audio = new FakeAudioPlayerService();
            var bookmarks = new FakeTrackBookmarkService();
            var sessionStorage = new FakeSessionStateService();

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage,
                bookmarkService: bookmarks);

            vm.ActiveTab.PlayList.AddTracks(new[] { shortTrack, longTrack });
            await vm.InitializeAsync();
            Assert.IsTrue(vm.AutoBookmarksEnabled);

            // Короткий трек (4 мин) НЕ создаёт закладку.
            audio.AutoOpenDuration = TimeSpan.FromMinutes(4);
            vm.PlaySelectedCommand.Execute(shortTrack);
            audio.RaisePositionChanged(TimeSpan.FromSeconds(90), TimeSpan.FromMinutes(4));
            vm.PauseCommand.Execute(null);
            Assert.IsFalse(vm.HasBookmarkForTrack(shortTrack));

            // Длинный трек (60 мин) на позиции 24:15 -> сохраняет закладку при паузе / смене трека.
            audio.AutoOpenDuration = TimeSpan.FromMinutes(60);
            vm.PlaySelectedCommand.Execute(longTrack);
            audio.RaisePositionChanged(TimeSpan.FromMinutes(24).Add(TimeSpan.FromSeconds(15)), TimeSpan.FromMinutes(60));
            vm.PauseCommand.Execute(null);
            Assert.IsTrue(vm.HasBookmarkForTrack(longTrack));

            // Переключаемся на короткий трек и обратно на длинный -> авто-продолжение с 24:15!
            audio.AutoOpenDuration = TimeSpan.FromMinutes(4);
            vm.PlaySelectedCommand.Execute(shortTrack);

            audio.AutoOpenDuration = TimeSpan.FromMinutes(60);
            vm.PlaySelectedCommand.Execute(longTrack);
            Assert.AreEqual(24 * 60 + 15, audio.Position.TotalSeconds, 1.0);
            StringAssert.Contains(vm.StatusText, "Возобновлено с 24:15");

            // Ручной сброс закладки через контекстное меню -> сбрасывает закладку и перематывает в 00:00.
            vm.SelectedTrack = longTrack;
            Assert.IsTrue(vm.ShowResetSelectedTrackBookmark);
            vm.ResetSelectedTrackBookmarkCommand.Execute(null);
            Assert.IsFalse(vm.HasBookmarkForTrack(longTrack));
            Assert.AreEqual(0.0, audio.Position.TotalSeconds, 0.5);

            // Снова ставим позицию и доводим до EOF -> закладка автоматически очищается.
            audio.RaisePositionChanged(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60));
            vm.PauseCommand.Execute(null);
            Assert.IsTrue(vm.HasBookmarkForTrack(longTrack));
            vm.PlayCommand.Execute(null);
            audio.RaiseMediaEnded();
            Assert.IsFalse(vm.HasBookmarkForTrack(longTrack), "После дослушивания до конца закладка должна очищаться.");

            // Отключение опции сохраняется в SessionState.
            vm.AutoBookmarksEnabled = false;
            vm.Shutdown();
            Assert.IsFalse(sessionStorage.SavedCalls[0].State.AutoBookmarksEnabled);
            Assert.AreEqual(1, bookmarks.SavedCalls.Count);
        }

        [TestMethod]
        public void MainWindow_Stage3TabsQueueBadgeAdornerSortAndRadioMenus_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                ThemeManager.ApplyDynamicAccent(null, animate: false);
                ThemeManager.ApplyTheme(AppTheme.Light);

                var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(20) };
                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    audio,
                    new FakeDialogService(),
                    new FakeEqualizerSettingsService(),
                    new FakeSessionStateService(),
                    bookmarkService: new FakeTrackBookmarkService());

                TrackItem localTrack = TestData.CreateTrack("Long Set", duration: "20:00", bitRate: "320", path: @"C:\Music\set.flac");
                TrackItem radioTrack = new TrackItem("https://radio.test/live", "", "", "Test Radio", "LIVE", "128", "44,1", stationName: "Test Radio");
                vm.ActiveTab.PlayList.AddTracks(new[] { localTrack, radioTrack });

                var window = new MainWindow(vm)
                {
                    ShowInTaskbar = false,
                    Left = -3200,
                    Top = -3200
                };

                try
                {
                    window.Show();
                    FlushDispatcher();
                    window.UpdateLayout();

                    var tabsStrip = (FrameworkElement)window.FindName("PlaylistTabsStrip");
                    var btnAddTab = (Button)window.FindName("BtnAddPlaylistTab");
                    var lbx = (ListBox)window.FindName("LbxTreks");
                    var progressSlider = (Slider)window.FindName("SbProgress");
                    var btnActions = (Button)window.FindName("BtnPlaylistActions");
                    var btnTrayOptions = (Button)window.FindName("BtnTrayOptions");

                    Assert.IsNotNull(tabsStrip);
                    Assert.IsNotNull(btnAddTab);
                    Assert.IsNotNull(lbx);
                    Assert.IsNotNull(progressSlider);
                    Assert.IsNotNull(btnActions);
                    Assert.IsNotNull(btnTrayOptions);

                    // 1. Создание новой вкладки кнопкой "+" и возврат на первую вкладку.
                    btnAddTab.Command.Execute(null);
                    FlushDispatcher();
                    Assert.AreEqual(2, vm.PlaylistTabs.Count);
                    vm.SelectPlaylistTab(vm.PlaylistTabs[0]);
                    FlushDispatcher();
                    window.UpdateLayout();

                    // 2. Очередь "Играть следующим": бейдж #1 появляется в TrackTemplate.
                    vm.SelectedTrack = localTrack;
                    vm.ToggleQueueSelectedTracksCommand.Execute(null);
                    FlushDispatcher();
                    Assert.AreEqual(1, localTrack.QueuePosition);
                    Assert.AreEqual("#1", localTrack.QueueBadgeText);

                    // 3. Проверка индикатора вставки PlaylistDropInsertionAdorner на элементе списка.
                    var firstItem = lbx.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
                    Assert.IsNotNull(firstItem);
                    AdornerLayer layer = AdornerLayer.GetAdornerLayer(firstItem);
                    Assert.IsNotNull(layer);
                    var adorner = new PlaylistDropInsertionAdorner(firstItem, isAbove: true);
                    layer.Add(adorner);
                    adorner.IsAbove = false;
                    layer.Remove(adorner);

                    // 4. Меню сортировки содержит "По формату / битрейту", а TrayOptionsMenu содержит MenuAutoBookmarks.
                    var menuSortFormat = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnActions.ContextMenu, "MenuSortByFormatBitrate");
                    var menuAutoBookmarks = (MenuItem)LogicalTreeHelper.FindLogicalNode(btnTrayOptions.ContextMenu, "MenuAutoBookmarks");
                    var menuResetBookmark = (MenuItem)LogicalTreeHelper.FindLogicalNode(lbx.ContextMenu, "MenuPlaylistResetBookmark");
                    Assert.IsNotNull(menuSortFormat);
                    Assert.IsNotNull(menuAutoBookmarks);
                    Assert.IsNotNull(menuResetBookmark);
                    Assert.IsTrue(menuAutoBookmarks.IsChecked);

                    // 5. Для радиопотока слайдер перемотки отключается (CanSeekCurrentTrack == false).
                    vm.PlaySelectedCommand.Execute(radioTrack);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsLiveStream);
                    Assert.IsFalse(progressSlider.IsEnabled, "Для интернет-радио слайдер перемотки должен быть отключён.");
                }
                finally
                {
                    window.Close();
                    FlushDispatcher();
                    ThemeManager.ApplyDynamicAccent(null, animate: false);
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        private static byte[] BuildIcyMetaBlock(string text, Encoding encoding)
        {
            byte[] encoded = encoding.GetBytes(text);
            int blocks = (encoded.Length + 15) / 16;
            byte[] result = new byte[1 + blocks * 16];
            result[0] = (byte)blocks;
            Array.Copy(encoded, 0, result, 1, encoded.Length);
            return result;
        }

        private static byte[] CreateValidMp3SilenceFrame()
        {
            // MPEG-1 Layer III, 128 kbps, 44100 Hz, Stereo, no CRC -> 417 bytes frame length.
            byte[] frame = new byte[417];
            frame[0] = 0xFF;
            frame[1] = 0xFB;
            frame[2] = 0x90;
            frame[3] = 0x00;
            return frame;
        }

        private sealed class FakeRadioHttpMessageHandler : HttpMessageHandler
        {
            private readonly byte[] _bodyBytes;
            private readonly int _metaInt;
            private readonly string _stationName;
            private readonly string _genre;
            private readonly string _bitRate;

            public FakeRadioHttpMessageHandler(byte[] bodyBytes, int metaInt, string stationName, string genre, string bitRate)
            {
                _bodyBytes = bodyBytes;
                _metaInt = metaInt;
                _stationName = stationName;
                _genre = genre;
                _bitRate = bitRate;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new MemoryStream(_bodyBytes, writable: false))
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
                response.Headers.TryAddWithoutValidation("icy-metaint", _metaInt.ToString());
                response.Headers.TryAddWithoutValidation("icy-name", _stationName);
                response.Headers.TryAddWithoutValidation("icy-genre", _genre);
                response.Headers.TryAddWithoutValidation("icy-br", _bitRate);
                return Task.FromResult(response);
            }
        }

        private static void RunOnStaThread(Action action)
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)), "STA-тест превысил таймаут ожидания.");

            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        private static void FlushDispatcher()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new DispatcherOperationCallback(f =>
                {
                    ((DispatcherFrame)f).Continue = false;
                    return null;
                }),
                frame);
            Dispatcher.PushFrame(frame);
        }
    }
}
