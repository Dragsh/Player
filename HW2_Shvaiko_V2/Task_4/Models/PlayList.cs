using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace Task_4.Models
{
    /// <summary>
    /// Критерий сортировки треков в плейлисте.
    /// </summary>
    public enum PlaylistSortField
    {
        Title,
        Artist,
        Album,
        Duration,
        Path,
        FormatBitrate
    }

    /// <summary>
    /// Упорядоченная коллекция треков в памяти без логики сериализации и файлового I/O.
    /// </summary>
    public class PlayList
    {
        private readonly BatchObservableCollection<TrackItem> _tracks;

        /// <summary>
        /// Read-only представление коллекции треков для защиты инвариантов индексации.
        /// </summary>
        public ReadOnlyObservableCollection<TrackItem> Tracks { get; }

        public PlayList()
        {
            _tracks = new BatchObservableCollection<TrackItem>();
            Tracks = new ReadOnlyObservableCollection<TrackItem>(_tracks);
        }

        /// <summary>
        /// Добавляет трек в конец плейлиста и назначает ему актуальный порядковый Id.
        /// </summary>
        public void AddTrack(TrackItem track)
        {
            if (track == null) return;
            track.Id = _tracks.Count;
            _tracks.Add(track);
        }

        /// <summary>
        /// Добавляет последовательность треков в конец плейлиста.
        /// </summary>
        public void AddTracks(IEnumerable<TrackItem> tracks)
        {
            if (tracks == null) return;

            var batch = new List<TrackItem>();
            int nextId = _tracks.Count;
            foreach (TrackItem track in tracks)
            {
                if (track == null) continue;
                track.Id = nextId++;
                batch.Add(track);
            }

            if (batch.Count == 1)
                _tracks.Add(batch[0]);
            else if (batch.Count > 1)
                _tracks.AddRange(batch);
        }

        /// <summary>
        /// Удаляет трек по индексу и пересчитывает Id оставшихся элементов.
        /// </summary>
        public bool RemoveAt(int index)
        {
            if (index < 0 || index >= _tracks.Count) return false;
            _tracks.RemoveAt(index);
            Reindex();
            return true;
        }

        /// <summary>
        /// Пакетно удаляет все указанные треки (сравнение по ссылке) и один раз пересчитывает Id оставшихся элементов.
        /// Возвращает количество фактически удалённых элементов.
        /// </summary>
        public int RemoveTracks(IEnumerable<TrackItem> tracks)
        {
            if (tracks == null) return 0;

            var targets = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            foreach (TrackItem track in tracks)
            {
                if (track != null)
                    targets.Add(track);
            }

            if (targets.Count == 0)
                return 0;

            int removedCount = _tracks.RemoveAll(t => targets.Contains(t));

            if (removedCount > 0)
                Reindex();

            return removedCount;
        }

        /// <summary>
        /// Проверяет, можно ли сдвинуть хотя бы один из выбранных треков на позицию вверх.
        /// </summary>
        public bool CanMoveTracksUp(IEnumerable<TrackItem> tracks)
        {
            HashSet<TrackItem> selected = BuildSelectedSet(tracks);
            if (selected.Count == 0 || _tracks.Count < 2)
                return false;

            for (int i = 1; i < _tracks.Count; i++)
            {
                if (selected.Contains(_tracks[i]) && !selected.Contains(_tracks[i - 1]))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Проверяет, можно ли сдвинуть хотя бы один из выбранных треков на позицию вниз.
        /// </summary>
        public bool CanMoveTracksDown(IEnumerable<TrackItem> tracks)
        {
            HashSet<TrackItem> selected = BuildSelectedSet(tracks);
            if (selected.Count == 0 || _tracks.Count < 2)
                return false;

            for (int i = _tracks.Count - 2; i >= 0; i--)
            {
                if (selected.Contains(_tracks[i]) && !selected.Contains(_tracks[i + 1]))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Сдвигает выбранные треки на одну позицию вверх, сохраняя их относительный порядок, и переиндексирует Id.
        /// </summary>
        public bool MoveTracksUp(IEnumerable<TrackItem> tracks)
        {
            HashSet<TrackItem> selected = BuildSelectedSet(tracks);
            if (selected.Count == 0 || _tracks.Count < 2)
                return false;

            bool moved = false;
            for (int i = 1; i < _tracks.Count; i++)
            {
                if (selected.Contains(_tracks[i]) && !selected.Contains(_tracks[i - 1]))
                {
                    _tracks.Move(i, i - 1);
                    moved = true;
                }
            }

            if (moved)
                Reindex();

            return moved;
        }

        /// <summary>
        /// Сдвигает выбранные треки на одну позицию вниз, сохраняя их относительный порядок, и переиндексирует Id.
        /// </summary>
        public bool MoveTracksDown(IEnumerable<TrackItem> tracks)
        {
            HashSet<TrackItem> selected = BuildSelectedSet(tracks);
            if (selected.Count == 0 || _tracks.Count < 2)
                return false;

            bool moved = false;
            for (int i = _tracks.Count - 2; i >= 0; i--)
            {
                if (selected.Contains(_tracks[i]) && !selected.Contains(_tracks[i + 1]))
                {
                    _tracks.Move(i, i + 1);
                    moved = true;
                }
            }

            if (moved)
                Reindex();

            return moved;
        }

        /// <summary>
        /// Перемещает выбранные треки к целевой позиции списка (например, при Drag&amp;Drop), сохраняя их относительный порядок.
        /// </summary>
        public bool MoveTracksToIndex(IEnumerable<TrackItem> tracks, int targetIndex)
        {
            HashSet<TrackItem> selected = BuildSelectedSet(tracks);
            if (selected.Count == 0 || _tracks.Count < 2)
                return false;

            var movedItems = new List<TrackItem>();
            var remainingItems = new List<TrackItem>();
            int firstMovedIndex = -1;
            int lastMovedIndex = -1;
            int beforeTargetCount = 0;

            for (int i = 0; i < _tracks.Count; i++)
            {
                TrackItem item = _tracks[i];
                if (selected.Contains(item))
                {
                    movedItems.Add(item);
                    if (firstMovedIndex < 0)
                        firstMovedIndex = i;
                    lastMovedIndex = i;
                    if (i < targetIndex)
                        beforeTargetCount++;
                }
                else
                {
                    remainingItems.Add(item);
                }
            }

            if (movedItems.Count == 0 || remainingItems.Count == 0)
                return false;

            int insertIndex;
            if (targetIndex <= 0)
            {
                insertIndex = 0;
            }
            else if (targetIndex >= _tracks.Count)
            {
                insertIndex = remainingItems.Count;
            }
            else
            {
                TrackItem targetItem = _tracks[targetIndex];
                int remainingTargetIndex = remainingItems.IndexOf(targetItem);
                if (remainingTargetIndex < 0)
                {
                    insertIndex = targetIndex - beforeTargetCount;
                    if (insertIndex < 0) insertIndex = 0;
                    if (insertIndex > remainingItems.Count) insertIndex = remainingItems.Count;
                }
                else if (lastMovedIndex < targetIndex)
                {
                    insertIndex = remainingTargetIndex + 1;
                }
                else
                {
                    insertIndex = remainingTargetIndex;
                }
            }

            var reordered = new List<TrackItem>(_tracks.Count);
            reordered.AddRange(remainingItems.GetRange(0, insertIndex));
            reordered.AddRange(movedItems);
            reordered.AddRange(remainingItems.GetRange(insertIndex, remainingItems.Count - insertIndex));

            bool changed = false;
            for (int i = 0; i < _tracks.Count; i++)
            {
                if (!ReferenceEquals(_tracks[i], reordered[i]))
                {
                    changed = true;
                    break;
                }
            }

            if (!changed)
                return false;

            if (movedItems.Count == 1)
            {
                int oldIndex = _tracks.IndexOf(movedItems[0]);
                int newIndex = reordered.IndexOf(movedItems[0]);
                if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
                    _tracks.Move(oldIndex, newIndex);
            }
            else
            {
                _tracks.ReplaceAll(reordered);
            }

            Reindex();
            return true;
        }

        /// <summary>
        /// Перемещает выбранные треки в точный слот вставки (0..Tracks.Count, т.е. перед элементом insertionSlot),
        /// сохраняя их относительный порядок и переиндексируя Id.
        /// </summary>
        public bool MoveTracksToInsertionSlot(IEnumerable<TrackItem> tracks, int insertionSlot)
        {
            HashSet<TrackItem> selected = BuildSelectedSet(tracks);
            if (selected.Count == 0 || _tracks.Count < 2)
                return false;

            int clampedSlot = Math.Max(0, Math.Min(insertionSlot, _tracks.Count));
            var movedItems = new List<TrackItem>();
            var remainingItems = new List<TrackItem>();
            int removedBeforeSlot = 0;

            for (int i = 0; i < _tracks.Count; i++)
            {
                TrackItem item = _tracks[i];
                if (selected.Contains(item))
                {
                    movedItems.Add(item);
                    if (i < clampedSlot)
                        removedBeforeSlot++;
                }
                else
                {
                    remainingItems.Add(item);
                }
            }

            if (movedItems.Count == 0 || remainingItems.Count == 0)
                return false;

            int insertIndex = Math.Max(0, Math.Min(clampedSlot - removedBeforeSlot, remainingItems.Count));
            var reordered = new List<TrackItem>(_tracks.Count);
            reordered.AddRange(remainingItems.GetRange(0, insertIndex));
            reordered.AddRange(movedItems);
            reordered.AddRange(remainingItems.GetRange(insertIndex, remainingItems.Count - insertIndex));

            if (IsSameOrder(_tracks, reordered))
                return false;

            if (movedItems.Count == 1)
            {
                int oldIndex = _tracks.IndexOf(movedItems[0]);
                int newIndex = reordered.IndexOf(movedItems[0]);
                if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
                    _tracks.Move(oldIndex, newIndex);
            }
            else
            {
                _tracks.ReplaceAll(reordered);
            }

            Reindex();
            return true;
        }

        /// <summary>
        /// Выполняет стабильную сортировку плейлиста по указанному критерию и переиндексирует Id.
        /// Возвращает true, если порядок элементов изменился.
        /// </summary>
        public bool Sort(PlaylistSortField field, bool descending = false)
        {
            if (_tracks.Count < 2)
                return false;

            List<TrackItem> sorted = BuildSortedSequence(_tracks, field, descending);
            if (IsSameOrder(_tracks, sorted))
                return false;

            ReplaceOrderPreservingItems(sorted);
            return true;
        }

        /// <summary>
        /// Инвертирует порядок треков в плейлисте и переиндексирует Id.
        /// Возвращает true, если порядок элементов изменился.
        /// </summary>
        public bool Reverse()
        {
            if (_tracks.Count < 2)
                return false;

            var reversed = new List<TrackItem>(_tracks.Count);
            for (int i = _tracks.Count - 1; i >= 0; i--)
                reversed.Add(_tracks[i]);

            ReplaceOrderPreservingItems(reversed);
            return true;
        }

        /// <summary>
        /// Находит дубликаты треков по каноническому пути файла (без учёта регистра),
        /// возвращая отображение каждого дубликата на сохраняемое первое вхождение.
        /// </summary>
        public IReadOnlyDictionary<TrackItem, TrackItem> FindDuplicateMappings()
        {
            var result = new Dictionary<TrackItem, TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            if (_tracks.Count < 2)
                return result;

            var firstByCanonicalPath = new Dictionary<string, TrackItem>(StringComparer.OrdinalIgnoreCase);
            foreach (TrackItem track in _tracks)
            {
                string key = GetCanonicalPathKey(track?.Path);
                if (key == null)
                    continue;

                if (firstByCanonicalPath.TryGetValue(key, out TrackItem keeper))
                    result[track] = keeper;
                else
                    firstByCanonicalPath[key] = track;
            }

            return result;
        }

        /// <summary>
        /// Удаляет дубликаты треков по каноническому пути (сохраняя первое вхождение) и переиндексирует Id.
        /// Возвращает количество удалённых дубликатов.
        /// </summary>
        public int RemoveDuplicates()
        {
            IReadOnlyDictionary<TrackItem, TrackItem> duplicates = FindDuplicateMappings();
            if (duplicates.Count == 0)
                return 0;

            return RemoveTracks(duplicates.Keys);
        }

        /// <summary>
        /// Очищает список треков.
        /// </summary>
        public void Clear()
        {
            _tracks.Clear();
        }

        /// <summary>
        /// Полностью заменяет содержимое плейлиста переданными треками, сбрасывая IsPlaying и нормализуя Id.
        /// </summary>
        public void ReplaceAll(IEnumerable<TrackItem> tracks)
        {
            if (tracks == null)
            {
                _tracks.Clear();
                return;
            }

            var batch = new List<TrackItem>();
            int nextId = 0;
            foreach (TrackItem item in tracks)
            {
                if (item == null) continue;
                item.IsPlaying = false;
                item.Id = nextId++;
                batch.Add(item);
            }

            _tracks.ReplaceAll(batch);
        }

        /// <summary>
        /// Возвращает индекс трека по ссылке в коллекции или -1, если он не найден.
        /// </summary>
        public int IndexOf(TrackItem track) => track == null ? -1 : _tracks.IndexOf(track);

        /// <summary>
        /// Возвращает снимок треков с нейтральным IsPlaying = false для последующего сохранения.
        /// </summary>
        public IReadOnlyList<TrackItem> CreatePersistenceSnapshot() =>
            _tracks.Select(t => t.CloneForPersistence()).ToList();

        private static List<TrackItem> BuildSortedSequence(
            IReadOnlyList<TrackItem> source,
            PlaylistSortField field,
            bool descending)
        {
            StringComparer textComparer = StringComparer.CurrentCultureIgnoreCase;
            StringComparer pathComparer = StringComparer.OrdinalIgnoreCase;

            IOrderedEnumerable<TrackItem> ordered;
            switch (field)
            {
                case PlaylistSortField.Artist:
                    ordered = descending
                        ? source.OrderByDescending(t => NormalizeSortText(t.Artist), textComparer)
                            .ThenByDescending(t => NormalizeSortText(t.Album), textComparer)
                            .ThenByDescending(t => NormalizeSortTitle(t), textComparer)
                        : source.OrderBy(t => NormalizeSortText(t.Artist), textComparer)
                            .ThenBy(t => NormalizeSortText(t.Album), textComparer)
                            .ThenBy(t => NormalizeSortTitle(t), textComparer);
                    break;

                case PlaylistSortField.Album:
                    ordered = descending
                        ? source.OrderByDescending(t => NormalizeSortText(t.Album), textComparer)
                            .ThenByDescending(t => NormalizeSortText(t.Artist), textComparer)
                            .ThenByDescending(t => NormalizeSortTitle(t), textComparer)
                        : source.OrderBy(t => NormalizeSortText(t.Album), textComparer)
                            .ThenBy(t => NormalizeSortText(t.Artist), textComparer)
                            .ThenBy(t => NormalizeSortTitle(t), textComparer);
                    break;

                case PlaylistSortField.Duration:
                    ordered = descending
                        ? source.OrderByDescending(ParseDurationForSort)
                            .ThenByDescending(t => NormalizeSortText(t.DisplayTitle), textComparer)
                        : source.OrderBy(ParseDurationForSort)
                            .ThenBy(t => NormalizeSortText(t.DisplayTitle), textComparer);
                    break;

                case PlaylistSortField.Path:
                    ordered = descending
                        ? source.OrderByDescending(t => NormalizeSortText(t.Path), pathComparer)
                            .ThenByDescending(t => NormalizeSortText(t.DisplayTitle), textComparer)
                        : source.OrderBy(t => NormalizeSortText(t.Path), pathComparer)
                            .ThenBy(t => NormalizeSortText(t.DisplayTitle), textComparer);
                    break;

                case PlaylistSortField.FormatBitrate:
                    ordered = descending
                        ? source.OrderByDescending(t => t.FileFormatTag, pathComparer)
                            .ThenBy(t => t.NumericBitRate)
                            .ThenByDescending(t => NormalizeSortText(t.DisplayTitle), textComparer)
                        : source.OrderBy(t => t.FileFormatTag, pathComparer)
                            .ThenByDescending(t => t.NumericBitRate)
                            .ThenBy(t => NormalizeSortText(t.DisplayTitle), textComparer);
                    break;

                case PlaylistSortField.Title:
                default:
                    ordered = descending
                        ? source.OrderByDescending(t => NormalizeSortTitle(t), textComparer)
                            .ThenByDescending(t => NormalizeSortText(t.Artist), textComparer)
                            .ThenByDescending(t => NormalizeSortText(t.Path), pathComparer)
                        : source.OrderBy(t => NormalizeSortTitle(t), textComparer)
                            .ThenBy(t => NormalizeSortText(t.Artist), textComparer)
                            .ThenBy(t => NormalizeSortText(t.Path), pathComparer);
                    break;
            }

            return ordered.ToList();
        }

        private static string NormalizeSortText(string value) => (value ?? string.Empty).Trim();

        private static string NormalizeSortTitle(TrackItem track)
        {
            if (track == null)
                return string.Empty;

            string title = (track.Title ?? string.Empty).Trim();
            return title.Length > 0 ? title : NormalizeSortText(track.DisplayTitle);
        }

        private static TimeSpan ParseDurationForSort(TrackItem track) =>
            track != null && DurationFormatter.TryParse(track.Duration, out TimeSpan parsed)
                ? parsed
                : TimeSpan.Zero;

        private static string GetCanonicalPathKey(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            string trimmed = path.Trim();
            if (TrackItem.IsStreamUrl(trimmed))
                return trimmed.TrimEnd('/');

            try
            {
                return Path.GetFullPath(trimmed).TrimEnd('\\', '/');
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return trimmed.TrimEnd('\\', '/');
            }
        }

        private static bool IsSameOrder(IReadOnlyList<TrackItem> left, IReadOnlyList<TrackItem> right)
        {
            if (left.Count != right.Count)
                return false;

            for (int i = 0; i < left.Count; i++)
            {
                if (!ReferenceEquals(left[i], right[i]))
                    return false;
            }

            return true;
        }

        private void ReplaceOrderPreservingItems(IReadOnlyList<TrackItem> reordered)
        {
            _tracks.ReplaceAll(reordered);
            Reindex();
        }

        private static HashSet<TrackItem> BuildSelectedSet(IEnumerable<TrackItem> tracks)
        {
            var set = new HashSet<TrackItem>(ReferenceEqualityComparer<TrackItem>.Instance);
            if (tracks == null)
                return set;

            foreach (TrackItem track in tracks)
            {
                if (track != null)
                    set.Add(track);
            }

            return set;
        }

        private void Reindex()
        {
            for (int i = 0; i < _tracks.Count; i++)
                _tracks[i].Id = i;
        }
    }

    internal sealed class BatchObservableCollection<T> : ObservableCollection<T>
    {
        public void AddRange(IEnumerable<T> items)
        {
            if (items == null) return;

            CheckReentrancy();
            bool changed = false;
            foreach (T item in items)
            {
                Items.Add(item);
                changed = true;
            }

            if (changed)
                RaiseReset();
        }

        public int RemoveAll(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException(nameof(match));

            CheckReentrancy();
            int removed = 0;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (match(Items[i]))
                {
                    Items.RemoveAt(i);
                    removed++;
                }
            }

            if (removed > 0)
                RaiseReset();

            return removed;
        }

        public void ReplaceAll(IEnumerable<T> items)
        {
            CheckReentrancy();
            Items.Clear();
            if (items != null)
            {
                foreach (T item in items)
                    Items.Add(item);
            }

            RaiseReset();
        }

        private void RaiseReset()
        {
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    internal sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T>
        where T : class
    {
        public static readonly ReferenceEqualityComparer<T> Instance = new ReferenceEqualityComparer<T>();

        private ReferenceEqualityComparer() { }

        public bool Equals(T x, T y) => ReferenceEquals(x, y);

        public int GetHashCode(T obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
