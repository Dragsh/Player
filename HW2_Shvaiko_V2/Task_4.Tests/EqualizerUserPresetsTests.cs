using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Task_4.Models;
using Task_4.Services;
using Task_4.Tests.Fakes;
using Task_4.ViewModels;
using Task_4.Views;

namespace Task_4.Tests
{
    [TestClass]
    public class EqualizerUserPresetsTests
    {
        private string _tempDir;

        [TestInitialize]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SimpleWinampEqUserPresetsTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }

        [TestMethod]
        public async Task XmlEqualizerSettingsService_RoundTripsUserPresets_SanitizesReservedAndReadsLegacyXml()
        {
            string eqPath = Path.Combine(_tempDir, "equalizerSettings.xml");
            var service = new XmlEqualizerSettingsService(eqPath);

            var settings = new EqualizerSettings
            {
                IsEnabled = true,
                PresetName = "My Headphones",
                BandGains = new List<double> { 4.5, 2.0, 0.0, 3.0, 5.5 },
                UserPresets = new List<EqualizerUserPreset>
                {
                    new EqualizerUserPreset { Name = "My Headphones", BandGains = new List<double> { 4.5, 2.0, 0.0, 3.0, 5.5 } },
                    new EqualizerUserPreset { Name = "Rock", BandGains = new List<double> { 1, 1, 1, 1, 1 } }, // встроенное имя -> отбрасывается
                    new EqualizerUserPreset { Name = "Custom", BandGains = new List<double> { 2, 2, 2, 2, 2 } }, // зарезервировано -> отбрасывается
                    new EqualizerUserPreset { Name = "my headphones", BandGains = new List<double> { -5, -5, -5, -5, -5 } } // дубликат -> отбрасывается
                }
            };

            await service.SaveAsync(settings, eqPath);
            EqualizerSettingsLoadResult loaded = await service.LoadAsync(eqPath);

            Assert.IsTrue(loaded.FileExists);
            Assert.AreEqual("My Headphones", loaded.Settings.PresetName);
            Assert.AreEqual(1, loaded.Settings.UserPresets.Count);
            Assert.AreEqual("My Headphones", loaded.Settings.UserPresets[0].Name);
            CollectionAssert.AreEqual(new[] { 4.5, 2.0, 0.0, 3.0, 5.5 }, loaded.Settings.UserPresets[0].BandGains);

            // Старый XML без <UserPresets> читается без ошибок.
            string legacyPath = Path.Combine(_tempDir, "legacyEq.xml");
            File.WriteAllText(
                legacyPath,
                "<?xml version=\"1.0\"?><EqualizerSettings><IsEnabled>true</IsEnabled><PresetName>Rock</PresetName><BandGains><GainDb>5</GainDb><GainDb>3</GainDb><GainDb>-1</GainDb><GainDb>3</GainDb><GainDb>5</GainDb></BandGains></EqualizerSettings>");

            EqualizerSettingsLoadResult legacy = await service.LoadAsync(legacyPath);
            Assert.IsTrue(legacy.FileExists);
            Assert.AreEqual("Rock", legacy.Settings.PresetName);
            Assert.AreEqual(0, legacy.Settings.UserPresets.Count);
        }

        [TestMethod]
        public void EqualizerViewModel_SaveOverwriteTweakAndDeleteUserPreset_PreservesLiveAudioAndProtectsBuiltIns()
        {
            var audio = new FakeAudioPlayerService();
            var eq = new EqualizerViewModel(audio);

            Assert.IsFalse(eq.CanDeleteSelectedPreset);
            Assert.IsFalse(eq.DeletePresetCommand.CanExecute(null));
            Assert.IsFalse(string.IsNullOrEmpty(EqualizerViewModel.ValidateUserPresetName("")));
            Assert.IsFalse(string.IsNullOrEmpty(EqualizerViewModel.ValidateUserPresetName("Rock")));
            Assert.IsFalse(string.IsNullOrEmpty(EqualizerViewModel.ValidateUserPresetName("Custom")));
            Assert.AreEqual(string.Empty, EqualizerViewModel.ValidateUserPresetName("Night Mix"));

            // Настраиваем ползунки и сохраняем пользовательский пресет.
            eq.Bands[0].GainDb = 6.0;
            eq.Bands[4].GainDb = -3.0;
            Assert.IsTrue(eq.SaveUserPreset("Night Mix"));
            Assert.AreEqual("Night Mix", eq.SelectedPresetName);
            Assert.IsTrue(eq.CanDeleteSelectedPreset);
            Assert.IsTrue(eq.DeletePresetCommand.CanExecute(null));
            CollectionAssert.Contains(eq.PresetNames, "Night Mix");

            // Движение ползунка переводит выбор в Custom, не ломая сохранённый пресет.
            eq.Bands[2].GainDb = 4.0;
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.SelectedPresetName);
            Assert.IsFalse(eq.CanDeleteSelectedPreset);

            // Повторный выбор Night Mix восстанавливает сохранённые 5 полос.
            eq.SelectedPresetName = "Night Mix";
            Assert.AreEqual(6.0, eq.Bands[0].GainDb, 0.001);
            Assert.AreEqual(0.0, eq.Bands[2].GainDb, 0.001);
            Assert.AreEqual(-3.0, eq.Bands[4].GainDb, 0.001);

            // Перезапись существующего пользовательского пресета без учёта регистра.
            eq.Bands[2].GainDb = 2.5;
            Assert.IsTrue(eq.SaveUserPreset("night mix"));
            Assert.AreEqual(1, eq.UserPresets.Count);
            Assert.AreEqual(2.5, eq.UserPresets[0].BandGains[2], 0.001);

            // Удаление пользовательского пресета переводит отображение в Custom без скачка живого звучания!
            double[] gainsBeforeDelete = audio.EqualizerBandGains.ToArray();
            Assert.IsTrue(eq.DeleteSelectedUserPreset());
            Assert.AreEqual(0, eq.UserPresets.Count);
            Assert.IsFalse(eq.PresetNames.Contains("night mix"));
            Assert.AreEqual(EqualizerPresets.CustomPresetName, eq.SelectedPresetName);
            Assert.IsFalse(eq.CanDeleteSelectedPreset);
            CollectionAssert.AreEqual(gainsBeforeDelete, audio.EqualizerBandGains.ToArray());
        }

        [TestMethod]
        public async Task MainViewModel_EqualizerUserPresets_PersistAcrossInitializeAndShutdown()
        {
            var eqStorage = new FakeEqualizerSettingsService
            {
                StoredSettings = new EqualizerSettings
                {
                    IsEnabled = true,
                    PresetName = "Studio",
                    BandGains = new List<double> { 2, 1, 0, 1, 2 },
                    UserPresets = new List<EqualizerUserPreset>
                    {
                        new EqualizerUserPreset { Name = "Studio", BandGains = new List<double> { 2, 1, 0, 1, 2 } }
                    }
                }
            };

            var dialog = new FakeDialogService
            {
                OnPromptText = (title, prompt, initial, validator) =>
                {
                    Assert.AreEqual(string.Empty, validator("Podcast"));
                    return "Podcast";
                }
            };

            var vm = new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                dialog,
                eqStorage,
                new FakeSessionStateService());

            await vm.InitializeAsync();
            Assert.AreEqual("Studio", vm.Equalizer.SelectedPresetName);
            Assert.AreEqual(1, vm.Equalizer.UserPresets.Count);

            vm.Equalizer.Bands[2].GainDb = 5.0;
            vm.Equalizer.SavePresetCommand.Execute(null);
            Assert.AreEqual("Podcast", vm.Equalizer.SelectedPresetName);
            Assert.AreEqual(2, vm.Equalizer.UserPresets.Count);

            vm.Shutdown();
            Assert.AreEqual(1, eqStorage.SavedCalls.Count);
            Assert.AreEqual("Podcast", eqStorage.SavedCalls[0].Settings.PresetName);
            Assert.AreEqual(2, eqStorage.SavedCalls[0].Settings.UserPresets.Count);
        }

        [TestMethod]
        public void MainWindow_EqualizerBody_SaveAndDeletePresetButtons_WorkInWpfUi()
        {
            RunOnStaThread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.InitializeComponent();
                }

                var dialog = new FakeDialogService
                {
                    OnPromptText = (t, p, i, v) => "Custom Rock"
                };

                var vm = new MainViewModel(
                    new PlaybackSession(new PlayList()),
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

                    vm.Equalizer.IsExpanded = true;
                    FlushDispatcher();

                    var btnSave = (Button)window.FindName("BtnSaveEqualizerPreset");
                    var btnDelete = (Button)window.FindName("BtnDeleteEqualizerPreset");
                    var combo = (ComboBox)window.FindName("CmbEqualizerPreset");

                    Assert.IsNotNull(btnSave);
                    Assert.IsNotNull(btnDelete);
                    Assert.IsNotNull(combo);
                    Assert.IsFalse(btnDelete.IsEnabled);

                    vm.Equalizer.Bands[0].GainDb = 7.0;
                    btnSave.Command.Execute(null);
                    FlushDispatcher();

                    Assert.AreEqual("Custom Rock", vm.Equalizer.SelectedPresetName);
                    Assert.AreEqual("Custom Rock", combo.SelectedItem);
                    Assert.IsTrue(btnDelete.IsEnabled);

                    btnDelete.Command.Execute(null);
                    FlushDispatcher();

                    Assert.AreEqual(EqualizerPresets.CustomPresetName, vm.Equalizer.SelectedPresetName);
                    Assert.IsFalse(btnDelete.IsEnabled);
                    Assert.AreEqual(7.0, vm.Equalizer.Bands[0].GainDb, 0.001);
                }
                finally
                {
                    window.Close();
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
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
