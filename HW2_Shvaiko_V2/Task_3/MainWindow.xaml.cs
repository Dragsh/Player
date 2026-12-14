using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Task_3.Models;
using Task_3.ViewModels;

namespace Task_3
{
    /// <summary>
    /// View-слой главного окна: транслирует UI-жесты (Drag&amp;Drop, перемотка, бегущая строка) в команды ViewModel.
    /// </summary>
    public partial class MainWindow : Window
    {
        private const double MarqueeSpeedPixelsPerSecond = 45.0;
        private const double MinMarqueeDurationSeconds = 6.0;

        private readonly MainViewModel _viewModel;
        private bool _isSyncingSelection;
        private bool _restorePlaylistFocusOnNextSync;

        public MainWindow(MainViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
            _viewModel.SelectionSyncRequested += ViewModel_SelectionSyncRequested;

            if (_viewModel.SelectedTrackCount > 0)
                SyncListBoxSelectionFromViewModel();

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
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            _viewModel.SelectionSyncRequested -= ViewModel_SelectionSyncRequested;
            TxbTrekInfo.BeginAnimation(Canvas.LeftProperty, null);
            _viewModel.Shutdown();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete &&
                LbxTreks.IsKeyboardFocusWithin &&
                _viewModel.RemoveSelectedTrackCommand.CanExecute(null))
            {
                _restorePlaylistFocusOnNextSync = true;
                return;
            }

            if (TryHandleShortcutKey(e.Key, Keyboard.Modifiers, e.OriginalSource as DependencyObject))
                e.Handled = true;
        }

        private bool TryHandleShortcutKey(Key key, ModifierKeys modifiers, DependencyObject originalSource)
        {
            DependencyObject source = originalSource ?? Keyboard.FocusedElement as DependencyObject;

            if (IsTextInputElement(source) || IsInsideMenu(source))
                return false;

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

                case Key.Enter:
                    if (FindAncestor<ListBox>(source) == LbxTreks)
                        return ExecuteCommandIfPossible(_viewModel.PlaySelectedCommand);
                    return false;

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

        private void LbxTreks_OnPreviewDragEnter(object sender, DragEventArgs e)
        {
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
                else if (_viewModel.SelectedTrackCount == _viewModel.TotalTracks && _viewModel.TotalTracks > 0)
                {
                    LbxTreks.SelectAll();
                }
                else
                {
                    LbxTreks.SelectedItems.Clear();
                    foreach (TrackItem track in _viewModel.SelectedTracks)
                        LbxTreks.SelectedItems.Add(track);
                }
            }
            finally
            {
                _isSyncingSelection = false;
            }

            TrackItem primary = _viewModel.SelectedTrack;
            if (primary == null)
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
