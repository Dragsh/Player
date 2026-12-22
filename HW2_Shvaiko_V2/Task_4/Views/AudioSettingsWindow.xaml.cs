using System;
using System.Windows;
using Task_4.ViewModels;

namespace Task_4.Views
{
    /// <summary>
    /// Окно настроек звукового движка (WASAPI, устройство вывода, Gapless, Crossfade 1–10 с, ReplayGain и Preamp).
    /// </summary>
    public partial class AudioSettingsWindow : Window
    {
        private readonly AudioSettingsViewModel _viewModel;

        public AudioSettingsWindow(AudioSettingsViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
            _viewModel.CloseRequested += ViewModel_CloseRequested;
            SourceInitialized += AudioSettingsWindow_SourceInitialized;
            Closed += AudioSettingsWindow_Closed;
        }

        private void AudioSettingsWindow_SourceInitialized(object sender, EventArgs e)
        {
            NativeWindowThemeHelper.ApplyWindowTheme(this, ThemeManager.CurrentTheme == Models.AppTheme.Dark);
        }

        private void ViewModel_CloseRequested(object sender, EventArgs e)
        {
            Close();
        }

        private void AudioSettingsWindow_Closed(object sender, EventArgs e)
        {
            _viewModel.CloseRequested -= ViewModel_CloseRequested;
            SourceInitialized -= AudioSettingsWindow_SourceInitialized;
            Closed -= AudioSettingsWindow_Closed;
        }
    }
}
