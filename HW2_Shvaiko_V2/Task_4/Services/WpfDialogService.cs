using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Windows;
using Task_4.Models;
using Task_4.Properties;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Services
{
    /// <summary>
    /// WPF-реализация диалогов выбора файлов, папок и показа сообщений.
    /// </summary>
    public sealed class WpfDialogService : IDialogService
    {
        public IReadOnlyList<string> PickAudioFiles()
        {
            var dialog = new OpenFileDialog
            {
                Title = Resources.AudioFilesDialogTitle,
                Multiselect = true,
                Filter = TagLibTrackMetadataService.BuildAudioFilesDialogFilter()
            };

            return dialog.ShowDialog() == true
                ? dialog.FileNames
                : Array.Empty<string>();
        }

        public string PickFolder()
        {
            var dialog = new OpenFolderDialog
            {
                Title = Resources.PickFolderDialogTitle,
                Multiselect = false
            };

            return dialog.ShowDialog() == true
                ? dialog.FolderName
                : null;
        }

        public string PickSavePlaylistFile(string defaultFileName = "playlist")
        {
            var dialog = new SaveFileDialog
            {
                Title = Resources.SavePlaylistDialogTitle,
                Filter = Resources.SavePlaylistFilesDialogFilter + "|Плейлист PLS (*.pls)|*.pls",
                FilterIndex = 1,
                DefaultExt = ".xml",
                AddExtension = true,
                FileName = defaultFileName
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string PickOpenPlaylistFile()
        {
            var dialog = new OpenFileDialog
            {
                Title = Resources.OpenPlaylistDialogTitle,
                Filter = Resources.PlaylistFilesDialogFilter.Replace("*.m3u;*.m3u8", "*.m3u;*.m3u8;*.pls") + "|Плейлист PLS (*.pls)|*.pls",
                FilterIndex = 1
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public TrackTagEditData EditTrackTags(TrackTagEditData initialData)
        {
            if (initialData == null)
                return null;

            var editorVm = new TagEditorViewModel(initialData);
            var window = new TagEditorWindow(editorVm);

            Window owner = Application.Current?.MainWindow;
            if (owner != null && owner.IsLoaded && owner.IsVisible)
            {
                window.Owner = owner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            return window.ShowDialog() == true ? editorVm.Result : null;
        }

        public string PromptText(string title, string prompt, string initialValue = "", Func<string, string> validator = null)
        {
            var promptVm = new InputPromptViewModel(title, prompt, initialValue, validator);
            var window = new InputPromptWindow(promptVm);

            Window owner = Application.Current?.MainWindow;
            if (owner != null && owner.IsLoaded && owner.IsVisible)
                window.Owner = owner;
            else
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            return window.ShowDialog() == true ? promptVm.Result : null;
        }

        public void ShowInfo(string message, string title = null)
        {
            Window owner = GetDialogOwner();
            string resolvedTitle = title ?? Resources.InfoDialogTitle;
            if (owner != null)
                MessageBox.Show(owner, message, resolvedTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(message, resolvedTitle, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowWarning(string message, string title = null)
        {
            Window owner = GetDialogOwner();
            string resolvedTitle = title ?? Resources.WarningDialogTitle;
            if (owner != null)
                MessageBox.Show(owner, message, resolvedTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
            else
                MessageBox.Show(message, resolvedTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
        }

        private static Window GetDialogOwner()
        {
            Window owner = Application.Current?.MainWindow;
            return owner != null && owner.IsLoaded && owner.IsVisible ? owner : null;
        }
    }
}
