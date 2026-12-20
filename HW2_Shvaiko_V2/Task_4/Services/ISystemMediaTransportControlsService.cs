using System;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Контракт интеграции с Windows System Media Transport Controls (SMTC):
    /// отображение метаданных, обложки, статуса, шкалы времени и обработка системных кнопок управления.
    /// </summary>
    public interface ISystemMediaTransportControlsService : IDisposable
    {
        event EventHandler PlayRequested;
        event EventHandler PauseRequested;
        event EventHandler StopRequested;
        event EventHandler NextRequested;
        event EventHandler PreviousRequested;
        event EventHandler<TimeSpan> SeekRequested;

        bool IsAttached { get; }

        /// <summary>
        /// Привязывает SMTC к дескриптору окна WPF (вызывается из SourceInitialized).
        /// </summary>
        bool AttachWindow(IntPtr windowHandle);

        void UpdateMediaState(SmtcMediaState state);

        void UpdateTimeline(SmtcTimelineState timeline);
    }
}
