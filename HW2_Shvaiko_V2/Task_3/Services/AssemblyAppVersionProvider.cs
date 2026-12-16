using System;
using System.Reflection;

namespace Task_3.Services
{
    /// <summary>
    /// Читает отображаемую SemVer-версию приложения из атрибутов сборки
    /// (<see cref="AssemblyInformationalVersionAttribute"/> с безопасным фолбэком).
    /// </summary>
    public sealed class AssemblyAppVersionProvider : IAppVersionProvider
    {
        public AssemblyAppVersionProvider(Assembly assembly = null)
        {
            DisplayVersion = ResolveDisplayVersion(assembly ?? typeof(AssemblyAppVersionProvider).Assembly);
        }

        public string DisplayVersion { get; }

        public static string ResolveDisplayVersion(Assembly assembly)
        {
            if (assembly == null)
                return string.Empty;

            string informationalVersion = assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            string fileVersion = assembly
                .GetCustomAttribute<AssemblyFileVersionAttribute>()
                ?.Version;
            Version assemblyVersion = assembly.GetName().Version;

            return ResolveDisplayVersion(informationalVersion, fileVersion, assemblyVersion);
        }

        public static string ResolveDisplayVersion(
            string informationalVersion,
            string fileVersion,
            Version assemblyVersion)
        {
            string normalizedInfo = NormalizeVersionString(informationalVersion);
            if (!string.IsNullOrEmpty(normalizedInfo))
                return normalizedInfo;

            string normalizedFile = NormalizeVersionString(fileVersion);
            if (!string.IsNullOrEmpty(normalizedFile))
                return normalizedFile;

            return FormatNumericVersion(assemblyVersion);
        }

        public static string NormalizeVersionString(string rawVersion)
        {
            if (string.IsNullOrWhiteSpace(rawVersion))
                return string.Empty;

            string value = rawVersion.Trim();

            int buildMetadataIndex = value.IndexOf('+');
            if (buildMetadataIndex >= 0)
                value = value.Substring(0, buildMetadataIndex).Trim();

            if (value.Length >= 2 &&
                (value[0] == 'v' || value[0] == 'V') &&
                char.IsDigit(value[1]))
            {
                value = value.Substring(1);
            }

            return value;
        }

        private static string FormatNumericVersion(Version version)
        {
            if (version == null)
                return string.Empty;

            if (version.Build >= 0)
                return string.Format("{0}.{1}.{2}", version.Major, version.Minor, version.Build);

            return string.Format("{0}.{1}.0", version.Major, version.Minor);
        }
    }
}
