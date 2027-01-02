using Chronokeep.Helpers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Export;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Timing;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// The results output screens: Distance Stats, Awards and Print sub-pages, and the per-distance
    /// exports (RunSignup, UltraSignup, Abbott WMM, Boston) written to real files.
    /// </summary>
    public class ResultsOutputTests : UiTestBase
    {
        private TimingPage OpenTiming()
        {
            TimingPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private static T ShowSubPage<T>(TimingPage timing, T page) where T : Control
        {
            Find<ContentControl>(timing, "TimingFrame").Content = page;
            Pump();
            return page;
        }

        private Participant Runner(Event e, Distance d, string bib, string first, int status)
        {
            Participant p = AddParticipant(e.Identifier, d, bib, first: first);
            p.EventSpecific.Status = status;
            Db.UpdateParticipant(p);
            return p;
        }

        [AvaloniaFact]
        public void Distance_stats_sort_runners_by_status_and_hide_empty_groups()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Runner(e, fiveK, "1", "Active", Constants.Timing.EVENTSPECIFIC_STARTED);
            Runner(e, fiveK, "2", "Done", Constants.Timing.EVENTSPECIFIC_FINISHED);
            Runner(e, fiveK, "3", "Quit", Constants.Timing.EVENTSPECIFIC_DNF);
            TimingPage timing = OpenTiming();

            DistanceStatsPage page = ShowSubPage(timing, new DistanceStatsPage(timing, MainWindow, Db, fiveK.Identifier, "5K"));

            Assert.Equal("5K", Find<TextBlock>(page, "DistanceName").Text);
            Assert.Equal("Active", Assert.Single(Find<ColumnList>(page, "ActiveListView").ItemsSource!.Cast<StatsParticipant>()).GetParticipant().FirstName);
            Assert.Equal("Done", Assert.Single(Find<ColumnList>(page, "FinishedListView").ItemsSource!.Cast<Participant>()).FirstName);
            Assert.Equal("Quit", Assert.Single(Find<ColumnList>(page, "DnfListView").ItemsSource!.Cast<Participant>()).FirstName);
            Assert.False(Find<Expander>(page, "DnsPanel").IsVisible);
            Assert.False(Find<Expander>(page, "UnknownPanel").IsVisible);
        }

        [AvaloniaFact]
        public void Distance_stats_update_while_open_and_keep_who_is_selected()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Participant first = Runner(e, fiveK, "1", "First", Constants.Timing.EVENTSPECIFIC_STARTED);
            Runner(e, fiveK, "2", "Second", Constants.Timing.EVENTSPECIFIC_STARTED);
            TimingPage timing = OpenTiming();
            DistanceStatsPage page = ShowSubPage(timing, new DistanceStatsPage(timing, MainWindow, Db, fiveK.Identifier, "5K"));
            ColumnList active = Find<ColumnList>(page, "ActiveListView");
            active.SelectedItem = active.ItemsSource!.Cast<StatsParticipant>().Single(p => p.Bib == "2");

            first.Status = Constants.Timing.EVENTSPECIFIC_FINISHED;
            Db.UpdateParticipant(first);
            page.CancelableUpdateView(CancellationToken.None);

            Assert.Equal("First", Assert.Single(Find<ColumnList>(page, "FinishedListView").ItemsSource!.Cast<Participant>()).FirstName);
            Assert.Equal("2", Assert.Single(active.ItemsSource!.Cast<StatsParticipant>()).Bib);
            Assert.Equal("2", Assert.IsType<StatsParticipant>(active.SelectedItem).Bib);
        }

        // A result's time of day comes from its read.
        private TimeResult ReadAt(Event e, Participant who, int segmentId, int occurrence, int seconds, int loop = 0)
        {
            HashSet<int> before = [.. Db.GetChipReads(e.Identifier).Select(r => r.ReadId)];
            Db.AddChipReads([NewRead(e.Identifier, who.Bib, seconds)]);
            ChipRead read = Db.GetChipReads(e.Identifier).Single(r => !before.Contains(r.ReadId));
            return new(e.Identifier, read.ReadId, who.EventSpecific.Identifier, Constants.Timing.LOCATION_FINISH, segmentId,
                occurrence, seconds, 0, TimeResult.BibToIdentifier(who.Bib), seconds, 0, read.Time, who.Bib,
                Constants.Timing.TIMERESULT_STATUS_NONE, "") { Loop = loop };
        }

        private string[] ActiveOrder(Distance distance)
        {
            TimingPage timing = OpenTiming();
            DistanceStatsPage page = ShowSubPage(timing, new DistanceStatsPage(timing, MainWindow, Db, distance.Identifier, distance.Name));
            return [.. Find<ColumnList>(page, "ActiveListView").ItemsSource!.Cast<StatsParticipant>().Select(p => p.FirstName)];
        }

        [AvaloniaFact]
        public void Distance_stats_list_active_runners_in_the_order_they_should_come_in()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance race = AddDistance(e.Identifier, "50K");
            foreach ((string name, double mile, int occurrence) in new[] { ("Mile 14", 14.0, 1), ("Mile 15", 15.0, 2), ("Mile 16", 16.0, 3) })
            {
                Db.AddSegment(new Segment(e.Identifier, race.Identifier, Constants.Timing.LOCATION_FINISH, occurrence, 0, mile, Constants.Distances.MILES, name, "", ""));
            }
            Dictionary<string, int> ids = Db.GetSegments(e.Identifier).ToDictionary(s => s.Name, s => s.Identifier);
            Participant[] people = [.. new[] { "Unseen", "Started", "At14", "Late15", "Early15", "At16" }
                .Select((name, i) => Runner(e, race, $"{i + 1}", name, Constants.Timing.EVENTSPECIFIC_STARTED))];
            Db.AddTimingResults([
                ReadAt(e, people[1], Constants.Timing.SEGMENT_START, 0, 1),
                ReadAt(e, people[2], ids["Mile 14"], 1, 7000),
                ReadAt(e, people[3], ids["Mile 14"], 1, 7100),
                ReadAt(e, people[3], ids["Mile 15"], 2, 9000),
                ReadAt(e, people[4], ids["Mile 15"], 2, 8000),
                ReadAt(e, people[5], ids["Mile 16"], 3, 9500),
            ]);

            Assert.Equal(["At16", "Early15", "Late15", "At14", "Started", "Unseen"], ActiveOrder(race));
        }

        [AvaloniaFact]
        public void Distance_stats_list_active_runners_of_a_time_based_race_by_laps()
        {
            Event e = AddEvent(makeCurrent: true);
            e.EventType = Constants.Timing.EVENT_TYPE_TIME;
            Db.UpdateEvent(e);
            // Without a length, only the laps say who's ahead.
            Distance race = AddDistance(e.Identifier, "6 Hour");
            race.DistanceValue = 0;
            Db.UpdateDistance(race);
            Participant[] people = [.. new[] { "One", "LateTwo", "EarlyTwo" }
                .Select((name, i) => Runner(e, race, $"{i + 1}", name, Constants.Timing.EVENTSPECIFIC_STARTED))];
            Db.AddTimingResults([
                ReadAt(e, people[0], Constants.Timing.SEGMENT_FINISH, 1, 900, 1),
                ReadAt(e, people[1], Constants.Timing.SEGMENT_FINISH, 1, 1000, 1),
                ReadAt(e, people[1], Constants.Timing.SEGMENT_FINISH, 2, 2100, 2),
                ReadAt(e, people[2], Constants.Timing.SEGMENT_FINISH, 1, 1000, 1),
                ReadAt(e, people[2], Constants.Timing.SEGMENT_FINISH, 2, 2000, 2),
            ]);

            Assert.Equal(["EarlyTwo", "LateTwo", "One"], ActiveOrder(race));
        }

        [AvaloniaFact]
        public void A_distance_with_a_slash_in_its_name_can_be_exported()
        {
            string folder = Directory.CreateTempSubdirectory("chronokeep-test-").FullName;
            try
            {
                Event e = AddEvent(makeCurrent: true);
                AddDistance(e.Identifier, "5K/10K");
                AddDistance(e.Identifier, "Half");

                string file = ExportDistanceResults.DistanceFilePath(folder, "Race", "5K/10K", ".csv");
                OpenExport(OutputType.RunSignup).SaveRunSignupInternal("5K/10K", file);

                Assert.Equal(Path.Combine(folder, "Race 5K_10K.csv"), Assert.Single(Directory.GetFiles(folder)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [AvaloniaTheory]
        [InlineData("Half Marathon.csv", "Half Marathon.csv")]
        [InlineData("a/b\\c:d*e?f\"g<h>i|j.csv", "a_b_c_d_e_f_g_h_i_j.csv")]
        public void File_names_only_have_characters_every_computer_allows(string name, string expected)
        {
            Assert.Equal(expected, Utils.SafeFileName(name));
        }

        [AvaloniaFact]
        public void Condensed_distance_stats_include_linked_distances()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance half = AddDistance(e.Identifier, "Half");
            Distance early = AddDistance(e.Identifier, "Half Early");
            early.LinkedDistance = half.Identifier;
            Db.UpdateDistance(early);
            Runner(e, half, "1", "Main", Constants.Timing.EVENTSPECIFIC_FINISHED);
            Runner(e, early, "2", "Early", Constants.Timing.EVENTSPECIFIC_FINISHED);
            TimingPage timing = OpenTiming();

            DistanceStatsPage page = ShowSubPage(timing, new DistanceStatsPage(timing, MainWindow, Db, half.Identifier, "Half", condensed: true));

            Assert.Equal(["Early", "Main"], Find<ColumnList>(page, "FinishedListView").ItemsSource!.Cast<Participant>().Select(p => p.FirstName).Order());
        }

        [AvaloniaFact]
        public void Distance_stats_leave_out_participants_removed_in_runsignup()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Runner(e, fiveK, "1", "Kept", Constants.Timing.EVENTSPECIFIC_FINISHED);
            Participant removed = Runner(e, fiveK, "2", "Gone", Constants.Timing.EVENTSPECIFIC_FINISHED);
            removed.EventSpecific.Removed = "removed_removed";
            Db.UpdateParticipant(removed);
            TimingPage timing = OpenTiming();

            DistanceStatsPage page = ShowSubPage(timing, new DistanceStatsPage(timing, MainWindow, Db, fiveK.Identifier, "5K"));

            Assert.Equal("Kept", Assert.Single(Find<ColumnList>(page, "FinishedListView").ItemsSource!.Cast<Participant>()).FirstName);
        }

        [AvaloniaFact]
        public void Distance_stats_done_returns_to_the_results_view()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier);
            TimingPage timing = OpenTiming();
            DistanceStatsPage page = ShowSubPage(timing, new DistanceStatsPage(timing, MainWindow, Db, d.Identifier, d.Name));

            Click(Find<Button>(page, "DoneButton"));

            Assert.IsType<TimingResultsPage>(Find<ContentControl>(timing, "TimingFrame").Content);
        }

        private AwardPage OpenAwards(Event e, out TimingPage timing)
        {
            timing = OpenTiming();
            return ShowSubPage(timing, new AwardPage(timing, Db));
        }

        private List<AgeGroup> CustomGroups(Event e) => Db.GetAgeGroups(e.Identifier, Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID);

        private static void AddCustomGroup(AwardPage page, string start, string end, string name)
        {
            Find<TextBox>(page, "StartCustom").Text = start;
            Find<TextBox>(page, "EndCustom").Text = end;
            Find<TextBox>(page, "CustomNameBox").Text = name;
            Click(Find<Button>(page, "AddCustom"));
        }

        [AvaloniaFact]
        public void Awards_lists_only_main_distances()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance half = AddDistance(e.Identifier, "Half");
            AddDistance(e.Identifier, "10K");
            Distance early = AddDistance(e.Identifier, "Half Early");
            early.LinkedDistance = half.Identifier;
            Db.UpdateDistance(early);

            AwardPage page = OpenAwards(e, out _);

            Assert.Equal(["All", "10K", "Half"], Find<ListBox>(page, "DistancesBox").Items.OfType<ListBoxItem>().Select(i => (string)i.Content!));
        }

        [AvaloniaFact]
        public void Awards_custom_groups_are_added_and_deleted()
        {
            Event e = AddEvent(makeCurrent: true);
            AwardPage page = OpenAwards(e, out _);

            AddCustomGroup(page, "40", "99", "Masters");
            AgeGroup masters = Assert.Single(CustomGroups(e));
            Assert.Equal((40, 99, "Masters"), (masters.StartAge, masters.EndAge, masters.CustomName));
            Assert.Single(Find<ColumnList>(page, "CustomGroupsListView").ItemsSource!.Cast<AgeGroup>());

            ColumnList list = Find<ColumnList>(page, "CustomGroupsListView");
            list.SelectedItems.Add(list.ItemsSource!.Cast<AgeGroup>().Single());
            Click(Find<Button>(page, "DeleteCustom"));
            Assert.Empty(CustomGroups(e));
        }

        [AvaloniaFact]
        public async Task Awards_custom_groups_need_a_name()
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            AwardPage page = OpenAwards(e, out _);

            AddCustomGroup(page, "40", "99", "   ");

            await WaitForDialog("Give the custom age group a name.");
            Assert.Empty(CustomGroups(e));
        }

        [AvaloniaFact]
        public async Task Awards_custom_group_names_are_unique()
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            AwardPage page = OpenAwards(e, out _);
            AddCustomGroup(page, "40", "99", " Masters ");

            AddCustomGroup(page, "50", "59", "masters");

            await WaitForDialog("There's already a custom age group named Masters.");
            AgeGroup masters = Assert.Single(CustomGroups(e));
            Assert.Equal("Masters", masters.CustomName);
        }

        [AvaloniaFact]
        public async Task Awards_custom_groups_cant_have_a_regular_age_groups_name()
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            Db.AddAgeGroup(new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 40, 49));
            AwardPage page = OpenAwards(e, out _);

            AddCustomGroup(page, "40", "49", "40-49");

            await WaitForDialog("40-49 is already the name of an age group.");
            Assert.Empty(CustomGroups(e));
        }

        [AvaloniaTheory]
        [InlineData("50", "200")]
        [InlineData("30", "20")]
        [InlineData("-1", "10")]
        public void Awards_custom_groups_outside_zero_to_one_hundred_or_backwards_are_refused(string start, string end)
        {
            Event e = AddEvent(makeCurrent: true);
            AwardPage page = OpenAwards(e, out _);

            AddCustomGroup(page, start, end, "Bad");

            Assert.Empty(CustomGroups(e));
        }

        [AvaloniaFact]
        public void Results_and_awards_pdfs_are_named_without_slashes()
        {
            Event e = AddEvent("5K/10K", makeCurrent: true);
            AddDistance(e.Identifier);
            AwardPage awards = OpenAwards(e, out TimingPage timing);
            Assert.EndsWith("-5K_10K-Awards.pdf", awards.FileName());

            PrintPage print = ShowSubPage(timing, new PrintPage(timing, Db));
            Find<ListBox>(print, "PlacementType").SelectedIndex = 0;
            Assert.EndsWith("-5K_10K-Overall-Results.pdf", print.BuildDocument()!.Value.FileName);
        }

        [AvaloniaFact]
        public void Awards_and_print_done_return_to_the_results_view()
        {
            Event e = AddEvent(makeCurrent: true);
            AddDistance(e.Identifier);
            AwardPage awards = OpenAwards(e, out TimingPage timing);
            Click(Find<Button>(awards, "DoneButton"));
            Assert.IsType<TimingResultsPage>(Find<ContentControl>(timing, "TimingFrame").Content);

            PrintPage print = ShowSubPage(timing, new PrintPage(timing, Db));
            Assert.Equal(["All", "5K"], Find<ListBox>(print, "DistancesBox").Items.OfType<ListBoxItem>().Select(i => (string)i.Content!));
            Click(Find<Button>(print, "Done"));
            Assert.IsType<TimingResultsPage>(Find<ContentControl>(timing, "TimingFrame").Content);
        }

        private static async Task<PrintWindow> WaitForPrintWindow(Control page)
        {
            Window host = (Window)TopLevel.GetTopLevel(page)!;
            await WaitUntil(() => host.OwnedWindows.OfType<PrintWindow>().Any(), because: "the PDF to be made");
            PrintWindow window = host.OwnedWindows.OfType<PrintWindow>().Single();
            await window.Ready;
            return window;
        }

        [AvaloniaTheory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public async Task Print_opens_the_print_window_with_the_results(int type)
        {
            Event e = SeedResults();
            TimingPage timing = OpenTiming();
            PrintPage print = ShowSubPage(timing, new PrintPage(timing, Db));
            Find<ListBox>(print, "PlacementType").SelectedIndex = type;

            Click(Find<Button>(print, "Print"));

            PrintWindow window = await WaitForPrintWindow(print);
            Assert.Equal("Page 1 of 1", Find<TextBlock>(window, "PageLabel").Text);
            Assert.NotNull(Find<Image>(window, "PreviewImage").Source);
        }

        [AvaloniaFact]
        public async Task Print_on_the_awards_page_opens_the_print_window()
        {
            Event e = SeedResults();
            AwardPage awards = OpenAwards(e, out _);

            Click(Find<Button>(awards, "PrintButton"));

            PrintWindow window = await WaitForPrintWindow(awards);
            Assert.Equal("Page 1 of 1", Find<TextBlock>(window, "PageLabel").Text);
        }

        [AvaloniaFact]
        public async Task Save_writes_the_results_pdf_and_says_where()
        {
            AllowDialogs();
            SeedResults();
            TimingPage timing = OpenTiming();
            PrintPage print = ShowSubPage(timing, new PrintPage(timing, Db));
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "results.pdf");

            await print.SaveTo(path);

            await WaitForDialog($"Saved to {path}");
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4));
        }

        [AvaloniaFact]
        public async Task Save_writes_the_awards_pdf_and_says_where()
        {
            AllowDialogs();
            Event e = SeedResults();
            AwardPage awards = OpenAwards(e, out _);
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "awards.pdf");

            await awards.SaveTo(path);

            await WaitForDialog($"Saved to {path}");
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4));
        }

        [AvaloniaFact]
        public void Print_and_awards_pages_have_print_save_and_done()
        {
            Event e = AddEvent(makeCurrent: true);
            AddDistance(e.Identifier);
            AwardPage awards = OpenAwards(e, out TimingPage timing);
            Assert.Equal(["Print", "Save", "Done"], new[] { "PrintButton", "SaveButton", "DoneButton" }.Select(n => ContentText(Find<Button>(awards, n))));
            PrintPage print = ShowSubPage(timing, new PrintPage(timing, Db));
            Assert.Equal(["Print", "Save", "Done"], new[] { "Print", "Save", "Done" }.Select(n => ContentText(Find<Button>(print, n))));
        }

        /// <summary>A Male/Female event with a finisher and a DNF in the 5K and a finisher in the 10K.</summary>
        private Event SeedResults()
        {
            Event e = AddEvent(makeCurrent: true);
            e.UseMaleFemale = true;
            Db.UpdateEvent(e);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            Distance tenK = AddDistance(e.Identifier, "10K");
            Participant fran = AddParticipant(e.Identifier, fiveK, "1", first: "Fran", last: "Fast", birthday: "1990/01/02", gender: "Female");
            Participant max = AddParticipant(e.Identifier, fiveK, "2", first: "Max", last: "Slow", birthday: "1985/07/08", gender: "Male");
            Participant ten = AddParticipant(e.Identifier, tenK, "3", first: "Tess", last: "Ten", gender: "Female");
            Participant nico = AddParticipant(e.Identifier, fiveK, "4", first: "Nico", last: "Neutral", birthday: "1995/11/12", gender: "Non-Binary");
            TimeResult Finish(Participant p, long seconds, int place, int status = Constants.Timing.TIMERESULT_STATUS_NONE) =>
                new(e.Identifier, Constants.Timing.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier,
                    Constants.Timing.LOCATION_FINISH, Constants.Timing.SEGMENT_FINISH, 1, seconds, 0, "", seconds, 0,
                    DateTime.Now, p.Bib, status, "") { Place = place };
            Db.AddTimingResults([
                Finish(fran, 1500, 1),
                Finish(max, 0, 0, Constants.Timing.TIMERESULT_STATUS_DNF),
                Finish(ten, 3000, 1),
                Finish(nico, 1600, 2),
            ]);
            return Db.GetCurrentEvent()!;
        }

        /// <summary>Every runner row's gender is M, F or X: never W, and nothing left blank for these runners.</summary>
        private static void AssertGendersAreMfx(List<string[]> csv, int headerRow, string genderColumn)
        {
            int ix = Array.IndexOf(csv[headerRow], genderColumn);
            List<string> genders = [.. csv.Skip(headerRow + 1).Where(r => r.Length > ix).Select(r => r[ix])];
            Assert.NotEmpty(genders);
            Assert.All(genders, g => Assert.Contains(g, new[] { "M", "F", "X" }));
        }

        private ExportDistanceResults OpenExport(OutputType type) => Show(new ExportDistanceResults(MainWindow, Db, type));

        private string OutputPath(string name) => Path.Combine(Path.GetDirectoryName(DbPath)!, name);

        private static List<string[]> ReadCsv(string path) => [.. File.ReadAllLines(path).Select(CsvImporter.ParseLine)];

        private static Dictionary<string, string> Row(List<string[]> csv, int headerRow, Func<Dictionary<string, string>, bool> which)
        {
            string[] headers = csv[headerRow];
            return csv.Skip(headerRow + 1)
                .Select(r => headers.Select((h, i) => (h, v: i < r.Length ? r[i] : "")).ToDictionary(x => x.h, x => x.v))
                .Single(which);
        }

        [AvaloniaFact]
        public void Gender_codes_are_m_f_or_x_for_both_label_styles()
        {
            Assert.Equal("M", ExportDistanceResults.GenderCode("Male"));
            Assert.Equal("M", ExportDistanceResults.GenderCode("Man"));
            Assert.Equal("F", ExportDistanceResults.GenderCode("Female"));
            Assert.Equal("F", ExportDistanceResults.GenderCode("woman"));
            Assert.Equal("X", ExportDistanceResults.GenderCode("Non-Binary"));
            Assert.Equal("", ExportDistanceResults.GenderCode("Not Specified"));
        }

        [AvaloniaFact]
        public void RunSignup_export_lists_the_distances_finishers_with_genders()
        {
            Event e = SeedResults();
            string path = OutputPath("runsignup.csv");

            OpenExport(OutputType.RunSignup).SaveRunSignupInternal("5K", path);

            List<string[]> csv = ReadCsv(path);
            Assert.Equal(["place", "clock time", "chip time", "first", "last", "gender", "age", "bib", "city", "state"], csv[0]);
            Assert.Equal(3, csv.Count - 1);
            Dictionary<string, string> fran = Row(csv, 0, r => r["bib"] == "1");
            Assert.Equal(("1", "Fran", "F", "Springfield", "OR"), (fran["place"], fran["first"], fran["gender"], fran["city"], fran["state"]));
            Assert.Equal("M", Row(csv, 0, r => r["bib"] == "2")["gender"]);
            Assert.Equal("X", Row(csv, 0, r => r["bib"] == "4")["gender"]);
            AssertGendersAreMfx(csv, 0, "gender");
            Assert.DoesNotContain(csv, r => r.Contains("Tess"));
        }

        [AvaloniaFact]
        public void UltraSignup_export_marks_dnfs_and_writes_month_day_year_birthdates()
        {
            SeedResults();
            string path = OutputPath("ultrasignup.csv");

            OpenExport(OutputType.UltraSignup).SaveUltraSignupInternal("5K", path);

            List<string[]> csv = ReadCsv(path);
            Dictionary<string, string> fran = Row(csv, 0, r => r["bib"] == "1");
            Assert.Equal(("01/02/1990", "F", "1"), (fran["dob"], fran["gender"], fran["status"]));
            Dictionary<string, string> max = Row(csv, 0, r => r["bib"] == "2");
            Assert.Equal(("07/08/1985", "M", "2"), (max["dob"], max["gender"], max["status"]));
            Assert.Equal("X", Row(csv, 0, r => r["bib"] == "4")["gender"]);
            AssertGendersAreMfx(csv, 0, "gender");
        }

        /// <summary>A lap event with a runner who dropped after two laps, one with none, one DNS, and one without a gender or age.</summary>
        private void SeedLaps(int type, double lap = 4)
        {
            Event e = AddEvent(makeCurrent: true);
            e.EventType = type;
            Db.UpdateEvent(e);
            Distance d = AddDistance(e.Identifier, "Laps");
            d.DistanceValue = lap;
            d.DistanceUnit = Constants.Distances.MILES;
            Db.UpdateDistance(d);
            bool backyard = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == type;
            Participant Add(string bib, string first) => AddParticipant(e.Identifier, d, bib, first: first, gender: "Woman");
            TimeResult Result(Participant p, int segment, int occurrence, long clock, long chip, int place, int status = Constants.Timing.TIMERESULT_STATUS_NONE) =>
                new(e.Identifier, Constants.Timing.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier, Constants.Timing.LOCATION_FINISH,
                    segment, occurrence, clock, 0, "", chip, 0, DateTime.Now, p.Bib, status, "") { Place = place };
            Participant ran = Add("1", "Ran"), none = Add("2", "None"), dns = Add("3", "Dns");
            Participant blank = AddParticipant(e.Identifier, d, "4", first: "Blank", birthday: "", gender: "");
            int Finish(int laps) => backyard ? (laps * 2) - 1 : laps;
            const int finish = Constants.Timing.SEGMENT_FINISH;
            List<TimeResult> results = [
                Result(ran, finish, Finish(1), 2400, 2400, 1),
                Result(ran, finish, Finish(2), 93600, 4800, 1),
                Result(none, Constants.Timing.SEGMENT_START, 0, 5, 0, 0),
                Result(dns, finish, 0, 0, 0, 5, Constants.Timing.TIMERESULT_STATUS_DNS),
                Result(blank, finish, Finish(1), 2500, 2500, 2),
            ];
            if (backyard) results.Add(Result(ran, finish, Finish(3), 0, 0, 1, Constants.Timing.TIMERESULT_STATUS_DNF));
            Db.AddTimingResults(results);
        }

        [AvaloniaTheory]
        [InlineData(Constants.Timing.EVENT_TYPE_TIME)]
        [InlineData(Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA)]
        public void UltraSignup_export_of_a_lap_event_follows_its_format(int type)
        {
            SeedLaps(type);
            string path = OutputPath("ultrasignup-laps.csv");

            ExportDistanceResults export = OpenExport(OutputType.UltraSignup);
            export.SaveUltraSignupInternal("Laps", path);

            List<string[]> csv = ReadCsv(path);
            Assert.Equal(["place", "distance", "distance_time", "first", "last", "gender", "age", "dob", "bib", "city", "state", "status"], csv[0]);
            (string, string, string, string) Values(string bib)
            {
                Dictionary<string, string> row = Row(csv, 0, r => r["bib"] == bib);
                return (row["place"], row["distance"], row["distance_time"], row["status"]);
            }
            Assert.Equal(("1", "8", "26:00:00", "1"), Values("1"));
            Assert.Equal(("0", "0", "0", "2"), Values("2"));
            Assert.Equal(("0", "0", "0", "3"), Values("3"));
            Assert.DoesNotContain(csv, r => r.Contains("DNF") || r.Contains("DNS"));
            string warning = export.UltraSignupWarning(["Laps"]);
            Assert.EndsWith("Check these bibs: 4", warning);
            Assert.DoesNotContain("length of a lap", warning);
        }

        [AvaloniaFact]
        public void UltraSignup_warns_when_the_length_of_a_lap_is_missing()
        {
            SeedLaps(Constants.Timing.EVENT_TYPE_TIME, 0);

            Assert.Contains("length of a lap", OpenExport(OutputType.UltraSignup).UltraSignupWarning(["Laps"]));
        }

        [AvaloniaFact]
        public void UltraSignup_export_of_a_distance_event_has_no_dnf_or_dns_text()
        {
            Event e = SeedResults();
            Distance fiveK = Db.GetDistances(e.Identifier).Single(x => x.Name == "5K");
            Participant dns = AddParticipant(e.Identifier, fiveK, "5", first: "Dee", last: "Ness", gender: "Female");
            // Results scored before DNS stopped taking a place can still have one, which can't be in the file.
            Db.AddTimingResults([new TimeResult(e.Identifier, Constants.Timing.TIMERESULT_DUMMYREAD, dns.EventSpecific.Identifier,
                Constants.Timing.LOCATION_FINISH, Constants.Timing.SEGMENT_FINISH, 1, 0, 0, "", 0, 0, DateTime.Now, "5",
                Constants.Timing.TIMERESULT_STATUS_DNS, "") { Place = 3 }]);
            string path = OutputPath("ultrasignup-distance.csv");

            OpenExport(OutputType.UltraSignup).SaveUltraSignupInternal("5K", path);

            List<string[]> csv = ReadCsv(path);
            (string, string, string) Values(string bib)
            {
                Dictionary<string, string> row = Row(csv, 0, r => r["bib"] == bib);
                return (row["place"], row["time"], row["status"]);
            }
            Assert.Equal(("1", "0:25:00.000", "1"), Values("1"));
            Assert.Equal(("0", "0", "2"), Values("2"));
            Assert.Equal(("0", "0", "3"), Values("5"));
            Assert.DoesNotContain(csv, r => r.Contains("DNF") || r.Contains("DNS"));
        }

        [AvaloniaFact]
        public void UltraSignup_warns_about_a_missing_gender_or_age_in_distance_events()
        {
            Event e = SeedResults();
            Distance fiveK = Db.GetDistances(e.Identifier).Single(x => x.Name == "5K");
            Participant blank = AddParticipant(e.Identifier, fiveK, "6", first: "Blank", birthday: "", gender: "Female");
            AddParticipant(e.Identifier, fiveK, "8", first: "NoResult", birthday: "", gender: "Female");
            Db.AddTimingResults([new TimeResult(e.Identifier, Constants.Timing.TIMERESULT_DUMMYREAD, blank.EventSpecific.Identifier,
                Constants.Timing.LOCATION_FINISH, Constants.Timing.SEGMENT_FINISH, 1, 1700, 0, "", 1700, 0, DateTime.Now, "6",
                Constants.Timing.TIMERESULT_STATUS_NONE, "") { Place = 4 }]);

            Assert.EndsWith("Check these bibs: 6", OpenExport(OutputType.UltraSignup).UltraSignupWarning(["5K"]));
        }

        [AvaloniaFact]
        public void UltraSignup_does_not_warn_when_nothing_is_missing()
        {
            SeedResults();

            Assert.Equal("", OpenExport(OutputType.UltraSignup).UltraSignupWarning(["5K"]));
        }

        [AvaloniaTheory]
        [InlineData(Constants.Timing.EVENT_TYPE_TIME, "195:00")]
        [InlineData(Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA, "10:00")]
        public void RunSignup_export_of_a_lap_event_has_laps_distance_and_pace(int type, string pace)
        {
            SeedLaps(type);
            string path = OutputPath("runsignup-laps.csv");

            OpenExport(OutputType.RunSignup).SaveRunSignupInternal("Laps", path);

            List<string[]> csv = ReadCsv(path);
            Assert.Equal(["place", "clock time", "chip time", "first", "last", "gender", "age", "bib", "city", "state", "laps", "distance", "avg pace"], csv[0]);
            Assert.Equal(["1", "4", "2", "3"], csv.Skip(1).Select(r => r[7]));
            Dictionary<string, string> ran = Row(csv, 0, r => r["bib"] == "1");
            Assert.Equal(("1", "26:00:00.000", "1:20:00.000", "2", "8", pace),
                (ran["place"], ran["clock time"], ran["chip time"], ran["laps"], ran["distance"], ran["avg pace"]));
            Dictionary<string, string> none = Row(csv, 0, r => r["bib"] == "2");
            Assert.Equal(("", "DNF", "DNF", "0", "0", ""),
                (none["place"], none["clock time"], none["chip time"], none["laps"], none["distance"], none["avg pace"]));
            Assert.Equal("DNS", Row(csv, 0, r => r["bib"] == "3")["clock time"]);
        }

        [AvaloniaTheory]
        [InlineData("/exports/v2.0/St. Mary.csv", "/exports/v2.0/St. Mary.csv")]
        [InlineData("/exports/Race.CSV", "/exports/Race.CSV")]
        [InlineData("/exports/v2.0/St. Mary", "/exports/v2.0/St. Mary.csv")]
        public void Export_file_names_can_have_dots_in_them(string chosen, string expected)
        {
            Assert.Equal(expected, ExportDistanceResults.CsvFileName(chosen));
        }

        [AvaloniaFact]
        public void Abbott_export_writes_month_day_year_birthdates_and_m_f_or_x()
        {
            SeedResults();
            string path = OutputPath("abbott.csv");

            OpenExport(OutputType.Abbott).SaveAbbotInternal("5K", path, ".csv");

            List<string[]> csv = ReadCsv(path);
            Dictionary<string, string> fran = Row(csv, 0, r => r["start_num"] == "1");
            Assert.Equal(("Fran", "Fast", "01/02/1990", "F"), (fran["first_name"], fran["last_name"], fran["date_of_birth"], fran["gender"]));
            Assert.Equal("X", Row(csv, 0, r => r["start_num"] == "4")["gender"]);
            AssertGendersAreMfx(csv, 0, "gender");
        }

        [AvaloniaTheory]
        [InlineData("USA", "USA")]
        [InlineData("United States", "USA")]
        [InlineData("Canada", "CAN")]
        [InlineData("FR", "FRA")]
        [InlineData("ch", "CHE")]
        [InlineData("GER", "GER")]
        [InlineData("jpn", "JPN")]
        [InlineData("Mexico", "MEX")]
        [InlineData("Deutschland", "DEU")]
        [InlineData("Great Britain", "GBR")]
        [InlineData("U.K.", "GBR")]
        [InlineData("U.S.A.", "USA")]
        [InlineData("New Zealand", "NZL")]
        [InlineData("um", "UMI")]
        [InlineData("cw", "CUW")]
        [InlineData("ZZ", "")]
        [InlineData("Narnia", "")]
        [InlineData("", "")]
        public void Abbott_export_has_three_letter_nationalities(string country, string expected)
        {
            Event theEvent = SeedResults();
            Participant fran = Db.GetParticipants(theEvent.Identifier).Single(p => p.Bib == "1");
            typeof(Participant).GetProperty("Country")!.SetValue(fran, country);
            fran.FormatData(false);
            Db.UpdateParticipant(fran);
            string path = OutputPath("abbott-country.csv");

            OpenExport(OutputType.Abbott).SaveAbbotInternal("5K", path, ".csv");

            Assert.Equal(expected, Row(ReadCsv(path), 0, r => r["start_num"] == "1")["nationality"]);
        }

        [AvaloniaFact]
        public void Boston_export_writes_month_day_year_birthdates_and_genders()
        {
            SeedResults();
            string path = OutputPath("boston.csv");

            OpenExport(OutputType.Boston).SaveBostonInternal("5K", path, ".csv");

            List<string[]> csv = ReadCsv(path);
            int header = csv.FindIndex(r => r.Length > 0 && r[0] == "First Name");
            Dictionary<string, string> fran = Row(csv, header, r => r["First Name"] == "Fran");
            Assert.Equal(("01/02/1990", "F"), (fran["Date of Birth"], fran["Gender"]));
            Assert.Equal(EventDates.ToMonthDayYear(Db.GetCurrentEvent()!.Date), csv[1][0]);
            Assert.Matches(@"^\d{2}/\d{2}/\d{4}$", csv[1][0]);
            Assert.Equal("X", Row(csv, header, r => r["First Name"] == "Nico")["Gender"]);
            AssertGendersAreMfx(csv, header, "Gender");
        }

        [AvaloniaFact]
        public void Boston_export_has_the_fields_boston_asks_for_in_their_order()
        {
            SeedResults();
            string path = OutputPath("boston-fields.csv");

            OpenExport(OutputType.Boston).SaveBostonInternal("5K", path, ".csv");

            List<string[]> csv = ReadCsv(path);
            Event theEvent = Db.GetCurrentEvent()!;
            Assert.Equal(
                [theEvent.Name, EventDates.ToMonthDayYear(theEvent.Date), "INSERT EVENT CERTIFICATION HERE", "INSERT START LINE ELEVATION HERE", "INSERT FINISH LINE ELEVATION HERE", "First Name"],
                csv.Take(6).Select(r => r[0]));
            Assert.Equal(["First Name", "Last Name", "Age", "Date of Birth", "Gender", "City", "State/Province", "Net/Chip Time", "Gun Time", "Wheelchair"], csv[5].Take(10));
            Assert.All(csv, row => Assert.Equal(csv[5].Length, row.Length));
        }

        [AvaloniaTheory]
        [InlineData(12599, 0, "03:29:59")]
        [InlineData(12599, 1, "03:30:00")]
        [InlineData(35999, 900, "10:00:00")]
        public void Boston_times_are_rounded_up(long seconds, int milliseconds, string expected)
        {
            Assert.Equal(expected, ExportDistanceResults.RoundedUpTime(seconds, milliseconds));
        }

        [AvaloniaTheory]
        [InlineData("Ontario", "ON")]
        [InlineData("British Columbia", "BC")]
        [InlineData("WA", "WA")]
        [InlineData("Jalisco", "Jalisco")]
        public void Boston_export_has_two_letter_provinces(string state, string expected)
        {
            Assert.Equal(expected, ExportDistanceResults.ProvinceCode(state));
        }

        [AvaloniaFact]
        public void Boston_export_has_a_column_for_every_time_through_a_loop()
        {
            Event theEvent = SeedResults();
            Distance distance = Db.GetDistances(theEvent.Identifier).Single(d => d.Name == "5K");
            Db.AddTimingLocation(new TimingLocation(-1, theEvent.Identifier, "Hill", 3, 0));
            int hill = Db.GetTimingLocations(theEvent.Identifier).Single(l => l.Name == "Hill").Identifier;
            Segment loop = new(theEvent.Identifier, distance.Identifier, Constants.Timing.LOCATION_FINISH, 1, 1, 1, Constants.Distances.MILES, "Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            };
            loop.Identifier = Db.AddSegment(loop);
            Db.AddSegment(new Segment(theEvent.Identifier, distance.Identifier, hill, 1, 0.5, 0.5, Constants.Distances.MILES, "Hill", "", "") { ParentId = loop.Identifier });
            string path = OutputPath("boston-loop.csv");

            OpenExport(OutputType.Boston).SaveBostonInternal("5K", path, ".csv");

            string[] header = ReadCsv(path).Find(r => r.Length > 0 && r[0] == "First Name")!;
            List<Segment> course = Chronokeep.Timing.CourseLayout.Course(theEvent, Db.GetSegments(theEvent.Identifier), Db.GetDistances(theEvent.Identifier))[distance.Identifier];
            Assert.Equal(2, course.Count(s => s.Name == "Hill"));
            Assert.Equal(course.Count, header.Length - 10);
        }

        [AvaloniaFact]
        public void Abbott_and_Boston_times_have_no_milliseconds()
        {
            SeedResults();
            string abbott = OutputPath("abbott-times.csv");
            string boston = OutputPath("boston-times.csv");

            OpenExport(OutputType.Abbott).SaveAbbotInternal("5K", abbott, ".csv");
            OpenExport(OutputType.Boston).SaveBostonInternal("5K", boston, ".csv");

            List<string[]> csv = ReadCsv(abbott);
            int time = Array.IndexOf(csv[0], "finish_time");
            Assert.True(csv.Count > 1);
            Assert.All(csv.Skip(1), row => Assert.Matches(@"^\d+:\d{2}:\d{2}$", row[time]));
            Assert.All(ReadCsv(boston).SkipWhile(r => r[0] != "First Name").Skip(1), row => Assert.Matches(@"^\d{2}:\d{2}:\d{2}$", row[7]));
        }

        [AvaloniaTheory]
        [InlineData(OutputType.Boston, Constants.Timing.EVENT_TYPE_TIME)]
        [InlineData(OutputType.Boston, Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA)]
        [InlineData(OutputType.Abbott, Constants.Timing.EVENT_TYPE_TIME)]
        [InlineData(OutputType.Abbott, Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA)]
        public void Boston_and_Abbott_only_export_distance_events(OutputType output, int eventType)
        {
            Event theEvent = SeedResults();
            theEvent.EventType = eventType;
            Db.UpdateEvent(theEvent);

            Assert.True(OpenExport(output).SetupError());
        }
    }
}
