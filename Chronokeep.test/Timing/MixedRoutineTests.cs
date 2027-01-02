using Chronokeep.Objects;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>A mixed event: a 5K scored by distance run alongside a one-hour race scored by laps.</summary>
    public class MixedRoutineTests : RoutineTestBase
    {
        private const int OneHour = 3600;

        private (Chronokeep.Objects.Distance FiveK, Chronokeep.Objects.Distance Hour) Setup()
        {
            SetupEvent(TimingConstants.EVENT_TYPE_MIXED);
            var fiveK = AddRaceDistance("5K");
            var hour = AddRaceDistance("1 Hour", x => { x.EndSeconds = OneHour; x.DistanceValue = 1.0; x.ScoringType = TimingConstants.EVENT_TYPE_TIME; });
            return (fiveK, hour);
        }

        [Fact]
        public void Each_distance_is_scored_its_own_way()
        {
            var (fiveK, hour) = Setup();
            AddRunner(fiveK, "1");
            AddRunner(hour, "2");
            ReadAt(Chip("1"), 1500);
            ReadAt(Chip("1"), 1700);
            ReadAt(Chip("2"), 600);
            ReadAt(Chip("2"), 1200);
            ReadAt(Chip("2"), 1800);

            ProcessMixed();

            var finish = FinishFor("1");
            Assert.Equal(1, finish.Place);
            Assert.Equal("0:25:00.000", finish.Time);
            var laps = LapsFor("2");
            Assert.Equal([1, 2, 3], laps.Select(l => l.Occurrence));
            Assert.Equal(["0:10:00.000", "0:10:00.000", "0:10:00.000"], laps.Select(l => l.LapTime));
            Assert.All(laps, l => Assert.True(l.Place > 0));
        }

        [Fact]
        public void A_linked_distance_is_scored_like_the_distance_its_linked_to()
        {
            var (_, hour) = Setup();
            var early = AddRaceDistance("1 Hour Early", x => { x.LinkedDistance = hour.Identifier; x.Ranking = 1; });
            AddRunner(early, "3");
            ReadAt(Chip("3"), 600);
            ReadAt(Chip("3"), 1200);

            ProcessMixed();

            Assert.Equal([1, 2], LapsFor("3").Select(l => l.Occurrence));
        }

        [Fact]
        public void An_unknown_bib_is_scored_once_as_distance_based()
        {
            Setup();
            NobodysChip("NOBODY");
            ReadAt("NOBODY", 1500);

            ProcessMixed();

            var result = Assert.Single(Results());
            Assert.Equal(TimeResult.BibToIdentifier("NOBODY"), result.UnknownId);
        }

        [Fact]
        public void Every_distance_takes_the_events_type_when_it_isnt_mixed()
        {
            SetupEvent(TimingConstants.EVENT_TYPE_TIME);
            var hour = AddRaceDistance("1 Hour", x => x.ScoringType = TimingConstants.EVENT_TYPE_DISTANCE);

            Assert.Equal(TimingConstants.EVENT_TYPE_TIME, TheEvent.ScoringType(hour));
        }
    }
}
