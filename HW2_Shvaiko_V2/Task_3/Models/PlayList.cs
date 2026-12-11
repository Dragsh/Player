using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Task_2.Models
{
    /// <summary>
    /// Упорядоченная коллекция треков в памяти без логики сериализации и файлового I/O.
    /// </summary>
    public class PlayList
    {
        public ObservableCollection<TrackItem> Tracks { get; }

        public PlayList()
        {
            Tracks = new ObservableCollection<TrackItem>();
        }

        /// <summary>
        /// Добавляет трек в конец плейлиста и назначает ему актуальный порядковый Id.
        /// </summary>
        public void AddTrack(TrackItem track)
        {
            if (track == null) return;
            track.Id = Tracks.Count;
            Tracks.Add(track);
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
            if (index < 0 || index >= Tracks.Count) return false;
            Tracks.RemoveAt(index);
            Reindex();
            return true;
        }

        /// <summary>
        /// Очищает список треков.
        /// </summary>
        public void Clear()
        {
            Tracks.Clear();
        }

        /// <summary>
        /// Полностью заменяет содержимое плейлиста переданными треками, сбрасывая IsPlaying и нормализуя Id.
        /// </summary>
        public void ReplaceAll(IEnumerable<TrackItem> tracks)
        {
            Tracks.Clear();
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
        public int IndexOf(TrackItem track) => track == null ? -1 : Tracks.IndexOf(track);

        /// <summary>
        /// Возвращает снимок треков с нейтральным IsPlaying = false для последующего сохранения.
        /// </summary>
        public IReadOnlyList<TrackItem> CreatePersistenceSnapshot() =>
            Tracks.Select(t => t.CloneForPersistence()).ToList();

        private void Reindex()
        {
            for (int i = 0; i < Tracks.Count; i++)
                Tracks[i].Id = i;
        }
    }
}
