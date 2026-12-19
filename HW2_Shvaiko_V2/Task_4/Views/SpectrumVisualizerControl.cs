using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Task_4.Models;

namespace Task_4.Views
{
    /// <summary>
    /// Аппаратно-ускоренный 60+ FPS контрол визуализатора спектра (FFT), осциллографа и пикового VU-метра L/R.
    /// Рисует напрямую в DrawingVisual (VisualCollection) без создания дочерних UI-элементов и без аллокаций Pen на кадр.
    /// </summary>
    public sealed class SpectrumVisualizerControl : FrameworkElement
    {
        public const double ReferenceFrameSeconds = 1.0 / 30.0;

        private const int BandCount = AudioSpectrumSnapshot.DefaultBandCount;
        private const int WaveformCount = AudioSpectrumSnapshot.DefaultWaveformCount;
        private const float AttackFactor = 0.72f;
        private const float BarDecayPerFrame = 0.085f;
        private const float PeakDecayPerFrame = 0.055f;
        private const float WaveformDecayFactor = 0.72f;
        private const float PeakHoldReferenceFrames = 6f;
        private const float EnergyEpsilon = 0.002f;
        private const double MinDeltaTimeSeconds = 1.0 / 240.0;
        private const double MaxDeltaTimeSeconds = 0.05;

        private static readonly Brush VerticalSpectrumBrush = CreateVerticalSpectrumBrush();
        private static readonly Brush HorizontalLevelBrush = CreateHorizontalLevelBrush();
        private static readonly Brush FireVerticalSpectrumBrush = CreateFireVerticalSpectrumBrush();
        private static readonly Brush FireHorizontalLevelBrush = CreateFireHorizontalLevelBrush();
        private static readonly Brush[] GradientPeakPalette = CreateGradientPeakPalette(16);
        private static readonly Brush[] FirePeakPalette = CreateFirePeakPalette(16);
        private static readonly Pen ClassicWavePen = CreateFrozenPen(Color.FromRgb(50, 238, 120), 1.6);
        private static readonly Pen ClassicWaveGlowPen = CreateFrozenPen(Color.FromArgb(90, 0, 230, 118), 3.8);
        private static readonly Pen FireWavePen = CreateFrozenPen(Color.FromRgb(255, 200, 55), 1.6);
        private static readonly Pen FireWaveGlowPen = CreateFrozenPen(Color.FromArgb(95, 255, 85, 0), 3.8);
        private static readonly Pen[] GradientWavePens = CreateGradientWavePens(16);
        private static readonly Pen[] GradientWaveGlowPens = CreateGradientWaveGlowPens(16);
        private static readonly Brush DefaultSegmentMaskBrush = CreateFrozenBrush(Color.FromArgb(145, 6, 10, 14));
        private static readonly Brush DefaultMeterTrackBrush = CreateFrozenBrush(Color.FromArgb(130, 18, 28, 40));
        private static readonly Brush DefaultBackgroundBrush = CreateFrozenBrush(Color.FromRgb(6, 10, 14));
        private static readonly Brush DefaultGridBrush = CreateFrozenBrush(Color.FromArgb(52, 50, 200, 117));
        private static readonly Brush DefaultPeakBrush = CreateFrozenBrush(Color.FromRgb(235, 255, 240));
        private static readonly Brush DefaultLabelBrush = CreateFrozenBrush(Color.FromRgb(120, 210, 155));
        private static readonly Brush DefaultWaveTraceBrush = CreateFrozenBrush(Color.FromRgb(50, 238, 120));
        private static readonly Brush DefaultWaveGlowBrush = CreateFrozenBrush(Color.FromArgb(92, 0, 230, 118));
        private static readonly Brush DefaultFireWaveTraceBrush = CreateFrozenBrush(Color.FromRgb(255, 200, 55));
        private static readonly Brush DefaultFireWaveGlowBrush = CreateFrozenBrush(Color.FromArgb(96, 255, 85, 0));
        private static readonly Brush DefaultSpectrumGlowBrush = CreateFrozenBrush(Color.FromArgb(72, 0, 230, 118));
        private static readonly Brush DefaultFireSpectrumGlowBrush = CreateFrozenBrush(Color.FromArgb(82, 255, 109, 0));
        private static readonly Brush[] LightGradientPeakPalette = CreateLightGradientPeakPalette(16);
        private static readonly Brush[] LightFirePeakPalette = CreateLightFirePeakPalette(16);
        private static readonly Pen[] LightGradientWavePens = CreateLightGradientWavePens(16);
        private static readonly Pen[] LightGradientWaveGlowPens = CreateLightGradientWaveGlowPens(16);
        private static readonly Typeface LabelTypeface = new Typeface(
            new FontFamily("Consolas, Segoe UI, Verdana"),
            FontStyles.Normal,
            FontWeights.SemiBold,
            FontStretches.Normal);

        private static readonly (double Ratio, string Label)[] VuScaleTicks =
        {
            (0.20, "-24"),
            (0.45, "-12"),
            (0.68, "-6"),
            (0.84, "-3"),
            (0.98, "0dB")
        };

        public static readonly DependencyProperty ModeProperty =
            DependencyProperty.Register(
                nameof(Mode),
                typeof(VisualizerMode),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(VisualizerMode.SpectrumAndLevel, OnVisualPropertyChanged));

        public static readonly DependencyProperty VisualStyleProperty =
            DependencyProperty.Register(
                nameof(VisualStyle),
                typeof(VisualizerStyle),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(VisualizerStyle.Classic, OnVisualPropertyChanged));

        public static readonly DependencyProperty VisualizerBackgroundProperty =
            DependencyProperty.Register(
                nameof(VisualizerBackground),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultBackgroundBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty GridLineBrushProperty =
            DependencyProperty.Register(
                nameof(GridLineBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultGridBrush, OnPenBrushPropertyChanged));

        public static readonly DependencyProperty PeakCapBrushProperty =
            DependencyProperty.Register(
                nameof(PeakCapBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultPeakBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty LabelForegroundProperty =
            DependencyProperty.Register(
                nameof(LabelForeground),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultLabelBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty SpectrumBarBrushProperty =
            DependencyProperty.Register(
                nameof(SpectrumBarBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(VerticalSpectrumBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty LevelMeterBrushProperty =
            DependencyProperty.Register(
                nameof(LevelMeterBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(HorizontalLevelBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty FireSpectrumBarBrushProperty =
            DependencyProperty.Register(
                nameof(FireSpectrumBarBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(FireVerticalSpectrumBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty FireLevelMeterBrushProperty =
            DependencyProperty.Register(
                nameof(FireLevelMeterBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(FireHorizontalLevelBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty SpectrumGlowBrushProperty =
            DependencyProperty.Register(
                nameof(SpectrumGlowBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultSpectrumGlowBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty FireSpectrumGlowBrushProperty =
            DependencyProperty.Register(
                nameof(FireSpectrumGlowBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultFireSpectrumGlowBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty WaveTraceBrushProperty =
            DependencyProperty.Register(
                nameof(WaveTraceBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultWaveTraceBrush, OnPenBrushPropertyChanged));

        public static readonly DependencyProperty WaveGlowBrushProperty =
            DependencyProperty.Register(
                nameof(WaveGlowBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultWaveGlowBrush, OnPenBrushPropertyChanged));

        public static readonly DependencyProperty FireWaveTraceBrushProperty =
            DependencyProperty.Register(
                nameof(FireWaveTraceBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultFireWaveTraceBrush, OnPenBrushPropertyChanged));

        public static readonly DependencyProperty FireWaveGlowBrushProperty =
            DependencyProperty.Register(
                nameof(FireWaveGlowBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultFireWaveGlowBrush, OnPenBrushPropertyChanged));

        public static readonly DependencyProperty SegmentMaskBrushProperty =
            DependencyProperty.Register(
                nameof(SegmentMaskBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultSegmentMaskBrush, OnVisualPropertyChanged));

        public static readonly DependencyProperty MeterTrackBrushProperty =
            DependencyProperty.Register(
                nameof(MeterTrackBrush),
                typeof(Brush),
                typeof(SpectrumVisualizerControl),
                new FrameworkPropertyMetadata(DefaultMeterTrackBrush, OnVisualPropertyChanged));

        private readonly VisualCollection _visuals;
        private readonly DrawingVisual _canvasVisual;
        private readonly float[] _bandLevels = new float[BandCount];
        private readonly float[] _bandPeaks = new float[BandCount];
        private readonly float[] _bandPeakHold = new float[BandCount];
        private readonly float[] _waveformSamples = new float[WaveformCount];

        private float _leftLevel;
        private float _rightLevel;
        private float _leftPeak;
        private float _rightPeak;
        private float _leftPeakHold;
        private float _rightPeakHold;
        private float _bassEnergy;
        private float _overallEnergy;
        private bool _hasActiveEnergy;

        private Pen _cachedGridPen;
        private Pen _cachedWaveTracePen;
        private Pen _cachedWaveGlowPen;
        private Pen _cachedFireWaveTracePen;
        private Pen _cachedFireWaveGlowPen;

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

        public Brush SpectrumGlowBrush
        {
            get => (Brush)GetValue(SpectrumGlowBrushProperty);
            set => SetValue(SpectrumGlowBrushProperty, value);
        }

        public Brush FireSpectrumGlowBrush
        {
            get => (Brush)GetValue(FireSpectrumGlowBrushProperty);
            set => SetValue(FireSpectrumGlowBrushProperty, value);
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
        public float CurrentBassEnergy => _bassEnergy;
        public float CurrentOverallEnergy => _overallEnergy;

        protected override int VisualChildrenCount => _visuals.Count;

        public SpectrumVisualizerControl()
        {
            ClipToBounds = true;
            SnapsToDevicePixels = true;

            _canvasVisual = new DrawingVisual();
            _visuals = new VisualCollection(this) { _canvasVisual };

            Loaded += (_, __) => RenderToDrawingVisual();
        }

        protected override Visual GetVisualChild(int index)
        {
            if (index < 0 || index >= _visuals.Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            return _visuals[index];
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            RenderToDrawingVisual();
        }

        /// <summary>
        /// Обновляет сглаженные столбцы и падающие пики по новому снимку спектра с эталонным шагом кадра.
        /// Возвращает true, пока на экране есть ненулевая энергия (нужен следующий кадр анимации).
        /// </summary>
        public bool UpdateFrame(AudioSpectrumSnapshot snapshot, bool isPlaying)
        {
            return UpdateFrame(snapshot, isPlaying, ReferenceFrameSeconds);
        }

        /// <summary>
        /// Frame-rate-независимое обновление кадра визуализатора (60 / 120 / 144+ FPS) с учётом реального deltaTimeSeconds.
        /// </summary>
        public bool UpdateFrame(AudioSpectrumSnapshot snapshot, bool isPlaying, double deltaTimeSeconds)
        {
            double clampedDt = double.IsNaN(deltaTimeSeconds) || double.IsInfinity(deltaTimeSeconds) || deltaTimeSeconds <= 0.0
                ? ReferenceFrameSeconds
                : Math.Max(MinDeltaTimeSeconds, Math.Min(MaxDeltaTimeSeconds, deltaTimeSeconds));

            float stepScale = (float)(clampedDt / ReferenceFrameSeconds);
            float effectiveAttack = 1f - (float)Math.Pow(1.0 - AttackFactor, stepScale);
            float effectiveBarDecay = BarDecayPerFrame * stepScale;
            float effectivePeakDecay = PeakDecayPerFrame * stepScale;
            float waveAttack = 1f - (float)Math.Pow(0.25, stepScale);
            float waveDecay = (float)Math.Pow(WaveformDecayFactor, stepScale);

            AudioSpectrumSnapshot effective = isPlaying && snapshot != null
                ? snapshot
                : AudioSpectrumSnapshot.Empty;

            bool anyEnergy = false;
            int sourceBands = effective.Bands != null ? effective.Bands.Count : 0;

            for (int i = 0; i < BandCount; i++)
            {
                float target = i < sourceBands ? effective.Bands[i] : 0f;
                StepChannel(
                    target,
                    effectiveAttack,
                    effectiveBarDecay,
                    effectivePeakDecay,
                    stepScale,
                    ref _bandLevels[i],
                    ref _bandPeaks[i],
                    ref _bandPeakHold[i]);

                if (_bandLevels[i] > EnergyEpsilon || _bandPeaks[i] > EnergyEpsilon)
                    anyEnergy = true;
            }

            StepChannel(effective.LeftLevel, effectiveAttack, effectiveBarDecay, effectivePeakDecay, stepScale, ref _leftLevel, ref _leftPeak, ref _leftPeakHold);
            StepChannel(effective.RightLevel, effectiveAttack, effectiveBarDecay, effectivePeakDecay, stepScale, ref _rightLevel, ref _rightPeak, ref _rightPeakHold);

            IReadOnlyList<float> incomingWave = effective.Waveform;
            bool hasLiveWave = isPlaying && snapshot != null && snapshot.HasSignal && incomingWave != null && incomingWave.Count > 0;
            for (int i = 0; i < WaveformCount; i++)
            {
                if (hasLiveWave)
                {
                    float target = i < incomingWave.Count ? incomingWave[i] : 0f;
                    _waveformSamples[i] = _waveformSamples[i] * (1f - waveAttack) + target * waveAttack;
                }
                else
                {
                    _waveformSamples[i] *= waveDecay;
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

            // Вычисляем плавную низкочастотную и общую энергию для аудио-реактивной подсветки обложки.
            float rawBass = (_bandLevels[0] * 0.40f) + (_bandLevels[1] * 0.32f) + (_bandLevels[2] * 0.18f) + (_bandLevels[3] * 0.10f);
            float rawStereo = (_leftLevel + _rightLevel) * 0.5f;
            float bassTarget = rawBass > EnergyEpsilon ? rawBass : rawStereo;
            float energySmooth = 1f - (float)Math.Pow(0.68, stepScale);
            _bassEnergy += (bassTarget - _bassEnergy) * energySmooth;
            _overallEnergy += (rawStereo - _overallEnergy) * energySmooth;

            if (_bassEnergy < EnergyEpsilon)
                _bassEnergy = 0f;
            if (_overallEnergy < EnergyEpsilon)
                _overallEnergy = 0f;

            if (!anyEnergy)
                ClearArrays();

            _hasActiveEnergy = anyEnergy;
            RenderToDrawingVisual();
            return _hasActiveEnergy;
        }

        public void Reset()
        {
            ClearArrays();
            _hasActiveEnergy = false;
            RenderToDrawingVisual();
        }

        private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SpectrumVisualizerControl control)
                control.RenderToDrawingVisual();
        }

        private static void OnPenBrushPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SpectrumVisualizerControl control)
            {
                control.InvalidateCachedPens();
                control.RenderToDrawingVisual();
            }
        }

        private void InvalidateCachedPens()
        {
            _cachedGridPen = null;
            _cachedWaveTracePen = null;
            _cachedWaveGlowPen = null;
            _cachedFireWaveTracePen = null;
            _cachedFireWaveGlowPen = null;
        }

        private void RenderToDrawingVisual()
        {
            double width = ActualWidth;
            double height = ActualHeight;

            using (DrawingContext dc = _canvasVisual.RenderOpen())
            {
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
        }

        private Pen GetGridPen()
        {
            if (_cachedGridPen == null)
            {
                var pen = new Pen(GridLineBrush ?? DefaultGridBrush, 1.0);
                if (pen.CanFreeze)
                    pen.Freeze();
                _cachedGridPen = pen;
            }

            return _cachedGridPen;
        }

        private Pen GetWaveTracePen(bool isFire)
        {
            if (isFire)
            {
                if (_cachedFireWaveTracePen == null)
                    _cachedFireWaveTracePen = CreateTracePen(FireWaveTraceBrush, FireWavePen, 1.6);
                return _cachedFireWaveTracePen;
            }

            if (_cachedWaveTracePen == null)
                _cachedWaveTracePen = CreateTracePen(WaveTraceBrush, ClassicWavePen, 1.6);
            return _cachedWaveTracePen;
        }

        private Pen GetWaveGlowPen(bool isFire)
        {
            if (isFire)
            {
                if (_cachedFireWaveGlowPen == null)
                    _cachedFireWaveGlowPen = CreateTracePen(FireWaveGlowBrush, FireWaveGlowPen, 4.0);
                return _cachedFireWaveGlowPen;
            }

            if (_cachedWaveGlowPen == null)
                _cachedWaveGlowPen = CreateTracePen(WaveGlowBrush, ClassicWaveGlowPen, 4.0);
            return _cachedWaveGlowPen;
        }

        private void DrawBackgroundGrid(DrawingContext dc, double width, double height)
        {
            Pen pen = GetGridPen();
            int rows = 3;
            for (int r = 1; r <= rows; r++)
            {
                double y = Math.Round(height * r / (rows + 1)) + 0.5;
                dc.DrawLine(pen, new Point(0, y), new Point(width, y));
            }
        }

        private void DrawSpectrumAndLevelMode(DrawingContext dc, double width, double height)
        {
            const double padX = 5.0;
            const double padY = 4.0;
            double usableHeight = Math.Max(6.0, height - padY * 2.0);
            double meterAreaWidth = Math.Min(72.0, Math.Max(48.0, width * 0.21));
            double dividerX = Math.Round(width - meterAreaWidth - 5.0) + 0.5;
            double spectrumWidth = Math.Max(20.0, dividerX - padX - 5.0);

            double slotWidth = spectrumWidth / BandCount;
            double barGap = slotWidth >= 5.5 ? 2.0 : 1.0;
            double barWidth = Math.Max(2.0, slotWidth - barGap);
            bool isFire = VisualStyle == VisualizerStyle.Fire;
            Brush barBrush = isFire
                ? (FireSpectrumBarBrush ?? FireVerticalSpectrumBrush)
                : (SpectrumBarBrush ?? VerticalSpectrumBrush);
            Brush glowBrush = isFire
                ? (FireSpectrumGlowBrush ?? DefaultFireSpectrumGlowBrush)
                : (SpectrumGlowBrush ?? DefaultSpectrumGlowBrush);

            for (int i = 0; i < BandCount; i++)
            {
                double x = padX + i * slotWidth;
                double levelHeight = _bandLevels[i] * usableHeight;

                if (levelHeight >= 1.0)
                {
                    double y = padY + (usableHeight - levelHeight);

                    // Мягкий bloom-ореол вокруг активного столбца.
                    if (_bandLevels[i] > 0.08f)
                    {
                        double glowPad = 1.6;
                        double glowTop = Math.Max(padY - 1.0, y - 1.5);
                        double glowHeight = Math.Min(usableHeight + 2.0, levelHeight + 2.5);
                        dc.DrawRoundedRectangle(
                            glowBrush,
                            null,
                            new Rect(x - glowPad, glowTop, barWidth + glowPad * 2.0, glowHeight),
                            2.5,
                            2.5);
                    }

                    dc.DrawRoundedRectangle(barBrush, null, new Rect(x, y, barWidth, levelHeight), 1.4, 1.4);
                    DrawVerticalSegments(dc, x, y, barWidth, levelHeight);
                }

                if (_bandPeaks[i] > EnergyEpsilon)
                {
                    double peakY = padY + (usableHeight - _bandPeaks[i] * usableHeight);
                    peakY = Math.Max(padY, Math.Min(padY + usableHeight - 2.0, peakY));
                    Brush peakBrush = ResolvePeakBrush(_bandPeaks[i]);
                    dc.DrawRoundedRectangle(glowBrush, null, new Rect(x - 1.0, peakY - 1.0, barWidth + 2.0, 4.0), 1.5, 1.5);
                    dc.DrawRoundedRectangle(peakBrush, null, new Rect(x, peakY, barWidth, 2.2), 1.0, 1.0);
                }
            }

            dc.DrawLine(GetGridPen(), new Point(dividerX, padY), new Point(dividerX, height - padY));

            double meterX = dividerX + 5.0;
            double meterWidth = Math.Max(14.0, width - meterX - padX);
            DrawCompactStereoMeters(dc, meterX, padY, meterWidth, usableHeight);
        }

        private void DrawOscilloscopeAndLevelMode(DrawingContext dc, double width, double height)
        {
            const double padX = 5.0;
            const double padY = 4.0;
            double usableHeight = Math.Max(6.0, height - padY * 2.0);
            double meterAreaWidth = Math.Min(72.0, Math.Max(48.0, width * 0.21));
            double dividerX = Math.Round(width - meterAreaWidth - 5.0) + 0.5;
            double scopeWidth = Math.Max(20.0, dividerX - padX - 5.0);
            double centerY = padY + usableHeight * 0.5;
            double halfAmp = usableHeight * 0.46;

            Pen axisPen = GetGridPen();
            dc.DrawLine(axisPen, new Point(padX, Math.Round(centerY) + 0.5), new Point(padX + scopeWidth, Math.Round(centerY) + 0.5));

            double stepX = scopeWidth / Math.Max(1, WaveformCount - 1);
            if (VisualStyle == VisualizerStyle.GradientPeaks)
            {
                Point prev = new Point(padX, centerY - _waveformSamples[0] * halfAmp);
                for (int i = 1; i < WaveformCount; i++)
                {
                    Point curr = new Point(padX + i * stepX, centerY - _waveformSamples[i] * halfAmp);
                    float localAmp = Math.Min(1f, Math.Max(Math.Abs(_waveformSamples[i - 1]), Math.Abs(_waveformSamples[i])) * 1.15f);
                    dc.DrawLine(ResolveGradientWaveGlowPen(localAmp), prev, curr);
                    dc.DrawLine(ResolveGradientWavePen(localAmp), prev, curr);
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

                bool isFire = VisualStyle == VisualizerStyle.Fire;
                dc.DrawGeometry(null, GetWaveGlowPen(isFire), geometry);
                dc.DrawGeometry(null, GetWaveTracePen(isFire), geometry);
            }

            dc.DrawLine(axisPen, new Point(dividerX, padY), new Point(dividerX, height - padY));

            double meterX = dividerX + 5.0;
            double meterWidth = Math.Max(14.0, width - meterX - padX);
            DrawCompactStereoMeters(dc, meterX, padY, meterWidth, usableHeight);
        }

        private void DrawCompactStereoMeters(DrawingContext dc, double x, double y, double width, double height)
        {
            double rowGap = 4.0;
            double barHeight = Math.Max(6.0, (height - rowGap) / 2.0);
            double labelWidth = 10.0;
            double barX = x + labelWidth;
            double barWidth = Math.Max(10.0, width - labelWidth);

            DrawHorizontalMeterRow(dc, "L", x, y, barX, barWidth, barHeight, _leftLevel, _leftPeak);
            DrawHorizontalMeterRow(dc, "R", x, y + barHeight + rowGap, barX, barWidth, barHeight, _rightLevel, _rightPeak);
        }

        private void DrawLevelOnlyMode(DrawingContext dc, double width, double height)
        {
            const double padX = 7.0;
            const double padTop = 4.0;
            const double scaleFooterHeight = 11.0;
            const double rowGap = 4.0;
            double meterAreaHeight = Math.Max(14.0, height - padTop - scaleFooterHeight - 2.0);
            double barHeight = Math.Max(6.0, (meterAreaHeight - rowGap) / 2.0);
            double labelWidth = 14.0;
            double barX = padX + labelWidth;
            double barWidth = Math.Max(20.0, width - barX - padX);

            DrawHorizontalMeterRow(dc, "L", padX, padTop, barX, barWidth, barHeight, _leftLevel, _leftPeak);
            DrawHorizontalMeterRow(dc, "R", padX, padTop + barHeight + rowGap, barX, barWidth, barHeight, _rightLevel, _rightPeak);

            // Калиброванная шкала dB для пикового VU-метра L/R.
            double tickTop = padTop + meterAreaHeight + 1.0;
            Pen tickPen = GetGridPen();
            Brush labelBrush = LabelForeground ?? DefaultLabelBrush;

            foreach ((double ratio, string label) in VuScaleTicks)
            {
                double tx = Math.Round(barX + barWidth * ratio) + 0.5;
                dc.DrawLine(tickPen, new Point(tx, tickTop), new Point(tx, tickTop + 2.5));

                FormattedText formatted = CreateFormattedText(label, 7.8, labelBrush);
                double textX = Math.Max(barX, Math.Min(barX + barWidth - formatted.Width, tx - formatted.Width * 0.5));
                dc.DrawText(formatted, new Point(textX, tickTop + 1.0));
            }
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

            Brush maskBrush = SegmentMaskBrush ?? DefaultSegmentMaskBrush;
            dc.DrawRoundedRectangle(MeterTrackBrush ?? DefaultMeterTrackBrush, null, new Rect(barX, y, barWidth, barHeight), 2.0, 2.0);

            double fillWidth = level * barWidth;
            bool isFire = VisualStyle == VisualizerStyle.Fire;
            Brush glowBrush = isFire
                ? (FireSpectrumGlowBrush ?? DefaultFireSpectrumGlowBrush)
                : (SpectrumGlowBrush ?? DefaultSpectrumGlowBrush);

            if (fillWidth >= 1.0)
            {
                if (level > 0.08f)
                {
                    dc.DrawRoundedRectangle(
                        glowBrush,
                        null,
                        new Rect(barX - 0.5, y - 1.0, Math.Min(barWidth + 1.5, fillWidth + 2.0), barHeight + 2.0),
                        2.5,
                        2.5);
                }

                Brush levelBrush = isFire
                    ? (FireLevelMeterBrush ?? FireHorizontalLevelBrush)
                    : (LevelMeterBrush ?? HorizontalLevelBrush);
                dc.DrawRoundedRectangle(levelBrush, null, new Rect(barX, y, fillWidth, barHeight), 2.0, 2.0);

                for (double sx = barX + 5.0; sx < barX + fillWidth; sx += 5.0)
                    dc.DrawRectangle(maskBrush, null, new Rect(sx, y, 1.0, barHeight));
            }

            if (peak > EnergyEpsilon)
            {
                double peakX = barX + peak * barWidth - 2.2;
                peakX = Math.Max(barX, Math.Min(barX + barWidth - 2.2, peakX));
                dc.DrawRoundedRectangle(glowBrush, null, new Rect(peakX - 1.0, y - 1.0, 4.2, barHeight + 2.0), 1.5, 1.5);
                dc.DrawRoundedRectangle(ResolvePeakBrush(peak), null, new Rect(peakX, y, 2.2, barHeight), 1.0, 1.0);
            }
        }

        private void DrawOffLabel(DrawingContext dc, double width, double height)
        {
            string text = Properties.Resources.VisualizerModeOffLabel ?? "Визуализатор выкл";
            FormattedText formatted = CreateFormattedText(text, 10.5, LabelForeground ?? DefaultLabelBrush);
            double x = Math.Max(4.0, (width - formatted.Width) * 0.5);
            double y = Math.Max(2.0, (height - formatted.Height) * 0.5);
            dc.DrawText(formatted, new Point(x, y));
        }

        private void DrawVerticalSegments(DrawingContext dc, double x, double y, double barWidth, double levelHeight)
        {
            Brush maskBrush = SegmentMaskBrush ?? DefaultSegmentMaskBrush;
            double bottom = y + levelHeight;
            for (double sy = bottom - 3.5; sy > y + 1.0; sy -= 3.5)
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

        private static void StepChannel(
            float target,
            float effectiveAttack,
            float effectiveBarDecay,
            float effectivePeakDecay,
            float stepScale,
            ref float current,
            ref float peak,
            ref float holdRemaining)
        {
            float clampedTarget = target < 0f ? 0f : (target > 1f ? 1f : target);
            if (clampedTarget >= current)
                current += (clampedTarget - current) * effectiveAttack;
            else
                current = Math.Max(0f, current - effectiveBarDecay);

            if (current < EnergyEpsilon)
                current = 0f;

            if (current >= peak)
            {
                peak = current;
                holdRemaining = PeakHoldReferenceFrames;
            }
            else if (holdRemaining > 0f)
            {
                holdRemaining = Math.Max(0f, holdRemaining - stepScale);
            }
            else
            {
                peak = Math.Max(current, peak - effectivePeakDecay);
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
            _leftPeakHold = 0f;
            _rightPeakHold = 0f;
            _bassEnergy = 0f;
            _overallEnergy = 0f;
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

        private Pen ResolveGradientWaveGlowPen(float level)
        {
            Pen[] pens = IsLightCanvas() ? LightGradientWaveGlowPens : GradientWaveGlowPens;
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
            if (pen.CanFreeze)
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

        private static Pen[] CreateLightGradientWaveGlowPens(int steps)
        {
            var pens = new Pen[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                Color c = InterpolateLightColor(t);
                pens[i] = CreateFrozenPen(Color.FromArgb(65, c.R, c.G, c.B), 3.8);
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

        private static Pen[] CreateGradientWaveGlowPens(int steps)
        {
            var pens = new Pen[steps];
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / (steps - 1);
                Color c = InterpolateWinampColor(t);
                pens[i] = CreateFrozenPen(Color.FromArgb(80, c.R, c.G, c.B), 3.8);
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
