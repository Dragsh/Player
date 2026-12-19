using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Task_4.Models;
using Task_4.Properties;

namespace Task_4.Views
{
    /// <summary>
    /// Лёгкий кастомный контрол визуализатора спектра (FFT) и стереоуровней L/R в стиле классического Winamp.
    /// Рисует напрямую через DrawingContext с замороженными кистями без создания дочерних UI-элементов.
    /// </summary>
    public sealed class SpectrumVisualizerControl : FrameworkElement
    {
        private const int BandCount = AudioSpectrumSnapshot.DefaultBandCount;
        private const int WaveformCount = AudioSpectrumSnapshot.DefaultWaveformCount;
        private const float AttackFactor = 0.72f;
        private const float BarDecayPerFrame = 0.085f;
        private const float PeakDecayPerFrame = 0.055f;
        private const float WaveformDecayFactor = 0.72f;
        private const int PeakHoldFrames = 6;
        private const float EnergyEpsilon = 0.002f;

        private static readonly Brush VerticalSpectrumBrush = CreateVerticalSpectrumBrush();
        private static readonly Brush HorizontalLevelBrush = CreateHorizontalLevelBrush();
        private static readonly Brush FireVerticalSpectrumBrush = CreateFireVerticalSpectrumBrush();
        private static readonly Brush FireHorizontalLevelBrush = CreateFireHorizontalLevelBrush();
        private static readonly Brush[] GradientPeakPalette = CreateGradientPeakPalette(16);
        private static readonly Brush[] FirePeakPalette = CreateFirePeakPalette(16);
        private static readonly Pen ClassicWavePen = CreateFrozenPen(Color.FromRgb(50, 238, 120), 1.6);
        private static readonly Pen ClassicWaveGlowPen = CreateFrozenPen(Color.FromArgb(80, 0, 230, 118), 3.4);
        private static readonly Pen FireWavePen = CreateFrozenPen(Color.FromRgb(255, 200, 55), 1.6);
        private static readonly Pen FireWaveGlowPen = CreateFrozenPen(Color.FromArgb(85, 255, 85, 0), 3.4);
        private static readonly Pen[] GradientWavePens = CreateGradientWavePens(16);
        private static readonly Brush DefaultSegmentMaskBrush = CreateFrozenBrush(Color.FromArgb(140, 8, 12, 10));
        private static readonly Brush DefaultMeterTrackBrush = CreateFrozenBrush(Color.FromArgb(140, 8, 12, 10));
        private static readonly Brush DefaultBackgroundBrush = CreateFrozenBrush(Color.FromRgb(12, 18, 22));
        private static readonly Brush DefaultGridBrush = CreateFrozenBrush(Color.FromArgb(45, 90, 140, 120));
        private static readonly Brush DefaultPeakBrush = CreateFrozenBrush(Color.FromRgb(235, 255, 240));
        private static readonly Brush DefaultLabelBrush = CreateFrozenBrush(Color.FromRgb(140, 195, 165));
        private static readonly Brush DefaultWaveTraceBrush = CreateFrozenBrush(Color.FromRgb(50, 238, 120));
        private static readonly Brush DefaultWaveGlowBrush = CreateFrozenBrush(Color.FromArgb(80, 0, 230, 118));
        private static readonly Brush DefaultFireWaveTraceBrush = CreateFrozenBrush(Color.FromRgb(255, 200, 55));
        private static readonly Brush DefaultFireWaveGlowBrush = CreateFrozenBrush(Color.FromArgb(85, 255, 85, 0));
        private static readonly Brush[] LightGradientPeakPalette = CreateLightGradientPeakPalette(16);
        private static readonly Brush[] LightFirePeakPalette = CreateLightFirePeakPalette(16);
        private static readonly Pen[] LightGradientWavePens = CreateLightGradientWavePens(16);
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

        public static readonly DependencyProperty VisualStyleProperty =
            DependencyProperty.Register(
                nameof(VisualStyle),
                typeof(VisualizerStyle),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    VisualizerStyle.Classic,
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

        public static readonly DependencyProperty SpectrumBarBrushProperty =
            DependencyProperty.Register(
                nameof(SpectrumBarBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    VerticalSpectrumBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty LevelMeterBrushProperty =
            DependencyProperty.Register(
                nameof(LevelMeterBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    HorizontalLevelBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FireSpectrumBarBrushProperty =
            DependencyProperty.Register(
                nameof(FireSpectrumBarBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    FireVerticalSpectrumBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FireLevelMeterBrushProperty =
            DependencyProperty.Register(
                nameof(FireLevelMeterBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    FireHorizontalLevelBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty WaveTraceBrushProperty =
            DependencyProperty.Register(
                nameof(WaveTraceBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultWaveTraceBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty WaveGlowBrushProperty =
            DependencyProperty.Register(
                nameof(WaveGlowBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultWaveGlowBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FireWaveTraceBrushProperty =
            DependencyProperty.Register(
                nameof(FireWaveTraceBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultFireWaveTraceBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FireWaveGlowBrushProperty =
            DependencyProperty.Register(
                nameof(FireWaveGlowBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultFireWaveGlowBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SegmentMaskBrushProperty =
            DependencyProperty.Register(
                nameof(SegmentMaskBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultSegmentMaskBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MeterTrackBrushProperty =
            DependencyProperty.Register(
                nameof(MeterTrackBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(
                    DefaultMeterTrackBrush,
                    FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly float[] _bandLevels = new float[BandCount];
        private readonly float[] _bandPeaks = new float[BandCount];
        private readonly int[] _bandPeakHold = new int[BandCount];
        private readonly float[] _waveformSamples = new float[WaveformCount];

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

        public VisualizerStyle VisualStyle
        {
            get => (VisualizerStyle)GetValue(VisualStyleProperty);
            set => SetValue(VisualStyleProperty, value);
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

        public Brush SpectrumBarBrush
        {
            get => (Brush)GetValue(SpectrumBarBrushProperty);
            set => SetValue(SpectrumBarBrushProperty, value);
        }

        public Brush LevelMeterBrush
        {
            get => (Brush)GetValue(LevelMeterBrushProperty);
            set => SetValue(LevelMeterBrushProperty, value);
        }

        public Brush FireSpectrumBarBrush
        {
            get => (Brush)GetValue(FireSpectrumBarBrushProperty);
            set => SetValue(FireSpectrumBarBrushProperty, value);
        }

        public Brush FireLevelMeterBrush
        {
            get => (Brush)GetValue(FireLevelMeterBrushProperty);
            set => SetValue(FireLevelMeterBrushProperty, value);
        }

        public Brush WaveTraceBrush
        {
            get => (Brush)GetValue(WaveTraceBrushProperty);
            set => SetValue(WaveTraceBrushProperty, value);
        }

        public Brush WaveGlowBrush
        {
            get => (Brush)GetValue(WaveGlowBrushProperty);
            set => SetValue(WaveGlowBrushProperty, value);
        }

        public Brush FireWaveTraceBrush
        {
            get => (Brush)GetValue(FireWaveTraceBrushProperty);
            set => SetValue(FireWaveTraceBrushProperty, value);
        }

        public Brush FireWaveGlowBrush
        {
            get => (Brush)GetValue(FireWaveGlowBrushProperty);
            set => SetValue(FireWaveGlowBrushProperty, value);
        }

        public Brush SegmentMaskBrush
        {
            get => (Brush)GetValue(SegmentMaskBrushProperty);
            set => SetValue(SegmentMaskBrushProperty, value);
        }

        public Brush MeterTrackBrush
        {
            get => (Brush)GetValue(MeterTrackBrushProperty);
            set => SetValue(MeterTrackBrushProperty, value);
        }

        public bool HasActiveEnergy => _hasActiveEnergy;
        public IReadOnlyList<float> CurrentBandLevels => Array.AsReadOnly((float[])_bandLevels.Clone());
        public IReadOnlyList<float> CurrentPeakLevels => Array.AsReadOnly((float[])_bandPeaks.Clone());
        public IReadOnlyList<float> CurrentWaveformSamples => Array.AsReadOnly((float[])_waveformSamples.Clone());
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

            IReadOnlyList<float> incomingWave = effective.Waveform;
            bool hasLiveWave = isPlaying && snapshot != null && snapshot.HasSignal && incomingWave != null && incomingWave.Count > 0;
            for (int i = 0; i < WaveformCount; i++)
            {
                if (hasLiveWave)
                {
                    float target = i < incomingWave.Count ? incomingWave[i] : 0f;
                    _waveformSamples[i] = _waveformSamples[i] * 0.25f + target * 0.75f;
                }
                else
                {
                    _waveformSamples[i] *= WaveformDecayFactor;
                }

                if (Math.Abs(_waveformSamples[i]) < EnergyEpsilon)
                    _waveformSamples[i] = 0f;
                else
                    anyEnergy = true;
            }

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

                case VisualizerMode.Oscilloscope:
                    DrawOscilloscopeAndLevelMode(dc, width, height);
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
            Brush barBrush = VisualStyle == VisualizerStyle.Fire
                ? (FireSpectrumBarBrush ?? FireVerticalSpectrumBrush)
                : (SpectrumBarBrush ?? VerticalSpectrumBrush);

            for (int i = 0; i < BandCount; i++)
            {
                double x = padX + i * slotWidth;
                double levelHeight = _bandLevels[i] * usableHeight;

                if (levelHeight >= 1.0)
                {
                    double y = padY + (usableHeight - levelHeight);
                    dc.DrawRectangle(barBrush, null, new Rect(x, y, barWidth, levelHeight));
                    DrawVerticalSegments(dc, x, y, barWidth, levelHeight);
                }

                if (_bandPeaks[i] > EnergyEpsilon)
                {
                    double peakY = padY + (usableHeight - _bandPeaks[i] * usableHeight);
                    peakY = Math.Max(padY, Math.Min(padY + usableHeight - 2.0, peakY));
                    Brush peakBrush = ResolvePeakBrush(_bandPeaks[i]);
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

        private void DrawOscilloscopeAndLevelMode(DrawingContext dc, double width, double height)
        {
            const double padX = 4.0;
            const double padY = 3.0;
            double usableHeight = Math.Max(4.0, height - padY * 2.0);
            double meterAreaWidth = Math.Min(64.0, Math.Max(44.0, width * 0.20));
            double dividerX = Math.Round(width - meterAreaWidth - 4.0) + 0.5;
            double scopeWidth = Math.Max(20.0, dividerX - padX - 4.0);
            double centerY = padY + usableHeight * 0.5;
            double halfAmp = usableHeight * 0.46;

            // Центральная нулевая ось осциллографа.
            var axisPen = new Pen(GridLineBrush ?? DefaultGridBrush, 1.0);
            axisPen.Freeze();
            dc.DrawLine(axisPen, new Point(padX, Math.Round(centerY) + 0.5), new Point(padX + scopeWidth, Math.Round(centerY) + 0.5));

            double stepX = scopeWidth / Math.Max(1, WaveformCount - 1);
            if (VisualStyle == VisualizerStyle.GradientPeaks)
            {
                Point prev = new Point(padX, centerY - _waveformSamples[0] * halfAmp);
                for (int i = 1; i < WaveformCount; i++)
                {
                    Point curr = new Point(padX + i * stepX, centerY - _waveformSamples[i] * halfAmp);
                    float localAmp = Math.Min(1f, Math.Max(Math.Abs(_waveformSamples[i - 1]), Math.Abs(_waveformSamples[i])) * 1.15f);
                    Pen segPen = ResolveGradientWavePen(localAmp);
                    dc.DrawLine(segPen, prev, curr);
                    prev = curr;
                }
            }
            else
            {
                var geometry = new StreamGeometry();
                using (StreamGeometryContext ctx = geometry.Open())
                {
                    ctx.BeginFigure(new Point(padX, centerY - _waveformSamples[0] * halfAmp), isFilled: false, isClosed: false);
                    for (int i = 1; i < WaveformCount; i++)
                        ctx.LineTo(new Point(padX + i * stepX, centerY - _waveformSamples[i] * halfAmp), isStroked: true, isSmoothJoin: true);
                }
                geometry.Freeze();

                Pen glowPen = VisualStyle == VisualizerStyle.Fire
                    ? CreateTracePen(FireWaveGlowBrush, FireWaveGlowPen, 3.4)
                    : CreateTracePen(WaveGlowBrush, ClassicWaveGlowPen, 3.4);
                Pen tracePen = VisualStyle == VisualizerStyle.Fire
                    ? CreateTracePen(FireWaveTraceBrush, FireWavePen, 1.6)
                    : CreateTracePen(WaveTraceBrush, ClassicWavePen, 1.6);
                dc.DrawGeometry(null, glowPen, geometry);
                dc.DrawGeometry(null, tracePen, geometry);
            }

            dc.DrawLine(axisPen, new Point(dividerX, padY), new Point(dividerX, height - padY));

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
            Brush maskBrush = SegmentMaskBrush ?? DefaultSegmentMaskBrush;
            dc.DrawRectangle(MeterTrackBrush ?? DefaultMeterTrackBrush, null, new Rect(barX, y, barWidth, barHeight));

            double fillWidth = level * barWidth;
            if (fillWidth >= 1.0)
            {
                Brush levelBrush = VisualStyle == VisualizerStyle.Fire
                    ? (FireLevelMeterBrush ?? FireHorizontalLevelBrush)
                    : (LevelMeterBrush ?? HorizontalLevelBrush);
                dc.DrawRectangle(levelBrush, null, new Rect(barX, y, fillWidth, barHeight));

                // Сегментация шкалы.
                for (double sx = barX + 5.0; sx < barX + fillWidth; sx += 5.0)
                    dc.DrawRectangle(maskBrush, null, new Rect(sx, y, 1.0, barHeight));
            }

            if (peak > EnergyEpsilon)
            {
                double peakX = barX + peak * barWidth - 2.0;
                peakX = Math.Max(barX, Math.Min(barX + barWidth - 2.0, peakX));
                dc.DrawRectangle(ResolvePeakBrush(peak), null, new Rect(peakX, y, 2.0, barHeight));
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

        private void DrawVerticalSegments(DrawingContext dc, double x, double y, double barWidth, double levelHeight)
        {
            Brush maskBrush = SegmentMaskBrush ?? DefaultSegmentMaskBrush;
            double bottom = y + levelHeight;
            for (double sy = bottom - 3.0; sy > y + 1.0; sy -= 3.0)
                dc.DrawRectangle(maskBrush, null, new Rect(x, sy, barWidth, 1.0));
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
            Array.Clear(_waveformSamples, 0, _waveformSamples.Length);
            _leftLevel = 0f;
            _rightLevel = 0f;
            _leftPeak = 0f;
            _rightPeak = 0f;
            _leftPeakHold = 0;
            _rightPeakHold = 0;
        }

        private bool IsLightCanvas()
        {
            if (VisualizerBackground is SolidColorBrush solid)
            {
                Color c = solid.Color;
                double luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
                return luminance > 0.55;
            }

            return false;
        }

        private Brush ResolvePeakBrush(float level)
        {
            bool isLight = IsLightCanvas();
            switch (VisualStyle)
            {
                case VisualizerStyle.GradientPeaks:
                {
                    Brush[] palette = isLight ? LightGradientPeakPalette : GradientPeakPalette;
                    return palette[MapLevelToPaletteIndex(level, palette.Length)];
                }
                case VisualizerStyle.Fire:
                {
                    Brush[] palette = isLight ? LightFirePeakPalette : FirePeakPalette;
                    return palette[MapLevelToPaletteIndex(level, palette.Length)];
                }
                case VisualizerStyle.Classic:
                default:
                    return PeakCapBrush ?? DefaultPeakBrush;
            }
        }

        private Pen ResolveGradientWavePen(float level)
        {
            Pen[] pens = IsLightCanvas() ? LightGradientWavePens : GradientWavePens;
            return pens[MapLevelToPaletteIndex(level, pens.Length)];
        }

        private static Pen CreateTracePen(Brush brush, Pen fallback, double thickness)
        {
            if (brush == null)
                return fallback;

            var pen = new Pen(brush, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            return pen;
        }

        private static Color InterpolateLightColor(double t)
        {
            if (t < 0.5)
                return LerpColor(Color.FromRgb(13, 148, 136), Color.FromRgb(2, 132, 199), t * 2.0);

            return LerpColor(Color.FromRgb(217, 119, 6), Color.FromRgb(220, 38, 38), (t - 0.5) * 2.0);
        }

        private static Brush[] CreateLightGradientPeakPalette(int steps)
        {
            var palette = new Brush[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                palette[i] = CreateFrozenBrush(InterpolateLightColor(t));
            }
            return palette;
        }

        private static Brush[] CreateLightFirePeakPalette(int steps)
        {
            var palette = new Brush[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                Color color = LerpColor(Color.FromRgb(153, 27, 27), Color.FromRgb(234, 88, 12), t);
                palette[i] = CreateFrozenBrush(color);
            }
            return palette;
        }

        private static Pen[] CreateLightGradientWavePens(int steps)
        {
            var pens = new Pen[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                pens[i] = CreateFrozenPen(InterpolateLightColor(t), 1.6);
            }
            return pens;
        }

        private static int MapLevelToPaletteIndex(float level, int count)
        {
            float clamped = level < 0f ? 0f : (level > 1f ? 1f : level);
            int idx = (int)Math.Round(clamped * (count - 1));
            return Math.Max(0, Math.Min(count - 1, idx));
        }

        private static Brush CreateFireVerticalSpectrumBrush()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 1),
                EndPoint = new Point(0, 0)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(183, 28, 28), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 87, 34), 0.45));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 179, 0), 0.78));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 245, 157), 1.0));
            brush.Freeze();
            return brush;
        }

        private static Brush CreateFireHorizontalLevelBrush()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(183, 28, 28), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 87, 34), 0.50));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 179, 0), 0.80));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 245, 157), 1.0));
            brush.Freeze();
            return brush;
        }

        private static Brush[] CreateGradientPeakPalette(int steps)
        {
            var palette = new Brush[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                palette[i] = CreateFrozenBrush(InterpolateWinampColor(t));
            }
            return palette;
        }

        private static Brush[] CreateFirePeakPalette(int steps)
        {
            var palette = new Brush[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                Color color = LerpColor(Color.FromRgb(255, 145, 0), Color.FromRgb(255, 250, 200), t);
                palette[i] = CreateFrozenBrush(color);
            }
            return palette;
        }

        private static Pen[] CreateGradientWavePens(int steps)
        {
            var pens = new Pen[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                pens[i] = CreateFrozenPen(InterpolateWinampColor(t), 1.6);
            }
            return pens;
        }

        private static Color InterpolateWinampColor(double t)
        {
            if (t < 0.5)
                return LerpColor(Color.FromRgb(0, 230, 118), Color.FromRgb(255, 234, 0), t * 2.0);

            return LerpColor(Color.FromRgb(255, 234, 0), Color.FromRgb(255, 61, 0), (t - 0.5) * 2.0);
        }

        private static Color LerpColor(Color a, Color b, double t)
        {
            double clamped = t < 0.0 ? 0.0 : (t > 1.0 ? 1.0 : t);
            byte r = (byte)Math.Round(a.R + (b.R - a.R) * clamped);
            byte g = (byte)Math.Round(a.G + (b.G - a.G) * clamped);
            byte bl = (byte)Math.Round(a.B + (b.B - a.B) * clamped);
            return Color.FromRgb(r, g, bl);
        }

        private static Pen CreateFrozenPen(Color color, double thickness)
        {
            var pen = new Pen(CreateFrozenBrush(color), thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            return pen;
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
