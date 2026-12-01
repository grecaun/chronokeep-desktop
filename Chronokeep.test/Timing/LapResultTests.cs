using Chronokeep.Constants;
using Chronokeep.Objects;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Lap results worked out from what the real time based and backyard ultra routines score.</summary>
    public class LapResultTests : RoutineTestBase
    {
        private const int Hour = 3600;

        private Distance Setup(int type, RankingType ranking = RankingType.Clock, double lap = 2.5, int unit = Distances.MILES)
        {
            SetupEvent(type, e =>
            {
                e.CommonStartFinish = true;
                e.RankedBy = ranking;
                e.FinishMaxOccurrences = 50;
            });
            return AddRaceDistance("Laps", d =>
            {
                d.DistanceValue = lap;
                d.DistanceUnit = unit;
                d.EndSeconds = 48 * Hour;
            });
        }

        private List<LapResult> Get(Distance d) =>
            LapResult.GetResults(TheEvent, d, Db.GetParticipants(TheEvent.Identifier), Results());

        private LapResult For(Distance d, string bib) => Assert.Single(Get(d), r => r.Person.Bib == bib);

        private void Start(string bib) => ReadAt(Chip(bib), 5);

        private void Loop(string bib, int hour, int seconds)
        {
            ReadAt(Chip(bib), (hour * Hour) + 5);
            ReadAt(Chip(bib), (hour * Hour) + seconds);
        }

        [Fact]
        public void Time_counts_each_lap_once()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME);
            AddRunner(d, "1");
            Start("1");
            for (int lap = 1; lap <= 10; lap++) ReadAt(Chip("1"), lap * 1800);
            ProcessTime();

            LapResult result = For(d, "1");
            Assert.Equal((1, 10, "25"), (result.Place, result.Laps, result.CoveredString));
            Assert.Equal("5:00:00", result.RankedTime);
            Assert.Equal("12:00", result.Pace);
        }

        [Fact]
        public void Time_goes_past_a_day()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME);
            AddRunner(d, "1");
            Start("1");
            ReadAt(Chip("1"), (30 * Hour) + 65);
            ProcessTime();

            Assert.Equal("30:01:05", For(d, "1").RankedTime);
        }

        [Fact]
        public void Time_is_in_order_of_laps_then_time()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME);
            foreach (string bib in new[] { "1", "2", "3" })
            {
                AddRunner(d, bib, first: $"Runner{bib}");
                Start(bib);
            }
            ReadAt(Chip("1"), 600);
            ReadAt(Chip("2"), 1000);
            ReadAt(Chip("2"), 2000);
            ReadAt(Chip("3"), 900);
            ReadAt(Chip("3"), 1900);
            ProcessTime();

            Assert.Equal(["3", "2", "1"], Get(d).Select(r => r.Person.Bib));
            Assert.Equal([1, 2, 3], Get(d).Select(r => r.Place));
        }

        [Fact]
        public void Time_added_as_finished_keeps_their_laps()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME);
            AddRunner(d, "1");
            Start("1");
            ReadAt(Chip("1"), 1800);
            ReadAt(Chip("1"), 3600);
            ManualAt("1", 4000, TimingConstants.CHIPREAD_STATUS_DNF);
            ProcessTime();

            LapResult result = For(d, "1");
            Assert.Equal((1, 2), (result.Place, result.Laps));
        }

        [Fact]
        public void Started_without_a_lap_has_no_place_distance_or_time()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME);
            AddRunner(d, "1");
            Start("1");
            ProcessTime();

            LapResult result = For(d, "1");
            Assert.Equal((0, 0, "0", "0", ""), (result.Place, result.Laps, result.CoveredString, result.RankedTime, result.Pace));
            Assert.False(result.DidNotStart);
        }

        [Theory]
        [InlineData(TimingConstants.EVENT_TYPE_TIME)]
        [InlineData(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA)]
        public void Dns_is_kept_apart_from_dnf(int type)
        {
            Distance d = Setup(type);
            AddRunner(d, "1");
            ChipRead dns = ReadAt(Chip("1"), -60);
            dns.Status = TimingConstants.CHIPREAD_STATUS_DNS;
            Db.SetChipReadStatus(dns);
            AddRunner(d, "2", first: "Other");      // reads are only processed when there's one that hasn't been
            Start("2");
            if (TimingConstants.EVENT_TYPE_TIME == type) ProcessTime();
            else ProcessBackyard();

            LapResult result = For(d, "1");
            Assert.True(result.DidNotStart);
            Assert.Equal((0, 0), (result.Place, result.Laps));
        }

        [Fact]
        public void People_never_seen_or_removed_are_left_out()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME);
            AddRunner(d, "1", first: "Never");
            Participant removed = AddRunner(d, "2", first: "Removed");
            removed.EventSpecific.Removed = "removed_removed";
            Db.UpdateParticipant(removed);
            Start("2");
            ReadAt(Chip("2"), 1800);
            ProcessTime();

            Assert.Empty(Get(d));
        }

        [Fact]
        public void Backyard_counts_completed_loops_and_paces_without_the_rest()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA, lap: 4);
            AddRunner(d, "1");
            for (int hour = 0; hour < 3; hour++) Loop("1", hour, 2400);
            ProcessBackyard();

            LapResult result = For(d, "1");
            Assert.Equal((1, 3, "12"), (result.Place, result.Laps, result.CoveredString));
            Assert.Equal("2:40:00", result.RankedTime);     // elapsed, rest included
            Assert.Equal("10:00", result.Pace);             // 2 hours of running for 12 miles
        }

        [Fact]
        public void Backyard_cumulative_ranking_uses_the_cumulative_time()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA, RankingType.Chip, 4);
            AddRunner(d, "1");
            for (int hour = 0; hour < 3; hour++) Loop("1", hour, 2400);
            ProcessBackyard();

            Assert.Equal("2:00:00", For(d, "1").RankedTime);
        }

        [Fact]
        public void Backyard_gives_no_credit_for_the_loop_that_was_not_finished()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA, lap: 4);
            AddRunner(d, "1");
            for (int hour = 0; hour < 4; hour++) Loop("1", hour, 2400);
            ReadAt(Chip("1"), (4 * Hour) + 5);              // starts the fifth loop
            ReadAt(Chip("1"), (5 * Hour) + 5);              // back too late, so DNF
            ProcessBackyard();

            Assert.Contains(LapsFor("1"), r => r.IsDnf());
            LapResult result = For(d, "1");
            Assert.Equal((1, 4, "16"), (result.Place, result.Laps, result.CoveredString));
        }

        [Fact]
        public void Backyard_without_a_completed_loop_is_a_dnf()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), Hour + 5);
            ProcessBackyard();

            LapResult result = For(d, "1");
            Assert.Equal((0, 0, false), (result.Place, result.Laps, result.DidNotStart));
        }

        [Theory]
        [InlineData(1, Distances.MILES, "30:00")]
        [InlineData(1, Distances.KILOMETERS, "30:00")]
        [InlineData(1760, Distances.YARDS, "30:00")]
        [InlineData(5280, Distances.FEET, "30:00")]
        [InlineData(1000, Distances.METERS, "30:00")]
        [InlineData(1, Distances.UNKNOWN, "")]
        [InlineData(0, Distances.MILES, "")]
        public void Pace_is_per_mile_or_kilometer(double lap, int unit, string pace)
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_TIME, lap: lap, unit: unit);
            AddRunner(d, "1");
            Start("1");
            ReadAt(Chip("1"), 1800);
            ProcessTime();

            Assert.Equal(pace, For(d, "1").Pace);
        }

        [Fact]
        public void Distances_are_not_written_with_rounding_errors()
        {
            Distance d = Setup(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA, lap: 4.16667);
            AddRunner(d, "1");
            for (int hour = 0; hour < 24; hour++) Loop("1", hour, 2400);
            ProcessBackyard();

            Assert.Equal("100", For(d, "1").CoveredString);
        }
    }
}
