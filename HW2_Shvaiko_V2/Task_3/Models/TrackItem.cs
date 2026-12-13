using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Task_3.Models
{
    /// <summary>
    /// Чистая доменная модель аудиодорожки без зависимостей от файловой системы и UI.
    /// </summary>
    public class TrackItem : INotifyPropertyChanged
    {
        private int _id;
        private bool _isPlaying;

        public event PropertyChangedEventHandler PropertyChanged;

        public int Id
        {
            get => _id;
            set
            {
                if (_id == value) return;
                _id = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayNumber));
            }
        }

        /// <summary>
        /// Порядковый номер трека для отображения в интерфейсе (с 1).
        /// </summary>
        public int DisplayNumber => _id + 1;

        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                if (_isPlaying == value) return;
                _isPlaying = value;
                OnPropertyChanged();
            }
        }

        public string Path { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string Title { get; set; }
        public string Duration { get; set; }
        public string BitRate { get; set; }
        public string Khz { get; set; }

        public TrackItem() { }

        public TrackItem(
            string path,
            string artist,
            string album,
            string title,
            string duration,
            string bitRate,
            string khz)
        {
            _isPlaying = false;
            Path = path;
            Artist = artist;
            Album = album;
            Title = title;
            Duration = duration;
            BitRate = bitRate;
            Khz = khz;
        }

        /// <summary>
        /// Возвращает копию трека для сериализации с нейтральным состоянием IsPlaying = false.
        /// </summary>
        public TrackItem CloneForPersistence() => new TrackItem
        {
            Id = Id,
            IsPlaying = false,
            Path = Path,
            Artist = Artist,
            Album = Album,
            Title = Title,
            Duration = Duration,
            BitRate = BitRate,
            Khz = Khz
        };

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
