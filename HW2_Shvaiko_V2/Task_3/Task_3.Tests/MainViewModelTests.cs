using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_3.Models;
using Task_3.Services;
using Task_3.Tests.Fakes;
using Task_3.ViewModels;

namespace Task_3.Tests
{
    [TestClass]
    public class MainViewModelTests
    {
        private PlayList _playList;
        private PlaybackSession _session;
        private FakeTrackMetadataService _metadataService;
        private FakePlaylistStorageService _playlistStorage;
        private FakeAudioPlayerService _audioPlayer;
        private FakeDialogService _dialogService;
        private MainViewModel _viewModel;

        [TestInitialize]
        public void SetUp()
        {
            _playList = new PlayList();
            _session = new PlaybackSession(_playList);
            _metadataService = new FakeTrackMetadataService();
            _playlistStorage = new FakePlaylistStorageService();
            _audioPlayer = new FakeAudioPlayerService();
            _dialogService = new FakeDialogService();

            _viewModel = new MainViewModel(
                _playList,
                _session,
                _metadataService,
                _playlistStorage,
                _audioPlayer,
                _dialogService);
        }

        [TestMethod]
        public void PlaybackCommands_ControlAudioPlayerAndUpdateTrackDisplay()
        {
            TrackItem t1 = TestData.CreateTrack("Song 1", "Band A", "04:10", @"C:\Music\s1.mp3", "256", "48,0");
            TrackItem t2 = TestData.CreateTrack("Song 2", "Band B", "02:50", @"C:\Music\s2.mp3", "320", "44,1");
            _playList.AddTracks(new[] { t1, t2 });

            _viewModel.PlayCommand.Execute(null);

            Assert.AreEqual(1, _audioPlayer.LoadedPaths.Count);
            Assert.AreEqual(t1.Path, _audioPlayer.LoadedPaths[0]);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
            Assert.AreEqual("Band A-Song 1(04:10)", _viewModel.TrackInfoText);
            Assert.AreEqual("256", _viewModel.BitRateText);
            Assert.AreEqual("48,0", _viewModel.KhzText);

            _viewModel.NextCommand.Execute(null);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[1]);
            Assert.AreEqual(2, _audioPlayer.PlayCalls);
            Assert.AreEqual("Band B-Song 2(02:50)", _viewModel.TrackInfoText);

            _viewModel.PauseCommand.Execute(null);
            Assert.AreEqual(1, _audioPlayer.PauseCalls);

            _viewModel.StopCommand.Execute(null);
            Assert.AreEqual(1, _audioPlayer.StopCalls);
            Assert.AreEqual(0, _viewModel.ProgressValue);
            Assert.AreEqual("00:00", _viewModel.CurrentTimeText);
        }

        [TestMethod]
        public void PlaySelectedCommand_PlaysCurrentlySelectedTrack()
        {
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.SelectedTrack = t2;

            _viewModel.PlaySelectedCommand.Execute(null);

            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[0]);
        }

        [TestMethod]
        public void PlaySelectedCommand_WithTrackParameter_SelectsAndPlaysTrack()
        {
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            TrackItem outside = TestData.CreateTrack("Outside");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.SelectedTrack = t1;

            _viewModel.PlaySelectedCommand.Execute(t2);

            Assert.AreSame(t2, _viewModel.SelectedTrack);
            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[0]);

            _viewModel.PlaySelectedCommand.Execute(outside);
            Assert.AreSame(t2, _viewModel.SelectedTrack);
            Assert.AreEqual(1, _audioPlayer.PlayCalls);
        }

        [TestMethod]
        public void VolumeBalanceAndModes_SynchronizeWithUnderlyingServicesAndSession()
        {
            var changedProperties = new List<string>();
            _viewModel.PropertyChanged += (s, e) => changedProperties.Add(e.PropertyName);

            _viewModel.Volume = 75;
            _viewModel.Balance = -25;
            _viewModel.IsShuffle = true;
            _viewModel.IsRepeat = true;

            Assert.AreEqual(75, _audioPlayer.Volume);
            Assert.AreEqual(-25, _audioPlayer.Balance);
            Assert.IsTrue(_session.IsShuffle);
            Assert.IsTrue(_session.IsRepeat);
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.Volume));
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.Balance));
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.IsShuffle));
            CollectionAssert.Contains(changedProperties, nameof(MainViewModel.IsRepeat));
        }

        [TestMethod]
        public void ProgressEventsAndSeek_UpdateProgressWithoutFightingUserDrag()
        {
            _audioPlayer.RaiseMediaOpened(TimeSpan.FromSeconds(180));
            Assert.AreEqual(180, _viewModel.ProgressMaximum, 0.001);

            _audioPlayer.RaisePositionChanged(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(180));
            Assert.AreEqual(45, _viewModel.ProgressValue, 0.001);
            Assert.AreEqual("00:45", _viewModel.CurrentTimeText);
            Assert.AreEqual("00:45 / 03:00", _viewModel.StatusText);

            _viewModel.BeginSeek();
            _viewModel.ProgressValue = 90;
            _audioPlayer.RaisePositionChanged(TimeSpan.FromSeconds(46), TimeSpan.FromSeconds(180));
            Assert.AreEqual(90, _viewModel.ProgressValue, 0.001);
            Assert.AreEqual("01:30", _viewModel.CurrentTimeText);

            _viewModel.EndSeek();
            Assert.AreEqual(TimeSpan.FromSeconds(90), _audioPlayer.Position);
        }

        [TestMethod]
        public void AudioPlayerMediaEndedAndFailed_AdvanceTrackAndReportWarnings()
        {
            TrackItem t1 = TestData.CreateTrack("First");
            TrackItem t2 = TestData.CreateTrack("Second");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.PlayCommand.Execute(null);

            _audioPlayer.RaiseMediaEnded();
            Assert.AreSame(t2, _session.CurrentTrack);
            Assert.AreEqual(t2.Path, _audioPlayer.LoadedPaths[1]);

            _audioPlayer.RaiseMediaFailed("Corrupted stream");
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);
            Assert.AreEqual("Corrupted stream", _dialogService.WarningMessages[0].Message);
        }

        [TestMethod]
        public void OpenFilesAndLoadFolderCommands_AddTracksAndDisplayMetadataErrors()
        {
            TrackItem fromFiles = TestData.CreateTrack("FileTrack");
            TrackItem fromFolder = TestData.CreateTrack("FolderTrack");

            _dialogService.AudioFilesToReturn = new[] { fromFiles.Path };
            _metadataService.OnLoadFromFilesAsync = paths =>
                Task.FromResult(new TrackLoadResult(new[] { fromFiles }, new[] { "Bad file" }));

            _viewModel.OpenFilesCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(fromFiles, _viewModel.Tracks[0]);
            Assert.AreEqual(1, _dialogService.WarningMessages.Count);
            Assert.AreEqual("Bad file", _dialogService.WarningMessages[0].Message);

            _dialogService.FolderToReturn = @"C:\Music\Rock";
            _metadataService.OnLoadFromFolderAsync = folder =>
                Task.FromResult(new TrackLoadResult(new[] { fromFolder }, Array.Empty<string>()));

            _viewModel.LoadFolderCommand.Execute(null);

            Assert.AreEqual(2, _viewModel.TotalTracks);
            Assert.AreSame(fromFolder, _viewModel.Tracks[1]);
            Assert.AreEqual(@"C:\Music\Rock", _metadataService.RequestedFolders[0]);
        }

        [TestMethod]
        public void SaveAndLoadPlaylistCommands_PersistAndRestoreTracks()
        {
            TrackItem initial = TestData.CreateTrack("Initial");
            _playList.AddTrack(initial);
            _dialogService.SaveFileToReturn = @"C:\Playlists\fav.xml";

            _viewModel.SavePlaylistCommand.Execute(null);

            Assert.AreEqual(1, _playlistStorage.SavedCalls.Count);
            Assert.AreEqual(@"C:\Playlists\fav.xml", _playlistStorage.SavedCalls[0].Path);
            Assert.AreEqual(1, _dialogService.InfoMessages.Count);

            TrackItem restored = TestData.CreateTrack("Restored");
            _playlistStorage.StoredPlaylists[@"C:\Playlists\other.xml"] = new[] { restored };
            _dialogService.OpenFileToReturn = @"C:\Playlists\other.xml";

            _viewModel.LoadPlaylistCommand.Execute(null);

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(restored, _viewModel.Tracks[0]);
            Assert.AreEqual(1, _audioPlayer.UnloadCalls);
            Assert.AreEqual(2, _dialogService.InfoMessages.Count);
        }

        [TestMethod]
        public async Task InitializeAsyncAndShutdown_ManageDefaultPlaylistAndAudioLifecycle()
        {
            TrackItem defaultTrack = TestData.CreateTrack("Default");
            _playlistStorage.StoredPlaylists[_playlistStorage.DefaultPlaylistPath] = new[] { defaultTrack };

            await _viewModel.InitializeAsync();

            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(defaultTrack, _viewModel.Tracks[0]);

            _viewModel.PlayCommand.Execute(null);
            _viewModel.Shutdown();

            Assert.IsFalse(_session.IsPlaying);
            Assert.IsTrue(_audioPlayer.IsDisposed);
            Assert.AreEqual(1, _playlistStorage.SavedCalls.Count);
            Assert.AreEqual(_playlistStorage.DefaultPlaylistPath, _playlistStorage.SavedCalls[0].Path);
        }

        [TestMethod]
        public void RemoveSelectedAndClearCommands_UpdateTracksAndResetDisplay()
        {
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");
            _playList.AddTracks(new[] { t1, t2 });
            _viewModel.SelectedTrack = t1;

            _viewModel.RemoveSelectedTrackCommand.Execute(null);
            Assert.AreEqual(1, _viewModel.TotalTracks);
            Assert.AreSame(t2, _viewModel.Tracks[0]);

            _viewModel.ClearPlaylistCommand.Execute(null);
            Assert.AreEqual(0, _viewModel.TotalTracks);
            Assert.AreEqual("Трек", _viewModel.TrackInfoText);
            Assert.AreEqual("Not playing...", _viewModel.StatusText);
        }

        [TestMethod]
        public void AsyncRelayCommand_PreventsConcurrentReentryWhileExecuting()
        {
            var tcs = new TaskCompletionSource<bool>();
            int executions = 0;
            var command = new AsyncRelayCommand(() =>
            {
                executions++;
                return tcs.Task;
            });

            Assert.IsTrue(command.CanExecute(null));
            command.Execute(null);
            Assert.IsFalse(command.CanExecute(null));
            command.Execute(null);
            Assert.AreEqual(1, executions);

            tcs.SetResult(true);
            Assert.IsTrue(command.CanExecute(null));
        }
    }
}
