using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Services;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4
{
    /// <summary>
    /// Composition Root приложения: собирает граф зависимостей и управляет жизненным циклом.
    /// </summary>
    public partial class App : Application
    {
        private MainViewModel _mainViewModel;
        private FileErrorLogService _errorLog;
        private int _fatalShutdownInitiated;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _errorLog = new FileErrorLogService();

            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

            try
            {
                var playList = new PlayList();
                var session = new PlaybackSession(playList);

                _mainViewModel = new MainViewModel(
                    session,
                    new TagLibTrackMetadataService(),
                    new XmlPlaylistStorageService(),
                    new NAudioPlayerService(),
                    new WpfDialogService(),
                    new XmlEqualizerSettingsService(),
                    new XmlSessionStateService(),
                    _errorLog,
                    new AssemblyAppVersionProvider(),
                    new WinFormsTrayIconService(),
                    new Win32GlobalHotkeyService(_errorLog),
                    new WindowsSmtcService(Dispatcher, _errorLog),
                    new XmlTrackBookmarkService());

                var window = new MainWindow(_mainViewModel);
                MainWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("Startup", "Критическая ошибка при запуске приложения.", ex);
                SafeShutdownOnFatalError();
                ShowFatalErrorDialog(ex);
                Shutdown(-1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            DispatcherUnhandledException -= App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException -= TaskScheduler_UnobservedTaskException;

            _mainViewModel?.Shutdown();
            base.OnExit(e);
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            _errorLog?.LogError("UnhandledUI", "Необработанное исключение UI-потока.", e.Exception);
            SafeShutdownOnFatalError();
            ShowFatalErrorDialog(e.Exception);
            e.Handled = true;
            Shutdown(-1);
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var ex = e.ExceptionObject as Exception;
            _errorLog?.LogError(
                "UnhandledDomain",
                ex != null ? "Необработанное исключение домена приложения." : $"Необработанный сбой домена: {e.ExceptionObject}",
                ex);

            if (e.IsTerminating)
                SafeShutdownOnFatalError();
        }

        private void TaskScheduler_UnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            _errorLog?.LogError("UnobservedTask", "Необработанное исключение фоновой задачи.", e.Exception);
            e.SetObserved();
        }

        private void SafeShutdownOnFatalError()
        {
            if (Interlocked.Exchange(ref _fatalShutdownInitiated, 1) != 0)
                return;

            try
            {
                _mainViewModel?.Shutdown();
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("FatalShutdown", "Ошибка при аварийном завершении работы приложения.", ex);
            }
        }

        private static void ShowFatalErrorDialog(Exception ex)
        {
            try
            {
                string message = string.Format(
                    Task_4.Properties.Resources.UnhandledErrorMessageFormat,
                    ex?.Message ?? string.Empty);
                MessageBox.Show(
                    message,
                    Task_4.Properties.Resources.UnhandledErrorTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
            }
        }
    }
}
