using System.Data.SQLite;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;

namespace Chronokeep.Test.UI
{
    /// <summary>Save Event on the Dashboard, from the point a file has been picked.</summary>
    public class SaveEventTests : UiTestBase
    {
        private string Folder => Path.GetDirectoryName(DbPath)!;

        private DashboardPage OpenDashboard()
        {
            AllowDialogs();
            DashboardPage page = new(MainWindow, Db);
            Host(page);
            page.UpdateView();
            Pump();
            return page;
        }

        private Event SeedRace()
        {
            Event e = AddEvent("Race One", makeCurrent: true);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            AddParticipant(e.Identifier, fiveK, "1");
            AddParticipant(e.Identifier, fiveK, "2", first: "Bob");
            Db.AddChipReads([NewRead(e.Identifier, "100", 10)]);
            AddEvent("Other Race", date: "2025/05/05");
            return e;
        }

        private static int TempSavesLeft() =>
            Directory.GetFiles(Path.GetTempPath(), "chronokeep-save-*.sqlite").Length;

        [AvaloniaFact]
        public void Save_event_is_disabled_until_an_event_is_open()
        {
            DashboardPage page = OpenDashboard();
            Assert.False(Find<Button>(page, "SaveEvent").IsEnabled);

            SeedRace();
            page.UpdateView();

            Assert.True(Find<Button>(page, "SaveEvent").IsEnabled);
        }

        [AvaloniaFact]
        public async Task Saving_with_no_event_open_says_so()
        {
            DashboardPage page = OpenDashboard();

            page.SaveEventToFile(Path.Combine(Folder, "nothing.sqlite"));

            await WaitForDialog("Open an event to save it.");
            Assert.False(File.Exists(Path.Combine(Folder, "nothing.sqlite")));
        }

        [AvaloniaFact]
        public async Task Saving_writes_the_event_and_leaves_the_file_free_to_move()
        {
            SeedRace();
            string path = Path.Combine(Folder, "saved.sqlite");
            int tempBefore = TempSavesLeft();

            OpenDashboard().SaveEventToFile(path);
            File.Move(path, path + ".moved");

            await WaitForDialog("Event saved successfully.");
            SqLiteInterface saved = new(path + ".moved");
            Event savedEvent = Assert.Single(saved.GetEvents());
            Assert.Equal("Race One", savedEvent.Name);
            Assert.Equal(2, saved.GetParticipants(savedEvent.Identifier).Count);
            Assert.Single(saved.GetChipReads(savedEvent.Identifier));
            Assert.Equal(tempBefore, TempSavesLeft());
        }

        [AvaloniaFact]
        public async Task Saving_over_the_database_in_use_is_refused()
        {
            Event race = SeedRace();

            OpenDashboard().SaveEventToFile(DbPath);

            await WaitForDialog("is where Chronokeep keeps all of its events, so the event can't be saved over it.");
            Assert.Equal(2L, Count("events"));
            Assert.Equal(2, SavedDb.GetParticipants(race.Identifier).Count);
        }

        [AvaloniaFact]
        public async Task Saving_over_a_file_another_program_has_open_says_so_and_leaves_it_alone()
        {
            // Only Windows stops a file another program has open from being replaced.
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            SeedRace();
            string path = Path.Combine(Folder, "held.sqlite");
            File.WriteAllText(path, "kept as it was");
            int tempBefore = TempSavesLeft();

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                OpenDashboard().SaveEventToFile(path);
                await WaitForDialog("Unable to save the event to held.sqlite.");
            }

            Assert.Equal("kept as it was", File.ReadAllText(path));
            Assert.Equal(tempBefore, TempSavesLeft());
        }

        [AvaloniaFact]
        public async Task Saving_over_a_file_another_program_has_open_off_windows_leaves_that_program_its_copy()
        {
            // On macOS and Linux the saved file takes the old one's place, and a program that has the old one open
            // keeps reading it until it closes it.
            if (OperatingSystem.IsWindows())
            {
                return;
            }
            Event race = SeedRace();
            string path = Path.Combine(Folder, "held.sqlite");
            File.WriteAllText(path, "kept as it was");
            int tempBefore = TempSavesLeft();

            using (FileStream held = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                OpenDashboard().SaveEventToFile(path);
                await WaitForDialog("Event saved successfully.");
                Assert.Equal("kept as it was", new StreamReader(held).ReadToEnd());
            }

            SqLiteInterface saved = new(path);
            Event savedEvent = Assert.Single(saved.GetEvents());
            Assert.Equal(race.Name, savedEvent.Name);
            Assert.Equal(tempBefore, TempSavesLeft());
        }

        [AvaloniaFact]
        public async Task Saving_over_another_event_file_replaces_it()
        {
            SeedRace();
            string path = Path.Combine(Folder, "existing.sqlite");
            SqLiteInterface existing = new(path);
            existing.Initialize();
            existing.AddEvent(new Event { Name = "Old Race", Date = "2020/01/01", YearCode = "2020" });
            SQLiteConnection.ClearAllPools();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            OpenDashboard().SaveEventToFile(path);

            await WaitForDialog("Event saved successfully.");
            Assert.Equal(["Race One"], new SqLiteInterface(path).GetEvents().Select(e => e.Name));
        }
    }
}
