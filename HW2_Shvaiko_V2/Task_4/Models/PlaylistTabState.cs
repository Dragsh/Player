using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Serialization;

namespace Task_4.Models
{
    /// <summary>
    /// Сериализуемое состояние одной вкладки плейлиста.
    /// </summary>
    [Serializable]
    public sealed class PlaylistTabState
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public List<TrackItem> Tracks { get; set; } = new List<TrackItem>();

        public PlaylistTabState()
        {
        }

        public PlaylistTabState(string id, string name, IEnumerable<TrackItem> tracks = null)
        {
            Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim();
            Name = NormalizeTabName(name, "Основной");
            Tracks = tracks != null
                ? tracks.Where(t => t != null).Select(t => t.CloneForPersistence()).ToList()
                : new List<TrackItem>();
        }

        public static string NormalizeTabName(string name, string fallback)
        {
            string trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
                return string.IsNullOrWhiteSpace(fallback) ? "Основной" : fallback.Trim();

            return trimmed.Length > 48 ? trimmed.Substring(0, 48).TrimEnd() : trimmed;
        }
    }

    /// <summary>
    /// Сериализуемый снимок всех вкладок плейлистов и активной вкладки.
    /// </summary>
    [Serializable]
    [XmlRoot("PlaylistTabsState")]
    public sealed class PlaylistTabsSnapshot
    {
        public string ActiveTabId { get; set; } = string.Empty;

        public List<PlaylistTabState> Tabs { get; set; } = new List<PlaylistTabState>();

        public PlaylistTabsSnapshot()
        {
        }

        public PlaylistTabsSnapshot(string activeTabId, IEnumerable<PlaylistTabState> tabs)
        {
            ActiveTabId = (activeTabId ?? string.Empty).Trim();
            Tabs = tabs != null ? tabs.Where(t => t != null).ToList() : new List<PlaylistTabState>();
        }
    }
}
