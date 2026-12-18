using System;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Контракт управления иконкой в области уведомлений Windows (системный трей), её контекстным меню и всплывающими уведомлениями.
    /// </summary>
    public interface ITrayIconService : IDisposable
    {
        event EventHandler RestoreWindowRequested;
        event EventHandler ToggleWindowVisibilityRequested;
        event EventHandler PlayPauseRequested;
        event EventHandler PreviousTrackRequested;
        event EventHandler NextTrackRequested;
        event EventHandler StopRequested;
        event EventHandler ToggleMuteRequested;
        event EventHandler ToggleMinimizeToTrayRequested;
        event EventHandler ToggleTrackNotificationsRequested;
        event EventHandler ToggleGlobalHotkeysRequested;
        event EventHandler ExitRequested;

        void UpdateState(TrayIconState state);

        void ShowTrackNotification(string title, string message, int timeoutMs = 3000);
    }
}
