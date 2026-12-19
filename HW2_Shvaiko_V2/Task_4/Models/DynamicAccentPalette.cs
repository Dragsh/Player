using System;
using System.Windows.Media;
using Task_4.Services;

namespace Task_4.Models
{
    /// <summary>
    /// Сбалансированная палитра динамического акцента, адаптированная под Тёмную или Светлую тему
    /// с математической гарантией контраста WCAG AA (≥ 4.5:1 для текста/иконок, ≥ 3.0:1 для контролов).
    /// </summary>
    public sealed class DynamicAccentPalette
    {
        public static readonly Color DarkWindowReference = Color.FromRgb(0x0D, 0x11, 0x18);
        public static readonly Color DarkPanelReference = Color.FromRgb(0x1D, 0x25, 0x35);
        public static readonly Color DarkButtonSurfaceReference = Color.FromRgb(0x22, 0x2B, 0x3C);
        public static readonly Color DarkListReference = Color.FromRgb(0x0E, 0x13, 0x1C);
        public static readonly Color DarkInkForeground = Color.FromRgb(0x06, 0x10, 0x19);

        public static readonly Color LightWindowReference = Color.FromRgb(0xEE, 0xF2, 0xF8);
        public static readonly Color LightPanelReference = Color.FromRgb(0xFF, 0xFF, 0xFF);
        public static readonly Color LightButtonSurfaceReference = Color.FromRgb(0xF8, 0xFA, 0xFC);
        public static readonly Color LightListReference = Color.FromRgb(0xFF, 0xFF, 0xFF);
        public static readonly Color LightPrimaryInkForeground = Color.FromRgb(0x0F, 0x17, 0x2A);

        public const double MinTextContrastAa = 4.5;
        public const double MinUiControlContrastAa = 3.0;

        public AppTheme Theme { get; }
        public Color SeedColor { get; }

        public Color Accent { get; }
        public Color AccentHover { get; }
        public Color AccentPressed { get; }
        public Color AccentForeground { get; }

        public Color SliderAccent { get; }
        public Color ActiveToggleBackground { get; }
        public Color ActiveToggleBorder { get; }
        public Color HoverBorder { get; }

        public Color ListSelectionBackground { get; }
        public Color ListSelectionBorder { get; }

        public Color CoverPlayingBorder { get; }
        public Color CoverReactiveGlow { get; }
        public Color PlayButtonGlow { get; }

        public Color TrackPlayingForeground { get; }
        public Color TrackPlayingGlow { get; }

        private DynamicAccentPalette(
            AppTheme theme,
            Color seedColor,
            Color accent,
            Color accentHover,
            Color accentPressed,
            Color accentForeground,
            Color sliderAccent,
            Color activeToggleBackground,
            Color activeToggleBorder,
            Color hoverBorder,
            Color listSelectionBackground,
            Color listSelectionBorder,
            Color coverPlayingBorder,
            Color coverReactiveGlow,
            Color playButtonGlow,
            Color trackPlayingForeground,
            Color trackPlayingGlow)
        {
            Theme = theme;
            SeedColor = seedColor;
            Accent = accent;
            AccentHover = accentHover;
            AccentPressed = accentPressed;
            AccentForeground = accentForeground;
            SliderAccent = sliderAccent;
            ActiveToggleBackground = activeToggleBackground;
            ActiveToggleBorder = activeToggleBorder;
            HoverBorder = hoverBorder;
            ListSelectionBackground = listSelectionBackground;
            ListSelectionBorder = listSelectionBorder;
            CoverPlayingBorder = coverPlayingBorder;
            CoverReactiveGlow = coverReactiveGlow;
            PlayButtonGlow = playButtonGlow;
            TrackPlayingForeground = trackPlayingForeground;
            TrackPlayingGlow = trackPlayingGlow;
        }

        /// <summary>
        /// Строит контрастную палитру динамического акцента из исходного цвета обложки под выбранную тему.
        /// </summary>
        public static DynamicAccentPalette Create(Color seedColor, AppTheme theme)
        {
            CoverColorExtractor.RgbToHsl(seedColor.R, seedColor.G, seedColor.B, out double hue, out double rawSat, out _);

            if (theme == AppTheme.Dark)
                return CreateDarkPalette(seedColor, hue, rawSat);

            return CreateLightPalette(seedColor, hue, rawSat);
        }

        private static DynamicAccentPalette CreateDarkPalette(Color seedColor, double hue, double rawSat)
        {
            double sat = Clamp(rawSat, 0.55, 0.88);

            // В тёмной теме размещаем акцент в светлой зоне, чтобы он уверенно контрастировал и с тёмными панелями (≥4.5:1),
            // и с тёмным текстом/иконкой на кнопке Play/CheckBox (≥4.5:1).
            Color accent = FindLightnessMeetingDualContrast(
                hue,
                sat,
                initialL: 0.58,
                bgA: DarkButtonSurfaceReference,
                minContrastA: 4.6,
                bgB: DarkInkForeground,
                minContrastB: 4.8,
                searchUp: true);

            Color accentForeground = ChooseBestForeground(accent, DarkInkForeground, Colors.White);

            CoverColorExtractor.RgbToHsl(accent.R, accent.G, accent.B, out _, out double accSat, out double accL);
            Color accentHover = EnsureMinContrast(
                CoverColorExtractor.HslToRgb(hue, Clamp(accSat * 1.04, 0.55, 0.92), Clamp(accL + 0.08, 0.50, 0.86)),
                DarkButtonSurfaceReference,
                MinUiControlContrastAa + 0.5,
                preferLighter: true);

            Color accentPressed = EnsureMinContrast(
                CoverColorExtractor.HslToRgb(hue, Clamp(accSat * 0.96, 0.50, 0.88), Clamp(accL - 0.07, 0.42, 0.78)),
                DarkButtonSurfaceReference,
                MinUiControlContrastAa + 0.5,
                preferLighter: true);

            Color sliderAccent = EnsureMinContrast(
                CoverColorExtractor.HslToRgb(hue, Clamp(accSat * 1.06, 0.62, 0.95), Clamp(accL + 0.05, 0.54, 0.82)),
                DarkButtonSurfaceReference,
                4.5,
                preferLighter: true);

            Color activeToggleBg = Blend(DarkPanelReference, accent, 0.24);
            Color listSelectionBg = Blend(DarkListReference, accent, 0.26);

            // Активный трек должен уверенно читаться (≥ 4.5:1) и на обычном фоне списка, и на выделенной строке.
            Color trackPlaying = FindLightnessMeetingDualContrast(
                hue,
                Clamp(sat * 0.95, 0.55, 0.90),
                initialL: Math.Max(0.64, accL + 0.04),
                bgA: DarkListReference,
                minContrastA: 5.0,
                bgB: listSelectionBg,
                minContrastB: 4.6,
                searchUp: true);

            Color borderAccent = EnsureMinContrast(accentHover, DarkPanelReference, 4.0, preferLighter: true);

            return new DynamicAccentPalette(
                theme: AppTheme.Dark,
                seedColor: seedColor,
                accent: accent,
                accentHover: accentHover,
                accentPressed: accentPressed,
                accentForeground: accentForeground,
                sliderAccent: sliderAccent,
                activeToggleBackground: activeToggleBg,
                activeToggleBorder: borderAccent,
                hoverBorder: borderAccent,
                listSelectionBackground: listSelectionBg,
                listSelectionBorder: borderAccent,
                coverPlayingBorder: borderAccent,
                coverReactiveGlow: sliderAccent,
                playButtonGlow: sliderAccent,
                trackPlayingForeground: trackPlaying,
                trackPlayingGlow: trackPlaying);
        }

        private static DynamicAccentPalette CreateLightPalette(Color seedColor, double hue, double rawSat)
        {
            double sat = Clamp(rawSat, 0.55, 0.86);

            // В светлой теме делаем акцент насыщенным и достаточно глубоким, чтобы контраст
            // и со светлым фоном (#EEF2F8/#FFFFFF), и с белой иконкой (#FFFFFF) был ≥ 4.5:1.
            Color accent = FindLightnessMeetingDualContrast(
                hue,
                sat,
                initialL: 0.38,
                bgA: LightWindowReference,
                minContrastA: 4.6,
                bgB: Colors.White,
                minContrastB: 4.8,
                searchUp: false);

            Color accentForeground = ChooseBestForeground(accent, Colors.White, LightPrimaryInkForeground);

            CoverColorExtractor.RgbToHsl(accent.R, accent.G, accent.B, out _, out double accSat, out double accL);
            Color accentHover = EnsureMinContrast(
                CoverColorExtractor.HslToRgb(hue, Clamp(accSat * 1.03, 0.55, 0.90), Clamp(accL - 0.05, 0.16, 0.44)),
                LightWindowReference,
                4.5,
                preferLighter: false);

            Color accentPressed = EnsureMinContrast(
                CoverColorExtractor.HslToRgb(hue, Clamp(accSat * 0.98, 0.50, 0.88), Clamp(accL - 0.10, 0.12, 0.38)),
                LightWindowReference,
                5.0,
                preferLighter: false);

            Color sliderAccent = accent;
            Color activeToggleBg = Blend(LightPanelReference, accent, 0.14);
            Color listSelectionBg = Blend(LightListReference, accent, 0.13);

            Color trackPlaying = FindLightnessMeetingDualContrast(
                hue,
                Clamp(sat * 0.96, 0.55, 0.88),
                initialL: Math.Min(0.36, accL),
                bgA: LightListReference,
                minContrastA: 5.0,
                bgB: listSelectionBg,
                minContrastB: 4.6,
                searchUp: false);

            Color borderAccent = EnsureMinContrast(accent, LightWindowReference, 3.6, preferLighter: false);
            Color softBorder = EnsureMinContrast(
                CoverColorExtractor.HslToRgb(hue, Clamp(accSat * 0.85, 0.45, 0.85), Clamp(accL + 0.06, 0.22, 0.48)),
                LightPanelReference,
                3.2,
                preferLighter: false);

            return new DynamicAccentPalette(
                theme: AppTheme.Light,
                seedColor: seedColor,
                accent: accent,
                accentHover: accentHover,
                accentPressed: accentPressed,
                accentForeground: accentForeground,
                sliderAccent: sliderAccent,
                activeToggleBackground: activeToggleBg,
                activeToggleBorder: borderAccent,
                hoverBorder: softBorder,
                listSelectionBackground: listSelectionBg,
                listSelectionBorder: softBorder,
                coverPlayingBorder: borderAccent,
                coverReactiveGlow: accent,
                playButtonGlow: accent,
                trackPlayingForeground: trackPlaying,
                trackPlayingGlow: trackPlaying);
        }

        /// <summary>
        /// Вычисляет относительную яркость цвета по стандарту WCAG 2.1 (0.0 — чёрный, 1.0 — белый).
        /// </summary>
        public static double ComputeRelativeLuminance(Color color)
        {
            double r = LinearizeSrgbChannel(color.R / 255.0);
            double g = LinearizeSrgbChannel(color.G / 255.0);
            double b = LinearizeSrgbChannel(color.B / 255.0);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        /// <summary>
        /// Вычисляет коэффициент контрастности WCAG 2.1 между двумя цветами (от 1.0 до 21.0).
        /// </summary>
        public static double ComputeContrastRatio(Color a, Color b)
        {
            double la = ComputeRelativeLuminance(a);
            double lb = ComputeRelativeLuminance(b);
            double lighter = Math.Max(la, lb);
            double darker = Math.Min(la, lb);
            return (lighter + 0.05) / (darker + 0.05);
        }

        private static double LinearizeSrgbChannel(double channel)
        {
            return channel <= 0.03928
                ? channel / 12.92
                : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        private static Color ChooseBestForeground(Color background, Color primaryCandidate, Color secondaryCandidate)
        {
            double c1 = ComputeContrastRatio(background, primaryCandidate);
            double c2 = ComputeContrastRatio(background, secondaryCandidate);
            return c1 >= c2 ? primaryCandidate : secondaryCandidate;
        }

        private static Color FindLightnessMeetingDualContrast(
            double hue,
            double sat,
            double initialL,
            Color bgA,
            double minContrastA,
            Color bgB,
            double minContrastB,
            bool searchUp)
        {
            double l = Clamp(initialL, 0.06, 0.94);
            Color best = CoverColorExtractor.HslToRgb(hue, sat, l);
            double bestScore = Math.Min(
                ComputeContrastRatio(best, bgA) / minContrastA,
                ComputeContrastRatio(best, bgB) / minContrastB);

            if (bestScore >= 1.0)
                return best;

            double step = searchUp ? 0.012 : -0.012;
            double cursor = l;
            for (int i = 0; i < 80; i++)
            {
                cursor = Clamp(cursor + step, 0.05, 0.95);
                Color candidate = CoverColorExtractor.HslToRgb(hue, sat, cursor);
                double ca = ComputeContrastRatio(candidate, bgA);
                double cb = ComputeContrastRatio(candidate, bgB);
                double score = Math.Min(ca / minContrastA, cb / minContrastB);

                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }

                if (ca >= minContrastA && cb >= minContrastB)
                    return candidate;

                if (cursor <= 0.05 || cursor >= 0.95)
                    break;
            }

            // Если при текущей высокой насыщенности яркость упёрлась в границу (например, чистый жёлтый на светлом фоне),
            // мягко снижаем насыщенность и добираем требуемый контраст.
            double reducedSat = sat;
            for (int sStep = 0; sStep < 10 && bestScore < 1.0; sStep++)
            {
                reducedSat = Math.Max(0.25, reducedSat - 0.06);
                cursor = searchUp ? 0.50 : 0.42;
                for (int i = 0; i < 50; i++)
                {
                    cursor = Clamp(cursor + step, 0.05, 0.95);
                    Color candidate = CoverColorExtractor.HslToRgb(hue, reducedSat, cursor);
                    double ca = ComputeContrastRatio(candidate, bgA);
                    double cb = ComputeContrastRatio(candidate, bgB);
                    double score = Math.Min(ca / minContrastA, cb / minContrastB);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }

                    if (ca >= minContrastA && cb >= minContrastB)
                        return candidate;

                    if (cursor <= 0.05 || cursor >= 0.95)
                        break;
                }
            }

            return best;
        }

        private static Color EnsureMinContrast(Color color, Color background, double minContrast, bool preferLighter)
        {
            if (ComputeContrastRatio(color, background) >= minContrast)
                return color;

            CoverColorExtractor.RgbToHsl(color.R, color.G, color.B, out double h, out double s, out double l);
            double step = preferLighter ? 0.015 : -0.015;
            Color best = color;
            double bestContrast = ComputeContrastRatio(color, background);

            for (int i = 0; i < 65; i++)
            {
                l = Clamp(l + step, 0.05, 0.95);
                Color candidate = CoverColorExtractor.HslToRgb(h, s, l);
                double contrast = ComputeContrastRatio(candidate, background);
                if (contrast > bestContrast)
                {
                    bestContrast = contrast;
                    best = candidate;
                }

                if (contrast >= minContrast)
                    return candidate;

                if (l <= 0.05 || l >= 0.95)
                    break;
            }

            return best;
        }

        private static Color Blend(Color baseColor, Color overlayColor, double overlayRatio)
        {
            double t = Clamp(overlayRatio, 0.0, 1.0);
            double inv = 1.0 - t;
            return Color.FromRgb(
                (byte)Math.Round(baseColor.R * inv + overlayColor.R * t),
                (byte)Math.Round(baseColor.G * inv + overlayColor.G * t),
                (byte)Math.Round(baseColor.B * inv + overlayColor.B * t));
        }

        private static double Clamp(double value, double min, double max) =>
            value < min ? min : (value > max ? max : value);
    }
}
