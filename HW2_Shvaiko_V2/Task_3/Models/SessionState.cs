using System;
using System.Xml.Serialization;

namespace Task_3.Models
{
    /// <summary>
    /// Сериализуемая модель сохранённой сессии воспроизведения (активный трек, позиция, громкость, баланс и режимы).
    /// </summary>
    [Serializable]
    [XmlRoot("SessionState")]
    public sealed class SessionState
    {
        public const double DefaultVolume = 50.0;
        public const double DefaultBalance = 0.0;
        public const int NoTrackIndex = -1;

        public string TrackPath { get; set; } = string.Empty;

        public int TrackIndex { get; set; } = NoTrackIndex;

        public double PositionSeconds { get; set; }

        public bool RestorePaused { get; set; }

        public double Volume { get; set; } = DefaultVolume;

        public double Balance { get; set; } = DefaultBalance;

        public bool IsShuffle { get; set; }

        public bool IsRepeat { get; set; }

        public WindowBounds WindowBounds { get; set; }

        public static SessionState CreateDefault()
        {
            return new SessionState
            {
                TrackPath = string.Empty,
                TrackIndex = NoTrackIndex,
                PositionSeconds = 0.0,
                RestorePaused = false,
                Volume = DefaultVolume,
                Balance = DefaultBalance,
                IsShuffle = false,
                IsRepeat = false,
                WindowBounds = null
            };
        }

        /// <summary>
        /// Приводит поля сессии к допустимым границам и согласует инварианты трека, состояния и позиции.
        /// </summary>
        public SessionState Normalize()
        {
            string normalizedPath = (TrackPath ?? string.Empty).Trim();
            bool hasTrack = !string.IsNullOrEmpty(normalizedPath);
            int normalizedIndex = hasTrack && TrackIndex >= 0 ? TrackIndex : NoTrackIndex;
            bool normalizedRestorePaused = hasTrack && RestorePaused;
            double normalizedPosition = normalizedRestorePaused && IsValidPositiveFinite(PositionSeconds)
                ? PositionSeconds
                : 0.0;

            return new SessionState
            {
                TrackPath = normalizedPath,
                TrackIndex = normalizedIndex,
                PositionSeconds = normalizedPosition,
                RestorePaused = normalizedRestorePaused,
                Volume = NormalizeClamped(Volume, 0.0, 100.0, DefaultVolume),
                Balance = NormalizeClamped(Balance, -100.0, 100.0, DefaultBalance),
                IsShuffle = IsShuffle,
                IsRepeat = IsRepeat,
                WindowBounds = WindowBounds?.Normalize()
            };
        }

        private static bool IsValidPositiveFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;

        private static double NormalizeClamped(double value, double min, double max, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return fallback;

            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
