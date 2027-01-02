using Chronokeep.Maps;
using Chronokeep.Objects;
using MapControl;
using System.Text.Json;
using Constant = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>What an event says about its time zone, course maps and the website.</summary>
    public class EventStatusTests : AgentTestBase
    {
        private JsonElement Website() => Read(Tools.GetEvent()).GetProperty("website");

        private void Link()
        {
            TheEvent.ApiId = Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, "http://localhost/", "Local", "tok", ""));
            TheEvent.ApiEventId = "secret-slug,2026";
            Db.UpdateEvent(TheEvent);
        }

        [Fact]
        public void An_event_has_its_time_zone()
        {
            SetupEvent(configure: e => e.TimeZone = "America/Denver");

            Assert.Equal("America/Denver", Read(Tools.GetEvent()).GetProperty("time_zone").GetString());
        }

        [Fact]
        public void An_event_without_a_website_says_so()
        {
            SetupEvent();

            Assert.False(Website().GetProperty("linked").GetBoolean());
        }

        [Fact]
        public void Results_are_uploaded_waiting_or_not_going_and_say_why()
        {
            SetupEvent();
            Distance d = AddRaceDistance(configure: x => x.Upload = true), dash = AddRaceDistance("Dash");
            TheEvent.UploadSpecific = true;
            Link();
            foreach ((string bib, double finish) in new[] { ("1", 1500.0), ("2", 1600) })
            {
                AddRunner(d, bib);
                Run(bib, finish);
            }
            AddRunner(dash, "3");
            Run("3", 300);
            ProcessDistance();
            TimeResult sent = FinishFor("1");
            sent.Uploaded = Constant.TIMERESULT_UPLOADED_TRUE;
            Db.SetUploadedTimingResults([sent]);

            string answer = Tools.GetEvent();
            JsonElement website = Read(answer).GetProperty("website"), results = website.GetProperty("results");

            Assert.DoesNotContain("secret-slug", answer);
            Assert.True(website.GetProperty("linked").GetBoolean());
            Assert.Equal((1, 3), (results.GetProperty("uploaded").GetInt32(), results.GetProperty("waiting").GetInt32()));
            JsonElement staying = Assert.Single(results.GetProperty("not_uploading").EnumerateArray());
            Assert.Equal(("Its distance is set to not be uploaded.", 2), (staying.GetProperty("why").GetString(), staying.GetProperty("count").GetInt32()));
            Assert.Equal("3", Assert.Single(staying.GetProperty("bibs").EnumerateArray()).GetString());
            // People go up on their own.
            Assert.Equal((0, 3), (website.GetProperty("people").GetProperty("uploaded").GetInt32(), website.GetProperty("people").GetProperty("never_uploaded").GetInt32()));
        }

        [Fact]
        public void A_course_map_lists_what_is_on_it_and_says_when_it_is_behind()
        {
            SetupEvent();
            Distance d = AddRaceDistance(configure: x => x.DistanceValue = 2);
            int mile = AddLocation("Mile");
            CourseFile file = new() { Name = "5K" };
            // About two miles north.
            file.Track.AddRange([new Location(40, -100), new Location(40.0289, -100)]);
            AddSegment(d, mile, "First Mile", 1);
            string drawn = CourseSegments.Fit(TheEvent, d, Db.GetSegments(TheEvent.Identifier), Db.GetTimingLocations(TheEvent.Identifier), file.ToGpx()).Gpx;
            Db.SaveCourse(new Course(TheEvent.Identifier, d.Identifier, drawn));

            JsonElement Map() => Assert.Single(Read(Tools.GetEvent()).GetProperty("distances").EnumerateArray()).GetProperty("map");

            Assert.Equal("First Mile", Assert.Single(Map().GetProperty("segments").EnumerateArray()).GetProperty("name").GetString());
            Assert.False(Map().TryGetProperty("problems", out _));

            AddSegment(d, mile, "Later", 1.5, 2);
            Assert.Contains("doesn't have the segments", Assert.Single(Map().GetProperty("problems").EnumerateArray()).GetString());
        }
    }
}
