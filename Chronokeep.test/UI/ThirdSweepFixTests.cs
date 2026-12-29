using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Test.Network;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Import;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Util;
using System.Diagnostics;
using System.Globalization;
using static Chronokeep.Constants.ApiConstants;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Fixes from the third look through the program.</summary>
    public class ThirdSweepFixTests : UiTestBase
    {
        private readonly FakeApiServer server = new();
        private readonly CultureInfo culture = CultureInfo.CurrentCulture;

        public override void Dispose()
        {
            CultureInfo.CurrentCulture = culture;
            base.Dispose();
            server.Dispose();
        }

        private (Event Event, Distance Distance) EmptyEvent()
        {
            Event e = AddEvent(makeCurrent: true);
            return (Db.GetCurrentEvent()!, AddDistance(e.Identifier));
        }

        private static Participant Unnamed(Event e, Distance d, string bib) => new("Unknown", "Runner", "", "", "", "", "",
            new EventSpecific(e.Identifier, d.Identifier, d.Name, bib, 0, "", "", "", false, "", ""), "", "", "", "", "", "", "", "", "");

        private ModifyParticipantWindow Edit(Event e, string bib) =>
            Show(ModifyParticipantWindow.NewWindow(MainWindow, Db, Db.GetParticipants(e.Identifier).Single(x => x.Bib == bib)));

        private static List<string> People(IEnumerable<Participant> people) =>
            [.. people.Select(x => $"{x.Bib} {x.FirstName} {x.LastName} {x.EventSpecific.Identifier}").Order()];

        private void AssertSaved(Event e, params string[] expected)
        {
            List<string> shown = People(Db.GetParticipants(e.Identifier));
            Assert.Equal(shown, People(SavedDb.GetParticipants(e.Identifier)));
            Assert.Equal(expected, shown.Select(x => x[..x.LastIndexOf(' ')]));
        }

        [AvaloniaFact]
        public void Correcting_someone_to_match_a_person_already_there_is_saved()
        {
            var (e, d) = EmptyEvent();
            AddParticipant(e.Identifier, d, "1", "Jane", "Smith");
            AddParticipant(e.Identifier, d, "2", "Jane", "Smyth");
            ModifyParticipantWindow window = Edit(e, "2");

            Find<TextBox>(window, "LastBox").Text = "Smith";
            Click(Find<Button>(window, "Add"));

            AssertSaved(e, "1 Jane Smith", "2 Jane Smith");
        }

        [AvaloniaFact]
        public async Task Correcting_someone_to_match_a_person_who_also_has_no_bib_keeps_both()
        {
            AllowDialogs();
            var (e, d) = EmptyEvent();
            AddParticipant(e.Identifier, d, "", "Jane", "Smith");
            AddParticipant(e.Identifier, d, "", "Jane", "Smyth");
            ModifyParticipantWindow window = Show(ModifyParticipantWindow.NewWindow(MainWindow, Db, Db.GetParticipants(e.Identifier).Single(x => x.LastName == "Smyth")));

            Find<TextBox>(window, "LastBox").Text = "Smith";
            Find<TextBox>(window, "CommentsBox").Text = "Moved";
            Click(Find<Button>(window, "Add"));

            Answer(await WaitForDialog("There's already an entry for Jane Smith"), yes: true);
            AssertSaved(e, " Jane Smith", " Jane Smyth");
            Assert.Equal("Moved", SavedDb.GetParticipants(e.Identifier).Single(x => x.LastName == "Smyth").Comments);
        }

        [AvaloniaFact]
        public void Moving_someone_to_a_distance_they_already_have_an_entry_in_keeps_both()
        {
            var (e, d) = EmptyEvent();
            Distance tenK = AddDistance(e.Identifier, "10K");
            AddParticipant(e.Identifier, d, "", "Jane", "Smith");
            AddParticipant(e.Identifier, tenK, "", "Jane", "Smith");
            Participant moved = Db.GetParticipants(e.Identifier).Single(x => x.EventSpecific.DistanceIdentifier == d.Identifier);

            moved.EventSpecific.DistanceIdentifier = tenK.Identifier;
            Db.UpdateParticipants([moved]);

            AssertSaved(e, " Jane Smith", " Jane Smith");
            Assert.Equal(d.Identifier, moved.EventSpecific.DistanceIdentifier);
            Assert.Equal("5K", moved.EventSpecific.DistanceName);
        }

        [AvaloniaFact]
        public void Naming_one_of_two_people_with_the_same_details_leaves_the_other_alone()
        {
            var (e, d) = EmptyEvent();
            Db.AddParticipants([Unnamed(e, d, "1"), Unnamed(e, d, "2")]);
            ModifyParticipantWindow window = Edit(e, "2");

            Find<TextBox>(window, "FirstBox").Text = "Ada";
            Find<TextBox>(window, "LastBox").Text = "Lovelace";
            Click(Find<Button>(window, "Add"));

            AssertSaved(e, "1 Unknown Runner", "2 Ada Lovelace");
        }

        [AvaloniaFact]
        public void Correcting_a_name_still_corrects_it_in_the_persons_other_events()
        {
            var (e, d) = EmptyEvent();
            Event other = AddEvent("Other Race");
            Distance otherDistance = AddDistance(other.Identifier);
            AddParticipant(e.Identifier, d, "1", "Jane", "Smyth");
            AddParticipant(other.Identifier, otherDistance, "9", "Jane", "Smyth");
            ModifyParticipantWindow window = Edit(e, "1");

            Find<TextBox>(window, "LastBox").Text = "Smith";
            Click(Find<Button>(window, "Add"));

            Assert.Equal("Smith", Assert.Single(SavedDb.GetParticipants(other.Identifier)).LastName);
        }

        [AvaloniaFact]
        public async Task Swapping_bibs_between_two_people_with_the_same_details_keeps_both()
        {
            AllowDialogs();
            var (e, d) = EmptyEvent();
            Db.AddParticipants([Unnamed(e, d, "1"), Unnamed(e, d, "2")]);
            int second = Db.GetParticipants(e.Identifier).Single(x => x.Bib == "2").EventSpecific.Identifier;
            ModifyParticipantWindow window = Edit(e, "2");

            Find<TextBox>(window, "BibBox").Text = "1";
            Click(Find<Button>(window, "Add"));
            Answer(await WaitForDialog("Swap bibs"), yes: true);
            Pump();

            AssertSaved(e, "1 Unknown Runner", "2 Unknown Runner");
            Assert.Equal("1", Db.GetParticipants(e.Identifier).Single(x => x.EventSpecific.Identifier == second).Bib);
        }

        [AvaloniaTheory]
        [InlineData("en-US")]
        [InlineData("de-DE")]
        [InlineData("fi-FI")]
        [InlineData("da-DK")]
        public void Times_are_saved_the_same_however_the_computer_writes_them(string name)
        {
            CultureInfo.CurrentCulture = new CultureInfo(name);
            var (_, d) = EmptyEvent();
            Event e = Db.GetCurrentEvent()!;
            e.StartSeconds = -1;
            Db.UpdateEvent(e);
            d.StartOffsetSeconds = 600;
            d.StartOffsetMilliseconds = 250;
            d.Wave = 2;
            Db.UpdateDistance(d);

            TimingPage page = new(MainWindow, Db);
            Host(page);
            Click(Find<Button>(page, "StartRace"));
            Assert.True(SavedDb.GetEvent(e.Identifier)!.StartSeconds >= 0);

            WavePart wave = new(2, 600, 250);
            Host(wave);
            Assert.Equal((2, 600L, 250), wave.GetValues());

            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, Constants.Settings.SETTING_TRUE);
            DistancesPage distances = new(MainWindow, Db);
            Host(distances);
            distances.Closing();
            Distance saved = SavedDb.GetDistances(e.Identifier)[0];
            Assert.Equal((600, 250), ((int)saved.StartOffsetSeconds, saved.StartOffsetMilliseconds));
        }

        [AvaloniaTheory]
        [InlineData(0)]
        [InlineData(2)]
        public void Age_groups_page_refreshes_when_each_distance_has_its_own(int distances)
        {
            AddEvent(makeCurrent: true);
            Event e = Db.GetCurrentEvent()!;
            e.CommonAgeGroups = false;
            Db.UpdateEvent(e);
            Db.AddAgeGroups([new AgeGroup(e.Identifier, TC.COMMON_AGEGROUPS_DISTANCEID, 0, 99)]);
            for (int i = 0; i < distances; i++) AddDistance(e.Identifier, $"D{i}");
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, Constants.Settings.SETTING_TRUE);
            AgeGroupsPage page = new(MainWindow, Db);
            Host(page);
            ComboBox box = Find<ComboBox>(page, "DistancesBox");
            box.SelectedIndex = distances - 1;

            page.UpdateView();

            Assert.Equal(distances - 1, box.SelectedIndex);
            page.Closing();
            Assert.Single(Db.GetAgeGroups(e.Identifier, TC.COMMON_AGEGROUPS_DISTANCEID));
        }

        [AvaloniaFact]
        public void Each_location_in_a_log_gets_its_own_file()
        {
            HashSet<string> used = [];
            string[] names = [.. new[] { "Mile 1.5", "Mile 15", "mile 15", "Старт", "山頂", "???", "!!!" }
                .Select(x => Path.GetFileName(LogExporter.LocationPath("/x/log.csv", x, used)))];

            Assert.Equal(["mile1.5-log.csv", "mile15-log.csv", "mile15-2-log.csv", "старт-log.csv", "山頂-log.csv", "location-log.csv", "location-2-log.csv"], names);
        }

        private const string FirstRead = "aa0100000000123400002606150800013200";
        private const string SecondRead = "aa0100000000123500002606150800023200";

        [AvaloniaTheory]
        [InlineData(FirstRead + "\naa01000000\n" + SecondRead + "\n", "1 line in the log")]
        [InlineData(FirstRead + "\n\n" + SecondRead + "\n", null)]
        public async Task A_bad_line_in_an_ipico_log_doesnt_stop_the_rest(string text, string? message)
        {
            AllowDialogs();
            var (e, _) = EmptyEvent();
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, $"{Guid.NewGuid()}.txt");
            File.WriteAllText(path, text);
            LogImporter importer = new(path);
            importer.FindType();
            ImportLogWindow window = Show(ImportLogWindow.NewWindow(MainWindow, importer, Db));

            Click(Find<Button>((Control)Find<UserControl>(window, "Frame").Content!, "NextButton"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Assert.Equal(["1234", "1235"], Db.GetChipReads(e.Identifier).Select(x => x.ChipNumber).Order());
            if (message != null) await WaitForDialog(message);
            else Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public async Task Ignored_chips_in_a_log_arent_imported()
        {
            AllowDialogs();
            var (e, _) = EmptyEvent();
            Db.AddBibChipAssociation(-1, [new BibChipAssociation { EventId = -1, Bib = "Ignore", Chip = "1234" }]);
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, $"{Guid.NewGuid()}.txt");
            File.WriteAllText(path, FirstRead + "\n" + SecondRead + "\n");
            LogImporter importer = new(path);
            importer.FindType();
            ImportLogWindow window = Show(ImportLogWindow.NewWindow(MainWindow, importer, Db));

            Click(Find<Button>((Control)Find<UserControl>(window, "Frame").Content!, "NextButton"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Assert.Equal("1235", Assert.Single(Db.GetChipReads(e.Identifier)).ChipNumber);
        }

        [AvaloniaFact]
        public void Conflicts_are_the_same_as_comparing_everyone()
        {
            var (e, d) = EmptyEvent();
            Distance tenK = AddDistance(e.Identifier, "10K");
            Participant Person(int id, string bib, string first, Distance distance)
            {
                Participant p = NewParticipant(e.Identifier, distance, bib, first, "Runner");
                p.Identifier = id;
                p.EventSpecific.Identifier = id;
                return p;
            }
            Participant removed = Person(6, "1", "Fay", d);
            removed.EventSpecific.Removed = "removed_transferred";
            List<Participant> people = [Person(1, "1", "Ann", d), Person(2, "2", "Ben", d), Person(3, "1", "Cat", d), Person(4, "4", "ben", tenK), Person(5, "", "Dee", d), removed, Person(7, "", "Eve", d)];

            Assert.Equal([1, 3, 2, 4], ParticipantsPage.FindConflicts(people).Select(x => x.Identifier));
        }

        [AvaloniaFact]
        public void Finding_conflicts_and_marking_results_uploaded_are_quick()
        {
            var (e, d) = EmptyEvent();
            List<Participant> people = [.. Enumerable.Range(1, 5000).Select(i => NewParticipant(e.Identifier, d, i.ToString(), $"First{i}", $"Last{i}"))];
            Stopwatch watch = Stopwatch.StartNew();
            Assert.Empty(ParticipantsPage.FindConflicts(people));
            Assert.True(watch.ElapsedMilliseconds < 200, $"Finding conflicts took {watch.ElapsedMilliseconds} ms.");

            List<TimeResult> results = [.. Enumerable.Range(1, 20000).Select(i => new TimeResult(e.Identifier, i, i, TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1,
                3600, 0, $"Bib:{i}", 3600, 0, DateTime.Now, $"{i}", TC.TIMERESULT_STATUS_NONE, "") { Uploaded = TC.TIMERESULT_UPLOADED_TRUE })];
            Db.AddTimingResults(results);
            SavedDb.SetUploadedTimingResults(results);
            watch.Restart();
            SavedDb.SetUploadedTimingResults(results);
            long saving = watch.ElapsedMilliseconds;
            watch.Restart();
            Db.SetUploadedTimingResults(results);
            Assert.True(watch.ElapsedMilliseconds < (saving * 2) + 200, $"Took {watch.ElapsedMilliseconds} ms, and saving alone took {saving} ms.");
        }

        private ParticipantsPage LinkedPage(Event e)
        {
            e.ApiId = Db.AddApi(new ApiObject(0, CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "tok", ""));
            e.ApiEventId = "spring-fling,2026";
            Db.UpdateEvent(e);
            ParticipantsPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Downloading_a_changed_bib_scores_everyone_again_only_when_it_has_reads(bool hasReads)
        {
            AddEvent(makeCurrent: true);
            Event e = Db.GetCurrentEvent()!;
            Distance d = AddDistance(e.Identifier);
            AddParticipant(e.Identifier, d, "1", "Ann", "Alpha", "1990/01/02", "Woman");
            if (hasReads)
            {
                Db.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = "7", Chip = "C7" }]);
                Db.AddChipReads([NewRead(e.Identifier, "C7", 60)]);
            }
            server.Responder = r => (System.Net.HttpStatusCode.OK, """
                {"participants":[{"id":"x-1","bib":"7","first":"Ann","last":"Alpha","birthdate":"1990/01/02","gender":"Woman","distance":"5K","mobile":"","apparel":"","sms_enabled":false,"anonymous":false}]}
                """);
            ParticipantsPage page = LinkedPage(e);

            await page.DownloadParticipants();

            Assert.Contains("7", Db.GetParticipants(e.Identifier).Select(x => x.Bib));
            Assert.Equal(hasReads ? 1 : 0, MainWindow.NetworkClearResultsCalls);
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public async Task Someone_edited_during_an_upload_still_counts_as_edited()
        {
            AddEvent(makeCurrent: true);
            Event e = Db.GetCurrentEvent()!;
            Distance d = AddDistance(e.Identifier);
            AddParticipant(e.Identifier, d, "1", "Ann", "Alpha");
            server.Responder = r =>
            {
                if (r.Path == "participants/add")
                {
                    Participant p = Db.GetParticipants(e.Identifier)[0].Clone();
                    p.EventSpecific.Bib = "55";
                    p.EventSpecific.Version += 1;
                    Db.UpdateParticipant(p);
                }
                return (System.Net.HttpStatusCode.OK, """{"count":1}""");
            };
            ParticipantsPage page = LinkedPage(e);
            Button upload = Find<Button>(page, "Upload");

            Click(upload);
            await WaitUntil(() => server.Requests.Any(r => r.Path == "participants/add") && ContentText(upload) == "Upload", because: "the upload to finish");

            EventSpecific saved = Db.GetParticipants(e.Identifier)[0].EventSpecific;
            Assert.Equal("55", saved.Bib);
            Assert.True(saved.UploadedVersion < saved.Version);
        }

        [AvaloniaFact]
        public void A_segments_crossing_past_the_locations_most_is_kept()
        {
            var (e, d) = EmptyEvent();
            int mile = Db.AddTimingLocation(new TimingLocation(e.Identifier, "Mile 1") { MaxOccurrences = 2 });
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, mile, 4, 1, 1, Constants.Distances.MILES, "Far", "", ""));
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, Constants.Settings.SETTING_TRUE);
            SegmentsPage page = new(MainWindow, Db);
            Host(page);

            page.Closing();

            Assert.Equal(4, Assert.Single(SavedDb.GetSegments(e.Identifier)).Occurrence);
        }
    }
}
