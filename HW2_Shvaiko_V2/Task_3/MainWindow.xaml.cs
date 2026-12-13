using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
        private bool _isThumbDragging;

        public MainWindow(MainViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateMarqueeAnimation();
            await _viewModel.InitializeAsync();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            TxbTrekInfo.BeginAnimation(Canvas.LeftProperty, null);
            _viewModel.Shutdown();
        }

        private void SliderProgres_DragStarted(object sender, DragStartedEventArgs e)
        {
            _isThumbDragging = true;
            _viewModel.BeginSeek();
        }

        private void SliderProgres_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            _isThumbDragging = false;
            _viewModel.EndSeek();
        }

        private void SbProgress_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isThumbDragging)
                return;

            _viewModel.SeekTo(SbProgress.Value);
        }

        private void SbProgress_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Left ||
                e.Key == Key.Right ||
                e.Key == Key.PageUp ||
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

        private void LbxTreksItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (sender is ListBoxItem item && item.DataContext is TrackItem track)
            {
                item.IsSelected = true;
                _viewModel.PlaySelectedCommand.Execute(track);
                e.Handled = true;
            }
        }
    }
}
