using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Task_4.Models;
using Windows.Media;
using Windows.Storage.Streams;
using WinRT;

namespace Task_4.Services
{
    /// <summary>
    /// Нативная реализация Windows 10/11 System Media Transport Controls (SMTC)
    /// через WinRT-проекцию SDK и COM-фабрику ISystemMediaTransportControlsInterop (без сторонних NuGet).
    /// При недоступности системного сервиса безопасно работает в режиме no-op.
    /// </summary>
    public sealed class WindowsSmtcService : ISystemMediaTransportControlsService
    {
        private const string SmtcActivatableClassId = "Windows.Media.SystemMediaTransportControls";
        private static readonly Guid IidSmtcInterop = new Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
        private static readonly Guid IidSmtc = new Guid("99fa3ff4-1742-42a6-902e-087d41f965ec");
        private const int GetForWindowVtableSlot = 6;
        private const long TimelineThrottleMs = 1000;

        private readonly Dispatcher _dispatcher;
        private readonly IErrorLogService _errorLog;
        private readonly Stopwatch _timelineThrottleWatch = new Stopwatch();

        private SystemMediaTransportControls _smtc;
        private SmtcMediaState _lastMediaState;
        private SmtcTimelineState? _lastTimelineState;
        private string _lastAppliedThumbnailKey;
        private InMemoryRandomAccessStream _currentThumbnailStream;
        private int _thumbnailVersion;
        private bool _disposed;

        public event EventHandler PlayRequested;
        public event EventHandler PauseRequested;
        public event EventHandler StopRequested;
        public event EventHandler NextRequested;
        public event EventHandler PreviousRequested;
        public event EventHandler<TimeSpan> SeekRequested;

        public bool IsAttached => !_disposed && _smtc != null;

        public WindowsSmtcService(Dispatcher dispatcher = null, IErrorLogService errorLog = null)
        {
            _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
            _errorLog = errorLog;
        }

        public bool AttachWindow(IntPtr windowHandle)
        {
            if (_disposed || windowHandle == IntPtr.Zero)
                return false;

            if (_smtc != null)
                return true;

            try
            {
                SystemMediaTransportControls smtc = TryGetForWindow(windowHandle);
                if (smtc == null)
                    return false;

                smtc.ButtonPressed += Smtc_ButtonPressed;
                smtc.PlaybackPositionChangeRequested += Smtc_PlaybackPositionChangeRequested;
                smtc.IsEnabled = true;

                _smtc = smtc;

                if (_lastMediaState != null)
                    ApplyMediaStateInternal(_lastMediaState);

                if (_lastTimelineState.HasValue)
                    ApplyTimelineInternal(_lastTimelineState.Value);

                return true;
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("SMTC", "Не удалось инициализировать Windows System Media Transport Controls.", ex);
                return false;
            }
        }

        public void UpdateMediaState(SmtcMediaState state)
        {
            if (_disposed)
                return;

            SmtcMediaState effective = state ?? SmtcMediaState.Closed;
            _lastMediaState = effective;

            if (_smtc == null)
                return;

            ApplyMediaStateInternal(effective);
        }

        public void UpdateTimeline(SmtcTimelineState timeline)
        {
            if (_disposed)
                return;

            _lastTimelineState = timeline;

            if (_smtc == null)
                return;

            if (!timeline.ForceUpdate &&
                _timelineThrottleWatch.IsRunning &&
                _timelineThrottleWatch.ElapsedMilliseconds < TimelineThrottleMs)
            {
                return;
            }

            ApplyTimelineInternal(timeline);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Interlocked.Increment(ref _thumbnailVersion);

            SystemMediaTransportControls smtc = _smtc;
            _smtc = null;

            if (smtc != null)
            {
                try
                {
                    smtc.ButtonPressed -= Smtc_ButtonPressed;
                    smtc.PlaybackPositionChangeRequested -= Smtc_PlaybackPositionChangeRequested;
                    smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                    smtc.IsEnabled = false;
                    smtc.DisplayUpdater.ClearAll();
                    smtc.DisplayUpdater.Update();
                }
                catch
                {
                }
            }

            DisposeCurrentThumbnailStream();
        }

        private void ApplyMediaStateInternal(SmtcMediaState state)
        {
            SystemMediaTransportControls smtc = _smtc;
            if (_disposed || smtc == null)
                return;

            try
            {
                smtc.IsEnabled = state.HasTracks || state.HasCurrentTrack;
                smtc.IsPlayEnabled = state.HasTracks;
                smtc.IsPauseEnabled = state.HasCurrentTrack && state.PlaybackState == PlaybackState.Playing;
                smtc.IsStopEnabled = state.HasCurrentTrack;
                smtc.IsNextEnabled = state.CanGoNext;
                smtc.IsPreviousEnabled = state.CanGoPrevious;
                smtc.IsFastForwardEnabled = false;
                smtc.IsRewindEnabled = false;

                if (!state.HasCurrentTrack)
                {
                    smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                }
                else
                {
                    switch (state.PlaybackState)
                    {
                        case PlaybackState.Playing:
                            smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
                            break;
                        case PlaybackState.Paused:
                            smtc.PlaybackStatus = MediaPlaybackStatus.Paused;
                            break;
                        default:
                            smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                            break;
                    }
                }

                SystemMediaTransportControlsDisplayUpdater updater = smtc.DisplayUpdater;
                if (!state.HasCurrentTrack)
                {
                    Interlocked.Increment(ref _thumbnailVersion);
                    _lastAppliedThumbnailKey = null;
                    updater.ClearAll();
                    updater.Update();
                    DisposeCurrentThumbnailStream();
                    return;
                }

                updater.Type = MediaPlaybackType.Music;
                updater.MusicProperties.Title = state.Title;
                updater.MusicProperties.Artist = state.Artist;
                updater.MusicProperties.AlbumTitle = state.AlbumTitle;
                updater.MusicProperties.Genres.Clear();
                foreach (string genre in state.Genres)
                    updater.MusicProperties.Genres.Add(genre);

                string desiredThumbnailKey = state.HasCoverArt ? state.CoverArtKey : string.Empty;
                if (!string.Equals(_lastAppliedThumbnailKey, desiredThumbnailKey, StringComparison.Ordinal))
                {
                    if (!state.HasCoverArt)
                    {
                        Interlocked.Increment(ref _thumbnailVersion);
                        _lastAppliedThumbnailKey = string.Empty;
                        updater.Thumbnail = null;
                        updater.Update();
                        DisposeCurrentThumbnailStream();
                    }
                    else
                    {
                        updater.Update();
                        int version = Interlocked.Increment(ref _thumbnailVersion);
                        _ = UpdateThumbnailAsync(smtc, state.CoverArtBytes, desiredThumbnailKey, version);
                    }
                }
                else
                {
                    updater.Update();
                }
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("SMTC", "Ошибка обновления состояния Windows SMTC.", ex);
            }
        }

        private async Task UpdateThumbnailAsync(
            SystemMediaTransportControls smtc,
            byte[] coverBytes,
            string coverKey,
            int version)
        {
            InMemoryRandomAccessStream stream = null;
            try
            {
                stream = new InMemoryRandomAccessStream();
                using (Stream managedOut = stream.AsStreamForWrite())
                {
                    await managedOut.WriteAsync(coverBytes, 0, coverBytes.Length).ConfigureAwait(false);
                    await managedOut.FlushAsync().ConfigureAwait(false);
                }

                stream.Seek(0);

                if (_disposed || version != Volatile.Read(ref _thumbnailVersion) || !ReferenceEquals(_smtc, smtc))
                {
                    stream.Dispose();
                    return;
                }

                RandomAccessStreamReference streamRef = RandomAccessStreamReference.CreateFromStream(stream);
                MarshalToUi(() =>
                {
                    if (_disposed || version != Volatile.Read(ref _thumbnailVersion) || !ReferenceEquals(_smtc, smtc))
                    {
                        stream.Dispose();
                        return;
                    }

                    try
                    {
                        InMemoryRandomAccessStream previous = _currentThumbnailStream;
                        _currentThumbnailStream = stream;
                        _lastAppliedThumbnailKey = coverKey;

                        smtc.DisplayUpdater.Thumbnail = streamRef;
                        smtc.DisplayUpdater.Update();

                        previous?.Dispose();
                    }
                    catch
                    {
                        stream.Dispose();
                    }
                });
            }
            catch
            {
                stream?.Dispose();
            }
        }

        private void ApplyTimelineInternal(SmtcTimelineState timeline)
        {
            SystemMediaTransportControls smtc = _smtc;
            if (_disposed || smtc == null)
                return;

            try
            {
                var props = new SystemMediaTransportControlsTimelineProperties
                {
                    StartTime = TimeSpan.Zero,
                    MinSeekTime = TimeSpan.Zero,
                    Position = timeline.Position,
                    MaxSeekTime = timeline.Duration,
                    EndTime = timeline.Duration
                };
                smtc.UpdateTimelineProperties(props);
                _timelineThrottleWatch.Restart();
            }
            catch
            {
            }
        }

        private void Smtc_ButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
        {
            if (_disposed)
                return;

            SystemMediaTransportControlsButton button = args.Button;
            MarshalToUi(() =>
            {
                if (_disposed)
                    return;

                switch (button)
                {
                    case SystemMediaTransportControlsButton.Play:
                        PlayRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case SystemMediaTransportControlsButton.Pause:
                        PauseRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case SystemMediaTransportControlsButton.Stop:
                        StopRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case SystemMediaTransportControlsButton.Next:
                        NextRequested?.Invoke(this, EventArgs.Empty);
                        break;
                    case SystemMediaTransportControlsButton.Previous:
                        PreviousRequested?.Invoke(this, EventArgs.Empty);
                        break;
                }
            });
        }

        private void Smtc_PlaybackPositionChangeRequested(
            SystemMediaTransportControls sender,
            PlaybackPositionChangeRequestedEventArgs args)
        {
            if (_disposed)
                return;

            TimeSpan requestedPosition = args.RequestedPlaybackPosition;
            MarshalToUi(() =>
            {
                if (!_disposed)
                    SeekRequested?.Invoke(this, requestedPosition);
            });
        }

        private void MarshalToUi(Action action)
        {
            if (action == null)
                return;

            if (_dispatcher != null && !_dispatcher.CheckAccess())
            {
                if (_dispatcher.HasShutdownStarted)
                    return;

                _dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }

        private void DisposeCurrentThumbnailStream()
        {
            InMemoryRandomAccessStream previous = _currentThumbnailStream;
            _currentThumbnailStream = null;
            try
            {
                previous?.Dispose();
            }
            catch
            {
            }
        }

        private static SystemMediaTransportControls TryGetForWindow(IntPtr hwnd)
        {
            IntPtr hstring = IntPtr.Zero;
            IntPtr factoryPtr = IntPtr.Zero;
            IntPtr smtcPtr = IntPtr.Zero;

            try
            {
                int hrStr = WindowsCreateString(SmtcActivatableClassId, SmtcActivatableClassId.Length, out hstring);
                if (hrStr < 0 || hstring == IntPtr.Zero)
                    return null;

                Guid interopIid = IidSmtcInterop;
                int hrFactory = RoGetActivationFactory(hstring, ref interopIid, out factoryPtr);
                if (hrFactory < 0 || factoryPtr == IntPtr.Zero)
                    return null;

                IntPtr vtable = Marshal.ReadIntPtr(factoryPtr);
                IntPtr methodPtr = Marshal.ReadIntPtr(vtable, GetForWindowVtableSlot * IntPtr.Size);
                var getForWindow = Marshal.GetDelegateForFunctionPointer<GetForWindowDelegate>(methodPtr);

                Guid smtcIid = IidSmtc;
                int hrSmtc = getForWindow(factoryPtr, hwnd, ref smtcIid, out smtcPtr);
                if (hrSmtc < 0 || smtcPtr == IntPtr.Zero)
                    return null;

                return MarshalInterface<SystemMediaTransportControls>.FromAbi(smtcPtr);
            }
            finally
            {
                if (smtcPtr != IntPtr.Zero)
                    Marshal.Release(smtcPtr);

                if (factoryPtr != IntPtr.Zero)
                    Marshal.Release(factoryPtr);

                if (hstring != IntPtr.Zero)
                    WindowsDeleteString(hstring);
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetForWindowDelegate(
            IntPtr thisPtr,
            IntPtr appWindow,
            ref Guid riid,
            out IntPtr mediaTransportControl);

        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(
            string sourceString,
            int length,
            out IntPtr hstring);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll")]
        private static extern int RoGetActivationFactory(
            IntPtr activatableClassId,
            ref Guid iid,
            out IntPtr factory);
    }
}
