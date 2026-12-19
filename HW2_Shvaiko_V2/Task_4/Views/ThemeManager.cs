using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Task_4.Models;

namespace Task_4.Views
{
    /// <summary>
    /// Динамическое переключение словарей ресурсов светлой и тёмной темы Winamp,
    /// а также плавное наложение динамического акцента (Dynamic Accent) поверх базовой темы.
    /// Все кисти в накладываемом словаре замораживаются (Freeze), что гарантирует совместимость
    /// с Application.Current.Resources, вторичными диалогами и плавную интерполяцию без конфликтов.
    /// </summary>
    public static class ThemeManager
    {
        public const string LightThemeUriString = "/Task_4;component/Themes/LightTheme.xaml";
        public const string DarkThemeUriString = "/Task_4;component/Themes/DarkWinampTheme.xaml";

        public static readonly TimeSpan DynamicAccentAnimationDuration = TimeSpan.FromMilliseconds(300);
        private static readonly TimeSpan AnimationFrameInterval = TimeSpan.FromMilliseconds(16);

        private static readonly string[] DynamicBrushKeys =
        {
            "AccentBrush",
            "AccentHoverBrush",
            "AccentPressedBrush",
            "AccentForegroundBrush",
            "CheckBoxCheckBrush",
            "SliderAccentBrush",
            "SliderFillBrush",
            "SliderThumbBorderBrush",
            "ActiveToggleBackgroundBrush",
            "ActiveToggleBorderBrush",
            "ActionButtonHoverBorderBrush",
            "IconButtonHoverBorderBrush",
            "PopupBorderBrush",
            "ListSelectionBackgroundBrush",
            "ListSelectionBorderBrush",
            "CoverPlayingBorderBrush",
            "TrackPlayingForegroundBrush"
        };

        private static readonly ConditionalWeakTable<ResourceDictionary, DynamicAccentHost> AccentHosts =
            new ConditionalWeakTable<ResourceDictionary, DynamicAccentHost>();

        public static AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

        public static Color? CurrentDynamicAccentSeed { get; private set; }

        public static DynamicAccentPalette CurrentDynamicAccentPalette { get; private set; }

        public static Uri GetThemeUri(AppTheme theme) =>
            new Uri(theme == AppTheme.Dark ? DarkThemeUriString : LightThemeUriString, UriKind.Relative);

        public static void ApplyTheme(AppTheme theme, ResourceDictionary fallbackDictionary = null)
        {
            CurrentTheme = theme;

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
            bool baseThemeChanged = true;
            ResourceDictionary activeThemeDict = null;

            for (int i = 0; i < target.MergedDictionaries.Count; i++)
            {
                ResourceDictionary dict = target.MergedDictionaries[i];
                if (IsThemeDictionary(dict))
                {
                    if (dict.Source != null &&
                        string.Equals(dict.Source.OriginalString, desiredUri.OriginalString, StringComparison.OrdinalIgnoreCase))
                    {
                        baseThemeChanged = false;
                        activeThemeDict = dict;
                        break;
                    }

                    existingIndex = i;
                    break;
                }
            }

            if (baseThemeChanged)
            {
                var replacement = new ResourceDictionary { Source = desiredUri };
                FreezeResources(replacement);
                if (existingIndex >= 0)
                    target.MergedDictionaries[existingIndex] = replacement;
                else
                    target.MergedDictionaries.Insert(0, replacement);

                activeThemeDict = replacement;
            }

            if (AccentHosts.TryGetValue(target, out DynamicAccentHost host))
            {
                host.Theme = theme;
                if (host.ActiveSeed.HasValue)
                {
                    // Переадаптируем текущий цвет обложки под новую тему без повторного чтения диска.
                    ApplyDynamicAccentToDictionary(target, theme, host.ActiveSeed, animate: false, baseThemeOverride: activeThemeDict);
                }
                else if (host.Overlay != null)
                {
                    // Сбрасываем незавершённый возврат к прежней теме, чтобы сразу отразить базовые цвета новой темы.
                    RemoveOverlayImmediate(target, host);
                }
            }
        }

        /// <summary>
        /// Плавно применяет динамический акцент из цвета обложки или возвращает базовый акцент темы при seedColor == null.
        /// </summary>
        public static void ApplyDynamicAccent(
            Color? seedColor,
            bool animate = true,
            ResourceDictionary fallbackDictionary = null)
        {
            ResourceDictionary target = Application.Current?.Resources ?? fallbackDictionary;
            if (target == null)
            {
                CurrentDynamicAccentSeed = seedColor;
                CurrentDynamicAccentPalette = seedColor.HasValue
                    ? DynamicAccentPalette.Create(seedColor.Value, CurrentTheme)
                    : null;
                return;
            }

            ApplyDynamicAccentToDictionary(target, CurrentTheme, seedColor, animate);
        }

        public static void ApplyDynamicAccentToDictionary(
            ResourceDictionary target,
            AppTheme theme,
            Color? seedColor,
            bool animate = true)
        {
            ApplyDynamicAccentToDictionary(target, theme, seedColor, animate, baseThemeOverride: null);
        }

        private static void ApplyDynamicAccentToDictionary(
            ResourceDictionary target,
            AppTheme theme,
            Color? seedColor,
            bool animate,
            ResourceDictionary baseThemeOverride)
        {
            if (target == null)
                return;

            DynamicAccentHost host = AccentHosts.GetOrCreateValue(target);
            host.Theme = theme;
            ResourceDictionary baseTheme = baseThemeOverride ?? FindBaseThemeDictionary(target, theme);

            if (!seedColor.HasValue)
            {
                host.ActiveSeed = null;
                host.ActivePalette = null;
                if (ReferenceEquals(target, Application.Current?.Resources))
                {
                    CurrentDynamicAccentSeed = null;
                    CurrentDynamicAccentPalette = null;
                }

                if (host.Overlay == null)
                    return;

                if (!animate)
                {
                    RemoveOverlayImmediate(target, host);
                    return;
                }

                Dictionary<string, Color> fromBrushes = CaptureCurrentColors(host, baseTheme);
                Dictionary<string, Color> toBrushes = ReadBaseBrushColors(baseTheme);
                Color fromCoverGlow = ReadColorOrDefault(host.Overlay, "CoverReactiveGlowColor", ReadColorOrDefault(baseTheme, "CoverReactiveGlowColor", Colors.Cyan));
                Color toCoverGlow = ReadColorOrDefault(baseTheme, "CoverReactiveGlowColor", fromCoverGlow);
                Color fromTrackGlow = ReadColorOrDefault(host.Overlay, "TrackPlayingGlowColor", ReadColorOrDefault(baseTheme, "TrackPlayingGlowColor", Colors.Cyan));
                Color toTrackGlow = ReadColorOrDefault(baseTheme, "TrackPlayingGlowColor", fromTrackGlow);

                StartTransition(
                    target,
                    host,
                    theme,
                    fromBrushes,
                    toBrushes,
                    fromCoverGlow,
                    toCoverGlow,
                    fromTrackGlow,
                    toTrackGlow,
                    targetPalette: null,
                    baseTheme: baseTheme,
                    removeOverlayOnComplete: true);
                return;
            }

            DynamicAccentPalette palette = DynamicAccentPalette.Create(seedColor.Value, theme);
            host.ActiveSeed = seedColor.Value;
            host.ActivePalette = palette;
            if (ReferenceEquals(target, Application.Current?.Resources))
            {
                CurrentDynamicAccentSeed = seedColor.Value;
                CurrentDynamicAccentPalette = palette;
            }

            Dictionary<string, Color> targetBrushColors = MapPaletteToBrushColors(palette);

            if (!animate)
            {
                StopTransitionTimer(host);
                EnsureOverlayAttached(target, host, targetBrushColors, palette.CoverReactiveGlow, palette.TrackPlayingGlow, palette, theme);
                ApplyOverlaySnapshot(host.Overlay, host.CurrentColors, targetBrushColors, palette.CoverReactiveGlow, palette.TrackPlayingGlow, palette, theme, baseTheme);
                return;
            }

            Dictionary<string, Color> startBrushes = CaptureCurrentColors(host, baseTheme);
            Color startCoverGlow = host.Overlay != null
                ? ReadColorOrDefault(host.Overlay, "CoverReactiveGlowColor", palette.CoverReactiveGlow)
                : ReadColorOrDefault(baseTheme, "CoverReactiveGlowColor", palette.CoverReactiveGlow);
            Color startTrackGlow = host.Overlay != null
                ? ReadColorOrDefault(host.Overlay, "TrackPlayingGlowColor", palette.TrackPlayingGlow)
                : ReadColorOrDefault(baseTheme, "TrackPlayingGlowColor", palette.TrackPlayingGlow);

            EnsureOverlayAttached(target, host, startBrushes, startCoverGlow, startTrackGlow, palette: null, theme);
            StartTransition(
                target,
                host,
                theme,
                startBrushes,
                targetBrushColors,
                startCoverGlow,
                palette.CoverReactiveGlow,
                startTrackGlow,
                palette.TrackPlayingGlow,
                targetPalette: palette,
                baseTheme: baseTheme,
                removeOverlayOnComplete: false);
        }

        private static void EnsureOverlayAttached(
            ResourceDictionary target,
            DynamicAccentHost host,
            Dictionary<string, Color> initialBrushes,
            Color initialCoverGlow,
            Color initialTrackGlow,
            DynamicAccentPalette palette,
            AppTheme theme)
        {
            if (host.Overlay == null)
            {
                var overlay = new ResourceDictionary();
                host.CurrentColors.Clear();
                foreach (string key in DynamicBrushKeys)
                {
                    Color c = initialBrushes.TryGetValue(key, out Color value) ? value : Colors.Transparent;
                    host.CurrentColors[key] = c;
                    overlay[key] = CreateFrozenBrush(c);
                }

                overlay["CoverReactiveGlowColor"] = initialCoverGlow;
                overlay["TrackPlayingGlowColor"] = initialTrackGlow;
                if (palette != null)
                    ApplyGlowEffectsFromPalette(overlay, palette, theme);

                host.Overlay = overlay;
                target.MergedDictionaries.Add(overlay);
            }
            else if (!target.MergedDictionaries.Contains(host.Overlay))
            {
                target.MergedDictionaries.Add(host.Overlay);
            }
        }

        private static void StartTransition(
            ResourceDictionary target,
            DynamicAccentHost host,
            AppTheme theme,
            Dictionary<string, Color> fromBrushes,
            Dictionary<string, Color> toBrushes,
            Color fromCoverGlow,
            Color toCoverGlow,
            Color fromTrackGlow,
            Color toTrackGlow,
            DynamicAccentPalette targetPalette,
            ResourceDictionary baseTheme,
            bool removeOverlayOnComplete)
        {
            StopTransitionTimer(host);
            int generation = ++host.TransitionGeneration;

            if (targetPalette != null)
                ApplyGlowEffectsFromPalette(host.Overlay, targetPalette, theme);
            else
                ApplyGlowEffectsFromBase(host.Overlay, baseTheme);

            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted)
            {
                if (removeOverlayOnComplete)
                    RemoveOverlayImmediate(target, host);
                else
                    ApplyOverlaySnapshot(host.Overlay, host.CurrentColors, toBrushes, toCoverGlow, toTrackGlow, targetPalette, theme, baseTheme);
                return;
            }

            var stopwatch = Stopwatch.StartNew();
            var timer = new DispatcherTimer(AnimationFrameInterval, DispatcherPriority.Render, (s, e) =>
            {
                if (host.TransitionGeneration != generation || host.Overlay == null)
                {
                    StopTransitionTimer(host);
                    return;
                }

                double durationMs = DynamicAccentAnimationDuration.TotalMilliseconds;
                double rawT = durationMs > 0.0 ? stopwatch.Elapsed.TotalMilliseconds / durationMs : 1.0;
                if (rawT >= 1.0)
                {
                    StopTransitionTimer(host);
                    if (removeOverlayOnComplete)
                    {
                        RemoveOverlayImmediate(target, host);
                    }
                    else
                    {
                        ApplyOverlaySnapshot(host.Overlay, host.CurrentColors, toBrushes, toCoverGlow, toTrackGlow, targetPalette, theme, baseTheme);
                    }

                    return;
                }

                double t = rawT < 0.0 ? 0.0 : rawT;
                double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

                foreach (string key in DynamicBrushKeys)
                {
                    Color start = fromBrushes.TryGetValue(key, out Color c1) ? c1 : Colors.Transparent;
                    Color end = toBrushes.TryGetValue(key, out Color c2) ? c2 : start;
                    Color current = LerpColor(start, end, eased);
                    host.CurrentColors[key] = current;
                    host.Overlay[key] = CreateFrozenBrush(current);
                }

                host.Overlay["CoverReactiveGlowColor"] = LerpColor(fromCoverGlow, toCoverGlow, eased);
                host.Overlay["TrackPlayingGlowColor"] = LerpColor(fromTrackGlow, toTrackGlow, eased);
            }, dispatcher);

            host.AnimationTimer = timer;
            timer.Start();
        }

        private static void ApplyOverlaySnapshot(
            ResourceDictionary overlay,
            Dictionary<string, Color> currentColors,
            Dictionary<string, Color> targetBrushes,
            Color coverGlow,
            Color trackGlow,
            DynamicAccentPalette palette,
            AppTheme theme,
            ResourceDictionary baseTheme)
        {
            if (overlay == null)
                return;

            foreach (string key in DynamicBrushKeys)
            {
                Color c = targetBrushes.TryGetValue(key, out Color value) ? value : Colors.Transparent;
                currentColors[key] = c;
                overlay[key] = CreateFrozenBrush(c);
            }

            overlay["CoverReactiveGlowColor"] = coverGlow;
            overlay["TrackPlayingGlowColor"] = trackGlow;

            if (palette != null)
                ApplyGlowEffectsFromPalette(overlay, palette, theme);
            else
                ApplyGlowEffectsFromBase(overlay, baseTheme);
        }

        private static Dictionary<string, Color> CaptureCurrentColors(DynamicAccentHost host, ResourceDictionary baseTheme)
        {
            if (host.Overlay != null && host.CurrentColors.Count == DynamicBrushKeys.Length)
                return new Dictionary<string, Color>(host.CurrentColors, StringComparer.Ordinal);

            return ReadBaseBrushColors(baseTheme);
        }

        private static ResourceDictionary FindBaseThemeDictionary(ResourceDictionary target, AppTheme theme)
        {
            for (int i = 0; i < target.MergedDictionaries.Count; i++)
            {
                ResourceDictionary dict = target.MergedDictionaries[i];
                if (IsThemeDictionary(dict))
                    return dict;
            }

            var fallback = new ResourceDictionary { Source = GetThemeUri(theme) };
            FreezeResources(fallback);
            return fallback;
        }

        private static Dictionary<string, Color> ReadBaseBrushColors(ResourceDictionary baseTheme)
        {
            var result = new Dictionary<string, Color>(DynamicBrushKeys.Length, StringComparer.Ordinal);
            foreach (string key in DynamicBrushKeys)
            {
                Color color = Colors.Transparent;
                if (baseTheme != null && baseTheme.Contains(key) && baseTheme[key] is SolidColorBrush brush)
                    color = brush.Color;

                result[key] = color;
            }

            return result;
        }

        private static Color ReadColorOrDefault(ResourceDictionary dictionary, string key, Color fallback)
        {
            if (dictionary != null && dictionary.Contains(key) && dictionary[key] is Color color)
                return color;

            return fallback;
        }

        private static Dictionary<string, Color> MapPaletteToBrushColors(DynamicAccentPalette palette)
        {
            return new Dictionary<string, Color>(DynamicBrushKeys.Length, StringComparer.Ordinal)
            {
                ["AccentBrush"] = palette.Accent,
                ["AccentHoverBrush"] = palette.AccentHover,
                ["AccentPressedBrush"] = palette.AccentPressed,
                ["AccentForegroundBrush"] = palette.AccentForeground,
                ["CheckBoxCheckBrush"] = palette.AccentForeground,
                ["SliderAccentBrush"] = palette.SliderAccent,
                ["SliderFillBrush"] = palette.SliderAccent,
                ["SliderThumbBorderBrush"] = palette.SliderAccent,
                ["ActiveToggleBackgroundBrush"] = palette.ActiveToggleBackground,
                ["ActiveToggleBorderBrush"] = palette.ActiveToggleBorder,
                ["ActionButtonHoverBorderBrush"] = palette.HoverBorder,
                ["IconButtonHoverBorderBrush"] = palette.HoverBorder,
                ["PopupBorderBrush"] = palette.HoverBorder,
                ["ListSelectionBackgroundBrush"] = palette.ListSelectionBackground,
                ["ListSelectionBorderBrush"] = palette.ListSelectionBorder,
                ["CoverPlayingBorderBrush"] = palette.CoverPlayingBorder,
                ["TrackPlayingForegroundBrush"] = palette.TrackPlayingForeground
            };
        }

        private static void ApplyGlowEffectsFromPalette(
            ResourceDictionary overlay,
            DynamicAccentPalette palette,
            AppTheme theme)
        {
            if (overlay == null || palette == null)
                return;

            var playGlow = new DropShadowEffect
            {
                Color = palette.PlayButtonGlow,
                BlurRadius = 12,
                ShadowDepth = 0,
                Opacity = theme == AppTheme.Dark ? 0.55 : 0.40
            };
            playGlow.Freeze();
            overlay["PlayButtonGlowEffect"] = playGlow;

            var trackGlow = new DropShadowEffect
            {
                Color = palette.TrackPlayingGlow,
                BlurRadius = 8,
                ShadowDepth = 0,
                Opacity = theme == AppTheme.Dark ? 0.48 : 0.16
            };
            trackGlow.Freeze();
            overlay["TrackPlayingGlowEffect"] = trackGlow;
        }

        private static void ApplyGlowEffectsFromBase(ResourceDictionary overlay, ResourceDictionary baseTheme)
        {
            if (overlay == null || baseTheme == null)
                return;

            CopyResourceIfPresent(baseTheme, overlay, "PlayButtonGlowEffect");
            CopyResourceIfPresent(baseTheme, overlay, "TrackPlayingGlowEffect");
        }

        private static void CopyResourceIfPresent(ResourceDictionary source, ResourceDictionary destination, string key)
        {
            if (source.Contains(key))
                destination[key] = source[key];
        }

        private static void RemoveOverlayImmediate(ResourceDictionary target, DynamicAccentHost host)
        {
            host.TransitionGeneration++;
            StopTransitionTimer(host);

            if (host.Overlay != null)
            {
                target.MergedDictionaries.Remove(host.Overlay);
                host.Overlay = null;
            }

            host.CurrentColors.Clear();
        }

        private static void StopTransitionTimer(DynamicAccentHost host)
        {
            DispatcherTimer timer = host.AnimationTimer;
            host.AnimationTimer = null;
            if (timer == null)
                return;

            try
            {
                timer.Stop();
            }
            catch
            {
            }
        }

        private static SolidColorBrush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Color LerpColor(Color from, Color to, double t)
        {
            double inv = 1.0 - t;
            return Color.FromArgb(
                (byte)Math.Round(from.A * inv + to.A * t),
                (byte)Math.Round(from.R * inv + to.R * t),
                (byte)Math.Round(from.G * inv + to.G * t),
                (byte)Math.Round(from.B * inv + to.B * t));
        }

        private static void FreezeResources(ResourceDictionary dictionary)
        {
            if (dictionary == null)
                return;

            foreach (object value in dictionary.Values)
            {
                if (value is Freezable freezable && !freezable.IsFrozen && freezable.CanFreeze)
                    freezable.Freeze();
            }
        }

        public static bool IsThemeDictionary(ResourceDictionary dictionary)
        {
            string source = dictionary?.Source?.OriginalString;
            if (string.IsNullOrWhiteSpace(source))
                return false;

            return source.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                   source.EndsWith("DarkWinampTheme.xaml", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class DynamicAccentHost
        {
            public AppTheme Theme { get; set; } = AppTheme.Light;
            public Color? ActiveSeed { get; set; }
            public DynamicAccentPalette ActivePalette { get; set; }
            public ResourceDictionary Overlay { get; set; }
            public Dictionary<string, Color> CurrentColors { get; } =
                new Dictionary<string, Color>(DynamicBrushKeys.Length, StringComparer.Ordinal);
            public DispatcherTimer AnimationTimer { get; set; }
            public int TransitionGeneration { get; set; }
        }
    }
}
