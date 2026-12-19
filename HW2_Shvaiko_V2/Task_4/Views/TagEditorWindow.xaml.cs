using System;
using System.Windows;
using Task_4.ViewModels;

namespace Task_4.Views
{
    /// <summary>
    /// Модальное окно редактирования тегов аудиодорожки с поддержкой светлой и тёмной темы Winamp.
    /// </summary>
    public partial class TagEditorWindow : Window
    {
        private readonly TagEditorViewModel _viewModel;

        public TagEditorWindow(TagEditorViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            DataContext = _viewModel;
            _viewModel.CloseRequested += ViewModel_CloseRequested;
            SourceInitialized += TagEditorWindow_SourceInitialized;
            Loaded += TagEditorWindow_Loaded;
            Closed += TagEditorWindow_Closed;
        }

        private void TagEditorWindow_SourceInitialized(object sender, EventArgs e)
        {
            NativeWindowThemeHelper.ApplyWindowTheme(this, ThemeManager.CurrentTheme == Models.AppTheme.Dark);
        }

        private void TagEditorWindow_Loaded(object sender, RoutedEventArgs e)
        {
            TxbTagTitle.Focus();
            TxbTagTitle.SelectAll();
        }

        private void ViewModel_CloseRequested(object sender, bool saved)
        {
            try
            {
                DialogResult = saved;
            }
            catch (InvalidOperationException)
            {
                // Если окно открыто немодально (например, в STA UI-тесте через Show()), закрываем его напрямую.
                Close();
            }
        }

        private void TagEditorWindow_Closed(object sender, EventArgs e)
        {
            _viewModel.CloseRequested -= ViewModel_CloseRequested;
            SourceInitialized -= TagEditorWindow_SourceInitialized;
            Loaded -= TagEditorWindow_Loaded;
            Closed -= TagEditorWindow_Closed;
        }
    }
}
