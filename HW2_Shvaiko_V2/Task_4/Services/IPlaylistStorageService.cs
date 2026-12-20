using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Результат загрузки плейлиста с диска, включая список отфильтрованных отсутствующих файлов.
    /// </summary>
    public sealed class PlaylistLoadResult
    {
        public bool FileExists { get; }
        public IReadOnlyList<TrackItem> Tracks { get; }
        public IReadOnlyList<string> MissingTrackPaths { get; }

        public PlaylistLoadResult(
            bool fileExists,
            IReadOnlyList<TrackItem> tracks,
            IReadOnlyList<string> missingTrackPaths = null)
        {
            FileExists = fileExists;
            Tracks = tracks ?? Array.Empty<TrackItem>();
            MissingTrackPaths = missingTrackPaths ?? Array.Empty<string>();
        }

        public static PlaylistLoadResult NotFound() =>
            new PlaylistLoadResult(false, Array.Empty<TrackItem>(), Array.Empty<string>());
    }

    /// <summary>
    /// Результат загрузки всех вкладок плейлистов с диска.
    /// </summary>
    public sealed class PlaylistTabsLoadResult
    {
        public bool FileExists { get; }
        public bool MigratedFromLegacyPlaylist { get; }
        public string ActiveTabId { get; }
        public IReadOnlyList<PlaylistTabState> Tabs { get; }
        public IReadOnlyList<string> MissingTrackPaths { get; }

        public PlaylistTabsLoadResult(
            bool fileExists,
            string activeTabId,
            IReadOnlyList<PlaylistTabState> tabs,
            IReadOnlyList<string> missingTrackPaths = null,
            bool migratedFromLegacyPlaylist = false)
        {
            FileExists = fileExists;
            ActiveTabId = (activeTabId ?? string.Empty).Trim();
            Tabs = tabs ?? Array.Empty<PlaylistTabState>();
            MissingTrackPaths = missingTrackPaths ?? Array.Empty<string>();
            MigratedFromLegacyPlaylist = migratedFromLegacyPlaylist;
        }

        public static PlaylistTabsLoadResult NotFound() =>
            new PlaylistTabsLoadResult(false, string.Empty, Array.Empty<PlaylistTabState>(), Array.Empty<string>(), false);
    }

    /// <summary>
    /// Сервис асинхронного сохранения и загрузки плейлиста и набора вкладок плейлистов.
    /// </summary>
    public interface IPlaylistStorageService
    {
        string DefaultPlaylistPath { get; }

        string DefaultTabsPath { get; }

        /// <summary>
        /// Быстрая проверка по расширению файла (без обращения к диску), является ли путь поддерживаемым плейлистом.
        /// </summary>
        bool IsSupportedPlaylistFile(string filePath);

        Task SaveAsync(
            IEnumerable<TrackItem> tracks,
            string filePath,
            CancellationToken cancellationToken = default);

        Task<PlaylistLoadResult> LoadAsync(
            string filePath,
            CancellationToken cancellationToken = default);

        Task SaveTabsAsync(
            PlaylistTabsSnapshot snapshot,
            string filePath = null,
            CancellationToken cancellationToken = default);

        Task<PlaylistTabsLoadResult> LoadTabsAsync(
            string filePath = null,
            CancellationToken cancellationToken = default);
    }
}
