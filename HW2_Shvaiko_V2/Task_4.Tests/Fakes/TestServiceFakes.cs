using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Task_4.Models;
using Task_4.Services;

namespace Task_4.Tests.Fakes
{
    internal static class TestData
    {
        public static TrackItem CreateTrack(
            string title,
            string artist = "Artist",
            string duration = "03:30",
            string path = null,
            string bitRate = "320",
            string khz = "44,1",
            string album = "Album",
            string year = "",
            string genre = "")
        {
            return new TrackItem(
                path ?? $@"C:\Music\{title}.mp3",
                artist,
                album,
                title,
                duration,
                bitRate,
                khz,
                year,
                genre);
        }
    }

    internal sealed class FakeAudioPlayerService : IAudioPlayerService
    {
        public event EventHandler MediaOpened;
        public event EventHandler MediaEnded;
        public event EventHandler<MediaErrorEventArgs> MediaFailed;
        public event EventHandler<PlaybackPositionEventArgs> PositionChanged;
        public event EventHandler<StreamMetadataEventArgs> StreamMetadataChanged;
        public event EventHandler<GaplessTransitionEventArgs> GaplessTransitioned;
        public event EventHandler<OutputDeviceFallbackEventArgs> OutputDeviceFallback;

        public double Volume { get; set; } = 50;
        public double Balance { get; set; }
        public bool EqualizerEnabled { get; set; } = true;
        public int FadeDurationMs { get; set; } = AudioFadePresets.DefaultDurationMs;
        public bool SupportsCrossfade { get; set; } = true;
        public bool SupportsGapless { get; set; } = true;
        public bool SupportsOutputSelection { get; set; } = true;
        public AudioOutputApi OutputApi { get; set; } = AudioOutputApi.WaveOut;
        public string OutputDeviceId { get; set; } = string.Empty;
        public AudioOutputBackendInfo ActiveOutputInfo { get; set; } = AudioOutputBackendInfo.CreateDefault();
        public bool GaplessPlaybackEnabled { get; set; } = true;
        public ReplayGainMode ReplayGainMode { get; set; } = ReplayGainMode.Off;
        public double PreampDb { get; set; }
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; }
        public bool HasMedia { get; set; }
        public bool IsLiveStream { get; set; }

        private readonly double[] _equalizerBandGains = EqualizerBands.CreateFlatGains();
        public IReadOnlyList<double> EqualizerBandGains => Array.AsReadOnly((double[])_equalizerBandGains.Clone());

        public int SetEqualizerBandGainCalls { get; private set; }
        public int SetEqualizerBandGainsCalls { get; private set; }

        public void SetEqualizerBandGain(int bandIndex, double gainDb)
        {
            if (bandIndex < 0 || bandIndex >= _equalizerBandGains.Length)
                throw new ArgumentOutOfRangeException(nameof(bandIndex));

            SetEqualizerBandGainCalls++;
            _equalizerBandGains[bandIndex] = EqualizerBands.ClampGain(gainDb);
        }

        public void SetEqualizerBandGains(IReadOnlyList<double> gainsDb)
        {
            SetEqualizerBandGainsCalls++;
            double[] normalized = EqualizerBands.NormalizeGains(gainsDb);
            Array.Copy(normalized, _equalizerBandGains, _equalizerBandGains.Length);
        }

        public AudioSpectrumSnapshot SpectrumSnapshotToReturn { get; set; } = AudioSpectrumSnapshot.Empty;
        public int GetSpectrumSnapshotCalls { get; private set; }

        public List<int> FadeOutCalls { get; } = new List<int>();
        public List<int> CancelFadeOutCalls { get; } = new List<int>();
        public int ReleaseInactiveFileLocksCalls { get; private set; }

        public void FadeOut(int durationMs) => FadeOutCalls.Add(durationMs);

        public void CancelFadeOut(int restoreDurationMs = 150) => CancelFadeOutCalls.Add(restoreDurationMs);

        public void ReleaseInactiveFileLocks() => ReleaseInactiveFileLocksCalls++;

        public AudioSpectrumSnapshot GetSpectrumSnapshot()
        {
            GetSpectrumSnapshotCalls++;
            return HasMedia ? (SpectrumSnapshotToReturn ?? AudioSpectrumSnapshot.Empty) : AudioSpectrumSnapshot.Empty;
        }

        public Func<string, string> FailLoadWithMessage { get; set; }
        public Func<string, string> FailCrossfadeWithMessage { get; set; }
        public TimeSpan? AutoOpenDuration { get; set; }

        public List<string> LoadedPaths { get; } = new List<string>();
        public List<(string Path, ReplayGainInfo ReplayGain)> LoadedWithReplayGain { get; } = new List<(string, ReplayGainInfo)>();
        public List<(string Path, int DurationMs)> CrossfadeCalls { get; } = new List<(string, int)>();
        public List<(string Path, ReplayGainInfo ReplayGain)> PreloadCalls { get; } = new List<(string, ReplayGainInfo)>();
        public List<(AudioOutputApi Api, string DeviceId)> ApplyOutputCalls { get; } = new List<(AudioOutputApi, string)>();
        public List<ReplayGainInfo> CurrentTrackReplayGainUpdates { get; } = new List<ReplayGainInfo>();
        public int ClearPreloadCalls { get; private set; }
        public Func<AudioOutputApi, string, AudioOutputBackendInfo> OnApplyOutputSettings { get; set; }
        public Func<string, string> FailPreloadWithMessage { get; set; }
        public string PreloadedPath { get; set; }
        public int PlayCalls { get; private set; }
        public int PauseCalls { get; private set; }
        public int StopCalls { get; private set; }
        public int UnloadCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public bool IsDisposed => DisposeCalls > 0;

        public AudioOutputBackendInfo ApplyOutputSettings(AudioOutputApi api, string deviceId)
        {
            ApplyOutputCalls.Add((api, deviceId ?? string.Empty));
            OutputApi = api;
            OutputDeviceId = deviceId ?? string.Empty;
            if (OnApplyOutputSettings != null)
            {
                ActiveOutputInfo = OnApplyOutputSettings(api, OutputDeviceId);
            }
            else
            {
                ActiveOutputInfo = new AudioOutputBackendInfo(api, api, OutputDeviceId, OutputDeviceId, "Fake Device", 48000, 32);
            }

            if (ActiveOutputInfo.IsFallback && !string.IsNullOrWhiteSpace(ActiveOutputInfo.FallbackReason))
                OutputDeviceFallback?.Invoke(this, new OutputDeviceFallbackEventArgs(ActiveOutputInfo, ActiveOutputInfo.FallbackReason));

            return ActiveOutputInfo;
        }

        public void SetCurrentTrackReplayGain(ReplayGainInfo replayGain)
        {
            CurrentTrackReplayGainUpdates.Add(replayGain ?? ReplayGainInfo.Empty);
        }

        public bool TryPreloadNextTrack(string filePath, ReplayGainInfo replayGain, out string errorMessage)
        {
            errorMessage = null;
            PreloadCalls.Add((filePath, replayGain ?? ReplayGainInfo.Empty));
            string fail = FailPreloadWithMessage?.Invoke(filePath);
            if (fail != null)
            {
                errorMessage = fail;
                return false;
            }

            PreloadedPath = filePath;
            return true;
        }

        public void ClearPreloadedNextTrack()
        {
            ClearPreloadCalls++;
            PreloadedPath = null;
        }

        public bool TryCrossfadeTo(string filePath, int durationMs, out string errorMessage) =>
            TryCrossfadeTo(filePath, durationMs, null, out errorMessage);

        public bool TryCrossfadeTo(string filePath, int durationMs, ReplayGainInfo incomingReplayGain, out string errorMessage)
        {
            CrossfadeCalls.Add((filePath, durationMs));
            errorMessage = null;

            if (!SupportsCrossfade)
            {
                errorMessage = "Кроссфейд не поддерживается.";
                return false;
            }

            string failureMessage = FailCrossfadeWithMessage?.Invoke(filePath) ?? FailLoadWithMessage?.Invoke(filePath);
            if (failureMessage != null)
            {
                errorMessage = failureMessage;
                return false;
            }

            LoadedPaths.Add(filePath);
            LoadedWithReplayGain.Add((filePath, incomingReplayGain ?? ReplayGainInfo.Empty));
            HasMedia = true;
            IsLiveStream = TrackItem.IsStreamUrl(filePath);
            Position = TimeSpan.Zero;

            if (IsLiveStream)
            {
                Duration = TimeSpan.Zero;
                MediaOpened?.Invoke(this, EventArgs.Empty);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
            }
            else if (AutoOpenDuration.HasValue)
            {
                Duration = AutoOpenDuration.Value;
                MediaOpened?.Invoke(this, EventArgs.Empty);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
            }

            return true;
        }

        public void Load(string filePath, ReplayGainInfo replayGain)
        {
            LoadedWithReplayGain.Add((filePath, replayGain ?? ReplayGainInfo.Empty));
            Load(filePath);
        }

        public void Load(string filePath)
        {
            LoadedPaths.Add(filePath);

            string failureMessage = FailLoadWithMessage?.Invoke(filePath);
            if (failureMessage != null)
            {
                HasMedia = false;
                Duration = TimeSpan.Zero;
                Position = TimeSpan.Zero;
                MediaFailed?.Invoke(this, new MediaErrorEventArgs(failureMessage));
                return;
            }

            HasMedia = true;
            IsLiveStream = TrackItem.IsStreamUrl(filePath);
            Position = TimeSpan.Zero;

            if (IsLiveStream)
            {
                Duration = TimeSpan.Zero;
                MediaOpened?.Invoke(this, EventArgs.Empty);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
            }
            else if (AutoOpenDuration.HasValue)
            {
                Duration = AutoOpenDuration.Value;
                MediaOpened?.Invoke(this, EventArgs.Empty);
                PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(Position, Duration));
            }
        }

        public void Play() => PlayCalls++;

        public void Pause() => PauseCalls++;

        public void Stop()
        {
            StopCalls++;
            Position = TimeSpan.Zero;
        }

        public void Unload()
        {
            UnloadCalls++;
            HasMedia = false;
            Duration = TimeSpan.Zero;
            Position = TimeSpan.Zero;
        }

        public void Dispose()
        {
            DisposeCalls++;
            HasMedia = false;
            Duration = TimeSpan.Zero;
            Position = TimeSpan.Zero;
        }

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
            HasMedia = false;
            MediaFailed?.Invoke(this, new MediaErrorEventArgs(message));
        }

        public void RaisePositionChanged(TimeSpan position, TimeSpan duration)
        {
            Position = position;
            Duration = duration;
            PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(position, duration));
        }

        public void RaiseStreamMetadataChanged(StreamMetadataEventArgs metadata)
        {
            StreamMetadataChanged?.Invoke(this, metadata);
        }

        public void RaiseGaplessTransitioned(string previousPath, string nextPath)
        {
            PreloadedPath = null;
            Position = TimeSpan.Zero;
            GaplessTransitioned?.Invoke(this, new GaplessTransitionEventArgs(previousPath, nextPath));
        }

        public void RaiseOutputDeviceFallback(AudioOutputBackendInfo info, string message)
        {
            OutputDeviceFallback?.Invoke(this, new OutputDeviceFallbackEventArgs(info, message));
        }
    }

    internal sealed class FakeAudioDeviceEnumerator : IAudioDeviceEnumerator
    {
        public List<AudioOutputDeviceInfo> Devices { get; } = new List<AudioOutputDeviceInfo>
        {
            AudioOutputDeviceInfo.SystemDefault,
            new AudioOutputDeviceInfo("dev-1", "Speakers (Test DAC)", isDefault: true),
            new AudioOutputDeviceInfo("dev-2", "Headphones (USB)")
        };

        public string DefaultDeviceId { get; set; } = "dev-1";
        public int GetOutputDevicesCalls { get; private set; }

        public IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices()
        {
            GetOutputDevicesCalls++;
            return Devices.AsReadOnly();
        }

        public string GetDefaultDeviceId() => DefaultDeviceId;
    }

    internal sealed class FakeTrackMetadataService : ITrackMetadataService
    {
        public Func<IEnumerable<string>, Task<TrackLoadResult>> OnLoadFromFilesAsync { get; set; }
        public Func<string, Task<TrackLoadResult>> OnLoadFromFolderAsync { get; set; }
        public Func<string, CancellationToken, Task<TrackDetails>> OnLoadTrackDetailsAsync { get; set; }
        public Func<string, CancellationToken, Task<ReplayGainInfo>> OnLoadReplayGainAsync { get; set; }
        public Func<string, TrackTagEditData, CancellationToken, Task<TrackTagEditData>> OnSaveTrackTagsAsync { get; set; }

        public List<string[]> RequestedFileBatches { get; } = new List<string[]>();
        public List<string> RequestedFolders { get; } = new List<string>();
        public List<string> RequestedDetailsPaths { get; } = new List<string>();
        public List<string> RequestedReplayGainPaths { get; } = new List<string>();
        public List<(string FilePath, TrackTagEditData Tags)> SavedTrackTags { get; } =
            new List<(string, TrackTagEditData)>();

        public bool IsSupportedAudioFile(string filePath) =>
            TagLibTrackMetadataService.IsSupportedAudioExtension(filePath);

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

        public Task<TrackDetails> LoadTrackDetailsAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            RequestedDetailsPaths.Add(filePath);

            if (OnLoadTrackDetailsAsync != null)
                return OnLoadTrackDetailsAsync(filePath, cancellationToken);

            return Task.FromResult(TrackDetails.Empty);
        }

        public Task<ReplayGainInfo> LoadReplayGainAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            RequestedReplayGainPaths.Add(filePath);

            if (OnLoadReplayGainAsync != null)
                return OnLoadReplayGainAsync(filePath, cancellationToken);

            return Task.FromResult(ReplayGainInfo.Empty);
        }

        public Task<TrackTagEditData> SaveTrackTagsAsync(
            string filePath,
            TrackTagEditData tags,
            CancellationToken cancellationToken = default)
        {
            TrackTagEditData normalized = (tags ?? new TrackTagEditData(filePath, "", "", "", "", "")).Normalize();
            SavedTrackTags.Add((filePath, normalized));

            if (OnSaveTrackTagsAsync != null)
                return OnSaveTrackTagsAsync(filePath, normalized, cancellationToken);

            return Task.FromResult(normalized);
        }
    }

    internal sealed class FakePlaylistStorageService : IPlaylistStorageService
    {
        public string DefaultPlaylistPath { get; set; } = @"C:\Temp\default_playlist.xml";
        public string DefaultTabsPath { get; set; } = @"C:\Temp\playlistsState.xml";

        public bool IsSupportedPlaylistFile(string filePath) =>
            XmlPlaylistStorageService.IsSupportedPlaylistExtension(filePath);

        public Dictionary<string, IReadOnlyList<TrackItem>> StoredPlaylists { get; } =
            new Dictionary<string, IReadOnlyList<TrackItem>>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, IReadOnlyList<string>> MissingPathsByPlaylist { get; } =
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        public PlaylistTabsSnapshot StoredTabs { get; set; }

        public Func<string, CancellationToken, Task<PlaylistLoadResult>> OnLoadAsync { get; set; }
        public Func<string, CancellationToken, Task<PlaylistTabsLoadResult>> OnLoadTabsAsync { get; set; }

        public List<(string Path, IReadOnlyList<TrackItem> Tracks)> SavedCalls { get; } =
            new List<(string, IReadOnlyList<TrackItem>)>();

        public List<(string Path, PlaylistTabsSnapshot Snapshot)> SavedTabsCalls { get; } =
            new List<(string, PlaylistTabsSnapshot)>();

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

        public Task<PlaylistLoadResult> LoadAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            LoadedPaths.Add(filePath);

            if (OnLoadAsync != null)
                return OnLoadAsync(filePath, cancellationToken);

            if (LoadException != null)
                return Task.FromException<PlaylistLoadResult>(LoadException);

            IReadOnlyList<TrackItem> tracks;
            bool exists = StoredPlaylists.TryGetValue(filePath, out tracks);
            if (!exists)
                return Task.FromResult(PlaylistLoadResult.NotFound());

            IReadOnlyList<string> missing;
            MissingPathsByPlaylist.TryGetValue(filePath, out missing);

            return Task.FromResult(new PlaylistLoadResult(true, tracks, missing));
        }

        public Task SaveTabsAsync(
            PlaylistTabsSnapshot snapshot,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            if (SaveException != null)
                return Task.FromException(SaveException);

            string target = string.IsNullOrWhiteSpace(filePath) ? DefaultTabsPath : filePath;
            var clonedTabs = (snapshot?.Tabs ?? new List<PlaylistTabState>())
                .Select(t => new PlaylistTabState(t.Id, t.Name, t.Tracks))
                .ToList();
            var cloned = new PlaylistTabsSnapshot(snapshot?.ActiveTabId, clonedTabs);
            SavedTabsCalls.Add((target, cloned));
            StoredTabs = cloned;
            return Task.CompletedTask;
        }

        public async Task<PlaylistTabsLoadResult> LoadTabsAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            if (OnLoadTabsAsync != null)
                return await OnLoadTabsAsync(filePath ?? DefaultTabsPath, cancellationToken);

            if (StoredTabs != null && StoredTabs.Tabs.Count > 0)
            {
                return new PlaylistTabsLoadResult(
                    fileExists: true,
                    activeTabId: StoredTabs.ActiveTabId,
                    tabs: StoredTabs.Tabs,
                    missingTrackPaths: Array.Empty<string>(),
                    migratedFromLegacyPlaylist: false);
            }

            PlaylistLoadResult legacy = await LoadAsync(DefaultPlaylistPath, cancellationToken);
            if (!legacy.FileExists)
                return PlaylistTabsLoadResult.NotFound();

            var migratedTab = new PlaylistTabState
            {
                Id = "default",
                Name = "Основной",
                Tracks = legacy.Tracks.ToList()
            };
            return new PlaylistTabsLoadResult(
                fileExists: true,
                activeTabId: migratedTab.Id,
                tabs: new[] { migratedTab },
                missingTrackPaths: legacy.MissingTrackPaths,
                migratedFromLegacyPlaylist: true);
        }
    }

    internal sealed class FakeTrackBookmarkService : ITrackBookmarkService
    {
        public string DefaultBookmarksPath { get; set; } = @"C:\Temp\bookmarks.xml";

        public Dictionary<string, TrackBookmark> StoredBookmarks { get; } =
            new Dictionary<string, TrackBookmark>(StringComparer.OrdinalIgnoreCase);

        public List<(string Path, IReadOnlyList<TrackBookmark> Bookmarks)> SavedCalls { get; } =
            new List<(string, IReadOnlyList<TrackBookmark>)>();

        public Task<IReadOnlyDictionary<string, TrackBookmark>> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            var copy = new Dictionary<string, TrackBookmark>(StoredBookmarks, StringComparer.OrdinalIgnoreCase);
            return Task.FromResult<IReadOnlyDictionary<string, TrackBookmark>>(copy);
        }

        public Task SaveAsync(
            IEnumerable<TrackBookmark> bookmarks,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            List<TrackBookmark> snapshot = (bookmarks ?? Enumerable.Empty<TrackBookmark>()).ToList();
            SavedCalls.Add((filePath ?? DefaultBookmarksPath, snapshot));
            StoredBookmarks.Clear();
            foreach (TrackBookmark b in snapshot)
            {
                if (!string.IsNullOrWhiteSpace(b?.FilePath))
                    StoredBookmarks[b.FilePath] = b;
            }

            return Task.CompletedTask;
        }
    }

    internal sealed class FakeDialogService : IDialogService
    {
        public IReadOnlyList<string> AudioFilesToReturn { get; set; } = Array.Empty<string>();
        public string FolderToReturn { get; set; }
        public string SaveFileToReturn { get; set; }
        public string OpenFileToReturn { get; set; }
        public Func<TrackTagEditData, TrackTagEditData> OnEditTrackTags { get; set; }
        public Func<string, string, string, Func<string, string>, string> OnPromptText { get; set; }

        public List<TrackTagEditData> EditTrackTagsCalls { get; } = new List<TrackTagEditData>();
        public List<(string Title, string Prompt, string InitialValue)> PromptTextCalls { get; } =
            new List<(string, string, string)>();
        public List<(string Message, string Title)> InfoMessages { get; } = new List<(string, string)>();
        public List<(string Message, string Title)> WarningMessages { get; } = new List<(string, string)>();

        public IReadOnlyList<string> PickAudioFiles() => AudioFilesToReturn;

        public string PickFolder() => FolderToReturn;

        public string PickSavePlaylistFile(string defaultFileName = "playlist") => SaveFileToReturn;

        public string PickOpenPlaylistFile() => OpenFileToReturn;

        public TrackTagEditData EditTrackTags(TrackTagEditData initialData)
        {
            EditTrackTagsCalls.Add(initialData);
            return OnEditTrackTags != null ? OnEditTrackTags(initialData) : null;
        }

        public string PromptText(string title, string prompt, string initialValue = "", Func<string, string> validator = null)
        {
            PromptTextCalls.Add((title, prompt, initialValue));
            return OnPromptText != null ? OnPromptText(title, prompt, initialValue, validator) : null;
        }

        public void ShowInfo(string message, string title = "Информация") =>
            InfoMessages.Add((message, title));

        public void ShowWarning(string message, string title = "Внимание") =>
            WarningMessages.Add((message, title));
    }

    internal sealed class FakeEqualizerSettingsService : IEqualizerSettingsService
    {
        public string DefaultSettingsPath { get; set; } = @"C:\Temp\equalizerSettings.xml";
        public EqualizerSettings StoredSettings { get; set; }
        public Exception LoadException { get; set; }
        public Exception SaveException { get; set; }
        public Func<string, CancellationToken, Task<EqualizerSettingsLoadResult>> OnLoadAsync { get; set; }
        public List<(string Path, EqualizerSettings Settings)> SavedCalls { get; } =
            new List<(string, EqualizerSettings)>();

        public Task SaveAsync(
            EqualizerSettings settings,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            if (SaveException != null)
                return Task.FromException(SaveException);

            EqualizerSettings snapshot = (settings ?? EqualizerSettings.CreateDefault()).Normalize();
            SavedCalls.Add((filePath ?? DefaultSettingsPath, snapshot));
            StoredSettings = snapshot;
            return Task.CompletedTask;
        }

        public Task<EqualizerSettingsLoadResult> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            if (OnLoadAsync != null)
                return OnLoadAsync(filePath ?? DefaultSettingsPath, cancellationToken);

            if (LoadException != null)
                return Task.FromException<EqualizerSettingsLoadResult>(LoadException);

            if (StoredSettings == null)
                return Task.FromResult(EqualizerSettingsLoadResult.NotFound());

            return Task.FromResult(new EqualizerSettingsLoadResult(true, StoredSettings));
        }
    }

    internal sealed class FakeSessionStateService : ISessionStateService
    {
        public string DefaultSessionPath { get; set; } = @"C:\Temp\sessionState.xml";
        public SessionState StoredState { get; set; }
        public Exception LoadException { get; set; }
        public Exception SaveException { get; set; }
        public Func<string, CancellationToken, Task<SessionStateLoadResult>> OnLoadAsync { get; set; }
        public List<(string Path, SessionState State)> SavedCalls { get; } =
            new List<(string, SessionState)>();

        public Task SaveAsync(
            SessionState state,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            if (SaveException != null)
                return Task.FromException(SaveException);

            SessionState snapshot = (state ?? SessionState.CreateDefault()).Normalize();
            SavedCalls.Add((filePath ?? DefaultSessionPath, snapshot));
            StoredState = snapshot;
            return Task.CompletedTask;
        }

        public Task<SessionStateLoadResult> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            if (OnLoadAsync != null)
                return OnLoadAsync(filePath ?? DefaultSessionPath, cancellationToken);

            if (LoadException != null)
                return Task.FromException<SessionStateLoadResult>(LoadException);

            if (StoredState == null)
                return Task.FromResult(SessionStateLoadResult.NotFound());

            return Task.FromResult(new SessionStateLoadResult(true, StoredState));
        }
    }

    internal sealed class FakeErrorLogService : IErrorLogService
    {
        public string LogDirectoryPath { get; set; } = @"C:\Temp\logs";
        public bool IsEnabled { get; set; } = true;
        public List<(string Category, string Message, Exception Exception)> Entries { get; } =
            new List<(string, string, Exception)>();

        public void LogError(string category, string message, Exception exception = null)
        {
            if (!IsEnabled)
                return;

            Entries.Add((category, message, exception));
        }
    }

    internal sealed class FakeAppVersionProvider : IAppVersionProvider
    {
        public FakeAppVersionProvider(string displayVersion = "0.4.0-beta.1")
        {
            DisplayVersion = displayVersion;
        }

        public string DisplayVersion { get; set; }
    }

    internal sealed class FakeTrayIconService : ITrayIconService
    {
        public event EventHandler RestoreWindowRequested;
        public event EventHandler ToggleWindowVisibilityRequested;
        public event EventHandler ToggleWindowActivationRequested;
        public event EventHandler PlayPauseRequested;
        public event EventHandler PreviousTrackRequested;
        public event EventHandler NextTrackRequested;
        public event EventHandler StopRequested;
        public event EventHandler ToggleMuteRequested;
        public event EventHandler ToggleMinimizeToTrayRequested;
        public event EventHandler ToggleCloseToTrayRequested;
        public event EventHandler ToggleTrackNotificationsRequested;
        public event EventHandler ToggleGlobalHotkeysRequested;
        public event EventHandler<WindowViewMode> WindowModeRequested;
        public event EventHandler ExitRequested;

        public List<TrayIconState> UpdatedStates { get; } = new List<TrayIconState>();
        public TrayIconState LastState => UpdatedStates.Count > 0 ? UpdatedStates[UpdatedStates.Count - 1] : null;
        public List<(string Title, string Message, int TimeoutMs)> Notifications { get; } =
            new List<(string, string, int)>();

        public int DisposeCalls { get; private set; }
        public bool IsDisposed => DisposeCalls > 0;

        public void UpdateState(TrayIconState state)
        {
            if (state != null)
                UpdatedStates.Add(state);
        }

        public void ShowTrackNotification(string title, string message, int timeoutMs = 3000)
        {
            Notifications.Add((title, message, timeoutMs));
        }

        public void Dispose() => DisposeCalls++;

        public void RaiseRestoreWindow() => RestoreWindowRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleWindowVisibility() => ToggleWindowVisibilityRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleWindowActivation() => ToggleWindowActivationRequested?.Invoke(this, EventArgs.Empty);
        public void RaisePlayPause() => PlayPauseRequested?.Invoke(this, EventArgs.Empty);
        public void RaisePreviousTrack() => PreviousTrackRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseNextTrack() => NextTrackRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseStop() => StopRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleMute() => ToggleMuteRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleMinimizeToTray() => ToggleMinimizeToTrayRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleCloseToTray() => ToggleCloseToTrayRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleTrackNotifications() => ToggleTrackNotificationsRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseToggleGlobalHotkeys() => ToggleGlobalHotkeysRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseWindowMode(WindowViewMode mode) => WindowModeRequested?.Invoke(this, mode);
        public void RaiseExit() => ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class FakeSmtcService : ISystemMediaTransportControlsService
    {
        public event EventHandler PlayRequested;
        public event EventHandler PauseRequested;
        public event EventHandler StopRequested;
        public event EventHandler NextRequested;
        public event EventHandler PreviousRequested;
        public event EventHandler<TimeSpan> SeekRequested;

        public bool IsAttached { get; set; }
        public bool AttachResult { get; set; } = true;
        public List<IntPtr> AttachedHandles { get; } = new List<IntPtr>();
        public List<SmtcMediaState> MediaStates { get; } = new List<SmtcMediaState>();
        public List<SmtcTimelineState> TimelineStates { get; } = new List<SmtcTimelineState>();
        public SmtcMediaState LastMediaState => MediaStates.Count > 0 ? MediaStates[MediaStates.Count - 1] : null;
        public SmtcTimelineState? LastTimelineState => TimelineStates.Count > 0 ? (SmtcTimelineState?)TimelineStates[TimelineStates.Count - 1] : null;
        public int DisposeCalls { get; private set; }
        public bool IsDisposed => DisposeCalls > 0;

        public bool AttachWindow(IntPtr windowHandle)
        {
            AttachedHandles.Add(windowHandle);
            IsAttached = AttachResult;
            return AttachResult;
        }

        public void UpdateMediaState(SmtcMediaState state)
        {
            if (state != null)
                MediaStates.Add(state);
        }

        public void UpdateTimeline(SmtcTimelineState timeline)
        {
            TimelineStates.Add(timeline);
        }

        public void Dispose() => DisposeCalls++;

        public void RaisePlay() => PlayRequested?.Invoke(this, EventArgs.Empty);
        public void RaisePause() => PauseRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseStop() => StopRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseNext() => NextRequested?.Invoke(this, EventArgs.Empty);
        public void RaisePrevious() => PreviousRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseSeek(TimeSpan position) => SeekRequested?.Invoke(this, position);
    }

    internal sealed class FakeGlobalHotkeyService : IGlobalHotkeyService
    {
        public event EventHandler<GlobalHotkeyPressedEventArgs> HotkeyPressed;

        public bool IsEnabled { get; private set; }

        public GlobalHotkeyRegistrationResult LastRegistrationResult { get; private set; } =
            GlobalHotkeyRegistrationResult.Disabled;

        public List<bool> SetEnabledCalls { get; } = new List<bool>();

        public List<GlobalHotkeyBinding> SimulatedFailedBindings { get; } = new List<GlobalHotkeyBinding>();

        public int DisposeCalls { get; private set; }

        public bool IsDisposed => DisposeCalls > 0;

        public GlobalHotkeyRegistrationResult SetEnabled(bool enabled)
        {
            SetEnabledCalls.Add(enabled);
            IsEnabled = enabled;

            if (!enabled)
            {
                LastRegistrationResult = GlobalHotkeyRegistrationResult.Disabled;
                return LastRegistrationResult;
            }

            int total = GlobalHotkeyBinding.DefaultBindings.Count;
            int failedCount = Math.Min(SimulatedFailedBindings.Count, total);
            LastRegistrationResult = new GlobalHotkeyRegistrationResult(
                isEnabled: true,
                totalBindings: total,
                registeredCount: total - failedCount,
                failedBindings: SimulatedFailedBindings);
            return LastRegistrationResult;
        }

        public void RaiseHotkey(GlobalHotkeyAction action)
        {
            GlobalHotkeyBinding binding = GlobalHotkeyBinding.DefaultBindings.First(b => b.Action == action);
            HotkeyPressed?.Invoke(this, new GlobalHotkeyPressedEventArgs(binding));
        }

        public void RaiseHotkey(GlobalHotkeyBinding binding)
        {
            HotkeyPressed?.Invoke(this, new GlobalHotkeyPressedEventArgs(binding));
        }

        public void Dispose()
        {
            DisposeCalls++;
            IsEnabled = false;
            LastRegistrationResult = GlobalHotkeyRegistrationResult.Disabled;
        }
    }
}
