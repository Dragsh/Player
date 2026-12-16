using System;

namespace Task_3.Services
{
    /// <summary>
    /// Контракт опционального диагностического логирования ошибок воспроизведения и файлового I/O.
    /// </summary>
    public interface IErrorLogService
    {
        string LogDirectoryPath { get; }

        bool IsEnabled { get; set; }

        void LogError(string category, string message, Exception exception = null);
    }
}
