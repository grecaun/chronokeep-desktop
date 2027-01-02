using Chronokeep.Constants;
using Chronokeep.Objects;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Races where scoring reads as they came in didn't give what scoring them all at once does, found by <see cref="RandomRaceTests"/>.
    /// </summary>
    public class ScoringAsReadsArriveTests : RoutineTestBase
    {
        private const int Hour = 3600;

        private void SetupBackyard(bool common = true)
        {
            SetupEvent(TC.EVENT_TYPE_BACKYARD_ULTRA, e => { e.FinishMaxOccurrences = 100; e.CommonStartFinish = common; });
            Distance d = AddRaceDistance("Yard");
            AddRunner(d, "1");
            AddRunner(d, "2");
            foreach (string chip in (string[])["C1", "C2"])
            {
                ReadAt(chip, 5, common ? TC.LOCATION_FINISH : TC.LOCATION_START);
                ReadAt(chip, 3000);
            }
        }

        [Fact]
        public void The_last_dnf_in_a_backyard_ultra_gets_a_place()
        {
            SetupBackyard();
            ProcessBackyard();

            ManualAt("2", Hour + 600, TC.CHIPREAD_STATUS_DNF);
            ReadAt("C1", Hour + 5);
            ProcessBackyard();

            TimeResult dnf = Assert.Single(LapsFor("2"), x => x.IsDnf());
            Assert.True(dnf.Place > 0, $"Place was {dnf.Place}.");
        }

        [Fact]
        public void A_dnf_entered_for_someone_who_already_timed_out_is_not_a_second_one()
        {
            SetupBackyard(false);
            // Back for the third hour without finishing the second one.
            ReadAt("C1", Hour + 5, TC.LOCATION_START);
            ReadAt("C1", (2 * Hour) + 5, TC.LOCATION_START);
            ProcessBackyard();
            Assert.Single(LapsFor("1"), x => x.IsDnf());

            ManualAt("1", (3 * Hour) + 600, TC.CHIPREAD_STATUS_DNF);
            ReadAt("C1", (3 * Hour) + 900);
            ProcessBackyard();

            Assert.Single(LapsFor("1"), x => x.IsDnf());
        }

        [Fact]
        public void An_unknown_bibs_last_lap_gets_a_lap_time()
        {
            SetupEvent(TC.EVENT_TYPE_TIME, e => { e.FinishMaxOccurrences = 100; e.CommonStartFinish = true; });
            AddRaceDistance("6 Hour", d => d.EndSeconds = 6 * Hour);
            NobodysChip("X9");
            ReadAt("X9", 5);
            ReadAt("X9", 1000);
            ProcessTime();
            ReadAt("X9", 2000);
            ProcessTime();

            List<TimeResult> laps = [.. Results().Where(x => x.Bib == "X9" && x.SegmentId == TC.SEGMENT_FINISH).OrderBy(x => x.Occurrence)];
            Assert.Equal(2, laps.Count);
            Assert.All(laps, x => Assert.NotEqual("", x.LapTime));
        }

        [Fact]
        public void A_dnf_in_a_mixed_event_has_no_lap_time()
        {
            SetupEvent(TC.EVENT_TYPE_MIXED, e => { e.FinishMaxOccurrences = 100; e.CommonStartFinish = true; });
            AddRaceDistance("6 Hour", d => { d.EndSeconds = 6 * Hour; d.ScoringType = TC.EVENT_TYPE_TIME; });
            Distance marathon = AddRaceDistance("Marathon", d => d.ScoringType = TC.EVENT_TYPE_DISTANCE);
            AddRunner(marathon, "1");
            AddRunner(marathon, "2");
            ReadAt("C1", 5);
            ReadAt("C2", 5);
            ReadAt("C2", 900);
            ManualAt("1", 1000, TC.CHIPREAD_STATUS_DNF);
            ProcessMixed();

            TimeResult dnf = Assert.Single(Results(), x => x.IsDnf());
            Assert.Equal("", dnf.LapTime);
        }

        [Fact]
        public void Being_read_on_the_course_before_the_start_does_not_give_a_finish()
        {
            SetupEvent(TC.EVENT_TYPE_DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 5; e.StartWindow = 600; });
            TimingLocation aid = new(-1, TheEvent.Identifier, "Aid", 5, 0);
            aid.Identifier = Db.AddTimingLocation(aid);
            Distance d = AddRaceDistance("Two Laps", x => x.FinishOccurrence = 2);
            Db.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid.Identifier, 1, 1, 1, Distances.MILES, "Aid", "", ""));
            AddRunner(d, "1");
            void Reads()
            {
                ReadAt("C1", 5, aid.Identifier);
                ReadAt("C1", 60);
                ReadAt("C1", 2000);
            }
            Reads();
            ProcessDistance();

            Assert.DoesNotContain(Results(), x => x.SegmentId == TC.SEGMENT_FINISH);
        }

        [Fact]
        public void A_read_after_the_finish_of_someone_who_did_not_finish_is_not_a_result()
        {
            SetupEvent(TC.EVENT_TYPE_DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 10; });
            TimingLocation aid = new(-1, TheEvent.Identifier, "Aid", 5, 0);
            aid.Identifier = Db.AddTimingLocation(aid);
            Distance d = AddRaceDistance("Four Laps", x => x.FinishOccurrence = 4);
            Db.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid.Identifier, 1, 1, 1, Distances.MILES, "Aid", "", ""));
            AddRunner(d, "1");
            ReadAt("C1", 5);
            ReadAt("C1", 800, aid.Identifier);
            ReadAt("C1", 1500);
            ManualAt("1", 4000, TC.CHIPREAD_STATUS_DNF);
            ProcessDistance();
            List<string> Scored() => [.. Results().Select(x => $"{x.LocationId} {x.SegmentId} {x.Occurrence} {x.Time}").Order()];
            List<string> before = Scored();

            ReadAt("C1", 3000);
            ProcessDistance();

            Assert.Equal(before, Scored());
        }

        [Fact]
        public void An_unknown_bib_read_at_the_finish_right_after_starting_has_not_finished()
        {
            SetupEvent(TC.EVENT_TYPE_DISTANCE, e => { e.CommonStartFinish = false; e.FinishMaxOccurrences = 2; e.StartWindow = 300; e.FinishIgnoreWithin = 90; });
            AddRaceDistance();
            NobodysChip("X9");
            ReadAt("X9", 170, TC.LOCATION_START);
            ProcessDistance();
            ChipRead early = ReadAt("X9", 185);
            ProcessDistance();
            ChipRead finish = ReadAt("X9", 1500);
            ProcessDistance();

            Assert.Equal(TC.CHIPREAD_STATUS_WITHINIGN, ReadById(early.ReadId).Status);
            Assert.Equal(finish.ReadId, Assert.Single(Results(), x => x.LocationId == TC.LOCATION_FINISH).ReadId);
        }

        [Fact]
        public void A_backyard_loop_that_arrives_after_the_dnf_still_counts()
        {
            SetupBackyard();
            ReadAt("C1", Hour + 5);
            ManualAt("1", (2 * Hour) + 600, TC.CHIPREAD_STATUS_DNF);
            ProcessBackyard();
            Assert.Equal([1, 3], LapsFor("1").Select(x => x.Occurrence));

            // From a reader that was offline.
            ReadAt("C1", Hour + 3000);
            ProcessBackyard();

            List<TimeResult> laps = LapsFor("1");
            Assert.Equal([1, 3, 5], laps.Select(x => x.Occurrence));
            Assert.Equal([false, false, true], laps.Select(x => x.IsDnf()));
        }
    }
}
