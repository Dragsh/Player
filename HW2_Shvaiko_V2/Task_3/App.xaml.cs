using System.Windows;
using Task_3.Models;
using Task_3.Services;
using Task_3.ViewModels;
using Task_3.Views;

namespace Task_3
{
    /// <summary>
    /// Composition Root приложения: собирает граф зависимостей и управляет жизненным циклом.
    /// </summary>
    public partial class App : Application
    {
        private MainViewModel _mainViewModel;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var playList = new PlayList();
            var session = new PlaybackSession(playList);
            var errorLog = new FileErrorLogService();

            _mainViewModel = new MainViewModel(
                session,
                new TagLibTrackMetadataService(),
                new XmlPlaylistStorageService(),
                new NAudioPlayerService(),
                new WpfDialogService(),
                new XmlEqualizerSettingsService(),
                new XmlSessionStateService(),
                errorLog,
                new AssemblyAppVersionProvider(),
                new WinFormsTrayIconService(),
                new Win32GlobalHotkeyService(errorLog));

            var window = new MainWindow(_mainViewModel);
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _mainViewModel?.Shutdown();
            base.OnExit(e);
        }
    }
}
