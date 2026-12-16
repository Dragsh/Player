using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_3.Models;
using Task_3.Services;
using Task_3.Tests.Fakes;
using Task_3.ViewModels;
using Task_3.Views;

namespace Task_3.Tests
{
    [TestClass]
    public class SessionRestoreTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampSessionTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void SessionState_Normalize_ClampsAndSanitizesAllFields()
        {
            SessionState defaults = SessionState.CreateDefault();
            Assert.AreEqual(string.Empty, defaults.TrackPath);
            Assert.AreEqual(SessionState.NoTrackIndex, defaults.TrackIndex);
            Assert.AreEqual(0.0, defaults.PositionSeconds, 0.001);
            Assert.IsFalse(defaults.RestorePaused);
            Assert.AreEqual(50.0, defaults.Volume, 0.001);
            Assert.AreEqual(0.0, defaults.Balance, 0.001);
            Assert.IsFalse(defaults.IsShuffle);
            Assert.IsFalse(defaults.IsRepeat);

            var outOfRange = new SessionState
            {
                TrackPath = @"  C:\Music\Song.mp3  ",
                TrackIndex = -5,
                PositionSeconds = -12.5,
                RestorePaused = true,
                Volume = 180,
                Balance = -250,
                IsShuffle = true,
                IsRepeat = true
            };

            SessionState normalized = outOfRange.Normalize();
            Assert.AreEqual(@"C:\Music\Song.mp3", normalized.TrackPath);
            Assert.AreEqual(SessionState.NoTrackIndex, normalized.TrackIndex);
            Assert.AreEqual(0.0, normalized.PositionSeconds, 0.001);
            Assert.IsTrue(normalized.RestorePaused);
            Assert.AreEqual(100.0, normalized.Volume, 0.001);
            Assert.AreEqual(-100.0, normalized.Balance, 0.001);
            Assert.IsTrue(normalized.IsShuffle);
            Assert.IsTrue(normalized.IsRepeat);

            // Пустой путь сбрасывает индекс, позицию и RestorePaused; NaN/Infinity откатываются к дефолтам.
            var emptyTrack = new SessionState
            {
                TrackPath = "   ",
                TrackIndex = 3,
                PositionSeconds = 42.5,
                RestorePaused = true,
                Volume = double.NaN,
                Balance = double.PositiveInfinity
            }.Normalize();

            Assert.AreEqual(string.Empty, emptyTrack.TrackPath);
            Assert.AreEqual(SessionState.NoTrackIndex, emptyTrack.TrackIndex);
            Assert.AreEqual(0.0, emptyTrack.PositionSeconds, 0.001);
            Assert.IsFalse(emptyTrack.RestorePaused);
            Assert.AreEqual(SessionState.DefaultVolume, emptyTrack.Volume, 0.001);
            Assert.AreEqual(SessionState.DefaultBalance, emptyTrack.Balance, 0.001);

            // Если RestorePaused == false (было Stopped), позиция всегда обнуляется.
            var stoppedTrack = new SessionState
            {
                TrackPath = @"C:\Music\Song.mp3",
                TrackIndex = 1,
                PositionSeconds = 95.2,
                RestorePaused = false
            }.Normalize();

            Assert.AreEqual(@"C:\Music\Song.mp3", stoppedTrack.TrackPath);
            Assert.AreEqual(1, stoppedTrack.TrackIndex);
            Assert.IsFalse(stoppedTrack.RestorePaused);
            Assert.AreEqual(0.0, stoppedTrack.PositionSeconds, 0.001);
        }

        [TestMethod]
        public async Task XmlSessionStateService_SaveLoadClampAndCorruptionHandling()
        {
            string sessionPath = Path.Combine(_tempDir, "sessionState.xml");
            var service = new XmlSessionStateService(sessionPath);

            SessionStateLoadResult missing = await service.LoadAsync(sessionPath);
            Assert.IsFalse(missing.FileExists);
            Assert.AreEqual(50.0, missing.State.Volume, 0.001);
            Assert.AreEqual(0.0, missing.State.Balance, 0.001);

            var state = new SessionState
            {
                TrackPath = @"C:\Music\Bohemian.mp3",
                TrackIndex = 2,
                PositionSeconds = 83.75,
                RestorePaused = true,
                Volume = 140,
                Balance = -140,
                IsShuffle = true,
                IsRepeat = false
            };

            await service.SaveAsync(state, sessionPath);
            Assert.AreEqual(0, Directory.GetFiles(_tempDir, "*.tmp").Length);

            SessionStateLoadResult loaded = await service.LoadAsync(sessionPath);
            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual(@"C:\Music\Bohemian.mp3", loaded.State.TrackPath);
            Assert.AreEqual(2, loaded.State.TrackIndex);
            Assert.AreEqual(83.75, loaded.State.PositionSeconds, 0.001);
            Assert.IsTrue(loaded.State.RestorePaused);
            Assert.AreEqual(100.0, loaded.State.Volume, 0.001);
            Assert.AreEqual(-100.0, loaded.State.Balance, 0.001);
            Assert.IsTrue(loaded.State.IsShuffle);
            Assert.IsFalse(loaded.State.IsRepeat);

            // Пустой, битый, чужой XML и DTD/XXE -> InvalidDataException.
            string emptyFile = Path.Combine(_tempDir, "empty.xml");
            File.WriteAllText(emptyFile, string.Empty);
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(emptyFile));

            string corruptedFile = Path.Combine(_tempDir, "corrupted.xml");
            File.WriteAllText(corruptedFile, "<SessionState><Volume>50");
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(corruptedFile));

            string wrongRootFile = Path.Combine(_tempDir, "wrong_root.xml");
            File.WriteAllText(wrongRootFile, "<?xml version=\"1.0\"?><OtherRoot/>");
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(wrongRootFile));

            string dtdFile = Path.Combine(_tempDir, "xxe.xml");
            File.WriteAllText(dtdFile, "<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe \"test\">]><SessionState/>");
            await AssertThrowsAsync<InvalidDataException>(() => service.LoadAsync(dtdFile));
        }

        [TestMethod]
        public void PlaybackSession_RestoreTrack_SetsPausedOrStoppedWithoutAutoPlay()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            TrackItem foreign = TestData.CreateTrack("Foreign");
            playList.AddTracks(new[] { t1, t2 });

            var session = new PlaybackSession(playList);

            Assert.AreSame(PlaybackTransition.None, session.RestoreTrack(null, paused: true));
            Assert.AreSame(PlaybackTransition.None, session.RestoreTrack(foreign, paused: true));

            PlaybackTransition pausedRestore = session.RestoreTrack(t2, paused: true);
            Assert.AreSame(t2, session.CurrentTrack);
            Assert.AreEqual(PlaybackState.Paused, session.State);
            Assert.IsTrue(session.IsPaused);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(t2.IsPlaying);
            Assert.IsFalse(t1.IsPlaying);
            Assert.IsTrue(pausedRestore.TrackChanged);
            Assert.IsFalse(pausedRestore.ShouldPlay);
            Assert.IsTrue(pausedRestore.ShouldPause);
            Assert.IsFalse(pausedRestore.ShouldStop);

            // Play после восстановления в Paused продолжает текущий трек без перезагрузки.
            PlaybackTransition resume = session.Play();
            Assert.AreEqual(PlaybackState.Playing, session.State);
            Assert.AreSame(t2, resume.Track);
            Assert.IsFalse(resume.TrackChanged);
            Assert.IsTrue(resume.ShouldPlay);

            // RestoreTrack с paused: false переводит в Stopped.
            PlaybackTransition stoppedRestore = session.RestoreTrack(t1, paused: false);
            Assert.AreSame(t1, session.CurrentTrack);
            Assert.AreEqual(PlaybackState.Stopped, session.State);
            Assert.IsFalse(session.IsPaused);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(t1.IsPlaying);
            Assert.IsFalse(t2.IsPlaying);
            Assert.IsTrue(stoppedRestore.TrackChanged);
            Assert.IsFalse(stoppedRestore.ShouldPlay);
            Assert.IsTrue(stoppedRestore.ShouldStop);
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_RestoresPreferencesEvenWithoutPlaylist()
        {
            var audio = new FakeAudioPlayerService();
            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    Volume = 72,
                    Balance = -35,
                    IsShuffle = true,
                    IsRepeat = true
                }
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                await vm.InitializeAsync();

                Assert.AreEqual(72, vm.Volume, 0.001);
                Assert.AreEqual(72, audio.Volume, 0.001);
                Assert.AreEqual(-35, vm.Balance, 0.001);
                Assert.AreEqual(-35, audio.Balance, 0.001);
                Assert.IsTrue(vm.IsShuffle);
                Assert.IsTrue(vm.IsRepeat);
                Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
                Assert.AreEqual(0, audio.PlayCalls);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_RestoresPausedTrackAtSavedSecond_SyncMediaOpened_AndResumesOnPlay()
        {
            TrackItem t1 = TestData.CreateTrack("First", path: @"C:\Music\First.mp3");
            TrackItem t2 = TestData.CreateTrack("Second", artist: "Queen", duration: "04:00", path: @"C:\Music\Second.mp3", bitRate: "256", khz: "48,0");

            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { t1, t2 };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = t2.Path,
                    TrackIndex = 1,
                    PositionSeconds = 95.5,
                    RestorePaused = true,
                    Volume = 68,
                    Balance = 15,
                    IsShuffle = false,
                    IsRepeat = true
                }
            };

            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromMinutes(4)
            };

            int selectionSyncCalls = 0;
            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                vm.SelectionSyncRequested += (s, e) => selectionSyncCalls++;

                await vm.InitializeAsync();

                Assert.AreEqual(0, audio.PlayCalls, "Восстановление сессии не должно запускать звук автоматически.");
                Assert.AreEqual(1, audio.LoadedPaths.Count);
                Assert.AreEqual(t2.Path, audio.LoadedPaths[0]);
                Assert.AreEqual(PlaybackState.Paused, vm.PlaybackState);
                Assert.IsTrue(vm.IsPaused);
                Assert.IsFalse(vm.IsPlaying);
                Assert.IsTrue(vm.HasLoadedMedia);
                Assert.AreEqual(240.0, vm.ProgressMaximum, 0.001);
                Assert.AreEqual(95.5, vm.ProgressValue, 0.001);
                Assert.AreEqual(95.5, audio.Position.TotalSeconds, 0.001);
                Assert.AreEqual("01:35", vm.CurrentTimeText);
                Assert.AreEqual("01:35 / 04:00", vm.StatusText);
                Assert.AreEqual("Queen - Second (04:00)", vm.TrackInfoText);
                Assert.AreEqual("256", vm.BitRateText);
                Assert.AreEqual("48,0", vm.KhzText);
                Assert.AreSame(vm.Tracks[1], vm.SelectedTrack);
                Assert.IsTrue(vm.Tracks[1].IsPlaying);
                Assert.IsTrue(selectionSyncCalls > 0);
                Assert.IsTrue(vm.PlayCommand.CanExecute(null));
                Assert.IsFalse(vm.PauseCommand.CanExecute(null));
                Assert.IsTrue(vm.StopCommand.CanExecute(null));

                // Перемотка до нажатия Play работает корректно.
                vm.SeekTo(120.0);
                Assert.AreEqual(120.0, vm.ProgressValue, 0.001);
                Assert.AreEqual(120.0, audio.Position.TotalSeconds, 0.001);
                Assert.AreEqual(0, audio.PlayCalls);

                // Нажатие Play продолжает с текущей позиции без повторной загрузки файла.
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(1, audio.PlayCalls);
                Assert.AreEqual(1, audio.LoadedPaths.Count);
                Assert.AreEqual(120.0, audio.Position.TotalSeconds, 0.001);
                Assert.IsTrue(vm.IsPlaying);
                Assert.IsFalse(vm.IsPaused);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_RestoresPausedTrackAtSavedSecond_DeferredMediaOpened()
        {
            TrackItem t1 = TestData.CreateTrack("Deferred", path: @"C:\Music\Deferred.mp3");
            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { t1 };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = t1.Path,
                    TrackIndex = 0,
                    PositionSeconds = 42.25,
                    RestorePaused = true
                }
            };

            // AutoOpenDuration == null имитирует асинхронное MediaOpened (как в WpfAudioPlayerService).
            var audio = new FakeAudioPlayerService();

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                await vm.InitializeAsync();

                Assert.AreEqual(PlaybackState.Paused, vm.PlaybackState);
                Assert.AreEqual(0, audio.PlayCalls);
                Assert.IsTrue(vm.HasLoadedMedia);

                // Когда движок завершает асинхронное открытие, позиция устанавливается на 42.25 сек.
                audio.RaiseMediaOpened(TimeSpan.FromMinutes(3));

                Assert.AreEqual(180.0, vm.ProgressMaximum, 0.001);
                Assert.AreEqual(42.25, vm.ProgressValue, 0.001);
                Assert.AreEqual(42.25, audio.Position.TotalSeconds, 0.001);
                Assert.AreEqual("00:42", vm.CurrentTimeText);
                Assert.AreEqual("00:42 / 03:00", vm.StatusText);
                Assert.AreEqual(0, audio.PlayCalls);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_RestoresStoppedTrackAtZeroWithoutPauseBlink()
        {
            TrackItem t1 = TestData.CreateTrack("StoppedTrack", path: @"C:\Music\StoppedTrack.mp3");
            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { t1 };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = t1.Path,
                    TrackIndex = 0,
                    PositionSeconds = 0,
                    RestorePaused = false,
                    Volume = 40
                }
            };

            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromMinutes(3)
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                await vm.InitializeAsync();

                Assert.AreEqual(0, audio.PlayCalls);
                Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
                Assert.IsFalse(vm.IsPaused);
                Assert.IsFalse(vm.IsPlaying);
                Assert.IsTrue(vm.HasLoadedMedia);
                Assert.AreEqual(0.0, vm.ProgressValue, 0.001);
                Assert.AreEqual("00:00", vm.CurrentTimeText);
                Assert.AreSame(vm.Tracks[0], vm.SelectedTrack);
                Assert.IsTrue(vm.Tracks[0].IsPlaying);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_HandlesDuplicateIndexShiftedIndexAndMissingTrack()
        {
            // 1. Дубликаты в плейлисте -> восстанавливается точный индекс (2-й экземпляр).
            TrackItem dup0 = TestData.CreateTrack("Dup", path: @"C:\Music\Dup.mp3");
            TrackItem other = TestData.CreateTrack("Other", path: @"C:\Music\Other.mp3");
            TrackItem dup2 = TestData.CreateTrack("Dup", path: @"C:\Music\Dup.mp3");

            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { dup0, other, dup2 };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = @"c:\music\dup.mp3",
                    TrackIndex = 2,
                    PositionSeconds = 30,
                    RestorePaused = true
                }
            };

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(2) };
            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                await vm.InitializeAsync();

                Assert.AreSame(vm.Tracks[2], vm.SelectedTrack);
                Assert.IsTrue(vm.Tracks[2].IsPlaying);
                Assert.IsFalse(vm.Tracks[0].IsPlaying);
                Assert.AreEqual(30.0, vm.ProgressValue, 0.001);
            }

            // 2. Смещённый индекс -> fallback на первое совпадение по пути.
            var shiftedSessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = @"C:\Music\Other.mp3",
                    TrackIndex = 10,
                    PositionSeconds = 15,
                    RestorePaused = true
                }
            };
            using (var vmShifted = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(2) },
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                shiftedSessionStorage))
            {
                await vmShifted.InitializeAsync();

                Assert.AreSame(vmShifted.Tracks[1], vmShifted.SelectedTrack);
                Assert.AreEqual(15.0, vmShifted.ProgressValue, 0.001);
            }

            // 3. Отсутствующий трек -> чистый Stopped без активного трека, но Volume/Balance/Shuffle/Repeat восстановлены.
            var missingTrackSession = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = @"C:\Music\Deleted.mp3",
                    TrackIndex = 0,
                    PositionSeconds = 50,
                    RestorePaused = true,
                    Volume = 85,
                    Balance = -20,
                    IsShuffle = true,
                    IsRepeat = true
                }
            };
            var audioMissing = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(2) };
            using (var vmMissing = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audioMissing,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                missingTrackSession))
            {
                await vmMissing.InitializeAsync();

                Assert.AreEqual(0, audioMissing.LoadedPaths.Count);
                Assert.AreEqual(PlaybackState.Stopped, vmMissing.PlaybackState);
                Assert.IsFalse(vmMissing.HasLoadedMedia);
                Assert.IsNull(vmMissing.SelectedTrack);
                Assert.AreEqual(0.0, vmMissing.ProgressValue, 0.001);
                Assert.AreEqual(85.0, vmMissing.Volume, 0.001);
                Assert.AreEqual(-20.0, vmMissing.Balance, 0.001);
                Assert.IsTrue(vmMissing.IsShuffle);
                Assert.IsTrue(vmMissing.IsRepeat);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_ResetsPositionBeyondDurationToZero()
        {
            TrackItem t1 = TestData.CreateTrack("Short", path: @"C:\Music\Short.mp3");
            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { t1 };

            var sessionStorage = new FakeSessionStateService
            {
                StoredState = new SessionState
                {
                    TrackPath = t1.Path,
                    TrackIndex = 0,
                    PositionSeconds = 120.0, // Равно длительности -> должно сброситься в 00:00
                    RestorePaused = true
                }
            };

            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromSeconds(120)
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                await vm.InitializeAsync();

                Assert.AreEqual(PlaybackState.Paused, vm.PlaybackState);
                Assert.AreEqual(0.0, vm.ProgressValue, 0.001);
                Assert.AreEqual(0.0, audio.Position.TotalSeconds, 0.001);
                Assert.AreEqual("00:00", vm.CurrentTimeText);
                Assert.AreEqual("00:00 / 02:00", vm.StatusText);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_CorruptedSessionFallsBackSilently()
        {
            var dialog = new FakeDialogService();
            var failingSession = new FakeSessionStateService
            {
                LoadException = new InvalidDataException("Corrupted session XML")
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                dialog,
                new FakeEqualizerSettingsService(),
                failingSession))
            {
                await vm.InitializeAsync();

                Assert.AreEqual(50.0, vm.Volume, 0.001);
                Assert.AreEqual(0.0, vm.Balance, 0.001);
                Assert.IsFalse(vm.IsShuffle);
                Assert.IsFalse(vm.IsRepeat);
                Assert.AreEqual(0, dialog.WarningMessages.Count);
            }
        }

        [TestMethod]
        public async Task MainViewModel_InitializeAsync_DoesNotOverwriteEarlyUserChanges()
        {
            var sessionGate = new TaskCompletionSource<SessionStateLoadResult>();
            var sessionStorage = new FakeSessionStateService
            {
                OnLoadAsync = (path, ct) => sessionGate.Task
            };

            TrackItem savedTrack = TestData.CreateTrack("Saved", path: @"C:\Music\Saved.mp3");
            var playlistStorage = new FakePlaylistStorageService();
            playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { savedTrack };

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };

            using (var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                audio,
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorage))
            {
                Task initTask = vm.InitializeAsync();

                // Пользователь успел поменять громкость, баланс и Repeat до завершения загрузки.
                vm.Volume = 90;
                vm.Balance = 40;
                vm.IsRepeat = true;

                sessionGate.SetResult(new SessionStateLoadResult(true, new SessionState
                {
                    TrackPath = savedTrack.Path,
                    TrackIndex = 0,
                    PositionSeconds = 25,
                    RestorePaused = true,
                    Volume = 20,
                    Balance = -50,
                    IsShuffle = true,
                    IsRepeat = false
                }));

                await initTask;

                // Пользовательские изменения сохранены, а нетронутые поля (IsShuffle, трек) восстановлены.
                Assert.AreEqual(90.0, vm.Volume, 0.001);
                Assert.AreEqual(40.0, vm.Balance, 0.001);
                Assert.IsTrue(vm.IsRepeat);
                Assert.IsTrue(vm.IsShuffle);
                Assert.AreEqual(25.0, vm.ProgressValue, 0.001);
            }
        }

        [TestMethod]
        public void MainViewModel_Shutdown_CapturesSnapshotBeforeDispose_AndWarnsOnSaveFailure()
        {
            // 1. Закрытие во время Playing -> сохраняется RestorePaused = true и точная позиция до Dispose.
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("Track1", path: @"C:\Music\Track1.mp3");
            TrackItem t2 = TestData.CreateTrack("Track2", path: @"C:\Music\Track2.mp3");
            playList.AddTracks(new[] { t1, t2 });

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(4) };
            var sessionStorage = new FakeSessionStateService();
            var dialog = new FakeDialogService();

            var vm = new MainViewModel(
                new PlaybackSession(playList),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                sessionStorage);

            vm.Volume = 77;
            vm.Balance = -18;
            vm.IsShuffle = true;
            vm.IsRepeat = true;
            vm.PlaySelectedCommand.Execute(t2);
            audio.RaisePositionChanged(TimeSpan.FromSeconds(63.4), TimeSpan.FromMinutes(4));

            vm.Shutdown();

            Assert.IsTrue(audio.IsDisposed);
            Assert.AreEqual(1, sessionStorage.SavedCalls.Count);
            SessionState savedPlaying = sessionStorage.SavedCalls[0].State;
            Assert.AreEqual(t2.Path, savedPlaying.TrackPath);
            Assert.AreEqual(1, savedPlaying.TrackIndex);
            Assert.IsTrue(savedPlaying.RestorePaused);
            Assert.AreEqual(63.4, savedPlaying.PositionSeconds, 0.001);
            Assert.AreEqual(77.0, savedPlaying.Volume, 0.001);
            Assert.AreEqual(-18.0, savedPlaying.Balance, 0.001);
            Assert.IsTrue(savedPlaying.IsShuffle);
            Assert.IsTrue(savedPlaying.IsRepeat);
            Assert.AreEqual(0, dialog.WarningMessages.Count);

            // 2. Закрытие после Stop -> сохраняется активный трек, RestorePaused = false, PositionSeconds = 0.
            var playListStopped = new PlayList();
            TrackItem ts = TestData.CreateTrack("Stopped", path: @"C:\Music\Stopped.mp3");
            playListStopped.AddTrack(ts);
            var sessionStorageStopped = new FakeSessionStateService();
            var vmStopped = new MainViewModel(
                new PlaybackSession(playListStopped),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) },
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                sessionStorageStopped);

            vmStopped.PlayCommand.Execute(null);
            vmStopped.StopCommand.Execute(null);
            vmStopped.Shutdown();

            SessionState savedStopped = sessionStorageStopped.SavedCalls[0].State;
            Assert.AreEqual(ts.Path, savedStopped.TrackPath);
            Assert.AreEqual(0, savedStopped.TrackIndex);
            Assert.IsFalse(savedStopped.RestorePaused);
            Assert.AreEqual(0.0, savedStopped.PositionSeconds, 0.001);

            // 3. Ошибка сохранения на Shutdown -> показывается предупреждение пользователю.
            var failingDialog = new FakeDialogService();
            var failingSaveStorage = new FakeSessionStateService
            {
                SaveException = new IOException("Disk full")
            };
            var vmFail = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                failingDialog,
                new FakeEqualizerSettingsService(),
                failingSaveStorage);

            vmFail.Shutdown();
            Assert.AreEqual(1, failingDialog.WarningMessages.Count);
            StringAssert.Contains(failingDialog.WarningMessages[0].Message, "Disk full");
        }

        [TestMethod]
        public void NAudioPlayerService_LoadAndSeekBeforePlay_PreservesPositionSilently()
        {
            string sampleMp3 = FindBundledSampleMp3();
            if (sampleMp3 == null)
                Assert.Inconclusive("Эталонный MP3-файл не найден рядом со сборкой.");

            using (var player = new NAudioPlayerService())
            {
                player.Load(sampleMp3);
                Assert.IsTrue(player.HasMedia);
                Assert.IsTrue(player.Duration > TimeSpan.FromSeconds(5));

                player.Position = TimeSpan.FromSeconds(5);
                Assert.AreEqual(5.0, player.Position.TotalSeconds, 0.35);
            }
        }

        [TestMethod]
        public void MainWindow_SessionRestore_UpdatesSlidersCheckBoxesProgressAndSelectionInWpfUi()
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        var app = new App
                        {
                            ShutdownMode = ShutdownMode.OnExplicitShutdown
                        };
                        app.InitializeComponent();
                    }

                    TrackItem t1 = TestData.CreateTrack("First", path: @"C:\Music\First.mp3");
                    TrackItem t2 = TestData.CreateTrack("Second", artist: "Artist2", duration: "03:20", path: @"C:\Music\Second.mp3");

                    var playlistStorage = new FakePlaylistStorageService();
                    playlistStorage.StoredPlaylists[playlistStorage.DefaultPlaylistPath] = new[] { t1, t2 };

                    var sessionStorage = new FakeSessionStateService
                    {
                        StoredState = new SessionState
                        {
                            TrackPath = t2.Path,
                            TrackIndex = 1,
                            PositionSeconds = 75.0,
                            RestorePaused = true,
                            Volume = 82,
                            Balance = -25,
                            IsShuffle = true,
                            IsRepeat = true
                        }
                    };

                    var audio = new FakeAudioPlayerService
                    {
                        AutoOpenDuration = TimeSpan.FromSeconds(200)
                    };

                    var vm = new MainViewModel(
                        new PlaybackSession(new PlayList()),
                        new FakeTrackMetadataService(),
                        playlistStorage,
                        audio,
                        new FakeDialogService(),
                        new FakeEqualizerSettingsService(),
                        sessionStorage);

                    var window = new MainWindow(vm)
                    {
                        ShowInTaskbar = false,
                        Left = -3000,
                        Top = -3000
                    };

                    try
                    {
                        window.Show();
                        FlushDispatcher();
                        window.UpdateLayout();

                        var volumeSlider = (Slider)window.FindName("VolumeSlider");
                        var balanceSlider = (Slider)window.FindName("BalanceSlider");
                        var progressSlider = (Slider)window.FindName("SbProgress");
                        var progressBar = (ProgressBar)window.FindName("ProgressPosition");
                        var timeText = (TextBlock)window.FindName("TxbTimeTrekStatus");
                        var shuffleBox = (CheckBox)window.FindName("CheckBoxShaffl");
                        var repeatButton = (Button)window.FindName("BtnRepeatMode");
                        var repeatLabel = (TextBlock)window.FindName("TxbRepeatModeLabel");
                        var repeatOneBadge = (Border)window.FindName("RepeatOneBadge");
                        var tracksList = (ListBox)window.FindName("LbxTreks");

                        Assert.AreEqual(0, audio.PlayCalls);
                        Assert.IsTrue(vm.IsPaused);
                        Assert.AreEqual(82.0, volumeSlider.Value, 0.001);
                        Assert.AreEqual(-25.0, balanceSlider.Value, 0.001);
                        Assert.AreEqual(true, shuffleBox.IsChecked);
                        Assert.IsNotNull(repeatButton);
                        Assert.AreEqual(RepeatMode.All, vm.RepeatMode);
                        Assert.AreEqual("Все", repeatLabel.Text);
                        Assert.AreEqual(Visibility.Collapsed, repeatOneBadge.Visibility);
                        Assert.IsTrue(progressSlider.IsEnabled);
                        Assert.AreEqual(200.0, progressSlider.Maximum, 0.001);
                        Assert.AreEqual(75.0, progressSlider.Value, 0.001);
                        Assert.AreEqual(75.0, progressBar.Value, 0.001);
                        Assert.AreEqual("01:15", timeText.Text);
                        Assert.AreSame(vm.Tracks[1], tracksList.SelectedItem);
                    }
                    finally
                    {
                        window.Close();
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        private static string FindBundledSampleMp3()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "02 Joga.mp3"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\02 Joga.mp3")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\02 Joga.mp3"))
            };

            return candidates.FirstOrDefault(File.Exists);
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

        private static async Task AssertThrowsAsync<TException>(Func<Task> action) where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException)
            {
                return;
            }

            Assert.Fail($"Ожидалось исключение типа {typeof(TException).Name}, но оно не было выброшено.");
        }
    }
}
