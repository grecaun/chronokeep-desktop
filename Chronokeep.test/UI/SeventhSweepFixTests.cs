using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.IO;
using Chronokeep.IO;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing;
using Chronokeep.UI.Import;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Fixes from the seventh look through the program: imports, downloads, chips and the main pages.</summary>
    public class SeventhSweepFixTests : UiTestBase
    {
        public override void Dispose()
        {
            Db.RemoveBibChipAssociations(Db.GetBibChips(-1));
            Globals.UpdateIgnoredChips(Db);
            Globals.SetupValues(Db);
            base.Dispose();
        }

        private ImportFileWindow OpenImport(params string[] lines)
        {
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "people.csv");
            File.WriteAllLines(path, lines);
            IDataImporter importer = new CsvImporter(path);
            importer.FetchHeaders();
            return Show(ImportFileWindow.NewWindow(MainWindow, importer, Db));
        }

        [AvaloniaFact]
        public async Task An_import_cant_be_started_again_while_its_running()
        {
            Event e = AddEvent(makeCurrent: true);
            AddDistance(e.Identifier, "5K");
            ImportFileWindow window = OpenImport("First,Last,Bib,Distance", "Ann,Alpha,1,10K", "Ben,Bravo,2,5K");
            Button done = Find<Button>(window, "Done");
            Click(done);
            Assert.True(done.IsEnabled);

            done.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

            Assert.False(done.IsEnabled);
            Assert.False(Find<Button>(window, "Cancel").IsEnabled);
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");
            Assert.Equal(2, Db.GetParticipants(e.Identifier).Count);
        }

        [AvaloniaFact]
        public async Task Importing_uses_the_age_of_anyone_without_a_birthday()
        {
            Event e = AddEvent(makeCurrent: true);
            AddDistance(e.Identifier, "5K");
            int year = EventDates.Parse(e.Date).Year;
            ImportFileWindow window = OpenImport("First,Last,Birthday,Age,Distance", "Ann,Alpha,1990-03-04,20,5K", "Ben,Bravo,,41,5K", "Cy,Chow,,,5K");

            Click(Find<Button>(window, "Done"));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Dictionary<string, string> born = Db.GetParticipants(e.Identifier).ToDictionary(p => p.FirstName, p => p.Birthdate);
            Assert.Equal("1990/03/04", born["Ann"]);
            Assert.Equal($"{year - 41}/01/01", born["Ben"]);
            Assert.Equal("", born["Cy"]);
        }

        private static ApiPerson Downloaded(string id, string bib, string first, string distance) => new()
        {
            Identifier = id, Bib = bib, First = first, Last = "Lee", Birthdate = "1990/01/02", Distance = distance, Gender = "Woman",
        };

        [AvaloniaFact]
        public void Downloading_people_into_a_backyard_ultra_keeps_its_one_distance()
        {
            Event e = AddEvent(makeCurrent: true);
            e.EventType = TC.EVENT_TYPE_BACKYARD_ULTRA;
            Db.UpdateEvent(e);
            AddDistance(e.Identifier, "Backyard");

            ChronokeepParticipantSource.Download(Db, e, [Downloaded("a", "1", "Ann", "Ultra"), Downloaded("b", "2", "Bea", "Backyard")]);

            Assert.Equal("Backyard", Assert.Single(Db.GetDistances(e.Identifier)).Name);
            Assert.All(Db.GetParticipants(e.Identifier), p => Assert.Equal("Backyard", p.Distance));
            Assert.Equal(2, Db.GetParticipants(e.Identifier).Count);
        }

        [AvaloniaFact]
        public void A_distance_made_by_a_download_is_scored_the_events_way()
        {
            Event e = AddEvent(makeCurrent: true);
            e.EventType = TC.EVENT_TYPE_TIME;
            Db.UpdateEvent(e);

            ChronokeepParticipantSource.Download(Db, e, [Downloaded("a", "1", "Ann", "6 Hour")]);

            Assert.Equal(TC.EVENT_TYPE_TIME, Assert.Single(Db.GetDistances(e.Identifier)).ScoringType);
        }

        [AvaloniaFact]
        public void Downloading_someone_again_keeps_their_registration_date()
        {
            Event e = AddEvent(makeCurrent: true);
            ChronokeepParticipantSource.Download(Db, e, [Downloaded("a", "1", "Ann", "5K")]);
            Participant ann = Assert.Single(Db.GetParticipants(e.Identifier));
            ann.EventSpecific.RegistrationDate = "2026/01/15";
            Db.UpdateParticipant(ann);

            ApiPerson changed = Downloaded("a", "1", "Ann", "5K");
            changed.Mobile = "555-0101";
            ChronokeepParticipantSource.Download(Db, e, [changed]);

            Participant saved = Assert.Single(Db.GetParticipants(e.Identifier));
            Assert.Equal(("555-0101", "2026/01/15"), (saved.Mobile, saved.EventSpecific.RegistrationDate));
        }

        private async Task<ChipAssignmentPage> OpenChips()
        {
            AllowDialogs();
            AddEvent(makeCurrent: true);
            ChipAssignmentPage page = new(MainWindow, Db);
            Host(page);
            await Settle();
            return page;
        }

        [AvaloniaTheory]
        [InlineData("")]
        [InlineData("not a chip")]
        public async Task An_ignored_chip_that_isnt_one_isnt_saved(string typed)
        {
            ChipAssignmentPage page = await OpenChips();

            Find<TextBox>(page, "IgnoredChipBox").Text = typed;
            Click(Find<Button>(page, "SaveIgnored"));

            await WaitForDialog("The chip is not valid.");
            Assert.Empty(Db.GetBibChips(-1));
        }

        [AvaloniaFact]
        public async Task A_chip_isnt_saved_without_a_bib()
        {
            ChipAssignmentPage page = await OpenChips();
            TextBox chip = Find<TextBox>(page, "SingleChipBox");
            Find<TextBox>(page, "SingleBibBox").Text = " ";
            chip.Text = "1234";

            PressKey(chip, Avalonia.Input.PhysicalKey.Enter);

            await WaitForDialog("The bib is not valid.");
            Assert.Empty(Db.GetBibChips(Db.GetCurrentEvent()!.Identifier));
        }

        [AvaloniaFact]
        public void Copying_segments_keeps_what_was_typed()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance from = AddDistance(e.Identifier, "10K");
            Distance into = AddDistance(e.Identifier, "5K");
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, Constants.Settings.SETTING_FALSE);
            Db.AddSegment(new Segment(e.Identifier, from.Identifier, TC.LOCATION_FINISH, 1, 0.0, 3.1, Constants.Distances.MILES, "Old Name", "", ""));
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            List<SegmentPart> Rows() => [.. Find<ItemsControl>(page, "SegmentsBox").ItemsSource!.OfType<SegmentPart>()];
            Find<TextBox>(Assert.Single(Rows()), "SegName").Text = "Halfway";

            page.CopyFromDistance(into.Identifier, from.Identifier);
            Pump();

            Assert.Equal(["Halfway", "Halfway"], Rows().Select(x => x.MySegment.Name));
        }

        [AvaloniaFact]
        public void Safe_mode_shows_the_reads_of_the_event_thats_open()
        {
            Event first = AddEvent("First", DateString(2025), makeCurrent: true);
            Event second = AddEvent("Second", DateString(2026));
            MinTimingPage page = new(MainWindow, Db);
            Host(page);
            object? reads = Find<ContentControl>(page, "TimingFrame").Content;

            page.UpdateView();
            Assert.Same(reads, Find<ContentControl>(page, "TimingFrame").Content);

            Db.SetCurrentEvent(second.Identifier);
            page.UpdateView();

            Assert.NotEqual(first.Identifier, second.Identifier);
            Assert.NotSame(reads, Find<ContentControl>(page, "TimingFrame").Content);
            Assert.IsType<TimingRawReadsPage>(Find<ContentControl>(page, "TimingFrame").Content);
        }

        [AvaloniaFact]
        public void A_start_time_being_typed_is_left_alone_when_the_page_updates()
        {
            Event e = AddEvent(makeCurrent: true);
            e.StartSeconds = 8 * 3600;
            Db.UpdateEvent(e);
            TimingPage page = new(MainWindow, Db);
            Host(page);
            MaskedTextBox startTime = Find<MaskedTextBox>(page, "StartTime");
            startTime.Focus();
            Pump();
            startTime.Text = "09:1_:__.___";
            string? typed = startTime.Text;

            page.UpdateView();

            Assert.Equal(typed, startTime.Text);
        }

        [AvaloniaFact]
        public void Enter_in_an_empty_start_time_doesnt_start_the_race()
        {
            Event e = AddEvent(makeCurrent: true);
            e.StartSeconds = -1;
            Db.UpdateEvent(e);
            AddDistance(e.Identifier, "5K");
            TimingPage page = new(MainWindow, Db);
            Host(page);

            PressKey(Find<MaskedTextBox>(page, "StartTime"), Avalonia.Input.PhysicalKey.Enter);

            Assert.Equal(-1, Db.GetCurrentEvent()!.StartSeconds);
            Assert.Equal(0, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public void The_wave_the_clock_is_for_can_be_picked_after_the_start_is_cleared_and_typed_again()
        {
            Event e = AddEvent(makeCurrent: true);
            e.StartSeconds = 8 * 3600;
            Db.UpdateEvent(e);
            AddDistance(e.Identifier, "5K");
            TimingPage page = new(MainWindow, Db);
            Host(page);
            MaskedTextBox startTime = Find<MaskedTextBox>(page, "StartTime");

            PressKey(startTime, Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.Control);
            startTime.Text = "07:30:00.000";
            PressKey(startTime, Avalonia.Input.PhysicalKey.Enter);

            Assert.True(Find<ComboBox>(page, "ElapsedRelativeToBox").IsEnabled);
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Resetting_the_database_also_resets_whats_kept_in_memory(bool hard)
        {
            Constants.Settings.SetupSettings(Db);
            int uploadInterval = int.Parse(Db.GetAppSetting(Constants.Settings.UPLOAD_INTERVAL)!.Value);
            Db.SetAppSetting(Constants.Settings.UPLOAD_INTERVAL, (uploadInterval + 7).ToString());
            Globals.SetupValues(Db);
            Db.AddBibChipAssociation(-1, [new BibChipAssociation { Bib = "9", Chip = "9" }]);
            Globals.UpdateIgnoredChips(Db);
            SettingsPage page = new(MainWindow, Db);
            Host(page);

            await page.ResetDatabase(hard);

            Assert.Equal(uploadInterval, Globals.UploadInterval);
            Assert.Empty(Globals.GetIgnoredChips());
        }
    }
}
