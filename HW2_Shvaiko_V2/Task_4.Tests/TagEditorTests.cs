using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    public class TagEditorTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampTagEditorTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                foreach (string file in Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }
                    catch
                    {
                    }
                }

                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void TrackItemAndTagEditorViewModel_ValidateYearNotifyBindingsAndNormalizeResult()
        {
            TrackItem track = TestData.CreateTrack("Old Title", "Old Artist", "03:45", @"C:\Music\sample.mp3", album: "Old Album", year: "2001", genre: "Rock");
            var changedProperties = new List<string>();
            track.PropertyChanged += (s, e) => changedProperties.Add(e.PropertyName);

            var edited = new TrackTagEditData(
                track.Path,
                "  New Title  ",
                "  Artist A ; Artist B , Artist A ",
                "  New Album ",
                " 2024 ",
                " Synthwave, Electronic ",
                "MP3 • 320 kbps • 03:45");

            track.ApplyEditedTags(edited);

            Assert.AreEqual("New Title", track.Title);
            Assert.AreEqual("Artist A, Artist B", track.Artist);
            Assert.AreEqual("New Album", track.Album);
            Assert.AreEqual("2024", track.Year);
            Assert.AreEqual("Synthwave, Electronic", track.Genre);
            Assert.AreEqual("Artist A, Artist B - New Title", track.DisplayTitle);
            Assert.AreEqual("1. Artist A, Artist B - New Title", track.DisplayHeader);
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.Title));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.Artist));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.Album));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.Year));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.Genre));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.DisplayTitle));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.DisplayHeader));
            CollectionAssert.Contains(changedProperties, nameof(TrackItem.ToolTipText));

            // Проверка валидации года и сохранения в TagEditorViewModel.
            var vm = new TagEditorViewModel(edited);
            Assert.IsTrue(vm.CanSave);
            Assert.IsFalse(vm.HasValidationError);
            Assert.IsTrue(vm.SaveCommand.CanExecute(null));

            vm.Year = "abcd";
            Assert.IsFalse(vm.CanSave);
            Assert.IsTrue(vm.HasValidationError);
            Assert.AreEqual(Resources.TagEditorInvalidYearMessage, vm.ValidationMessage);
            Assert.IsFalse(vm.SaveCommand.CanExecute(null));

            vm.Year = "0";
            Assert.IsFalse(vm.CanSave);

            vm.Year = "";
            Assert.IsTrue(vm.CanSave);
            Assert.IsFalse(vm.HasValidationError);

            vm.Year = "1999";
            bool? closedSaved = null;
            vm.CloseRequested += (s, saved) => closedSaved = saved;
            vm.SaveCommand.Execute(null);

            Assert.AreEqual(true, closedSaved);
            Assert.IsNotNull(vm.Result);
            Assert.AreEqual("New Title", vm.Result.Title);
            Assert.AreEqual("Artist A, Artist B", vm.Result.Artist);
            Assert.AreEqual("1999", vm.Result.Year);
            Assert.AreEqual("Synthwave, Electronic", vm.Result.Genre);
        }

        [TestMethod]
        public async Task TagLibTrackMetadataService_SaveTrackTagsAsync_RoundTripsRealMp3AndHandlesErrors()
        {
            string sourceMp3 = FindBundledSampleMp3();
            Assert.IsNotNull(sourceMp3, "Для интеграционного теста записи тегов требуется эталонный MP3-файл в Task_4.");

            string tempMp3 = Path.Combine(_tempDir, "editable.mp3");
            File.Copy(sourceMp3, tempMp3);

            var service = new TagLibTrackMetadataService();

            // Сохраняем полный набор тегов в реальный MP3-файл.
            var newTags = new TrackTagEditData(
                tempMp3,
                "Bohemian Test",
                "Queen Tribute",
                "Night At The Lab",
                "1975",
                "Rock, Progressive");

            TrackTagEditData saved = await service.SaveTrackTagsAsync(tempMp3, newTags);
            Assert.AreEqual("Bohemian Test", saved.Title);
            Assert.AreEqual("Queen Tribute", saved.Artist);
            Assert.AreEqual("Night At The Lab", saved.Album);
            Assert.AreEqual("1975", saved.Year);
            Assert.AreEqual("Rock, Progressive", saved.Genre);

            // Перечитываем файл с диска через TagLibTrackMetadataService и проверяем все 5 полей.
            TrackLoadResult reloaded = await service.LoadFromFilesAsync(new[] { tempMp3 });
            Assert.AreEqual(0, reloaded.Errors.Count);
            Assert.AreEqual(1, reloaded.Tracks.Count);
            TrackItem item = reloaded.Tracks[0];
            Assert.AreEqual("Bohemian Test", item.Title);
            Assert.AreEqual("Queen Tribute", item.Artist);
            Assert.AreEqual("Night At The Lab", item.Album);
            Assert.AreEqual("1975", item.Year);
            Assert.AreEqual("Rock, Progressive", item.Genre);

            TrackDetails details = await service.LoadTrackDetailsAsync(tempMp3);
            Assert.AreEqual("Night At The Lab", details.Album);
            Assert.AreEqual("1975", details.Year);
            Assert.AreEqual("Rock, Progressive", details.Genre);

            // Очистка необязательных полей (Album, Year, Genre) корректно сохраняется на диск.
            await service.SaveTrackTagsAsync(tempMp3, new TrackTagEditData(tempMp3, "Clean Title", "Solo", "", "", ""));
            TrackLoadResult cleared = await service.LoadFromFilesAsync(new[] { tempMp3 });
            Assert.AreEqual("Clean Title", cleared.Tracks[0].Title);
            Assert.AreEqual("Solo", cleared.Tracks[0].Artist);
            Assert.AreEqual(string.Empty, cleared.Tracks[0].Album);
            Assert.AreEqual(string.Empty, cleared.Tracks[0].Year);
            Assert.AreEqual(string.Empty, cleared.Tracks[0].Genre);

            // Несуществующий файл -> FileNotFoundException.
            await AssertThrowsAsync<FileNotFoundException>(() =>
                service.SaveTrackTagsAsync(Path.Combine(_tempDir, "missing.mp3"), newTags));

            // Неподдерживаемое расширение -> NotSupportedException.
            string txtFile = Path.Combine(_tempDir, "notes.txt");
            File.WriteAllText(txtFile, "not audio");
            await AssertThrowsAsync<NotSupportedException>(() =>
                service.SaveTrackTagsAsync(txtFile, newTags));

            // Невалидный год -> ArgumentException.
            await AssertThrowsAsync<ArgumentException>(() =>
                service.SaveTrackTagsAsync(tempMp3, new TrackTagEditData(tempMp3, "T", "A", "", "invalid", "")));

            // Файл ReadOnly -> UnauthorizedAccessException.
            File.SetAttributes(tempMp3, FileAttributes.ReadOnly);
            try
            {
                await AssertThrowsAsync<UnauthorizedAccessException>(() =>
                    service.SaveTrackTagsAsync(tempMp3, newTags));
            }
            finally
            {
                File.SetAttributes(tempMp3, FileAttributes.Normal);
            }
        }

        [TestMethod]
        public async Task MainViewModel_EditSelectedTrackTags_UpdatesDuplicatesSearchFilterHeaderAndTrayTooltip()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("Original", "OldBand", "03:20", @"C:\Music\song.mp3", album: "OldAlbum", year: "2000", genre: "Rock");
            TrackItem t1Dup = TestData.CreateTrack("Original", "OldBand", "03:20", @"C:\Music\song.mp3", album: "OldAlbum", year: "2000", genre: "Rock");
            TrackItem t2 = TestData.CreateTrack("Other", "Another", "02:50", @"C:\Music\other.mp3");
            playList.AddTracks(new[] { t1, t1Dup, t2 });

            var metadata = new FakeTrackMetadataService();
            var dialog = new FakeDialogService
            {
                OnEditTrackTags = initial => new TrackTagEditData(
                    initial.FilePath,
                    "Remastered",
                    "NewBand",
                    "Deluxe Edition",
                    "2025",
                    "Indie")
            };
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var tray = new FakeTrayIconService();
            var errorLog = new FakeErrorLogService();

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                errorLog,
                trayIcon: tray))
            {
                Assert.IsFalse(vm.EditSelectedTrackTagsCommand.CanExecute(null), "Без выделения команда недоступна.");

                vm.SelectedTrack = t1;
                Assert.IsTrue(vm.EditSelectedTrackTagsCommand.CanExecute(null));

                // При множественном выделении редактирование одиночного трека отключается.
                vm.UpdateSelectedTracks(new[] { t1, t2 });
                Assert.IsFalse(vm.EditSelectedTrackTagsCommand.CanExecute(null));

                vm.SelectedTrack = t1;
                vm.SearchQuery = "Original";
                Assert.AreEqual(2, vm.FilteredTracks.Count);

                await ((AsyncRelayCommand)vm.EditSelectedTrackTagsCommand).ExecuteAsync(null);

                // Обновлены оба дубликата, активный фильтр пересчитан.
                Assert.AreEqual(1, metadata.SavedTrackTags.Count);
                Assert.AreEqual("Remastered", t1.Title);
                Assert.AreEqual("NewBand", t1.Artist);
                Assert.AreEqual("Deluxe Edition", t1.Album);
                Assert.AreEqual("2025", t1.Year);
                Assert.AreEqual("Indie", t1.Genre);

                Assert.AreEqual("Remastered", t1Dup.Title);
                Assert.AreEqual("NewBand", t1Dup.Artist);
                Assert.AreEqual(0, vm.FilteredTracks.Count, "После переименования треки перестали соответствовать фильтру 'Original'.");

                vm.SearchQuery = "Deluxe";
                Assert.AreEqual(2, vm.FilteredTracks.Count);

                // Отмена диалога не вызывает сохранение.
                dialog.OnEditTrackTags = _ => null;
                vm.SelectedTrack = t2;
                await ((AsyncRelayCommand)vm.EditSelectedTrackTagsCommand).ExecuteAsync(null);
                Assert.AreEqual(1, metadata.SavedTrackTags.Count);

                // Ошибка записи не портит TrackItem, логируется и показывает предупреждение.
                metadata.OnSaveTrackTagsAsync = (p, tags, ct) => Task.FromException<TrackTagEditData>(new IOException("Disk full"));
                dialog.OnEditTrackTags = init => new TrackTagEditData(init.FilePath, "ShouldNotApply", "X", "", "", "");
                await ((AsyncRelayCommand)vm.EditSelectedTrackTagsCommand).ExecuteAsync(null);

                Assert.AreEqual("Other", t2.Title);
                Assert.AreEqual(1, dialog.WarningMessages.Count);
                StringAssert.Contains(dialog.WarningMessages[0].Message, "Disk full");
                Assert.IsTrue(errorLog.Entries.Any(e => e.Category == "TagEditor"));
            }
        }

        [TestMethod]
        public async Task MainViewModel_EditActivePlayingTrack_UnloadsSavesReloadsAtPositionWithoutDuplicateTrayNotification()
        {
            var playList = new PlayList();
            TrackItem active = TestData.CreateTrack("OldSong", "OldArtist", "03:00", @"C:\Music\live.mp3", album: "OldAlbum");
            playList.AddTrack(active);

            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var tray = new FakeTrayIconService();
            bool wasUnloadedDuringSave = false;

            var metadata = new FakeTrackMetadataService
            {
                OnSaveTrackTagsAsync = (path, tags, ct) =>
                {
                    wasUnloadedDuringSave = !audio.HasMedia && audio.UnloadCalls > 0;
                    return Task.FromResult(tags);
                }
            };
            var dialog = new FakeDialogService
            {
                OnEditTrackTags = init => new TrackTagEditData(init.FilePath, "Live Updated", "Live Artist", "Live Album", "2026", "Rock")
            };

            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                new FakeErrorLogService(),
                trayIcon: tray))
            {
                vm.PlayCommand.Execute(null);
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreEqual(1, tray.Notifications.Count);

                vm.SeekTo(47.0);
                Assert.AreEqual(47.0, audio.Position.TotalSeconds, 0.1);

                await ((AsyncRelayCommand)vm.EditCurrentTrackTagsCommand).ExecuteAsync(null);

                Assert.IsTrue(wasUnloadedDuringSave, "Перед записью тегов активного трека аудиофайл должен быть выгружен.");
                Assert.IsTrue(vm.IsPlaying);
                Assert.IsTrue(audio.HasMedia);
                Assert.AreEqual(47.0, audio.Position.TotalSeconds, 0.5, "Позиция воспроизведения должна восстановиться после переоткрытия.");
                Assert.AreEqual(2, audio.PlayCalls, "Воспроизведение должно возобновиться автоматически.");
                Assert.AreEqual(1, tray.Notifications.Count, "Переоткрытие после редактирования тегов не должно дублировать уведомление в трее.");

                StringAssert.Contains(vm.TrackInfoText, "Live Artist - Live Updated");
                Assert.AreEqual("Live Updated", vm.CurrentTrackTitle);
                Assert.AreEqual("Live Artist", vm.CurrentTrackArtist);
                Assert.AreEqual("Live Album", vm.CurrentTrackAlbum);
                Assert.AreEqual("2026", vm.CurrentTrackYear);
                Assert.AreEqual("Rock", vm.CurrentTrackGenre);
                StringAssert.Contains(vm.CurrentTrackSubtitle, "Live Album • 2026 • Rock");
                StringAssert.Contains(tray.LastState.ToolTipText, "Live Artist - Live Updated");
            }
        }

        [TestMethod]
        public async Task MainViewModel_EditActivePlayingRealMp3WithNAudioAndTagLib_UnlocksSavesAndReloadsCleanly()
        {
            string sourceMp3 = FindBundledSampleMp3();
            Assert.IsNotNull(sourceMp3, "Требуется эталонный MP3-файл в Task_4.");

            string tempMp3 = Path.Combine(_tempDir, "playing_lock_test.mp3");
            File.Copy(sourceMp3, tempMp3);

            var metadata = new TagLibTrackMetadataService();
            TrackLoadResult initial = await metadata.LoadFromFilesAsync(new[] { tempMp3 });
            Assert.AreEqual(1, initial.Tracks.Count);

            var playList = new PlayList();
            playList.AddTrack(initial.Tracks[0]);

            var dialog = new FakeDialogService
            {
                OnEditTrackTags = init => new TrackTagEditData(init.FilePath, "Saved While Loaded", "NAudio Test", "Unlocked Album", "2026", "Rock")
            };

            using (var audio = new NAudioPlayerService())
            using (var vm = new MainViewModel(
                new PlaybackSession(playList),
                metadata,
                new FakePlaylistStorageService(),
                audio,
                dialog,
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                new FakeErrorLogService()))
            {
                // Загружаем трек (открывается реальный AudioFileReader и держит файловый дескриптор Windows) и ставим на паузу на 1.5 сек.
                vm.PlaySelectedCommand.Execute(initial.Tracks[0]);
                vm.PauseCommand.Execute(null);
                vm.SeekTo(1.5);
                Assert.IsTrue(audio.HasMedia);

                await ((AsyncRelayCommand)vm.EditCurrentTrackTagsCommand).ExecuteAsync(null);

                Assert.AreEqual(0, dialog.WarningMessages.Count,
                    dialog.WarningMessages.Count > 0 ? dialog.WarningMessages[0].Message : string.Empty);
                Assert.IsTrue(audio.HasMedia, "После сохранения тегов файл должен быть снова загружен в NAudioPlayerService.");
                Assert.IsTrue(audio.Position.TotalSeconds >= 1.0, $"Ожидалось восстановление позиции ~1.5 с, получено {audio.Position.TotalSeconds:F2} с.");
                Assert.AreEqual("Saved While Loaded", initial.Tracks[0].Title);
                Assert.AreEqual("NAudio Test", initial.Tracks[0].Artist);
            }

            // Проверяем, что изменения действительно сохранились в файле на диске.
            TrackLoadResult verified = await metadata.LoadFromFilesAsync(new[] { tempMp3 });
            Assert.AreEqual("Saved While Loaded", verified.Tracks[0].Title);
            Assert.AreEqual("NAudio Test", verified.Tracks[0].Artist);
            Assert.AreEqual("Unlocked Album", verified.Tracks[0].Album);
            Assert.AreEqual("2026", verified.Tracks[0].Year);
            Assert.AreEqual("Rock", verified.Tracks[0].Genre);
        }

        [TestMethod]
        public void TagEditorWindow_AndMainWindow_BindFieldsValidationThemeContextMenusAndF2ShortcutInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                // 1. Проверяем TagEditorWindow в тёмной теме Winamp: привязки полей, валидация года и кнопки.
                ThemeManager.ApplyTheme(AppTheme.Dark);
                var editorVm = new TagEditorViewModel(new TrackTagEditData(
                    @"C:\Music\demo.flac",
                    "Demo Title",
                    "Demo Artist",
                    "Demo Album",
                    "2023",
                    "Jazz",
                    "FLAC • 950 kbps • 44,1 kHz • 04:12"));

                var editorWindow = new TagEditorWindow(editorVm);
                try
                {
                    editorWindow.Show();
                    FlushDispatcher();

                    var txbTitle = (TextBox)editorWindow.FindName("TxbTagTitle");
                    var txbArtist = (TextBox)editorWindow.FindName("TxbTagArtist");
                    var txbAlbum = (TextBox)editorWindow.FindName("TxbTagAlbum");
                    var txbYear = (TextBox)editorWindow.FindName("TxbTagYear");
                    var txbGenre = (TextBox)editorWindow.FindName("TxbTagGenre");
                    var txbError = (TextBlock)editorWindow.FindName("TxbValidationError");
                    var btnSave = (Button)editorWindow.FindName("BtnSaveTags");

                    var darkDict = new ResourceDictionary { Source = ThemeManager.GetThemeUri(AppTheme.Dark) };
                    Assert.AreEqual(((SolidColorBrush)darkDict["WindowBackgroundBrush"]).Color, ((SolidColorBrush)editorWindow.Background).Color);
                    Assert.AreEqual("Demo Title", txbTitle.Text);
                    Assert.AreEqual("Demo Artist", txbArtist.Text);
                    Assert.AreEqual("Demo Album", txbAlbum.Text);
                    Assert.AreEqual("2023", txbYear.Text);
                    Assert.AreEqual("Jazz", txbGenre.Text);
                    Assert.AreEqual(Visibility.Collapsed, txbError.Visibility);
                    Assert.IsTrue(btnSave.IsEnabled);

                    txbYear.Text = "99x";
                    FlushDispatcher();
                    Assert.AreEqual(Visibility.Visible, txbError.Visibility);
                    Assert.IsFalse(btnSave.IsEnabled);

                    txbYear.Text = "2024";
                    txbTitle.Text = "Updated Demo";
                    FlushDispatcher();
                    Assert.AreEqual(Visibility.Collapsed, txbError.Visibility);
                    Assert.IsTrue(btnSave.IsEnabled);

                    btnSave.Command.Execute(null);
                    FlushDispatcher();
                    Assert.IsNotNull(editorVm.Result);
                    Assert.AreEqual("Updated Demo", editorVm.Result.Title);
                    Assert.AreEqual("2024", editorVm.Result.Year);
                }
                finally
                {
                    if (editorWindow.IsLoaded)
                        editorWindow.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                }

                // 2. Проверяем интеграцию в MainWindow: контекстное меню LbxTreks, PlaylistActionsMenu, BtnEditCurrentTrackTags и F2.
                var playList = new PlayList();
                TrackItem track = TestData.CreateTrack("Before F2", "Artist", "03:00", @"C:\Music\f2.mp3");
                playList.AddTrack(track);

                var dialog = new FakeDialogService
                {
                    OnEditTrackTags = init => new TrackTagEditData(init.FilePath, "After F2", "Artist", "Album", "2026", "Pop")
                };

                var vm = new MainViewModel(
                    new PlaybackSession(playList),
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) },
                    dialog);

                var mainWindow = new MainWindow(vm)
                {
                    ShowInTaskbar = false,
                    Left = -3000,
                    Top = -3000
                };

                try
                {
                    mainWindow.Show();
                    FlushDispatcher();

                    var listBox = (ListBox)mainWindow.FindName("LbxTreks");
                    var btnActions = (Button)mainWindow.FindName("BtnPlaylistActions");
                    var btnPopupEdit = (Button)mainWindow.FindName("BtnEditCurrentTrackTags");

                    Assert.IsNotNull(listBox?.ContextMenu);
                    Assert.IsNotNull(LogicalTreeHelper.FindLogicalNode(listBox.ContextMenu, "MenuPlaylistEditTags"));
                    Assert.IsNotNull(LogicalTreeHelper.FindLogicalNode(btnActions.ContextMenu, "MenuEditSelectedTrackTags"));
                    Assert.IsNotNull(btnPopupEdit);

                    vm.SelectedTrack = track;
                    FlushDispatcher();

                    var f2Args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(listBox), 0, Key.F2)
                    {
                        RoutedEvent = UIElement.PreviewKeyDownEvent,
                        Source = listBox
                    };
                    mainWindow.RaiseEvent(f2Args);
                    FlushDispatcher();

                    Assert.IsTrue(f2Args.Handled, "Клавиша F2 должна запускать редактирование тегов выбранного трека.");
                    Assert.AreEqual(1, dialog.EditTrackTagsCalls.Count);
                    Assert.AreEqual("After F2", track.Title);
                }
                finally
                {
                    mainWindow.Close();
                    ThemeManager.ApplyTheme(AppTheme.Light);
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
        }

        private static string FindBundledSampleMp3()
        {
            string baseDir = AppContext.BaseDirectory;
            string testDataPath = Path.Combine(baseDir, "TestData", "02 Joga.mp3");
            if (File.Exists(testDataPath))
                return testDataPath;

            string dir = baseDir;
            for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(dir); depth++)
            {
                string testDataNested = Path.Combine(dir, "TestData", "02 Joga.mp3");
                if (File.Exists(testDataNested))
                    return testDataNested;

                string musicFolder = Path.Combine(dir, "Music");
                if (Directory.Exists(musicFolder))
                {
                    string mp3 = Directory.EnumerateFiles(musicFolder, "*.mp3").FirstOrDefault();
                    if (mp3 != null)
                        return mp3;
                }

                string direct = Path.Combine(dir, "02 Joga.mp3");
                if (File.Exists(direct))
                    return direct;

                dir = Directory.GetParent(dir)?.FullName;
            }

            return null;
        }

        private static async Task AssertThrowsAsync<TException>(Func<Task> action) where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException)
            {
                return;
            }

            Assert.Fail($"Ожидалось исключение {typeof(TException).Name}.");
        }

        private static void RunOnStaThread(Action action)
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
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
