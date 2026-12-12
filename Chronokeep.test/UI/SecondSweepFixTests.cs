using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Export;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Util;
using System.Globalization;
using System.Reflection;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Fixes from the second look through the program: saving, cleanup, crashes and culture.</summary>
    public class SecondSweepFixTests : UiTestBase
    {
        private SqLiteInterface Saved => new(DbPath);

        [AvaloniaFact]
        public void A_crash_writes_a_crash_log()
        {
            string data = Directory.CreateTempSubdirectory("ck-crash-").FullName;
            ProgramFolders.DataOverride = data;
            try
            {
                string path = App.CaptureException(new InvalidOperationException("Something broke."));

                Assert.True(File.Exists(path));
                Assert.StartsWith(ProgramFolders.Logs, path);
                Assert.Contains("Something broke.", File.ReadAllText(path));
            }
            finally
            {
                ProgramFolders.DataOverride = null;
            }
        }

        [AvaloniaFact]
        public async Task An_error_after_a_click_is_logged_and_shown_without_closing_the_program()
        {
            string data = Directory.CreateTempSubdirectory("ck-crash-").FullName;
            ProgramFolders.DataOverride = data;
            try
            {
                AllowDialogs();
                App.KeepRunningAfterUiErrors();

                Avalonia.Threading.Dispatcher.UIThread.Post(() => throw new InvalidOperationException("The button broke."));
                DialogBox dialog = await WaitForDialog("The button broke.");

                Assert.Contains("still running", DialogText(dialog));
                Assert.Contains(Directory.GetFiles(ProgramFolders.Logs, "*_crash_*.txt"), f => File.ReadAllText(f).Contains("The button broke."));
            }
            finally
            {
                ProgramFolders.DataOverride = null;
            }
        }

        [AvaloniaFact]
        public async Task A_start_time_that_isnt_a_time_of_day_is_refused_instead_of_crashing()
        {
            var (ev, _) = SeedEvent();
            AllowDialogs();
            TimingPage page = new(MainWindow, Db);
            Host(page);
            await Settle(200);
            Find<MaskedTextBox>(page, "StartTime").Text = "99:99:99.999";

            typeof(TimingPage).GetMethod("StartTime_LostFocus", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, [null, null]);

            Assert.Equal(-1, Saved.GetEvent(ev.Identifier)!.StartSeconds);
            Assert.Contains(OpenDialogs(), d => DialogText(d).Contains("isn't a valid time of day"));
        }

        [AvaloniaFact]
        public void Renaming_a_distance_to_a_name_in_use_keeps_the_saved_name()
        {
            var (ev, _) = SeedEvent();
            AddDistance(ev.Identifier, "10K");
            Distance tenK = Db.GetDistances(ev.Identifier).First(d => d.Name == "10K");

            tenK.Name = "5K";
            Db.UpdateDistance(tenK);

            Assert.Equal("10K", tenK.Name);
            Assert.Equal(["10K", "5K"], Db.GetDistances(ev.Identifier).Select(d => d.Name).Order());
            Assert.Equal(["10K", "5K"], Saved.GetDistances(ev.Identifier).Select(d => d.Name).Order());
        }

        [AvaloniaFact]
        public void The_distances_page_says_when_a_rename_isnt_saved()
        {
            var (ev, _) = SeedEvent();
            AddDistance(ev.Identifier, "10K");
            AllowDialogs();
            DistancesPage page = new(MainWindow, Db);
            Host(page);
            DistancePart tenK = Find<ListBox>(page, "DistancesBox").Items.OfType<DistancePart>().First(p => p.GetDistance().Name == "10K");
            Find<TextBox>(tenK, "DistanceName").Text = "5K";

            page.Closing();

            Assert.Equal(["10K", "5K"], Saved.GetDistances(ev.Identifier).Select(d => d.Name).Order());
            Assert.Contains(OpenDialogs(), d => DialogText(d).Contains("Another distance is already named 5K"));
        }

        [AvaloniaFact]
        public void Renaming_a_location_to_a_name_in_use_keeps_the_saved_name()
        {
            var (ev, _) = SeedEvent();
            Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 1"));
            Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 2"));
            TimingLocation mile2 = Db.GetTimingLocations(ev.Identifier).First(l => l.Name == "Mile 2");

            mile2.Name = "Mile 1";
            Db.UpdateTimingLocation(mile2);

            Assert.Equal(["Mile 1", "Mile 2"], Db.GetTimingLocations(ev.Identifier).Select(l => l.Name).Order());
            Assert.Equal(["Mile 1", "Mile 2"], Saved.GetTimingLocations(ev.Identifier).Select(l => l.Name).Order());
        }

        [AvaloniaFact]
        public void Adding_a_location_with_a_name_in_use_returns_the_location_that_has_it()
        {
            var (ev, _) = SeedEvent();
            int first = Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 1"));

            int again = Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 1"));

            Assert.True(first > 0);
            Assert.Equal(first, again);
            Assert.Single(Saved.GetTimingLocations(ev.Identifier));
        }

        [AvaloniaFact]
        public void Renaming_an_event_to_another_events_name_and_date_keeps_the_saved_name()
        {
            SeedEvent();
            AddEvent("Other Race");
            Event current = Db.GetCurrentEvent()!;

            current.Name = "Other Race";
            Db.UpdateEvent(current);

            Assert.Equal("Test Race", Db.GetCurrentEvent()!.Name);
            Assert.Equal("Test Race", Saved.GetEvent(current.Identifier)!.Name);
        }

        [AvaloniaFact]
        public void Moving_a_segment_onto_another_ones_occurrence_keeps_where_it_was()
        {
            var (ev, _) = SeedEvent();
            int loc = Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 1"));
            Db.AddSegment(new Segment(ev.Identifier, Db.GetDistances(ev.Identifier)[0].Identifier, loc, 1, 0, 1, 1, "A", "", ""));
            Db.AddSegment(new Segment(ev.Identifier, Db.GetDistances(ev.Identifier)[0].Identifier, loc, 2, 0, 2, 1, "B", "", ""));
            Segment b = Db.GetSegments(ev.Identifier).First(s => s.Name == "B");

            b.Occurrence = 1;
            Db.UpdateSegments([b]);

            Assert.Equal(2, Db.GetSegments(ev.Identifier).First(s => s.Name == "B").Occurrence);
            Assert.Equal(2, Saved.GetSegments(ev.Identifier).First(s => s.Name == "B").Occurrence);
        }

        [AvaloniaFact]
        public void Removing_one_unknown_runners_result_leaves_the_others()
        {
            var (ev, _) = SeedEvent();
            Db.AddChipReads([new ChipRead(ev.Identifier, -2, "X1", new DateTime(2026, 6, 15, 9, 0, 0)), new ChipRead(ev.Identifier, -2, "X2", new DateTime(2026, 6, 15, 9, 1, 0))]);
            List<ChipRead> reads = Db.GetChipReads(ev.Identifier);
            Db.AddTimingResult(new TimeResult(ev.Identifier, reads[0].ReadId, -1, -2, -1, 1, 3600, 0, "Chip:X1", 3600, 0, DateTime.Now, "", 0, ""));
            Db.AddTimingResult(new TimeResult(ev.Identifier, reads[1].ReadId, -1, -2, -1, 1, 3660, 0, "Chip:X2", 3660, 0, DateTime.Now, "", 0, ""));

            Db.RemoveTimingResult(Db.GetTimingResults(ev.Identifier).First(r => r.UnknownId == "Chip:X1"));

            Assert.Equal(["Chip:X2"], Saved.GetTimingResults(ev.Identifier).Select(r => r.UnknownId));
            Assert.Equal(["Chip:X2"], Db.GetTimingResults(ev.Identifier).Select(r => r.UnknownId));
        }

        [AvaloniaFact]
        public void Marking_one_unknown_runners_result_uploaded_leaves_the_others()
        {
            var (ev, _) = SeedEvent();
            Saved.AddTimingResult(new TimeResult(ev.Identifier, -1, -1, -2, -1, 1, 3600, 0, "Chip:X1", 3600, 0, DateTime.Now, "", 0, ""));
            Saved.AddTimingResult(new TimeResult(ev.Identifier, -1, -1, -2, -1, 1, 3660, 0, "Chip:X2", 3660, 0, DateTime.Now, "", 0, ""));
            TimeResult x1 = Saved.GetTimingResults(ev.Identifier).First(r => r.UnknownId == "Chip:X1");

            x1.Uploaded = TC.TIMERESULT_UPLOADED_TRUE;
            Saved.SetUploadedTimingResults([x1]);

            Assert.False(Saved.GetTimingResults(ev.Identifier).First(r => r.UnknownId == "Chip:X2").IsUploaded());
            Assert.True(Saved.GetTimingResults(ev.Identifier).First(r => r.UnknownId == "Chip:X1").IsUploaded());
        }

        [AvaloniaFact]
        public void Deleting_a_location_deletes_its_segments()
        {
            var (ev, _) = SeedEvent();
            int loc = Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 1"));
            Db.AddSegment(new Segment(ev.Identifier, Db.GetDistances(ev.Identifier)[0].Identifier, loc, 1, 0, 1, 1, "Mile 1", "", ""));
            Db.AddSegment(new Segment(ev.Identifier, Db.GetDistances(ev.Identifier)[0].Identifier, TC.LOCATION_FINISH, 1, 0, 3, 1, "Turn", "", ""));

            Db.RemoveTimingLocation(loc);

            Assert.Equal(["Turn"], Db.GetSegments(ev.Identifier).Select(s => s.Name));
            Assert.Equal(["Turn"], Saved.GetSegments(ev.Identifier).Select(s => s.Name));
        }

        private (Event Event, Distance Distance) BibHeldByARemovedRow()
        {
            Event ev = AddEvent(makeCurrent: true);
            ev = Db.GetCurrentEvent()!;
            Distance d = AddDistance(ev.Identifier);
            Participant active = NewParticipant(ev.Identifier, d, "100", first: "Active");
            Db.AddParticipant(active);
            Participant old = NewParticipant(ev.Identifier, d, "100", first: "Old");
            old.EventSpecific.Removed = Constants.Registration.Removed(Constants.Registration.BIB_CHANGED);
            Db.AddParticipant(old);
            Participant a = Db.GetParticipants(ev.Identifier).First(p => p.FirstName == "Active");
            Participant o = Db.GetParticipants(ev.Identifier).First(p => p.FirstName == "Old");
            typeof(Participant).GetProperty("City")!.SetValue(a, "ActiveTown");
            typeof(Participant).GetProperty("City")!.SetValue(o, "OldTown");
            Db.UpdateParticipants([a, o]);
            return (ev, d);
        }

        [AvaloniaFact]
        public void Exports_use_the_runner_in_the_race_when_a_removed_row_holds_their_bib()
        {
            var (ev, d) = BibHeldByARemovedRow();
            Participant a = Db.GetParticipants(ev.Identifier).First(p => p.FirstName == "Active");
            Db.AddChipReads([new ChipRead(ev.Identifier, -2, "100", new DateTime(2026, 6, 15, 9, 0, 0), TC.CHIPREAD_STATUS_NONE)]);
            Db.AddTimingResult(new TimeResult(ev.Identifier, Db.GetChipReads(ev.Identifier)[0].ReadId, a.EventSpecific.Identifier, -2, -1, 1, 3600, 0, "Bib:100", 3600, 0, DateTime.Now, "100", 0, ""));
            string file = Path.Combine(Path.GetDirectoryName(DbPath)!, "runsignup.csv");
            ExportDistanceResults window = new(MainWindow, Db, OutputType.RunSignup);

            window.SaveRunSignupInternal(d.Name, file);

            string line = File.ReadAllLines(file)[1];
            Assert.Contains("ActiveTown", line);
            Assert.DoesNotContain("OldTown", line);
        }

        [AvaloniaFact]
        public void Reads_keep_the_name_of_the_runner_in_the_race_when_a_removed_row_holds_their_bib()
        {
            Event ev = AddEvent(makeCurrent: true);
            ev = Db.GetCurrentEvent()!;
            Distance d = AddDistance(ev.Identifier);
            Db.AddChipReads([new ChipRead(ev.Identifier, -2, "100", new DateTime(2026, 6, 15, 9, 0, 0), TC.CHIPREAD_STATUS_NONE)]);
            Db.AddParticipant(NewParticipant(ev.Identifier, d, "100", first: "Active", last: "Runner"));

            Participant old = NewParticipant(ev.Identifier, d, "100", first: "Old", last: "Runner");
            old.EventSpecific.Removed = Constants.Registration.Removed(Constants.Registration.BIB_CHANGED);
            Db.AddParticipant(old);

            Assert.Equal("Active Runner", Db.GetChipReads(ev.Identifier)[0].Name);
        }

        [AvaloniaFact]
        public void The_last_age_group_is_saved()
        {
            var (ev, _) = SeedEvent();

            Db.AddAgeGroup(new AgeGroup(ev.Identifier, -1, 40, 59) { LastGroup = true });

            Assert.Equal("Over 40", Saved.GetAgeGroups(ev.Identifier)[0].PrettyName());
        }

        [AvaloniaFact]
        public void A_group_added_after_the_last_one_takes_over_as_the_last()
        {
            var (ev, _) = SeedEvent();
            Db.AddAgeGroup(new AgeGroup(ev.Identifier, -1, 0, 39));
            Db.AddAgeGroup(new AgeGroup(ev.Identifier, -1, 40, 59) { LastGroup = true });
            AgeGroupsPage page = new(MainWindow, Db);
            Host(page);
            AgeGroupPart part = Find<ListBox>(page, "AgeGroupsBox").Items.OfType<AgeGroupPart>().Last();
            Find<TextBox>(part, "EndAge").Text = "49";
            Click(Find<Button>(page, "Add"));
            AgeGroupPart added = Find<ListBox>(page, "AgeGroupsBox").Items.OfType<AgeGroupPart>().Last();
            Find<TextBox>(added, "StartAge").Text = "50";
            Find<TextBox>(added, "EndAge").Text = "59";

            page.Closing();

            List<AgeGroup> groups = [.. Saved.GetAgeGroups(ev.Identifier).OrderBy(g => g.StartAge)];
            Assert.Equal(["Under 40", "40-49", "Over 50"], groups.Select(g => g.PrettyName()));
        }

        [AvaloniaFact]
        public void The_printable_text_size_uses_a_period_on_any_computer()
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                MethodInfo method = typeof(HtmlPrintableTemplate).GetMethod("ScaledTextOne", BindingFlags.NonPublic | BindingFlags.Static)!;

                Assert.Equal("2.0", method.Invoke(null, null));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        [AvaloniaFact]
        public void A_race_started_at_midnight_has_started()
        {
            try
            {
                RaceClock.Set(new Event { Date = "2026/06/15", StartSeconds = 0 });

                Assert.NotNull(typeof(RaceClock).GetField("start", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
            }
            finally
            {
                RaceClock.Set(null);
            }
        }

        [AvaloniaFact]
        public void Choosing_the_start_location_for_a_segment_offers_occurrence_zero()
        {
            var (ev, _) = SeedEvent();
            int loc = Db.AddTimingLocation(new TimingLocation(ev.Identifier, "Mile 1"));
            Db.AddSegment(new Segment(ev.Identifier, Db.GetDistances(ev.Identifier)[0].Identifier, loc, 1, 0, 1, 1, "Mile 1", "", ""));
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            SegmentPart part = Find<ItemsControl>(page, "SegmentsBox").Items.OfType<SegmentPart>().First();
            ComboBox location = Find<ComboBox>(part, "Location");

            location.SelectedItem = location.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag! == TC.LOCATION_FINISH.ToString());
            Pump();

            Assert.Equal("0", ((ComboBoxItem)Find<ComboBox>(part, "Occurrence").Items[0]!).Content);
        }

        [AvaloniaFact]
        public void A_wave_less_than_a_second_before_the_start_shows_as_before()
        {
            WavePart wave = new(1, 0, -500);
            Host(wave);

            Assert.False(Find<Control>(wave, "PlusIcon").IsVisible);
            Assert.True(Find<Control>(wave, "MinusIcon").IsVisible);
            Assert.Equal((1, 0L, -500), wave.GetValues());
        }

        [AvaloniaFact]
        public void A_clock_time_entered_before_the_race_starts_is_counted_from_midnight()
        {
            var (ev, _) = SeedEvent();
            ManualEntryWindow window = Show(ManualEntryWindow.NewWindow(MainWindow, Db, [new TimingLocation(TC.LOCATION_FINISH, ev.Identifier, "Finish", 1, 0)]));
            Find<TextBox>(window, "BibBox").Text = "100";
            Find<MaskedTextBox>(window, "TimeBox").Text = "09:00:00.000";
            Find<RadioButton>(window, "ClockTimeButton").IsChecked = true;

            Click(Find<Button>(window, "Add"));

            Assert.Equal("09:00:00", Db.GetChipReads(ev.Identifier)[0].Time.ToString("HH:mm:ss"));
        }
    }
}
