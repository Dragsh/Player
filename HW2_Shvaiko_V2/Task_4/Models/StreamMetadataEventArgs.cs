using System;

namespace Task_4.Models
{
    /// <summary>
    /// Снимок живых метаданных интернет-радиопотока (Icecast / Shoutcast ICY).
    /// </summary>
    public sealed class StreamMetadataEventArgs : EventArgs
    {
        public string StationName { get; }

        public string StreamTitle { get; }

        public string Artist { get; }

        public string Title { get; }

        public string Genre { get; }

        public int BitRateKbps { get; }

        public string FormatName { get; }

        public string StatusMessage { get; }

        public StreamMetadataEventArgs(
            string stationName = null,
            string streamTitle = null,
            string artist = null,
            string title = null,
            string genre = null,
            int bitRateKbps = 0,
            string formatName = null,
            string statusMessage = null)
        {
            StationName = (stationName ?? string.Empty).Trim();
            StreamTitle = (streamTitle ?? string.Empty).Trim();
            Artist = (artist ?? string.Empty).Trim();
            Title = (title ?? string.Empty).Trim();
            Genre = (genre ?? string.Empty).Trim();
            BitRateKbps = bitRateKbps > 0 ? bitRateKbps : 0;
            FormatName = (formatName ?? string.Empty).Trim();
            StatusMessage = (statusMessage ?? string.Empty).Trim();
        }
    }
}
