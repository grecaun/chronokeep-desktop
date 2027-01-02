using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Scoring fixes from the third look through the program.</summary>
    public class ThirdSweepScoringTests : RoutineTestBase
    {
        private const int Hour = 3600;

        [Theory]
        [InlineData(0)]
        [InlineData(Hour)]
        public void A_late_read_from_the_first_hour_of_a_backyard_ultra_is_scored(int interval)
        {
            SetupEvent(TC.EVENT_TYPE_BACKYARD_ULTRA);
            Distance d = AddRaceDistance("Backyard", x => x.StartOffsetSeconds = interval);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), Hour + 5);
            ReadAt(Chip("1"), Hour + 2500);
            ProcessBackyard();

            ReadAt(Chip("1"), 2400);

            Assert.True(Rescore.Needed(TheEvent, Db, BuildDictionary()));
        }

        [Fact]
        public void A_read_from_before_a_distances_start_still_doesnt_score_everyone_again()
        {
            SetupEvent();
            Distance d = AddRaceDistance("5K", x => x.StartOffsetSeconds = 600);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 2400);
            ProcessDistance();

            ReadAt(Chip("1"), 300);

            Assert.False(Rescore.Needed(TheEvent, Db, BuildDictionary()));
        }

        [Theory]
        [InlineData(1560, true)]
        [InlineData(1000, false)]
        public void A_late_distance_with_its_own_start_line_only_ignores_finishes_right_after_the_start(int finish, bool counts)
        {
            SetupEvent(configure: e => e.CommonStartFinish = false);
            Distance main = AddRaceDistance("5K");
            Distance late = AddRaceDistance("5K Late", x => { x.LinkedDistance = main.Identifier; x.Type = TC.DISTANCE_TYPE_LATE; x.Wave = 2; x.StartOffsetSeconds = 900; });
            AddRunner(late, "1");
            ReadAt(Chip("1"), 905, TC.LOCATION_START);
            ReadAt(Chip("1"), finish);

            ProcessDistance();

            List<TimeResult> finishes = [.. Results().Where(r => r.Finish)];
            Assert.Equal(counts ? 1 : 0, finishes.Count);
            if (counts) Assert.Equal((finish, finish - 905), ((int)finishes[0].Seconds, (int)finishes[0].ChipSeconds));
        }

        [Fact]
        public void Unknown_bibs_read_twice_at_the_start_each_keep_their_start()
        {
            SetupEvent(configure: e => e.CommonStartFinish = false);
            AddRaceDistance("5K");
            NobodysChip("U1");
            NobodysChip("U2");
            ReadAt("U1", 5, TC.LOCATION_START);
            ReadAt("U2", 6, TC.LOCATION_START);
            ReadAt("U1", 20, TC.LOCATION_START);
            ReadAt("U2", 21, TC.LOCATION_START);

            ProcessDistance();

            Assert.Equal([("Bib:U1", 20L), ("Bib:U2", 21L)],
                Results().Where(r => TC.SEGMENT_START == r.SegmentId).Select(r => (r.UnknownId, r.Seconds)).Order());
        }

        [Fact]
        public void Not_ranked_results_are_uploaded_once_theyre_worked_out()
        {
            SetupEvent();
            Distance main = AddRaceDistance("5K");
            Distance notRanked = AddRaceDistance("5K Walk", x => { x.LinkedDistance = main.Identifier; x.Type = TC.DISTANCE_TYPE_NOT_RANKED; });
            AddRunner(notRanked, "1");
            ReadAt(Chip("1"), 1500);
            ProcessDistance();

            TimeResult finish = Results().Single(r => r.Finish);
            Assert.True(finish.Place < 1);
            Assert.True(ApiController.IsReady(finish));

            finish.Status = TC.TIMERESULT_STATUS_NONE;
            Assert.False(ApiController.IsReady(finish));
        }

        [Fact]
        public void Results_still_waiting_for_a_place_arent_uploaded()
        {
            SetupEvent();
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1500);
            ProcessDistance();
            TimeResult finish = Results().Single(r => r.Finish);
            Assert.True(ApiController.IsReady(finish));

            finish.Place = TC.TIMERESULT_DUMMYPLACE;

            Assert.False(ApiController.IsReady(finish));
        }
        [Theory]
        [InlineData(TC.EVENT_TYPE_DISTANCE, TC.EVENT_TYPE_DISTANCE)]
        [InlineData(TC.EVENT_TYPE_TIME, TC.EVENT_TYPE_TIME)]
        [InlineData(TC.EVENT_TYPE_MIXED, TC.EVENT_TYPE_DISTANCE)]
        [InlineData(TC.EVENT_TYPE_MIXED, TC.EVENT_TYPE_TIME)]
        public void The_local_time_of_a_late_start_is_when_they_were_read(int type, int scoringType)
        {
            SetupEvent(type, e => { e.FinishMaxOccurrences = 10; e.CommonStartFinish = true; });
            void Scored(Distance d)
            {
                d.ScoringType = scoringType;
                d.EndSeconds = 6 * 3600;
            }
            Distance main = AddRaceDistance("Main", Scored);
            Distance late = AddRaceDistance("Late", x => { Scored(x); x.LinkedDistance = main.Identifier; x.Type = TC.DISTANCE_TYPE_LATE; x.Wave = 2; x.StartOffsetSeconds = 900; });
            AddRunner(late, "1");
            ReadAt(Chip("1"), 905);
            ReadAt(Chip("1"), 3600);
            Action process = type switch { TC.EVENT_TYPE_DISTANCE => ProcessDistance, TC.EVENT_TYPE_TIME => ProcessTime, _ => ProcessMixed };

            process();

            TimeResult finish = Assert.Single(Results(), r => r.Finish);
            DateTime start = Chronokeep.Timing.API.ApiController.GetStartTimes(TheEvent, Db.GetDistances(TheEvent.Identifier), DateTime.SpecifyKind(Gun, DateTimeKind.Local))["Late"];
            Assert.Equal(Gun.AddSeconds(3600), DateTime.Parse(new Chronokeep.Objects.ChronokeepAPI.ApiResult(TheEvent, finish, start, "").LocalTime));
        }

    }
}
