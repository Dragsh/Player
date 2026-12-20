using System;
using System.Text;
using Task_4.Properties;

namespace Task_4.Models
{
    /// <summary>
    /// Неизменяемый снимок состояния приложения для синхронизации иконки и контекстного меню системного трея.
    /// </summary>
    public sealed class TrayIconState
    {
        /// <summary>
        /// Жёсткое ограничение длины подсказки System.Windows.Forms.NotifyIcon.Text в Windows (63 символа).
        /// </summary>
        public const int MaxToolTipLength = 63;

        public TrayIconState(
            bool isVisible,
            string toolTipText,
            bool isWindowHiddenToTray,
            bool isPlaying,
            bool hasTracks,
            bool hasCurrentTrack,
            bool isMuted,
            bool minimizeToTrayEnabled,
            bool trackNotificationsEnabled,
            bool globalHotkeysEnabled = false,
            bool closeToTrayEnabled = false,
            WindowViewMode windowMode = WindowViewMode.Normal)
        {
            IsVisible = isVisible;
            ToolTipText = TruncateToolTip(toolTipText);
            IsWindowHiddenToTray = isWindowHiddenToTray;
            IsPlaying = isPlaying;
            HasTracks = hasTracks;
            HasCurrentTrack = hasCurrentTrack;
            IsMuted = isMuted;
            MinimizeToTrayEnabled = minimizeToTrayEnabled;
            TrackNotificationsEnabled = trackNotificationsEnabled;
            GlobalHotkeysEnabled = globalHotkeysEnabled;
            CloseToTrayEnabled = closeToTrayEnabled;
            WindowMode = Enum.IsDefined(typeof(WindowViewMode), windowMode) ? windowMode : WindowViewMode.Normal;
        }

        public bool IsVisible { get; }

        public string ToolTipText { get; }

        public bool IsWindowHiddenToTray { get; }

        public bool IsPlaying { get; }

        public bool HasTracks { get; }

        public bool HasCurrentTrack { get; }

        public bool IsMuted { get; }

        public bool MinimizeToTrayEnabled { get; }

        public bool TrackNotificationsEnabled { get; }

        public bool GlobalHotkeysEnabled { get; }

        public bool CloseToTrayEnabled { get; }

        public WindowViewMode WindowMode { get; }

        public static string TruncateToolTip(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Resources.AppTitle;

            string trimmed = text.Trim();
            if (trimmed.Length <= MaxToolTipLength)
                return trimmed;

            return trimmed.Substring(0, MaxToolTipLength - 1).TrimEnd() + "…";
        }

        public static string FormatToolTip(string appTitle, TrackItem currentTrack, PlaybackState playbackState)
        {
            string baseTitle = string.IsNullOrWhiteSpace(appTitle) ? Resources.AppTitle : appTitle.Trim();
            if (currentTrack == null || string.IsNullOrWhiteSpace(currentTrack.DisplayTitle))
                return TruncateToolTip(baseTitle);

            string statePrefix;
            switch (playbackState)
            {
                case PlaybackState.Playing:
                    statePrefix = "▶ ";
                    break;
                case PlaybackState.Paused:
                    statePrefix = "⏸ ";
                    break;
                default:
                    statePrefix = string.Empty;
                    break;
            }

            return TruncateToolTip($"{baseTitle} — {statePrefix}{currentTrack.DisplayTitle}");
        }

        public static string FormatTrackNotificationBody(TrackItem track)
        {
            if (track == null)
                return string.Empty;

            var sb = new StringBuilder();
            string headline = !string.IsNullOrWhiteSpace(track.DisplayTitle)
                ? track.DisplayTitle.Trim()
                : Resources.DefaultTrackInfo;
            sb.Append(headline);

            string album = (track.Album ?? string.Empty).Trim();
            string duration = (track.Duration ?? string.Empty).Trim();

            if (!string.IsNullOrWhiteSpace(album) && !string.IsNullOrWhiteSpace(duration))
            {
                sb.AppendLine();
                sb.Append($"{album} ({duration})");
            }
            else if (!string.IsNullOrWhiteSpace(album))
            {
                sb.AppendLine();
                sb.Append(album);
            }
            else if (!string.IsNullOrWhiteSpace(duration))
            {
                sb.AppendLine();
                sb.Append(duration);
            }

            return sb.ToString();
        }
    }
}
