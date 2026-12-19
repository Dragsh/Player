using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Task_4.Views
{
    /// <summary>
    /// Вспомогательный слой Win32 DWM для синхронизации системных рамок, заголовка и отступов Maximized-окна
    /// на Windows 10 и Windows 11 (включая fallback на атрибут 19 для ранних сборок Windows 10).
    /// </summary>
    internal static class NativeWindowThemeHelper
    {
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwcpRound = 2;

        private const int SmCxSizeFrame = 32;
        private const int SmCySizeFrame = 33;
        private const int SmCxPaddedBorder = 92;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(
            IntPtr hwnd,
            int dwAttribute,
            ref int pvAttribute,
            int cbAttribute);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        /// <summary>
        /// Применяет тёмный или светлый DWM-режим для заголовка, рамок и теней окна.
        /// Безопасно игнорирует неподдерживаемые атрибуты на ранних версиях Windows.
        /// </summary>
        public static bool ApplyWindowTheme(Window window, bool isDark, bool requestRoundedCorners = true)
        {
            if (window == null)
                return false;

            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                return false;

            bool darkModeApplied = false;
            try
            {
                int darkFlag = isDark ? 1 : 0;
                int hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkFlag, sizeof(int));
                if (hr != 0)
                    hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref darkFlag, sizeof(int));

                darkModeApplied = hr == 0;

                if (requestRoundedCorners)
                {
                    int cornerPreference = DwmwcpRound;
                    _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPreference, sizeof(int));
                }
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }

            return darkModeApplied;
        }

        /// <summary>
        /// Вычисляет компенсационный внутренний отступ для корневого контейнера окна с WindowChrome
        /// в состоянии WindowState.Maximized, чтобы края интерфейса не обрезались на Windows 10 и Windows 11.
        /// </summary>
        public static Thickness GetMaximizedWindowPadding(Window window)
        {
            double dpiX = 1.0;
            double dpiY = 1.0;

            if (window != null)
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(window);
                if (dpi.DpiScaleX > 0.0)
                    dpiX = dpi.DpiScaleX;
                if (dpi.DpiScaleY > 0.0)
                    dpiY = dpi.DpiScaleY;
            }

            try
            {
                int paddedBorder = Math.Max(0, GetSystemMetrics(SmCxPaddedBorder));
                int frameX = Math.Max(0, GetSystemMetrics(SmCxSizeFrame)) + paddedBorder;
                int frameY = Math.Max(0, GetSystemMetrics(SmCySizeFrame)) + paddedBorder;

                if (frameX > 0 && frameY > 0)
                {
                    double dipX = ClampPadding(frameX / dpiX);
                    double dipY = ClampPadding(frameY / dpiY);
                    return new Thickness(dipX, dipY, dipX, dipY);
                }
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }

            Thickness fallback = SystemParameters.WindowResizeBorderThickness;
            double fallbackX = ClampPadding(Math.Max(fallback.Left, 6.0));
            double fallbackY = ClampPadding(Math.Max(fallback.Top, 6.0));
            return new Thickness(fallbackX, fallbackY, fallbackX, fallbackY);
        }

        private static double ClampPadding(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 4.0)
                return 6.0;
            if (value > 16.0)
                return 16.0;
            return Math.Round(value);
        }
    }
}
