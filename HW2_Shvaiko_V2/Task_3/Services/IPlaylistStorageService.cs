using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Task_2.Models;

namespace Task_2.Services
{
    /// <summary>
    /// Сервис асинхронного сохранения и загрузки плейлиста.
    /// </summary>
    public interface IPlaylistStorageService
    {
        string DefaultPlaylistPath { get; }

        Task SaveAsync(
            IEnumerable<TrackItem> tracks,
            string filePath,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<TrackItem>> LoadAsync(
            string filePath,
            CancellationToken cancellationToken = default);
    }
}
