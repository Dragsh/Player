namespace Task_3.Services
{
    /// <summary>
    /// Поставщик отображаемой версии сборки приложения (SemVer 2.0.0).
    /// </summary>
    public interface IAppVersionProvider
    {
        /// <summary>
        /// Возвращает нормализованную строку версии без префикса "v" и без build-метаданных
        /// (например, "0.4.0-beta.1"), либо пустую строку, если версия недоступна.
        /// </summary>
        string DisplayVersion { get; }
    }
}
