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
    /// Атомарное XML-хранилище настроек эквалайзера в %LocalAppData%\SimpleWinamp\equalizerSettings.xml.
    /// </summary>
    public sealed class XmlEqualizerSettingsService : IEqualizerSettingsService
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(EqualizerSettings));

        public string DefaultSettingsPath { get; }

        public XmlEqualizerSettingsService(string defaultSettingsPath = null)
        {
            DefaultSettingsPath = string.IsNullOrWhiteSpace(defaultSettingsPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SimpleWinamp",
                    "equalizerSettings.xml")
                : defaultSettingsPath;
        }

        public async Task SaveAsync(
            EqualizerSettings settings,
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultSettingsPath : filePath;
            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("Путь к файлу настроек эквалайзера не может быть пустым.", nameof(filePath));

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new ArgumentException($"Некорректный путь к файлу настроек эквалайзера: \"{targetPath}\".", nameof(filePath), ex);
            }

            EqualizerSettings normalized = (settings ?? EqualizerSettings.CreateDefault()).Normalize();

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

        public async Task<EqualizerSettingsLoadResult> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default)
        {
            string targetPath = string.IsNullOrWhiteSpace(filePath) ? DefaultSettingsPath : filePath;
            if (string.IsNullOrWhiteSpace(targetPath))
                return EqualizerSettingsLoadResult.NotFound();

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(targetPath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw new InvalidDataException($"Некорректный путь к файлу настроек эквалайзера: \"{targetPath}\".", ex);
            }

            if (!File.Exists(fullPath))
                return EqualizerSettingsLoadResult.NotFound();

            var info = new FileInfo(fullPath);
            if (info.Length == 0)
                throw new InvalidDataException($"Файл настроек эквалайзера \"{Path.GetFileName(fullPath)}\" пуст или повреждён.");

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

            EqualizerSettings loaded = Deserialize(buffer, Path.GetFileName(fullPath));
            return new EqualizerSettingsLoadResult(fileExists: true, loaded);
        }

        private static EqualizerSettings Deserialize(byte[] buffer, string fileName)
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
                        throw new InvalidDataException($"Файл \"{fileName}\" не является корректным файлом настроек эквалайзера.");

                    var loaded = Serializer.Deserialize(reader) as EqualizerSettings;
                    return (loaded ?? EqualizerSettings.CreateDefault()).Normalize();
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException)
            {
                throw new InvalidDataException(
                    $"Не удалось прочитать настройки эквалайзера \"{fileName}\": файл повреждён или имеет неверный формат XML.",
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
