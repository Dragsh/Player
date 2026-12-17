using System;
using System.Windows;
using Task_3.Models;

namespace Task_3.Views
{
    /// <summary>
    /// Динамическое переключение словарей ресурсов светлой и тёмной темы Winamp.
    /// </summary>
    public static class ThemeManager
    {
        public const string LightThemeUriString = "/Task_3;component/Themes/LightTheme.xaml";
        public const string DarkThemeUriString = "/Task_3;component/Themes/DarkWinampTheme.xaml";

        public static Uri GetThemeUri(AppTheme theme) =>
            new Uri(theme == AppTheme.Dark ? DarkThemeUriString : LightThemeUriString, UriKind.Relative);

        public static void ApplyTheme(AppTheme theme, ResourceDictionary fallbackDictionary = null)
        {
            ResourceDictionary target = Application.Current?.Resources ?? fallbackDictionary;
            if (target == null)
                return;

            ApplyThemeToDictionary(target, theme);
        }

        public static void ApplyThemeToDictionary(ResourceDictionary target, AppTheme theme)
        {
            if (target == null)
                return;

            Uri desiredUri = GetThemeUri(theme);
            int existingIndex = -1;

            for (int i = 0; i < target.MergedDictionaries.Count; i++)
            {
                ResourceDictionary dict = target.MergedDictionaries[i];
                if (IsThemeDictionary(dict))
                {
                    if (dict.Source != null &&
                        string.Equals(dict.Source.OriginalString, desiredUri.OriginalString, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    existingIndex = i;
                    break;
                }
            }

            var replacement = new ResourceDictionary { Source = desiredUri };
            if (existingIndex >= 0)
                target.MergedDictionaries[existingIndex] = replacement;
            else
                target.MergedDictionaries.Insert(0, replacement);
        }

        public static bool IsThemeDictionary(ResourceDictionary dictionary)
        {
            string source = dictionary?.Source?.OriginalString;
            if (string.IsNullOrWhiteSpace(source))
                return false;

            return source.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                   source.EndsWith("DarkWinampTheme.xaml", StringComparison.OrdinalIgnoreCase);
        }
    }
}
