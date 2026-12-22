using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Task_4.Models;
using Task_4.ViewModels;

namespace Task_4.Views
{
    /// <summary>
    /// View-слой главного окна: транслирует UI-жесты (Drag&amp;Drop, перемотка, бегущая строка) в команды ViewModel,
    /// управляет WindowChrome/DWM, 60+ FPS циклом визуализатора и XAML-анимациями.
    /// </summary>
    public partial class MainWindow : Window
    {
        private const double MarqueeSpeedPixelsPerSecond = 45.0;
        private const double MinMarqueeDurationSeconds = 6.0;
        private const double MarqueeOverflowTolerance = 2.0;
        private const double MarqueeStaticLeftOffset = 6.0;
        private const double NormalMinWidth = 400.0;
        private const double NormalMinHeight = 400.0;
        private const double ShadeWindowHeight = 38.0;
        private const double CompactArtworkWindowSize = 262.0;
        private const int EqualizerExpandDurationMs = 220;
        private const int EqualizerCollapseDurationMs = 200;
        private const string InternalTrackDragFormat = "Task_4.InternalTrackDrag";

        private static readonly Brush MarqueeEdgeFadeMask = CreateMarqueeEdgeFadeMask();

        private readonly MainViewModel _viewModel;
        private readonly Stopwatch _renderStopwatch = new Stopwatch();
        private readonly DispatcherTimer _sleepTimer;
        private int _equalizerAnimationVersion;
        private bool _isRenderingHooked;
        private bool _isCoverBreathingActive;
        private double _lastRenderTimestampSeconds;
        private bool _isSyncingSelection;
        private bool _restorePlaylistFocusOnNextSync;
        private double _expandedWindowWidth = 420.0;
        private double _expandedWindowHeight = 510.0;
        private WindowViewMode _appliedWindowMode = WindowViewMode.Normal;
        private bool _allowRealClose;
        private WindowState _lastNonMinimizedWindowState = WindowState.Normal;
        private Point _playlistDragStartPoint;
        private TrackItem _playlistDragCandidate;
        private TrackItem _deferredSingleSelectTrack;
        private PlaylistDropInsertionAdorner _dropInsertionAdorner;
        private UIElement _dropInsertionAdornedElement;
        private int _pendingDropInsertionSlot = -1;

        public MainWindow(MainViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
            if (TrayOptionsMenu != null)
                TrayOptionsMenu.DataContext = _viewModel;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            _viewModel.Equalizer.PropertyChanged += Equalizer_PropertyChanged;
            _viewModel.SelectionSyncRequested += ViewModel_SelectionSyncRequested;
            _viewModel.ScrollToTrackRequested += ViewModel_ScrollToTrackRequested;
            _viewModel.OpenAudioSettingsRequested += ViewModel_OpenAudioSettingsRequested;
            _viewModel.WindowBoundsRestored += ViewModel_WindowBoundsRestored;
            _viewModel.HideToTrayRequested += ViewModel_HideToTrayRequested;
            _viewModel.RestoreWindowRequested += ViewModel_RestoreWindowRequested;
            _viewModel.ToggleWindowActivationRequested += ViewModel_ToggleWindowActivationRequested;
            _viewModel.ExitRequested += ViewModel_ExitRequested;

            _sleepTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _sleepTimer.Tick += SleepTimer_Tick;

            ThemeManager.ApplyTheme(_viewModel.Theme, Resources);
            ThemeManager.ApplyDynamicAccent(_viewModel.EffectiveDynamicAccentSeedColor, animate: false, fallbackDictionary: Resources);
            Topmost = _viewModel.AlwaysOnTop;

            if (_viewModel.SelectedTrackCount > 0)
                SyncListBoxSelectionFromViewModel();

            if (_viewModel.WindowBounds != null)
                ApplyRestoredWindowBounds(_viewModel.WindowBounds);

            if (_viewModel.WindowMode != WindowViewMode.Normal)
                ApplyWindowMode(_viewModel.WindowMode);

            ApplyEqualizerExpandedState(_viewModel.Equalizer.IsExpanded, animate: false);
            UpdateWindowChromeState();
            SyncVisualizerRenderLoop();

            // Регистрируем с handledEventsToo=true, т.к. WPF Slider при IsMoveToPointEnabled=True
            // перехватывает PreviewMouseLeftButtonDown и выставляет e.Handled = true ещё до instance-обработчиков.
            SbProgress.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(SbProgress_PreviewMouseLeftButtonDown),
                handledEventsToo: true);

            SbCompactProgress.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(SbProgress_PreviewMouseLeftButtonDown),
                handledEventsToo: true);
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            NativeWindowThemeHelper.ApplyWindowTheme(this, _viewModel.Theme == AppTheme.Dark);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _viewModel.AttachSystemMediaTransportControls(hwnd);
            UpdateWindowChromeState();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateMarqueeAnimation();
            UpdateShadeMarqueeAnimation();
            await _viewModel.InitializeAsync();
            NativeWindowThemeHelper.ApplyWindowTheme(this, _viewModel.Theme == AppTheme.Dark);
            ThemeManager.ApplyDynamicAccent(_viewModel.EffectiveDynamicAccentSeedColor, animate: false, fallbackDictionary: Resources);
            Topmost = _viewModel.AlwaysOnTop;
            ApplyWindowMode(_viewModel.WindowMode);
            ApplyEqualizerExpandedState(_viewModel.Equalizer.IsExpanded, animate: false);
            UpdateWindowChromeState();
            UpdateMarqueeAnimation();
            UpdateShadeMarqueeAnimation();
            SyncVisualizerRenderLoop();
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (WindowState != WindowState.Minimized)
            {
                _lastNonMinimizedWindowState = WindowState;
            }
            else if (_viewModel.MinimizeToTray && _viewModel.IsTrayAvailable && !_viewModel.IsWindowHiddenToTray)
            {
                HideWindowToTray();
                return;
            }

            UpdateWindowChromeState();
            SyncVisualizerRenderLoop();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_allowRealClose &&
                _viewModel.CloseToTray &&
                _viewModel.IsTrayAvailable &&
                !_viewModel.IsWindowHiddenToTray)
            {
                e.Cancel = true;
                HideWindowToTray();
                return;
            }

            DetachVisualizerRenderLoop();
            StopCoverArtBreathingGlow();
            _equalizerAnimationVersion++;
            EqualizerBodyScale?.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            EqualizerBody?.BeginAnimation(UIElement.OpacityProperty, null);
            EqualizerChevronRotate?.BeginAnimation(RotateTransform.AngleProperty, null);
            _sleepTimer.Stop();
            _sleepTimer.Tick -= SleepTimer_Tick;
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _viewModel.Equalizer.PropertyChanged -= Equalizer_PropertyChanged;
            _viewModel.SelectionSyncRequested -= ViewModel_SelectionSyncRequested;
            _viewModel.ScrollToTrackRequested -= ViewModel_ScrollToTrackRequested;
            _viewModel.OpenAudioSettingsRequested -= ViewModel_OpenAudioSettingsRequested;
            _viewModel.WindowBoundsRestored -= ViewModel_WindowBoundsRestored;
            _viewModel.HideToTrayRequested -= ViewModel_HideToTrayRequested;
            _viewModel.RestoreWindowRequested -= ViewModel_RestoreWindowRequested;
            _viewModel.ToggleWindowActivationRequested -= ViewModel_ToggleWindowActivationRequested;
            _viewModel.ExitRequested -= ViewModel_ExitRequested;
            TrackDetailsPopup.IsOpen = false;
            TxbTrekInfo.BeginAnimation(Canvas.LeftProperty, null);
            TxbShadeTrackInfo?.BeginAnimation(Canvas.LeftProperty, null);

            if (!_viewModel.IsWindowHiddenToTray || _viewModel.WindowBounds == null)
            {
                WindowBounds capturedBounds = CaptureCurrentWindowBounds();
                if (capturedBounds != null)
                    _viewModel.UpdateWindowBounds(capturedBounds);
            }

            _viewModel.Shutdown();
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void BtnMaximizeRestore_Click(object sender, RoutedEventArgs e)
        {
            if (_appliedWindowMode != WindowViewMode.Normal)
                return;

            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ModeButton_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (sender is FrameworkElement element && element.ContextMenu != null)
                element.ContextMenu.DataContext = _viewModel;
        }

        private void CompactArtworkCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            DependencyObject source = e.OriginalSource as DependencyObject;
            if (FindAncestor<ButtonBase>(source) != null || FindAncestor<Slider>(source) != null)
                return;

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void UpdateWindowChromeState()
        {
            bool isMaximized = WindowState == WindowState.Maximized;

            if (WindowChromeRootBorder != null)
            {
                WindowChromeRootBorder.Padding = isMaximized
                    ? NativeWindowThemeHelper.GetMaximizedWindowPadding(this)
                    : new Thickness(0);
                WindowChromeRootBorder.BorderThickness = isMaximized
                    ? new Thickness(0)
                    : new Thickness(1);
            }

            if (MaximizeGlyph != null && RestoreGlyph != null)
            {
                MaximizeGlyph.Visibility = isMaximized ? Visibility.Collapsed : Visibility.Visible;
                RestoreGlyph.Visibility = isMaximized ? Visibility.Visible : Visibility.Collapsed;
            }

            if (BtnMaximizeRestore != null)
            {
                BtnMaximizeRestore.ToolTip = isMaximized ? "Восстановить" : "Развернуть";
                BtnMaximizeRestore.IsEnabled = _appliedWindowMode == WindowViewMode.Normal;
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key effectiveKey = e.Key == Key.System ? e.SystemKey : e.Key;

            if (effectiveKey == Key.Delete &&
                LbxTreks.IsKeyboardFocusWithin &&
                _viewModel.RemoveSelectedTrackCommand.CanExecute(null))
            {
                _restorePlaylistFocusOnNextSync = true;
                return;
            }

            if (TryHandleShortcutKey(effectiveKey, Keyboard.Modifiers, e.OriginalSource as DependencyObject))
                e.Handled = true;
        }

        private bool TryHandleShortcutKey(Key key, ModifierKeys modifiers, DependencyObject originalSource)
        {
            DependencyObject source = originalSource ?? Keyboard.FocusedElement as DependencyObject;

            if (modifiers == ModifierKeys.Control && key == Key.F)
            {
                FocusPlaylistSearch();
                return true;
            }

            if (IsTextInputElement(source) || IsInsideMenu(source))
                return false;

            if (modifiers == ModifierKeys.Alt)
            {
                switch (key)
                {
                    case Key.Up:
                        return ExecuteCommandIfPossible(_viewModel.MoveSelectedTracksUpCommand);
                    case Key.Down:
                        return ExecuteCommandIfPossible(_viewModel.MoveSelectedTracksDownCommand);
                    default:
                        return false;
                }
            }

            if (modifiers == ModifierKeys.Control)
            {
                switch (key)
                {
                    case Key.Up:
                        return ExecuteCommandIfPossible(_viewModel.VolumeUpCommand);
                    case Key.Down:
                        return ExecuteCommandIfPossible(_viewModel.VolumeDownCommand);
                    case Key.Right:
                        return ExecuteCommandIfPossible(_viewModel.SeekForwardCommand);
                    case Key.Left:
                        return ExecuteCommandIfPossible(_viewModel.SeekBackwardCommand);
                    default:
                        return false;
                }
            }

            if (modifiers != ModifierKeys.None)
                return false;

            ComboBox comboBox = FindComboBoxOwner(source);
            if (CmbEqualizerPreset.IsDropDownOpen || (comboBox != null && comboBox.IsDropDownOpen))
                return false;

            switch (key)
            {
                case Key.Space:
                    ExecuteCommandIfPossible(_viewModel.TogglePlayPauseCommand);
                    return true;

                case Key.M:
                    return ExecuteCommandIfPossible(_viewModel.ToggleMuteCommand);

                case Key.R:
                    return ExecuteCommandIfPossible(_viewModel.CycleRepeatModeCommand);

                case Key.S:
                    return ExecuteCommandIfPossible(_viewModel.ToggleShuffleCommand);

                case Key.Enter:
                    if (FindAncestor<ListBox>(source) == LbxTreks)
                        return ExecuteCommandIfPossible(_viewModel.PlaySelectedCommand);
                    return false;

                case Key.F2:
                    return ExecuteCommandIfPossible(_viewModel.EditSelectedTrackTagsCommand);

                case Key.Right:
                    if (ShouldReserveHorizontalArrows(source, comboBox))
                        return false;
                    return ExecuteCommandIfPossible(_viewModel.SeekForwardCommand);

                case Key.Left:
                    if (ShouldReserveHorizontalArrows(source, comboBox))
                        return false;
                    return ExecuteCommandIfPossible(_viewModel.SeekBackwardCommand);

                case Key.Up:
                    if (ShouldReserveVerticalArrows(source, comboBox))
                        return false;
                    return ExecuteCommandIfPossible(_viewModel.VolumeUpCommand);

                case Key.Down:
                    if (ShouldReserveVerticalArrows(source, comboBox))
                        return false;
                    return ExecuteCommandIfPossible(_viewModel.VolumeDownCommand);

                default:
                    return false;
            }
        }

        private bool ShouldReserveHorizontalArrows(DependencyObject source, ComboBox comboBox)
        {
            if (comboBox != null)
                return true;

            Slider slider = FindAncestor<Slider>(source);
            return slider != null &&
                   !ReferenceEquals(slider, SbProgress) &&
                   !ReferenceEquals(slider, SbCompactProgress) &&
                   slider.Orientation == Orientation.Horizontal;
        }

        private static bool ShouldReserveVerticalArrows(DependencyObject source, ComboBox comboBox)
        {
            if (comboBox != null)
                return true;

            if (FindAncestor<ListBox>(source) != null)
                return true;

            Slider slider = FindAncestor<Slider>(source);
            return slider != null && slider.Orientation == Orientation.Vertical;
        }

        private static bool ExecuteCommandIfPossible(ICommand command)
        {
            if (command == null || !command.CanExecute(null))
                return false;

            command.Execute(null);
            return true;
        }

        private static bool IsTextInputElement(DependencyObject source)
        {
            return FindAncestor<TextBoxBase>(source) != null || FindAncestor<PasswordBox>(source) != null;
        }

        private static bool IsInsideMenu(DependencyObject source)
        {
            return FindAncestor<MenuBase>(source) != null || FindAncestor<MenuItem>(source) != null;
        }

        private static ComboBox FindComboBoxOwner(DependencyObject source)
        {
            ComboBox direct = FindAncestor<ComboBox>(source);
            if (direct != null)
                return direct;

            ComboBoxItem item = FindAncestor<ComboBoxItem>(source);
            if (item != null)
                return ItemsControl.ItemsControlFromItemContainer(item) as ComboBox;

            return null;
        }

        private static T FindAncestor<T>(DependencyObject source) where T : DependencyObject
        {
            DependencyObject current = source;
            while (current != null)
            {
                if (current is T match)
                    return match;

                DependencyObject parent = null;
                if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                    parent = VisualTreeHelper.GetParent(current);

                if (parent == null)
                    parent = LogicalTreeHelper.GetParent(current);

                current = parent;
            }

            return null;
        }

        private void SliderProgres_DragStarted(object sender, DragStartedEventArgs e)
        {
            _viewModel.BeginSeek();
        }

        private void SliderProgres_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            _viewModel.EndSeek();
        }

        private void SbProgress_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_viewModel.HasLoadedMedia)
                return;

            Slider slider = sender as Slider ?? SbProgress;
            var track = slider.Template?.FindName("PART_Track", slider) as Track;
            if (track?.Thumb != null && IsDescendantOf(e.OriginalSource as DependencyObject, track.Thumb))
                return;

            double targetSeconds;
            if (e.Handled)
            {
                // При IsMoveToPointEnabled=True базовый Slider.OnPreviewMouseLeftButtonDown уже точно
                // вычислил и записал новую позицию в slider.Value. Повторный вызов Track.ValueFromPoint
                // до прохода Arrange сложил бы смещение повторно (Value + delta от старого ThumbCenterOffset).
                targetSeconds = slider.Value;
            }
            else if (TryCalculateExactTrackValue(slider, track, e, out double calculated))
            {
                targetSeconds = calculated;
            }
            else
            {
                targetSeconds = slider.Value;
            }

            _viewModel.SeekTo(targetSeconds);
            e.Handled = true;
        }

        private static bool TryCalculateExactTrackValue(Slider slider, Track track, MouseButtonEventArgs e, out double value)
        {
            value = slider.Value;
            if (track == null || track.ActualWidth <= 0)
                return false;

            double thumbWidth = track.Thumb != null ? track.Thumb.ActualWidth : 0;
            double usableWidth = track.ActualWidth - thumbWidth;
            if (usableWidth <= 0)
                return false;

            Point pt = e.GetPosition(track);
            double ratio = (pt.X - (thumbWidth / 2.0)) / usableWidth;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;

            value = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsDescendantOf(DependencyObject source, DependencyObject ancestor)
        {
            DependencyObject current = source;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor))
                    return true;

                if (!(current is Visual))
                    return false;

                current = VisualTreeHelper.GetParent(current);
            }

            return false;
        }

        private void SbProgress_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.PageUp ||
                e.Key == Key.PageDown ||
                e.Key == Key.Home ||
                e.Key == Key.End)
            {
                Slider slider = sender as Slider ?? SbProgress;
                _viewModel.SeekTo(slider.Value);
            }
        }

        private void BalanceSlider_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            _viewModel.ResetBalance();
            e.Handled = true;
        }

        private void BtnCoverArt_Click(object sender, RoutedEventArgs e)
        {
            if (!_viewModel.HasCurrentTrack)
                return;

            TrackDetailsPopup.IsOpen = !TrackDetailsPopup.IsOpen;
        }

        private void BtnEditCurrentTrackTags_Click(object sender, RoutedEventArgs e)
        {
            TrackDetailsPopup.IsOpen = false;
            ExecuteCommandIfPossible(_viewModel.EditCurrentTrackTagsCommand);
        }

        private void EqualizerBandSlider_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.DataContext is EqualizerBandViewModel band)
            {
                band.ResetBandCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void Marquee_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateMarqueeAnimation();
        }

        private void ShadeMarquee_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateShadeMarqueeAnimation();
        }

        private void UpdateMarqueeAnimation()
        {
            UpdateMarqueeForElement(MarqueeCanvas, TxbTrekInfo);
        }

        private void UpdateShadeMarqueeAnimation()
        {
            UpdateMarqueeForElement(ShadeMarqueeCanvas, TxbShadeTrackInfo);
        }

        private static void UpdateMarqueeForElement(Canvas canvas, TextBlock textBlock)
        {
            if (canvas == null || textBlock == null)
                return;

            double canvasWidth = canvas.ActualWidth;
            double textWidth = textBlock.ActualWidth;

            if (canvasWidth <= 0 || textWidth <= 0)
                return;

            // Короткое название трека держим ровно и статично без прокрутки и маски краёв.
            if (textWidth <= canvasWidth + MarqueeOverflowTolerance)
            {
                textBlock.BeginAnimation(Canvas.LeftProperty, null);
                Canvas.SetLeft(textBlock, MarqueeStaticLeftOffset);
                canvas.OpacityMask = null;
                return;
            }

            canvas.OpacityMask = MarqueeEdgeFadeMask;
            double distance = canvasWidth + textWidth;
            double durationSeconds = Math.Max(MinMarqueeDurationSeconds, distance / MarqueeSpeedPixelsPerSecond);

            var animation = new DoubleAnimation
            {
                From = canvasWidth,
                To = -textWidth,
                Duration = TimeSpan.FromSeconds(durationSeconds),
                RepeatBehavior = RepeatBehavior.Forever
            };

            textBlock.BeginAnimation(Canvas.LeftProperty, animation);
        }

        private static Brush CreateMarqueeEdgeFadeMask()
        {
            var mask = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            };
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.0));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.08));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.92));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            mask.Freeze();
            return mask;
        }

        private void Equalizer_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EqualizerViewModel.IsExpanded))
                ApplyEqualizerExpandedState(_viewModel.Equalizer.IsExpanded, animate: true);
        }

        private void ApplyEqualizerExpandedState(bool isExpanded, bool animate)
        {
            if (EqualizerBody == null || EqualizerBodyScale == null || EqualizerChevronRotate == null)
                return;

            int animationVersion = ++_equalizerAnimationVersion;

            if (!animate)
            {
                EqualizerBodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                EqualizerBody.BeginAnimation(UIElement.OpacityProperty, null);
                EqualizerChevronRotate.BeginAnimation(RotateTransform.AngleProperty, null);

                EqualizerBody.Visibility = isExpanded ? Visibility.Visible : Visibility.Collapsed;
                EqualizerBodyScale.ScaleY = isExpanded ? 1.0 : 0.0;
                EqualizerBody.Opacity = isExpanded ? 1.0 : 0.0;
                EqualizerChevronRotate.Angle = isExpanded ? 90.0 : 0.0;
                return;
            }

            if (isExpanded)
            {
                EqualizerBody.Visibility = Visibility.Visible;

                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var duration = TimeSpan.FromMilliseconds(EqualizerExpandDurationMs);

                var scaleAnim = new DoubleAnimation(1.0, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                };
                scaleAnim.Completed += (_, __) =>
                {
                    if (animationVersion != _equalizerAnimationVersion || !_viewModel.Equalizer.IsExpanded)
                        return;

                    EqualizerBodyScale.ScaleY = 1.0;
                    EqualizerBodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    EqualizerBody.Opacity = 1.0;
                    EqualizerBody.BeginAnimation(UIElement.OpacityProperty, null);
                    EqualizerChevronRotate.Angle = 90.0;
                    EqualizerChevronRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                };

                var opacityAnim = new DoubleAnimation(1.0, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                };

                var chevronAnim = new DoubleAnimation(90.0, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                };

                EqualizerBodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim, HandoffBehavior.SnapshotAndReplace);
                EqualizerBody.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
                EqualizerChevronRotate.BeginAnimation(RotateTransform.AngleProperty, chevronAnim, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                if (EqualizerBody.Visibility == Visibility.Collapsed)
                {
                    EqualizerBodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    EqualizerBody.BeginAnimation(UIElement.OpacityProperty, null);
                    EqualizerChevronRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                    EqualizerBodyScale.ScaleY = 0.0;
                    EqualizerBody.Opacity = 0.0;
                    EqualizerChevronRotate.Angle = 0.0;
                    return;
                }

                var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
                var duration = TimeSpan.FromMilliseconds(EqualizerCollapseDurationMs);

                var scaleAnim = new DoubleAnimation(0.0, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                };
                scaleAnim.Completed += (_, __) =>
                {
                    if (animationVersion != _equalizerAnimationVersion || _viewModel.Equalizer.IsExpanded)
                        return;

                    EqualizerBodyScale.ScaleY = 0.0;
                    EqualizerBodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    EqualizerBody.Opacity = 0.0;
                    EqualizerBody.BeginAnimation(UIElement.OpacityProperty, null);
                    EqualizerChevronRotate.Angle = 0.0;
                    EqualizerChevronRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                    EqualizerBody.Visibility = Visibility.Collapsed;
                };

                var opacityAnim = new DoubleAnimation(0.0, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                };

                var chevronAnim = new DoubleAnimation(0.0, duration)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                };

                EqualizerBodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim, HandoffBehavior.SnapshotAndReplace);
                EqualizerBody.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
                EqualizerChevronRotate.BeginAnimation(RotateTransform.AngleProperty, chevronAnim, HandoffBehavior.SnapshotAndReplace);
            }
        }

        private void FocusPlaylistSearch()
        {
            if (_viewModel.WindowMode != WindowViewMode.Normal)
                _viewModel.WindowMode = WindowViewMode.Normal;

            TxbPlaylistSearch.Focus();
            TxbPlaylistSearch.SelectAll();
        }

        private void BtnPlaylistActions_Click(object sender, RoutedEventArgs e)
        {
            if (BtnPlaylistActions.ContextMenu == null)
                return;

            BtnPlaylistActions.ContextMenu.PlacementTarget = BtnPlaylistActions;
            BtnPlaylistActions.ContextMenu.Placement = PlacementMode.Bottom;
            BtnPlaylistActions.ContextMenu.DataContext = DataContext;
            BtnPlaylistActions.ContextMenu.IsOpen = true;
        }

        private void BtnTrayOptions_Click(object sender, RoutedEventArgs e)
        {
            if (BtnTrayOptions.ContextMenu == null)
                return;

            BtnTrayOptions.ContextMenu.PlacementTarget = BtnTrayOptions;
            BtnTrayOptions.ContextMenu.Placement = PlacementMode.Bottom;
            BtnTrayOptions.ContextMenu.DataContext = DataContext;
            BtnTrayOptions.ContextMenu.IsOpen = true;
        }

        private void BtnSleepTimer_Click(object sender, RoutedEventArgs e)
        {
            if (BtnSleepTimer.ContextMenu == null)
                return;

            BtnSleepTimer.ContextMenu.PlacementTarget = BtnSleepTimer;
            BtnSleepTimer.ContextMenu.Placement = PlacementMode.Bottom;
            BtnSleepTimer.ContextMenu.DataContext = DataContext;
            BtnSleepTimer.ContextMenu.IsOpen = true;
        }

        private void SleepTimer_Tick(object sender, EventArgs e)
        {
            _viewModel.TickSleepTimer();
            SyncSleepTimerState();
        }

        private void SyncSleepTimerState()
        {
            if (_viewModel.IsSleepTimerCountdown)
            {
                if (!_sleepTimer.IsEnabled)
                    _sleepTimer.Start();
            }
            else if (_sleepTimer.IsEnabled)
            {
                _sleepTimer.Stop();
            }
        }

        private void ViewModel_HideToTrayRequested(object sender, EventArgs e)
        {
            HideWindowToTray();
        }

        private void ViewModel_RestoreWindowRequested(object sender, EventArgs e)
        {
            RestoreWindowFromTray();
        }

        private void ViewModel_ToggleWindowActivationRequested(object sender, EventArgs e)
        {
            if (_viewModel.IsWindowHiddenToTray || !IsVisible || WindowState == WindowState.Minimized || !IsActive)
            {
                RestoreWindowFromTray();
                return;
            }

            if (_viewModel.IsTrayAvailable)
                HideWindowToTray();
            else
                WindowState = WindowState.Minimized;
        }

        private void ViewModel_ExitRequested(object sender, EventArgs e)
        {
            _allowRealClose = true;
            Close();
        }

        private void HideWindowToTray()
        {
            if (!_viewModel.IsTrayAvailable)
                return;

            if (WindowState != WindowState.Minimized)
                _lastNonMinimizedWindowState = WindowState;

            WindowBounds capturedBounds = CaptureCurrentWindowBounds();
            if (capturedBounds != null)
                _viewModel.UpdateWindowBounds(capturedBounds);

            TrackDetailsPopup.IsOpen = false;
            ShowInTaskbar = false;
            if (IsVisible)
                Hide();

            _viewModel.SetWindowHiddenToTray(true);
            SyncVisualizerRenderLoop();
        }

        private void RestoreWindowFromTray()
        {
            ShowInTaskbar = true;
            if (!IsVisible)
                Show();

            if (WindowState == WindowState.Minimized)
            {
                WindowState = _lastNonMinimizedWindowState == WindowState.Minimized
                    ? WindowState.Normal
                    : _lastNonMinimizedWindowState;
            }

            _viewModel.SetWindowHiddenToTray(false);
            Activate();
            UpdateWindowChromeState();
            SyncVisualizerRenderLoop();
        }

        private void TxbPlaylistSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (_viewModel.ClearSearchCommand.CanExecute(null))
                    _viewModel.ClearSearchCommand.Execute(null);

                LbxTreks.Focus();
                e.Handled = true;
                return;
            }

            // Не даём клавише Delete всплывать из поля поиска в Window.InputBindings (удаление треков).
            if (e.Key == Key.Delete)
                e.Handled = true;
        }

        private void LbxTreks_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            ListBoxItem item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (item?.DataContext is TrackItem clickedTrack &&
                !_viewModel.SelectedTracks.Any(t => ReferenceEquals(t, clickedTrack)))
            {
                _viewModel.SelectedTrack = clickedTrack;
            }
        }

        private void LbxTreks_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _deferredSingleSelectTrack = null;

            if (e.ClickCount >= 2 || _viewModel.IsFiltering)
            {
                _playlistDragCandidate = null;
                return;
            }

            DependencyObject source = e.OriginalSource as DependencyObject;
            if (FindAncestor<ScrollBar>(source) != null)
            {
                _playlistDragCandidate = null;
                return;
            }

            ListBoxItem item = FindAncestor<ListBoxItem>(source);
            TrackItem clickedTrack = item?.DataContext as TrackItem;
            _playlistDragCandidate = clickedTrack;
            _playlistDragStartPoint = e.GetPosition(LbxTreks);

            // Сохраняем мультивыделение при нажатии на уже выбранный трек, чтобы Drag&Drop переносил всю группу.
            if (clickedTrack != null &&
                item.IsSelected &&
                LbxTreks.SelectedItems.Count > 1 &&
                Keyboard.Modifiers == ModifierKeys.None)
            {
                _deferredSingleSelectTrack = clickedTrack;
                item.Focus();
                e.Handled = true;
            }
        }

        private void LbxTreks_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _playlistDragCandidate = null;

            if (_deferredSingleSelectTrack != null)
            {
                TrackItem target = _deferredSingleSelectTrack;
                _deferredSingleSelectTrack = null;
                _viewModel.SelectedTrack = target;
                SyncListBoxSelectionFromViewModel();
            }
        }

        private void LbxTreks_LostMouseCapture(object sender, MouseEventArgs e)
        {
            _playlistDragCandidate = null;
            _deferredSingleSelectTrack = null;
        }

        private void LbxTreks_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                _playlistDragCandidate = null;
                _deferredSingleSelectTrack = null;
                return;
            }

            if (_playlistDragCandidate == null || _viewModel.IsFiltering)
                return;

            Point currentPos = e.GetPosition(LbxTreks);
            if (Math.Abs(currentPos.X - _playlistDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(currentPos.Y - _playlistDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            TrackItem dragged = _playlistDragCandidate;
            _playlistDragCandidate = null;
            _deferredSingleSelectTrack = null;

            TrackItem[] payload = _viewModel.SelectedTracks.Any(t => ReferenceEquals(t, dragged))
                ? _viewModel.SelectedTracks.ToArray()
                : new[] { dragged };

            var data = new DataObject(InternalTrackDragFormat, payload);
            try
            {
                DragDrop.DoDragDrop(LbxTreks, data, DragDropEffects.Move);
            }
            finally
            {
                ClearDropInsertionAdorner();
            }
        }

        private void PlaylistTab_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (FindAncestor<Button>(e.OriginalSource as DependencyObject) != null)
                return;

            if (sender is FrameworkElement element && element.DataContext is PlaylistTabViewModel tab)
            {
                _viewModel.SelectPlaylistTab(tab);
                if (e.ClickCount >= 2)
                {
                    _viewModel.RenamePlaylistTab(tab);
                    e.Handled = true;
                }
            }
        }

        private void PlaylistTabsScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer scrollViewer)
            {
                double nextOffset = Math.Max(0.0, scrollViewer.HorizontalOffset - e.Delta * 0.45);
                scrollViewer.ScrollToHorizontalOffset(nextOffset);
                e.Handled = true;
            }
        }

        private void LbxTreks_OnPreviewDragEnter(object sender, DragEventArgs e)
        {
            HandlePlaylistDragOverOrEnter(e);
        }

        private void LbxTreks_OnPreviewDragOver(object sender, DragEventArgs e)
        {
            HandlePlaylistDragOverOrEnter(e);
        }

        private void LbxTreks_OnPreviewDragLeave(object sender, DragEventArgs e)
        {
            Point pos = e.GetPosition(LbxTreks);
            if (pos.X < 0 || pos.Y < 0 || pos.X > LbxTreks.ActualWidth || pos.Y > LbxTreks.ActualHeight)
                ClearDropInsertionAdorner();
        }

        private void HandlePlaylistDragOverOrEnter(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(InternalTrackDragFormat, false))
            {
                if (_viewModel.IsFiltering)
                {
                    ClearDropInsertionAdorner();
                    e.Effects = DragDropEffects.None;
                    e.Handled = true;
                    return;
                }

                e.Effects = DragDropEffects.Move;
                UpdateInternalDropVisuals(e);
                e.Handled = true;
                return;
            }

            ClearDropInsertionAdorner();
            bool isAccepted = false;

            if (e.Data.GetDataPresent(DataFormats.FileDrop, true))
            {
                string[] paths = e.Data.GetData(DataFormats.FileDrop, true) as string[];
                isAccepted = _viewModel.CanAcceptDroppedPaths(paths);
            }

            e.Effects = isAccepted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void UpdateInternalDropVisuals(DragEventArgs e)
        {
            // Автопрокрутка списка у верхнего/нижнего края при перетаскивании.
            ScrollViewer scrollViewer = FindVisualChild<ScrollViewer>(LbxTreks);
            if (scrollViewer != null)
            {
                Point listPos = e.GetPosition(LbxTreks);
                const double edgeZone = 26.0;
                if (listPos.Y < edgeZone && scrollViewer.VerticalOffset > 0)
                    scrollViewer.ScrollToVerticalOffset(Math.Max(0.0, scrollViewer.VerticalOffset - 1.5));
                else if (listPos.Y > LbxTreks.ActualHeight - edgeZone && scrollViewer.VerticalOffset < scrollViewer.ScrollableHeight)
                    scrollViewer.ScrollToVerticalOffset(Math.Min(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset + 1.5));
            }

            ListBoxItem targetContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (targetContainer != null && targetContainer.DataContext is TrackItem targetTrack)
            {
                int trackIndex = _viewModel.Tracks.IndexOf(targetTrack);
                if (trackIndex >= 0)
                {
                    Point itemPos = e.GetPosition(targetContainer);
                    bool insertAbove = itemPos.Y < (targetContainer.ActualHeight * 0.5);
                    _pendingDropInsertionSlot = insertAbove ? trackIndex : trackIndex + 1;
                    ShowDropInsertionAdorner(targetContainer, insertAbove);
                    return;
                }
            }

            if (LbxTreks.Items.Count > 0)
            {
                int lastIndex = LbxTreks.Items.Count - 1;
                if (LbxTreks.ItemContainerGenerator.ContainerFromIndex(lastIndex) is ListBoxItem lastContainer)
                {
                    _pendingDropInsertionSlot = _viewModel.TotalTracks;
                    ShowDropInsertionAdorner(lastContainer, insertAbove: false);
                    return;
                }
            }

            _pendingDropInsertionSlot = _viewModel.TotalTracks;
            ClearDropInsertionAdorner();
        }

        private void ShowDropInsertionAdorner(UIElement targetElement, bool insertAbove)
        {
            if (targetElement == null)
            {
                ClearDropInsertionAdorner();
                return;
            }

            if (ReferenceEquals(_dropInsertionAdornedElement, targetElement) && _dropInsertionAdorner != null)
            {
                _dropInsertionAdorner.IsAbove = insertAbove;
                return;
            }

            ClearDropInsertionAdorner();
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(targetElement);
            if (layer == null)
                return;

            _dropInsertionAdorner = new PlaylistDropInsertionAdorner(targetElement, insertAbove);
            _dropInsertionAdornedElement = targetElement;
            layer.Add(_dropInsertionAdorner);
        }

        internal void ClearDropInsertionAdorner()
        {
            if (_dropInsertionAdorner != null && _dropInsertionAdornedElement != null)
            {
                AdornerLayer layer = AdornerLayer.GetAdornerLayer(_dropInsertionAdornedElement);
                layer?.Remove(_dropInsertionAdorner);
            }

            _dropInsertionAdorner = null;
            _dropInsertionAdornedElement = null;
            _pendingDropInsertionSlot = -1;
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
                return null;

            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;

                T nested = FindVisualChild<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private async void LbxTreks_OnPreviewDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(InternalTrackDragFormat, false))
            {
                e.Handled = true;
                int insertionSlot = _pendingDropInsertionSlot;
                ClearDropInsertionAdorner();

                if (_viewModel.IsFiltering)
                    return;

                TrackItem[] draggedTracks = e.Data.GetData(InternalTrackDragFormat, false) as TrackItem[];
                if (draggedTracks == null || draggedTracks.Length == 0)
                    return;

                if (insertionSlot < 0)
                {
                    ListBoxItem targetContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
                    if (targetContainer?.DataContext is TrackItem targetTrack)
                    {
                        int trackIndex = _viewModel.Tracks.IndexOf(targetTrack);
                        Point itemPos = e.GetPosition(targetContainer);
                        bool insertAbove = itemPos.Y < (targetContainer.ActualHeight * 0.5);
                        insertionSlot = insertAbove ? trackIndex : trackIndex + 1;
                    }
                    else
                    {
                        insertionSlot = _viewModel.TotalTracks;
                    }
                }

                _viewModel.MoveTracksToInsertionSlot(draggedTracks, insertionSlot);
                return;
            }

            ClearDropInsertionAdorner();
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, true))
                return;

            string[] paths = e.Data.GetData(DataFormats.FileDrop, true) as string[];
            e.Handled = true;
            await _viewModel.AddFilesAsync(paths);
        }

        private void LbxTreks_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isSyncingSelection)
                return;

            _viewModel.UpdateSelectedTracks(LbxTreks.SelectedItems.OfType<TrackItem>());
        }

        private void ViewModel_SelectionSyncRequested(object sender, EventArgs e)
        {
            SyncListBoxSelectionFromViewModel();
        }

        private AudioSettingsWindow _audioSettingsWindow;

        private void ViewModel_OpenAudioSettingsRequested(object sender, EventArgs e)
        {
            if (_audioSettingsWindow != null && _audioSettingsWindow.IsLoaded)
            {
                if (_audioSettingsWindow.WindowState == WindowState.Minimized)
                    _audioSettingsWindow.WindowState = WindowState.Normal;
                _audioSettingsWindow.Activate();
                return;
            }

            AudioSettingsViewModel settingsVm = _viewModel.CreateAudioSettingsViewModel();
            var window = new AudioSettingsWindow(settingsVm)
            {
                Owner = IsLoaded && IsVisible ? this : null
            };
            if (window.Owner == null)
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _audioSettingsWindow = window;
            window.Closed += (s, args) =>
            {
                if (ReferenceEquals(_audioSettingsWindow, window))
                    _audioSettingsWindow = null;
            };
            window.Show();
        }

        private void ViewModel_ScrollToTrackRequested(object sender, TrackItem track)
        {
            if (track != null && LbxTreks.Items.Contains(track))
                LbxTreks.ScrollIntoView(track);
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.Theme))
            {
                ThemeManager.ApplyTheme(_viewModel.Theme, Resources);
                NativeWindowThemeHelper.ApplyWindowTheme(this, _viewModel.Theme == AppTheme.Dark);
            }
            else if (e.PropertyName == nameof(MainViewModel.EffectiveDynamicAccentSeedColor))
            {
                ThemeManager.ApplyDynamicAccent(_viewModel.EffectiveDynamicAccentSeedColor, animate: true, fallbackDictionary: Resources);
            }
            else if (e.PropertyName == nameof(MainViewModel.WindowMode))
            {
                ApplyWindowMode(_viewModel.WindowMode);
            }
            else if (e.PropertyName == nameof(MainViewModel.AlwaysOnTop))
            {
                Topmost = _viewModel.AlwaysOnTop;
            }
            else if (e.PropertyName == nameof(MainViewModel.IsPlaying) ||
                     e.PropertyName == nameof(MainViewModel.PlaybackState) ||
                     e.PropertyName == nameof(MainViewModel.VisualizerMode))
            {
                SyncVisualizerRenderLoop();
            }
            else if (e.PropertyName == nameof(MainViewModel.TrackInfoText))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    UpdateMarqueeAnimation();
                    UpdateShadeMarqueeAnimation();
                }));
            }
            else if (e.PropertyName == nameof(MainViewModel.SleepTimerMode) ||
                     e.PropertyName == nameof(MainViewModel.IsSleepTimerCountdown))
            {
                SyncSleepTimerState();
            }
        }

        private void VisualizerBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_viewModel.CycleVisualizerModeCommand.CanExecute(null))
                _viewModel.CycleVisualizerModeCommand.Execute(null);
            e.Handled = true;
        }

        private void CompositionTarget_Rendering(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized ||
                _viewModel.IsWindowHiddenToTray ||
                _appliedWindowMode == WindowViewMode.CompactArtwork ||
                (_appliedWindowMode == WindowViewMode.Normal && _viewModel.VisualizerMode == VisualizerMode.Off))
            {
                DetachVisualizerRenderLoop();
                SyncCoverArtFallbackGlow();
                return;
            }

            double now = _renderStopwatch.Elapsed.TotalSeconds;
            double dt = _lastRenderTimestampSeconds > 0.0
                ? now - _lastRenderTimestampSeconds
                : (1.0 / 60.0);

            if (dt < 0.001)
                return;

            _lastRenderTimestampSeconds = now;

            AudioSpectrumSnapshot snapshot = _viewModel.CaptureVisualizerSnapshot();
            bool hasEnergy;
            if (_appliedWindowMode == WindowViewMode.Shade)
            {
                hasEnergy = ShadeSpectrumVisualizer != null &&
                            ShadeSpectrumVisualizer.UpdateFrame(snapshot, _viewModel.IsPlaying, dt);
            }
            else
            {
                hasEnergy = SpectrumVisualizer.UpdateFrame(snapshot, _viewModel.IsPlaying, dt);
                UpdateReactiveCoverArtGlow(SpectrumVisualizer.CurrentBassEnergy, _viewModel.IsPlaying);
            }

            if (!_viewModel.IsPlaying && !hasEnergy)
            {
                ResetCoverArtGlowImmediate();
                DetachVisualizerRenderLoop();
            }
        }

        private void SyncVisualizerRenderLoop()
        {
            if (WindowState == WindowState.Minimized || _viewModel.IsWindowHiddenToTray)
            {
                DetachVisualizerRenderLoop();
                StopCoverArtBreathingGlow();
                return;
            }

            if (_appliedWindowMode == WindowViewMode.CompactArtwork)
            {
                DetachVisualizerRenderLoop();
                StopCoverArtBreathingGlow();
                SpectrumVisualizer?.Reset();
                ShadeSpectrumVisualizer?.Reset();
                return;
            }

            if (_appliedWindowMode == WindowViewMode.Shade)
            {
                StopCoverArtBreathingGlow();
                if (_viewModel.IsPlaying || (ShadeSpectrumVisualizer != null && ShadeSpectrumVisualizer.HasActiveEnergy))
                {
                    AttachVisualizerRenderLoop();
                }
                else
                {
                    DetachVisualizerRenderLoop();
                }

                return;
            }

            if (_viewModel.VisualizerMode == VisualizerMode.Off)
            {
                DetachVisualizerRenderLoop();
                SpectrumVisualizer.Reset();
                SyncCoverArtFallbackGlow();
                return;
            }

            StopCoverArtBreathingGlow();

            if (_viewModel.IsPlaying || SpectrumVisualizer.HasActiveEnergy)
            {
                AttachVisualizerRenderLoop();
            }
            else
            {
                DetachVisualizerRenderLoop();
                ResetCoverArtGlowImmediate();
            }
        }

        private void AttachVisualizerRenderLoop()
        {
            if (_isRenderingHooked)
                return;

            _renderStopwatch.Restart();
            _lastRenderTimestampSeconds = 0.0;
            CompositionTarget.Rendering += CompositionTarget_Rendering;
            _isRenderingHooked = true;
        }

        private void DetachVisualizerRenderLoop()
        {
            if (!_isRenderingHooked)
                return;

            CompositionTarget.Rendering -= CompositionTarget_Rendering;
            _renderStopwatch.Stop();
            _lastRenderTimestampSeconds = 0.0;
            _isRenderingHooked = false;
        }

        private void UpdateReactiveCoverArtGlow(float bassEnergy, bool isPlaying)
        {
            if (CoverArtGlowEffect == null)
                return;

            if (!isPlaying && bassEnergy <= 0.002f)
            {
                ResetCoverArtGlowImmediate();
                return;
            }

            double clampedBass = Math.Max(0.0, Math.Min(1.0, bassEnergy));
            double baseOpacity = isPlaying ? 0.22 : 0.0;
            CoverArtGlowEffect.Opacity = Math.Min(0.85, baseOpacity + clampedBass * 0.63);
            CoverArtGlowEffect.BlurRadius = isPlaying
                ? 6.0 + clampedBass * 14.0
                : clampedBass * 14.0;
        }

        private void SyncCoverArtFallbackGlow()
        {
            if (CoverArtGlowEffect == null)
                return;

            if (_viewModel.IsPlaying &&
                _viewModel.VisualizerMode == VisualizerMode.Off &&
                WindowState != WindowState.Minimized &&
                !_viewModel.IsWindowHiddenToTray)
            {
                if (_isCoverBreathingActive)
                    return;

                var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
                var duration = TimeSpan.FromSeconds(1.4);

                var opacityAnim = new DoubleAnimation(0.24, 0.56, duration)
                {
                    EasingFunction = ease,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };

                var blurAnim = new DoubleAnimation(7.0, 14.0, duration)
                {
                    EasingFunction = ease,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };

                _isCoverBreathingActive = true;
                CoverArtGlowEffect.BeginAnimation(DropShadowEffect.OpacityProperty, opacityAnim);
                CoverArtGlowEffect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, blurAnim);
            }
            else
            {
                StopCoverArtBreathingGlow();
                ResetCoverArtGlowImmediate();
            }
        }

        private void StopCoverArtBreathingGlow()
        {
            if (!_isCoverBreathingActive)
                return;

            _isCoverBreathingActive = false;

            if (CoverArtGlowEffect != null)
            {
                CoverArtGlowEffect.BeginAnimation(DropShadowEffect.OpacityProperty, null);
                CoverArtGlowEffect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, null);
            }
        }

        private void ResetCoverArtGlowImmediate()
        {
            if (CoverArtGlowEffect == null)
                return;

            CoverArtGlowEffect.Opacity = 0.0;
            CoverArtGlowEffect.BlurRadius = 0.0;
        }

        private void ApplyWindowMode(WindowViewMode mode)
        {
            if (_appliedWindowMode == mode)
                return;

            if (_appliedWindowMode == WindowViewMode.Normal)
            {
                bool wasMaximized = WindowState == WindowState.Maximized;
                double currentWidth = wasMaximized
                    ? RestoreBounds.Width
                    : (!double.IsNaN(ActualWidth) && ActualWidth >= NormalMinWidth ? ActualWidth : Width);
                double currentHeight = wasMaximized
                    ? RestoreBounds.Height
                    : (!double.IsNaN(ActualHeight) && ActualHeight >= NormalMinHeight ? ActualHeight : Height);

                if (wasMaximized)
                    WindowState = WindowState.Normal;

                if (!double.IsNaN(currentWidth) && currentWidth >= NormalMinWidth)
                    _expandedWindowWidth = currentWidth;
                if (!double.IsNaN(currentHeight) && currentHeight >= NormalMinHeight)
                    _expandedWindowHeight = currentHeight;
            }

            TrackDetailsPopup.IsOpen = false;
            SizeToContent = SizeToContent.Manual;

            switch (mode)
            {
                case WindowViewMode.Shade:
                    GridMain.Visibility = Visibility.Collapsed;
                    CompactArtworkCard.Visibility = Visibility.Collapsed;
                    ShadeModeBar.Visibility = Visibility.Visible;

                    ResizeMode = ResizeMode.CanMinimize;
                    MinWidth = NormalMinWidth;
                    MaxWidth = double.PositiveInfinity;
                    MinHeight = ShadeWindowHeight;
                    MaxHeight = ShadeWindowHeight;
                    Width = Math.Max(NormalMinWidth, _expandedWindowWidth);
                    Height = ShadeWindowHeight;
                    break;

                case WindowViewMode.CompactArtwork:
                    GridMain.Visibility = Visibility.Collapsed;
                    ShadeModeBar.Visibility = Visibility.Collapsed;
                    CompactArtworkCard.Visibility = Visibility.Visible;

                    ResizeMode = ResizeMode.CanMinimize;
                    MinWidth = CompactArtworkWindowSize;
                    MaxWidth = CompactArtworkWindowSize;
                    MinHeight = CompactArtworkWindowSize;
                    MaxHeight = CompactArtworkWindowSize;
                    Width = CompactArtworkWindowSize;
                    Height = CompactArtworkWindowSize;
                    break;

                case WindowViewMode.Normal:
                default:
                    ShadeModeBar.Visibility = Visibility.Collapsed;
                    CompactArtworkCard.Visibility = Visibility.Collapsed;
                    GridMain.Visibility = Visibility.Visible;

                    MinWidth = NormalMinWidth;
                    MaxWidth = double.PositiveInfinity;
                    MinHeight = NormalMinHeight;
                    MaxHeight = double.PositiveInfinity;
                    ResizeMode = ResizeMode.CanResize;
                    Width = Math.Max(NormalMinWidth, _expandedWindowWidth);
                    Height = Math.Max(NormalMinHeight, _expandedWindowHeight);
                    break;
            }

            _appliedWindowMode = mode;
            UpdateWindowChromeState();
            SyncVisualizerRenderLoop();

            if (mode == WindowViewMode.Shade)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateShadeMarqueeAnimation));
            else if (mode == WindowViewMode.Normal)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateMarqueeAnimation));
        }

        private void ViewModel_WindowBoundsRestored(object sender, WindowBounds bounds)
        {
            ApplyRestoredWindowBounds(bounds);
        }

        internal void ApplyRestoredWindowBounds(WindowBounds bounds)
        {
            if (bounds == null || WindowState != WindowState.Normal)
                return;

            var virtualScreen = new Rect(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);

            WindowBounds constrained = WindowBounds.ConstrainToScreen(
                bounds,
                virtualScreen,
                SystemParameters.WorkArea,
                NormalMinWidth,
                NormalMinHeight);

            if (constrained == null)
                return;

            _expandedWindowWidth = Math.Max(NormalMinWidth, constrained.Width);
            _expandedWindowHeight = Math.Max(NormalMinHeight, constrained.Height);

            if (_appliedWindowMode == WindowViewMode.Normal)
            {
                Width = _expandedWindowWidth;
                Height = _expandedWindowHeight;
            }
            else if (_appliedWindowMode == WindowViewMode.Shade)
            {
                Width = _expandedWindowWidth;
            }

            Left = constrained.Left;
            Top = constrained.Top;
        }

        private WindowBounds CaptureCurrentWindowBounds()
        {
            if (WindowState == WindowState.Normal)
            {
                double width = _appliedWindowMode == WindowViewMode.Normal
                    ? (ActualWidth > 0 ? ActualWidth : Width)
                    : Math.Max(NormalMinWidth, _expandedWindowWidth);
                double height = _appliedWindowMode == WindowViewMode.Normal
                    ? (ActualHeight > 0 ? ActualHeight : Height)
                    : Math.Max(NormalMinHeight, _expandedWindowHeight);
                return new WindowBounds(Left, Top, width, height).Normalize();
            }

            Rect restore = RestoreBounds;
            if (!restore.IsEmpty && restore.Width > 0 && restore.Height > 0)
            {
                double width = _appliedWindowMode == WindowViewMode.Normal
                    ? restore.Width
                    : Math.Max(NormalMinWidth, _expandedWindowWidth);
                double height = _appliedWindowMode == WindowViewMode.Normal
                    ? restore.Height
                    : Math.Max(NormalMinHeight, _expandedWindowHeight);
                return new WindowBounds(restore.Left, restore.Top, width, height).Normalize();
            }

            return null;
        }

        private void SyncListBoxSelectionFromViewModel()
        {
            bool shouldRestoreFocus = _restorePlaylistFocusOnNextSync || LbxTreks.IsKeyboardFocusWithin;
            _restorePlaylistFocusOnNextSync = false;

            _isSyncingSelection = true;
            try
            {
                if (_viewModel.SelectedTrackCount == 0)
                {
                    LbxTreks.SelectedItems.Clear();
                }
                else if (_viewModel.SelectedTrackCount == _viewModel.FilteredTracks.Count && _viewModel.FilteredTracks.Count > 0)
                {
                    LbxTreks.SelectAll();
                }
                else
                {
                    LbxTreks.SelectedItems.Clear();
                    foreach (TrackItem track in _viewModel.SelectedTracks)
                    {
                        if (LbxTreks.Items.Contains(track))
                            LbxTreks.SelectedItems.Add(track);
                    }
                }
            }
            finally
            {
                _isSyncingSelection = false;
            }

            TrackItem primary = _viewModel.SelectedTrack;
            if (primary == null || !LbxTreks.Items.Contains(primary))
                return;

            LbxTreks.ScrollIntoView(primary);

            if (shouldRestoreFocus && _viewModel.SelectedTrackCount == 1)
                FocusListBoxItem(primary);
        }

        private void FocusListBoxItem(TrackItem track)
        {
            var container = LbxTreks.ItemContainerGenerator.ContainerFromItem(track) as ListBoxItem;
            if (container == null)
            {
                LbxTreks.UpdateLayout();
                container = LbxTreks.ItemContainerGenerator.ContainerFromItem(track) as ListBoxItem;
            }

            if (container != null)
                container.Focus();
            else
                LbxTreks.Focus();
        }

        private void LbxTreksItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != ModifierKeys.None)
                return;

            if (sender is ListBoxItem item && item.DataContext is TrackItem track)
            {
                _viewModel.PlaySelectedCommand.Execute(track);
                e.Handled = true;
            }
        }
    }
}
