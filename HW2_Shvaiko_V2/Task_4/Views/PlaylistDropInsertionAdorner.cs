using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Task_4.Views
{
    /// <summary>
    /// Лёгкий визуальный индикатор места вставки трека при внутреннем Drag &amp; Drop в плейлисте.
    /// Рисует акцентную горизонтальную линию с концевыми маркерами сверху или снизу целевого элемента.
    /// </summary>
    public sealed class PlaylistDropInsertionAdorner : Adorner
    {
        private bool _isAbove;

        public bool IsAbove
        {
            get => _isAbove;
            set
            {
                if (_isAbove == value)
                    return;

                _isAbove = value;
                InvalidateVisual();
            }
        }

        public PlaylistDropInsertionAdorner(UIElement adornedElement, bool isAbove)
            : base(adornedElement)
        {
            _isAbove = isAbove;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            Rect bounds = new Rect(AdornedElement.RenderSize);
            if (bounds.Width <= 4.0)
                return;

            Brush accentBrush = ResolveAccentBrush();
            double y = _isAbove ? 0.5 : Math.Max(0.5, bounds.Height - 0.5);

            var pen = new Pen(accentBrush, 2.0);
            pen.Freeze();

            drawingContext.DrawLine(pen, new Point(4.0, y), new Point(bounds.Width - 4.0, y));
            drawingContext.DrawEllipse(accentBrush, null, new Point(5.0, y), 3.0, 3.0);
            drawingContext.DrawEllipse(accentBrush, null, new Point(bounds.Width - 5.0, y), 3.0, 3.0);
        }

        private static Brush ResolveAccentBrush()
        {
            if (Application.Current?.TryFindResource("AccentBrush") is Brush themedBrush)
                return themedBrush;

            var fallback = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            fallback.Freeze();
            return fallback;
        }
    }
}
