using System.Net;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.IO;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Timing;
using Chronokeep.Objects;
using Chronokeep.Test.Network;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.API;
using Chronokeep.UI.API.Pages;
using Chronokeep.UI.API.Windows;
using Chronokeep.UI.Export;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using static Chronokeep.Constants.ApiConstants;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Fixes from the eighth look through the program: the clock, exports, ages, filters and linking.</summary>
    public class EighthSweepFixTests : UiTestBase
    {
        private readonly FakeApiServer server = new();

        private string Folder => Path.GetDirectoryName(DbPath)!;

        public override void Dispose()
        {
            base.Dispose();
            server.Dispose();
        }

        // ---- Timing page ----

        private static long ShownSeconds(TimingPage page)
        {
            typeof(TimingPage).GetMethod("Timer_Tick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, [null, EventArgs.Empty]);
            string[] parts = Find<TextBlock>(page, "ElapsedTime").Text!.Split(':');
            return parts.Aggregate(0L, (total, part) => (total * 60) + long.Parse(part));
        }

        /// <summary>A race that started yesterday at midnight, with a second wave 10 minutes later.</summary>
        private (Event Event, Distance Second) SeedWaves()
        {
            DateTime yesterday = DateTime.Now.AddDays(-1);
            Event e = AddEvent(date: DateString(yesterday.Year, yesterday.Month, yesterday.Day), makeCurrent: true);
            AddDistance(e.Identifier, "10K");
            Distance second = AddDistance(e.Identifier, "5K");
            second.Wave = 2;
            second.StartOffsetSeconds = 600;
            Db.UpdateDistance(second);
            Event current = Db.GetCurrentEvent()!;
            current.StartSeconds = 0;
            current.StartMilliseconds = 0;
            Db.UpdateEvent(current);
            return (current, second);
        }

        [AvaloniaFact]
        public void The_clock_follows_a_waves_new_start_time()
        {
            (_, Distance second) = SeedWaves();
            TimingPage page = new(MainWindow, Db);
            Host(page);
            ComboBox waves = Find<ComboBox>(page, "ElapsedRelativeToBox");
            long fromStart = ShownSeconds(page);
            waves.SelectedIndex = waves.Items.Cast<TimeRelativeWave>().ToList().FindIndex(w => w.DistanceId == second.Identifier);
            Assert.InRange(fromStart - ShownSeconds(page), 598, 600);

            second.StartOffsetSeconds = 7200;
            Db.UpdateDistance(second);
            page.UpdateView();

            // The wave that was picked still is.
            Assert.Equal(second.Identifier, ((TimeRelativeWave)waves.SelectedItem!).DistanceId);
            Assert.InRange(fromStart - ShownSeconds(page), 7195, 7200);
        }

        [AvaloniaFact]
        public void The_clock_offers_a_wave_added_while_the_page_is_open()
        {
            (Event e, Distance second) = SeedWaves();
            second.Wave = 1;
            second.StartOffsetSeconds = 0;
            Db.UpdateDistance(second);
            TimingPage page = new(MainWindow, Db);
            Host(page);
            ComboBox waves = Find<ComboBox>(page, "ElapsedRelativeToBox");
            Assert.False(waves.IsVisible);

            second.Wave = 3;
            Db.UpdateDistance(second);
            page.UpdateView();

            Assert.True(waves.IsVisible);
            Assert.Contains("5K (Wave 3)", waves.Items.Cast<TimeRelativeWave>().Select(w => w.Name));
            Assert.Equal(0, waves.SelectedIndex);
        }

        [AvaloniaFact]
        public async Task Saving_a_log_without_any_reads_says_theres_nothing_to_save()
        {
            AllowDialogs();
            SeedEvent();
            TimingPage page = new(MainWindow, Db);
            Host(page);

            Click(Find<Button>(page, "SaveLogButton"));

            await WaitForDialog("There aren't any reads to save.");
            Assert.Single(OpenDialogs());
        }

        // ---- Participants page ----

        private static List<string> DistanceChoices(ParticipantsPage page) =>
            [.. Find<ComboBox>(page, "DistanceBox").Items.OfType<ComboBoxItem>().Select(i => (string)i.Content!)];

        [AvaloniaFact]
        public async Task The_distance_filter_lists_downloaded_distances_and_keeps_the_one_picked()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance fiveK = AddDistance(e.Identifier, "5K");
            AddParticipant(e.Identifier, fiveK, "1", first: "Ann", last: "Alpha");
            ParticipantsPage page = new(MainWindow, Db);
            Host(page);
            ColumnList list = Find<ColumnList>(page, "ParticipantsList");
            ComboBox box = Find<ComboBox>(page, "DistanceBox");
            box.SelectedIndex = 1;
            await WaitUntil(() => list.ItemsSource != null, because: "participants to load");
            Assert.Equal(["All", "5K"], DistanceChoices(page));

            Distance tenK = AddDistance(e.Identifier, "10K");
            AddParticipant(e.Identifier, tenK, "2", first: "Ben", last: "Bravo");
            page.UpdateView();
            await Settle();

            Assert.Equal(["All", "10K", "5K"], DistanceChoices(page).Order(StringComparer.Ordinal).OrderBy(n => n == "All" ? 0 : 1));
            Assert.Equal("5K", ((ComboBoxItem)box.SelectedItem!).Content);
            Assert.Equal("Alpha", Assert.Single(list.ItemsSource!.Cast<Participant>()).LastName);
        }

        // ---- Dashboard ----

        [AvaloniaFact]
        public void Cancelling_a_change_of_type_leaves_nothing_to_edit()
        {
            (Event e, _) = SeedEvent();
            DashboardPage page = new(MainWindow, Db);
            Host(page);
            page.UpdateView();
            Click(Find<Button>(page, "EditButton"));
            Find<ComboBox>(page, "TypeBox").SelectedIndex = TC.EVENT_TYPE_BACKYARD_ULTRA;
            Pump();

            Click(Find<Button>(page, "CancelButton"));
            Pump();

            Assert.False(Find<ToggleSwitch>(page, "CommonAgeCheckBox").IsEnabled);
            Assert.False(Find<ToggleSwitch>(page, "CommonStartCheckBox").IsEnabled);
            Assert.Equal(e.CommonAgeGroups, Find<ToggleSwitch>(page, "CommonAgeCheckBox").IsChecked);
            Assert.Equal(e.CommonStartFinish, Find<ToggleSwitch>(page, "CommonStartCheckBox").IsChecked);
            Assert.Equal(3, Find<ComboBox>(page, "RankBox").ItemCount);
            // It can still be edited after.
            Click(Find<Button>(page, "EditButton"));
            Assert.True(Find<ToggleSwitch>(page, "CommonAgeCheckBox").IsEnabled);
            Find<ComboBox>(page, "TypeBox").SelectedIndex = TC.EVENT_TYPE_BACKYARD_ULTRA;
            Pump();
            Assert.Equal(2, Find<ComboBox>(page, "RankBox").ItemCount);
        }

        // ---- The results website ----

        private const string MixedYear =
            """{"event":{"name":"Spring Fling","slug":"spring-fling","type":"distance"},"event_year":{"year":"2026","date_time":"2026/06/15 08:00:00 -07:00","live":false,"days_allowed":1,"ranking_type":"mixed"}}""";

        private string SentRanking(string path) =>
            JsonDocument.Parse(server.Requests.Single(r => r.Path == path).Body).RootElement.GetProperty("event_year").GetProperty("ranking_type").GetString()!;

        [AvaloniaFact]
        public async Task Saving_a_year_with_mixed_ranking_keeps_it()
        {
            Event e = AddEvent(makeCurrent: true);
            e.ApiId = Db.AddApi(new ApiObject(0, CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "tok", ""));
            e.ApiEventId = "spring-fling,2026";
            Db.UpdateEvent(e);
            server.Responder = _ => (HttpStatusCode.OK, MixedYear);
            EditApiWindow window = Show(EditApiWindow.NewWindow(MainWindow, Db));
            Click(Find<Button>((Control)Find<ContentControl>(window, "EditApiFrame").Content!, "EditYearButton"));
            EditYearPage page = Assert.IsType<EditYearPage>(Find<ContentControl>(window, "EditApiFrame").Content);
            await WaitUntil(() => Find<Panel>(page, "YearPanel").IsVisible, because: "the year to load");
            Assert.Equal("Mixed", ((ComboBoxItem)Find<ComboBox>(page, "RankBox").SelectedItem!).Content);

            Click(Find<Button>(page, "SaveButton"));
            await WaitUntil(() => !window.IsVisible, because: "the window to close");

            Assert.Equal("mixed", SentRanking("event-year/update"));
        }

        [AvaloniaTheory]
        [InlineData(RankingType.Clock, "gun")]
        [InlineData(RankingType.Chip, "chip")]
        [InlineData(RankingType.Mixed, "mixed")]
        public async Task Linking_to_a_new_year_sends_the_events_ranking(RankingType ranking, string expected)
        {
            Event e = AddEvent("Spring Fling", makeCurrent: true);
            e.RankedBy = ranking;
            Db.UpdateEvent(e);
            Db.AddApi(new ApiObject(0, CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "tok", ""));
            server.Responder = request => request.Path switch
            {
                "event/my" => (HttpStatusCode.OK, """{"events":[{"name":"Spring Fling","slug":"spring-fling","recent_time":"2026/06/15 08:00:00 -07:00"}]}"""),
                "event-year/event" => (HttpStatusCode.OK, """{"years":[]}"""),
                "event-year/add" => (HttpStatusCode.OK, MixedYear),
                _ => (HttpStatusCode.NotFound, """{"message":"not found"}"""),
            };
            ApiWindow window = Show(ApiWindow.NewWindow(MainWindow, Db));
            Control Frame() => (Control)Find<ContentControl>(window, "ApiFrame").Content!;
            Click(Find<Button>(Frame(), "NextButton"));
            ApiPage2 page2 = Assert.IsType<ApiPage2>(Frame());
            await WaitUntil(() => Find<ListBox>(page2, "EventList").SelectedItem != null, because: "events to load");
            Click(Find<Button>(page2, "NextButton"));
            await WaitUntil(() => Frame() is ApiPage3, because: "the year page");
            ApiPage3 page3 = (ApiPage3)Frame();
            await WaitUntil(() => Find<Panel>(page3, "YearPanel").IsVisible, because: "years to load");

            Click(Find<Button>(page3, "FinishButton"));
            await WaitUntil(() => server.Requests.Any(r => r.Path == "event-year/add"), because: "the year to be added");

            Assert.Equal(expected, SentRanking("event-year/add"));
        }

        // ---- People without a birthdate ----

        private (Event Event, List<TimeResult> Results) SeedWithoutBirthdate(string gender = "Man")
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier, "5K");
            Participant ann = AddParticipant(e.Identifier, d, "1", first: "Ann", birthday: "", gender: gender);
            Participant ben = AddParticipant(e.Identifier, d, "2", first: "Ben", birthday: "06/01/1990", gender: "Man");
            Db.AddTimingResults([.. new[] { ann, ben }.Select(p => new TimeResult(e.Identifier, TC.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier,
                TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1500, 0, TimeResult.BibToIdentifier(p.Bib), 1500, 0, DateTime.Now, p.Bib, TC.TIMERESULT_STATUS_PROCESSED, ""))]);
            return (Db.GetCurrentEvent()!, Db.GetTimingResults(e.Identifier));
        }

        [AvaloniaTheory]
        [InlineData("Man", "1", ">Man<")]
        [InlineData("Not Specified", "1", "text-secondary m-0\"><")]
        [InlineData("Man", "2", ">Man - 36<")]
        public void A_runners_page_only_shows_an_age_thats_known(string gender, string bib, string expected)
        {
            (Event e, List<TimeResult> results) = SeedWithoutBirthdate(gender);

            string page = new HtmlParticipantTemplate(e, results.FindAll(r => r.Bib == bib)).TransformText();

            Assert.Contains(expected, page);
            Assert.DoesNotContain("-1<", page);
        }

        [AvaloniaFact]
        public void The_results_page_leaves_an_unknown_age_blank()
        {
            (Event e, List<TimeResult> results) = SeedWithoutBirthdate();
            e.EventType = TC.EVENT_TYPE_TIME;

            string page = new HtmlResultsTemplate(e, results).TransformText();

            Assert.Contains(">36<", page);
            Assert.DoesNotContain(">-1<", page);
        }

        [AvaloniaTheory]
        [InlineData(OutputType.RunSignup)]
        [InlineData(OutputType.UltraSignup)]
        [InlineData(OutputType.Boston)]
        public void Exports_leave_an_unknown_age_blank(OutputType type)
        {
            SeedWithoutBirthdate();
            string path = Path.Combine(Folder, "export.csv");
            ExportDistanceResults export = Show(new ExportDistanceResults(MainWindow, Db, type));

            switch (type)
            {
                case OutputType.RunSignup:
                    export.SaveRunSignupInternal("5K", path);
                    break;
                case OutputType.UltraSignup:
                    export.SaveUltraSignupInternal("5K", path);
                    break;
                default:
                    export.SaveBostonInternal("5K", path, ".csv");
                    break;
            }

            List<List<string>> rows = [.. File.ReadAllLines(path).Select(l => CsvImporter.ParseLine(l).ToList())];
            Assert.DoesNotContain(rows, r => r.Contains("-1"));
            Assert.Contains("", rows.Single(r => r.Contains("Ann")));
            Assert.Contains("36", rows.Single(r => r.Contains("Ben")));
        }
    }
}
