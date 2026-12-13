using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Dialogs;
using System;
using System.Collections.Generic;
using System.Windows;

namespace Task_3.Services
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
                Multiselect = true,
                Filter = "Media files (*.mp3)|*.mp3|All files (*.*)|*.*"
            };

            return dialog.ShowDialog() == true
                ? dialog.FileNames
                : Array.Empty<string>();
        }

        public string PickFolder()
        {
            using (var dialog = new CommonOpenFileDialog { IsFolderPicker = true })
            {
                return dialog.ShowDialog() == CommonFileDialogResult.Ok
                    ? dialog.FileName
                    : null;
            }
        }

        public string PickSavePlaylistFile(string defaultFileName = "playlist")
        {
            var dialog = new SaveFileDialog
            {
                Title = "Сохранить плейлист",
                InitialDirectory = Environment.CurrentDirectory,
                Filter = "XML-файлы (*.xml)|*.xml|Все файлы (*.*)|*.*",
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
                Title = "Открыть плейлист",
                InitialDirectory = Environment.CurrentDirectory,
                Filter = "XML-файлы (*.xml)|*.xml|Все файлы (*.*)|*.*",
                FilterIndex = 1
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public void ShowInfo(string message, string title = "Информация")
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowWarning(string message, string title = "Внимание")
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Exclamation);
        }
    }
}
