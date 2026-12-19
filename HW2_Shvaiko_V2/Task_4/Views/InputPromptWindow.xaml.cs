using System;
using System.Windows;
using Task_4.ViewModels;

namespace Task_4.Views
{
    /// <summary>
    /// Компактное темизированное окно ввода текста (используется таймером сна и пользовательскими пресетами эквалайзера).
    /// </summary>
    public partial class InputPromptWindow : Window
    {
        private readonly InputPromptViewModel _viewModel;

        public InputPromptWindow(InputPromptViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
            _viewModel.CloseRequested += ViewModel_CloseRequested;
            SourceInitialized += InputPromptWindow_SourceInitialized;
            Loaded += InputPromptWindow_Loaded;
            Closed += InputPromptWindow_Closed;
        }

        private void InputPromptWindow_SourceInitialized(object sender, EventArgs e)
        {
            NativeWindowThemeHelper.ApplyWindowTheme(this, ThemeManager.CurrentTheme == Models.AppTheme.Dark);
        }

        private void InputPromptWindow_Loaded(object sender, RoutedEventArgs e)
        {
            TxbPromptInput.Focus();
            TxbPromptInput.SelectAll();
        }

        private void ViewModel_CloseRequested(object sender, bool confirmed)
        {
            try
            {
                DialogResult = confirmed;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }

        private void InputPromptWindow_Closed(object sender, EventArgs e)
        {
            _viewModel.CloseRequested -= ViewModel_CloseRequested;
            SourceInitialized -= InputPromptWindow_SourceInitialized;
            Loaded -= InputPromptWindow_Loaded;
            Closed -= InputPromptWindow_Closed;
        }
    }
}
