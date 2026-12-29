using System.Data.SQLite;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Database.SQLite;
using Chronokeep.Helpers;
using Chronokeep.Test.Database;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Util;
using Chronokeep.Updates;

namespace Chronokeep.Test.UI
{
    /// <summary>Backing up the database before an update.</summary>
    public class DatabaseBackupTests : DatabaseTestBase
    {
        private static object? ScalarIn(string path, string sql)
        {
            using SQLiteConnection connection = new($"Data Source={path};Version=3;Foreign Keys=False");
            connection.Open();
            using SQLiteCommand command = new(sql, connection);
            return command.ExecuteScalar();
        }

        [Fact]
        public async Task A_backup_during_an_unfinished_save_waits_for_it_and_only_has_what_was_saved()
        {
            Exec("CREATE TABLE filler (id INTEGER PRIMARY KEY, x TEXT);" +
                "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 50000) INSERT INTO filler (x) SELECT 'row ' || i FROM n;");
            string backup = Path.Combine(Path.GetDirectoryName(DbPath)!, "backup.sqlite");
            using SQLiteConnection saving = new($"Data Source={DbPath};Version=3;Foreign Keys=False");
            saving.Open();
            using SQLiteCommand command = saving.CreateCommand();
            // A small cache makes the save write to the file before it's finished, like a large save does.
            command.CommandText = "PRAGMA cache_size=20; BEGIN; UPDATE filler SET x = x || ' changed';" +
                "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 20000) INSERT INTO filler (x) SELECT 'new ' || i FROM n;";
            command.ExecuteNonQuery();

            Task backingUp = Task.Run(() => DatabaseHelpers.Backup(DbPath, backup), TestContext.Current.CancellationToken);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            Assert.False(backingUp.IsCompleted);
            command.CommandText = "ROLLBACK;";
            command.ExecuteNonQuery();
            await backingUp;

            Assert.Equal("ok", ScalarIn(backup, "PRAGMA integrity_check;"));
            Assert.Equal(50000L, ScalarIn(backup, "SELECT COUNT(*) FROM filler;"));
            Assert.Equal(0L, ScalarIn(backup, "SELECT COUNT(*) FROM filler WHERE x LIKE '% changed';"));
        }

        [Fact]
        public void A_backup_has_everything_in_the_database()
        {
            var e = AddEvent("Kept Race");
            string backup = Path.Combine(Path.GetDirectoryName(DbPath)!, "backup.sqlite");

            DatabaseHelpers.Backup(DbPath, backup);

            Assert.Equal("Kept Race", new global::Chronokeep.Database.SqLiteInterface(backup).GetEvent(e.Identifier)!.Name);
        }
    }

    /// <summary>The Backup Database button in the update window.</summary>
    public class DownloadWindowBackupTests : UiTestBase
    {
        private readonly string data = Directory.CreateTempSubdirectory("ck-backup-").FullName;

        public override void Dispose()
        {
            base.Dispose();
            try { Directory.Delete(data, true); } catch { }
        }

        private DownloadWindow Open() =>
            Show(new DownloadWindow(new GithubRelease(), new global::Chronokeep.Updates.Version { Major = 2, Minor = 1, Patch = 0 }, MainWindow, data, "http://localhost/"));

        [AvaloniaFact]
        public async Task Backing_up_with_no_database_says_so()
        {
            DownloadWindow window = Open();

            await window.BackupDatabase(data);

            Assert.Contains("There's no database to back up.", Find<TextBlock>(window, "BackupBlock").Text);
        }

        [AvaloniaFact]
        public async Task Backing_up_shows_where_the_backup_is()
        {
            string database = Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);
            new global::Chronokeep.Database.SqLiteInterface(database).Initialize();
            DownloadWindow window = Open();

            await window.BackupDatabase(data);

            string backup = Assert.Single(Directory.GetFiles(data, "*-backup-*"));
            Assert.Contains(backup, Find<TextBlock>(window, "BackupBlock").Text);
            Assert.DoesNotContain("Error backing up", Find<TextBlock>(window, "BackupBlock").Text);
        }

        [AvaloniaFact]
        public void Backups_from_older_versions_are_counted_and_other_files_arent()
        {
            foreach (string name in new[] { "Chronokeep-2025-06-15-backup.sqlite", global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME, "race.sqlite" })
            {
                File.WriteAllText(Path.Combine(data, name), "");
            }
            for (int day = 1; day <= 4; day++)
            {
                Assert.Null(ProgramDatabase.ManyBackupsMessage(data));
                File.WriteAllText(ProgramDatabase.BackupPath(data, new DateTime(2020, 1, day)), "");
            }

            Assert.StartsWith("There are 5 database backups", ProgramDatabase.ManyBackupsMessage(data));
        }

        [AvaloniaFact]
        public void A_backup_has_the_date_and_time_in_its_name()
        {
            Assert.Equal(
                Path.Combine(data, "2026-06-05-140309-backup-" + global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME),
                ProgramDatabase.BackupPath(data, new DateTime(2026, 6, 5, 14, 3, 9)));
        }
    }

    /// <summary>Which package updates Chronokeep on Linux, and cleaning up Windows installers.</summary>
    public class UpdatePackageCleanupTests
    {
        private static Func<string, bool> Has(params string[] files) => f => files.Contains(f);

        [Fact]
        public void Linux_uses_a_deb_when_chronokeep_was_installed_from_one()
        {
            Assert.Equal(UpdateKind.LinuxDeb, UpdatePackage.LinuxKind(Has("/usr/bin/dpkg", "/usr/bin/rpm", "/usr/bin/dnf", "/var/lib/dpkg/info/chronokeep.list")));
        }

        [Fact]
        public void Linux_with_both_package_managers_goes_by_the_installer_it_has()
        {
            // Fedora with dpkg installed is still Fedora.
            Assert.Equal(UpdateKind.LinuxRpm, UpdatePackage.LinuxKind(Has("/usr/bin/dpkg", "/usr/bin/rpm", "/usr/bin/dnf")));
            Assert.Equal(UpdateKind.LinuxRpm, UpdatePackage.LinuxKind(Has("/usr/bin/dpkg", "/usr/bin/rpm", "/usr/bin/zypper")));
            // Debian with rpm installed is still Debian.
            Assert.Equal(UpdateKind.LinuxDeb, UpdatePackage.LinuxKind(Has("/usr/bin/dpkg", "/usr/bin/rpm", "/usr/bin/apt-get")));
        }

        [Fact]
        public void Old_windows_installers_are_deleted_and_nothing_else()
        {
            string folder = Directory.CreateTempSubdirectory("ck-installers-").FullName;
            try
            {
                File.WriteAllText(Path.Combine(folder, "chronokeep-setup-v2.0.0.exe"), "old");
                File.WriteAllText(Path.Combine(folder, "chronokeep-setup-v2.0.1.exe"), "old");
                File.WriteAllText(Path.Combine(folder, "other-setup.exe"), "keep");
                File.WriteAllText(Path.Combine(folder, "chronokeep-setup-notes.txt"), "keep");

                UpdatePackage.DeleteOldInstallers(folder);

                Assert.Equal(["chronokeep-setup-notes.txt", "other-setup.exe"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void A_missing_folder_is_fine()
        {
            UpdatePackage.DeleteOldInstallers(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        }
    }
}
