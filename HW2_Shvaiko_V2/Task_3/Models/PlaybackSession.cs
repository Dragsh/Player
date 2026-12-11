using System;
using System.Collections.Generic;

namespace Task_2.Models
{
    /// <summary>
    /// Результат операции над очередью воспроизведения, описывающий требуемую реакцию UI/плеера.
    /// </summary>
    public sealed class PlaybackTransition
    {
        public static readonly PlaybackTransition None = new PlaybackTransition(
            track: null,
            trackChanged: false,
            shouldPlay: false,
            shouldPause: false,
            shouldStop: false,
            clearSource: false);

        public TrackItem Track { get; }
        public bool TrackChanged { get; }
        public bool ShouldPlay { get; }
        public bool ShouldPause { get; }
        public bool ShouldStop { get; }
        public bool ClearSource { get; }

        public PlaybackTransition(
            TrackItem track,
            bool trackChanged,
            bool shouldPlay,
            bool shouldPause,
            bool shouldStop,
            bool clearSource)
        {
            Track = track;
            TrackChanged = trackChanged;
            ShouldPlay = shouldPlay;
            ShouldPause = shouldPause;
            ShouldStop = shouldStop;
            ClearSource = clearSource;
        }
    }

    /// <summary>
    /// Управляет активным треком, историей перемешивания, режимами повтора/перемешивания и состоянием воспроизведения.
    /// </summary>
    public class PlaybackSession
    {
        private readonly List<TrackItem> _shuffleHistory = new List<TrackItem>();
        private readonly Random _random;
        private readonly Func<int, int, int> _nextRandomInclusive;

        public PlayList PlayList { get; }
        public TrackItem CurrentTrack { get; private set; }
        public bool IsPlaying { get; private set; }
        public bool IsShuffle { get; set; }
        public bool IsRepeat { get; set; }

        public PlaybackSession(PlayList playList, Func<int, int, int> nextRandomInclusive = null)
        {
            PlayList = playList ?? throw new ArgumentNullException(nameof(playList));
            if (nextRandomInclusive != null)
            {
                _nextRandomInclusive = nextRandomInclusive;
            }
            else
            {
                _random = new Random();
                _nextRandomInclusive = (minInclusive, maxInclusive) =>
                    _random.Next(minInclusive, maxInclusive + 1);
            }
        }

        public PlaybackTransition Play()
        {
            if (PlayList.Tracks.Count == 0)
            {
                IsPlaying = false;
                return PlaybackTransition.None;
            }

            if (CurrentTrack == null)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                IsPlaying = true;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            IsPlaying = true;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
        }

        public PlaybackTransition Pause()
        {
            if (CurrentTrack == null)
            {
                IsPlaying = false;
                return PlaybackTransition.None;
            }

            IsPlaying = false;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: true, shouldStop: false, clearSource: false);
        }

        public PlaybackTransition Stop()
        {
            IsPlaying = false;
            if (CurrentTrack == null)
                return PlaybackTransition.None;

            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
        }

        public PlaybackTransition SelectAndPlay(TrackItem track)
        {
            if (track == null || PlayList.IndexOf(track) < 0)
                return PlaybackTransition.None;

            if (IsShuffle && CurrentTrack != null && !ReferenceEquals(CurrentTrack, track))
                _shuffleHistory.Add(CurrentTrack);

            SetCurrentTrack(track);
            IsPlaying = true;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
        }

        public PlaybackTransition Next()
        {
            if (PlayList.Tracks.Count == 0)
                return PlaybackTransition.None;

            bool preservePlaying = IsPlaying;
            if (CurrentTrack == null)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                IsPlaying = preservePlaying;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            TrackItem nextTrack;
            if (IsShuffle)
            {
                _shuffleHistory.Add(CurrentTrack);
                nextTrack = PickRandomTrackExcludingCurrent();
            }
            else
            {
                int currentIndex = PlayList.IndexOf(CurrentTrack);
                int nextIndex = currentIndex < 0 ? 0 : (currentIndex + 1) % PlayList.Tracks.Count;
                nextTrack = PlayList.Tracks[nextIndex];
            }

            SetCurrentTrack(nextTrack);
            IsPlaying = preservePlaying;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
        }

        public PlaybackTransition Previous()
        {
            if (PlayList.Tracks.Count == 0)
                return PlaybackTransition.None;

            bool preservePlaying = IsPlaying;
            if (CurrentTrack == null)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                IsPlaying = preservePlaying;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            TrackItem prevTrack;
            if (IsShuffle)
            {
                prevTrack = PopValidFromHistory() ?? PickRandomTrackExcludingCurrent();
            }
            else
            {
                int currentIndex = PlayList.IndexOf(CurrentTrack);
                int prevIndex = currentIndex < 0
                    ? 0
                    : (currentIndex - 1 + PlayList.Tracks.Count) % PlayList.Tracks.Count;
                prevTrack = PlayList.Tracks[prevIndex];
            }

            SetCurrentTrack(prevTrack);
            IsPlaying = preservePlaying;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
        }

        public PlaybackTransition HandleMediaEnded()
        {
            if (PlayList.Tracks.Count == 0 || CurrentTrack == null)
            {
                IsPlaying = false;
                return new PlaybackTransition(null, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
            }

            if (IsShuffle)
            {
                if (PlayList.Tracks.Count == 1)
                {
                    if (IsRepeat)
                    {
                        IsPlaying = true;
                        return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
                    }

                    IsPlaying = false;
                    return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
                }

                _shuffleHistory.Add(CurrentTrack);
                TrackItem nextRandom = PickRandomTrackExcludingCurrent();
                SetCurrentTrack(nextRandom);
                IsPlaying = true;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            int currentIndex = PlayList.IndexOf(CurrentTrack);
            if (currentIndex >= 0 && currentIndex < PlayList.Tracks.Count - 1)
            {
                SetCurrentTrack(PlayList.Tracks[currentIndex + 1]);
                IsPlaying = true;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (IsRepeat)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                IsPlaying = true;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            IsPlaying = false;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
        }

        public PlaybackTransition RemoveTrack(TrackItem track)
        {
            int removedIndex = PlayList.IndexOf(track);
            if (removedIndex < 0)
                return PlaybackTransition.None;

            _shuffleHistory.RemoveAll(t => ReferenceEquals(t, track));

            if (!ReferenceEquals(track, CurrentTrack))
            {
                PlayList.RemoveAt(removedIndex);
                return PlaybackTransition.None;
            }

            bool wasPlaying = IsPlaying;
            SetCurrentTrack(null);
            PlayList.RemoveAt(removedIndex);

            if (PlayList.Tracks.Count == 0)
            {
                IsPlaying = false;
                return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
            }

            int neighborIndex = removedIndex < PlayList.Tracks.Count
                ? removedIndex
                : PlayList.Tracks.Count - 1;

            SetCurrentTrack(PlayList.Tracks[neighborIndex]);
            IsPlaying = wasPlaying;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: wasPlaying, shouldPause: false, shouldStop: !wasPlaying, clearSource: false);
        }

        public PlaybackTransition Clear()
        {
            _shuffleHistory.Clear();
            SetCurrentTrack(null);
            IsPlaying = false;
            PlayList.Clear();
            return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
        }

        /// <summary>
        /// Заменяет содержимое плейлиста на переданный набор треков и сбрасывает текущую сессию.
        /// </summary>
        public PlaybackTransition LoadTracks(IEnumerable<TrackItem> tracks)
        {
            _shuffleHistory.Clear();
            SetCurrentTrack(null);
            IsPlaying = false;
            PlayList.ReplaceAll(tracks);
            return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
        }

        private void SetCurrentTrack(TrackItem next)
        {
            if (CurrentTrack != null && !ReferenceEquals(CurrentTrack, next))
                CurrentTrack.IsPlaying = false;

            CurrentTrack = next;

            if (CurrentTrack != null)
                CurrentTrack.IsPlaying = true;
        }

        private TrackItem PickRandomTrackExcludingCurrent()
        {
            int count = PlayList.Tracks.Count;
            if (count <= 1)
                return PlayList.Tracks[0];

            int currentIndex = PlayList.IndexOf(CurrentTrack);
            if (currentIndex < 0)
                return PlayList.Tracks[_nextRandomInclusive(0, count - 1)];

            int slot = _nextRandomInclusive(0, count - 2);
            if (slot >= currentIndex)
                slot++;

            return PlayList.Tracks[slot];
        }

        private TrackItem PopValidFromHistory()
        {
            while (_shuffleHistory.Count > 0)
            {
                int lastIndex = _shuffleHistory.Count - 1;
                TrackItem candidate = _shuffleHistory[lastIndex];
                _shuffleHistory.RemoveAt(lastIndex);

                if (candidate != null && !ReferenceEquals(candidate, CurrentTrack) && PlayList.IndexOf(candidate) >= 0)
                    return candidate;
            }

            return null;
        }
    }
}
