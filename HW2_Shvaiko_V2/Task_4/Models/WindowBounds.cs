using System;
using System.Windows;

namespace Task_4.Models
{
    /// <summary>
    /// Сериализуемая геометрия главного окна с проверкой попадания в видимую область мониторов.
    /// </summary>
    [Serializable]
    public sealed class WindowBounds
    {
        public const double MinVisibleHorizontalOverlap = 80.0;
        public const double MinVisibleTitleBarOverlap = 32.0;

        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        public WindowBounds() { }

        public WindowBounds(double left, double top, double width, double height)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }

        public bool HasFinitePositiveSize() =>
            IsFinite(Left) &&
            IsFinite(Top) &&
            IsFinite(Width) &&
            IsFinite(Height) &&
            Width > 0.0 &&
            Height > 0.0;

        /// <summary>
        /// Возвращает копию с валидными конечными значениями или null, если геометрия некорректна.
        /// </summary>
        public WindowBounds Normalize()
        {
            if (!HasFinitePositiveSize())
                return null;

            return new WindowBounds(Left, Top, Width, Height);
        }

        /// <summary>
        /// Валидирует сохранённую геометрию относительно виртуального экрана и рабочей области основного монитора.
        /// Если окно окажется вне видимой области (например, после отключения второго монитора),
        /// оно безопасно перемещается и ограничивается в пределах primaryWorkArea.
        /// </summary>
        public static WindowBounds ConstrainToScreen(
            WindowBounds saved,
            Rect virtualScreen,
            Rect primaryWorkArea,
            double minWidth,
            double minHeight)
        {
            if (saved == null || !saved.HasFinitePositiveSize())
                return null;

            if (primaryWorkArea.IsEmpty || primaryWorkArea.Width <= 0 || primaryWorkArea.Height <= 0)
                return null;

            double safeMinWidth = IsFinite(minWidth) && minWidth > 0 ? minWidth : 100.0;
            double safeMinHeight = IsFinite(minHeight) && minHeight > 0 ? minHeight : 100.0;

            Rect effectiveVirtual = virtualScreen.IsEmpty || virtualScreen.Width <= 0 || virtualScreen.Height <= 0
                ? primaryWorkArea
                : virtualScreen;

            double maxVirtualWidth = Math.Max(safeMinWidth, effectiveVirtual.Width);
            double maxVirtualHeight = Math.Max(safeMinHeight, effectiveVirtual.Height);

            double width = Clamp(saved.Width, safeMinWidth, maxVirtualWidth);
            double height = Clamp(saved.Height, safeMinHeight, maxVirtualHeight);
            double left = saved.Left;
            double top = saved.Top;

            double overlapLeft = Math.Max(left, effectiveVirtual.Left);
            double overlapRight = Math.Min(left + width, effectiveVirtual.Right);
            double horizontalOverlap = overlapRight - overlapLeft;

            double titleBarBottom = top + Math.Min(height, MinVisibleTitleBarOverlap);
            double overlapTop = Math.Max(top, effectiveVirtual.Top);
            double overlapBottom = Math.Min(titleBarBottom, effectiveVirtual.Bottom);
            double titleBarOverlap = overlapBottom - overlapTop;

            double requiredHorizontal = Math.Min(MinVisibleHorizontalOverlap, width);
            double requiredVertical = Math.Min(MinVisibleTitleBarOverlap, height);

            bool isVisibleOnVirtualScreen =
                top >= effectiveVirtual.Top &&
                horizontalOverlap >= requiredHorizontal &&
                titleBarOverlap >= requiredVertical;

            if (isVisibleOnVirtualScreen)
                return new WindowBounds(left, top, width, height);

            // Окно вне видимой области -> возвращаем на основной монитор с безопасным размером.
            double clampedWidth = Clamp(width, safeMinWidth, Math.Max(safeMinWidth, primaryWorkArea.Width));
            double clampedHeight = Clamp(height, safeMinHeight, Math.Max(safeMinHeight, primaryWorkArea.Height));

            double maxLeft = Math.Max(primaryWorkArea.Left, primaryWorkArea.Right - clampedWidth);
            double maxTop = Math.Max(primaryWorkArea.Top, primaryWorkArea.Bottom - clampedHeight);

            double clampedLeft = Clamp(left, primaryWorkArea.Left, maxLeft);
            double clampedTop = Clamp(top, primaryWorkArea.Top, maxTop);

            return new WindowBounds(clampedLeft, clampedTop, clampedWidth, clampedHeight);
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
