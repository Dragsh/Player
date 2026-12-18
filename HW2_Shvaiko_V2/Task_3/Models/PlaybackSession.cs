using System;
using System.Collections.Generic;

namespace Task_3.Models
{
    /// <summary>
    /// Текущее состояние воспроизведения сессии.
    /// </summary>
    public enum PlaybackState
    {
        Stopped,
        Playing,
        Paused
    }

    /// <summary>
    /// Режим повтора воспроизведения: выключен, весь плейлист или один трек.
    /// </summary>
    public enum RepeatMode
    {
        Off = 0,
        All = 1,
        One = 2
    }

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
        public const int MaxShuffleHistory = 500;

        private readonly List<TrackItem> _shuffleHistory = new List<TrackItem>();
        private readonly Random _random;
        private readonly Func<int, int, int> _nextRandomInclusive;

        private RepeatMode _repeatMode = RepeatMode.Off;

        public PlayList PlayList { get; }
        public TrackItem CurrentTrack { get; private set; }
        public PlaybackState State { get; private set; } = PlaybackState.Stopped;
        public bool IsPlaying => State == PlaybackState.Playing;
        public bool IsPaused => State == PlaybackState.Paused;
        public bool IsShuffle { get; set; }

        public RepeatMode RepeatMode
        {
            get => _repeatMode;
            set => _repeatMode = Enum.IsDefined(typeof(RepeatMode), value) ? value : RepeatMode.Off;
        }

        public bool IsRepeat
        {
            get => _repeatMode != RepeatMode.Off;
            set => _repeatMode = value ? RepeatMode.All : RepeatMode.Off;
        }

        /// <summary>
        /// Циклически переключает режим повтора: Off -> All -> One -> Off.
        /// </summary>
        public RepeatMode CycleRepeatMode()
        {
            switch (_repeatMode)
            {
                case RepeatMode.Off:
                    _repeatMode = RepeatMode.All;
                    break;
                case RepeatMode.All:
                    _repeatMode = RepeatMode.One;
                    break;
                default:
                    _repeatMode = RepeatMode.Off;
                    break;
            }

            return _repeatMode;
        }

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
                State = PlaybackState.Stopped;
                return PlaybackTransition.None;
            }

            if (CurrentTrack == null)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            State = PlaybackState.Playing;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
        }

        public PlaybackTransition Pause()
        {
            if (CurrentTrack == null || State != PlaybackState.Playing)
                return PlaybackTransition.None;

            State = PlaybackState.Paused;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: true, shouldStop: false, clearSource: false);
        }

        public PlaybackTransition TogglePlayPause()
        {
            return IsPlaying ? Pause() : Play();
        }

        public PlaybackTransition Stop()
        {
            State = PlaybackState.Stopped;
            if (CurrentTrack == null)
                return PlaybackTransition.None;

            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
        }

        public PlaybackTransition SelectAndPlay(TrackItem track)
        {
            if (track == null || PlayList.IndexOf(track) < 0)
                return PlaybackTransition.None;

            if (IsShuffle && CurrentTrack != null && !ReferenceEquals(CurrentTrack, track))
                PushShuffleHistory(CurrentTrack);

            SetCurrentTrack(track);
            State = PlaybackState.Playing;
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
                State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            TrackItem nextTrack;
            if (IsShuffle)
            {
                if (PlayList.Tracks.Count > 1)
                    PushShuffleHistory(CurrentTrack);

                nextTrack = PickRandomTrackExcludingCurrent();
            }
            else
            {
                int currentIndex = PlayList.IndexOf(CurrentTrack);
                int nextIndex = currentIndex < 0 ? 0 : (currentIndex + 1) % PlayList.Tracks.Count;
                nextTrack = PlayList.Tracks[nextIndex];
            }

            SetCurrentTrack(nextTrack);
            State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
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
                State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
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
            State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
        }

        public PlaybackTransition HandleMediaEnded()
        {
            if (PlayList.Tracks.Count == 0 || CurrentTrack == null)
            {
                State = PlaybackState.Stopped;
                return new PlaybackTransition(null, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
            }

            if (RepeatMode == RepeatMode.One)
            {
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (IsShuffle)
            {
                if (PlayList.Tracks.Count == 1)
                {
                    if (RepeatMode == RepeatMode.All)
                    {
                        State = PlaybackState.Playing;
                        return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
                    }

                    State = PlaybackState.Stopped;
                    return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
                }

                PushShuffleHistory(CurrentTrack);
                TrackItem nextRandom = PickRandomTrackExcludingCurrent();
                SetCurrentTrack(nextRandom);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            int currentIndex = PlayList.IndexOf(CurrentTrack);
            if (currentIndex >= 0 && currentIndex < PlayList.Tracks.Count - 1)
            {
                SetCurrentTrack(PlayList.Tracks[currentIndex + 1]);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (RepeatMode == RepeatMode.All)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            State = PlaybackState.Stopped;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
        }

        /// <summary>
        /// Проверяет без изменения состояния, есть ли следующий трек для автоматического перехода/кроссфейда.
        /// </summary>
        public bool HasNextTrackForAutoAdvance()
        {
            if (PlayList.Tracks.Count == 0 || CurrentTrack == null)
                return false;

            if (RepeatMode == RepeatMode.One)
                return true;

            if (IsShuffle)
                return PlayList.Tracks.Count > 1 || RepeatMode == RepeatMode.All;

            int currentIndex = PlayList.IndexOf(CurrentTrack);
            return (currentIndex >= 0 && currentIndex < PlayList.Tracks.Count - 1) ||
                   RepeatMode == RepeatMode.All;
        }

        /// <summary>
        /// Возвращает упорядоченный список кандидатов для автоматического кроссфейда без изменения состояния сессии.
        /// </summary>
        public IReadOnlyList<TrackItem> GetAutoAdvanceCandidates()
        {
            var result = new List<TrackItem>();
            int count = PlayList.Tracks.Count;
            if (count == 0 || CurrentTrack == null)
                return result;

            if (RepeatMode == RepeatMode.One)
            {
                result.Add(CurrentTrack);
                return result;
            }

            if (IsShuffle)
            {
                if (count == 1)
                {
                    if (RepeatMode == RepeatMode.All)
                        result.Add(CurrentTrack);
                    return result;
                }

                TrackItem primary = PickRandomTrackExcludingCurrent();
                result.Add(primary);
                for (int i = 0; i < count; i++)
                {
                    TrackItem item = PlayList.Tracks[i];
                    if (!ReferenceEquals(item, CurrentTrack) && !ReferenceEquals(item, primary))
                        result.Add(item);
                }

                return result;
            }

            int currentIndex = PlayList.IndexOf(CurrentTrack);
            if (currentIndex < 0)
                return result;

            for (int i = currentIndex + 1; i < count; i++)
                result.Add(PlayList.Tracks[i]);

            if (RepeatMode == RepeatMode.All)
            {
                for (int i = 0; i <= currentIndex; i++)
                    result.Add(PlayList.Tracks[i]);
            }

            return result;
        }

        /// <summary>
        /// Атомарно фиксирует автоматический переход (кроссфейд) на выбранный трек с обновлением истории перемешивания.
        /// </summary>
        public PlaybackTransition CommitAutoAdvance(TrackItem nextTrack)
        {
            if (nextTrack == null || PlayList.IndexOf(nextTrack) < 0)
                return PlaybackTransition.None;

            if (IsShuffle && CurrentTrack != null && !ReferenceEquals(CurrentTrack, nextTrack))
                PushShuffleHistory(CurrentTrack);

            SetCurrentTrack(nextTrack);
            State = PlaybackState.Playing;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
        }

        /// <summary>
        /// Синхронизирует состояние сессии при ошибке загрузки или воспроизведения текущего файла.
        /// </summary>
        public PlaybackTransition HandleMediaFailed()
        {
            State = PlaybackState.Stopped;
            return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
        }

        public PlaybackTransition RemoveTrack(TrackItem track)
        {
            if (track == null)
                return PlaybackTransition.None;

            return RemoveTracks(new[] { track });
        }

        /// <summary>
        /// Пакетно удаляет переданные треки из плейлиста, очищает их из истории перемешивания
        /// и при удалении текущего трека переключает сессию на ближайший оставшийся трек.
        /// </summary>
        public PlaybackTransition RemoveTracks(IEnumerable<TrackItem> tracks)
        {
            if (tracks == null)
                return PlaybackTransition.None;

            var requested = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            foreach (TrackItem track in tracks)
            {
                if (track != null)
                    requested.Add(track);
            }

            if (requested.Count == 0)
                return PlaybackTransition.None;

            var presentToRemove = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            int currentOriginalIndex = -1;
            int removedBeforeCurrent = 0;

            for (int i = 0; i < PlayList.Tracks.Count; i++)
            {
                TrackItem item = PlayList.Tracks[i];
                bool isCurrent = ReferenceEquals(item, CurrentTrack);
                if (isCurrent)
                    currentOriginalIndex = i;

                if (requested.Contains(item))
                {
                    presentToRemove.Add(item);
                    if (currentOriginalIndex < 0)
                        removedBeforeCurrent++;
                }
            }

            if (presentToRemove.Count == 0)
                return PlaybackTransition.None;

            _shuffleHistory.RemoveAll(t => presentToRemove.Contains(t));

            bool removingCurrent = CurrentTrack != null && presentToRemove.Contains(CurrentTrack);
            if (!removingCurrent)
            {
                PlayList.RemoveTracks(presentToRemove);
                return PlaybackTransition.None;
            }

            bool wasPlaying = IsPlaying;
            SetCurrentTrack(null);
            PlayList.RemoveTracks(presentToRemove);

            if (PlayList.Tracks.Count == 0)
            {
                State = PlaybackState.Stopped;
                return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
            }

            int survivingIndex = currentOriginalIndex - removedBeforeCurrent;
            if (survivingIndex < 0)
                survivingIndex = 0;
            else if (survivingIndex >= PlayList.Tracks.Count)
                survivingIndex = PlayList.Tracks.Count - 1;

            SetCurrentTrack(PlayList.Tracks[survivingIndex]);
            State = wasPlaying ? PlaybackState.Playing : PlaybackState.Stopped;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: wasPlaying, shouldPause: false, shouldStop: !wasPlaying, clearSource: false);
        }

        /// <summary>
        /// Удаляет дубликаты треков по каноническому пути (сохраняя первое вхождение).
        /// Если активный трек является дубликатом, бесшовно переносит CurrentTrack и историю перемешивания
        /// на сохраняемое первое вхождение без прерывания воспроизведения.
        /// Возвращает количество удалённых дубликатов.
        /// </summary>
        public int RemoveDuplicates()
        {
            IReadOnlyDictionary<TrackItem, TrackItem> duplicateToKeeper = PlayList.FindDuplicateMappings();
            if (duplicateToKeeper.Count == 0)
                return 0;

            if (CurrentTrack != null && duplicateToKeeper.TryGetValue(CurrentTrack, out TrackItem keeper))
                SetCurrentTrack(keeper);

            for (int i = _shuffleHistory.Count - 1; i >= 0; i--)
            {
                TrackItem entry = _shuffleHistory[i];
                if (duplicateToKeeper.TryGetValue(entry, out TrackItem historyKeeper))
                    _shuffleHistory[i] = historyKeeper;
            }

            for (int i = _shuffleHistory.Count - 1; i > 0; i--)
            {
                if (ReferenceEquals(_shuffleHistory[i], _shuffleHistory[i - 1]))
                    _shuffleHistory.RemoveAt(i);
            }

            return PlayList.RemoveTracks(duplicateToKeeper.Keys);
        }

        public PlaybackTransition Clear()
        {
            _shuffleHistory.Clear();
            SetCurrentTrack(null);
            State = PlaybackState.Stopped;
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
            State = PlaybackState.Stopped;
            PlayList.ReplaceAll(tracks);
            return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
        }

        /// <summary>
        /// Восстанавливает активный трек в состоянии паузы или остановки без автозапуска воспроизведения.
        /// </summary>
        public PlaybackTransition RestoreTrack(TrackItem track, bool paused)
        {
            if (track == null || PlayList.IndexOf(track) < 0)
                return PlaybackTransition.None;

            _shuffleHistory.Clear();
            SetCurrentTrack(track);
            State = paused ? PlaybackState.Paused : PlaybackState.Stopped;
            return new PlaybackTransition(
                CurrentTrack,
                trackChanged: true,
                shouldPlay: false,
                shouldPause: paused,
                shouldStop: !paused,
                clearSource: false);
        }

        private void SetCurrentTrack(TrackItem next)
        {
            if (CurrentTrack != null && !ReferenceEquals(CurrentTrack, next))
                CurrentTrack.IsPlaying = false;

            CurrentTrack = next;

            if (CurrentTrack != null)
                CurrentTrack.IsPlaying = true;
        }

        private void PushShuffleHistory(TrackItem track)
        {
            if (track == null) return;

            if (_shuffleHistory.Count > 0 && ReferenceEquals(_shuffleHistory[_shuffleHistory.Count - 1], track))
                return;

            if (_shuffleHistory.Count >= MaxShuffleHistory)
                _shuffleHistory.RemoveAt(0);

            _shuffleHistory.Add(track);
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
