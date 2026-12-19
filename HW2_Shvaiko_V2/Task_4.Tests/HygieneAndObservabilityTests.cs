using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class HygieneAndObservabilityTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampLogTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public void FileErrorLogService_WritesDailyLogRespectsToggleAndSwallowsInvalidPaths()
        {
            string logDir = Path.Combine(_tempDir, "logs");
            var fixedTime = new DateTime(2026, 12, 16, 13, 15, 30, 123);
            var logger = new FileErrorLogService(logDir, clock: () => fixedTime, isEnabled: true);

            logger.LogError("MediaFailed", "Файл повреждён", new InvalidDataException("Bad frame"));

            string expectedFile = Path.Combine(logDir, "simplewinamp-2026-12-16.log");
            Assert.IsTrue(File.Exists(expectedFile), "Ежедневный файл лога должен быть создан.");

            string content = File.ReadAllText(expectedFile);
            StringAssert.Contains(content, "[2026-12-16 13:15:30.123] [ERROR] [MediaFailed] Файл повреждён");
            StringAssert.Contains(content, "System.IO.InvalidDataException: Bad frame");

            // Отключение логирования прекращает запись.
            logger.IsEnabled = false;
            logger.LogError("PlaylistIO", "Не должно попасть в файл");
            Assert.IsFalse(File.ReadAllText(expectedFile).Contains("Не должно попасть в файл"));

            // Невалидный путь к каталогу не выбрасывает исключение наружу.
            var invalidLogger = new FileErrorLogService("bad|path?<>\\logs");
            invalidLogger.LogError("General", "Безопасный отказ");
        }

        [TestMethod]
        public void MainViewModel_AutoAdvance_SkipsBrokenTrackSilentlyLogsErrorAndPreventsInfiniteLoop()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("Good1", path: @"C:\Music\Good1.mp3");
            TrackItem t2Broken = TestData.CreateTrack("Broken", path: @"C:\Music\Broken.mp3");
            TrackItem t3 = TestData.CreateTrack("Good2", path: @"C:\Music\Good2.mp3");
            playList.AddTracks(new[] { t1, t2Broken, t3 });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService
            {
                AutoOpenDuration = TimeSpan.FromMinutes(3),
                FailLoadWithMessage = path => path.Contains("Broken") ? "Аудиофайл не найден" : null
            };
            var dialog = new FakeDialogService();
            var errorLog = new FakeErrorLogService();

            using (var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                errorLog))
            {
                vm.PlayCommand.Execute(null);
                Assert.AreSame(t1, session.CurrentTrack);
                Assert.IsTrue(vm.IsPlaying);

                // При завершении t1 автопереход пробует Broken -> тихо логирует и сразу переходит к Good2 без MessageBox!
                audio.RaiseMediaEnded();

                Assert.AreSame(t3, session.CurrentTrack);
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreEqual(0, dialog.WarningMessages.Count, "Автопереход не должен показывать навязчивый MessageBox.");
                Assert.AreEqual(1, errorLog.Entries.Count);
                Assert.AreEqual("MediaFailed", errorLog.Entries[0].Category);
                StringAssert.Contains(errorLog.Entries[0].Message, "Broken");

                // Теперь ломаем ВСЕ треки с включённым Repeat -> автопереход останавливается без бесконечного цикла и без MessageBox.
                vm.IsRepeat = true;
                audio.FailLoadWithMessage = _ => "Диск отключён";
                audio.RaiseMediaEnded();

                Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
                Assert.AreEqual(0, dialog.WarningMessages.Count);
                Assert.IsTrue(errorLog.Entries.Count >= 4);
                StringAssert.Contains(vm.StatusText, "Ошибка трека");

                // Ручной запуск битого трека по-прежнему и логирует, и показывает предупреждение пользователю.
                vm.PlaySelectedCommand.Execute(t2Broken);
                Assert.AreEqual(1, dialog.WarningMessages.Count);
                Assert.AreEqual("Диск отключён", dialog.WarningMessages[0].Message);
            }
        }

        [TestMethod]
        public async Task MainViewModel_LogsIoAndMetadataErrorsToErrorLogService()
        {
            var errorLog = new FakeErrorLogService();
            var dialog = new FakeDialogService();

            var eqStorage = new FakeEqualizerSettingsService { LoadException = new InvalidDataException("Bad EQ") };
            var sessionStorage = new FakeSessionStateService
            {
                LoadException = new InvalidDataException("Bad Session"),
                SaveException = new IOException("Session write failed")
            };
            var playlistStorage = new FakePlaylistStorageService
            {
                LoadException = new IOException("Playlist read failed"),
                SaveException = new IOException("Playlist write failed")
            };

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                playlistStorage,
                new FakeAudioPlayerService(),
                dialog,
                eqStorage,
                sessionStorage,
                errorLog);

            await vm.InitializeAsync();
            vm.Shutdown();

            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "EqualizerIO"));
            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "SessionIO" && e.Exception is InvalidDataException));
            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "SessionIO" && e.Exception is IOException));
            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "PlaylistIO" && e.Exception.Message == "Playlist read failed"));
            Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "PlaylistIO" && e.Exception.Message == "Playlist write failed"));
        }

        [TestMethod]
        public void Resources_ProvideUnifiedRussianStrings_AndMainWindowLoadsViewsAndImagesCleanly()
        {
            Assert.AreEqual("Воспроизведение остановлено", Resources.StatusNotPlaying);
            Assert.AreEqual("Файл не выбран", Resources.StatusNoFileSelected);
            Assert.AreEqual("Плейлист", Resources.PlaylistHeaderDefault);
            StringAssert.Contains(Resources.AudioFilesDialogFilter, "Аудиофайлы");
            Assert.IsFalse(Resources.StatusNotPlaying.Contains("Not playing"));
            Assert.IsFalse(Resources.StatusNoFileSelected.Contains("No file selected"));

            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        app.InitializeComponent();
                    }

                    var vm = new MainViewModel(
                        new PlaybackSession(new PlayList()),
                        new FakeTrackMetadataService(),
                        new FakePlaylistStorageService(),
                        new FakeAudioPlayerService(),
                        new FakeDialogService());

                    Assert.AreEqual(Resources.StatusNotPlaying, vm.StatusText);

                    var window = new MainWindow(vm)
                    {
                        ShowInTaskbar = false,
                        Left = -3000,
                        Top = -3000
                    };

                    try
                    {
                        window.Show();
                        FlushDispatcher();
                        window.UpdateLayout();

                        Assert.IsNotNull(window.Icon, "Иконка окна должна загружаться из /Images/songplaylist.ico.");
                        List<System.Windows.Shapes.Path> vectorIcons = FindVisualDescendants<System.Windows.Shapes.Path>(window);
                        Assert.IsTrue(vectorIcons.Count >= 10, "Все векторные Path-иконки кнопок должны присутствовать в визуальном дереве.");
                        Assert.IsTrue(vectorIcons.All(p => p.Data != null), "Все векторные иконки должны иметь корректную геометрию Data.");
                    }
                    finally
                    {
                        window.Close();
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (threadException != null)
                Assert.Fail(threadException.ToString());
        }

        private static List<T> FindVisualDescendants<T>(DependencyObject root) where T : DependencyObject
        {
            var result = new List<T>();
            if (root == null) return result;

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T typed)
                    result.Add(typed);

                result.AddRange(FindVisualDescendants<T>(child));
            }

            return result;
        }

        private static void FlushDispatcher()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new DispatcherOperationCallback(f =>
                {
                    ((DispatcherFrame)f).Continue = false;
                    return null;
                }),
                frame);
            Dispatcher.PushFrame(frame);
        }
    }
}
