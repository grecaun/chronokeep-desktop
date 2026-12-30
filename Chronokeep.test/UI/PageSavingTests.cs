using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Chronokeep.Objects;
using Chronokeep.Test.Network;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.API.Pages;
using Chronokeep.UI.API.Windows;
using Chronokeep.UI.EventWindows;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.MainPages.Dashboard;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Windows;
using Chronokeep.UI.Util;
using System.Globalization;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Helpers for checking what was saved, and whether results will be worked out again.</summary>
    public abstract class SavingTestBase : UiTestBase
    {
        internal Event Ev { get; private set; } = null!;
        internal Distance Dist { get; private set; } = null!;

        internal void Seed(Action<Event>? change = null)
        {
            AddEvent(makeCurrent: true);
            Ev = Db.GetCurrentEvent()!;
            Ev.StartSeconds = 8 * 3600;
            Ev.FinishMaxOccurrences = 3;
            change?.Invoke(Ev);
            Db.UpdateEvent(Ev);
            Dist = AddDistance(Ev.Identifier);
        }

        /// <summary>Adds a read that's been scored, to see if it's put back to be scored again.</summary>
        internal void AddScoredRead()
        {
            Db.AddChipReads([new ChipRead(Ev.Identifier, TC.LOCATION_FINISH, "C1", new DateTime(2026, 6, 15, 9, 0, 0))]);
            ChipRead read = Db.GetChipReads(Ev.Identifier)[0];
            read.Status = TC.CHIPREAD_STATUS_USED;
            Db.UpdateChipRead(read);
        }

        internal bool Recalculated() => SavedDb.GetChipReads(Ev.Identifier)[0].Status == TC.CHIPREAD_STATUS_NONE;

        internal static T[] Items<T>(Control page, string list) => [.. Find<ItemsControl>(page, list).Items.OfType<T>()];

        internal string FilePath(string name) => Path.Combine(Path.GetDirectoryName(DbPath)!, name);

        internal void AddResult(Participant? person, int occurrence, int seconds, int status = TC.TIMERESULT_STATUS_PROCESSED, int place = 1, int segment = TC.SEGMENT_FINISH, string unknown = "")
        {
            Db.AddChipReads([new ChipRead(Ev.Identifier, TC.LOCATION_FINISH, $"X{occurrence}{unknown}{person?.Bib}", new DateTime(2026, 6, 15, 8, 0, 0).AddSeconds(seconds))]);
            int read = Db.GetChipReads(Ev.Identifier).Max(x => x.ReadId);
            Db.AddTimingResult(new TimeResult(Ev.Identifier, read, person?.EventSpecific.Identifier ?? TC.TIMERESULT_DUMMYPERSON, TC.LOCATION_FINISH, segment, occurrence, seconds, 0, unknown, seconds, 0, DateTime.Now, person?.Bib ?? "", status, "") { Place = place });
        }
    }

    /// <summary>Which results are uploaded after linking an event to a website.</summary>
    public class WebsiteLinkTests : SavingTestBase
    {
        private readonly FakeApiServer server = new() { Responder = _ => (System.Net.HttpStatusCode.OK, "{}") };
        private ApiObject api = null!;

        public override void Dispose()
        {
            server.Dispose();
            base.Dispose();
        }

        private void SeedUploaded()
        {
            Seed();
            Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS, server.Url, "a", "t", ""));
            api = Db.GetAllApi().Single(x => x.Url == server.Url);
            Link("race", "2026");
            AddResult(AddParticipant(Ev.Identifier, Dist, "1"), 1, 1000);
            List<TimeResult> results = Db.GetTimingResults(Ev.Identifier);
            results.ForEach(r => r.Uploaded = TC.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(results);
            Assert.Empty(Db.GetNonUploadedResults(Ev.Identifier));
        }

        private void Link(string slug, string year)
        {
            ApiWindow window = Show(ApiWindow.NewWindow(MainWindow, Db));
            window.GotoPage2(api);
            window.GotoPage3(slug);
            window.Finish(year);
            Assert.Equal($"{slug},{year}", Db.GetCurrentEvent()!.ApiEventId);
        }

        private void Unlink()
        {
            EditApiPage1 page = new(Show(EditApiWindow.NewWindow(MainWindow, Db)), Db);
            Host(page);
            Click(Find<Button>(page, "UnlinkButton"));
            Assert.Equal(Constants.ApiConstants.NULL_EVENT_ID, Db.GetCurrentEvent()!.ApiEventId);
        }

        [AvaloniaTheory]
        [InlineData("race", "2027")]
        [InlineData("other", "2026")]
        public void Linking_to_a_different_website_event_uploads_everything_again(string slug, string year)
        {
            SeedUploaded();
            Unlink();

            Link(slug, year);

            Assert.Single(Db.GetNonUploadedResults(Ev.Identifier));
            Assert.Single(SavedDb.GetNonUploadedResults(Ev.Identifier));
        }

        [AvaloniaFact]
        public void Linking_to_the_same_website_event_again_uploads_nothing()
        {
            SeedUploaded();
            Unlink();

            Link("race", "2026");

            Assert.Empty(Db.GetNonUploadedResults(Ev.Identifier));
        }
    }

    /// <summary>What pages save, and whether results are worked out again when a change affects them.</summary>
    public class PageSavingTests : SavingTestBase
    {
        private DistancePart OpenDistances(out DistancesPage page)
        {
            page = new DistancesPage(MainWindow, Db);
            Host(page);
            return Items<DistancePart>(page, "DistancesBox")[0];
        }

        private void LinkToWebsite(string url = "http://127.0.0.1:1/")
        {
            Ev.ApiId = Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, url, "Local", "token", ""));
            Ev.ApiEventId = "race,2026";
            Db.UpdateEvent(Ev);
        }

        // Adds someone the website has.
        private void AddUploadedPerson()
        {
            Participant person = AddParticipant(Ev.Identifier, Dist, "1");
            person.EventSpecific.MarkUploaded(person.EventSpecific.Version);
            Db.UpdateParticipant(person);
        }

        private void MarkUploaded()
        {
            List<TimeResult> results = Db.GetTimingResults(Ev.Identifier);
            results.ForEach(r => r.Uploaded = TC.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(results);
        }

        [AvaloniaTheory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void Renaming_a_distance_says_to_upload_its_participants_again(bool linked, bool uploaded, bool warns)
        {
            AllowDialogs();
            Seed();
            if (linked) LinkToWebsite();
            if (uploaded) AddUploadedPerson();
            else AddParticipant(Ev.Identifier, Dist, "1");
            string oldName = Dist.Name;
            DistancePart part = OpenDistances(out DistancesPage page);

            page.Closing();
            Assert.Empty(OpenDialogs());
            Find<TextBox>(part, "DistanceName").Text = "5 Mile";
            page.Closing();
            Pump();

            Assert.Equal(warns ? 1 : 0, OpenDialogs().Count);
            if (warns) Assert.Contains($"You renamed {oldName} to 5 Mile.", DialogText(OpenDialogs()[0]));
            Assert.Equal(1, MainWindow.NetworkUpdateResultsCalls);
        }

        [AvaloniaFact]
        public void Renaming_a_distance_then_removing_one_opens_a_single_box()
        {
            AllowDialogs();
            Seed();
            LinkToWebsite();
            AddUploadedPerson();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, "DistanceName").Text = "5 Mile";

            page.RemoveDistance(part.GetDistance());
            Pump();

            DialogBox rename = Assert.Single(OpenDialogs());
            Assert.Contains("to 5 Mile.", DialogText(rename));
            Answer(rename, true);
            Pump();
            Assert.Equal("Distance has participants, continue?", DialogText(Assert.Single(OpenDialogs())));
        }

        [AvaloniaTheory]
        [InlineData(false, false, true, false, false)]
        [InlineData(true, false, false, true, false)]
        [InlineData(false, true, true, false, true)]
        [InlineData(false, true, false, false, false)]
        [InlineData(true, true, true, true, true)]
        public void Renaming_a_distance_asks_first_when_registration_could_be_using_it(bool running, bool linked, bool uploaded, bool app, bool website)
        {
            AllowDialogs();
            Seed();
            if (linked) LinkToWebsite();
            if (uploaded) AddUploadedPerson();
            else AddParticipant(Ev.Identifier, Dist, "1");
            MainWindow.RegistrationRunning = running;
            string oldName = Dist.Name;
            OpenDistances(out DistancesPage page);
            Click(Find<Button>(page, "UpdateBtn"));
            Assert.Empty(OpenDialogs());
            Find<TextBox>(Items<DistancePart>(page, "DistancesBox")[0], "DistanceName").Text = "5 Mile";

            Click(Find<Button>(page, "UpdateBtn"));
            if (app || website)
            {
                Assert.Equal(oldName, SavedDb.GetDistances(Ev.Identifier)[0].Name);
                DialogBox box = Assert.Single(OpenDialogs());
                Assert.Equal((app, website), (DialogText(box).Contains("Registration is running"), DialogText(box).Contains($"Participants in {oldName} have been uploaded")));
                Answer(box, true);
                Pump();
            }

            Assert.Equal("5 Mile", SavedDb.GetDistances(Ev.Identifier)[0].Name);
            // What to do afterward was in the question, so it isn't said again.
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaTheory]
        [InlineData("update")]
        [InlineData("keys")]
        [InlineData("add")]
        [InlineData("linked")]
        [InlineData("remove")]
        [InlineData("copy")]
        [InlineData("leave")]
        public void Not_renaming_a_distance_changes_nothing_and_keeps_whats_typed(string action)
        {
            AllowDialogs();
            Seed();
            AddDistance(Ev.Identifier, "Zebra");
            MainWindow.RegistrationRunning = true;
            string[] names = [.. SavedDb.GetDistances(Ev.Identifier).Select(x => x.Name)];
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, "DistanceName").Text = "5 Mile";
            bool left = false;

            switch (action)
            {
                case "update": Click(Find<Button>(page, "UpdateBtn")); break;
                case "keys": page.KeyboardCtrlS(); break;
                case "add": page.KeyboardCtrlA(); break;
                case "linked": page.AddSubDistance(part.GetDistance()); break;
                case "remove": page.RemoveDistance(part.GetDistance()); break;
                case "copy": Find<ComboBox>(part, "CopyFromBox").SelectedIndex = 1; break;
                case "leave": Assert.False(page.ReadyToLeave(() => left = true)); break;
            }
            Pump();
            Answer(Assert.Single(OpenDialogs()), false);
            Pump();

            Assert.False(left);
            Assert.Equal(names, SavedDb.GetDistances(Ev.Identifier).Select(x => x.Name));
            Assert.Equal("5 Mile", Find<TextBox>(Items<DistancePart>(page, "DistancesBox")[0], "DistanceName").Text);
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Leaving_after_renaming_asks_only_when_it_would_be_saved(bool autoSave)
        {
            AllowDialogs();
            Seed();
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, autoSave ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
            LinkToWebsite();
            AddUploadedPerson();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, "DistanceName").Text = "5 Mile";
            bool left = false;

            Assert.Equal(!autoSave, page.ReadyToLeave(() =>
            {
                left = true;
                page.Closing();
            }));
            Assert.Equal(autoSave ? 1 : 0, OpenDialogs().Count);
            if (!autoSave) return;
            Answer(OpenDialogs()[0], true);
            Pump();

            Assert.True(left);
            Assert.Equal("5 Mile", SavedDb.GetDistances(Ev.Identifier)[0].Name);
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Removing_a_segment_saves_the_others_only_with_auto_save(bool autoSave)
        {
            Seed();
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, autoSave ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
            Db.AddSegments([
                new Segment(Ev.Identifier, Dist.Identifier, TC.LOCATION_FINISH, 1, 1, 1, Constants.Distances.MILES, "Keep", "", ""),
                new Segment(Ev.Identifier, Dist.Identifier, TC.LOCATION_FINISH, 2, 2, 2, Constants.Distances.MILES, "Gone", "", "")]);
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            SegmentPart Row(string name) => Items<SegmentPart>(page, "SegmentsBox").Single(x => x.MySegment.Name == name);
            Find<TextBox>(Row("Keep"), "SegName").Text = "Typed";

            page.RemoveSegment(Row("Gone").MySegment);
            Pump();

            Assert.Equal(autoSave ? "Typed" : "Keep", Assert.Single(SavedDb.GetSegments(Ev.Identifier)).Name);
            Assert.Equal("Typed", Find<TextBox>(Assert.Single(Items<SegmentPart>(page, "SegmentsBox")), "SegName").Text);
            Click(Find<Button>(page, "ResetBtn"));
            Assert.Equal(autoSave ? "Typed" : "Keep", Assert.Single(Items<SegmentPart>(page, "SegmentsBox")).MySegment.Name);
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Renaming_a_distance_clears_and_uploads_its_results_again(bool uploadSpecific)
        {
            using FakeApiServer server = new() { Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":0}""") };
            Seed(e => e.UploadSpecific = uploadSpecific);
            Dist.Upload = true;
            Db.UpdateDistance(Dist);
            string oldName = Dist.Name;
            LinkToWebsite(server.Url);
            Chronokeep.Timing.Rescore.WebsiteCleared(Ev.Identifier);
            Distance other = AddDistance(Ev.Identifier, "10K");
            AddResult(AddParticipant(Ev.Identifier, Dist, "1"), 1, 1000);
            AddResult(AddParticipant(Ev.Identifier, other, "2", first: "Other"), 1, 2000);
            MarkUploaded();
            OpenDistances(out DistancesPage page);
            DistancePart part = Items<DistancePart>(page, "DistancesBox").Single(x => x.GetDistance().Identifier == Dist.Identifier);

            Find<TextBox>(part, "DistanceName").Text = "5 Mile";
            page.Closing();

            // Saved, so it's still uploaded again after a restart.
            Assert.Equal("5 Mile", Assert.Single(SavedDb.GetNonUploadedResults(Ev.Identifier)).DistanceName);
            Assert.Empty(server.Requests);
            ApiObject api = Db.GetApi(Ev.ApiId)!;
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, api, ["race", "2026"], Db);
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, api, ["race", "2026"], Db);
            Assert.All(server.Requests, r => Assert.Equal("results/delete", r.Path));
            if (uploadSpecific)
            {
                Assert.Contains(server.Requests, r => r.Body.Contains($"\"{oldName}\""));
                Assert.Contains(server.Requests, r => r.Body.Contains("\"5 Mile\""));
            }
            else
            {
                Assert.Single(server.Requests);
            }
            Assert.Equal(2, Db.GetNonUploadedResults(Ev.Identifier).Count);
        }

        [AvaloniaFact]
        public async Task Renamed_results_stay_on_the_website_until_there_are_new_ones_to_upload()
        {
            using FakeApiServer server = new() { Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":0}""") };
            Seed();
            LinkToWebsite(server.Url);
            Chronokeep.Timing.Rescore.WebsiteCleared(Ev.Identifier);
            Participant person = AddParticipant(Ev.Identifier, Dist, "1");
            AddResult(person, 1, 1000);
            MarkUploaded();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, "DistanceName").Text = "5 Mile";
            Find<TextBox>(part, "StartOffset").Text = "00:00:10.000";
            page.Closing();
            ApiObject api = Db.GetApi(Ev.ApiId)!;

            // The results are waiting to be scored again.
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, api, ["race", "2026"], Db);
            Assert.Empty(server.Requests);

            AddResult(person, 1, 990);
            server.Responder = _ => (System.Net.HttpStatusCode.InternalServerError, """{"message":"down"}""");
            await Assert.ThrowsAnyAsync<Exception>(() => Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, api, ["race", "2026"], Db));
            server.Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":1}""");
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, api, ["race", "2026"], Db);
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, api, ["race", "2026"], Db);
            Assert.Equal(["results/delete", "results/delete"], server.Requests.Select(r => r.Path));
        }

        private async Task Recalculate()
        {
            TimingPage page = new(MainWindow, Db);
            Host(page);
            int calls = MainWindow.NotifyTimingWorkerCalls;
            Click(Find<Button>(page, "RecalculateButton"));
            await WaitUntil(() => MainWindow.NotifyTimingWorkerCalls > calls, because: "the recalculation to finish");
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Recalculate_clears_the_website_at_the_next_upload_if_it_cant_now(bool reachable)
        {
            AllowDialogs();
            using FakeApiServer server = new();
            server.Responder = _ => reachable
                ? (System.Net.HttpStatusCode.OK, """{"count":1}""")
                : (System.Net.HttpStatusCode.InternalServerError, """{"message":"down"}""");
            Seed();
            LinkToWebsite(server.Url);
            Chronokeep.Timing.Rescore.WebsiteCleared(Ev.Identifier);
            AddResult(AddParticipant(Ev.Identifier, Dist, "1"), 1, 1000);
            MarkUploaded();

            await Recalculate();
            Assert.Equal("results/delete", Assert.Single(server.Requests).Path);
            Assert.Empty(OpenDialogs());

            server.Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":1}""");
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, Db.GetApi(Ev.ApiId)!, ["race", "2026"], Db);
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, Db.GetApi(Ev.ApiId)!, ["race", "2026"], Db);
            Assert.Equal(reachable ? 1 : 2, server.Requests.Count);
        }

        [AvaloniaFact]
        public async Task Recalculate_clears_results_under_a_distances_old_name()
        {
            using FakeApiServer server = new() { Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":1}""") };
            Seed(e => e.UploadSpecific = true);
            Dist.Upload = true;
            Db.UpdateDistance(Dist);
            string oldName = Dist.Name;
            LinkToWebsite(server.Url);
            Chronokeep.Timing.Rescore.WebsiteCleared(Ev.Identifier);
            AddResult(AddParticipant(Ev.Identifier, Dist, "1"), 1, 1000);
            MarkUploaded();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, "DistanceName").Text = "5 Mile";
            page.Closing();

            await Recalculate();

            Assert.Contains(server.Requests, r => r.Path == "results/delete" && r.Body.Contains($"\"{oldName}\""));
            Assert.Contains(server.Requests, r => r.Path == "results/delete" && r.Body.Contains("\"5 Mile\""));
        }

        [AvaloniaTheory]
        [InlineData("Bridge", true)]
        [InlineData("Mile 2", false)]
        public async Task Renaming_a_location_clears_uploaded_results_at_the_next_upload(string name, bool clears)
        {
            using FakeApiServer server = new() { Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":1}""") };
            Seed();
            LinkToWebsite(server.Url);
            Chronokeep.Timing.Rescore.WebsiteCleared(Ev.Identifier);
            int location = Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "Mile 2"));
            Participant person = AddParticipant(Ev.Identifier, Dist, "1");
            AddResult(person, 1, 1000);
            Db.AddChipReads([new ChipRead(Ev.Identifier, location, "Y", new DateTime(2026, 6, 15, 8, 10, 0))]);
            int read = Db.GetChipReads(Ev.Identifier).Max(x => x.ReadId);
            Db.AddTimingResult(new TimeResult(Ev.Identifier, read, person.EventSpecific.Identifier, location, TC.SEGMENT_NONE, 1, 600, 0, "", 600, 0, DateTime.Now, "1", TC.TIMERESULT_STATUS_PROCESSED, ""));
            MarkUploaded();
            LocationsPage page = new(MainWindow, Db);
            Host(page);

            Find<TextBox>(Items<LocationPart>(page, "LocationsBox").Single(x => x.MyLocation.Identifier == location), "LocationName").Text = name;
            page.Closing();

            Assert.Empty(server.Requests);
            await Chronokeep.Timing.Rescore.ClearOutOfDate(Ev, Db.GetApi(Ev.ApiId)!, ["race", "2026"], Db);
            Assert.Equal(clears ? 1 : 0, server.Requests.Count);
            Assert.Equal(clears ? 2 : 0, Db.GetNonUploadedResults(Ev.Identifier).Count);
        }

        [AvaloniaTheory]
        [InlineData("reset")]
        [InlineData("leave")]
        [InlineData("save")]
        [InlineData("clear")]
        public void Copied_segments_replace_the_old_ones_only_when_saved(string action)
        {
            Seed();
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, Constants.Settings.SETTING_FALSE);
            Distance ten = AddDistance(Ev.Identifier, "10K");
            Db.AddSegments([
                new Segment(Ev.Identifier, Dist.Identifier, TC.LOCATION_FINISH, 1, 1, 1, Constants.Distances.MILES, "Old", "", ""),
                new Segment(Ev.Identifier, ten.Identifier, TC.LOCATION_FINISH, 1, 2, 2, Constants.Distances.MILES, "Copied", "", "")]);
            AddScoredRead();
            SegmentsPage page = new(MainWindow, Db);
            Host(page);

            page.CopyFromDistance(Dist.Identifier, ten.Identifier);
            Pump();
            if (action == "reset") Click(Find<Button>(page, "ResetBtn"));
            if (action == "save") Click(Find<Button>(page, "UpdateBtn"));
            if (action == "clear") page.ClearSegments(Dist.Identifier);
            page.Closing();

            string[] expected = action switch { "save" => ["Copied"], "clear" => [], _ => ["Old"] };
            Assert.Equal(expected, SavedDb.GetSegments(Ev.Identifier).Where(x => x.DistanceId == Dist.Identifier).Select(x => x.Name));
            Assert.Equal(action is "save" or "clear", Recalculated());
        }

        [AvaloniaTheory]
        [InlineData("  ", "5K", 1)]
        [InlineData(" 5 Mile ", "5 Mile", 0)]
        [InlineData(" 5K", "5K", 0)]
        public void A_distance_name_is_trimmed_and_cannot_be_blank(string typed, string saved, int messages)
        {
            AllowDialogs();
            Seed();
            Dist.Name = "5K";
            Db.UpdateDistance(Dist);
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, "DistanceName").Text = typed;

            page.Closing();
            Pump();

            Assert.Equal(saved, SavedDb.GetDistances(Ev.Identifier)[0].Name);
            Assert.Equal(messages, OpenDialogs().Count);
        }

        [AvaloniaTheory]
        [InlineData(" ", "Mile 2", 1)]
        [InlineData("finish", "Mile 2", 1)]
        [InlineData("Start/Finish", "Mile 2", 1)]
        [InlineData("DNF", "Mile 2", 1)]
        [InlineData(" Bridge ", "Bridge", 0)]
        public void A_location_name_cannot_be_blank_or_built_in(string typed, string saved, int messages)
        {
            AllowDialogs();
            Seed();
            int location = Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "Mile 2"));
            LocationsPage page = new(MainWindow, Db);
            Host(page);
            LocationPart part = Items<LocationPart>(page, "LocationsBox").Single(x => x.MyLocation.Identifier == location);
            Find<TextBox>(part, "LocationName").Text = typed;
            Find<TextBox>(part, "IgnoreWithin").Text = "00:03:00";

            page.Closing();
            Pump();

            TimingLocation now = SavedDb.GetTimingLocations(Ev.Identifier).Single();
            // Everything else on the row is still saved.
            Assert.Equal((saved, 180), (now.Name, now.IgnoreWithin));
            Assert.Equal(messages, OpenDialogs().Count);
        }

        [AvaloniaTheory]
        [InlineData(" New Name ", "New Name", 1)]
        [InlineData("  ", null, 0)]
        [InlineData(null, null, 0)]
        public void An_event_name_is_shown_on_the_web_pages_and_cannot_be_blank(string? typed, string? saved, int updates)
        {
            AllowDialogs();
            Seed();
            string oldName = Ev.Name;
            DashboardPage page = new(MainWindow, Db);
            Host(page);
            Click(Find<Button>(page, "EditButton"));
            // Null leaves what's there, which isn't a change.
            if (typed != null) Find<TextBox>(page, "EventNameTextBox").Text = typed;

            Click(Find<Button>(page, "EditButton"));
            Pump();

            Assert.Equal(saved ?? oldName, SavedDb.GetEvents()[0].Name);
            Assert.Equal(updates, MainWindow.NetworkUpdateResultsCalls);
            bool blank = typed != null && saved == null;
            Assert.Equal(blank ? 1 : 0, OpenDialogs().Count);
            // It's still being edited, so nothing else that was changed is lost.
            Assert.Equal(blank, Find<TextBox>(page, "EventNameTextBox").IsEnabled);
        }

        [AvaloniaFact]
        public void Copying_a_distance_copies_how_its_scored_to_its_linked_distances_too()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_MIXED);
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, Constants.Settings.SETTING_FALSE);
            Distance timed = AddDistance(Ev.Identifier, "6 Hour");
            timed.ScoringType = TC.EVENT_TYPE_TIME;
            Db.UpdateDistance(timed);
            Distance early = AddDistance(Ev.Identifier, "Early");
            early.LinkedDistance = Dist.Identifier;
            Db.UpdateDistance(early);
            OpenDistances(out DistancesPage page);
            DistancePart part = Items<DistancePart>(page, "DistancesBox").Single(x => x.GetDistance().Identifier == Dist.Identifier);
            ComboBox box = Find<ComboBox>(part, "CopyFromBox");

            box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(x => (string?)x.Tag == timed.Identifier.ToString());
            Pump();

            Assert.All(SavedDb.GetDistances(Ev.Identifier), x => Assert.Equal(TC.EVENT_TYPE_TIME, x.ScoringType));
        }

        [AvaloniaFact]
        public void Renaming_a_linked_distance_uploads_nothing_again()
        {
            Seed();
            LinkToWebsite();
            Distance early = AddDistance(Ev.Identifier, "Early");
            early.LinkedDistance = Dist.Identifier;
            early.Type = TC.DISTANCE_TYPE_EARLY;
            Db.UpdateDistance(early);
            AddResult(AddParticipant(Ev.Identifier, early, "1"), 1, 1000);
            MarkUploaded();
            OpenDistances(out DistancesPage page);

            Find<TextBox>(Items<DistancePart>(page, "DistancesBox")[1], "DistanceName").Text = "Early Birds";
            page.Closing();

            Assert.Equal("Early Birds", SavedDb.GetDistance(early.Identifier)!.Name);
            Assert.Empty(Db.GetNonUploadedResults(Ev.Identifier));
        }

        [AvaloniaFact]
        public void Distances_sharing_a_wave_with_different_starts_show_a_warning()
        {
            Seed();
            AddDistance(Ev.Identifier, "10K");
            OpenDistances(out DistancesPage page);
            DistancePart[] parts = Items<DistancePart>(page, "DistancesBox");
            TextBlock warning = Find<TextBlock>(page, "WaveWarning");
            Assert.False(warning.IsVisible);

            Find<TextBox>(parts[1], "StartOffset").Text = "00:30:00.000";
            Pump();
            Assert.True(warning.IsVisible);
            Assert.Contains("wave 1 ", warning.Text);

            Find<TextBox>(parts[1], "Wave").Text = "2";
            Pump();
            Assert.False(warning.IsVisible);

            // The same time before the start and after it are different starts.
            Find<TextBox>(parts[0], "StartOffset").Text = "00:30:00.000";
            Find<TextBox>(parts[1], "Wave").Text = "1";
            Pump();
            Assert.False(warning.IsVisible);
            Click(Find<Button>(parts[1], "WavePlus"));
            Assert.True(warning.IsVisible);
        }

        [AvaloniaFact]
        public void A_finish_occurrence_above_the_maximum_is_kept_and_warned_about()
        {
            Seed();
            Dist.FinishOccurrence = 3;
            Db.UpdateDistance(Dist);
            Ev.FinishMaxOccurrences = 2;
            Db.UpdateEvent(Ev);
            AddScoredRead();

            DistancePart part = OpenDistances(out DistancesPage page);
            TextBlock warning = Find<TextBlock>(page, "FinishWarning");
            Assert.True(warning.IsVisible);
            Assert.Contains($"{Dist.Name} (occurrence 3)", warning.Text);
            page.Closing();
            Assert.Equal(3, SavedDb.GetDistances(Ev.Identifier)[0].FinishOccurrence);
            Assert.False(Recalculated());

            Find<ComboBox>(part, "FinishOccurrence").SelectedIndex = 1;
            Assert.False(warning.IsVisible);
            page.Closing();
            Assert.Equal(2, SavedDb.GetDistances(Ev.Identifier)[0].FinishOccurrence);
        }

        private static readonly string[] EVERY_TYPE = ["Normal", "Early Start", "Late Start", "Drop", "Unofficial", "Virtual", "Not Ranked"];
        private static readonly string[] TIME_TYPES = ["Normal", "Drop", "Unofficial", "Virtual", "Not Ranked"];

        private static string[] TypesListed(DistancePart part) => [.. Find<ComboBox>(part, "TypeBox").Items.OfType<ComboBoxItem>().Select(x => (string)x.Content!)];

        private static string TypePicked(DistancePart part) => (string)((ComboBoxItem)Find<ComboBox>(part, "TypeBox").SelectedItem!).Content!;

        [AvaloniaTheory]
        [InlineData(TC.EVENT_TYPE_DISTANCE, "Early Start")]
        [InlineData(TC.EVENT_TYPE_TIME, "Unofficial")]
        public void A_new_linked_distance_only_lists_types_that_can_be_used(int eventType, string starts)
        {
            Seed(e => e.EventType = eventType);

            Click(Find<Button>(OpenDistances(out DistancesPage page), "AddSubButton"));

            DistancePart linked = Items<DistancePart>(page, "DistancesBox")[1];
            Assert.Equal(starts, TypePicked(linked));
            Assert.Equal(TC.EVENT_TYPE_TIME == eventType ? TIME_TYPES : EVERY_TYPE, TypesListed(linked));
            Assert.False(Find<TextBlock>(page, "TypeWarning").IsVisible);
        }

        [AvaloniaTheory]
        [InlineData(TC.DISTANCE_TYPE_EARLY, "Early Start")]
        [InlineData(TC.DISTANCE_TYPE_LATE, "Late Start")]
        public void A_time_based_early_or_late_start_is_kept_and_warned_about(int type, string name)
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_TIME);
            Db.AddDistance(new Distance("Others", Ev.Identifier) { LinkedDistance = Dist.Identifier, Type = type });
            int Saved() => SavedDb.GetDistances(Ev.Identifier).Single(d => d.Name == "Others").Type;
            OpenDistances(out DistancesPage page);
            DistancePart linked = Items<DistancePart>(page, "DistancesBox")[1];
            TextBlock warning = Find<TextBlock>(page, "TypeWarning");
            Assert.True(warning.IsVisible);
            Assert.Contains($"Others ({name})", warning.Text);
            page.Closing();
            Assert.Equal(type, Saved());

            ComboBox types = Find<ComboBox>(linked, "TypeBox");
            types.SelectedItem = types.Items.OfType<ComboBoxItem>().Single(x => (string)x.Content! == "Drop");

            Assert.False(warning.IsVisible);
            page.Closing();
            Assert.Equal(TC.DISTANCE_TYPE_DROP, Saved());
        }

        [AvaloniaFact]
        public void Types_follow_how_the_main_distance_is_scored_in_a_mixed_event()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_MIXED);
            Db.AddDistance(new Distance("Late", Ev.Identifier) { LinkedDistance = Dist.Identifier, Type = TC.DISTANCE_TYPE_LATE });
            Db.AddDistance(new Distance("Short", Ev.Identifier) { LinkedDistance = Dist.Identifier, Type = TC.DISTANCE_TYPE_DROP, Ranking = 1 });
            DistancePart main = OpenDistances(out DistancesPage page);
            DistancePart Linked(string name) => Items<DistancePart>(page, "DistancesBox").Single(x => x.GetDistance().Name == name);
            TextBlock warning = Find<TextBlock>(page, "TypeWarning");
            ComboBox scoring = Find<ComboBox>(main, "ScoringBox");
            Find<TextBox>(Linked("Short"), "Ranking").Text = "5";
            Assert.False(warning.IsVisible);
            Assert.Equal(EVERY_TYPE, TypesListed(Linked("Short")));

            scoring.SelectedIndex = 1;

            Assert.Equal(TIME_TYPES, TypesListed(Linked("Short")));
            Assert.Equal(["Normal", "Late Start", "Drop", "Unofficial", "Virtual", "Not Ranked"], TypesListed(Linked("Late")));
            Assert.Contains("Late (Late Start).", warning.Text);
            Assert.True(warning.IsVisible);

            scoring.SelectedIndex = 0;

            Assert.False(warning.IsVisible);
            Assert.All(["Short", "Late"], x => Assert.Equal(EVERY_TYPE, TypesListed(Linked(x))));
            Assert.Equal(("Drop", "Late Start", "5"), (TypePicked(Linked("Short")), TypePicked(Linked("Late")), Find<TextBox>(Linked("Short"), "Ranking").Text));
        }

        [AvaloniaFact]
        public void The_finish_occurrence_warning_is_only_for_distances_that_use_one()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_TIME);
            Dist.FinishOccurrence = 5;
            Db.UpdateDistance(Dist);

            OpenDistances(out DistancesPage page);

            Assert.False(Find<TextBlock>(page, "FinishWarning").IsVisible);
        }

        [AvaloniaTheory]
        [InlineData("StartOffset", "00:05:00.000")]
        [InlineData("DistanceBox", "6.2")]
        [InlineData("Ranking", "4")]
        public void Changing_a_distance_saves_it_and_recalculates(string control, string value)
        {
            Seed();
            AddScoredRead();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<TextBox>(part, control).Text = value;
            page.Closing();

            Distance saved = SavedDb.GetDistances(Ev.Identifier)[0];
            Assert.Equal(control == "StartOffset" ? 300 : 0, saved.StartOffsetSeconds);
            Assert.Equal(control == "DistanceBox" ? 6.2 : 3.1, saved.DistanceValue);
            Assert.Equal(control == "Ranking" ? 4 : 0, saved.Ranking);
            Assert.True(Recalculated());
        }

        [AvaloniaTheory]
        [InlineData("TypeBox", 4)]
        [InlineData("DistanceUnit", 2)]
        public void Changing_a_distances_type_or_unit_recalculates(string control, int index)
        {
            Seed();
            AddScoredRead();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<ComboBox>(part, control).SelectedIndex = index;
            page.Closing();

            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Changing_a_time_limit_recalculates()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_TIME);
            AddScoredRead();
            DistancePart part = OpenDistances(out DistancesPage page);
            Find<MaskedTextBox>(part, "TimeLimit").Text = "06:00:00";
            page.Closing();

            Assert.Equal(6 * 3600, SavedDb.GetDistances(Ev.Identifier)[0].EndSeconds);
            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Looking_at_the_distances_page_changes_nothing()
        {
            Seed();
            Dist.StartOffsetSeconds = -600;
            Dist.StartOffsetMilliseconds = -500;
            Db.UpdateDistance(Dist);
            Db.AddDistance(new Distance("Early", Ev.Identifier) { LinkedDistance = Dist.Identifier, Type = TC.DISTANCE_TYPE_EARLY, Upload = true });
            AddScoredRead();
            for (int i = 0; i < 2; i++)
            {
                DistancePart part = OpenDistances(out DistancesPage page);
                Assert.Equal("00:10:00.500", Find<MaskedTextBox>(part, "StartOffset").Text);
                page.Closing();
            }

            Distance saved = SavedDb.GetDistance(Dist.Identifier)!;
            Assert.Equal((-600, -500), (saved.StartOffsetSeconds, saved.StartOffsetMilliseconds));
            Assert.Equal([false, true], SavedDb.GetDistances(Ev.Identifier).OrderBy(x => x.Identifier).Select(x => x.Upload));
            Assert.False(Recalculated());
        }

        [AvaloniaFact]
        public void An_offset_of_less_than_a_second_before_the_start_keeps_its_sign()
        {
            Seed();
            Dist.StartOffsetMilliseconds = -500;
            Db.UpdateDistance(Dist);
            OpenDistances(out DistancesPage page);
            page.Closing();

            Assert.Equal(-500, SavedDb.GetDistance(Dist.Identifier)!.StartOffsetMilliseconds);
        }

        [AvaloniaFact]
        public void Distances_are_saved_the_same_on_a_computer_that_uses_decimal_commas()
        {
            Seed();
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                OpenDistances(out DistancesPage page);
                page.Closing();
                Db.AddSegment(new Segment(Ev.Identifier, Dist.Identifier, TC.LOCATION_FINISH, 1, 0, 1.5, 1, "S", "", ""));
                SegmentsPage segments = new(MainWindow, Db);
                Host(segments);
                segments.Closing();
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }

            Assert.Equal(3.1, SavedDb.GetDistances(Ev.Identifier)[0].DistanceValue);
            Assert.Equal(1.5, SavedDb.GetSegments(Ev.Identifier)[0].CumulativeDistance);
        }

        [AvaloniaFact]
        public void Changing_age_groups_saves_them_and_recalculates()
        {
            Seed();
            Db.AddAgeGroup(new AgeGroup(Ev.Identifier, -1, 0, 49));
            Db.AddAgeGroup(new AgeGroup(Ev.Identifier, -1, 50, 99));
            AddScoredRead();
            AgeGroupsPage page = new(MainWindow, Db);
            Host(page);
            AgeGroupPart[] parts = Items<AgeGroupPart>(page, "AgeGroupsBox");
            Find<TextBox>(parts[0], "EndAge").Text = "39";
            Find<TextBox>(parts[1], "StartAge").Text = "40";
            page.Closing();

            Assert.Equal([(0, 39), (40, 99)], SavedDb.GetAgeGroups(Ev.Identifier).Select(x => (x.StartAge, x.EndAge)).Order());
            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Changing_a_segment_saves_it_and_recalculates()
        {
            Seed();
            int location = Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "Mile 1"));
            Db.AddSegment(new Segment(Ev.Identifier, Dist.Identifier, location, 1, 0, 1, 1, "Old", "", ""));
            AddScoredRead();
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            SegmentPart part = Items<SegmentPart>(page, "SegmentsBox")[0];
            Find<TextBox>(part, "SegName").Text = "New";
            Find<TextBox>(part, "CumDistance").Text = "2.5";
            page.Closing();

            Segment saved = SavedDb.GetSegments(Ev.Identifier)[0];
            Assert.Equal(("New", 2.5), (saved.Name, saved.CumulativeDistance));
            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Changing_a_wave_recalculates()
        {
            Seed();
            AddScoredRead();
            WaveWindow window = Show(new WaveWindow(MainWindow, Db));
            Find<MaskedTextBox>(Items<WavePart>(window, "WaveList")[0], "StartOffset").Text = "00:07:30.000";
            Click(Find<Button>(window, "SetButton"));

            Assert.Equal(450, SavedDb.GetDistances(Ev.Identifier)[0].StartOffsetSeconds);
            Assert.True(Recalculated());
        }

        private DashboardPage EditEvent()
        {
            DashboardPage page = new(MainWindow, Db);
            Host(page);
            Click(Find<Button>(page, "EditButton"));
            return page;
        }

        [AvaloniaFact]
        public void Changing_the_ranking_recalculates()
        {
            Seed();
            AddScoredRead();
            DashboardPage page = EditEvent();
            ComboBox rank = Find<ComboBox>(page, "RankBox");
            rank.SelectedIndex = rank.SelectedIndex == 1 ? 0 : 1;
            Click(Find<Button>(page, "EditButton"));

            Assert.True(Recalculated());
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
        }

        [AvaloniaFact]
        public void Saving_an_event_without_changes_doesnt_recalculate()
        {
            Seed();
            AddScoredRead();
            DashboardPage page = EditEvent();
            Click(Find<Button>(page, "EditButton"));

            Assert.False(Recalculated());
        }

        [AvaloniaTheory]
        [InlineData("CommonAgeCheckBox")]
        [InlineData("CommonStartCheckBox")]
        public void Changing_how_an_event_is_set_up_recalculates(string box)
        {
            Seed();
            AddScoredRead();
            DashboardPage page = EditEvent();
            ToggleSwitch toggle = Find<ToggleSwitch>(page, box);
            toggle.IsChecked = toggle.IsChecked != true;
            Click(Find<Button>(page, "EditButton"));

            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Changing_the_event_type_recalculates()
        {
            Seed();
            AddScoredRead();
            DashboardPage page = EditEvent();
            Find<ComboBox>(page, "TypeBox").SelectedIndex = 1;
            Click(Find<Button>(page, "EditButton"));

            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Turning_off_common_age_groups_removes_them_but_keeps_award_groups()
        {
            Seed(e => e.CommonAgeGroups = true);
            Db.AddAgeGroup(new AgeGroup(Ev.Identifier, -1, 0, 99));
            Db.AddAgeGroup(new AgeGroup(Ev.Identifier, TC.AGEGROUPS_CUSTOM_DISTANCEID, 0, 12, "Kids"));
            Participant p = AddParticipant(Ev.Identifier, Dist, "5");
            Assert.NotEqual(TC.TIMERESULT_DUMMYAGEGROUP, p.EventSpecific.AgeGroupId);
            DashboardPage page = EditEvent();
            Find<ToggleSwitch>(page, "CommonAgeCheckBox").IsChecked = false;
            Click(Find<Button>(page, "EditButton"));

            Assert.Equal("Kids", Assert.Single(SavedDb.GetAgeGroups(Ev.Identifier)).CustomName);
            Assert.Equal(TC.TIMERESULT_DUMMYAGEGROUP, SavedDb.GetParticipants(Ev.Identifier)[0].EventSpecific.AgeGroupId);
        }

        [AvaloniaFact]
        public void Changing_the_date_recalculates_and_moves_people_to_the_right_age_group()
        {
            Seed(e => e.CommonAgeGroups = true);
            Db.AddAgeGroups([new AgeGroup(Ev.Identifier, -1, 0, 36), new AgeGroup(Ev.Identifier, -1, 37, 99)]);
            AddParticipant(Ev.Identifier, Dist, "5", birthday: "01/02/1990");
            AddScoredRead();
            int older = Db.GetAgeGroups(Ev.Identifier).Single(x => x.StartAge == 37).GroupId;
            Assert.NotEqual(older, SavedDb.GetParticipants(Ev.Identifier)[0].EventSpecific.AgeGroupId);
            DashboardPage page = EditEvent();
            Find<CalendarDatePicker>(page, "EventDatePicker").SelectedDate = new DateTime(2027, 6, 15);
            Click(Find<Button>(page, "EditButton"));

            Assert.Equal(older, SavedDb.GetParticipants(Ev.Identifier)[0].EventSpecific.AgeGroupId);
            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void Taking_a_bib_away_recalculates()
        {
            Seed();
            AddParticipant(Ev.Identifier, Dist, "5");
            AddScoredRead();
            ModifyParticipantWindow window = Show(ModifyParticipantWindow.NewWindow(MainWindow, Db, Db.GetParticipants(Ev.Identifier)[0]));
            Find<TextBox>(window, "BibBox").Text = "";
            Click(Find<Button>(window, "Add"));
            window.Close();

            Assert.Equal("", SavedDb.GetParticipants(Ev.Identifier)[0].Bib);
            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void A_birthday_isnt_kept_for_the_next_person_added()
        {
            Seed();
            ModifyParticipantWindow window = Show(ModifyParticipantWindow.NewWindow(MainWindow, Db));
            Find<TextBox>(window, "FirstBox").Text = "Ann";
            Find<CalendarDatePicker>(window, "BirthdayBox").SelectedDate = new DateTime(1990, 1, 2);
            Click(Find<Button>(window, "Add"));
            Find<TextBox>(window, "FirstBox").Text = "Bob";
            Click(Find<Button>(window, "Add"));

            Assert.NotEqual("", SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Ann").Birthdate);
            Assert.Equal("", SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Bob").Birthdate);
        }

        [AvaloniaFact]
        public async Task Removing_a_participant_recalculates()
        {
            Seed();
            AddParticipant(Ev.Identifier, Dist, "5");
            AddScoredRead();
            ParticipantsPage page = new(MainWindow, Db);
            Host(page);
            ColumnList list = Find<ColumnList>(page, "ParticipantsList");
            await WaitUntil(() => list.ItemsSource?.Cast<object>().Any() == true);
            list.SelectedItem = list.ItemsSource!.Cast<object>().First();
            Pump();
            Click(Find<Button>(page, "Remove"));

            Assert.Empty(SavedDb.GetParticipants(Ev.Identifier));
            Assert.True(Recalculated());
            Assert.Equal(1, MainWindow.NetworkClearResultsCalls);
            Assert.Equal(1, MainWindow.NotifyTimingWorkerCalls);
        }

        [AvaloniaFact]
        public void Clearing_the_start_time_recalculates()
        {
            Seed();
            AddScoredRead();
            TimingPage page = new(MainWindow, Db);
            Host(page);
            PressKey(Find<MaskedTextBox>(page, "StartTime"), PhysicalKey.Enter, RawInputModifiers.Control);

            Assert.Equal(-1, SavedDb.GetEvent(Ev.Identifier)!.StartSeconds);
            Assert.True(Recalculated());
        }

        [AvaloniaFact]
        public void A_saved_readers_port_is_kept()
        {
            Seed();
            Db.AddTimingSystem(new TimingSystem(1, "10.0.0.5", 2323, TC.LOCATION_FINISH, Constants.Readers.SYSTEM_RFID));
            MainWindow.ConnectedSystems.Add(Db.GetTimingSystems()[0]);
            TimingPage page = new(MainWindow, Db);
            Host(page);
            ReaderPart part = Items<ReaderPart>(page, "ReadersBox").Single(x => x.Reader.IpAddress == "10.0.0.5");
            Assert.Equal("2323", Find<TextBox>(part, "ReaderPort").Text);
            Find<TextBox>(part, "ReaderIp").Text = "10.0.0.6";
            page.Closing();

            TimingSystem saved = Assert.Single(SavedDb.GetTimingSystems());
            Assert.Equal(("10.0.0.6", 2323), (saved.IpAddress, saved.Port));
        }

        [AvaloniaFact]
        public void An_interval_of_60_is_kept()
        {
            Db.SetAppSetting(Constants.Settings.UPLOAD_INTERVAL, "60");
            Db.SetAppSetting(Constants.Settings.DOWNLOAD_INTERVAL, "60");
            SettingsPage page = new(MainWindow, Db);
            Host(page);
            page.Closing();

            Assert.Equal("60", SavedDb.GetAppSetting(Constants.Settings.UPLOAD_INTERVAL)!.Value);
            Assert.Equal("60", SavedDb.GetAppSetting(Constants.Settings.DOWNLOAD_INTERVAL)!.Value);
        }

        [AvaloniaFact]
        public void Each_clock_added_is_saved()
        {
            Seed();
            ClockControl window = Show(ClockControl.CreateWindow(MainWindow, Db));
            Click(Find<Button>(window, "AddButton"));
            Click(Find<Button>(window, "AddButton"));

            Assert.Equal(["New Clock", "New Clock 2"], SavedDb.GetClocks().Select(x => x.Name).Order());
            Assert.Equal(2, Items<ClockPart>(window, "ClockListView").Length);
        }

        [AvaloniaFact]
        public async Task An_api_that_matches_another_isnt_saved_and_says_so()
        {
            Seed();
            Db.AddApi(new ApiObject { Type = Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, Url = "https://a/", AuthToken = "1" });
            Db.AddApi(new ApiObject { Type = Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, Url = "https://b/", AuthToken = "2" });
            AllowDialogs();
            ApiPage page = new(MainWindow, Db);
            Host(page);
            ApiPart second = Items<ApiPart>(page, "ApiBox")[1];
            Find<TextBox>(second, "ApiUrl").Text = "https://a/";
            Find<TextBox>(second, "ApiToken").Text = "1";
            page.KeyboardCtrlS();

            await WaitForDialog("same URL and key");
            Assert.Equal(2, SavedDb.GetAllApi().Count);
        }

        [AvaloniaFact]
        public void New_event_opens_with_two_events_of_the_same_name()
        {
            AddEvent("Race", DateString(2026, 6, 15));
            AddEvent("Race", DateString(2026, 6, 22));

            NewEventWindow window = Show(NewEventWindow.NewWindow(MainWindow, Db));

            Assert.Equal(2, Find<AutoCompleteBox>(window, "OldEvent").ItemsSource!.Cast<string>().Distinct().Count());
        }

        [AvaloniaFact]
        public async Task The_race_start_is_saved_without_waiting_on_clocks()
        {
            Seed(e => e.StartSeconds = -1);
            using FakeApiServer slow = new() { Responder = _ => { Thread.Sleep(3000); return (System.Net.HttpStatusCode.OK, "{}"); } };
            Db.AddClock(new Chronoclock { Name = "A", Url = slow.Url.Replace("http://", "").TrimEnd('/'), Enabled = true });
            TimingPage page = new(MainWindow, Db);
            Host(page);

            Click(Find<Button>(page, "StartRace"));

            Assert.True(SavedDb.GetEvent(Ev.Identifier)!.StartSeconds >= 0);
            await WaitUntil(() => slow.Requests.Count > 0, because: "the clock to be started");
        }
    }
}
