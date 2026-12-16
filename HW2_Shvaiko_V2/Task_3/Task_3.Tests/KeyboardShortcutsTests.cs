using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_3.Models;
using Task_3.Tests.Fakes;
using Task_3.ViewModels;
using Task_3.Views;

namespace Task_3.Tests
{
    [TestClass]
    public class KeyboardShortcutsTests
    {
        [TestMethod]
        public void PlaybackSession_TogglePlayPause_TransitionsCleanlyAcrossAllStates()
        {
            var playlist = new PlayList();
            var session = new PlaybackSession(playlist);

            // Пустой плейлист -> None, остаётся Stopped.
            Assert.AreSame(PlaybackTransition.None, session.TogglePlayPause());
            Assert.AreEqual(PlaybackState.Stopped, session.State);

            TrackItem t0 = TestData.CreateTrack("First");
            TrackItem t1 = TestData.CreateTrack("Second");
            playlist.AddTracks(new[] { t0, t1 });

            // Stopped без текущего трека -> запуск первого трека.
            PlaybackTransition started = session.TogglePlayPause();
            Assert.AreSame(t0, session.CurrentTrack);
            Assert.AreEqual(PlaybackState.Playing, session.State);
            Assert.IsTrue(started.TrackChanged);
            Assert.IsTrue(started.ShouldPlay);

            // Playing -> Paused.
            PlaybackTransition paused = session.TogglePlayPause();
            Assert.AreEqual(PlaybackState.Paused, session.State);
            Assert.IsFalse(paused.TrackChanged);
            Assert.IsTrue(paused.ShouldPause);

            // Paused -> возобновление без перезагрузки трека.
            PlaybackTransition resumed = session.TogglePlayPause();
            Assert.AreEqual(PlaybackState.Playing, session.State);
            Assert.IsFalse(resumed.TrackChanged);
            Assert.IsTrue(resumed.ShouldPlay);

            // Stopped с активным треком -> запуск активного трека.
            session.Stop();
            Assert.AreEqual(PlaybackState.Stopped, session.State);
            PlaybackTransition restarted = session.TogglePlayPause();
            Assert.AreSame(t0, session.CurrentTrack);
            Assert.AreEqual(PlaybackState.Playing, session.State);
            Assert.IsFalse(restarted.TrackChanged);
            Assert.IsTrue(restarted.ShouldPlay);
        }

        [TestMethod]
        public void MainViewModel_TogglePlayPauseCommand_RespectsEmptyPlaylistAndResumesFromPause()
        {
            var playlist = new PlayList();
            var session = new PlaybackSession(playlist);
            var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromMinutes(3) };
            var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService());

            Assert.IsFalse(vm.TogglePlayPauseCommand.CanExecute(null));
            vm.TogglePlayPauseCommand.Execute(null);
            Assert.AreEqual(0, audio.PlayCalls);

            TrackItem t1 = TestData.CreateTrack("One", "Artist", "03:00", @"C:\Music\1.mp3");
            playlist.AddTrack(t1);
            Assert.IsTrue(vm.TogglePlayPauseCommand.CanExecute(null));

            vm.TogglePlayPauseCommand.Execute(null);
            Assert.IsTrue(vm.IsPlaying);
            Assert.AreEqual(1, audio.LoadedPaths.Count);
            Assert.AreEqual(1, audio.PlayCalls);

            vm.TogglePlayPauseCommand.Execute(null);
            Assert.IsTrue(vm.IsPaused);
            Assert.AreEqual(1, audio.PauseCalls);

            // Перемотка на паузе обновляет CurrentTimeText и StatusText сразу.
            vm.SeekTo(45);
            Assert.AreEqual(45, vm.ProgressValue, 0.001);
            Assert.AreEqual("00:45", vm.CurrentTimeText);
            Assert.AreEqual("00:45 / 03:00", vm.StatusText);

            // Повторный TogglePlayPause возобновляет с 45-й секунды без перезагрузки файла.
            vm.TogglePlayPauseCommand.Execute(null);
            Assert.IsTrue(vm.IsPlaying);
            Assert.AreEqual(1, audio.LoadedPaths.Count);
            Assert.AreEqual(2, audio.PlayCalls);
            Assert.AreEqual(TimeSpan.FromSeconds(45), audio.Position);
        }

        [TestMethod]
        public void MainViewModel_SeekByAndSeekCommands_StepByFiveSecondsAndClampToBounds()
        {
            var playlist = new PlayList();
            var session = new PlaybackSession(playlist);
            var audio = new FakeAudioPlayerService();
            var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService());

            Assert.IsFalse(vm.SeekForwardCommand.CanExecute(null));
            Assert.IsFalse(vm.SeekBackwardCommand.CanExecute(null));

            playlist.AddTrack(TestData.CreateTrack("Track", "Artist", "03:00", @"C:\Music\t.mp3"));
            vm.PlayCommand.Execute(null);
            audio.RaiseMediaOpened(TimeSpan.FromSeconds(180));

            Assert.IsTrue(vm.SeekForwardCommand.CanExecute(null));
            Assert.IsTrue(vm.SeekBackwardCommand.CanExecute(null));

            vm.SeekForwardCommand.Execute(null);
            Assert.AreEqual(5.0, audio.Position.TotalSeconds, 0.001);
            Assert.AreEqual("00:05 / 03:00", vm.StatusText);

            vm.SeekForwardCommand.Execute(null);
            Assert.AreEqual(10.0, audio.Position.TotalSeconds, 0.001);

            vm.SeekBackwardCommand.Execute(null);
            Assert.AreEqual(5.0, audio.Position.TotalSeconds, 0.001);

            vm.SeekBackwardCommand.Execute(null);
            vm.SeekBackwardCommand.Execute(null);
            Assert.AreEqual(0.0, audio.Position.TotalSeconds, 0.001);
            Assert.AreEqual("00:00 / 03:00", vm.StatusText);

            vm.SeekTo(177.0);
            vm.SeekForwardCommand.Execute(null);
            Assert.AreEqual(180.0, audio.Position.TotalSeconds, 0.001);
            Assert.AreEqual("03:00 / 03:00", vm.StatusText);

            // NaN и Infinity безопасно игнорируются.
            vm.SeekBy(double.NaN);
            vm.SeekBy(double.PositiveInfinity);
            vm.SeekBy(double.NegativeInfinity);
            Assert.AreEqual(180.0, audio.Position.TotalSeconds, 0.001);
        }

        [TestMethod]
        public void MainViewModel_VolumeCommandsAndAdjustVolume_StepByFiveAndClampToBounds()
        {
            var playlist = new PlayList();
            var session = new PlaybackSession(playlist);
            var audio = new FakeAudioPlayerService();
            var vm = new MainViewModel(
                session,
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                audio,
                new FakeDialogService());

            Assert.AreEqual(50.0, vm.Volume, 0.001);

            vm.VolumeUpCommand.Execute(null);
            Assert.AreEqual(55.0, vm.Volume, 0.001);
            Assert.AreEqual(55.0, audio.Volume, 0.001);

            vm.VolumeDownCommand.Execute(null);
            Assert.AreEqual(50.0, vm.Volume, 0.001);
            Assert.AreEqual(50.0, audio.Volume, 0.001);

            vm.Volume = 98.0;
            vm.VolumeUpCommand.Execute(null);
            Assert.AreEqual(100.0, vm.Volume, 0.001);

            vm.Volume = 2.0;
            vm.VolumeDownCommand.Execute(null);
            Assert.AreEqual(0.0, vm.Volume, 0.001);

            vm.AdjustVolume(double.NaN);
            vm.AdjustVolume(double.PositiveInfinity);
            Assert.AreEqual(0.0, vm.Volume, 0.001);
        }

        [TestMethod]
        public void MainWindow_InputBindings_RegisterAllHotkeysAndHandleMediaKeysInWpfUi()
        {
            RunInSta(() =>
            {
                var playlist = new PlayList();
                TrackItem t0 = TestData.CreateTrack("T0", "A0", "03:00", @"C:\Music\0.mp3");
                TrackItem t1 = TestData.CreateTrack("T1", "A1", "03:00", @"C:\Music\1.mp3");
                playlist.AddTracks(new[] { t0, t1 });

                var session = new PlaybackSession(playlist);
                var audio = new FakeAudioPlayerService { AutoOpenDuration = TimeSpan.FromSeconds(180) };
                var vm = new MainViewModel(
                    session,
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    audio,
                    new FakeDialogService());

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

                    AssertHasKeyBinding(window, Key.A, ModifierKeys.Control, vm.SelectAllCommand);
                    AssertHasKeyBinding(window, Key.Delete, ModifierKeys.None, vm.RemoveSelectedTrackCommand);
                    AssertHasKeyBinding(window, Key.O, ModifierKeys.Control, vm.OpenFilesCommand);
                    AssertHasKeyBinding(window, Key.MediaPlayPause, ModifierKeys.None, vm.TogglePlayPauseCommand);
                    AssertHasKeyBinding(window, Key.MediaNextTrack, ModifierKeys.None, vm.NextCommand);
                    AssertHasKeyBinding(window, Key.MediaPreviousTrack, ModifierKeys.None, vm.PreviousCommand);
                    AssertHasKeyBinding(window, Key.MediaStop, ModifierKeys.None, vm.StopCommand);
                    AssertHasKeyBinding(window, Key.Up, ModifierKeys.Control, vm.VolumeUpCommand);
                    AssertHasKeyBinding(window, Key.Down, ModifierKeys.Control, vm.VolumeDownCommand);
                    AssertHasKeyBinding(window, Key.Right, ModifierKeys.Control, vm.SeekForwardCommand);
                    AssertHasKeyBinding(window, Key.Left, ModifierKeys.Control, vm.SeekBackwardCommand);

                    var listBox = (ListBox)window.FindName("LbxTreks");
                    listBox.Focus();

                    // MediaPlayPause запускает первый трек.
                    RaiseKeyEvent(window, listBox, UIElement.KeyDownEvent, Key.MediaPlayPause);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsPlaying);
                    Assert.AreSame(t0, session.CurrentTrack);

                    // MediaNextTrack переключает на второй трек.
                    RaiseKeyEvent(window, listBox, UIElement.KeyDownEvent, Key.MediaNextTrack);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsPlaying);
                    Assert.AreSame(t1, session.CurrentTrack);

                    // MediaPreviousTrack возвращает на первый трек.
                    RaiseKeyEvent(window, listBox, UIElement.KeyDownEvent, Key.MediaPreviousTrack);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsPlaying);
                    Assert.AreSame(t0, session.CurrentTrack);

                    // MediaPlayPause ставит на паузу.
                    RaiseKeyEvent(window, listBox, UIElement.KeyDownEvent, Key.MediaPlayPause);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsPaused);

                    // MediaStop останавливает воспроизведение.
                    RaiseKeyEvent(window, listBox, UIElement.KeyDownEvent, Key.MediaStop);
                    FlushDispatcher();
                    Assert.AreEqual(PlaybackState.Stopped, vm.PlaybackState);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [TestMethod]
        public void MainWindow_PreviewKeyDown_HandlesSpaceArrowsAndEnterWithFocusAwareness()
        {
            RunInSta(() =>
            {
                var playlist = new PlayList();
                TrackItem t0 = TestData.CreateTrack("T0", "A0", "03:00", @"C:\Music\0.mp3");
                TrackItem t1 = TestData.CreateTrack("T1", "A1", "03:00", @"C:\Music\1.mp3");
                TrackItem t2 = TestData.CreateTrack("T2", "A2", "03:00", @"C:\Music\2.mp3");
                playlist.AddTracks(new[] { t0, t1, t2 });

                var session = new PlaybackSession(playlist);
                var audio = new FakeAudioPlayerService
                {
                    AutoOpenDuration = TimeSpan.FromSeconds(180)
                };
                var vm = new MainViewModel(
                    session,
                    new FakeTrackMetadataService(),
                    new FakePlaylistStorageService(),
                    audio,
                    new FakeDialogService());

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

                    var listBox = (ListBox)window.FindName("LbxTreks");
                    var btnPlay = (Button)window.FindName("BtnPlay");
                    var chkShuffle = (CheckBox)window.FindName("CheckBoxShaffl");
                    var progressSlider = (Slider)window.FindName("SbProgress");
                    var volumeSlider = (Slider)window.FindName("VolumeSlider");
                    var balanceSlider = (Slider)window.FindName("BalanceSlider");
                    var presetCombo = (ComboBox)window.FindName("CmbEqualizerPreset");
                    var eqBandsControl = (ItemsControl)window.FindName("EqualizerBandsControl");

                    // Стартуем трек 0 на 30-й секунде и громкости 50.
                    vm.PlayCommand.Execute(null);
                    vm.SeekTo(30.0);
                    FlushDispatcher();
                    Assert.IsTrue(vm.IsPlaying);
                    Assert.AreEqual(30.0, audio.Position.TotalSeconds, 0.001);
                    Assert.AreEqual(50.0, vm.Volume, 0.001);

                    // 1. Space на кнопке Play -> ставит на паузу (а не кликает Play повторно).
                    KeyEventArgs spaceOnButton = RaiseKeyEvent(window, btnPlay, UIElement.PreviewKeyDownEvent, Key.Space);
                    Assert.IsTrue(spaceOnButton.Handled);
                    Assert.IsTrue(vm.IsPaused);

                    // 2. Space в ListBox -> возобновляет воспроизведение.
                    KeyEventArgs spaceOnList = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.Space);
                    Assert.IsTrue(spaceOnList.Handled);
                    Assert.IsTrue(vm.IsPlaying);

                    // 3. Space на CheckBox Shuffle -> ставит на паузу, не переключая Shuffle.
                    KeyEventArgs spaceOnCheckBox = RaiseKeyEvent(window, chkShuffle, UIElement.PreviewKeyDownEvent, Key.Space);
                    Assert.IsTrue(spaceOnCheckBox.Handled);
                    Assert.IsTrue(vm.IsPaused);
                    Assert.IsFalse(vm.IsShuffle);

                    // 4. Space при открытом выпадающем списке пресетов не перехватывается.
                    presetCombo.IsDropDownOpen = true;
                    FlushDispatcher();
                    KeyEventArgs spaceOnOpenCombo = RaiseKeyEvent(window, presetCombo, UIElement.PreviewKeyDownEvent, Key.Space);
                    Assert.IsFalse(spaceOnOpenCombo.Handled);
                    Assert.IsTrue(vm.IsPaused);
                    presetCombo.IsDropDownOpen = false;
                    FlushDispatcher();

                    // 5. Left/Right в ListBox и на SbProgress -> перемотка ±5 с.
                    KeyEventArgs rightOnList = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.Right);
                    Assert.IsTrue(rightOnList.Handled);
                    Assert.AreEqual(35.0, audio.Position.TotalSeconds, 0.001);

                    KeyEventArgs leftOnProgress = RaiseKeyEvent(window, progressSlider, UIElement.PreviewKeyDownEvent, Key.Left);
                    Assert.IsTrue(leftOnProgress.Handled);
                    Assert.AreEqual(30.0, audio.Position.TotalSeconds, 0.001);

                    // 6. Left/Right на BalanceSlider, VolumeSlider и ComboBox не перехватываются.
                    KeyEventArgs rightOnBalance = RaiseKeyEvent(window, balanceSlider, UIElement.PreviewKeyDownEvent, Key.Right);
                    Assert.IsFalse(rightOnBalance.Handled);
                    Assert.AreEqual(30.0, audio.Position.TotalSeconds, 0.001);

                    KeyEventArgs leftOnVolume = RaiseKeyEvent(window, volumeSlider, UIElement.PreviewKeyDownEvent, Key.Left);
                    Assert.IsFalse(leftOnVolume.Handled);
                    Assert.AreEqual(30.0, audio.Position.TotalSeconds, 0.001);

                    KeyEventArgs rightOnCombo = RaiseKeyEvent(window, presetCombo, UIElement.PreviewKeyDownEvent, Key.Right);
                    Assert.IsFalse(rightOnCombo.Handled);
                    Assert.AreEqual(30.0, audio.Position.TotalSeconds, 0.001);

                    // 7. Up/Down на кнопке и VolumeSlider -> громкость ±5.
                    KeyEventArgs upOnButton = RaiseKeyEvent(window, btnPlay, UIElement.PreviewKeyDownEvent, Key.Up);
                    Assert.IsTrue(upOnButton.Handled);
                    Assert.AreEqual(55.0, vm.Volume, 0.001);

                    KeyEventArgs downOnVolume = RaiseKeyEvent(window, volumeSlider, UIElement.PreviewKeyDownEvent, Key.Down);
                    Assert.IsTrue(downOnVolume.Handled);
                    Assert.AreEqual(50.0, vm.Volume, 0.001);

                    // 8. Up/Down в ListBox и ComboBox не перехватываются (сохраняется навигация списка/пресетов).
                    KeyEventArgs downOnList = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.Down);
                    Assert.IsFalse(downOnList.Handled);
                    Assert.AreEqual(50.0, vm.Volume, 0.001);

                    KeyEventArgs upOnCombo = RaiseKeyEvent(window, presetCombo, UIElement.PreviewKeyDownEvent, Key.Up);
                    Assert.IsFalse(upOnCombo.Handled);
                    Assert.AreEqual(50.0, vm.Volume, 0.001);

                    // 9. На вертикальном ползунке эквалайзера Up/Down не перехватываются, а Right перематывает +5 с.
                    vm.Equalizer.IsExpanded = true;
                    FlushDispatcher();
                    window.UpdateLayout();

                    Slider eqSlider = FindVisualChild<Slider>(eqBandsControl);
                    Assert.IsNotNull(eqSlider, "В раскрытом эквалайзере должен существовать вертикальный Slider.");
                    Assert.AreEqual(Orientation.Vertical, eqSlider.Orientation);

                    KeyEventArgs upOnEqSlider = RaiseKeyEvent(window, eqSlider, UIElement.PreviewKeyDownEvent, Key.Up);
                    Assert.IsFalse(upOnEqSlider.Handled);
                    Assert.AreEqual(50.0, vm.Volume, 0.001);

                    KeyEventArgs rightOnEqSlider = RaiseKeyEvent(window, eqSlider, UIElement.PreviewKeyDownEvent, Key.Right);
                    Assert.IsTrue(rightOnEqSlider.Handled);
                    Assert.AreEqual(35.0, audio.Position.TotalSeconds, 0.001);

                    // 10. Enter в ListBox запускает выделенный трек.
                    vm.SelectedTrack = t2;
                    FlushDispatcher();
                    KeyEventArgs enterOnList = RaiseKeyEvent(window, listBox, UIElement.PreviewKeyDownEvent, Key.Enter);
                    Assert.IsTrue(enterOnList.Handled);
                    Assert.IsTrue(vm.IsPlaying);
                    Assert.AreSame(t2, session.CurrentTrack);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        private static void AssertHasKeyBinding(Window window, Key key, ModifierKeys modifiers, ICommand expectedCommand)
        {
            foreach (InputBinding binding in window.InputBindings)
            {
                if (binding is KeyBinding kb && kb.Key == key && kb.Modifiers == modifiers)
                {
                    Assert.IsTrue(
                        ReferenceEquals(kb.Command, expectedCommand),
                        $"Клавиша {modifiers}+{key} привязана к неожиданной команде.");
                    return;
                }
            }

            Assert.Fail($"В Window.InputBindings не найдена привязка для {modifiers}+{key}.");
        }

        private static KeyEventArgs RaiseKeyEvent(Window window, UIElement target, RoutedEvent routedEvent, Key key)
        {
            PresentationSource source = PresentationSource.FromVisual(window);
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = routedEvent
            };
            target.RaiseEvent(args);
            return args;
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
                return null;

            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;

                T nested = FindVisualChild<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private static void RunInSta(Action action)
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
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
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
