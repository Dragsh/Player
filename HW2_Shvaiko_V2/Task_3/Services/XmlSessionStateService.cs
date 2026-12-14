using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Атомарное XML-хранилище состояния сессии в %LocalAppData%\SimpleWinamp\sessionState.xml.
    /// </summary>
    public sealed class XmlSessionStateService : ISessionStateService
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(SessionState));

        public string DefaultSessionPath { get; }

        public XmlSessionStateService(string defaultSessionPath = null)
        {
            DefaultSessionPath = string.IsNullOrWhiteSpace(defaultSessionPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SimpleWinamp",
                    "sessionState.xml")
                : defaultSessionPath;
        }

        public async Task SaveAsync(
            SessionState state,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultSessionPath : filePath;
            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("Путь к файлу состояния сессии не может быть пустым.", nameof(filePath));

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new ArgumentException($"Некорректный путь к файлу состояния сессии: \"{targetPath}\".", nameof(filePath), ex);
            }

            SessionState normalized = (state ?? SessionState.CreateDefault()).Normalize();

            byte[] buffer;
            using (var memoryStream = new MemoryStream())
            {
                Serializer.Serialize(memoryStream, normalized);
                buffer = memoryStream.ToArray();
            }

            string directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var fs = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    useAsync: true))
                {
                    await fs.WriteAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                    await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                ReplaceFileAtomically(tempPath, fullPath);
            }
            finally
            {
                TryDeleteTempFile(tempPath);
            }
        }

        public async Task<SessionStateLoadResult> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultSessionPath : filePath;
            if (string.IsNullOrWhiteSpace(targetPath))
                return SessionStateLoadResult.NotFound();

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new InvalidDataException($"Некорректный путь к файлу состояния сессии: \"{targetPath}\".", ex);
            }

            if (!File.Exists(fullPath))
                return SessionStateLoadResult.NotFound();

            var info = new FileInfo(fullPath);
            if (info.Length == 0)
                throw new InvalidDataException($"Файл состояния сессии \"{Path.GetFileName(fullPath)}\" пуст или повреждён.");

            byte[] buffer;
            using (var fs = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true))
            using (var memoryStream = new MemoryStream())
            {
                await fs.CopyToAsync(memoryStream, 4096, cancellationToken).ConfigureAwait(false);
                buffer = memoryStream.ToArray();
            }

            SessionState loaded = Deserialize(buffer, Path.GetFileName(fullPath));
            return new SessionStateLoadResult(fileExists: true, loaded);
        }

        private static SessionState Deserialize(byte[] buffer, string fileName)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            try
            {
                using (var memoryStream = new MemoryStream(buffer))
                using (XmlReader reader = XmlReader.Create(memoryStream, settings))
                {
                    if (!Serializer.CanDeserialize(reader))
                        throw new InvalidDataException($"Файл \"{fileName}\" не является корректным файлом состояния сессии.");

                    var loaded = Serializer.Deserialize(reader) as SessionState;
                    return (loaded ?? SessionState.CreateDefault()).Normalize();
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException)
            {
                throw new InvalidDataException(
                    $"Не удалось прочитать состояние сессии \"{fileName}\": файл повреждён или имеет неверный формат XML.",
                    ex);
            }
        }

        private static void ReplaceFileAtomically(string tempPath, string destinationPath)
        {
            if (File.Exists(destinationPath))
            {
                try
                {
                    File.Replace(tempPath, destinationPath, destinationBackupFileName: null);
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is PlatformNotSupportedException || ex is UnauthorizedAccessException)
                {
                    File.Copy(tempPath, destinationPath, overwrite: true);
                    return;
                }
            }

            File.Move(tempPath, destinationPath);
        }

        private static void TryDeleteTempFile(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
