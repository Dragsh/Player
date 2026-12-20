using System;
using System.Collections.Generic;
using System.Linq;

namespace Task_4.Models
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
    /// Элемент глобальной FIFO-очереди «Играть следующим».
    /// </summary>
    public sealed class QueuedTrackEntry
    {
        public TrackItem Track { get; }
        public PlayList SourcePlayList { get; }

        public QueuedTrackEntry(TrackItem track, PlayList sourcePlayList)
        {
            Track = track ?? throw new ArgumentNullException(nameof(track));
            SourcePlayList = sourcePlayList;
        }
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
    /// Управляет активным треком, историей перемешивания, режимами повтора/перемешивания,
    /// глобальной FIFO-очередью «Играть следующим» и состоянием воспроизведения.
    /// </summary>
    public class PlaybackSession
    {
        public const int MaxShuffleHistory = 500;

        private readonly List<TrackItem> _shuffleHistory = new List<TrackItem>();
        private readonly List<QueuedTrackEntry> _upNextQueue = new List<QueuedTrackEntry>();
        private readonly Random _random;
        private readonly Func<int, int, int> _nextRandomInclusive;

        private PlayList _playList;
        private RepeatMode _repeatMode = RepeatMode.Off;
        private bool _isPlayingQueuedTrack;
        private TrackItem _resumeAnchorTrack;

        public PlayList PlayList => _playList;
        public TrackItem CurrentTrack { get; private set; }
        public PlaybackState State { get; private set; } = PlaybackState.Stopped;
        public bool IsPlaying => State == PlaybackState.Playing;
        public bool IsPaused => State == PlaybackState.Paused;
        public bool IsShuffle { get; set; }
        public bool IsPlayingQueuedTrack => _isPlayingQueuedTrack;
        public int QueueCount => _upNextQueue.Count;
        public IReadOnlyList<QueuedTrackEntry> UpNextQueue => _upNextQueue.AsReadOnly();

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
            _playList = playList ?? throw new ArgumentNullException(nameof(playList));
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

        /// <summary>
        /// Привязывает сессию к другому плейлисту (например, при запуске трека на новой вкладке или закрытии играющей вкладки).
        /// </summary>
        public PlaybackTransition SetPlayList(PlayList nextPlayList, bool stopAndClearCurrent = false)
        {
            if (nextPlayList == null)
                throw new ArgumentNullException(nameof(nextPlayList));

            bool changed = !ReferenceEquals(_playList, nextPlayList);
            _playList = nextPlayList;

            if (changed)
            {
                _shuffleHistory.Clear();
                _isPlayingQueuedTrack = false;
                _resumeAnchorTrack = null;
            }

            if (stopAndClearCurrent)
            {
                bool hadTrack = CurrentTrack != null || State != PlaybackState.Stopped;
                SetCurrentTrack(null);
                State = PlaybackState.Stopped;
                return hadTrack
                    ? new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true)
                    : PlaybackTransition.None;
            }

            return PlaybackTransition.None;
        }

        /// <summary>
        /// Добавляет треки в конец глобальной FIFO-очереди «Играть следующим» без дублей.
        /// Возвращает количество фактически добавленных треков.
        /// </summary>
        public int EnqueueNext(IEnumerable<TrackItem> tracks, PlayList sourcePlayList = null)
        {
            if (tracks == null)
                return 0;

            PlayList owner = sourcePlayList ?? _playList;
            int added = 0;

            foreach (TrackItem track in tracks)
            {
                if (track == null)
                    continue;

                if (owner != null && owner.IndexOf(track) < 0)
                    continue;

                if (IsQueued(track))
                    continue;

                _upNextQueue.Add(new QueuedTrackEntry(track, owner));
                added++;
            }

            if (added > 0)
                RenumberQueueBadges();

            return added;
        }

        /// <summary>
        /// Убирает указанные треки из очереди «Играть следующим» и пересчитывает порядковые бейджи.
        /// </summary>
        public int RemoveFromQueue(IEnumerable<TrackItem> tracks)
        {
            if (tracks == null || _upNextQueue.Count == 0)
                return 0;

            var targets = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            foreach (TrackItem track in tracks)
            {
                if (track != null)
                    targets.Add(track);
            }

            if (targets.Count == 0)
                return 0;

            int removed = 0;
            for (int i = _upNextQueue.Count - 1; i >= 0; i--)
            {
                TrackItem item = _upNextQueue[i].Track;
                if (targets.Contains(item))
                {
                    item.QueuePosition = 0;
                    _upNextQueue.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0)
                RenumberQueueBadges();

            return removed;
        }

        /// <summary>
        /// Удаляет из очереди все треки, принадлежащие закрытой или очищенной вкладке.
        /// </summary>
        public int RemoveQueueEntriesForPlayList(PlayList playList)
        {
            if (playList == null || _upNextQueue.Count == 0)
                return 0;

            int removed = 0;
            for (int i = _upNextQueue.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_upNextQueue[i].SourcePlayList, playList))
                {
                    _upNextQueue[i].Track.QueuePosition = 0;
                    _upNextQueue.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0)
                RenumberQueueBadges();

            return removed;
        }

        /// <summary>
        /// Полностью очищает очередь «Играть следующим» и сбрасывает бейджи.
        /// </summary>
        public int ClearQueue()
        {
            int count = _upNextQueue.Count;
            if (count == 0)
                return 0;

            foreach (QueuedTrackEntry entry in _upNextQueue)
                entry.Track.QueuePosition = 0;

            _upNextQueue.Clear();
            return count;
        }

        public bool IsQueued(TrackItem track)
        {
            if (track == null || _upNextQueue.Count == 0)
                return false;

            for (int i = 0; i < _upNextQueue.Count; i++)
            {
                if (ReferenceEquals(_upNextQueue[i].Track, track))
                    return true;
            }

            return false;
        }

        public PlaybackTransition Play()
        {
            if (CurrentTrack != null)
            {
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            QueuedTrackEntry queued = DequeueFirstValidEntry();
            if (queued != null)
            {
                _isPlayingQueuedTrack = true;
                _resumeAnchorTrack = null;
                SetCurrentTrack(queued.Track);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (PlayList.Tracks.Count == 0)
            {
                State = PlaybackState.Stopped;
                return PlaybackTransition.None;
            }

            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;
            SetCurrentTrack(PlayList.Tracks[0]);
            State = PlaybackState.Playing;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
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

            if (IsShuffle && CurrentTrack != null && !ReferenceEquals(CurrentTrack, track) && !_isPlayingQueuedTrack)
                PushShuffleHistory(CurrentTrack);

            RemoveFromQueue(new[] { track });
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;

            SetCurrentTrack(track);
            State = PlaybackState.Playing;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
        }

        public PlaybackTransition Next()
        {
            bool preservePlaying = IsPlaying;

            QueuedTrackEntry queued = DequeueFirstValidEntry();
            if (queued != null)
            {
                CaptureResumeAnchorBeforeQueuedPlayback();
                _isPlayingQueuedTrack = true;
                SetCurrentTrack(queued.Track);
                State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            if (PlayList.Tracks.Count == 0)
            {
                if (_isPlayingQueuedTrack)
                {
                    _isPlayingQueuedTrack = false;
                    _resumeAnchorTrack = null;
                    SetCurrentTrack(null);
                    State = PlaybackState.Stopped;
                    return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
                }

                return PlaybackTransition.None;
            }

            TrackItem anchor = GetEffectiveAnchorTrack();
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;

            if (anchor == null)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            TrackItem nextTrack;
            if (IsShuffle)
            {
                if (PlayList.Tracks.Count > 1)
                    PushShuffleHistory(anchor);

                nextTrack = PickRandomTrackExcluding(anchor);
            }
            else
            {
                int anchorIndex = PlayList.IndexOf(anchor);
                int nextIndex = anchorIndex < 0 ? 0 : (anchorIndex + 1) % PlayList.Tracks.Count;
                nextTrack = PlayList.Tracks[nextIndex];
            }

            SetCurrentTrack(nextTrack);
            State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
        }

        public PlaybackTransition Previous()
        {
            bool preservePlaying = IsPlaying;

            if (_isPlayingQueuedTrack && _resumeAnchorTrack != null && PlayList.IndexOf(_resumeAnchorTrack) >= 0)
            {
                TrackItem returnTrack = _resumeAnchorTrack;
                _isPlayingQueuedTrack = false;
                _resumeAnchorTrack = null;
                SetCurrentTrack(returnTrack);
                State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            if (PlayList.Tracks.Count == 0)
                return PlaybackTransition.None;

            TrackItem anchor = GetEffectiveAnchorTrack();
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;

            if (anchor == null)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
                State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
            }

            TrackItem prevTrack;
            if (IsShuffle)
            {
                prevTrack = PopValidFromHistory() ?? PickRandomTrackExcluding(anchor);
            }
            else
            {
                int anchorIndex = PlayList.IndexOf(anchor);
                int prevIndex = anchorIndex < 0
                    ? 0
                    : (anchorIndex - 1 + PlayList.Tracks.Count) % PlayList.Tracks.Count;
                prevTrack = PlayList.Tracks[prevIndex];
            }

            SetCurrentTrack(prevTrack);
            State = preservePlaying ? PlaybackState.Playing : PlaybackState.Stopped;
            return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: preservePlaying, shouldPause: false, shouldStop: !preservePlaying, clearSource: false);
        }

        public PlaybackTransition HandleMediaEnded()
        {
            // Очередь «Играть следующим» имеет наивысший приоритет при автопереходе.
            QueuedTrackEntry queued = DequeueFirstValidEntry();
            if (queued != null)
            {
                CaptureResumeAnchorBeforeQueuedPlayback();
                _isPlayingQueuedTrack = true;
                SetCurrentTrack(queued.Track);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (PlayList.Tracks.Count == 0 || CurrentTrack == null)
            {
                _isPlayingQueuedTrack = false;
                _resumeAnchorTrack = null;
                State = PlaybackState.Stopped;
                return new PlaybackTransition(null, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
            }

            TrackItem anchor = GetEffectiveAnchorTrack();
            bool returningFromQueue = _isPlayingQueuedTrack;
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;

            if (RepeatMode == RepeatMode.One)
            {
                TrackItem repeatTarget = returningFromQueue
                    ? (anchor != null && PlayList.IndexOf(anchor) >= 0 ? anchor : PlayList.Tracks[0])
                    : CurrentTrack;

                SetCurrentTrack(repeatTarget);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (IsShuffle)
            {
                if (PlayList.Tracks.Count == 1)
                {
                    if (RepeatMode == RepeatMode.All)
                    {
                        SetCurrentTrack(PlayList.Tracks[0]);
                        State = PlaybackState.Playing;
                        return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
                    }

                    State = PlaybackState.Stopped;
                    return new PlaybackTransition(CurrentTrack, trackChanged: false, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: false);
                }

                if (anchor != null)
                    PushShuffleHistory(anchor);

                TrackItem nextRandom = PickRandomTrackExcluding(anchor);
                SetCurrentTrack(nextRandom);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            int anchorIndex = anchor != null ? PlayList.IndexOf(anchor) : -1;
            if (anchorIndex >= 0 && anchorIndex < PlayList.Tracks.Count - 1)
            {
                SetCurrentTrack(PlayList.Tracks[anchorIndex + 1]);
                State = PlaybackState.Playing;
                return new PlaybackTransition(CurrentTrack, trackChanged: true, shouldPlay: true, shouldPause: false, shouldStop: false, clearSource: false);
            }

            if (returningFromQueue && anchorIndex < 0 && PlayList.Tracks.Count > 0)
            {
                SetCurrentTrack(PlayList.Tracks[0]);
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
            if (HasValidQueuedTrack())
                return true;

            if (PlayList.Tracks.Count == 0 || CurrentTrack == null)
                return false;

            if (RepeatMode == RepeatMode.One)
                return true;

            if (IsShuffle)
                return PlayList.Tracks.Count > 1 || RepeatMode == RepeatMode.All;

            TrackItem anchor = GetEffectiveAnchorTrack();
            int anchorIndex = anchor != null ? PlayList.IndexOf(anchor) : -1;
            if (_isPlayingQueuedTrack && anchorIndex < 0)
                return PlayList.Tracks.Count > 0;

            return (anchorIndex >= 0 && anchorIndex < PlayList.Tracks.Count - 1) ||
                   RepeatMode == RepeatMode.All;
        }

        /// <summary>
        /// Возвращает упорядоченный список кандидатов для автоматического кроссфейда без изменения состояния сессии.
        /// </summary>
        public IReadOnlyList<TrackItem> GetAutoAdvanceCandidates()
        {
            var result = new List<TrackItem>();
            var seen = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);

            // Первыми идут валидные треки из очереди «Играть следующим».
            for (int i = 0; i < _upNextQueue.Count; i++)
            {
                QueuedTrackEntry entry = _upNextQueue[i];
                if (IsValidQueueEntry(entry) && seen.Add(entry.Track))
                    result.Add(entry.Track);
            }

            int count = PlayList.Tracks.Count;
            if (count == 0 || CurrentTrack == null)
                return result;

            TrackItem anchor = GetEffectiveAnchorTrack();

            if (RepeatMode == RepeatMode.One)
            {
                TrackItem repeatTarget = _isPlayingQueuedTrack
                    ? (anchor != null && PlayList.IndexOf(anchor) >= 0 ? anchor : PlayList.Tracks[0])
                    : CurrentTrack;
                if (repeatTarget != null && seen.Add(repeatTarget))
                    result.Add(repeatTarget);
                return result;
            }

            if (IsShuffle)
            {
                if (count == 1)
                {
                    if (RepeatMode == RepeatMode.All && seen.Add(PlayList.Tracks[0]))
                        result.Add(PlayList.Tracks[0]);
                    return result;
                }

                TrackItem primary = PickRandomTrackExcluding(anchor);
                if (primary != null && seen.Add(primary))
                    result.Add(primary);
                for (int i = 0; i < count; i++)
                {
                    TrackItem item = PlayList.Tracks[i];
                    if (!ReferenceEquals(item, anchor) && seen.Add(item))
                        result.Add(item);
                }

                return result;
            }

            int anchorIndex = anchor != null ? PlayList.IndexOf(anchor) : -1;
            if (anchorIndex < 0)
            {
                if (_isPlayingQueuedTrack)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (seen.Add(PlayList.Tracks[i]))
                            result.Add(PlayList.Tracks[i]);
                    }
                }

                return result;
            }

            for (int i = anchorIndex + 1; i < count; i++)
            {
                if (seen.Add(PlayList.Tracks[i]))
                    result.Add(PlayList.Tracks[i]);
            }

            if (RepeatMode == RepeatMode.All)
            {
                for (int i = 0; i <= anchorIndex; i++)
                {
                    if (seen.Add(PlayList.Tracks[i]))
                        result.Add(PlayList.Tracks[i]);
                }
            }

            return result;
        }

        /// <summary>
        /// Атомарно фиксирует автоматический переход (кроссфейд) на выбранный трек с обновлением очереди и истории перемешивания.
        /// </summary>
        public PlaybackTransition CommitAutoAdvance(TrackItem nextTrack)
        {
            if (nextTrack == null)
                return PlaybackTransition.None;

            bool fromQueue = IsQueued(nextTrack);
            if (!fromQueue && PlayList.IndexOf(nextTrack) < 0)
                return PlaybackTransition.None;

            if (fromQueue)
            {
                CaptureResumeAnchorBeforeQueuedPlayback();
                RemoveFromQueue(new[] { nextTrack });
                _isPlayingQueuedTrack = true;
            }
            else
            {
                TrackItem anchor = GetEffectiveAnchorTrack();
                if (IsShuffle && anchor != null && !ReferenceEquals(anchor, nextTrack))
                    PushShuffleHistory(anchor);

                _isPlayingQueuedTrack = false;
                _resumeAnchorTrack = null;
            }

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
        /// Пакетно удаляет переданные треки из играющего плейлиста, очищает их из истории перемешивания и очереди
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

            RemoveFromQueue(requested);
            if (_resumeAnchorTrack != null && requested.Contains(_resumeAnchorTrack))
                _resumeAnchorTrack = null;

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

            bool removingCurrentFromQueueOtherTab = _isPlayingQueuedTrack && CurrentTrack != null && requested.Contains(CurrentTrack) && currentOriginalIndex < 0;
            if (presentToRemove.Count == 0 && !removingCurrentFromQueueOtherTab)
                return PlaybackTransition.None;

            _shuffleHistory.RemoveAll(t => presentToRemove.Contains(t));

            bool removingCurrent = CurrentTrack != null && (presentToRemove.Contains(CurrentTrack) || removingCurrentFromQueueOtherTab);
            if (!removingCurrent)
            {
                PlayList.RemoveTracks(presentToRemove);
                return PlaybackTransition.None;
            }

            bool wasPlaying = IsPlaying;
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;
            SetCurrentTrack(null);
            if (presentToRemove.Count > 0)
                PlayList.RemoveTracks(presentToRemove);

            if (PlayList.Tracks.Count == 0)
            {
                State = PlaybackState.Stopped;
                return new PlaybackTransition(null, trackChanged: true, shouldPlay: false, shouldPause: false, shouldStop: true, clearSource: true);
            }

            int survivingIndex = currentOriginalIndex >= 0 ? currentOriginalIndex - removedBeforeCurrent : 0;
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
        /// Если активный трек или трек в очереди является дубликатом, бесшовно переносит ссылку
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

            if (_resumeAnchorTrack != null && duplicateToKeeper.TryGetValue(_resumeAnchorTrack, out TrackItem anchorKeeper))
                _resumeAnchorTrack = anchorKeeper;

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

            RemapQueueDuplicates(duplicateToKeeper);

            return PlayList.RemoveTracks(duplicateToKeeper.Keys);
        }

        public void RemapQueueDuplicates(IReadOnlyDictionary<TrackItem, TrackItem> duplicateToKeeper)
        {
            if (duplicateToKeeper == null || duplicateToKeeper.Count == 0 || _upNextQueue.Count == 0)
                return;

            bool changed = false;
            var seen = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            for (int i = 0; i < _upNextQueue.Count; i++)
            {
                QueuedTrackEntry entry = _upNextQueue[i];
                TrackItem target = entry.Track;
                if (duplicateToKeeper.TryGetValue(target, out TrackItem replacement))
                {
                    target.QueuePosition = 0;
                    target = replacement;
                    _upNextQueue[i] = new QueuedTrackEntry(target, entry.SourcePlayList);
                    changed = true;
                }

                if (!seen.Add(target))
                {
                    _upNextQueue.RemoveAt(i);
                    i--;
                    changed = true;
                }
            }

            if (changed)
                RenumberQueueBadges();
        }

        public PlaybackTransition Clear()
        {
            _shuffleHistory.Clear();
            RemoveQueueEntriesForPlayList(_playList);
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;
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
            RemoveQueueEntriesForPlayList(_playList);
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;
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
            _isPlayingQueuedTrack = false;
            _resumeAnchorTrack = null;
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

        private void CaptureResumeAnchorBeforeQueuedPlayback()
        {
            if (!_isPlayingQueuedTrack && CurrentTrack != null && PlayList.IndexOf(CurrentTrack) >= 0)
                _resumeAnchorTrack = CurrentTrack;
        }

        private TrackItem GetEffectiveAnchorTrack()
        {
            if (_isPlayingQueuedTrack)
                return _resumeAnchorTrack != null && PlayList.IndexOf(_resumeAnchorTrack) >= 0 ? _resumeAnchorTrack : null;

            return CurrentTrack != null && PlayList.IndexOf(CurrentTrack) >= 0 ? CurrentTrack : null;
        }

        private bool HasValidQueuedTrack()
        {
            for (int i = 0; i < _upNextQueue.Count; i++)
            {
                if (IsValidQueueEntry(_upNextQueue[i]))
                    return true;
            }

            return false;
        }

        private QueuedTrackEntry DequeueFirstValidEntry()
        {
            bool changed = false;
            while (_upNextQueue.Count > 0)
            {
                QueuedTrackEntry entry = _upNextQueue[0];
                _upNextQueue.RemoveAt(0);
                entry.Track.QueuePosition = 0;
                changed = true;

                if (IsValidQueueEntry(entry))
                {
                    RenumberQueueBadges();
                    return entry;
                }
            }

            if (changed)
                RenumberQueueBadges();

            return null;
        }

        private bool IsValidQueueEntry(QueuedTrackEntry entry)
        {
            if (entry == null || entry.Track == null)
                return false;

            return entry.SourcePlayList == null || entry.SourcePlayList.IndexOf(entry.Track) >= 0;
        }

        private void RenumberQueueBadges()
        {
            for (int i = 0; i < _upNextQueue.Count; i++)
                _upNextQueue[i].Track.QueuePosition = i + 1;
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

        private TrackItem PickRandomTrackExcluding(TrackItem excluded)
        {
            int count = PlayList.Tracks.Count;
            if (count <= 1)
                return PlayList.Tracks[0];

            int excludedIndex = excluded != null ? PlayList.IndexOf(excluded) : -1;
            if (excludedIndex < 0)
                return PlayList.Tracks[_nextRandomInclusive(0, count - 1)];

            int slot = _nextRandomInclusive(0, count - 2);
            if (slot >= excludedIndex)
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
