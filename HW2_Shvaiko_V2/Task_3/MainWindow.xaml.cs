using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Task_3.Models;
using Task_3.Services;
using Task_3.ViewModels;

namespace Task_3
{
    /// <summary>
    /// View-слой главного окна: инициализирует DataContext и транслирует UI-жесты (Drag&Drop, перемотка, жизненный цикл окна).
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;

        public MainWindow()
        {
            InitializeComponent();

            var playList = new PlayList();
            var session = new PlaybackSession(playList);
            _viewModel = new MainViewModel(
                playList,
                session,
                new TagLibTrackMetadataService(),
                new XmlPlaylistStorageService(),
                new WpfAudioPlayerService(),
                new WpfDialogService());

            DataContext = _viewModel;
        }

        private void SliderProgres_DragStarted(object sender, DragStartedEventArgs e)
        {
            _viewModel.BeginSeek();
        }

        private void SliderProgres_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            _viewModel.EndSeek();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await _viewModel.InitializeAsync();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _viewModel.Shutdown();
        }

        private void LbxTreks_OnPreviewDragEnter(object sender, DragEventArgs e)
        {
            bool isCorrect = false;

            if (e.Data.GetDataPresent(DataFormats.FileDrop, true))
            {
                isCorrect = true;
                string[] filenames = (string[])e.Data.GetData(DataFormats.FileDrop, true);
                foreach (string filename in filenames)
                {
                    if (!File.Exists(filename))
                    {
                        isCorrect = false;
                        break;
                    }

                    var info = new FileInfo(filename);
                    if (!info.Extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                    {
                        isCorrect = false;
                        break;
                    }
                }
            }

            e.Effects = isCorrect ? DragDropEffects.All : DragDropEffects.None;
            e.Handled = true;
        }

        private async void LbxTreks_OnPreviewDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, true)) return;

            string[] filenames = (string[])e.Data.GetData(DataFormats.FileDrop, true);
            e.Handled = true;
            await _viewModel.AddFilesAsync(filenames);
        }

        private void LbxTreksItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            if (sender is ListBoxItem item && item.DataContext is TrackItem track)
            {
                item.IsSelected = true;
                _viewModel.PlaySelectedCommand.Execute(track);
                e.Handled = true;
            }
        }
    }
}
