using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Task_3.Models;
using Task_3.Properties;

namespace Task_3.Views
{
    /// <summary>
    /// Лёгкий кастомный контрол визуализатора спектра (FFT) и стереоуровней L/R в стиле классического Winamp.
    /// Рисует напрямую через DrawingContext с замороженными кистями без создания дочерних UI-элементов.
    /// </summary>
    public sealed class SpectrumVisualizerControl : FrameworkElement
    {
        private const int BandCount = AudioSpectrumSnapshot.DefaultBandCount;
        private const float AttackFactor = 0.72f;
        private const float BarDecayPerFrame = 0.085f;
        private const float PeakDecayPerFrame = 0.055f;
        private const int PeakHoldFrames = 6;
        private const float EnergyEpsilon = 0.002f;

        private static readonly Brush VerticalSpectrumBrush = CreateVerticalSpectrumBrush();
        private static readonly Brush HorizontalLevelBrush = CreateHorizontalLevelBrush();
        private static readonly Brush SegmentMaskBrush = CreateFrozenBrush(Color.FromArgb(140, 8, 12, 10));
        private static readonly Brush DefaultBackgroundBrush = CreateFrozenBrush(Color.FromRgb(12, 18, 22));
        private static readonly Brush DefaultGridBrush = CreateFrozenBrush(Color.FromArgb(45, 90, 140, 120));
        private static readonly Brush DefaultPeakBrush = CreateFrozenBrush(Color.FromRgb(235, 255, 240));
        private static readonly Brush DefaultLabelBrush = CreateFrozenBrush(Color.FromRgb(140, 195, 165));
        private static readonly Typeface LabelTypeface = new Typeface(
            new FontFamily("Consolas, Segoe UI, Verdana"),
            FontStyles.Normal,
            FontWeights.SemiBold,
            FontStretches.Normal);

        public static readonly DependencyProperty ModeProperty =
            DependencyProperty.Register(
                nameof(Mode),
                typeof(VisualizerMode),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    VisualizerMode.SpectrumAndLevel,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty VisualizerBackgroundProperty =
            DependencyProperty.Register(
                nameof(VisualizerBackground),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultBackgroundBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GridLineBrushProperty =
            DependencyProperty.Register(
                nameof(GridLineBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultGridBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty PeakCapBrushProperty =
            DependencyProperty.Register(
                nameof(PeakCapBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultPeakBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty LabelForegroundProperty =
            DependencyProperty.Register(
                nameof(LabelForeground),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultLabelBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly float[] _bandLevels = new float[BandCount];
        private readonly float[] _bandPeaks = new float[BandCount];
        private readonly int[] _bandPeakHold = new int[BandCount];

        private float _leftLevel;
        private float _rightLevel;
        private float _leftPeak;
        private float _rightPeak;
        private int _leftPeakHold;
        private int _rightPeakHold;
        private bool _hasActiveEnergy;

        public VisualizerMode Mode
        {
            get => (VisualizerMode)GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }

        public Brush VisualizerBackground
        {
            get => (Brush)GetValue(VisualizerBackgroundProperty);
            set => SetValue(VisualizerBackgroundProperty, value);
        }

        public Brush GridLineBrush
        {
            get => (Brush)GetValue(GridLineBrushProperty);
            set => SetValue(GridLineBrushProperty, value);
        }

        public Brush PeakCapBrush
        {
            get => (Brush)GetValue(PeakCapBrushProperty);
            set => SetValue(PeakCapBrushProperty, value);
        }

        public Brush LabelForeground
        {
            get => (Brush)GetValue(LabelForegroundProperty);
            set => SetValue(LabelForegroundProperty, value);
        }

        public bool HasActiveEnergy => _hasActiveEnergy;
        public IReadOnlyList<float> CurrentBandLevels => Array.AsReadOnly((float[])_bandLevels.Clone());
        public IReadOnlyList<float> CurrentPeakLevels => Array.AsReadOnly((float[])_bandPeaks.Clone());
        public float CurrentLeftLevel => _leftLevel;
        public float CurrentRightLevel => _rightLevel;

        public SpectrumVisualizerControl()
        {
            ClipToBounds = true;
            SnapsToDevicePixels = true;
        }

        /// <summary>
        /// Обновляет сглаженные столбцы и падающие пики по новому снимку спектра.
        /// Возвращает true, пока на экране есть ненулевая энергия (нужен следующий кадр анимации).
        /// </summary>
        public bool UpdateFrame(AudioSpectrumSnapshot snapshot, bool isPlaying)
        {
            AudioSpectrumSnapshot effective = isPlaying && snapshot != null
                ? snapshot
                : AudioSpectrumSnapshot.Empty;

            bool anyEnergy = false;
            int sourceBands = effective.Bands != null ? effective.Bands.Count : 0;

            for (int i = 0; i < BandCount; i++)
            {
                float target = i < sourceBands ? effective.Bands[i] : 0f;
                StepChannel(target, ref _bandLevels[i], ref _bandPeaks[i], ref _bandPeakHold[i]);
                if (_bandLevels[i] > EnergyEpsilon || _bandPeaks[i] > EnergyEpsilon)
                    anyEnergy = true;
            }

            StepChannel(effective.LeftLevel, ref _leftLevel, ref _leftPeak, ref _leftPeakHold);
            StepChannel(effective.RightLevel, ref _rightLevel, ref _rightPeak, ref _rightPeakHold);

            if (_leftLevel > EnergyEpsilon || _rightLevel > EnergyEpsilon ||
                _leftPeak > EnergyEpsilon || _rightPeak > EnergyEpsilon)
            {
                anyEnergy = true;
            }

            if (!anyEnergy)
                ClearArrays();

            _hasActiveEnergy = anyEnergy;
            InvalidateVisual();
            return _hasActiveEnergy;
        }

        public void Reset()
        {
            ClearArrays();
            _hasActiveEnergy = false;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 1.0 || height <= 1.0)
                return;

            Brush bg = VisualizerBackground ?? DefaultBackgroundBrush;
            dc.DrawRectangle(bg, null, new Rect(0, 0, width, height));

            DrawBackgroundGrid(dc, width, height);

            switch (Mode)
            {
                case VisualizerMode.Off:
                    DrawOffLabel(dc, width, height);
                    break;

                case VisualizerMode.LevelOnly:
                    DrawLevelOnlyMode(dc, width, height);
                    break;

                case VisualizerMode.SpectrumAndLevel:
                default:
                    DrawSpectrumAndLevelMode(dc, width, height);
                    break;
            }
        }

        private void DrawBackgroundGrid(DrawingContext dc, double width, double height)
        {
            Brush gridBrush = GridLineBrush ?? DefaultGridBrush;
            var pen = new Pen(gridBrush, 1.0);
            pen.Freeze();

            int rows = 3;
            for (int r = 1; r <= rows; r++)
            {
                double y = Math.Round(height * r / (rows + 1)) + 0.5;
                dc.DrawLine(pen, new Point(0, y), new Point(width, y));
            }
        }

        private void DrawSpectrumAndLevelMode(DrawingContext dc, double width, double height)
        {
            const double padX = 4.0;
            const double padY = 3.0;
            double usableHeight = Math.Max(4.0, height - padY * 2.0);
            double meterAreaWidth = Math.Min(64.0, Math.Max(44.0, width * 0.20));
            double dividerX = Math.Round(width - meterAreaWidth - 4.0) + 0.5;
            double spectrumWidth = Math.Max(20.0, dividerX - padX - 4.0);

            // 20 логарифмических столбцов спектра FFT + пиковые «шапки».
            double slotWidth = spectrumWidth / BandCount;
            double barGap = slotWidth >= 5.0 ? 2.0 : 1.0;
            double barWidth = Math.Max(2.0, slotWidth - barGap);
            Brush peakBrush = PeakCapBrush ?? DefaultPeakBrush;

            for (int i = 0; i < BandCount; i++)
            {
                double x = padX + i * slotWidth;
                double levelHeight = _bandLevels[i] * usableHeight;

                if (levelHeight >= 1.0)
                {
                    double y = padY + (usableHeight - levelHeight);
                    dc.DrawRectangle(VerticalSpectrumBrush, null, new Rect(x, y, barWidth, levelHeight));
                    DrawVerticalSegments(dc, x, y, barWidth, levelHeight);
                }

                if (_bandPeaks[i] > EnergyEpsilon)
                {
                    double peakY = padY + (usableHeight - _bandPeaks[i] * usableHeight);
                    peakY = Math.Max(padY, Math.Min(padY + usableHeight - 2.0, peakY));
                    dc.DrawRectangle(peakBrush, null, new Rect(x, peakY, barWidth, 2.0));
                }
            }

            // Вертикальный разделитель перед компактной стерео-шкалой L/R.
            var dividerPen = new Pen(GridLineBrush ?? DefaultGridBrush, 1.0);
            dividerPen.Freeze();
            dc.DrawLine(dividerPen, new Point(dividerX, padY), new Point(dividerX, height - padY));

            double meterX = dividerX + 5.0;
            double meterWidth = Math.Max(12.0, width - meterX - padX);
            DrawCompactStereoMeters(dc, meterX, padY, meterWidth, usableHeight);
        }

        private void DrawCompactStereoMeters(DrawingContext dc, double x, double y, double width, double height)
        {
            double rowGap = 3.0;
            double barHeight = Math.Max(4.0, (height - rowGap) / 2.0);
            double labelWidth = 10.0;
            double barX = x + labelWidth;
            double barWidth = Math.Max(8.0, width - labelWidth);

            DrawHorizontalMeterRow(dc, "L", x, y, barX, barWidth, barHeight, _leftLevel, _leftPeak);
            DrawHorizontalMeterRow(dc, "R", x, y + barHeight + rowGap, barX, barWidth, barHeight, _rightLevel, _rightPeak);
        }

        private void DrawLevelOnlyMode(DrawingContext dc, double width, double height)
        {
            const double padX = 6.0;
            const double padY = 4.0;
            const double rowGap = 4.0;
            double usableHeight = Math.Max(8.0, height - padY * 2.0);
            double barHeight = Math.Max(6.0, (usableHeight - rowGap) / 2.0);
            double labelWidth = 14.0;
            double barX = padX + labelWidth;
            double barWidth = Math.Max(16.0, width - barX - padX);

            DrawHorizontalMeterRow(dc, "L", padX, padY, barX, barWidth, barHeight, _leftLevel, _leftPeak);
            DrawHorizontalMeterRow(dc, "R", padX, padY + barHeight + rowGap, barX, barWidth, barHeight, _rightLevel, _rightPeak);
        }

        private void DrawHorizontalMeterRow(
            DrawingContext dc,
            string label,
            double labelX,
            double y,
            double barX,
            double barWidth,
            double barHeight,
            float level,
            float peak)
        {
            FormattedText labelText = CreateFormattedText(label, 9.0, LabelForeground ?? DefaultLabelBrush);
            double labelY = y + Math.Max(0.0, (barHeight - labelText.Height) * 0.5);
            dc.DrawText(labelText, new Point(labelX, labelY));

            // Подложка трека уровня.
            dc.DrawRectangle(SegmentMaskBrush, null, new Rect(barX, y, barWidth, barHeight));

            double fillWidth = level * barWidth;
            if (fillWidth >= 1.0)
            {
                dc.DrawRectangle(HorizontalLevelBrush, null, new Rect(barX, y, fillWidth, barHeight));

                // Сегментация шкалы.
                for (double sx = barX + 5.0; sx < barX + fillWidth; sx += 5.0)
                    dc.DrawRectangle(SegmentMaskBrush, null, new Rect(sx, y, 1.0, barHeight));
            }

            if (peak > EnergyEpsilon)
            {
                double peakX = barX + peak * barWidth - 2.0;
                peakX = Math.Max(barX, Math.Min(barX + barWidth - 2.0, peakX));
                dc.DrawRectangle(PeakCapBrush ?? DefaultPeakBrush, null, new Rect(peakX, y, 2.0, barHeight));
            }
        }

        private void DrawOffLabel(DrawingContext dc, double width, double height)
        {
            string text = Properties.Resources.VisualizerModeOffLabel ?? "Визуализатор выкл";
            FormattedText formatted = CreateFormattedText(text, 10.0, LabelForeground ?? DefaultLabelBrush);
            double x = Math.Max(4.0, (width - formatted.Width) * 0.5);
            double y = Math.Max(2.0, (height - formatted.Height) * 0.5);
            dc.DrawText(formatted, new Point(x, y));
        }

        private static void DrawVerticalSegments(DrawingContext dc, double x, double y, double barWidth, double levelHeight)
        {
            double bottom = y + levelHeight;
            for (double sy = bottom - 3.0; sy > y + 1.0; sy -= 3.0)
                dc.DrawRectangle(SegmentMaskBrush, null, new Rect(x, sy, barWidth, 1.0));
        }

        private FormattedText CreateFormattedText(string text, double fontSize, Brush brush)
        {
            double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            return new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                fontSize,
                brush,
                pixelsPerDip);
        }

        private static void StepChannel(float target, ref float current, ref float peak, ref int holdFrames)
        {
            float clampedTarget = target < 0f ? 0f : (target > 1f ? 1f : target);
            if (clampedTarget >= current)
                current += (clampedTarget - current) * AttackFactor;
            else
                current = Math.Max(0f, current - BarDecayPerFrame);

            if (current < EnergyEpsilon)
                current = 0f;

            if (current >= peak)
            {
                peak = current;
                holdFrames = PeakHoldFrames;
            }
            else if (holdFrames > 0)
            {
                holdFrames--;
            }
            else
            {
                peak = Math.Max(current, peak - PeakDecayPerFrame);
            }

            if (peak < EnergyEpsilon)
                peak = 0f;
        }

        private void ClearArrays()
        {
            Array.Clear(_bandLevels, 0, _bandLevels.Length);
            Array.Clear(_bandPeaks, 0, _bandPeaks.Length);
            Array.Clear(_bandPeakHold, 0, _bandPeakHold.Length);
            _leftLevel = 0f;
            _rightLevel = 0f;
            _leftPeak = 0f;
            _rightPeak = 0f;
            _leftPeakHold = 0;
            _rightPeakHold = 0;
        }

        private static Brush CreateVerticalSpectrumBrush()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 1),
                EndPoint = new Point(0, 0)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0, 230, 118), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(118, 255, 3), 0.45));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 234, 0), 0.74));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 61, 0), 1.0));
            brush.Freeze();
            return brush;
        }

        private static Brush CreateHorizontalLevelBrush()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0, 230, 118), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(118, 255, 3), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 234, 0), 0.80));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 61, 0), 1.0));
            brush.Freeze();
            return brush;
        }

        private static Brush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
