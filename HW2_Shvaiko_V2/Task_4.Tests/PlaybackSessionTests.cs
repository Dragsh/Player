using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Tests.Fakes;

namespace Task_4.Tests
{
    [TestClass]
    public class PlaybackSessionTests
    {
        [TestMethod]
        public void Play_EmptyPlaylist_ReturnsNoneAndRemainsStopped()
        {
            var playlist = new PlayList();
            var session = new PlaybackSession(playlist);

            PlaybackTransition transition = session.Play();

            Assert.AreSame(PlaybackTransition.None, transition);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsNull(session.CurrentTrack);
        }

        [TestMethod]
        public void Play_WhenNoCurrentTrack_StartsFirstTrack()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("First");
            TrackItem t1 = TestData.CreateTrack("Second");
            playlist.AddTracks(new[] { t0, t1 });
            var session = new PlaybackSession(playlist);

            PlaybackTransition transition = session.Play();

            Assert.IsTrue(session.IsPlaying);
            Assert.AreSame(t0, session.CurrentTrack);
            Assert.IsTrue(t0.IsPlaying);
            Assert.IsFalse(t1.IsPlaying);
            Assert.IsTrue(transition.TrackChanged);
            Assert.IsTrue(transition.ShouldPlay);
            Assert.IsFalse(transition.ClearSource);
        }

        [TestMethod]
        public void Play_AfterPause_ResumesWithoutReloadingTrack()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("First");
            playlist.AddTrack(t0);
            var session = new PlaybackSession(playlist);

            session.Play();
            PlaybackTransition pauseTransition = session.Pause();
            PlaybackTransition resumeTransition = session.Play();

            Assert.IsFalse(pauseTransition.TrackChanged);
            Assert.IsTrue(pauseTransition.ShouldPause);

            Assert.IsTrue(session.IsPlaying);
            Assert.AreSame(t0, resumeTransition.Track);
            Assert.IsFalse(resumeTransition.TrackChanged);
            Assert.IsTrue(resumeTransition.ShouldPlay);
        }

        [TestMethod]
        public void Stop_WhenPlaying_SetsIsPlayingFalseAndRequestsStop()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("First");
            playlist.AddTrack(t0);
            var session = new PlaybackSession(playlist);
            session.Play();

            PlaybackTransition transition = session.Stop();

            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(transition.ShouldStop);
            Assert.IsFalse(transition.ShouldPlay);
            Assert.IsFalse(transition.TrackChanged);
        }

        [TestMethod]
        public void NextAndPrevious_SequentialMode_WrapAroundPlaylist()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            TrackItem t2 = TestData.CreateTrack("T2");
            playlist.AddTracks(new[] { t0, t1, t2 });
            var session = new PlaybackSession(playlist);

            session.SelectAndPlay(t2);
            PlaybackTransition nextWrap = session.Next();

            Assert.AreSame(t0, session.CurrentTrack);
            Assert.IsTrue(t0.IsPlaying);
            Assert.IsFalse(t2.IsPlaying);
            Assert.IsTrue(nextWrap.TrackChanged);
            Assert.IsTrue(nextWrap.ShouldPlay);

            PlaybackTransition prevWrap = session.Previous();

            Assert.AreSame(t2, session.CurrentTrack);
            Assert.IsTrue(t2.IsPlaying);
            Assert.IsFalse(t0.IsPlaying);
            Assert.IsTrue(prevWrap.TrackChanged);
            Assert.IsTrue(prevWrap.ShouldPlay);
        }

        [TestMethod]
        public void NextAndPrevious_WhenStopped_PreservesStoppedState()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            playlist.AddTracks(new[] { t0, t1 });
            var session = new PlaybackSession(playlist);

            PlaybackTransition next = session.Next();

            Assert.AreSame(t0, session.CurrentTrack);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(next.TrackChanged);
            Assert.IsFalse(next.ShouldPlay);
            Assert.IsTrue(next.ShouldStop);
        }

        [TestMethod]
        public void ShuffleMode_NextAvoidsCurrentAndPreviousRestoresHistory()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            TrackItem t2 = TestData.CreateTrack("T2");
            playlist.AddTracks(new[] { t0, t1, t2 });

            // При currentIndex == 0 и slot == 1 выбор пропускает 0 и попадает на индекс 2 (t2).
            var session = new PlaybackSession(playlist, (min, max) => max);
            session.IsShuffle = true;
            session.SelectAndPlay(t0);

            PlaybackTransition next = session.Next();
            Assert.AreSame(t2, next.Track);
            Assert.AreSame(t2, session.CurrentTrack);

            PlaybackTransition prev = session.Previous();
            Assert.AreSame(t0, prev.Track);
            Assert.AreSame(t0, session.CurrentTrack);
        }

        [TestMethod]
        public void HandleMediaEnded_SequentialLastTrack_RespectsIsRepeat()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            playlist.AddTracks(new[] { t0, t1 });
            var session = new PlaybackSession(playlist);

            session.SelectAndPlay(t0);
            PlaybackTransition toSecond = session.HandleMediaEnded();
            Assert.AreSame(t1, toSecond.Track);
            Assert.IsTrue(toSecond.ShouldPlay);

            session.IsRepeat = false;
            PlaybackTransition stopAtEnd = session.HandleMediaEnded();
            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(stopAtEnd.ShouldStop);
            Assert.IsFalse(stopAtEnd.ShouldPlay);

            session.SelectAndPlay(t1);
            session.IsRepeat = true;
            PlaybackTransition loopToStart = session.HandleMediaEnded();
            Assert.IsTrue(session.IsPlaying);
            Assert.AreSame(t0, loopToStart.Track);
            Assert.IsTrue(loopToStart.TrackChanged);
            Assert.IsTrue(loopToStart.ShouldPlay);
        }

        [TestMethod]
        public void HandleMediaEnded_SingleTrackInShuffleMode_RespectsIsRepeat()
        {
            var playlist = new PlayList();
            TrackItem only = TestData.CreateTrack("Only");
            playlist.AddTrack(only);
            var session = new PlaybackSession(playlist) { IsShuffle = true, IsRepeat = false };
            session.Play();

            PlaybackTransition stopped = session.HandleMediaEnded();
            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(stopped.ShouldStop);

            session.IsRepeat = true;
            session.Play();
            PlaybackTransition repeated = session.HandleMediaEnded();
            Assert.IsTrue(session.IsPlaying);
            Assert.AreSame(only, repeated.Track);
            Assert.IsTrue(repeated.TrackChanged);
            Assert.IsTrue(repeated.ShouldPlay);
        }

        [TestMethod]
        public void RemoveTrack_RemovingCurrentTrack_SwitchesToNeighborAndClearsWhenEmpty()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            playlist.AddTracks(new[] { t0, t1 });
            var session = new PlaybackSession(playlist);
            session.SelectAndPlay(t0);

            PlaybackTransition switched = session.RemoveTrack(t0);
            Assert.AreEqual(1, playlist.Tracks.Count);
            Assert.AreSame(t1, session.CurrentTrack);
            Assert.IsTrue(switched.TrackChanged);
            Assert.IsTrue(switched.ShouldPlay);
            Assert.IsFalse(switched.ClearSource);

            PlaybackTransition cleared = session.RemoveTrack(t1);
            Assert.AreEqual(0, playlist.Tracks.Count);
            Assert.IsNull(session.CurrentTrack);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsTrue(cleared.ClearSource);
            Assert.IsTrue(cleared.ShouldStop);
        }

        [TestMethod]
        public void RemoveTracks_NonCurrentTracks_PreservesPlaybackAndPurgesShuffleHistory()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            TrackItem t2 = TestData.CreateTrack("T2");
            TrackItem t3 = TestData.CreateTrack("T3");
            playlist.AddTracks(new[] { t0, t1, t2, t3 });

            var session = new PlaybackSession(playlist, (min, max) => 0) { IsShuffle = true };
            session.SelectAndPlay(t0);
            session.SelectAndPlay(t1);
            session.SelectAndPlay(t2);

            // В истории перемешивания сейчас [t0, t1]; удаляем t1 и t3 — текущий t2 не затронут.
            PlaybackTransition result = session.RemoveTracks(new[] { t1, t3 });

            Assert.AreSame(PlaybackTransition.None, result);
            Assert.AreSame(t2, session.CurrentTrack);
            Assert.IsTrue(session.IsPlaying);
            Assert.AreEqual(2, playlist.Tracks.Count);

            // Previous в Shuffle должен пропустить удалённый t1 и вернуть t0 из истории.
            PlaybackTransition prev = session.Previous();
            Assert.AreSame(t0, prev.Track);
            Assert.AreSame(t0, session.CurrentTrack);
        }

        [TestMethod]
        public void RemoveTracks_IncludingPlayingCurrentTrack_SwitchesToNearestSurvivingAndPreservesPlaying()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            TrackItem t2 = TestData.CreateTrack("T2");
            TrackItem t3 = TestData.CreateTrack("T3");
            TrackItem t4 = TestData.CreateTrack("T4");
            playlist.AddTracks(new[] { t0, t1, t2, t3, t4 });

            var session = new PlaybackSession(playlist);
            session.SelectAndPlay(t2);

            // Удаляем [t0, t2, t3] — ближайший выживший после t2 это t4.
            PlaybackTransition toT4 = session.RemoveTracks(new[] { t0, t2, t3 });
            Assert.AreEqual(2, playlist.Tracks.Count);
            Assert.AreSame(t4, session.CurrentTrack);
            Assert.IsTrue(session.IsPlaying);
            Assert.IsTrue(t4.IsPlaying);
            Assert.IsFalse(t2.IsPlaying);
            Assert.IsTrue(toT4.TrackChanged);
            Assert.IsTrue(toT4.ShouldPlay);
            Assert.IsFalse(toT4.ClearSource);

            // Удаляем хвост [t4] — переключаемся на последний выживший t1.
            PlaybackTransition toT1 = session.RemoveTracks(new[] { t4 });
            Assert.AreEqual(1, playlist.Tracks.Count);
            Assert.AreSame(t1, session.CurrentTrack);
            Assert.IsTrue(session.IsPlaying);
            Assert.IsTrue(toT1.TrackChanged);
            Assert.IsTrue(toT1.ShouldPlay);
        }

        [TestMethod]
        public void RemoveTracks_IncludingPausedCurrentTrack_SwitchesStoppedAndClearWhenAllDeleted()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            TrackItem t2 = TestData.CreateTrack("T2");
            playlist.AddTracks(new[] { t0, t1, t2 });

            var session = new PlaybackSession(playlist);
            session.SelectAndPlay(t1);
            session.Pause();

            PlaybackTransition switched = session.RemoveTracks(new[] { t1, t2 });
            Assert.AreEqual(1, playlist.Tracks.Count);
            Assert.AreSame(t0, session.CurrentTrack);
            Assert.AreEqual(PlaybackState.Stopped, session.State);
            Assert.IsTrue(switched.TrackChanged);
            Assert.IsFalse(switched.ShouldPlay);
            Assert.IsTrue(switched.ShouldStop);
            Assert.IsFalse(switched.ClearSource);

            PlaybackTransition cleared = session.RemoveTracks(new[] { t0 });
            Assert.AreEqual(0, playlist.Tracks.Count);
            Assert.IsNull(session.CurrentTrack);
            Assert.AreEqual(PlaybackState.Stopped, session.State);
            Assert.IsTrue(cleared.ClearSource);
            Assert.IsTrue(cleared.ShouldStop);
        }

        [TestMethod]
        public void ClearAndLoadTracks_ResetCurrentTrackAndClearSource()
        {
            var playlist = new PlayList();
            playlist.AddTrack(TestData.CreateTrack("Old"));
            var session = new PlaybackSession(playlist);
            session.Play();

            PlaybackTransition clearTransition = session.Clear();
            Assert.IsTrue(clearTransition.ClearSource);
            Assert.IsNull(session.CurrentTrack);
            Assert.AreEqual(0, playlist.Tracks.Count);

            TrackItem loaded = TestData.CreateTrack("Loaded");
            PlaybackTransition loadTransition = session.LoadTracks(new[] { loaded });
            Assert.IsTrue(loadTransition.ClearSource);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsNull(session.CurrentTrack);
            Assert.AreEqual(1, playlist.Tracks.Count);
            Assert.AreSame(loaded, playlist.Tracks[0]);
        }

        [TestMethod]
        public void Pause_WhenStoppedOrPaused_ReturnsNoneAndDoesNotEnterPausedState()
        {
            var playlist = new PlayList();
            playlist.AddTrack(TestData.CreateTrack("Only"));
            var session = new PlaybackSession(playlist);

            Assert.AreSame(PlaybackTransition.None, session.Pause());
            Assert.AreEqual(PlaybackState.Stopped, session.State);
            Assert.IsFalse(session.IsPaused);

            session.Play();
            PlaybackTransition paused = session.Pause();
            Assert.IsTrue(paused.ShouldPause);
            Assert.AreEqual(PlaybackState.Paused, session.State);
            Assert.IsTrue(session.IsPaused);

            Assert.AreSame(PlaybackTransition.None, session.Pause());
            Assert.AreEqual(PlaybackState.Paused, session.State);
        }

        [TestMethod]
        public void HandleMediaFailed_TransitionsToStoppedState()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("Broken");
            playlist.AddTrack(t0);
            var session = new PlaybackSession(playlist);
            session.Play();

            PlaybackTransition failed = session.HandleMediaFailed();

            Assert.AreEqual(PlaybackState.Stopped, session.State);
            Assert.IsFalse(session.IsPlaying);
            Assert.IsFalse(session.IsPaused);
            Assert.AreSame(t0, session.CurrentTrack);
            Assert.IsTrue(failed.ShouldStop);
        }

        [TestMethod]
        public void ShuffleHistory_IsBoundedByMaxShuffleHistory()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            playlist.AddTracks(new[] { t0, t1 });

            var session = new PlaybackSession(playlist, (min, max) => 0) { IsShuffle = true };
            session.SelectAndPlay(t0);

            for (int i = 0; i < PlaybackSession.MaxShuffleHistory + 50; i++)
                session.Next();

            int backSteps = 0;
            TrackItem prev = session.CurrentTrack;
            for (int i = 0; i < PlaybackSession.MaxShuffleHistory + 10; i++)
            {
                session.Previous();
                if (!ReferenceEquals(session.CurrentTrack, prev))
                    backSteps++;
                prev = session.CurrentTrack;
            }

            Assert.IsTrue(backSteps > 0);
        }
    }
}
