using System.Data.SQLite;
using Avalonia.Headless.XUnit;
using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;

namespace Chronokeep.Test.UI
{
    /// <summary>Import Event on the Dashboard, from the point a file has been picked.</summary>
    public class ImportEventTests : UiTestBase
    {
        private string Folder => Path.GetDirectoryName(DbPath)!;

        private DashboardPage OpenDashboard()
        {
            AllowDialogs();
            DashboardPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        /// <summary>An event file with one event per name, each with a distance, two people, two reads and a chip.</summary>
        private string MakeEventFile(string fileName, params string[] eventNames)
        {
            string path = Path.Combine(Folder, fileName);
            SqLiteInterface file = new(path);
            file.Initialize();
            foreach (string name in eventNames)
            {
                Event e = new() { Name = name, Date = "2026/06/15", YearCode = "2026" };
                file.AddEvent(e);
                e.Identifier = file.GetEventId(e);
                file.AddDistance(new Distance("5K", e.Identifier));
                Distance distance = file.GetDistances(e.Identifier).Single();
                file.AddParticipant(NewParticipant(e.Identifier, distance, "1"));
                file.AddParticipant(NewParticipant(e.Identifier, distance, "2", first: "Bob"));
                file.AddChipReads([NewRead(e.Identifier, "100", 10), NewRead(e.Identifier, "200", 20)]);
                file.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { Bib = "1", Chip = "100" }]);
            }
            ReleaseFiles();
            return path;
        }

        private static void ReleaseFiles()
        {
            SQLiteConnection.ClearAllPools();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        private static void Exec(string path, string sql)
        {
            using SQLiteConnection connection = new($"Data Source={path};Version=3;Foreign Keys=False");
            connection.Open();
            using SQLiteCommand command = new(sql, connection);
            command.ExecuteNonQuery();
        }

        private static int ImportCopiesLeft() =>
            Directory.GetFiles(Path.GetTempPath(), "chronokeep-import-*.sqlite").Length;

        private Event Imported(string name) => Db.GetEvents().Single(e => e.Name == name);

        [AvaloniaFact]
        public void Importing_a_file_adds_every_event_and_opens_the_last_one()
        {
            string path = MakeEventFile("two.sqlite", "Race One", "Race Two");
            int copiesBefore = ImportCopiesLeft();

            OpenDashboard().ImportFromFile(path);

            Assert.Equal(["Race One", "Race Two"], Db.GetEvents().Select(e => e.Name).Order());
            Assert.Equal("Race Two", Db.GetCurrentEvent()!.Name);
            Assert.Equal(2, Db.GetParticipants(Imported("Race One").Identifier).Count);
            Assert.Equal(2, SavedDb.GetChipReads(Imported("Race One").Identifier).Count);
            Assert.Equal(copiesBefore, ImportCopiesLeft());
        }

        /// <summary>Overwrites the start of a table, the way a bad disk or an interrupted copy can.</summary>
        private static void Damage(string path, string table)
        {
            long page;
            int size;
            using (SQLiteConnection connection = new($"Data Source={path};Version=3"))
            {
                connection.Open();
                using SQLiteCommand find = new($"SELECT rootpage FROM sqlite_master WHERE type='table' AND name='{table}';", connection);
                page = Convert.ToInt64(find.ExecuteScalar());
                using SQLiteCommand pageSize = new("PRAGMA page_size;", connection);
                size = Convert.ToInt32(pageSize.ExecuteScalar());
            }
            ReleaseFiles();
            using FileStream file = File.OpenWrite(path);
            file.Position = (page - 1) * size;
            file.Write(Enumerable.Repeat((byte)0xFF, size).ToArray());
        }

        [AvaloniaFact]
        public async Task An_event_in_a_damaged_file_isnt_partly_imported_and_can_be_imported_again()
        {
            Event open = AddEvent("Open Race", date: "2025/05/05", makeCurrent: true);
            string damaged = MakeEventFile("damaged.sqlite", "Race One");
            Damage(damaged, "chipreads");
            DashboardPage page = OpenDashboard();

            page.ImportFromFile(damaged);

            await WaitForDialog("Event Race One failed to import because the file is damaged.");
            Assert.Equal(["Open Race"], Db.GetEvents().Select(e => e.Name));
            Assert.Equal(["Open Race"], SavedDb.GetEvents().Select(e => e.Name));
            Assert.Equal(0L, Count("eventspecific"));
            Assert.Equal(open.Identifier, Db.GetCurrentEvent()!.Identifier);

            page.ImportFromFile(MakeEventFile("good.sqlite", "Race One"));

            Assert.Equal(2, SavedDb.GetChipReads(Imported("Race One").Identifier).Count);
        }

        [AvaloniaFact]
        public async Task Removing_a_partly_imported_event_leaves_one_with_the_same_name_in_other_capitals()
        {
            Event kept = AddEvent("RACE ONE", date: "2026/06/15");
            string damaged = MakeEventFile("damaged.sqlite", "Race One");
            Damage(damaged, "chipreads");

            OpenDashboard().ImportFromFile(damaged);

            await WaitForDialog("Event Race One failed to import because the file is damaged.");
            Assert.Equal(kept.Identifier, Assert.Single(SavedDb.GetEvents()).Identifier);
        }

        [AvaloniaFact]
        public async Task Events_that_can_be_imported_still_are_and_everything_is_said_at_once()
        {
            AddEvent("Race Three", date: "2026/06/15");
            string path = MakeEventFile("mixed.sqlite", "Race One", "Race Two", "Race Three");
            // A wave too big to be a number the program can hold only stops the event it's in.
            Exec(path, "UPDATE distances SET distance_wave=9999999999 WHERE event_id=1;");
            ReleaseFiles();

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("Event Race One failed to import because of an error: ");
            Assert.Contains("There's already an event named Race Three", DialogText(Assert.Single(OpenDialogs())));
            Assert.Equal(["Race Three", "Race Two"], Db.GetEvents().Select(e => e.Name).Order());
            Assert.Equal("Race Two", Db.GetCurrentEvent()!.Name);
        }

        [AvaloniaFact]
        public void The_file_picked_can_be_moved_right_after_importing()
        {
            string path = MakeEventFile("moved.sqlite", "Race One");

            OpenDashboard().ImportFromFile(path);

            File.Move(path, path + ".moved");
            Assert.True(File.Exists(path + ".moved"));
        }

        [AvaloniaFact]
        public void Importing_an_older_file_leaves_the_file_as_it_was()
        {
            string path = MakeEventFile("older.sqlite", "Race One");
            Exec(path, "DROP TABLE registration_distances; ALTER TABLE events DROP COLUMN registration_api_id; " +
                "ALTER TABLE events DROP COLUMN registration_race_id; ALTER TABLE events DROP COLUMN registration_comment_fields; " +
                "ALTER TABLE eventspecific DROP COLUMN eventspecific_external_id; ALTER TABLE eventspecific DROP COLUMN eventspecific_removed; " +
                "ALTER TABLE distances DROP COLUMN distance_scoring_type; " +
                $"UPDATE settings SET value='75' WHERE setting='{Constants.Settings.DATABASE_VERSION}';");
            ReleaseFiles();
            byte[] before = File.ReadAllBytes(path);

            OpenDashboard().ImportFromFile(path);

            Assert.Equal(2, Db.GetParticipants(Imported("Race One").Identifier).Count);
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        [AvaloniaFact]
        public async Task A_sqlite_file_that_isnt_an_event_file_is_left_alone_and_says_so()
        {
            string path = Path.Combine(Folder, "notes.sqlite");
            Exec(path, "CREATE TABLE notes (x TEXT); INSERT INTO notes VALUES ('hi');");
            ReleaseFiles();
            byte[] before = File.ReadAllBytes(path);
            int copiesBefore = ImportCopiesLeft();

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("notes.sqlite isn't a Chronokeep event file.");
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Empty(Db.GetEvents());
            Assert.Equal(copiesBefore, ImportCopiesLeft());
        }

        [AvaloniaFact]
        public async Task A_file_that_isnt_a_database_says_so()
        {
            string path = Path.Combine(Folder, "notes.txt");
            File.WriteAllText(path, "These are some notes, not a database. They're long enough to not look like an empty file.");

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("notes.txt isn't a Chronokeep event file.");
            Assert.Empty(Db.GetEvents());
        }

        [AvaloniaFact]
        public async Task A_file_from_a_newer_version_says_to_update()
        {
            string path = MakeEventFile("newer.sqlite", "Race One");
            Exec(path, $"INSERT OR REPLACE INTO settings (setting, value) VALUES ('{Constants.Settings.MINIMUM_COMPATIBLE_DATABASE}', '999');");
            ReleaseFiles();

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("newer.sqlite was saved by a newer version of Chronokeep. Update Chronokeep to import it.");
            Assert.Empty(Db.GetEvents());
        }

        [AvaloniaFact]
        public async Task A_file_with_no_events_says_so()
        {
            string path = MakeEventFile("empty.sqlite");

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("There are no events in empty.sqlite.");
        }

        [AvaloniaFact]
        public async Task An_event_that_already_exists_isnt_imported_and_says_so()
        {
            Event mine = AddEvent("Race One", date: "2026/06/15", makeCurrent: true);
            Distance tenK = AddDistance(mine.Identifier, "10K");
            AddParticipant(mine.Identifier, tenK, "1", first: "Mine");
            string path = MakeEventFile("existing.sqlite", "Race One");
            int copiesBefore = ImportCopiesLeft();

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("There's already an event named Race One on");
            Assert.Single(Db.GetEvents());
            Assert.Equal(["10K"], SavedDb.GetDistances(mine.Identifier).Select(d => d.Name));
            Assert.Equal(["Mine"], SavedDb.GetParticipants(mine.Identifier).Select(p => p.FirstName));
            Assert.Empty(SavedDb.GetChipReads(mine.Identifier));
            Assert.Empty(SavedDb.GetBibChips(mine.Identifier));
            Assert.Equal(mine.Identifier, Db.GetCurrentEvent()!.Identifier);
            Assert.Equal(copiesBefore, ImportCopiesLeft());
        }

        [AvaloniaFact]
        public async Task Other_events_in_the_file_are_still_imported()
        {
            Event mine = AddEvent("Race One", date: "2026/06/15", makeCurrent: true);
            AddDistance(mine.Identifier, "10K");
            string path = MakeEventFile("existing.sqlite", "Race One", "Race Two");
            int copiesBefore = ImportCopiesLeft();

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("There's already an event named Race One on");
            Assert.Equal(["10K"], SavedDb.GetDistances(mine.Identifier).Select(d => d.Name));
            Assert.Empty(SavedDb.GetParticipants(mine.Identifier));
            Assert.Equal(2, SavedDb.GetParticipants(Imported("Race Two").Identifier).Count);
            Assert.Equal("Race Two", Db.GetCurrentEvent()!.Name);
            Assert.Equal(copiesBefore, ImportCopiesLeft());
        }

        [AvaloniaFact]
        public async Task Every_event_that_already_exists_is_named()
        {
            AddEvent("Race One", date: "2026/06/15", makeCurrent: true);
            AddEvent("Race Two", date: "2026/06/15");
            string path = MakeEventFile("existing.sqlite", "Race One", "Race Two");

            OpenDashboard().ImportFromFile(path);

            await WaitForDialog("These events already exist, so they weren't imported: Race One on");
            Assert.Equal(2, Db.GetEvents().Count);
            Assert.All(Db.GetEvents(), e => Assert.Empty(SavedDb.GetParticipants(e.Identifier)));
        }
    }
}
