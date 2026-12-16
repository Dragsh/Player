using System;

namespace Task_3.Models
{
    /// <summary>
    /// Расширенные метаданные и встроенная обложка активного трека, загружаемые по требованию.
    /// </summary>
    public sealed class TrackDetails
    {
        public static readonly TrackDetails Empty = new TrackDetails(
            coverArtBytes: null,
            coverArtMimeType: string.Empty,
            album: string.Empty,
            year: string.Empty,
            genre: string.Empty);

        public byte[] CoverArtBytes { get; }

        public string CoverArtMimeType { get; }

        public string Album { get; }

        public string Year { get; }

        public string Genre { get; }

        public bool HasCoverArt => CoverArtBytes != null && CoverArtBytes.Length > 0;

        public TrackDetails(
            byte[] coverArtBytes,
            string coverArtMimeType = null,
            string album = null,
            string year = null,
            string genre = null)
        {
            CoverArtBytes = coverArtBytes != null && coverArtBytes.Length > 0
                ? (byte[])coverArtBytes.Clone()
                : null;
            CoverArtMimeType = (coverArtMimeType ?? string.Empty).Trim();
            Album = (album ?? string.Empty).Trim();
            Year = (year ?? string.Empty).Trim();
            Genre = (genre ?? string.Empty).Trim();
        }
    }
}
