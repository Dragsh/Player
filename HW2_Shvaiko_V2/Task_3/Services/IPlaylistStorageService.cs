using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Task_3.Models;

namespace Task_3.Services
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
    /// Сервис асинхронного сохранения и загрузки плейлиста.
    /// </summary>
    public interface IPlaylistStorageService
    {
        string DefaultPlaylistPath { get; }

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
    }
}
