using System;
using System.Collections.Generic;
using System.Linq;

namespace Task_4.Models
{
    /// <summary>
    /// Неизменяемый снимок метаданных, обложки и статуса воспроизведения для Windows SMTC.
    /// </summary>
    public sealed class SmtcMediaState
    {
        public static readonly SmtcMediaState Closed = new SmtcMediaState(
            playbackState: PlaybackState.Stopped,
            hasTracks: false,
            hasCurrentTrack: false,
            canGoNext: false,
            canGoPrevious: false,
            title: string.Empty,
            artist: string.Empty,
            albumTitle: string.Empty,
            genres: Array.Empty<string>(),
            coverArtBytes: null,
            coverArtKey: string.Empty);

        public SmtcMediaState(
            PlaybackState playbackState,
            bool hasTracks,
            bool hasCurrentTrack,
            bool canGoNext,
            bool canGoPrevious,
            string title,
            string artist,
            string albumTitle,
            IReadOnlyList<string> genres,
            byte[] coverArtBytes,
            string coverArtKey)
        {
            PlaybackState = playbackState;
            HasTracks = hasTracks;
            HasCurrentTrack = hasCurrentTrack;
            CanGoNext = canGoNext;
            CanGoPrevious = canGoPrevious;
            Title = (title ?? string.Empty).Trim();
            Artist = (artist ?? string.Empty).Trim();
            AlbumTitle = (albumTitle ?? string.Empty).Trim();
            Genres = genres != null
                ? Array.AsReadOnly(genres.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).ToArray())
                : Array.AsReadOnly(Array.Empty<string>());
            CoverArtBytes = coverArtBytes != null && coverArtBytes.Length > 0
                ? (byte[])coverArtBytes.Clone()
                : null;
            CoverArtKey = coverArtKey ?? string.Empty;
        }

        public PlaybackState PlaybackState { get; }
        public bool HasTracks { get; }
        public bool HasCurrentTrack { get; }
        public bool CanGoNext { get; }
        public bool CanGoPrevious { get; }
        public string Title { get; }
        public string Artist { get; }
        public string AlbumTitle { get; }
        public IReadOnlyList<string> Genres { get; }
        public byte[] CoverArtBytes { get; }
        public string CoverArtKey { get; }

        public bool HasCoverArt => CoverArtBytes != null && CoverArtBytes.Length > 0;
    }

    /// <summary>
    /// Снимок прогресса воспроизведения для системной шкалы времени Windows SMTC.
    /// </summary>
    public readonly struct SmtcTimelineState
    {
        public SmtcTimelineState(TimeSpan position, TimeSpan duration, bool forceUpdate = false)
        {
            Duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
            if (position < TimeSpan.Zero)
                Position = TimeSpan.Zero;
            else if (Duration > TimeSpan.Zero && position > Duration)
                Position = Duration;
            else
                Position = position;

            ForceUpdate = forceUpdate;
        }

        public TimeSpan Position { get; }
        public TimeSpan Duration { get; }
        public bool ForceUpdate { get; }
    }
}
