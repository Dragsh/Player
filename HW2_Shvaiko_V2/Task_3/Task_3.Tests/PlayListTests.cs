using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_3.Models;
using Task_3.Tests.Fakes;

namespace Task_3.Tests
{
    [TestClass]
    public class PlayListTests
    {
        [TestMethod]
        public void AddTrack_AssignsSequentialIdsAndIgnoresNull()
        {
            var playlist = new PlayList();
            TrackItem first = TestData.CreateTrack("First");
            TrackItem second = TestData.CreateTrack("Second");

            playlist.AddTrack(null);
            playlist.AddTrack(first);
            playlist.AddTrack(second);

            Assert.AreEqual(2, playlist.Tracks.Count);
            Assert.AreEqual(0, first.Id);
            Assert.AreEqual(1, first.DisplayNumber);
            Assert.AreEqual(1, second.Id);
            Assert.AreEqual(2, second.DisplayNumber);
        }

        [TestMethod]
        public void AddTracks_AppendsNonNullTracksInOrder()
        {
            var playlist = new PlayList();
            TrackItem t1 = TestData.CreateTrack("One");
            TrackItem t2 = TestData.CreateTrack("Two");

            playlist.AddTracks(new TrackItem[] { t1, null, t2 });
            playlist.AddTracks(null);

            Assert.AreEqual(2, playlist.Tracks.Count);
            Assert.AreSame(t1, playlist.Tracks[0]);
            Assert.AreSame(t2, playlist.Tracks[1]);
            Assert.AreEqual(0, t1.Id);
            Assert.AreEqual(1, t1.DisplayNumber);
            Assert.AreEqual(1, t2.Id);
            Assert.AreEqual(2, t2.DisplayNumber);
        }

        [TestMethod]
        public void RemoveAt_ValidIndex_RemovesTrackAndReindexesRemaining()
        {
            var playlist = new PlayList();
            TrackItem t0 = TestData.CreateTrack("T0");
            TrackItem t1 = TestData.CreateTrack("T1");
            TrackItem t2 = TestData.CreateTrack("T2");
            playlist.AddTracks(new[] { t0, t1, t2 });

            bool removed = playlist.RemoveAt(0);

            Assert.IsTrue(removed);
            Assert.AreEqual(2, playlist.Tracks.Count);
            Assert.AreSame(t1, playlist.Tracks[0]);
            Assert.AreSame(t2, playlist.Tracks[1]);
            Assert.AreEqual(0, t1.Id);
            Assert.AreEqual(1, t1.DisplayNumber);
            Assert.AreEqual(1, t2.Id);
            Assert.AreEqual(2, t2.DisplayNumber);
        }

        [TestMethod]
        public void RemoveAt_OutOfRange_ReturnsFalse()
        {
            var playlist = new PlayList();
            playlist.AddTrack(TestData.CreateTrack("Only"));

            Assert.IsFalse(playlist.RemoveAt(-1));
            Assert.IsFalse(playlist.RemoveAt(1));
            Assert.AreEqual(1, playlist.Tracks.Count);
        }

        [TestMethod]
        public void ReplaceAll_ReplacesTracksResetsIsPlayingAndReindexes()
        {
            var playlist = new PlayList();
            playlist.AddTrack(TestData.CreateTrack("Old"));

            TrackItem incoming1 = TestData.CreateTrack("New1");
            incoming1.IsPlaying = true;
            incoming1.Id = 99;
            TrackItem incoming2 = TestData.CreateTrack("New2");

            playlist.ReplaceAll(new TrackItem[] { null, incoming1, incoming2 });

            Assert.AreEqual(2, playlist.Tracks.Count);
            Assert.IsFalse(incoming1.IsPlaying);
            Assert.AreEqual(0, incoming1.Id);
            Assert.AreEqual(1, incoming2.Id);
        }

        [TestMethod]
        public void CreatePersistenceSnapshot_ClonesTracksWithNeutralIsPlaying()
        {
            var playlist = new PlayList();
            TrackItem active = TestData.CreateTrack("Active");
            active.IsPlaying = true;
            playlist.AddTrack(active);

            IReadOnlyList<TrackItem> snapshot = playlist.CreatePersistenceSnapshot();

            Assert.AreEqual(1, snapshot.Count);
            Assert.AreNotSame(active, snapshot.Single());
            Assert.IsFalse(snapshot[0].IsPlaying);
            Assert.IsTrue(active.IsPlaying);
            Assert.AreEqual(active.Title, snapshot[0].Title);
            Assert.AreEqual(active.Path, snapshot[0].Path);
            Assert.AreEqual(active.Id, snapshot[0].Id);
        }

        [TestMethod]
        public void IndexOf_ReturnsMatchingIndexOrMinusOne()
        {
            var playlist = new PlayList();
            TrackItem track = TestData.CreateTrack("Present");
            TrackItem absent = TestData.CreateTrack("Absent");
            playlist.AddTrack(track);

            Assert.AreEqual(0, playlist.IndexOf(track));
            Assert.AreEqual(-1, playlist.IndexOf(absent));
            Assert.AreEqual(-1, playlist.IndexOf(null));
        }

        [TestMethod]
        public void TrackItem_DisplayNumber_IsOneBasedAndRaisesPropertyChanged()
        {
            TrackItem track = TestData.CreateTrack("Sample");
            var changed = new List<string>();
            track.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            Assert.AreEqual(0, track.Id);
            Assert.AreEqual(1, track.DisplayNumber);

            track.Id = 4;

            Assert.AreEqual(5, track.DisplayNumber);
            CollectionAssert.Contains(changed, nameof(TrackItem.Id));
            CollectionAssert.Contains(changed, nameof(TrackItem.DisplayNumber));
            CollectionAssert.Contains(changed, nameof(TrackItem.DisplayHeader));
        }

        [TestMethod]
        public void TrackItem_DisplayTitleAndNormalizeMetadata_HandleEmptyArtistAndNullFields()
        {
            var raw = new TrackItem { Path = @"C:\Music\Instrumental.mp3" };
            raw.NormalizeMetadata();

            Assert.AreEqual("Instrumental", raw.Title);
            Assert.AreEqual("Instrumental", raw.DisplayTitle);
            Assert.AreEqual("1. Instrumental", raw.DisplayHeader);
            Assert.AreEqual("00:00", raw.Duration);
            Assert.AreEqual("000", raw.BitRate);
            Assert.AreEqual("00,0", raw.Khz);

            TrackItem full = TestData.CreateTrack("Bohemian Rhapsody", "Queen");
            Assert.AreEqual("Queen - Bohemian Rhapsody", full.DisplayTitle);
            Assert.AreEqual("1. Queen - Bohemian Rhapsody", full.DisplayHeader);
            StringAssert.Contains(full.ToolTipText, "Queen - Bohemian Rhapsody");
        }
    }
}
