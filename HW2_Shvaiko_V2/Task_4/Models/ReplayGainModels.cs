using System;
using System.Globalization;

namespace Task_4.Models
{
    /// <summary>
    /// Режим нормализации громкости ReplayGain.
    /// </summary>
    public enum ReplayGainMode
    {
        Off = 0,
        Track = 1,
        Album = 2
    }

    /// <summary>
    /// Пределы и утилиты предусиления (Preamp) и преобразования dB ↔ линейного усиления.
    /// </summary>
    public static class ReplayGainDefaults
    {
        public const double MinPreampDb = -12.0;
        public const double MaxPreampDb = 12.0;
        public const double DefaultPreampDb = 0.0;
        public const double MinReplayGainDb = -24.0;
        public const double MaxReplayGainDb = 24.0;
        public const double OpusR128ToReplayGainOffsetDb = 5.0;

        public static double ClampPreampDb(double preampDb)
        {
            if (double.IsNaN(preampDb) || double.IsInfinity(preampDb))
                return DefaultPreampDb;

            if (preampDb < MinPreampDb) return MinPreampDb;
            if (preampDb > MaxPreampDb) return MaxPreampDb;
            return Math.Round(preampDb, 1);
        }

        public static double ClampGainDb(double gainDb)
        {
            if (double.IsNaN(gainDb) || double.IsInfinity(gainDb))
                return 0.0;

            if (gainDb < MinReplayGainDb) return MinReplayGainDb;
            if (gainDb > MaxReplayGainDb) return MaxReplayGainDb;
            return gainDb;
        }

        public static float DbToLinear(double db)
        {
            if (double.IsNaN(db) || double.IsInfinity(db))
                return 1.0f;

            return (float)Math.Pow(10.0, db / 20.0);
        }
    }

    /// <summary>
    /// Извлечённые теги ReplayGain (Track/Album Gain в dB и Peak в линейной шкале).
    /// </summary>
    public sealed class ReplayGainInfo
    {
        public static readonly ReplayGainInfo Empty = new ReplayGainInfo(null, null, null, null);

        public double? TrackGainDb { get; }
        public double? TrackPeak { get; }
        public double? AlbumGainDb { get; }
        public double? AlbumPeak { get; }

        public bool HasAnyData =>
            TrackGainDb.HasValue || TrackPeak.HasValue || AlbumGainDb.HasValue || AlbumPeak.HasValue;

        public ReplayGainInfo(
            double? trackGainDb,
            double? trackPeak = null,
            double? albumGainDb = null,
            double? albumPeak = null)
        {
            TrackGainDb = NormalizeOptionalGain(trackGainDb);
            TrackPeak = NormalizeOptionalPeak(trackPeak);
            AlbumGainDb = NormalizeOptionalGain(albumGainDb);
            AlbumPeak = NormalizeOptionalPeak(albumPeak);
        }

        /// <summary>
        /// Вычисляет линейный множитель усиления для заданного режима ReplayGain.
        /// В режиме Album при отсутствии album-тега выполняется безопасный откат на track-тег.
        /// При включённом предотвращении клиппинга коэффициент ограничивается сверху величиной 1 / peak.
        /// </summary>
        public float ComputeLinearGain(ReplayGainMode mode, bool preventClipping = true)
        {
            if (mode == ReplayGainMode.Off)
                return 1.0f;

            double? gainDb = null;
            double? peak = null;

            if (mode == ReplayGainMode.Album)
            {
                if (AlbumGainDb.HasValue)
                {
                    gainDb = AlbumGainDb;
                    peak = AlbumPeak ?? TrackPeak;
                }
                else
                {
                    gainDb = TrackGainDb;
                    peak = TrackPeak;
                }
            }
            else if (mode == ReplayGainMode.Track)
            {
                gainDb = TrackGainDb;
                peak = TrackPeak;
            }

            if (!gainDb.HasValue)
                return 1.0f;

            double linear = Math.Pow(10.0, ReplayGainDefaults.ClampGainDb(gainDb.Value) / 20.0);
            if (preventClipping && peak.HasValue && peak.Value > 0.0001)
            {
                double maxAllowedGain = 1.0 / peak.Value;
                if (linear > maxAllowedGain)
                    linear = maxAllowedGain;
            }

            if (double.IsNaN(linear) || double.IsInfinity(linear) || linear <= 0.0)
                return 1.0f;

            return (float)linear;
        }

        /// <summary>
        /// Разбирает строковое значение тега ReplayGain Gain (например, "-6.42 dB", "+1.25", "-3,5 dB").
        /// </summary>
        public static bool TryParseGainDb(string raw, out double gainDb)
        {
            gainDb = 0.0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim();
            int dbIndex = cleaned.IndexOf("db", StringComparison.OrdinalIgnoreCase);
            if (dbIndex >= 0)
                cleaned = cleaned.Substring(0, dbIndex).Trim();

            cleaned = cleaned.Replace(',', '.');
            if (!double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                return false;

            if (double.IsNaN(parsed) || double.IsInfinity(parsed))
                return false;

            gainDb = ReplayGainDefaults.ClampGainDb(parsed);
            return true;
        }

        /// <summary>
        /// Разбирает строковое значение тега ReplayGain Peak (например, "0.988123").
        /// </summary>
        public static bool TryParsePeak(string raw, out double peak)
        {
            peak = 0.0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim().Replace(',', '.');
            if (!double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                return false;

            if (double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed <= 0.0)
                return false;

            peak = parsed;
            return true;
        }

        /// <summary>
        /// Преобразует значение Opus R128_TRACK_GAIN / R128_ALBUM_GAIN (целое Q7.8 в dB относительно -23 LUFS)
        /// в шкалу ReplayGain (-18 LUFS, поправка +5.0 dB).
        /// </summary>
        public static bool TryParseR128GainToReplayGainDb(string raw, out double replayGainDb)
        {
            replayGainDb = 0.0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim();
            if (!int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out int q78Value))
                return false;

            double r128Db = q78Value / 256.0;
            replayGainDb = ReplayGainDefaults.ClampGainDb(r128Db + ReplayGainDefaults.OpusR128ToReplayGainOffsetDb);
            return true;
        }

        private static double? NormalizeOptionalGain(double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                return null;

            return ReplayGainDefaults.ClampGainDb(value.Value);
        }

        private static double? NormalizeOptionalPeak(double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value) || value.Value <= 0.0)
                return null;

            return value.Value;
        }
    }
}
