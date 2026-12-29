using Chronokeep.Objects;
using Chronokeep.Timing;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Which crossings a segment made on the course map can be.</summary>
    public class NewSegmentsTests
    {
        private const int AID = 5;

        private static readonly Event theEvent = new("Race", 1, "01/01/2026") { CommonStartFinish = true, EventType = TC.EVENT_TYPE_DISTANCE };
        private static readonly Distance distance = new("50K", 1) { DistanceValue = 50, DistanceUnit = Constants.Distances.KILOMETERS, FinishOccurrence = 6 };

        private static NewSegments Make(int most = 4) => new(theEvent, distance, TC.EVENT_TYPE_DISTANCE,
            [new TimingLocation(TC.LOCATION_FINISH, 1, "Start/Finish", 5, 0), new TimingLocation(AID, 1, "Aid", most, 0)],
            new Dictionary<int, int> { [TC.LOCATION_FINISH] = 6, [AID] = most }, _ => { });

        private static Segment At(int id, int location, int occurrence, double along) =>
            new(id, 1, 1, location, occurrence, 0, along, Constants.Distances.KILOMETERS, $"Segment {id}", "", "");

        [Fact]
        public void Only_occurrences_nothing_else_has_are_offered_and_the_next_one_is_picked()
        {
            List<Segment> others = [At(1, AID, 1, 5), At(2, AID, 3, 30), At(3, TC.LOCATION_FINISH, 2, 20)];
            Segment added = At(-1, AID, 1, 10);
            List<int> free = Make().Free(others, added);
            Assert.Equal([2, 4], free);
            Assert.Equal(2, NewSegments.Suggest(others, added, free));
            added.CumulativeDistance = 40;
            Assert.Equal(4, NewSegments.Suggest(others, added, free));
            // Nothing's left after the last one, so an earlier one is all there is.
            Assert.Equal(2, NewSegments.Suggest(others, added, Make(3).Free(others, added)));
            Assert.Empty(Make(1).Free(others, added));
            Assert.Equal(0, NewSegments.Suggest(others, added, []));
        }

        [Fact]
        public void A_loops_crossings_arent_offered_outside_it()
        {
            // Out 5 km, then a 10 km loop run 3 times through the aid station, which is crossings 1 to 3 there.
            Segment loop = At(2, TC.LOCATION_FINISH, 1, 5);
            loop.Type = TC.SEGMENT_TYPE_LOOP;
            loop.LoopCount = 3;
            loop.SegmentDistance = 10;
            Segment aid = At(3, AID, 1, 5);
            aid.ParentId = 2;
            List<Segment> others = [At(1, TC.LOCATION_FINISH, 1, 5), loop, aid];

            Segment after = At(-1, AID, 1, 40);
            Assert.Equal([4], Make().Free(others, after));
            // In the loop, it's how many times it's been passed each time through.
            Segment inside = At(-1, AID, 1, 8);
            inside.ParentId = 2;
            Assert.DoesNotContain(1, Make(6).Free(others, inside));
            Assert.Contains(2, Make(6).Free(others, inside));
            // The loop starts at the first crossing of the finish, and that doesn't change.
            Assert.Equal(5, loop.CumulativeDistance);
        }
    }
}
