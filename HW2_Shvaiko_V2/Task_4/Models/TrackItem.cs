using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;

namespace Task_4.Models
{
    /// <summary>
    /// Чистая доменная модель аудиодорожки (локального файла или интернет-радиопотока) без зависимостей от UI.
    /// </summary>
    public class TrackItem : INotifyPropertyChanged
    {
        public const string LiveDurationLabel = "LIVE";

        private int _id;
        private bool _isPlaying;
        private int _queuePosition;
        private string _artist = string.Empty;
        private string _album = string.Empty;
        private string _title = string.Empty;
        private string _year = string.Empty;
        private string _genre = string.Empty;
        private string _stationName = string.Empty;
        private string _duration = "00:00";
        private string _bitRate = "000";
        private string _khz = "00,0";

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

        /// <summary>
        /// Позиция трека в очереди «Играть следующим» (0 — не в очереди, 1..N — порядок воспроизведения).
        /// </summary>
        [XmlIgnore]
        public int QueuePosition
        {
            get => _queuePosition;
            set
            {
                int normalized = value > 0 ? value : 0;
                if (_queuePosition == normalized) return;
                _queuePosition = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsQueued));
                OnPropertyChanged(nameof(QueueBadgeText));
            }
        }

        [XmlIgnore]
        public bool IsQueued => _queuePosition > 0;

        [XmlIgnore]
        public string QueueBadgeText => _queuePosition > 0 ? $"#{_queuePosition}" : string.Empty;

        [XmlIgnore]
        public bool IsStream => IsStreamUrl(Path);

        [XmlIgnore]
        public string DisplayDuration => IsStream ? LiveDurationLabel : Duration;

        [XmlIgnore]
        public string FileFormatTag
        {
            get
            {
                if (IsStream)
                    return "STREAM";

                if (string.IsNullOrWhiteSpace(Path))
                    return string.Empty;

                try
                {
                    string ext = System.IO.Path.GetExtension(Path);
                    return string.IsNullOrEmpty(ext) ? string.Empty : ext.TrimStart('.').ToUpperInvariant();
                }
                catch (ArgumentException)
                {
                    return string.Empty;
                }
            }
        }

        [XmlIgnore]
        public int NumericBitRate
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_bitRate))
                    return 0;

                return int.TryParse(_bitRate.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
                    ? value
                    : 0;
            }
        }

        public string Path { get; set; }

        public double? ReplayGainTrackGainDb { get; set; }

        public double? ReplayGainTrackPeak { get; set; }

        public double? ReplayGainAlbumGainDb { get; set; }

        public double? ReplayGainAlbumPeak { get; set; }

        [XmlIgnore]
        public bool HasReplayGainData =>
            ReplayGainTrackGainDb.HasValue ||
            ReplayGainTrackPeak.HasValue ||
            ReplayGainAlbumGainDb.HasValue ||
            ReplayGainAlbumPeak.HasValue;

        public ReplayGainInfo GetReplayGainInfo() =>
            HasReplayGainData
                ? new ReplayGainInfo(ReplayGainTrackGainDb, ReplayGainTrackPeak, ReplayGainAlbumGainDb, ReplayGainAlbumPeak)
                : ReplayGainInfo.Empty;

        public void ApplyReplayGainInfo(ReplayGainInfo info)
        {
            if (info == null)
            {
                ReplayGainTrackGainDb = null;
                ReplayGainTrackPeak = null;
                ReplayGainAlbumGainDb = null;
                ReplayGainAlbumPeak = null;
                return;
            }

            ReplayGainTrackGainDb = info.TrackGainDb;
            ReplayGainTrackPeak = info.TrackPeak;
            ReplayGainAlbumGainDb = info.AlbumGainDb;
            ReplayGainAlbumPeak = info.AlbumPeak;
        }

        public string StationName
        {
            get => _stationName;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_stationName, next, StringComparison.Ordinal)) return;
                _stationName = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public static bool IsStreamUrl(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            string trimmed = path.Trim();
            return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri uri) &&
                   (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
        }

        public string Artist
        {
            get => _artist;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_artist, next, StringComparison.Ordinal)) return;
                _artist = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayTitle));
                OnPropertyChanged(nameof(DisplayHeader));
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string Album
        {
            get => _album;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_album, next, StringComparison.Ordinal)) return;
                _album = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string Title
        {
            get => _title;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_title, next, StringComparison.Ordinal)) return;
                _title = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayTitle));
                OnPropertyChanged(nameof(DisplayHeader));
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string Year
        {
            get => _year;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_year, next, StringComparison.Ordinal)) return;
                _year = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string Genre
        {
            get => _genre;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_genre, next, StringComparison.Ordinal)) return;
                _genre = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string Duration
        {
            get => _duration;
            set
            {
                string next = string.IsNullOrWhiteSpace(value) ? "00:00" : value;
                if (string.Equals(_duration, next, StringComparison.Ordinal)) return;
                _duration = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayDuration));
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string BitRate
        {
            get => _bitRate;
            set
            {
                string next = string.IsNullOrWhiteSpace(value) ? "000" : value;
                if (string.Equals(_bitRate, next, StringComparison.Ordinal)) return;
                _bitRate = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(NumericBitRate));
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

        public string Khz
        {
            get => _khz;
            set
            {
                string next = string.IsNullOrWhiteSpace(value) ? "00,0" : value;
                if (string.Equals(_khz, next, StringComparison.Ordinal)) return;
                _khz = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolTipText));
            }
        }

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
            string genre = "",
            string stationName = "")
        {
            _isPlaying = false;
            Path = path ?? string.Empty;
            Artist = artist ?? string.Empty;
            Album = album ?? string.Empty;
            Title = title ?? string.Empty;
            Year = year ?? string.Empty;
            Genre = genre ?? string.Empty;
            StationName = stationName ?? string.Empty;
            _duration = string.IsNullOrWhiteSpace(duration)
                ? (IsStream ? LiveDurationLabel : "00:00")
                : duration;
            _bitRate = string.IsNullOrWhiteSpace(bitRate) ? "000" : bitRate;
            _khz = string.IsNullOrWhiteSpace(khz) ? "00,0" : khz;
        }

        /// <summary>
        /// Нормализует потенциально пустые поля (например, после десериализации неполного XML).
        /// </summary>
        public void NormalizeMetadata()
        {
            Path = (Path ?? string.Empty).Trim();
            Artist = Artist ?? string.Empty;
            Album = Album ?? string.Empty;
            StationName = (StationName ?? string.Empty).Trim();
            Title = string.IsNullOrWhiteSpace(Title)
                ? GetFileNameFallback(Path)
                : Title;
            Year = (Year ?? string.Empty).Trim();
            Genre = (Genre ?? string.Empty).Trim();
            if (IsStream)
            {
                Duration = LiveDurationLabel;
                if (string.IsNullOrWhiteSpace(StationName))
                    StationName = Title;
            }
            else
            {
                Duration = string.IsNullOrWhiteSpace(Duration) ? "00:00" : Duration;
            }

            BitRate = string.IsNullOrWhiteSpace(BitRate) ? "000" : BitRate;
            Khz = string.IsNullOrWhiteSpace(Khz) ? "00,0" : Khz;
        }

        /// <summary>
        /// Применяет сохранённые теги к треку в плейлисте с мгновенным обновлением привязок UI.
        /// </summary>
        public void ApplyEditedTags(TrackTagEditData editedTags)
        {
            if (editedTags == null)
                return;

            TrackTagEditData normalized = editedTags.Normalize();
            string effectiveTitle = string.IsNullOrWhiteSpace(normalized.Title)
                ? GetFileNameFallback(Path)
                : normalized.Title;

            Title = effectiveTitle;
            Artist = normalized.Artist;
            Album = normalized.Album;
            Year = normalized.Year;
            Genre = normalized.Genre;
        }

        private static string GetFileNameFallback(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return string.Empty;

            if (IsStreamUrl(filePath) && Uri.TryCreate(filePath.Trim(), UriKind.Absolute, out Uri uri))
            {
                string host = uri.Host;
                string seg = uri.AbsolutePath?.Trim('/');
                if (!string.IsNullOrWhiteSpace(seg))
                    return $"{host}/{seg}";
                return !string.IsNullOrWhiteSpace(host) ? host : filePath.Trim();
            }

            try
            {
                return System.IO.Path.GetFileNameWithoutExtension(filePath) ?? string.Empty;
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Возвращает копию трека для сериализации с нейтральным состоянием IsPlaying = false и без QueuePosition.
        /// </summary>
        public TrackItem CloneForPersistence() => new TrackItem
        {
            Id = Id,
            IsPlaying = false,
            QueuePosition = 0,
            Path = Path ?? string.Empty,
            Artist = Artist ?? string.Empty,
            Album = Album ?? string.Empty,
            Title = Title ?? string.Empty,
            Year = Year ?? string.Empty,
            Genre = Genre ?? string.Empty,
            StationName = StationName ?? string.Empty,
            Duration = IsStream ? LiveDurationLabel : (Duration ?? "00:00"),
            BitRate = BitRate ?? "000",
            Khz = Khz ?? "00,0",
            ReplayGainTrackGainDb = ReplayGainTrackGainDb,
            ReplayGainTrackPeak = ReplayGainTrackPeak,
            ReplayGainAlbumGainDb = ReplayGainAlbumGainDb,
            ReplayGainAlbumPeak = ReplayGainAlbumPeak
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
