using System;
using System.IO;
using System.Text;

namespace Task_3.Services
{
    /// <summary>
    /// Файловый логгер ошибок в %LocalAppData%\SimpleWinamp\logs\simplewinamp-YYYY-MM-DD.log.
    /// Потокобезопасен, поддерживает отключение и никогда не пробрасывает ошибки записи наружу.
    /// </summary>
    public sealed class FileErrorLogService : IErrorLogService
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private readonly object _writeLock = new object();
        private readonly Func<DateTime> _clock;

        public string LogDirectoryPath { get; }

        public bool IsEnabled { get; set; } = true;

        public FileErrorLogService(string logDirectoryPath = null, Func<DateTime> clock = null, bool isEnabled = true)
        {
            LogDirectoryPath = string.IsNullOrWhiteSpace(logDirectoryPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SimpleWinamp",
                    "logs")
                : logDirectoryPath;
            _clock = clock ?? (() => DateTime.Now);
            IsEnabled = isEnabled;
        }

        public void LogError(string category, string message, Exception exception = null)
        {
            if (!IsEnabled || string.IsNullOrWhiteSpace(LogDirectoryPath))
                return;

            string safeCategory = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
            string safeMessage = string.IsNullOrWhiteSpace(message)
                ? (exception != null ? exception.Message : "(без описания)")
                : message.Trim();

            DateTime timestamp = _clock();
            string entry = FormatEntry(timestamp, safeCategory, safeMessage, exception);

            try
            {
                string fullDirectory = Path.GetFullPath(LogDirectoryPath);
                string fileName = $"simplewinamp-{timestamp:yyyy-MM-dd}.log";
                string filePath = Path.Combine(fullDirectory, fileName);

                lock (_writeLock)
                {
                    if (!Directory.Exists(fullDirectory))
                        Directory.CreateDirectory(fullDirectory);

                    File.AppendAllText(filePath, entry, Utf8NoBom);
                }
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is UnauthorizedAccessException ||
                ex is ArgumentException ||
                ex is NotSupportedException ||
                ex is PathTooLongException)
            {
                // Ошибка диагностического логирования не должна нарушать работу плеера.
            }
        }

        private static string FormatEntry(DateTime timestamp, string category, string message, Exception exception)
        {
            var sb = new StringBuilder(256);
            sb.Append('[')
              .Append(timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff"))
              .Append("] [ERROR] [")
              .Append(category)
              .Append("] ")
              .AppendLine(message);

            if (exception != null)
            {
                sb.Append("  Exception: ")
                  .Append(exception.GetType().FullName)
                  .Append(": ")
                  .AppendLine(exception.Message);

                if (!string.IsNullOrWhiteSpace(exception.StackTrace))
                    sb.AppendLine(exception.StackTrace);
            }

            return sb.ToString();
        }
    }
}
