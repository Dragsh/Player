using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Properties;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class PlaylistSortAndDedupTests
    {
        [TestMethod]
        public void PlayList_SortByTitleArtistAlbumDurationAndPath_ReindexesAndDetectsNoOp()
        {
            var playList = new PlayList();
            TrackItem t1 = new TrackItem(@"C:\Music\z_track.mp3", "Metallica", "Master of Puppets", "Battery", "05:12", "320", "44,1");
            TrackItem t2 = new TrackItem(@"C:\Music\a_track.mp3", "Aerosmith", "Armageddon", "I Don't Want To Miss A Thing", "04:59", "320", "44,1");
            TrackItem t3 = new TrackItem(@"C:\Music\m_track.mp3", "Queen", "A Night at the Opera", "Bohemian Rhapsody", "01:02:10", "320", "44,1");
            TrackItem t4 = new TrackItem(@"C:\Music\b_track.mp3", "Queen", "Sheer Heart Attack", "Alpha", "02:30", "320", "44,1");

            // Меньше 2 треков -> false.
            playList.AddTrack(t1);
            Assert.IsFalse(playList.Sort(PlaylistSortField.Title));

            playList.AddTracks(new[] { t2, t3, t4 });

            // По названию (Alpha, Battery, Bohemian Rhapsody, I Don't Want To Miss A Thing).
            Assert.IsTrue(playList.Sort(PlaylistSortField.Title));
            CollectionAssert.AreEqual(new[] { t4, t1, t3, t2 }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, playList.Tracks.Select(t => t.Id).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, playList.Tracks.Select(t => t.DisplayNumber).ToArray());

            // Повторная сортировка тем же критерием -> false (порядок не изменился).
            Assert.IsFalse(playList.Sort(PlaylistSortField.Title));

            // По исполнителю (Aerosmith, Metallica, Queen/A Night..., Queen/Sheer...).
            Assert.IsTrue(playList.Sort(PlaylistSortField.Artist));
            CollectionAssert.AreEqual(new[] { t2, t1, t3, t4 }, playList.Tracks.ToArray());

            // По альбому (A Night..., Armageddon, Master..., Sheer...).
            Assert.IsTrue(playList.Sort(PlaylistSortField.Album));
            CollectionAssert.AreEqual(new[] { t3, t2, t1, t4 }, playList.Tracks.ToArray());

            // По длительности (02:30 < 04:59 < 05:12 < 01:02:10 — учитывает часы!).
            Assert.IsTrue(playList.Sort(PlaylistSortField.Duration));
            CollectionAssert.AreEqual(new[] { t4, t2, t1, t3 }, playList.Tracks.ToArray());

            // По длительности в обратном порядке (descending).
            Assert.IsTrue(playList.Sort(PlaylistSortField.Duration, descending: true));
            CollectionAssert.AreEqual(new[] { t3, t1, t2, t4 }, playList.Tracks.ToArray());

            // По пути файла (a_track, b_track, m_track, z_track).
            Assert.IsTrue(playList.Sort(PlaylistSortField.Path));
            CollectionAssert.AreEqual(new[] { t2, t4, t3, t1 }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, playList.Tracks.Select(t => t.Id).ToArray());
        }

        [TestMethod]
        public void PlayList_Reverse_InvertsOrderAndReindexes()
        {
            var playList = new PlayList();
            TrackItem a = TestData.CreateTrack("A");
            TrackItem b = TestData.CreateTrack("B");
            TrackItem c = TestData.CreateTrack("C");

            Assert.IsFalse(playList.Reverse());
            playList.AddTrack(a);
            Assert.IsFalse(playList.Reverse());

            playList.AddTracks(new[] { b, c });
            Assert.IsTrue(playList.Reverse());
            CollectionAssert.AreEqual(new[] { c, b, a }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, playList.Tracks.Select(t => t.Id).ToArray());
        }

        [TestMethod]
        public void PlaybackSession_RemoveDuplicates_MatchesCanonicalPathAndTransfersActiveTrackWithoutStopping()
        {
            var playList = new PlayList();
            TrackItem first = TestData.CreateTrack("Song", path: @"C:\Music\Rock\Song.mp3");
            TrackItem other = TestData.CreateTrack("Other", path: @"C:\Music\Rock\Other.mp3");
            TrackItem dupCaseAndDots = TestData.CreateTrack("Song Copy", path: @"c:\music\Rock\..\Rock\song.mp3");
            TrackItem dupExact = TestData.CreateTrack("Song Copy 2", path: @"C:\Music\Rock\Song.mp3");
            TrackItem empty1 = TestData.CreateTrack("NoPath1", path: "");
            TrackItem empty2 = TestData.CreateTrack("NoPath2", path: "   ");
            playList.AddTracks(new[] { first, other, dupCaseAndDots, dupExact, empty1, empty2 });

            var session = new PlaybackSession(playList);
            session.IsShuffle = true;

            // Играет именно дубликат (dupCaseAndDots), а в истории перемешивания лежит dupExact.
            session.SelectAndPlay(dupExact);
            session.SelectAndPlay(dupCaseAndDots);
            Assert.AreSame(dupCaseAndDots, session.CurrentTrack);
            Assert.IsTrue(session.IsPlaying);
            Assert.IsTrue(dupCaseAndDots.IsPlaying);

            int removed = session.RemoveDuplicates();

            Assert.AreEqual(2, removed);
            CollectionAssert.AreEqual(new[] { first, other, empty1, empty2 }, playList.Tracks.ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, playList.Tracks.Select(t => t.Id).ToArray());

            // Активный трек бесшовно перенесён на первое вхождение (first), воспроизведение не прервано.
            Assert.AreSame(first, session.CurrentTrack);
            Assert.IsTrue(session.IsPlaying);
            Assert.IsTrue(first.IsPlaying);
            Assert.IsFalse(dupCaseAndDots.IsPlaying);

            // Повторный вызов не находит дубликатов.
            Assert.AreEqual(0, session.RemoveDuplicates());
        }

        [TestMethod]
        public void MainViewModel_SortAndReverseCommands_PreservePlaybackSelectionAndCanExecute()
        {
            var playList = new PlayList();
            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };

            using (var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService()))
            {
                Assert.IsFalse(vm.SortByTitleCommand.CanExecute(null));
                Assert.IsFalse(vm.ReversePlaylistCommand.CanExecute(null));
                Assert.IsFalse(vm.RemoveDuplicatesCommand.CanExecute(null));

                TrackItem tC = new TrackItem(@"C:\Music\c.mp3", "Zed", "AlbB", "Charlie", "04:00", "320", "44,1");
                TrackItem tA = new TrackItem(@"C:\Music\a.mp3", "Amy", "AlbC", "Alpha", "02:00", "320", "44,1");
                TrackItem tB = new TrackItem(@"C:\Music\b.mp3", "Bob", "AlbA", "Bravo", "03:00", "320", "44,1");
                playList.AddTracks(new[] { tC, tA, tB });

                Assert.IsTrue(vm.SortByTitleCommand.CanExecute(null));
                Assert.IsTrue(vm.SortByArtistCommand.CanExecute(null));
                Assert.IsTrue(vm.SortByAlbumCommand.CanExecute(null));
                Assert.IsTrue(vm.SortByDurationCommand.CanExecute(null));
                Assert.IsTrue(vm.SortByPathCommand.CanExecute(null));
                Assert.IsTrue(vm.ReversePlaylistCommand.CanExecute(null));

                // Запускаем tC и выделяем [tC, tB].
                vm.PlaySelectedCommand.Execute(tC);
                vm.UpdateSelectedTracks(new[] { tC, tB });
                Assert.AreEqual(1, audio.LoadedPaths.Count);

                // Сортировка по названию -> [tA, tB, tC], воспроизведение tC не перезагружается, выделение сохраняется.
                vm.SortByTitleCommand.Execute(null);
                CollectionAssert.AreEqual(new[] { tA, tB, tC }, vm.Tracks.ToArray());
                CollectionAssert.AreEqual(new[] { tA, tB, tC }, vm.FilteredTracks.ToArray());
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreSame(tC, session.CurrentTrack);
                Assert.AreEqual(1, audio.LoadedPaths.Count);
                CollectionAssert.AreEqual(new[] { tB, tC }, vm.SelectedTracks.ToArray());

                // Обратный порядок -> [tC, tB, tA], после tC следующим по Next идёт tB.
                vm.ReversePlaylistCommand.Execute(null);
                CollectionAssert.AreEqual(new[] { tC, tB, tA }, vm.Tracks.ToArray());
                vm.NextCommand.Execute(null);
                Assert.AreSame(tB, session.CurrentTrack);
            }
        }

        [TestMethod]
        public void MainViewModel_RemoveDuplicatesCommand_TransfersPlayingDuplicateRemapsSelectionAndReportsInfo()
        {
            var playList = new PlayList();
            TrackItem t1 = TestData.CreateTrack("First", path: @"C:\Music\Hit.mp3");
            TrackItem t2 = TestData.CreateTrack("Second", path: @"C:\Music\Other.mp3");
            TrackItem t3Dup = TestData.CreateTrack("First Dup", path: @"c:\music\hit.mp3");
            playList.AddTracks(new[] { t1, t2, t3Dup });

            var session = new PlaybackSession(playList);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var dialog = new FakeDialogService();

            using (var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                dialog))
            {
                // Воспроизводим и выделяем дубликат t3Dup.
                vm.PlaySelectedCommand.Execute(t3Dup);
                Assert.AreEqual(1, audio.LoadedPaths.Count);
                Assert.AreSame(t3Dup, vm.SelectedTrack);

                vm.RemoveDuplicatesCommand.Execute(null);

                Assert.AreEqual(2, vm.TotalTracks);
                CollectionAssert.AreEqual(new[] { t1, t2 }, vm.Tracks.ToArray());
                Assert.AreSame(t1, session.CurrentTrack);
                Assert.IsTrue(vm.IsPlaying);
                Assert.AreEqual(1, audio.LoadedPaths.Count, "Удаление активного дубликата не должно перезагружать аудио.");
                Assert.AreSame(t1, vm.SelectedTrack);
                Assert.AreEqual(1, dialog.InfoMessages.Count);
                Assert.AreEqual(Resources.DuplicatesDialogTitle, dialog.InfoMessages[0].Title);
                Assert.AreEqual(string.Format(Resources.DuplicatesRemovedMessageFormat, 1), dialog.InfoMessages[0].Message);

                // Повторный запуск сообщает, что дубликаты не найдены.
                vm.RemoveDuplicatesCommand.Execute(null);
                Assert.AreEqual(2, dialog.InfoMessages.Count);
                Assert.AreEqual(Resources.NoDuplicatesFoundMessage, dialog.InfoMessages[1].Message);
            }
        }

        [TestMethod]
        public void MainWindow_PlaylistActionsMenu_BindsSortReverseAndDedupCommandsInWpfUi()
        {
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

                    var playList = new PlayList();
                    TrackItem tB = TestData.CreateTrack("Bravo", artist: "B", duration: "04:00", path: @"C:\Music\b.mp3");
                    TrackItem tA = TestData.CreateTrack("Alpha", artist: "A", duration: "02:00", path: @"C:\Music\a.mp3");
                    TrackItem tADup = TestData.CreateTrack("Alpha Copy", artist: "A", duration: "02:00", path: @"c:\music\a.mp3");
                    playList.AddTracks(new[] { tB, tA, tADup });

                    var dialog = new FakeDialogService();
                    var vm = new MainViewModel(
                        new PlaybackSession(playList),
                        new FakeTrackMetadataService(),
                        new FakePlaylistStorageService(),
                        new FakeAudioPlayerService(),
                        dialog);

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

                        var actionsButton = (Button)window.FindName("BtnPlaylistActions");
                        var listBox = (ListBox)window.FindName("LbxTreks");
                        Assert.IsNotNull(actionsButton);
                        Assert.IsNotNull(actionsButton.ContextMenu);

                        // Имитируем клик по кнопке меню -> привязывается DataContext.
                        actionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        FlushDispatcher();

                        var sortByTitle = (MenuItem)window.FindName("MenuSortByTitle");
                        var reverseItem = (MenuItem)window.FindName("MenuReversePlaylist");
                        var removeDups = (MenuItem)window.FindName("MenuRemoveDuplicates");

                        Assert.IsNotNull(sortByTitle);
                        Assert.IsNotNull(reverseItem);
                        Assert.IsNotNull(removeDups);

                        removeDups.Command.Execute(null);
                        FlushDispatcher();
                        Assert.AreEqual(2, listBox.Items.Count);
                        Assert.AreEqual(1, dialog.InfoMessages.Count);

                        sortByTitle.Command.Execute(null);
                        FlushDispatcher();
                        Assert.AreSame(tA, listBox.Items[0]);
                        Assert.AreSame(tB, listBox.Items[1]);

                        reverseItem.Command.Execute(null);
                        FlushDispatcher();
                        Assert.AreSame(tB, listBox.Items[0]);
                        Assert.AreSame(tA, listBox.Items[1]);

                        actionsButton.ContextMenu.IsOpen = false;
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
