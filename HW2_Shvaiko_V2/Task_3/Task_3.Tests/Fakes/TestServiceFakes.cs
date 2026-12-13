using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Task_3.Models;
using Task_3.Services;

namespace Task_3.Tests.Fakes
{
    internal static class TestData
    {
        public static TrackItem CreateTrack(
            string title,
            string artist = "Artist",
            string duration = "03:30",
            string path = null,
            string bitRate = "320",
            string khz = "44,1")
        {
            return new TrackItem(
                path ?? $@"C:\Music\{title}.mp3",
                artist,
                "Album",
                title,
                duration,
                bitRate,
                khz);
        }
    }

    internal sealed class FakeAudioPlayerService : IAudioPlayerService
    {
        public event EventHandler MediaOpened;
        public event EventHandler MediaEnded;
        public event EventHandler<MediaErrorEventArgs> MediaFailed;
        public event EventHandler<PlaybackPositionEventArgs> PositionChanged;

        public double Volume { get; set; } = 50;
        public double Balance { get; set; }
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; }
        public bool HasMedia { get; set; }

        public List<string> LoadedPaths { get; } = new List<string>();
        public int PlayCalls { get; private set; }
        public int PauseCalls { get; private set; }
        public int StopCalls { get; private set; }
        public int UnloadCalls { get; private set; }
        public bool IsDisposed { get; private set; }

        public void Load(string filePath)
        {
            LoadedPaths.Add(filePath);
            HasMedia = true;
        }

        public void Play() => PlayCalls++;

        public void Pause() => PauseCalls++;

        public void Stop() => StopCalls++;

        public void Unload()
        {
            UnloadCalls++;
            HasMedia = false;
            Duration = TimeSpan.Zero;
            Position = TimeSpan.Zero;
        }

        public void Dispose() => IsDisposed = true;

        public void RaiseMediaOpened(TimeSpan duration)
        {
            Duration = duration;
            HasMedia = true;
            MediaOpened?.Invoke(this, EventArgs.Empty);
        }

        public void RaiseMediaEnded()
        {
            MediaEnded?.Invoke(this, EventArgs.Empty);
        }

        public void RaiseMediaFailed(string message)
        {
            MediaFailed?.Invoke(this, new MediaErrorEventArgs(message));
        }

        public void RaisePositionChanged(TimeSpan position, TimeSpan duration)
        {
            Position = position;
            Duration = duration;
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(position, duration));
        }
    }

    internal sealed class FakeTrackMetadataService : ITrackMetadataService
    {
        public Func<IEnumerable<string>, Task<TrackLoadResult>> OnLoadFromFilesAsync { get; set; }
        public Func<string, Task<TrackLoadResult>> OnLoadFromFolderAsync { get; set; }

        public List<string[]> RequestedFileBatches { get; } = new List<string[]>();
        public List<string> RequestedFolders { get; } = new List<string>();

        public Task<TrackLoadResult> LoadFromFilesAsync(
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default)
        {
            string[] batch = (filePaths ?? Enumerable.Empty<string>()).ToArray();
            RequestedFileBatches.Add(batch);

            if (OnLoadFromFilesAsync != null)
                return OnLoadFromFilesAsync(batch);

            return Task.FromResult(new TrackLoadResult(Array.Empty<TrackItem>(), Array.Empty<string>()));
        }

        public Task<TrackLoadResult> LoadFromFolderAsync(
            string folderPath,
            CancellationToken cancellationToken = default)
        {
            RequestedFolders.Add(folderPath);

            if (OnLoadFromFolderAsync != null)
                return OnLoadFromFolderAsync(folderPath);

            return Task.FromResult(new TrackLoadResult(Array.Empty<TrackItem>(), Array.Empty<string>()));
        }
    }

    internal sealed class FakePlaylistStorageService : IPlaylistStorageService
    {
        public string DefaultPlaylistPath { get; set; } = @"C:\Temp\default_playlist.xml";

        public Dictionary<string, IReadOnlyList<TrackItem>> StoredPlaylists { get; } =
            new Dictionary<string, IReadOnlyList<TrackItem>>(StringComparer.OrdinalIgnoreCase);

        public List<(string Path, IReadOnlyList<TrackItem> Tracks)> SavedCalls { get; } =
            new List<(string, IReadOnlyList<TrackItem>)>();

        public List<string> LoadedPaths { get; } = new List<string>();

        public Exception LoadException { get; set; }
        public Exception SaveException { get; set; }

        public Task SaveAsync(
            IEnumerable<TrackItem> tracks,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            if (SaveException != null)
                return Task.FromException(SaveException);

            List<TrackItem> snapshot = (tracks ?? Enumerable.Empty<TrackItem>()).ToList();
            SavedCalls.Add((filePath, snapshot));
            StoredPlaylists[filePath] = snapshot;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TrackItem>> LoadAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            LoadedPaths.Add(filePath);

            if (LoadException != null)
                return Task.FromException<IReadOnlyList<TrackItem>>(LoadException);

            IReadOnlyList<TrackItem> tracks;
            return Task.FromResult(
                StoredPlaylists.TryGetValue(filePath, out tracks)
                    ? tracks
                    : Array.Empty<TrackItem>());
        }
    }

    internal sealed class FakeDialogService : IDialogService
    {
        public IReadOnlyList<string> AudioFilesToReturn { get; set; } = Array.Empty<string>();
        public string FolderToReturn { get; set; }
        public string SaveFileToReturn { get; set; }
        public string OpenFileToReturn { get; set; }

        public List<(string Message, string Title)> InfoMessages { get; } = new List<(string, string)>();
        public List<(string Message, string Title)> WarningMessages { get; } = new List<(string, string)>();

        public IReadOnlyList<string> PickAudioFiles() => AudioFilesToReturn;

        public string PickFolder() => FolderToReturn;

        public string PickSavePlaylistFile(string defaultFileName = "playlist") => SaveFileToReturn;

        public string PickOpenPlaylistFile() => OpenFileToReturn;

        public void ShowInfo(string message, string title = "Информация") =>
            InfoMessages.Add((message, title));

        public void ShowWarning(string message, string title = "Внимание") =>
            WarningMessages.Add((message, title));
    }
}
