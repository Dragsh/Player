using System;
using System.Collections.Generic;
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
                OnPropertyChanged(nameof(DisplayHeader));
            }
        }

        /// <summary>
        /// Порядковый номер трека для отображения в интерфейсе (с 1).
        /// </summary>
        public int DisplayNumber => _id + 1;

        /// <summary>
        /// Форматированное название без лишнего дефиса при пустом исполнителе.
        /// </summary>
        public string DisplayTitle
        {
            get
            {
                string artist = (Artist ?? string.Empty).Trim();
                string title = (Title ?? string.Empty).Trim();

                if (string.IsNullOrEmpty(artist))
                    return title;

                if (string.IsNullOrEmpty(title))
                    return artist;

                return $"{artist} - {title}";
            }
        }

        /// <summary>
        /// Полная строка трека для отображения в списке с порядковым номером.
        /// </summary>
        public string DisplayHeader => $"{DisplayNumber}. {DisplayTitle}";

        /// <summary>
        /// Подробная подсказка для длинных названий в плейлисте.
        /// </summary>
        public string ToolTipText
        {
            get
            {
                var lines = new List<string>();
                if (!string.IsNullOrWhiteSpace(DisplayTitle))
                    lines.Add(DisplayTitle);

                if (!string.IsNullOrWhiteSpace(Album))
                    lines.Add($"Альбом: {Album}");

                if (!string.IsNullOrWhiteSpace(Year))
                    lines.Add($"Год: {Year}");

                if (!string.IsNullOrWhiteSpace(Genre))
                    lines.Add($"Жанр: {Genre}");

                string meta = BuildTechnicalSummary();
                if (!string.IsNullOrEmpty(meta))
                    lines.Add(meta);

                if (!string.IsNullOrWhiteSpace(Path))
                    lines.Add(Path);

                return string.Join(Environment.NewLine, lines);
            }
        }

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
        public string Year { get; set; }
        public string Genre { get; set; }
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
            string khz,
            string year = "",
            string genre = "")
        {
            _isPlaying = false;
            Path = path ?? string.Empty;
            Artist = artist ?? string.Empty;
            Album = album ?? string.Empty;
            Title = title ?? string.Empty;
            Year = year ?? string.Empty;
            Genre = genre ?? string.Empty;
            Duration = string.IsNullOrWhiteSpace(duration) ? "00:00" : duration;
            BitRate = string.IsNullOrWhiteSpace(bitRate) ? "000" : bitRate;
            Khz = string.IsNullOrWhiteSpace(khz) ? "00,0" : khz;
        }

        /// <summary>
        /// Нормализует потенциально пустые поля (например, после десериализации неполного XML).
        /// </summary>
        public void NormalizeMetadata()
        {
            Path = Path ?? string.Empty;
            Artist = Artist ?? string.Empty;
            Album = Album ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(Title)
                ? System.IO.Path.GetFileNameWithoutExtension(Path) ?? string.Empty
                : Title;
            Year = (Year ?? string.Empty).Trim();
            Genre = (Genre ?? string.Empty).Trim();
            Duration = string.IsNullOrWhiteSpace(Duration) ? "00:00" : Duration;
            BitRate = string.IsNullOrWhiteSpace(BitRate) ? "000" : BitRate;
            Khz = string.IsNullOrWhiteSpace(Khz) ? "00,0" : Khz;
        }

        /// <summary>
        /// Возвращает копию трека для сериализации с нейтральным состоянием IsPlaying = false.
        /// </summary>
        public TrackItem CloneForPersistence() => new TrackItem
        {
            Id = Id,
            IsPlaying = false,
            Path = Path ?? string.Empty,
            Artist = Artist ?? string.Empty,
            Album = Album ?? string.Empty,
            Title = Title ?? string.Empty,
            Year = Year ?? string.Empty,
            Genre = Genre ?? string.Empty,
            Duration = Duration ?? "00:00",
            BitRate = BitRate ?? "000",
            Khz = Khz ?? "00,0"
        };

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private string BuildTechnicalSummary()
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Duration))
                parts.Add(Duration);
            if (!string.IsNullOrWhiteSpace(BitRate))
                parts.Add($"{BitRate} kbps");
            if (!string.IsNullOrWhiteSpace(Khz))
                parts.Add($"{Khz} kHz");

            return string.Join(" | ", parts);
        }
    }
}
