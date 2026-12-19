using System;
using System.IO;

namespace Task_4.Services
{
    /// <summary>
    /// Гибридный резолвер каталогов пользовательских данных и логов, совместимый с Single-File публикацией.
    /// Использует <see cref="AppContext.BaseDirectory"/> (без обращения к Assembly.Location):
    /// если рядом с исполняемым файлом существует папка "data" или файл-маркер "portable.mode",
    /// данные сохраняются портативно в "&lt;BaseDirectory&gt;\data"; иначе — в "%LocalAppData%\SimpleWinamp".
    /// </summary>
    public static class AppDataPathResolver
    {
        public const string PortableDataFolderName = "data";
        public const string PortableMarkerFileName = "portable.mode";
        public const string DefaultAppFolderName = "SimpleWinamp";
        public const string LogsFolderName = "logs";

        public static bool IsPortableMode(string baseDirectory = null)
        {
            string effectiveBase = ResolveBaseDirectory(baseDirectory);
            if (string.IsNullOrWhiteSpace(effectiveBase))
                return false;

            try
            {
                string portableDataDir = Path.Combine(effectiveBase, PortableDataFolderName);
                string markerFile = Path.Combine(effectiveBase, PortableMarkerFileName);
                return Directory.Exists(portableDataDir) || File.Exists(markerFile);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is IOException)
            {
                return false;
            }
        }

        public static string ResolveDataDirectory(string baseDirectory = null, string localAppDataDirectory = null)
        {
            string effectiveBase = ResolveBaseDirectory(baseDirectory);
            if (IsPortableMode(effectiveBase))
                return Path.Combine(effectiveBase, PortableDataFolderName);

            string effectiveLocalAppData = string.IsNullOrWhiteSpace(localAppDataDirectory)
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : localAppDataDirectory;

            return Path.Combine(effectiveLocalAppData, DefaultAppFolderName);
        }

        public static string ResolveDataFilePath(
            string fileName,
            string baseDirectory = null,
            string localAppDataDirectory = null)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("Имя файла данных не может быть пустым.", nameof(fileName));

            return Path.Combine(ResolveDataDirectory(baseDirectory, localAppDataDirectory), fileName);
        }

        public static string ResolveLogsDirectory(string baseDirectory = null, string localAppDataDirectory = null)
        {
            return Path.Combine(ResolveDataDirectory(baseDirectory, localAppDataDirectory), LogsFolderName);
        }

        private static string ResolveBaseDirectory(string baseDirectory)
        {
            return string.IsNullOrWhiteSpace(baseDirectory)
                ? AppContext.BaseDirectory
                : baseDirectory;
        }
    }
}
