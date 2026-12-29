using System.Data.SQLite;
using Chronokeep.Database;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Test.Network;
using Chronokeep.Test.Timing;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing;
using Chronokeep.UI;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Util;
using Chronokeep.Updates;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// The update download window, against a local stand-in for the GitHub release: it downloads,
    /// checks the file against the release's checksums and attestations, and offers to install.
    /// </summary>
    public class DownloadWindowTests : UiTestBase
    {
        private readonly FakeApiServer server = new();
        private readonly string folder = Directory.CreateTempSubdirectory("ck-update-").FullName;
        private const string Installer = "fake installer bytes";

        public DownloadWindowTests() => AllowDialogs();

        public override void Dispose()
        {
            base.Dispose();
            server.Dispose();
            ProgramFolders.DataOverride = null;
            try { Directory.Delete(folder, true); } catch { }
        }

        private static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        /// <summary>The kind of package this computer would download, and its file name in the release.</summary>
        private static string PackageName() => UpdatePackage.CurrentKind(File.Exists) switch
        {
            UpdateKind.MacDiskImage => "Chronokeep-2.1.0.dmg",
            UpdateKind.LinuxDeb => "chronokeep_2.1.0_amd64.deb",
            UpdateKind.LinuxRpm => "chronokeep-2.1.0.x86_64.rpm",
            _ => "Chronokeep-Setup-2.1.0.exe",
        };

        private void Release(string? checksum = null, bool attested = true, HttpStatusCode download = HttpStatusCode.OK)
        {
            string name = PackageName();
            server.Responder = request => request.Path switch
            {
                _ when request.Path == "files/" + name => (download, Installer),
                "files/SHA256SUMS" => (HttpStatusCode.OK, $"{checksum ?? Sha256(Installer)}  {name}\n"),
                _ when request.Path.StartsWith("attestations/") => (HttpStatusCode.OK, attested ? """{"attestations":[{"bundle":{}}]}""" : """{"attestations":[]}"""),
                _ => (HttpStatusCode.NotFound, "{}"),
            };
        }

        private DownloadWindow Open(bool backUp = false)
        {
            GithubRelease release = new()
            {
                Assets =
                [
                    new Assets { Name = PackageName(), BrowserDownloadUrl = server.Url + "files/" + PackageName() },
                    new Assets { Name = "SHA256SUMS", BrowserDownloadUrl = server.Url + "files/SHA256SUMS" },
                ],
            };
            return Show(new DownloadWindow(release, new global::Chronokeep.Updates.Version { Major = 2, Minor = 1, Patch = 0 }, MainWindow, folder, server.Url + "attestations/sha256:", backUp));
        }

        private string Downloaded() => Directory.GetFiles(folder).SingleOrDefault() ?? "";

        [AvaloniaFact]
        public async Task A_checked_download_is_ready_to_install()
        {
            Release();
            DownloadWindow window = Open();
            Button install = Find<Button>(window, "InstallButton");

            Click(install);
            await WaitUntil(() => Find<TextBlock>(window, "DownloadLabel").Text == "Ready to install v2.1.0", because: "the download and check");

            Assert.Equal(Installer, File.ReadAllText(Downloaded()));
            Assert.Equal("Install", ContentText(install));
            Assert.True(install.IsEnabled);
            Assert.True(Find<Button>(window, "BackupDatabaseButton").IsEnabled);
            Assert.Contains(ServerRequests.Of(server), r => r.Path == "attestations/sha256:" + Sha256(Installer));
        }

        [AvaloniaFact]
        public async Task A_download_that_doesnt_match_its_checksum_is_deleted()
        {
            Release(checksum: new string('a', 64));
            DownloadWindow window = Open();

            Click(Find<Button>(window, "InstallButton"));

            Answer(await WaitForDialog("doesn't match this release's checksum"), false);
            Assert.Equal("", Downloaded());
            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public async Task A_download_github_didnt_build_is_deleted()
        {
            Release(attested: false);
            DownloadWindow window = Open();

            Click(Find<Button>(window, "InstallButton"));

            Answer(await WaitForDialog("GitHub has no record of this file"), false);
            Assert.Equal("", Downloaded());
            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public async Task A_failed_download_says_so_and_leaves_nothing_behind()
        {
            Release(download: HttpStatusCode.NotFound);
            DownloadWindow window = Open();

            Click(Find<Button>(window, "InstallButton"));

            Answer(await WaitForDialog("Unable to download update"), false);
            Assert.Equal("", Downloaded());
            Assert.False(window.IsVisible);
        }

        [AvaloniaTheory]
        [InlineData("files/")]
        [InlineData("attestations/")]
        public async Task Closing_part_way_through_isnt_a_failure_and_leaves_nothing_behind(string during)
        {
            Release();
            using ManualResetEventSlim reached = new(), carryOn = new();
            var respond = server.Responder!;
            server.Responder = request =>
            {
                if (request.Path.StartsWith(during))
                {
                    reached.Set();
                    carryOn.Wait(TimeSpan.FromSeconds(10));
                }
                return respond(request);
            };
            DownloadWindow window = Open();
            Click(Find<Button>(window, "InstallButton"));
            await WaitUntil(() => reached.IsSet, because: "the request to be waiting");
            Assert.NotEqual("", Downloaded());

            window.Close();
            carryOn.Set();

            await WaitUntil(() => Downloaded() == "", because: "the download to be removed");
            await Settle();
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public void Cancel_closes_without_downloading()
        {
            Release();
            DownloadWindow window = Open();

            Click(Find<Button>(window, "CancelButton"));

            Assert.False(window.IsVisible);
            Assert.Empty(ServerRequests.Of(server));
        }

        private string DataFolder()
        {
            string output = Path.Combine(folder, "data");
            Directory.CreateDirectory(output);
            ProgramFolders.DataOverride = output;
            return output;
        }

        private static string[] Backups(string data) => Directory.GetFiles(data, "*-backup-*");

        /// <summary>Downloads the update, with installing replaced by counting how many backups there were at the time.</summary>
        private async Task<(DownloadWindow Window, List<int> Installs)> ReadyToInstall(string data, bool backUp)
        {
            Release();
            DownloadWindow window = Open(backUp);
            List<int> installs = [];
            window.Install = () =>
            {
                installs.Add(Backups(data).Length);
                return Task.CompletedTask;
            };
            Click(Find<Button>(window, "InstallButton"));
            await WaitUntil(() => Find<TextBlock>(window, "DownloadLabel").Text == "Ready to install v2.1.0", because: "the download and check");
            return (window, installs);
        }

        [AvaloniaTheory]
        [InlineData(true, 1)]
        [InlineData(false, 0)]
        public async Task Installing_backs_up_the_database_first_only_when_its_turned_on(bool backUp, int backups)
        {
            string data = DataFolder();
            new SqLiteInterface(Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME)).Initialize();
            (DownloadWindow window, List<int> installs) = await ReadyToInstall(data, backUp);

            Click(Find<Button>(window, "InstallButton"));
            await WaitUntil(() => installs.Count > 0, because: "the install");

            Assert.Equal([backups], installs);
            Assert.All(Backups(data), b =>
            {
                Assert.Matches(@"^\d{4}-\d\d-\d\d-\d{6}-backup-Chronokeep.*\.sqlite$", Path.GetFileName(b));
                Assert.NotNull(new SqLiteInterface(b).GetAppSetting(Constants.Settings.DATABASE_VERSION));
            });
        }

        /// <summary>Makes a database with some backups from other days.</summary>
        private string DataFolderWithBackups(int count)
        {
            string data = DataFolder();
            new SqLiteInterface(Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME)).Initialize();
            for (int day = 1; day <= count; day++)
            {
                File.WriteAllText(ProgramDatabase.BackupPath(data, new DateTime(2020, 1, day)), "old");
            }
            return data;
        }

        [AvaloniaFact]
        public async Task Installing_with_five_backups_waits_for_ok()
        {
            string data = DataFolderWithBackups(4);
            (DownloadWindow window, List<int> installs) = await ReadyToInstall(data, true);
            Button install = Find<Button>(window, "InstallButton");

            Click(install);
            await WaitUntil(() => ContentText(install) == "OK", because: "the message about the backups");
            await Settle();

            Assert.Empty(installs);
            Assert.True(install.IsEnabled);
            Assert.True(Find<ScrollViewer>(window, "BackupPanel").IsVisible);
            Assert.StartsWith("There are 5 database backups in the Data folder.", Find<TextBlock>(window, "BackupBlock").Text);

            Click(install);
            await WaitUntil(() => installs.Count > 0, because: "the install");
            Assert.Equal([5], installs);
        }

        [AvaloniaFact]
        public async Task Installing_with_four_backups_doesnt_wait()
        {
            string data = DataFolderWithBackups(3);
            (DownloadWindow window, List<int> installs) = await ReadyToInstall(data, true);

            Click(Find<Button>(window, "InstallButton"));
            await WaitUntil(() => installs.Count > 0, because: "the install");

            Assert.Equal([4], installs);
        }

        [AvaloniaFact]
        public async Task Backing_up_by_hand_with_five_backups_needs_ok_before_installing()
        {
            string data = DataFolderWithBackups(4);
            (DownloadWindow window, List<int> installs) = await ReadyToInstall(data, false);
            Button install = Find<Button>(window, "InstallButton");

            Click(Find<Button>(window, "BackupDatabaseButton"));
            await WaitUntil(() => ContentText(install) == "OK" && install.IsEnabled, because: "the message about the backups");
            Click(install);

            Assert.Equal("Install", ContentText(install));
            Assert.Equal("Ready to install v2.1.0", Find<TextBlock>(window, "DownloadLabel").Text);
            Assert.Empty(installs);

            Click(install);
            await WaitUntil(() => installs.Count > 0, because: "the install");
        }

        [AvaloniaFact]
        public async Task A_failed_backup_doesnt_install_until_told_to()
        {
            string data = DataFolder();
            File.WriteAllText(Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME), new string('x', 5000));
            (DownloadWindow window, List<int> installs) = await ReadyToInstall(data, true);
            Button install = Find<Button>(window, "InstallButton");

            Click(install);
            await WaitUntil(() => ContentText(install) == "Install Anyway", because: "the backup to fail");

            Assert.Equal("Unable to back up the database", Find<TextBlock>(window, "DownloadLabel").Text);
            Assert.Empty(installs);
            Assert.Empty(Backups(data));

            Click(install);
            await WaitUntil(() => installs.Count > 0, because: "the install");
            Assert.Equal([0], installs);
        }

        [AvaloniaFact]
        public async Task Closing_while_its_backing_up_doesnt_install()
        {
            string data = DataFolder();
            string database = Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);
            new SqLiteInterface(database).Initialize();
            (DownloadWindow window, List<int> installs) = await ReadyToInstall(data, true);
            // The backup waits for a save to finish.
            using SQLiteConnection saving = new($"Data Source={database};Version=3");
            saving.Open();
            using SQLiteCommand command = new("BEGIN EXCLUSIVE;", saving);
            command.ExecuteNonQuery();

            Click(Find<Button>(window, "InstallButton"));
            Assert.Equal("Backing up the database", Find<TextBlock>(window, "DownloadLabel").Text);
            Assert.False(Find<Button>(window, "InstallButton").IsEnabled);
            window.Close();
            command.CommandText = "ROLLBACK;";
            command.ExecuteNonQuery();

            await WaitUntil(() => Find<Button>(window, "InstallButton").IsEnabled, because: "the backup to finish");
            await Settle();
            Assert.Single(Backups(data));
            Assert.Empty(installs);
        }

        [AvaloniaFact]
        public async Task Backing_up_twice_in_a_day_keeps_both_backups()
        {
            string data = Path.Combine(folder, "data");
            Directory.CreateDirectory(data);
            ProgramFolders.DataOverride = data;
            string database = Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);
            new SqLiteInterface(database).Initialize();
            Release();
            DownloadWindow window = Open();
            Button backup = Find<Button>(window, "BackupDatabaseButton");
            TextBlock block = Find<TextBlock>(window, "BackupBlock");

            Click(backup);
            await WaitUntil(() => block.Text!.Contains("-backup-"), because: "the first backup");
            await Task.Delay(1100);
            Click(backup);
            await WaitUntil(() => block.Text!.Split("-backup-").Length == 3, because: "the second backup");

            string[] backups = Directory.GetFiles(data, "*-backup-" + global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);
            Assert.Equal(2, backups.Length);
            Assert.All(backups, b => Assert.NotNull(new SqLiteInterface(b).GetAppSetting(Constants.Settings.DATABASE_VERSION)));
            Assert.DoesNotContain("Error backing up", block.Text);
        }
    }

    /// <summary>Safe mode's window, run against a database in a temporary data folder.</summary>
    public class SafeModeWindowTests : UiTestBase
    {
        private readonly string data = Directory.CreateTempSubdirectory("ck-safe-").FullName;
        private MinWindow? window;

        public SafeModeWindowTests() => ProgramFolders.DataOverride = data;

        public override void Dispose()
        {
            if (window != null)
            {
                window.StopTimingController();
                for (int i = 0; i < 100 && TimingController.IsRunning(); i++) Thread.Sleep(50);
                window.Close();
                Pump();
            }
            base.Dispose();
            ProgramFolders.DataOverride = null;
            // Safe mode opens the shared memory store over its own database; forget it for the next test.
            typeof(global::Chronokeep.MemStore.MemStore).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
            if (global::Chronokeep.UI.MainWindow.MWindow == window) global::Chronokeep.UI.MainWindow.MWindow = null;
            try { Directory.Delete(data, true); } catch { }
        }

        private MinWindow Open()
        {
            window = new MinWindow();
            window.Show();
            Pump();
            return window;
        }

        [AvaloniaFact]
        public void Opens_a_database_in_the_data_folder_with_the_safe_mode_timing_page()
        {
            MinWindow safe = Open();

            Assert.True(File.Exists(Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME)));
            Assert.Equal("", Find<TextBlock>(safe, "EventDate").Text ?? "");
            Assert.IsType<MinTimingPage>(Find<UserControl>(safe, "TheFrame").Content);
        }

        [AvaloniaFact]
        public void System_theme_follows_the_computers_theme()
        {
            MinWindow safe = Open();
            Avalonia.Styling.ThemeVariant? before = Avalonia.Application.Current!.RequestedThemeVariant;
            try
            {
                safe.UpdateTheme(Constants.Settings.THEME_SYSTEM);

                // Default is whatever the computer is set to, on every system.
                Assert.Equal(Avalonia.Styling.ThemeVariant.Default, Avalonia.Application.Current!.RequestedThemeVariant);
                safe.UpdateTheme(Constants.Settings.THEME_DARK);
                Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, Avalonia.Application.Current!.ActualThemeVariant);
            }
            finally
            {
                Avalonia.Application.Current!.RequestedThemeVariant = before;
            }
        }

        [AvaloniaFact]
        public void Shows_the_event_date_written_out()
        {
            SqLiteInterface db = new(Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME));
            db.Initialize();
            int id = db.AddEvent(new Event("Spring Fling", new DateTime(2026, 6, 15).Ticks, "2026"));
            db.SetCurrentEvent(id);

            MinWindow safe = Open();

            Assert.Equal("Spring Fling", Find<TextBlock>(safe, "EventName").Text);
            Assert.Equal("June 15, 2026", Find<TextBlock>(safe, "EventDate").Text);
        }

        [AvaloniaFact]
        public async Task Messages_open_over_the_safe_mode_window()
        {
            MinWindow safe = Open();

            DialogBox.AsyncShow("A reader disconnected.");
            await WaitUntil(() => safe.OwnedWindows.OfType<DialogBox>().Any(), because: "the message to open");

            DialogBox message = safe.OwnedWindows.OfType<DialogBox>().Single();
            Assert.Equal("A reader disconnected.", DialogText(message));
            message.Close();
        }

        [AvaloniaFact]
        public async Task Readers_that_disconnect_together_share_one_message_box()
        {
            Globals.ClearReaderMessages();
            FakeUltra first = new(), second = new();
            MinWindow safe = Open();
            safe.ConnectTimingSystem(new TimingSystem(0, "127.0.0.1", first.Port, Constants.Timing.LOCATION_START, Constants.Readers.SYSTEM_RFID));
            safe.ConnectTimingSystem(new TimingSystem(0, "127.0.0.1", second.Port, Constants.Timing.LOCATION_FINISH, Constants.Readers.SYSTEM_RFID));
            await WaitUntil(() => safe.GetConnectedSystems().Count == 2 && TimingController.IsRunning(), because: "both readers to connect");
            first.Send("Connected,\n");
            second.Send("Connected,\n");
            await Settle();

            first.Dispose();
            second.Dispose();
            await WaitUntil(() => Globals.GetReaderMessages().Count == 2, 10000, "both disconnects");
            await Settle();

            Window box = Assert.Single(safe.OwnedWindows, w => w.IsVisible);
            Assert.IsType<global::Chronokeep.UI.Timing.Notifications.ReaderErrorWindow>(box);
            Assert.Equal(2, Find<ItemsControl>(box, "MessageList").ItemCount);
            Globals.ClearReaderMessages();
            box.Close();
            Pump();
        }

        [AvaloniaFact]
        public async Task Closing_while_timing_asks_and_yes_closes()
        {
            using FakeUltra reader = new();
            MinWindow safe = Open();
            TimingSystem system = new(0, "127.0.0.1", reader.Port, Constants.Timing.LOCATION_FINISH, Constants.Readers.SYSTEM_RFID);
            safe.ConnectTimingSystem(system);
            await WaitUntil(TimingController.IsRunning, because: "timing to start");

            safe.Close();
            Pump();
            Assert.True(safe.IsVisible, "Safe mode closed without asking while timing was running.");
            DialogBox question = await WaitForOwnedDialog(safe, "Are you sure you wish to exit");
            Answer(question, true);
            Pump();

            Assert.False(safe.IsVisible);
            window = null;
        }

        [AvaloniaFact]
        public async Task Closing_while_timing_and_answering_no_stays_open()
        {
            using FakeUltra reader = new();
            MinWindow safe = Open();
            TimingSystem system = new(0, "127.0.0.1", reader.Port, Constants.Timing.LOCATION_FINISH, Constants.Readers.SYSTEM_RFID);
            safe.ConnectTimingSystem(system);
            await WaitUntil(TimingController.IsRunning, because: "timing to start");

            safe.Close();
            Answer(await WaitForOwnedDialog(safe, "Are you sure you wish to exit"), false);
            Pump();

            Assert.True(safe.IsVisible);
        }

        private static async Task<DialogBox> WaitForOwnedDialog(Window owner, string containing)
        {
            await WaitUntil(() => owner.OwnedWindows.OfType<DialogBox>().Any(d => d.IsVisible && DialogText(d).Contains(containing)),
                because: $"a message saying '{containing}'");
            return owner.OwnedWindows.OfType<DialogBox>().Last(d => d.IsVisible && DialogText(d).Contains(containing));
        }
    }
}
