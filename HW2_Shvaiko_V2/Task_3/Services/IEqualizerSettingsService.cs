using System.Threading;
using System.Threading.Tasks;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Результат загрузки настроек эквалайзера.
    /// </summary>
    public sealed class EqualizerSettingsLoadResult
    {
        public bool FileExists { get; }
        public EqualizerSettings Settings { get; }

        public EqualizerSettingsLoadResult(bool fileExists, EqualizerSettings settings)
        {
            FileExists = fileExists;
            Settings = (settings ?? EqualizerSettings.CreateDefault()).Normalize();
        }

        public static EqualizerSettingsLoadResult NotFound() =>
            new EqualizerSettingsLoadResult(fileExists: false, EqualizerSettings.CreateDefault());
    }

    /// <summary>
    /// Абстракция сохранения и загрузки настроек эквалайзера между запусками.
    /// </summary>
    public interface IEqualizerSettingsService
    {
        string DefaultSettingsPath { get; }

        Task SaveAsync(
            EqualizerSettings settings,
            string filePath = null,
            CancellationToken cancellationToken = default);

        Task<EqualizerSettingsLoadResult> LoadAsync(
            string filePath = null,
            CancellationToken cancellationToken = default);
    }
}
