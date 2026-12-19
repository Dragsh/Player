using System;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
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
    public class AppVersioningTests
    {
        private static readonly Regex SemVerPattern = new Regex(
            @"^(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-beta\.(?<beta>[1-9]\d*))?(?:\+[0-9A-Za-z.-]+)?$",
            RegexOptions.Compiled);

        [TestMethod]
        public void Task3Assembly_MetadataAndSemVerAttributes_AreValidAndSynchronized()
        {
            Assembly appAssembly = typeof(MainViewModel).Assembly;

            string title = appAssembly.GetCustomAttribute<AssemblyTitleAttribute>()?.Title;
            string product = appAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product;
            string informationalVersion = appAssembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            string fileVersion = appAssembly
                .GetCustomAttribute<AssemblyFileVersionAttribute>()
                ?.Version;
            Version assemblyVersion = appAssembly.GetName().Version;

            Assert.AreEqual(Resources.AppTitle, title, "AssemblyTitle должен соответствовать названию приложения.");
            Assert.AreEqual(Resources.AppTitle, product, "AssemblyProduct должен соответствовать названию приложения.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(informationalVersion), "AssemblyInformationalVersion должен быть задан.");

            Match match = SemVerPattern.Match(informationalVersion);
            Assert.IsTrue(
                match.Success,
                $"AssemblyInformationalVersion '{informationalVersion}' должен соответствовать SemVer 2.0.0.");

            string major = match.Groups["major"].Value;
            string minor = match.Groups["minor"].Value;
            string patch = match.Groups["patch"].Value;
            string betaRevision = match.Groups["beta"].Success ? match.Groups["beta"].Value : "0";

            Assert.AreEqual(
                $"{major}.{minor}.0.0",
                assemblyVersion?.ToString(),
                "AssemblyVersion должен соответствовать схеме MAJOR.MINOR.0.0.");

            Assert.AreEqual(
                $"{major}.{minor}.{patch}.{betaRevision}",
                fileVersion,
                "AssemblyFileVersion должен соответствовать схеме MAJOR.MINOR.PATCH.N (или .0 для стабильного релиза).");

            var provider = new AssemblyAppVersionProvider(appAssembly);
            Assert.AreEqual(
                AssemblyAppVersionProvider.NormalizeVersionString(informationalVersion),
                provider.DisplayVersion);
        }

        [TestMethod]
        public void AssemblyAppVersionProvider_NormalizesMetadataAndAppliesFallbacks()
        {
            Assert.AreEqual(
                "0.4.0-beta.1",
                AssemblyAppVersionProvider.NormalizeVersionString("  v0.4.0-beta.1+abc1234  "));

            Assert.AreEqual(
                "1.0.0",
                AssemblyAppVersionProvider.NormalizeVersionString("V1.0.0+20261217"));

            Assert.AreEqual(
                string.Empty,
                AssemblyAppVersionProvider.NormalizeVersionString("   "));

            Assert.AreEqual(
                "0.4.0-beta.2",
                AssemblyAppVersionProvider.ResolveDisplayVersion("0.4.0-beta.2+sha", "0.4.0.2", new Version(0, 4, 0, 0)));

            Assert.AreEqual(
                "0.4.0.2",
                AssemblyAppVersionProvider.ResolveDisplayVersion(null, "0.4.0.2", new Version(0, 4, 0, 0)));

            Assert.AreEqual(
                "0.4.0",
                AssemblyAppVersionProvider.ResolveDisplayVersion("", "  ", new Version(0, 4, 0, 0)));

            Assert.AreEqual(
                string.Empty,
                AssemblyAppVersionProvider.ResolveDisplayVersion(null, null, null));

            Assert.AreEqual(
                string.Empty,
                AssemblyAppVersionProvider.ResolveDisplayVersion((Assembly)null));
        }

        [TestMethod]
        public void MainViewModel_WindowTitle_FormatsVersionAndFallsBackWhenEmpty()
        {
            using (var vm = CreateViewModel(new FakeAppVersionProvider("0.4.0-beta.1+gitsha")))
            {
                Assert.AreEqual("0.4.0-beta.1", vm.AppVersion);
                Assert.AreEqual("Simple Winamp — v0.4.0-beta.1", vm.WindowTitle);
            }

            using (var vm = CreateViewModel(new FakeAppVersionProvider("   ")))
            {
                Assert.AreEqual(string.Empty, vm.AppVersion);
                Assert.AreEqual("Simple Winamp", vm.WindowTitle);
            }

            using (var vm = CreateViewModel(versionProvider: null))
            {
                var expectedVersion = new AssemblyAppVersionProvider().DisplayVersion;
                Assert.AreEqual(expectedVersion, vm.AppVersion);
                Assert.AreEqual($"Simple Winamp — v{expectedVersion}", vm.WindowTitle);
            }
        }

        [TestMethod]
        public void MainWindow_Title_BindsToViewModelWindowTitle()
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

                    using (var vm = CreateViewModel(new FakeAppVersionProvider("0.4.0-beta.1")))
                    {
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

                            Assert.AreEqual("Simple Winamp — v0.4.0-beta.1", window.Title);
                        }
                        finally
                        {
                            window.Close();
                            Dispatcher.CurrentDispatcher.InvokeShutdown();
                        }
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

        private static MainViewModel CreateViewModel(IAppVersionProvider versionProvider)
        {
            return new MainViewModel(
                new PlaybackSession(new PlayList()),
                new FakeTrackMetadataService(),
                new FakePlaylistStorageService(),
                new FakeAudioPlayerService(),
                new FakeDialogService(),
                new FakeEqualizerSettingsService(),
                new FakeSessionStateService(),
                new FakeErrorLogService(),
                versionProvider);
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
