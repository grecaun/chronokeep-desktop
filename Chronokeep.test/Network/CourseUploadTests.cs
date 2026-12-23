using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronoKeepAPI;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing.API;
using Chronokeep.UI.MainPages;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using System.Net;
using System.Text.Json;
using Xunit;
using DistanceUnits = Chronokeep.Constants.Distances;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>Distances, segments and courses going to the website together.</summary>
    public class CourseUploadTests : UiTestBase
    {
        private static readonly string[] EVENT_IDS = ["race", "2026"];
        private readonly FakeApiServer server = new();
        private ApiObject api = null!;
        private Event theEvent = null!;
        private Distance marathon = null!;

        public override void Dispose()
        {
            server.Dispose();
            base.Dispose();
        }

        private void Setup()
        {
            api = new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "tok", "");
            api = new ApiObject(Db.AddApi(api), Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "tok", "");
            theEvent = AddEvent(makeCurrent: true);
            theEvent.ApiId = api.Identifier;
            theEvent.ApiEventId = "race,2026";
            Db.UpdateEvent(theEvent);
            marathon = new("Marathon", theEvent.Identifier) { DistanceValue = 26.2, DistanceUnit = DistanceUnits.MILES, Certification = " WA-1 " };
            marathon.Identifier = Db.AddDistance(marathon);
            Db.UpdateDistance(marathon);
            Distance fun = new("Fun Run", theEvent.Identifier) { DistanceValue = 1.5, DistanceUnit = DistanceUnits.KILOMETERS };
            fun.Identifier = Db.AddDistance(fun);
            Db.UpdateDistance(fun);
            int aid = Db.AddTimingLocation(new TimingLocation(theEvent.Identifier, "Aid 1"));
            Db.AddSegment(new Segment(theEvent.Identifier, marathon.Identifier, aid, 1, 7, 7, DistanceUnits.MILES, "Aid Station", "47.1,-122.5", ""));
            Db.AddSegment(new Segment(theEvent.Identifier, marathon.Identifier, aid, 2, 0, 0, DistanceUnits.MILES, "No distance", "", ""));
            Db.SaveCourse(new Course(theEvent.Identifier, marathon.Identifier, "<gpx>Ünï</gpx>"));
        }

        private AddCoursesRequest Sent() => JsonSerializer.Deserialize<AddCoursesRequest>(Assert.Single(server.Requests, r => r.Path == "courses/add").Body)!;

        /// <summary>Answers like a website from before courses.</summary>
        private static (HttpStatusCode, string) OldWebsite(FakeApiServer.Request request)
        {
            JsonElement body = JsonDocument.Parse(request.Body).RootElement;
            return request.Path switch
            {
                "distances/add" => (HttpStatusCode.OK, $"{{\"distances\":{body.GetProperty("distances").GetRawText()}}}"),
                "segments/add" => (HttpStatusCode.OK, $"{{\"segments\":{body.GetProperty("segments").GetRawText()}}}"),
                "distances/delete" or "segments/delete" => (HttpStatusCode.OK, "{\"count\":1}"),
                _ => (HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}"),
            };
        }

        [AvaloniaFact]
        public async Task Everything_goes_up_together()
        {
            Setup();

            Assert.True(await CourseUpload.Send(api, EVENT_IDS, Db, theEvent));

            Assert.Equal("Bearer tok", Assert.Single(server.Requests).Authorization);
            AddCoursesRequest sent = Sent();
            Assert.Equal(("race", "2026"), (sent.Slug, sent.Year));
            Assert.Equal([("Fun Run", "", 1.5, "km"), ("Marathon", "WA-1", 26.2, "mi")],
                sent.Distances.Select(d => (d.Name, d.Certification, d.DistanceValue, d.DistanceUnit)));
            Assert.Equal([("Fun Run", "Finish", "Finish", 1.5, "km"), ("Marathon", "Aid 1", "Aid Station", 7, "mi"), ("Marathon", "Finish", "Finish", 26.2, "mi")],
                sent.Segments.Select(s => (s.DistanceName, s.Location, s.Name, s.DistanceValue, s.DistanceUnit)).Order());
            Assert.Equal([("Marathon", "<gpx>Ünï</gpx>")], sent.Courses.Select(c => (c.DistanceName, c.Gpx)));
        }

        [AvaloniaFact]
        public async Task Each_time_through_a_loop_is_its_own_segment()
        {
            Setup();
            int loop = Db.AddSegment(new Segment(theEvent.Identifier, marathon.Identifier, TimingConstants.LOCATION_FINISH, 1, 3, 0, DistanceUnits.MILES, "Pigtail", "", "")
            {
                Type = TimingConstants.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            });

            // Working out what to send leaves the event's own segments alone, so it's the same every time.
            string first = JsonSerializer.Serialize(CourseUpload.ToSend(Db, theEvent, EVENT_IDS));
            Assert.Equal(first, JsonSerializer.Serialize(CourseUpload.ToSend(Db, theEvent, EVENT_IDS)));
            Assert.Contains("Pigtail 1", first);
            Assert.Contains("Pigtail 2", first);
            Assert.Equal("Pigtail", Db.GetSegments(theEvent.Identifier).Single(s => s.Identifier == loop).Name);
        }

        [AvaloniaFact]
        public void Everything_sent_has_a_name()
        {
            Setup();
            // The website refuses all of it if anything doesn't.
            Distance blank = new(" ", theEvent.Identifier) { DistanceValue = 2, DistanceUnit = DistanceUnits.MILES };
            blank.Identifier = Db.AddDistance(blank);
            Db.UpdateDistance(blank);
            Db.SaveCourse(new Course(theEvent.Identifier, blank.Identifier, "<gpx/>"));
            int unnamed = Db.AddTimingLocation(new TimingLocation(theEvent.Identifier, ""));
            Db.AddSegment(new Segment(theEvent.Identifier, marathon.Identifier, unnamed, 1, 9, 9, DistanceUnits.MILES, "", "", ""));

            AddCoursesRequest sending = CourseUpload.ToSend(Db, theEvent, EVENT_IDS);

            Assert.Equal(["Fun Run", "Marathon"], sending.Distances.Select(d => d.Name));
            Assert.Equal(["Marathon"], sending.Courses.Select(c => c.DistanceName));
            Assert.Contains(sending.Segments, s => s.DistanceValue == 9);
            Assert.All(sending.Segments, s => Assert.DoesNotContain("", new[] { s.DistanceName.Trim(), s.Name.Trim(), s.Location.Trim() }));
        }

        [AvaloniaFact]
        public async Task Only_changes_go_up_with_results()
        {
            Setup();
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            Assert.Single(server.Requests);

            Db.SaveCourse(new Course(theEvent.Identifier, marathon.Identifier, "<gpx>new</gpx>"));
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            Assert.Equal(2, server.Requests.Count);

            foreach (Segment seg in Db.GetSegments(theEvent.Identifier))
            {
                Db.RemoveSegment(seg);
            }
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            Assert.Equal(3, server.Requests.Count);
            Assert.DoesNotContain("Aid Station", server.Requests[2].Body);

            await CourseUpload.Delete(api, EVENT_IDS);
            Assert.Equal(("DELETE", "courses/delete"), (server.Requests[3].Method, server.Requests[3].Path));
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            Assert.Equal(5, server.Requests.Count);
        }

        [AvaloniaFact]
        public async Task Failed_uploads_are_tried_again()
        {
            Setup();
            server.Responder = _ => (HttpStatusCode.InternalServerError, "{\"message\":\"boom\"}");
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            server.Responder = null;
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            Assert.Equal(2, server.Requests.Count(r => r.Path == "courses/add"));
        }

        [AvaloniaFact]
        public async Task An_older_website_gets_distances_and_segments_separately()
        {
            Setup();
            server.Responder = OldWebsite;

            // It can't take the course, and says so.
            Assert.False(await CourseUpload.Send(api, EVENT_IDS, Db, theEvent));

            Assert.Equal(["courses/add", "distances/add", "segments/add"], server.Requests.Select(r => r.Path));
            JsonElement distance = Assert.Single(JsonDocument.Parse(server.Requests[1].Body).RootElement.GetProperty("distances").EnumerateArray());
            Assert.Equal("Marathon", distance.GetProperty("name").GetString());

            server.Requests.Clear();
            await CourseUpload.SendChanged(api, EVENT_IDS, Db, theEvent);
            Assert.Empty(server.Requests);

            await CourseUpload.Delete(api, EVENT_IDS);
            Assert.Equal(["courses/delete", "distances/delete", "segments/delete"], server.Requests.Select(r => r.Path));

            Db.RemoveCourse(marathon.Identifier);
            Assert.True(await CourseUpload.Send(api, EVENT_IDS, Db, theEvent));
        }

        [AvaloniaFact]
        public async Task A_missing_event_isnt_taken_for_an_older_website()
        {
            Setup();
            server.Responder = _ => (HttpStatusCode.NotFound, "{\"message\":\"Event/Year Not Found\"}");
            ApiException sending = await Assert.ThrowsAsync<ApiException>(() => CourseUpload.Send(api, EVENT_IDS, Db, theEvent));
            Assert.Equal("Event/Year Not Found", sending.Message);
            await Assert.ThrowsAsync<ApiException>(() => CourseUpload.Delete(api, EVENT_IDS));
            Assert.Equal(["courses/add", "courses/delete"], server.Requests.Select(r => r.Path));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Both_pages_upload_and_delete_everything(bool segments)
        {
            Setup();
            Control page = segments ? new SegmentsPage(MainWindow, Db) : new DistancesPage(MainWindow, Db);
            Host(page);
            Button upload = Find<Button>(page, "UploadButton");
            Button delete = Find<Button>(page, "DeleteButton");

            Click(upload);
            await WaitUntil(() => server.Requests.Count > 0 && ContentText(upload) == "Upload", because: "the upload to finish");
            AddCoursesRequest sent = Sent();
            Assert.Equal((2, 3, 1), (sent.Distances.Count, sent.Segments.Count, sent.Courses.Count));

            Click(delete);
            await WaitUntil(() => server.Requests.Count > 1 && ContentText(delete) == "Delete Uploaded", because: "the delete to finish");
            Assert.Equal("courses/delete", server.Requests[1].Path);
        }
    }
}
