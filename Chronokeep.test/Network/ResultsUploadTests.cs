using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Test.Database;
using Chronokeep.Timing.API;
using System.Net;
using System.Text.Json;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// Runs ApiController.UploadResults (what the upload loop calls) against a fake results API
    /// and checks what is sent and which results end up marked as uploaded.
    /// </summary>
    public class ResultsUploadTests : DatabaseTestBase
    {
        private readonly FakeApiServer server = new();
        private readonly ApiObject api;
        private Event theEvent = null!;
        private int nextBib = 1;

        public ResultsUploadTests()
        {
            api = new ApiObject(1, Constants.ApiConstants.CHRONOKEEP_RESULTS, server.Url, "Test", "token", "");
            Db.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, "XYZ");
            // By default the server accepts everything it's sent.
            server.Responder = Accept;
        }

        private static (HttpStatusCode, string) Accept(FakeApiServer.Request request) => request.Path == "courses/add"
            ? (HttpStatusCode.OK, "")
            : (HttpStatusCode.OK, $"{{\"count\":{SentCount(request)}}}");

        public override void Dispose()
        {
            server.Dispose();
            base.Dispose();
        }

        private static int SentCount(FakeApiServer.Request request)
            => JsonDocument.Parse(request.Body).RootElement.GetProperty("results").GetArrayLength();

        private void Setup(Action<Event>? configure = null)
        {
            theEvent = new Event { Name = "Race", Date = DateString(), StartSeconds = 8 * 3600, TimeZone = Chronokeep.Helpers.TimeZones.Computer, ApiId = api.Identifier, ApiEventId = "race,2026" };
            configure?.Invoke(theEvent);
            theEvent.Identifier = Db.AddEvent(theEvent);
            Db.UpdateEvent(theEvent);
            theEvent = Db.GetEvent(theEvent.Identifier)!;
        }

        private Distance Distance(string name, bool upload = true, int waveOffset = 0, string certification = "", int scoringType = TimingConstants.EVENT_TYPE_DISTANCE)
        {
            Distance d = new(name, theEvent.Identifier) { Upload = upload, StartOffsetSeconds = waveOffset, Certification = certification, ScoringType = scoringType };
            d.Identifier = Db.AddDistance(d);
            Db.UpdateDistance(d);
            return d;
        }

        /// <summary>Adds runners in a distance, each with a finish result.</summary>
        private void Finishers(Distance d, int count, int status = TimingConstants.TIMERESULT_STATUS_NONE)
        {
            for (int i = 0; i < count; i++)
            {
                string bib = (nextBib++).ToString();
                var p = AddParticipant(theEvent.Identifier, d, bib, first: $"Runner{bib}");
                Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier,
                    TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, 1500 + i, 0, TimeResult.BibToIdentifier(bib),
                    1500 + i, 0, DateTime.Now, bib, status, ""));
            }
        }

        private Task Upload() => ApiController.UploadResults(
            Db.GetNonUploadedResults(theEvent.Identifier), api, ["race", "2026"], Db, null, null, theEvent);

        // The distances go up before the results.
        private List<FakeApiServer.Request> ResultRequests() => [.. server.Requests.Where(r => r.Path == "results/add")];

        private List<string> SentBibs() => [.. ResultRequests().SelectMany(r =>
            JsonDocument.Parse(r.Body).RootElement.GetProperty("results").EnumerateArray().Select(x => x.GetProperty("bib").GetString()!))];

        [Fact]
        public async Task UploadsInBatchesOfTwenty_AndMarksEverythingUploaded()
        {
            Setup();
            Finishers(Distance("5K"), 45);

            await Upload();

            Assert.Equal([20, 20, 5], ResultRequests().Select(SentCount));
            Assert.Empty(Db.GetNonUploadedResults(theEvent.Identifier));
        }

        [Theory]
        [InlineData(5)]
        [InlineData(45)]
        public async Task LinkedToAnotherEventWhileUploading_KeepsResultsToUploadThere(int count)
        {
            Setup();
            Finishers(Distance("5K"), count);
            server.Responder = request =>
            {
                Event linked = Db.GetEvent(theEvent.Identifier)!;
                linked.ApiEventId = "other,2026";
                Db.UpdateEvent(linked);
                return Accept(request);
            };

            await Upload();

            Assert.Single(ResultRequests());
            Assert.Equal(count, Db.GetNonUploadedResults(theEvent.Identifier).Count);
        }

        /// <summary>Runs something once, after the first results arrive and before the website has answered.</summary>
        private void WhileUploading(Action action)
        {
            bool ran = false;
            server.Responder = request =>
            {
                if (!ran && request.Path == "results/add")
                {
                    ran = true;
                    action();
                }
                return Accept(request);
            };
        }

        [Theory]
        [InlineData(3)]
        [InlineData(25)]
        public async Task PlaceThatChangesWhileItsBeingSent_IsSentAgain(int count)
        {
            Setup();
            Finishers(Distance("5K"), count);
            Db.SetCurrentEvent(theEvent.Identifier);
            // The way the program runs: what's uploaded and what's scored are the same results.
            IdbInterface store = MemStore.MemStoreTestBase.CreateStore(Db);
            foreach (TimeResult result in store.GetTimingResults(theEvent.Identifier)) result.Place = int.Parse(result.Bib);
            WhileUploading(() =>
            {
                TimeResult first = store.GetTimingResults(theEvent.Identifier).Single(x => x.Bib == "1");
                Chronokeep.Timing.Routines.SavedPlaces places = new([first]);
                first.Place = 99;
                store.AddTimingResults(places.MarkChanged());
            });
            Task Send() => ApiController.UploadResults(store.GetNonUploadedResults(theEvent.Identifier), api, ["race", "2026"], store, null, null, theEvent);

            await Send();

            Assert.Equal(["1"], store.GetNonUploadedResults(theEvent.Identifier).Select(x => x.Bib));
            Assert.Equal(["1"], Db.GetNonUploadedResults(theEvent.Identifier).Select(x => x.Bib));
            await Send();
            Assert.Equal(99, JsonDocument.Parse(server.Requests.Last().Body).RootElement.GetProperty("results")[0].GetProperty("ranking").GetInt32());
            Assert.Empty(store.GetNonUploadedResults(theEvent.Identifier));
        }

        [Fact]
        public async Task ResultRemovedWhileItsBeingSent_IsKnownToBeOnTheWebsite()
        {
            Setup();
            Finishers(Distance("5K"), 3);
            Chronokeep.Timing.Rescore.WebsiteCleared(theEvent.Identifier);
            WhileUploading(() => Db.RemoveTimingResult(Db.GetTimingResults(theEvent.Identifier).Single(x => x.Bib == "1")));

            await Upload();

            Assert.True(Chronokeep.Timing.Rescore.HasGone(theEvent, Db));
            Assert.Empty(Db.GetNonUploadedResults(theEvent.Identifier));
        }

        private void MarkFinished(string bib)
        {
            Participant person = Db.GetParticipants(theEvent.Identifier).Single(x => x.Bib == bib);
            person.Status = TimingConstants.EVENTSPECIFIC_FINISHED;
            Db.UpdateParticipants([person]);
        }

        // The DNFs sent, with whose they are.
        private List<JsonElement> SentDnfs() => [.. ResultRequests().SelectMany(r => JsonDocument.Parse(r.Body).RootElement.GetProperty("results").EnumerateArray())
            .Where(x => x.GetProperty("type").GetInt32() == TimingConstants.API_TYPE_DNF)];

        [Fact]
        public async Task MarkedFinishedInATimeRace_SendsADnfWithTheirLaps()
        {
            Setup(e => e.EventType = TimingConstants.EVENT_TYPE_TIME);
            Finishers(Distance("12 Hour"), 2);
            Participant person = Db.GetParticipants(theEvent.Identifier).Single(x => x.Bib == "1");
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, person.EventSpecific.Identifier,
                TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 2, 3000, 0, TimeResult.BibToIdentifier("1"), 3000, 0, DateTime.Now, "1", TimingConstants.TIMERESULT_STATUS_NONE, ""));
            MarkFinished("1");

            await Upload();

            JsonElement dnf = Assert.Single(SentDnfs());
            Assert.Equal("1", dnf.GetProperty("bib").GetString());
            Assert.Equal("time", dnf.GetProperty("distance_type").GetString());
            Assert.False(dnf.GetProperty("finish").GetBoolean());
            // It doesn't replace a lap, which the website tells apart by location and occurrence.
            Assert.Equal(("DNF", 0), (dnf.GetProperty("location").GetString(), dnf.GetProperty("occurence").GetInt32()));
            Assert.Equal(4, SentBibs().Count);
            Assert.Empty(Db.GetNonUploadedResults(theEvent.Identifier));
        }

        [Fact]
        public async Task FinisherOfADistanceRace_HasNoDnfSent()
        {
            Setup();
            Finishers(Distance("5K"), 1);
            MarkFinished("1");

            await Upload();

            Assert.Empty(SentDnfs());
        }

        [Fact]
        public async Task MarkedFinishedWhileUploading_SendsTheDnfNextTime()
        {
            Setup(e => e.EventType = TimingConstants.EVENT_TYPE_TIME);
            Finishers(Distance("12 Hour"), 2);
            WhileUploading(() => MarkFinished("1"));

            await Upload();
            Assert.Empty(SentDnfs());
            await Upload();

            Assert.Equal("1", Assert.Single(SentDnfs()).GetProperty("bib").GetString());
            Assert.Empty(Db.GetNonUploadedResults(theEvent.Identifier));
        }

        [Fact]
        public async Task NoLongerMarkedFinished_LeavesSomethingToTakeDown()
        {
            Setup(e => e.EventType = TimingConstants.EVENT_TYPE_TIME);
            Finishers(Distance("12 Hour"), 1);
            Chronokeep.Timing.Rescore.WebsiteCleared(theEvent.Identifier);
            MarkFinished("1");
            await Upload();
            Assert.False(Chronokeep.Timing.Rescore.HasGone(theEvent, Db));

            Participant person = Db.GetParticipants(theEvent.Identifier).Single(x => x.Bib == "1");
            person.Status = TimingConstants.EVENTSPECIFIC_STARTED;
            Db.UpdateParticipants([person]);

            Assert.True(Chronokeep.Timing.Rescore.HasGone(theEvent, Db));
        }

        [Fact]
        public async Task NothingLeft_SendsNothing()
        {
            Setup();
            Finishers(Distance("5K"), 3);
            await Upload();
            server.Requests.Clear();

            await Upload();

            Assert.Empty(server.Requests);
        }

        [Fact]
        public async Task ServerError_StopsAndRetriesLater()
        {
            Setup();
            Finishers(Distance("5K"), 25);
            int calls = 0;
            server.Responder = request => request.Path == "results/add" && ++calls == 2
                ? (HttpStatusCode.InternalServerError, "{\"message\":\"boom\"}")
                : Accept(request);

            await Upload();

            Assert.Equal(5, Db.GetNonUploadedResults(theEvent.Identifier).Count);

            // The upload flag was released, so the next pass sends the rest.
            await Upload();
            Assert.Empty(Db.GetNonUploadedResults(theEvent.Identifier));
        }

        [Fact]
        public async Task PartialAcceptance_LeavesBatchForRetry()
        {
            Setup();
            Finishers(Distance("5K"), 3);
            server.Responder = _ => (HttpStatusCode.OK, "{\"count\":2}");

            await Upload();

            Assert.Equal(3, Db.GetNonUploadedResults(theEvent.Identifier).Count);
        }

        [Fact]
        public async Task UploadSpecificDistances_OnlySendsSelectedDistances()
        {
            Setup(e => e.UploadSpecific = true);
            Finishers(Distance("5K", upload: true), 3);
            Finishers(Distance("10K", upload: false), 2);

            await Upload();

            Assert.Equal(["1", "2", "3"], SentBibs().Order());
        }

        [Fact]
        public async Task UploadSpecificDistances_DoesNotResendForever()
        {
            Setup(e => e.UploadSpecific = true);
            Finishers(Distance("5K", upload: true), 3);
            Finishers(Distance("10K", upload: false), 2);

            await Upload();
            server.Requests.Clear();
            await Upload();

            Assert.Empty(SentBibs());
        }

        [Fact]
        public async Task SkippedDistance_IsUploadedOnceItIsSelected()
        {
            Setup(e => e.UploadSpecific = true);
            Finishers(Distance("5K", upload: true), 2);
            var tenK = Distance("10K", upload: false);
            Finishers(tenK, 2);
            await Upload();
            server.Requests.Clear();

            tenK.Upload = true;
            Db.UpdateDistance(tenK);
            await Upload();

            Assert.Equal(["3", "4"], SentBibs().Order());
            Assert.Empty(Db.GetNonUploadedResults(theEvent.Identifier));
        }

        [Fact]
        public async Task BatchWithNothingToSend_MakesNoRequest()
        {
            Setup(e => e.UploadSpecific = true);
            Finishers(Distance("10K", upload: false), 25);

            await Upload();

            Assert.Empty(ResultRequests());
        }

        [Fact]
        public async Task BackyardUltra_DoesNotSendDnfs_AndDoesNotResendForever()
        {
            Setup(e => e.EventType = TimingConstants.EVENT_TYPE_BACKYARD_ULTRA);
            var d = Distance("Backyard");
            Finishers(d, 2);
            Finishers(d, 1, TimingConstants.TIMERESULT_STATUS_DNF);

            await Upload();
            Assert.Equal(["1", "2"], SentBibs().Order());

            server.Requests.Clear();
            await Upload();
            Assert.Empty(SentBibs());
        }

        [Fact]
        public async Task LocalTime_UsesTheDistanceWaveStart()
        {
            Setup();
            Finishers(Distance("Wave 2", waveOffset: 600), 1);

            await Upload();

            var result = JsonDocument.Parse(Assert.Single(ResultRequests()).Body).RootElement.GetProperty("results")[0];
            DateTime expected = DateTime.Parse(theEvent.Date).AddSeconds(8 * 3600 + 600 + 1500);
            Assert.Equal(expected, DateTime.Parse(result.GetProperty("local_time").GetString()!));
            Assert.Equal("XYZ", result.GetProperty("person_id").GetString()!.Split('-')[1]);
        }
        private List<FakeApiServer.Request> DistanceRequests() => [.. server.Requests.Where(r => r.Path == "courses/add")];

        private static List<(string Name, string Certification)> SentDistances(FakeApiServer.Request request)
            => [.. JsonDocument.Parse(request.Body).RootElement.GetProperty("distances").EnumerateArray()
                .Select(x => (x.GetProperty("name").GetString()!, x.GetProperty("certification").GetString()!))];

        /// <summary>How each sent result says its distance is scored, by bib.</summary>
        private Dictionary<string, string> SentDistanceTypes() => server.Requests.Where(r => r.Path == "results/add")
            .SelectMany(r => JsonDocument.Parse(r.Body).RootElement.GetProperty("results").EnumerateArray())
            .ToDictionary(x => x.GetProperty("bib").GetString()!, x => x.GetProperty("distance_type").GetString()!);

        [Fact]
        public async Task Distances_go_up_before_the_first_results_and_only_once()
        {
            Setup();
            Finishers(Distance("5K", certification: "WA-1"), 1);
            Distance("Fun Run");

            await Upload();

            Assert.Equal("courses/add", server.Requests[0].Path);
            Assert.Equal([("5K", "WA-1"), ("Fun Run", "")], SentDistances(Assert.Single(DistanceRequests())));
            server.Requests.Clear();
            await CourseUpload.SendChanged(api, ["race", "2026"], Db, theEvent);
            Assert.Empty(DistanceRequests());
        }

        [Fact]
        public async Task Changed_distances_go_up_again()
        {
            Setup();
            var fiveK = Distance("5K", certification: "WA-1");
            Finishers(fiveK, 1);
            await Upload();
            server.Requests.Clear();

            fiveK.Certification = "WA-2";
            Db.UpdateDistance(fiveK);
            await CourseUpload.SendChanged(api, ["race", "2026"], Db, theEvent);

            Assert.Equal([("5K", "WA-2")], SentDistances(Assert.Single(DistanceRequests())));
        }

        [Fact]
        public async Task Each_result_in_a_mixed_event_says_how_its_distance_is_scored()
        {
            Setup(e => e.EventType = TimingConstants.EVENT_TYPE_MIXED);
            var hour = Distance("1 Hour", scoringType: TimingConstants.EVENT_TYPE_TIME);
            Distance early = new("1 Hour Early", theEvent.Identifier) { LinkedDistance = hour.Identifier, Ranking = 1, Upload = true };
            early.Identifier = Db.AddDistance(early);
            Db.UpdateDistance(early);
            Finishers(hour, 1);
            Finishers(Distance("5K"), 1);
            Finishers(early, 1);

            await Upload();

            Assert.Equal(new Dictionary<string, string> { ["1"] = "time", ["2"] = "distance", ["3"] = "time" }, SentDistanceTypes());
        }

        [Fact]
        public async Task Results_from_an_event_that_isnt_mixed_take_its_type()
        {
            Setup(e => e.EventType = TimingConstants.EVENT_TYPE_TIME);
            Finishers(Distance("6 Hour"), 2);

            await Upload();

            Assert.Equal(new Dictionary<string, string> { ["1"] = "time", ["2"] = "time" }, SentDistanceTypes());
        }

        [Fact]
        public async Task Distances_the_website_refuses_dont_stop_results_and_are_sent_again()
        {
            Setup();
            Finishers(Distance("5K", certification: "WA-1"), 2);
            server.Responder = request => request.Path == "courses/add"
                ? (HttpStatusCode.InternalServerError, "{\"message\":\"boom\"}")
                : Accept(request);

            await Upload();
            Assert.Equal(["1", "2"], SentBibs().Order());

            server.Responder = Accept;
            server.Requests.Clear();
            await CourseUpload.SendChanged(api, ["race", "2026"], Db, theEvent);
            Assert.Single(DistanceRequests());
        }

        [Fact]
        public async Task Deleting_distances_from_the_website_sends_them_again()
        {
            Setup();
            Finishers(Distance("5K", certification: "WA-1"), 1);
            await Upload();
            server.Requests.Clear();

            CourseUpload.Forget(api, ["race", "2026"]);
            await CourseUpload.SendChanged(api, ["race", "2026"], Db, theEvent);

            Assert.Single(DistanceRequests());
        }

        [Theory]
        [InlineData(10)]
        [InlineData(25)]
        public async Task A_result_the_website_refuses_is_left_out_so_the_rest_are_marked(int count)
        {
            Setup();
            Finishers(Distance("5K"), count);
            TimeResult result = Db.GetTimingResults(theEvent.Identifier).Single(x => x.Bib == "3");
            Db.RemoveTimingResult(result);
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, result.EventSpecificId, TimingConstants.LOCATION_FINISH,
                TimingConstants.SEGMENT_FINISH, -1, 1800, 0, TimeResult.BibToIdentifier("3"), 1800, 0, DateTime.Now, "3", TimingConstants.TIMERESULT_STATUS_NONE, ""));

            await Upload();

            Assert.DoesNotContain("3", SentBibs());
            Assert.Equal("3", Assert.Single(Db.GetNonUploadedResults(theEvent.Identifier)).Bib);
        }

        [Theory]
        [InlineData("1", "Finish", 0, 0, 0, "")]
        [InlineData("", "Finish", 5, 5, 1, "It doesn't have a bib.")]
        [InlineData("1", "", 5, 5, 1, "It doesn't have a location.")]
        [InlineData("1", "Finish", -5, 5, 1, "Its time is before the start.")]
        [InlineData("1", "Finish", 5, -5, 1, "Its time is before the start.")]
        [InlineData("1", "Finish", 5, 5, -1, "Its occurrence is less than 0.")]
        public void The_websites_rules_are_checked_before_sending(string bib, string location, int seconds, int chipSeconds, int occurrence, string expected)
        {
            Setup();
            Finishers(Distance("5K"), 1);
            ApiResult result = new(theEvent, Db.GetTimingResults(theEvent.Identifier).Single(), DateTime.Now, "XYZ")
            {
                Bib = bib,
                Location = location,
                Seconds = seconds,
                ChipSeconds = chipSeconds,
                Occurrence = occurrence,
            };

            Assert.Equal(expected, ApiController.Refused(result));
        }
    }
}
