using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Test.Agents;
using Chronokeep.Timing.API;
using Distances = Chronokeep.Constants.Distances;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// What each time through a loop is called in results, in what's sent to the website, and for AI agents. They have to
    /// match, since the website finds a result's place on the course by its name.
    /// </summary>
    public class LoopNameTests : AgentTestBase
    {
        private const int FINISH = TimingConstants.LOCATION_FINISH;

        private Distance distance = null!;

        // A race with a loop at the finish that has an aid station partway through it.
        private void Race(int times, int finishOccurrence, string name = "Half Marathon", int perLoop = 1)
        {
            SetupEvent(TimingConstants.EVENT_TYPE_DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 10; });
            int aid = AddLocation("Aid", 10);
            distance = AddRaceDistance("Marathon", x => { x.FinishOccurrence = finishOccurrence; x.DistanceValue = 13.1 * finishOccurrence / perLoop; x.DistanceUnit = Distances.MILES; });
            int loop = Db.AddSegment(new Segment(TheEvent.Identifier, distance.Identifier, FINISH, perLoop, 13.1, 0, Distances.MILES, name, "", "")
            {
                Type = TimingConstants.SEGMENT_TYPE_LOOP,
                LoopCount = times,
            });
            Db.AddSegment(new Segment(TheEvent.Identifier, distance.Identifier, aid, 1, 0, 6, Distances.MILES, "Aid", "", "") { ParentId = loop });
            AddRunner(distance, "1");
            ReadAt(Chip("1"), 5);
            for (int i = 1; i <= finishOccurrence; i++)
            {
                if (i <= times * perLoop && 0 == (i - 1) % perLoop) ReadAt(Chip("1"), (i * 1000) - 500, aid);
                ReadAt(Chip("1"), i * 1000);
            }
            ProcessDistance();
        }

        private List<string> ResultNames(string bib = "1") =>
            [.. Results().Where(r => r.Bib == bib && r.SegmentId != TimingConstants.SEGMENT_START).OrderBy(r => r.SystemTime).Select(r => r.SegmentName)];

        private List<string> SentNames() => [.. CourseUpload.ToSend(Db, TheEvent, ["race", "2026"]).Segments
            .Where(s => s.DistanceName == "Marathon").OrderBy(s => s.DistanceValue).Select(s => s.Name)];

        private List<string> AgentNames() => [.. Reader.Race(null).CourseOf(distance).Select(p => p.Name)];

        [Fact]
        public void The_first_time_through_a_loop_run_twice_to_the_finish_has_no_number()
        {
            Race(times: 2, finishOccurrence: 2);

            // The points in the loop are passed twice, so they still have numbers.
            List<string> expected = ["Aid 1", "Half Marathon", "Aid 2", "Finish"];
            Assert.Equal(expected, ResultNames());
            Assert.Equal(expected, AgentNames());
            // The last time through is the finish, so it isn't sent as well.
            Assert.Equal(expected, SentNames());
        }

        [Fact]
        public void A_loop_run_more_than_twice_has_numbers()
        {
            Race(times: 3, finishOccurrence: 3);

            List<string> expected = ["Aid 1", "Half Marathon 1", "Aid 2", "Half Marathon 2", "Aid 3", "Finish"];
            Assert.Equal(expected, ResultNames());
            Assert.Equal(expected, AgentNames());
            Assert.Equal(expected, SentNames());
        }

        [Fact]
        public void A_loop_run_twice_with_more_course_after_it_has_numbers()
        {
            Race(times: 2, finishOccurrence: 3);

            Assert.Equal(["Half Marathon 1", "Half Marathon 2", "Finish"], ResultNames().Where(x => !x.StartsWith("Aid")));
            Assert.Contains("Half Marathon 1", AgentNames());
            Assert.Equal(["Half Marathon 1", "Half Marathon 2", "Finish"], SentNames().Where(x => !x.StartsWith("Aid")));
        }

        [Fact]
        public void A_loop_that_crosses_the_finish_partway_through_still_has_no_number()
        {
            Race(times: 2, finishOccurrence: 4, perLoop: 2);

            Assert.Contains("Half Marathon", ResultNames());
            Assert.DoesNotContain("Half Marathon 1", ResultNames());
            Assert.Contains("Half Marathon", AgentNames());
            Assert.Contains("Half Marathon", SentNames());
        }

        [Fact]
        public void Someone_in_a_linked_distance_gets_the_same_names()
        {
            Race(times: 2, finishOccurrence: 2);
            Distance early = AddRaceDistance("Marathon Early", x => { x.LinkedDistance = distance.Identifier; x.Type = TimingConstants.DISTANCE_TYPE_EARLY; });
            AddRunner(early, "2", first: "Early");
            foreach (int t in new[] { 6, 1001, 2001 }) ReadAt(Chip("2"), t);
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            ProcessDistance();

            Assert.Equal(["Half Marathon", "Finish"], ResultNames("2"));
        }

        [Fact]
        public void A_loop_named_finish_keeps_its_number()
        {
            Race(times: 2, finishOccurrence: 2, name: "Finish");

            // Without it, both times through would look like the finish.
            Assert.Equal(["Aid 1", "Finish 1", "Aid 2", "Finish"], ResultNames());
            Assert.Contains("Finish 1", SentNames());
        }
    }
}
