using System.Threading;
using System.Threading.Tasks;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Результат загрузки сохранённой сессии воспроизведения.
    /// </summary>
    public sealed class SessionStateLoadResult
    {
        public bool FileExists { get; }
        public SessionState State { get; }

        public SessionStateLoadResult(bool fileExists, SessionState state)
        {
            FileExists = fileExists;
            State = (state ?? SessionState.CreateDefault()).Normalize();
        }

        public static SessionStateLoadResult NotFound() =>
            new SessionStateLoadResult(fileExists: false, SessionState.CreateDefault());
    }

    /// <summary>
    /// Абстракция сохранения и загрузки состояния сессии плеера между запусками.
    /// </summary>
    public interface ISessionStateService
    {
        string DefaultSessionPath { get; }

        Task SaveAsync(
            SessionState state,
            string filePath = null,
            CancellationToken cancellationToken = default);

        Task<SessionStateLoadResult> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default);
    }
}
