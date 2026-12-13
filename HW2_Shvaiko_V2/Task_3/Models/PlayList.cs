using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Task_3.Models
{
    /// <summary>
    /// Упорядоченная коллекция треков в памяти без логики сериализации и файлового I/O.
    /// </summary>
    public class PlayList
    {
        private readonly ObservableCollection<TrackItem> _tracks;

        /// <summary>
        /// Read-only представление коллекции треков для защиты инвариантов индексации.
        /// </summary>
        public ReadOnlyObservableCollection<TrackItem> Tracks { get; }

        public PlayList()
        {
            _tracks = new ObservableCollection<TrackItem>();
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
            foreach (TrackItem track in tracks)
                AddTrack(track);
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
            _tracks.Clear();
            if (tracks == null) return;

            foreach (TrackItem item in tracks)
            {
                if (item == null) continue;
                item.IsPlaying = false;
                AddTrack(item);
            }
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

        private void Reindex()
        {
            for (int i = 0; i < _tracks.Count; i++)
                _tracks[i].Id = i;
        }
    }
}
