using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace Task_2.Models
{
    public class PlayList
    {
        public ObservableCollection<TrackItem> Tracks { get; set; }

        public PlayList()
        {
            Tracks = new ObservableCollection<TrackItem>();
        }//PlayList()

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
        /// Возвращает индекс трека по ссылке в коллекции или -1, если он не найден.
        /// </summary>
        public int IndexOf(TrackItem track) => track == null ? -1 : Tracks.IndexOf(track);

        /// <summary>
        /// Сохраняет плейлист в XML с нейтральным состоянием IsPlaying = false, не изменяя живые объекты.
        /// </summary>
        public void SaveXml(string fileName)
        {
            var snapshot = new ObservableCollection<TrackItem>(
                Tracks.Select(t => t.CloneForPersistence()));

            string directory = Path.GetDirectoryName(fileName);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            XmlSerializer formatter = new XmlSerializer(typeof(ObservableCollection<TrackItem>));
            using (FileStream fs = new FileStream(fileName, FileMode.Create, FileAccess.Write))
                formatter.Serialize(fs, snapshot);
        } // SaveXml

        /// <summary>
        /// Загружает плейлист из XML, сбрасывая IsPlaying и нормализуя Id.
        /// </summary>
        public void LoadXml(string fileName)
        {
            Tracks.Clear();

            if (!File.Exists(fileName) || new FileInfo(fileName).Length == 0)
                return;

            XmlSerializer formatter = new XmlSerializer(typeof(ObservableCollection<TrackItem>));
            ObservableCollection<TrackItem> loaded;
            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read))
                loaded = (ObservableCollection<TrackItem>)formatter.Deserialize(fs);

            if (loaded == null) return;

            foreach (TrackItem item in loaded)
            {
                if (item == null) continue;
                item.IsPlaying = false;
                AddTrack(item);
            }
        } // LoadXml

        private void Reindex()
        {
            for (int i = 0; i < Tracks.Count; i++)
                Tracks[i].Id = i;
        }
    }//PlayList
}//Task_2.Models
