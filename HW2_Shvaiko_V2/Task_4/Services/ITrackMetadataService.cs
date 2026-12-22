using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Результат пакетного чтения метаданных треков.
    /// </summary>
    public sealed class TrackLoadResult
    {
        public IReadOnlyList<TrackItem> Tracks { get; }
        public IReadOnlyList<string> Errors { get; }

        public TrackLoadResult(IReadOnlyList<TrackItem> tracks, IReadOnlyList<string> errors)
        {
            Tracks = tracks ?? Array.Empty<TrackItem>();
            Errors = errors ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// Сервис асинхронного чтения аудиометаданных с диска.
    /// </summary>
    public interface ITrackMetadataService
    {
        /// <summary>
        /// Быстрая проверка по имени/расширению (без обращения к диску), поддерживается ли файл.
        /// </summary>
        bool IsSupportedAudioFile(string filePath);

        Task<TrackLoadResult> LoadFromFilesAsync(
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default);

        Task<TrackLoadResult> LoadFromFolderAsync(
            string folderPath,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Асинхронно читает расширенные теги и встроенную обложку альбома для одного аудиофайла.
        /// </summary>
        Task<TrackDetails> LoadTrackDetailsAsync(
            string filePath,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Асинхронно читает только теги ReplayGain (Track/Album Gain &amp; Peak, включая Opus R128) для одного аудиофайла.
        /// </summary>
        Task<ReplayGainInfo> LoadReplayGainAsync(
            string filePath,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Асинхронно сохраняет отредактированные теги (название, исполнитель, альбом, год, жанр) в аудиофайл.
        /// </summary>
        Task<TrackTagEditData> SaveTrackTagsAsync(
            string filePath,
            TrackTagEditData tags,
            CancellationToken cancellationToken = default);
    }
}
