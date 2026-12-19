using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Task_4.Models;
using Task_4.ViewModels;

namespace Task_4.Views
{
    /// <summary>
    /// View-слой главного окна: транслирует UI-жесты (Drag&amp;Drop, перемотка, бегущая строка) в команды ViewModel.
    /// </summary>
    public partial class MainWindow : Window
    {
        private const double MarqueeSpeedPixelsPerSecond = 45.0;
        private const double MinMarqueeDurationSeconds = 6.0;
        private const double NormalMinHeight = 400.0;
        private const double CompactMinHeight = 120.0;
        private const int VisualizerFrameIntervalMs = 33;
        private const string InternalTrackDragFormat = "Task_4.InternalTrackDrag";

        private readonly MainViewModel _viewModel;
        private readonly DispatcherTimer _visualizerTimer;
        private readonly DispatcherTimer _sleepTimer;
        private bool _isSyncingSelection;
        private bool _restorePlaylistFocusOnNextSync;
        private double _expandedWindowHeight = 450.0;
        private bool _isCompactApplied;
        private WindowState _lastNonMinimizedWindowState = WindowState.Normal;
        private Point _playlistDragStartPoint;
        private TrackItem _playlistDragCandidate;
        private TrackItem _deferredSingleSelectTrack;

        public MainWindow(MainViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            _viewModel.SelectionSyncRequested += ViewModel_SelectionSyncRequested;
            _viewModel.ScrollToTrackRequested += ViewModel_ScrollToTrackRequested;
            _viewModel.WindowBoundsRestored += ViewModel_WindowBoundsRestored;
            _viewModel.HideToTrayRequested += ViewModel_HideToTrayRequested;
            _viewModel.RestoreWindowRequested += ViewModel_RestoreWindowRequested;
            _viewModel.ToggleWindowActivationRequested += ViewModel_ToggleWindowActivationRequested;
            _viewModel.ExitRequested += ViewModel_ExitRequested;

            _visualizerTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(VisualizerFrameIntervalMs)
            };
            _visualizerTimer.Tick += VisualizerTimer_Tick;

            _sleepTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _sleepTimer.Tick += SleepTimer_Tick;

            ThemeManager.ApplyTheme(_viewModel.Theme, Resources);

            if (_viewModel.SelectedTrackCount > 0)
                SyncListBoxSelectionFromViewModel();

            if (_viewModel.WindowBounds != null)
                ApplyRestoredWindowBounds(_viewModel.WindowBounds);

            if (_viewModel.IsCompactMode)
                ApplyCompactMode(true);

            SyncVisualizerTimerState();

            // Регистрируем с handledEventsToo=true, т.к. WPF Slider при IsMoveToPointEnabled=True
            // перехватывает PreviewMouseLeftButtonDown и выставляет e.Handled = true ещё до instance-обработчиков.
            SbProgress.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(SbProgress_PreviewMouseLeftButtonDown),
                handledEventsToo: true);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateMarqueeAnimation();
            await _viewModel.InitializeAsync();
            SyncVisualizerTimerState();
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

            SyncVisualizerTimerState();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            _visualizerTimer.Stop();
            _visualizerTimer.Tick -= VisualizerTimer_Tick;
            _sleepTimer.Stop();
            _sleepTimer.Tick -= SleepTimer_Tick;
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _viewModel.SelectionSyncRequested -= ViewModel_SelectionSyncRequested;
            _viewModel.ScrollToTrackRequested -= ViewModel_ScrollToTrackRequested;
            _viewModel.WindowBoundsRestored -= ViewModel_WindowBoundsRestored;
            _viewModel.HideToTrayRequested -= ViewModel_HideToTrayRequested;
            _viewModel.RestoreWindowRequested -= ViewModel_RestoreWindowRequested;
            _viewModel.ToggleWindowActivationRequested -= ViewModel_ToggleWindowActivationRequested;
            _viewModel.ExitRequested -= ViewModel_ExitRequested;
            TrackDetailsPopup.IsOpen = false;
            TxbTrekInfo.BeginAnimation(Canvas.LeftProperty, null);

            if (!_viewModel.IsWindowHiddenToTray || _viewModel.WindowBounds == null)
            {
                WindowBounds capturedBounds = CaptureCurrentWindowBounds();
                if (capturedBounds != null)
                    _viewModel.UpdateWindowBounds(capturedBounds);
            }

            _viewModel.Shutdown();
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

            var track = SbProgress.Template?.FindName("PART_Track", SbProgress) as Track;
            if (track?.Thumb != null && IsDescendantOf(e.OriginalSource as DependencyObject, track.Thumb))
                return;

            double targetSeconds;
            if (e.Handled)
            {
                // При IsMoveToPointEnabled=True базовый Slider.OnPreviewMouseLeftButtonDown уже точно
                // вычислил и записал новую позицию в SbProgress.Value. Повторный вызов Track.ValueFromPoint
                // до прохода Arrange сложил бы смещение повторно (Value + delta от старого ThumbCenterOffset).
                targetSeconds = SbProgress.Value;
            }
            else if (TryCalculateExactTrackValue(track, e, out double calculated))
            {
                targetSeconds = calculated;
            }
            else
            {
                targetSeconds = SbProgress.Value;
            }

            _viewModel.SeekTo(targetSeconds);
            e.Handled = true;
        }

        private bool TryCalculateExactTrackValue(Track track, MouseButtonEventArgs e, out double value)
        {
            value = SbProgress.Value;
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

            value = SbProgress.Minimum + ratio * (SbProgress.Maximum - SbProgress.Minimum);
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
                _viewModel.SeekTo(SbProgress.Value);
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

        private void UpdateMarqueeAnimation()
        {
            double canvasWidth = MarqueeCanvas.ActualWidth;
            double textWidth = TxbTrekInfo.ActualWidth;

            if (canvasWidth <= 0 || textWidth <= 0)
                return;

            double distance = canvasWidth + textWidth;
            double durationSeconds = Math.Max(MinMarqueeDurationSeconds, distance / MarqueeSpeedPixelsPerSecond);

            var animation = new DoubleAnimation
            {
                From = canvasWidth,
                To = -textWidth,
                Duration = TimeSpan.FromSeconds(durationSeconds),
                RepeatBehavior = RepeatBehavior.Forever
            };

            TxbTrekInfo.BeginAnimation(Canvas.LeftProperty, animation);
        }

        private void FocusPlaylistSearch()
        {
            if (_viewModel.IsCompactMode)
                _viewModel.IsCompactMode = false;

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
            SyncVisualizerTimerState();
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
            SyncVisualizerTimerState();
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
            DragDrop.DoDragDrop(LbxTreks, data, DragDropEffects.Move);
        }

        private void LbxTreks_OnPreviewDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(InternalTrackDragFormat, false))
            {
                e.Effects = !_viewModel.IsFiltering ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
                return;
            }

            bool isAccepted = false;

            if (e.Data.GetDataPresent(DataFormats.FileDrop, true))
            {
                string[] paths = e.Data.GetData(DataFormats.FileDrop, true) as string[];
                isAccepted = _viewModel.CanAcceptDroppedPaths(paths);
            }

            e.Effects = isAccepted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private async void LbxTreks_OnPreviewDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(InternalTrackDragFormat, false))
            {
                e.Handled = true;
                if (_viewModel.IsFiltering)
                    return;

                TrackItem[] draggedTracks = e.Data.GetData(InternalTrackDragFormat, false) as TrackItem[];
                if (draggedTracks == null || draggedTracks.Length == 0)
                    return;

                ListBoxItem targetContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
                int targetIndex = targetContainer?.DataContext is TrackItem targetTrack
                    ? _viewModel.Tracks.IndexOf(targetTrack)
                    : _viewModel.TotalTracks;

                _viewModel.MoveTracksToIndex(draggedTracks, targetIndex);
                return;
            }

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

        private void ViewModel_ScrollToTrackRequested(object sender, TrackItem track)
        {
            if (track != null && LbxTreks.Items.Contains(track))
                LbxTreks.ScrollIntoView(track);
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.Theme))
                ThemeManager.ApplyTheme(_viewModel.Theme, Resources);
            else if (e.PropertyName == nameof(MainViewModel.IsCompactMode))
                ApplyCompactMode(_viewModel.IsCompactMode);
            else if (e.PropertyName == nameof(MainViewModel.IsPlaying) ||
                     e.PropertyName == nameof(MainViewModel.PlaybackState) ||
                     e.PropertyName == nameof(MainViewModel.VisualizerMode))
                SyncVisualizerTimerState();
            else if (e.PropertyName == nameof(MainViewModel.SleepTimerMode) ||
                     e.PropertyName == nameof(MainViewModel.IsSleepTimerCountdown))
                SyncSleepTimerState();
        }

        private void VisualizerBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_viewModel.CycleVisualizerModeCommand.CanExecute(null))
                _viewModel.CycleVisualizerModeCommand.Execute(null);
            e.Handled = true;
        }

        private void VisualizerTimer_Tick(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized ||
                _viewModel.IsWindowHiddenToTray ||
                _viewModel.VisualizerMode == VisualizerMode.Off)
            {
                _visualizerTimer.Stop();
                return;
            }

            AudioSpectrumSnapshot snapshot = _viewModel.CaptureVisualizerSnapshot();
            bool hasEnergy = SpectrumVisualizer.UpdateFrame(snapshot, _viewModel.IsPlaying);
            if (!_viewModel.IsPlaying && !hasEnergy)
                _visualizerTimer.Stop();
        }

        private void SyncVisualizerTimerState()
        {
            if (WindowState == WindowState.Minimized || _viewModel.IsWindowHiddenToTray)
            {
                _visualizerTimer.Stop();
                return;
            }

            if (_viewModel.VisualizerMode == VisualizerMode.Off)
            {
                _visualizerTimer.Stop();
                SpectrumVisualizer.Reset();
                return;
            }

            if (_viewModel.IsPlaying || SpectrumVisualizer.HasActiveEnergy)
            {
                if (!_visualizerTimer.IsEnabled)
                    _visualizerTimer.Start();
            }
            else
            {
                _visualizerTimer.Stop();
            }
        }

        private void ApplyCompactMode(bool isCompact)
        {
            if (_isCompactApplied == isCompact)
                return;

            if (isCompact)
            {
                bool wasMaximized = WindowState == WindowState.Maximized;
                double currentHeight = wasMaximized
                    ? RestoreBounds.Height
                    : (!double.IsNaN(Height) && Height >= NormalMinHeight ? Height : ActualHeight);

                if (wasMaximized)
                    WindowState = WindowState.Normal;

                if (!double.IsNaN(currentHeight) && currentHeight >= NormalMinHeight)
                    _expandedWindowHeight = currentHeight;

                EqualizerPanel.Visibility = Visibility.Collapsed;
                PlaylistGroupBox.Visibility = Visibility.Collapsed;
                BottomStatusBar.Visibility = Visibility.Collapsed;
                PlaylistRow.Height = GridLength.Auto;

                MinHeight = CompactMinHeight;
                ResizeMode = ResizeMode.CanMinimize;
                SizeToContent = SizeToContent.Height;
                _isCompactApplied = true;
            }
            else
            {
                SizeToContent = SizeToContent.Manual;
                ResizeMode = ResizeMode.CanResize;
                MinHeight = NormalMinHeight;
                PlaylistRow.Height = new GridLength(1, GridUnitType.Star);

                EqualizerPanel.Visibility = Visibility.Visible;
                PlaylistGroupBox.Visibility = Visibility.Visible;
                BottomStatusBar.Visibility = Visibility.Visible;

                Height = Math.Max(NormalMinHeight, _expandedWindowHeight);
                _isCompactApplied = false;
            }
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
                MinWidth,
                NormalMinHeight);

            if (constrained == null)
                return;

            _expandedWindowHeight = Math.Max(NormalMinHeight, constrained.Height);
            Width = constrained.Width;
            if (!_isCompactApplied)
                Height = constrained.Height;
            Left = constrained.Left;
            Top = constrained.Top;
        }

        private WindowBounds CaptureCurrentWindowBounds()
        {
            if (WindowState == WindowState.Normal)
            {
                double width = ActualWidth > 0 ? ActualWidth : Width;
                double height = _isCompactApplied
                    ? Math.Max(NormalMinHeight, _expandedWindowHeight)
                    : (ActualHeight > 0 ? ActualHeight : Height);
                return new WindowBounds(Left, Top, width, height).Normalize();
            }

            Rect restore = RestoreBounds;
            if (!restore.IsEmpty && restore.Width > 0 && restore.Height > 0)
            {
                double height = _isCompactApplied
                    ? Math.Max(NormalMinHeight, _expandedWindowHeight)
                    : restore.Height;
                return new WindowBounds(restore.Left, restore.Top, restore.Width, height).Normalize();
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
