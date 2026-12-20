using System;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Resources;
using Task_4.Models;
using Task_4.Properties;

namespace Task_4.Services
{
    /// <summary>
    /// Реализация системного трея на базе встроенного System.Windows.Forms.NotifyIcon без внешних зависимостей.
    /// </summary>
    public sealed class WinFormsTrayIconService : ITrayIconService
    {
        private static readonly Uri DefaultIconPackUri =
            new Uri("pack://application:,,,/Task_4;component/Images/songplaylist.ico", UriKind.Absolute);

        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly ToolStripMenuItem _toggleWindowItem;
        private readonly ToolStripMenuItem _playPauseItem;
        private readonly ToolStripMenuItem _previousItem;
        private readonly ToolStripMenuItem _nextItem;
        private readonly ToolStripMenuItem _stopItem;
        private readonly ToolStripMenuItem _muteItem;
        private readonly ToolStripMenuItem _minimizeToTrayItem;
        private readonly ToolStripMenuItem _closeToTrayItem;
        private readonly ToolStripMenuItem _trackNotificationsItem;
        private readonly ToolStripMenuItem _globalHotkeysItem;
        private readonly ToolStripMenuItem _windowModeItem;
        private readonly ToolStripMenuItem _modeNormalItem;
        private readonly ToolStripMenuItem _modeShadeItem;
        private readonly ToolStripMenuItem _modeCompactArtworkItem;
        private readonly ToolStripMenuItem _exitItem;
        private readonly Font _boldItemFont;
        private readonly Icon _ownedIcon;

        private bool _disposed;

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

        public WinFormsTrayIconService()
            : this(null)
        {
        }

        internal WinFormsTrayIconService(Icon customIcon)
        {
            _contextMenu = new ContextMenuStrip();

            _toggleWindowItem = new ToolStripMenuItem(Resources.TrayMenuHideToTray);
            _boldItemFont = new Font(_toggleWindowItem.Font, System.Drawing.FontStyle.Bold);
            _toggleWindowItem.Font = _boldItemFont;
            _toggleWindowItem.Click += (s, e) => ToggleWindowVisibilityRequested?.Invoke(this, EventArgs.Empty);

            _playPauseItem = new ToolStripMenuItem(Resources.TrayMenuPlay);
            _playPauseItem.Click += (s, e) => PlayPauseRequested?.Invoke(this, EventArgs.Empty);

            _previousItem = new ToolStripMenuItem(Resources.TrayMenuPrevious);
            _previousItem.Click += (s, e) => PreviousTrackRequested?.Invoke(this, EventArgs.Empty);

            _nextItem = new ToolStripMenuItem(Resources.TrayMenuNext);
            _nextItem.Click += (s, e) => NextTrackRequested?.Invoke(this, EventArgs.Empty);

            _stopItem = new ToolStripMenuItem(Resources.TrayMenuStop);
            _stopItem.Click += (s, e) => StopRequested?.Invoke(this, EventArgs.Empty);

            _muteItem = new ToolStripMenuItem(Resources.TrayMenuMute);
            _muteItem.Click += (s, e) => ToggleMuteRequested?.Invoke(this, EventArgs.Empty);

            _minimizeToTrayItem = new ToolStripMenuItem(Resources.TrayMenuMinimizeToTray);
            _minimizeToTrayItem.Click += (s, e) => ToggleMinimizeToTrayRequested?.Invoke(this, EventArgs.Empty);

            _closeToTrayItem = new ToolStripMenuItem("Сворачивать в трей при закрытии");
            _closeToTrayItem.Click += (s, e) => ToggleCloseToTrayRequested?.Invoke(this, EventArgs.Empty);

            _trackNotificationsItem = new ToolStripMenuItem(Resources.TrayMenuTrackNotifications);
            _trackNotificationsItem.Click += (s, e) => ToggleTrackNotificationsRequested?.Invoke(this, EventArgs.Empty);

            _globalHotkeysItem = new ToolStripMenuItem(Resources.TrayMenuGlobalHotkeys);
            _globalHotkeysItem.Click += (s, e) => ToggleGlobalHotkeysRequested?.Invoke(this, EventArgs.Empty);

            _modeNormalItem = new ToolStripMenuItem("Обычный режим");
            _modeNormalItem.Click += (s, e) => WindowModeRequested?.Invoke(this, WindowViewMode.Normal);
            _modeShadeItem = new ToolStripMenuItem("Шторка (Shade)");
            _modeShadeItem.Click += (s, e) => WindowModeRequested?.Invoke(this, WindowViewMode.Shade);
            _modeCompactArtworkItem = new ToolStripMenuItem("Мини-плеер (обложка)");
            _modeCompactArtworkItem.Click += (s, e) => WindowModeRequested?.Invoke(this, WindowViewMode.CompactArtwork);

            _windowModeItem = new ToolStripMenuItem("Режим окна");
            _windowModeItem.DropDownItems.Add(_modeNormalItem);
            _windowModeItem.DropDownItems.Add(_modeShadeItem);
            _windowModeItem.DropDownItems.Add(_modeCompactArtworkItem);

            _exitItem = new ToolStripMenuItem(Resources.TrayMenuExit);
            _exitItem.Click += (s, e) => ExitRequested?.Invoke(this, EventArgs.Empty);

            _contextMenu.Items.Add(_toggleWindowItem);
            _contextMenu.Items.Add(_windowModeItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_playPauseItem);
            _contextMenu.Items.Add(_previousItem);
            _contextMenu.Items.Add(_nextItem);
            _contextMenu.Items.Add(_stopItem);
            _contextMenu.Items.Add(_muteItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_minimizeToTrayItem);
            _contextMenu.Items.Add(_closeToTrayItem);
            _contextMenu.Items.Add(_trackNotificationsItem);
            _contextMenu.Items.Add(_globalHotkeysItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_exitItem);

            if (customIcon != null)
            {
                _ownedIcon = (Icon)customIcon.Clone();
            }
            else
            {
                _ownedIcon = TryLoadAppIcon();
            }

            _notifyIcon = new NotifyIcon
            {
                Icon = _ownedIcon ?? SystemIcons.Application,
                Text = TrayIconState.TruncateToolTip(Resources.AppTitle),
                ContextMenuStrip = _contextMenu,
                Visible = false
            };

            _notifyIcon.MouseClick += NotifyIcon_MouseClick;
            _notifyIcon.MouseDoubleClick += NotifyIcon_MouseDoubleClick;
            _notifyIcon.BalloonTipClicked += NotifyIcon_BalloonTipClicked;
        }

        public bool IsIconVisible => !_disposed && _notifyIcon.Visible;

        public string CurrentToolTip => _disposed ? string.Empty : _notifyIcon.Text;

        public void UpdateState(TrayIconState state)
        {
            if (_disposed || state == null)
                return;

            _notifyIcon.Text = TrayIconState.TruncateToolTip(state.ToolTipText);
            _toggleWindowItem.Text = state.IsWindowHiddenToTray
                ? Resources.TrayMenuShowWindow
                : Resources.TrayMenuHideToTray;

            _playPauseItem.Text = state.IsPlaying ? Resources.TrayMenuPause : Resources.TrayMenuPlay;
            _playPauseItem.Enabled = state.HasTracks;
            _previousItem.Enabled = state.HasTracks;
            _nextItem.Enabled = state.HasTracks;
            _stopItem.Enabled = state.IsPlaying || state.HasCurrentTrack;

            _muteItem.Checked = state.IsMuted;
            _minimizeToTrayItem.Checked = state.MinimizeToTrayEnabled;
            _closeToTrayItem.Checked = state.CloseToTrayEnabled;
            _trackNotificationsItem.Checked = state.TrackNotificationsEnabled;
            _globalHotkeysItem.Checked = state.GlobalHotkeysEnabled;

            _modeNormalItem.Checked = state.WindowMode == WindowViewMode.Normal;
            _modeShadeItem.Checked = state.WindowMode == WindowViewMode.Shade;
            _modeCompactArtworkItem.Checked = state.WindowMode == WindowViewMode.CompactArtwork;

            _notifyIcon.Visible = state.IsVisible;
        }

        public void ShowTrackNotification(string title, string message, int timeoutMs = 3000)
        {
            if (_disposed || !_notifyIcon.Visible || string.IsNullOrWhiteSpace(message))
                return;

            string safeTitle = string.IsNullOrWhiteSpace(title)
                ? Resources.TrayNotificationNowPlayingTitle
                : title.Trim();
            int safeTimeout = timeoutMs > 0 ? timeoutMs : 3000;

            try
            {
                _notifyIcon.ShowBalloonTip(safeTimeout, safeTitle, message.Trim(), ToolTipIcon.Info);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            _notifyIcon.MouseClick -= NotifyIcon_MouseClick;
            _notifyIcon.MouseDoubleClick -= NotifyIcon_MouseDoubleClick;
            _notifyIcon.BalloonTipClicked -= NotifyIcon_BalloonTipClicked;

            try
            {
                _notifyIcon.Visible = false;
            }
            catch (ObjectDisposedException)
            {
            }

            _notifyIcon.ContextMenuStrip = null;
            _notifyIcon.Dispose();
            _contextMenu.Dispose();
            _boldItemFont.Dispose();
            _ownedIcon?.Dispose();
        }

        private void NotifyIcon_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                ToggleWindowActivationRequested?.Invoke(this, EventArgs.Empty);
        }

        private void NotifyIcon_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                RestoreWindowRequested?.Invoke(this, EventArgs.Empty);
        }

        private void NotifyIcon_BalloonTipClicked(object sender, EventArgs e)
        {
            RestoreWindowRequested?.Invoke(this, EventArgs.Empty);
        }

        private static Icon TryLoadAppIcon()
        {
            try
            {
                if (System.Windows.Application.Current == null)
                    return null;

                StreamResourceInfo streamInfo = System.Windows.Application.GetResourceStream(DefaultIconPackUri);
                if (streamInfo?.Stream == null)
                    return null;

                using (streamInfo.Stream)
                {
                    return new Icon(streamInfo.Stream);
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
