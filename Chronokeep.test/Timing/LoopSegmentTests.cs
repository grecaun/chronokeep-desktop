using Chronokeep.Constants;
using Chronokeep.Objects;
using Chronokeep.Timing;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Loops: crossings per lap in a time based race, points on the course in a backyard ultra's hour, and loop segments,
    /// parts of the course run more than once with points inside them.
    /// </summary>
    public class LoopSegmentTests : RoutineTestBase
    {
        private const int DISTANCE = TimingConstants.EVENT_TYPE_DISTANCE;
        private const int TIME = TimingConstants.EVENT_TYPE_TIME;
        private const int BACKYARD = TimingConstants.EVENT_TYPE_BACKYARD_ULTRA;
        private const int FINISH = TimingConstants.LOCATION_FINISH;
        private const int Hour = 3600;

        private static int nextId = 1;

        private static Segment Point(int location, int occurrence, string name, double distance = 0, Segment? loop = null) =>
            new(nextId++, 1, -1, location, occurrence, 0, distance, Distances.MILES, name, "", "")
            {
                ParentId = loop?.Identifier ?? TimingConstants.SEGMENT_NO_PARENT,
            };

        private static Segment Loop(int location, int perLoop, int times, string name = "Loop", double start = 0, double length = 0) =>
            new(nextId++, 1, -1, location, perLoop, length, start, Distances.MILES, name, "", "")
            {
                Type = TimingConstants.SEGMENT_TYPE_LOOP,
                LoopCount = times,
            };

        private static List<(int, int)> Walk(CourseLayout layout, int location, int crossings) =>
            [.. Enumerable.Range(1, crossings).Select(i => layout.Locate(location, i)).Select(s => (s.SegmentId, s.Loop))];

        // ---- Where crossings fall ----

        [Fact]
        public void A_loop_first_finishes_on_its_occurrence_and_its_points_come_before()
        {
            Segment loop = Loop(FINISH, 2, 2);
            Segment half = Point(FINISH, 1, "Half", loop: loop);
            CourseLayout layout = new([loop, half], DISTANCE, 4);

            Assert.Equal([(half.Identifier, 1), (loop.Identifier, 1), (half.Identifier, 2), (loop.Identifier, 2)], Walk(layout, FINISH, 4));
            Assert.Empty(layout.Errors);
        }

        [Fact]
        public void A_segment_before_a_loop_pushes_the_loops_crossings_back()
        {
            Segment first = Point(FINISH, 1, "Out and back", 5);
            Segment loop = Loop(FINISH, 2, 1, start: 5);
            Segment half = Point(FINISH, 1, "Half", loop: loop);
            CourseLayout layout = new([first, loop, half], DISTANCE, 3);

            Assert.Equal([(first.Identifier, 0), (half.Identifier, 1), (loop.Identifier, 1)], Walk(layout, FINISH, 3));
        }

        [Fact]
        public void A_loops_points_at_another_reader_repeat_with_it()
        {
            Segment loop = Loop(FINISH, 1, 3, start: 5, length: 5);
            Segment aid = Point(7, 1, "Aid", 2, loop);
            CourseLayout layout = new([Point(FINISH, 1, "Out and back", 5), loop, aid], DISTANCE, 4);

            Assert.Equal([(aid.Identifier, 1), (aid.Identifier, 2), (aid.Identifier, 3), (TimingConstants.SEGMENT_NONE, 0)], Walk(layout, 7, 4));
            Assert.Equal([7.0, 12.0, 17.0], layout.Expand().Where(s => s.Identifier == aid.Identifier).Select(s => s.CumulativeDistance));
            Assert.Equal([10.0, 15.0, 20.0], layout.Expand().Where(s => s.Identifier == loop.Identifier).Select(s => s.CumulativeDistance));
            Assert.Equal([2, 3, 4], layout.Expand().Where(s => s.Identifier == loop.Identifier).Select(s => s.Occurrence));
        }

        [Fact]
        public void A_time_based_lap_can_cross_the_finish_more_than_once()
        {
            Segment half = Point(FINISH, 1, "Halfway");
            CourseLayout layout = new([half], TIME, 2);

            Assert.Equal([(half.Identifier, 1), (TimingConstants.SEGMENT_FINISH, 1), (half.Identifier, 2), (TimingConstants.SEGMENT_FINISH, 2)], Walk(layout, FINISH, 4));
        }

        [Fact]
        public void Points_away_from_the_finish_repeat_every_lap()
        {
            Segment first = Point(7, 1, "Aid out");
            Segment second = Point(7, 2, "Aid back");
            CourseLayout layout = new([first, second], TIME, 1);

            Assert.Equal([(first.Identifier, 1), (second.Identifier, 1), (first.Identifier, 2), (second.Identifier, 2)], Walk(layout, 7, 4));
            // Without segments, a reader is once a lap.
            Assert.Equal([(TimingConstants.SEGMENT_NONE, 1), (TimingConstants.SEGMENT_NONE, 2)], Walk(layout, 8, 2));
        }

        [Fact]
        public void A_time_based_race_can_start_with_a_bit_then_run_a_loop()
        {
            Segment first = Point(FINISH, 1, "Out and back", 5);
            Segment loop = Loop(FINISH, 1, 2, start: 5);
            CourseLayout layout = new([first, loop], TIME, 1);

            // Every crossing of the finish after the bit at the start is a lap, in the loop and after it.
            Assert.Equal([(first.Identifier, 0), (TimingConstants.SEGMENT_FINISH, 1), (TimingConstants.SEGMENT_FINISH, 2), (TimingConstants.SEGMENT_FINISH, 3)], Walk(layout, FINISH, 4));
            Assert.Empty(layout.Errors);
        }

        // ---- Errors and warnings ----

        [Fact]
        public void A_segment_on_one_of_a_loops_crossings_is_an_error()
        {
            Segment loop = Loop(FINISH, 1, 3, start: 5);
            CourseLayout layout = new([Point(FINISH, 1, "Out and back", 5), loop, Point(FINISH, 3, "Inside", 20)], DISTANCE, 4);

            Assert.Contains(layout.Errors, e => e.Contains("Inside") && e.Contains("2 to 4"));
        }

        [Fact]
        public void A_loop_needing_more_crossings_than_the_reader_allows_is_an_error()
        {
            CourseLayout layout = new([Loop(FINISH, 2, 3)], DISTANCE, 6, new Dictionary<int, int> { [FINISH] = 5 });

            Assert.Contains(layout.Errors, e => e.Contains("needs 6 crossings") && e.Contains("allows 5"));
        }

        [Fact]
        public void A_point_at_the_loops_reader_has_to_be_before_the_loop_finishes()
        {
            Segment loop = Loop(FINISH, 2, 1);
            CourseLayout layout = new([loop, Point(FINISH, 2, "Too late", loop: loop)], DISTANCE, 2);

            Assert.Contains(layout.Errors, e => e.Contains("Too late"));
        }

        [Theory]
        [InlineData(DISTANCE)]
        [InlineData(TIME)]
        public void A_loop_has_to_be_run_at_least_once(int scoringType)
        {
            Segment loop = Loop(FINISH, 1, 0);
            CourseLayout layout = new([loop], scoringType, 1);

            Assert.Contains(layout.Errors, e => e.Contains("at least once"));
            // If one is saved anyway, it isn't on any crossing.
            Assert.DoesNotContain(Walk(layout, FINISH, 3), spot => spot.Item1 == loop.Identifier);
            Assert.Empty(layout.Expand());
        }

        [Fact]
        public void Backyard_ultras_have_no_loop_segments_or_segments_at_the_finish()
        {
            CourseLayout layout = new([Loop(7, 1, 2), Point(FINISH, 1, "Finish point")], BACKYARD, 1);

            Assert.Equal(2, layout.Errors.Count);
        }

        [Fact]
        public void Loops_going_past_the_finish_warn()
        {
            CourseLayout layout = new([Loop(FINISH, 1, 5)], DISTANCE, 4);

            Assert.Contains(layout.Warnings, w => w.Contains("crossing 5") && w.Contains("finishes on crossing 4"));
        }

        [Fact]
        public void Loops_ending_before_the_finish_warn_differently()
        {
            CourseLayout layout = new([Loop(FINISH, 1, 3)], DISTANCE, 4);

            Assert.Contains(layout.Warnings, w => w.Contains("more course after the last segment"));
            Assert.Empty(new CourseLayout([Loop(FINISH, 1, 4, length: 5)], DISTANCE, 4).Warnings);
        }

        // ---- Scoring ----

        private int Location(string name, int max, int ignore = 60)
        {
            Db.AddTimingLocation(new TimingLocation(-1, TheEvent.Identifier, name, max, ignore));
            return Db.GetTimingLocations(TheEvent.Identifier).Single(l => l.Name == name).Identifier;
        }

        private Segment Save(Segment seg)
        {
            seg.EventId = TheEvent.Identifier;
            seg.DistanceId = Assert.Single(Db.GetDistances(TheEvent.Identifier)).Identifier;
            seg.Identifier = Db.AddSegment(seg);
            return seg;
        }

        private List<TimeResult> For(string bib) =>
            [.. Results().Where(r => r.Bib == bib && r.SegmentId != TimingConstants.SEGMENT_START).OrderBy(r => r.SystemTime)];

        private void Rescored(Action process)
        {
            List<string> scored = [.. Results().Select(r => $"{r.Bib} {r.LocationId} {r.Occurrence} {r.SegmentId} {r.Loop} {r.SegmentName} {r.Place}").Order()];
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            process();
            Assert.Equal(scored, [.. Results().Select(r => $"{r.Bib} {r.LocationId} {r.Occurrence} {r.SegmentId} {r.Loop} {r.SegmentName} {r.Place}").Order()]);
        }

        [Fact]
        public void A_loop_without_a_length_warns()
        {
            CourseLayout layout = new([Loop(FINISH, 1, 4)], DISTANCE, 4);

            Assert.Contains(layout.Warnings, w => w.Contains("doesn't say how long it is"));
        }

        // ---- Where loops start ----

        [Fact]
        public void A_segment_partway_through_a_loop_is_an_error_at_any_reader()
        {
            Segment first = Point(FINISH, 1, "Out and back", 5);
            Segment loop = Loop(FINISH, 1, 3, start: 5, length: 5);
            CourseLayout layout = new([first, loop, Point(7, 1, "Before", 2), Point(7, 2, "Inside", 12), Point(8, 1, "After", 22), Point(8, 2, "At the end", 20)], DISTANCE, 4);

            string error = Assert.Single(layout.Errors);
            Assert.Contains("Inside is 12 Miles into the course, partway through Loop, which goes from 5 to 20 Miles", error);
        }

        private static Dictionary<Segment, Segment?> Place(int finish, params Segment[] segments) =>
            CourseLayout.PlaceLoops(segments, DISTANCE, finish, new Dictionary<int, int> { [FINISH] = 50, [7] = 50 }, FINISH);

        [Fact]
        public void A_loop_starts_at_the_segment_before_the_crossings_nobody_has()
        {
            Segment first = Point(FINISH, 1, "Out and back", 5);
            Segment last = Point(FINISH, 5, "Last bit", 22);
            Segment loop = Loop(FINISH, 1, 3, length: 5);

            Assert.Same(first, Place(6, first, last, loop)[loop]);
            Assert.Equal(5, loop.CumulativeDistance);
            Assert.Empty(new CourseLayout([first, last, loop], DISTANCE, 6).Errors);

            // Nothing before it, so it's the start.
            Assert.Null(Place(3, loop)[loop]);
            Assert.Equal(0, loop.CumulativeDistance);

            // Crossings nobody named that aren't enough for the loop are skipped.
            Segment third = Point(FINISH, 3, "Third", 9);
            Assert.Same(third, Place(6, first, third, loop)[loop]);

            // Segments at other readers don't matter.
            Assert.Same(first, Place(4, first, loop, Point(7, 1, "Aid", 6))[loop]);
        }

        [Fact]
        public void A_loop_isnt_moved_past_the_finish_to_get_around_a_segment_partway_through_it()
        {
            Segment first = Point(FINISH, 1, "Out and back", 5);
            Segment inside = Point(FINISH, 3, "Inside", 12);
            Segment loop = Loop(FINISH, 1, 3, length: 5);

            Assert.Same(first, Place(4, first, inside, loop)[loop]);

            Assert.Contains(new CourseLayout([first, inside, loop], DISTANCE, 4).Errors, e => e.Contains("Inside is 12 Miles into the course, partway through Loop"));
        }

        [Fact]
        public void Loops_are_placed_one_after_another()
        {
            Segment first = Loop(FINISH, 1, 3, "Short", length: 5);
            Segment second = Loop(FINISH, 1, 2, "Long", length: 10);

            Dictionary<Segment, Segment?> starts = Place(5, second, first);

            Assert.Null(starts[first]);
            Assert.Same(first, starts[second]);
            Assert.Equal(15, second.CumulativeDistance);
        }

        [Fact]
        public void A_loop_from_the_start_line_takes_one_less_crossing()
        {
            (Segment loop, Segment @out) = FromTheStart();

            Assert.Null(Place(32, loop, @out, Point(FINISH, 32, "Last bit", 155))[loop]);
        }

        [Fact]
        public void A_loop_can_start_where_another_one_is_done_but_not_before_it()
        {
            Segment first = Loop(FINISH, 1, 3, "Short", length: 5);
            Segment second = Loop(FINISH, 1, 2, "Long", start: 15, length: 10);
            CourseLayout layout = new([first, second], DISTANCE, 5);

            Assert.Empty(layout.Errors);
            Assert.Equal([(first.Identifier, 3), (second.Identifier, 1)], Walk(layout, FINISH, 4).Skip(2));

            Assert.Contains(new CourseLayout([first, Loop(FINISH, 1, 2, "Long", start: 10, length: 10)], DISTANCE, 5).Errors,
                e => e.Contains("Long starts 10 Miles into the course, before Short is done at 15 Miles"));
            Assert.Contains(new CourseLayout([first, Loop(FINISH, 1, 2, "Long", length: 10)], DISTANCE, 5).Errors, e => e.Contains("before"));
        }

        [Fact]
        public void A_loop_starts_at_a_segment_in_another_unit()
        {
            Segment first = Point(FINISH, 1, "5K", 5);
            first.DistanceUnit = Distances.KILOMETERS;
            Segment loop = Loop(FINISH, 1, 2, length: 3);

            Place(3, first, loop);

            Assert.Equal(3.107, loop.CumulativeDistance, 3);
            CourseLayout layout = new([first, loop], DISTANCE, 3);
            Assert.Empty(layout.Errors);
            Assert.Equal([(first.Identifier, 0), (loop.Identifier, 1), (loop.Identifier, 2)], Walk(layout, FINISH, 3));
        }

        [Fact]
        public void A_segment_before_a_loop_without_a_distance_warns()
        {
            CourseLayout layout = new([Point(FINISH, 1, "Out and back"), Loop(FINISH, 1, 3, length: 5)], DISTANCE, 4);

            Assert.Contains(layout.Warnings, w => w.Contains("Out and back is before Loop but doesn't have a distance"));
            Assert.Empty(layout.Errors);
        }

        // ---- Loops that start at the start line ----

        // Sixteen loops from the start line: out through the start/finish, then back in.
        private static (Segment Loop, Segment Out) FromTheStart(double length = 9.4, double outAt = 0)
        {
            Segment loop = Loop(FINISH, 2, 16, length: length);
            return (loop, Point(FINISH, 1, "Out", outAt, loop));
        }

        [Fact]
        public void A_loop_from_the_start_line_leaves_from_the_start_the_first_time()
        {
            (Segment loop, Segment @out) = FromTheStart();
            CourseLayout layout = new([loop, @out], DISTANCE, 31, startReader: FINISH);

            Assert.True(layout.StartsAtStartLine(loop.Identifier));
            Assert.Equal([(loop.Identifier, 1), (@out.Identifier, 2), (loop.Identifier, 2)], Walk(layout, FINISH, 3));
            Assert.Equal((loop.Identifier, 16), (layout.Locate(FINISH, 31).SegmentId, layout.Locate(FINISH, 31).Loop));
            Assert.Empty(layout.Errors);
            Assert.Empty(layout.Warnings);
            // The first Out is the start, so it isn't written out.
            List<Segment> written = layout.Expand();
            Assert.Equal(31, written.Count);
            Assert.Equal(Enumerable.Range(1, 31), written.Select(s => s.Occurrence).Order());
            Assert.Equal([2, 3], written.Where(s => s.Identifier == @out.Identifier).Select(s => s.LoopNumber).Take(2));
            Assert.Equal(9.4, written.Single(s => s.Identifier == loop.Identifier && s.LoopNumber == 1).CumulativeDistance, 3);
        }

        [Fact]
        public void A_loop_without_a_length_never_starts_at_the_start_line()
        {
            (Segment loop, Segment @out) = FromTheStart(length: 0);
            CourseLayout layout = new([loop, @out], DISTANCE, 32, startReader: FINISH);

            Assert.False(layout.StartsAtStartLine(loop.Identifier));
            Assert.Equal([(@out.Identifier, 1), (loop.Identifier, 1)], Walk(layout, FINISH, 2));
        }

        [Fact]
        public void A_loop_starts_at_the_start_line_only_when_the_start_is_read_on_its_reader()
        {
            (Segment loop, Segment @out) = FromTheStart();

            Assert.False(new CourseLayout([loop, @out], DISTANCE, 32, startReader: TimingConstants.LOCATION_START).StartsAtStartLine(loop.Identifier));
            Assert.False(new CourseLayout([loop, @out], DISTANCE, 32).StartsAtStartLine(loop.Identifier));
        }

        [Fact]
        public void A_loop_with_a_point_partway_in_or_anything_before_it_doesnt_start_at_the_start_line()
        {
            (Segment loop, Segment partway) = FromTheStart(outAt: 0.5);
            Assert.False(new CourseLayout([loop, partway], DISTANCE, 32, startReader: FINISH).StartsAtStartLine(loop.Identifier));

            (Segment second, Segment @out) = FromTheStart();
            Segment first = Point(FINISH, 1, "Out and back");
            CourseLayout layout = new([first, second, @out], DISTANCE, 33, startReader: FINISH);
            Assert.False(layout.StartsAtStartLine(second.Identifier));
            Assert.Equal([(first.Identifier, 0), (@out.Identifier, 1), (second.Identifier, 1)], Walk(layout, FINISH, 3));
        }

        [Fact]
        public void A_distance_race_from_the_start_line_scores_each_loop()
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 10; });
            Distance d = AddRaceDistance("Loops", x => { x.FinishOccurrence = 5; x.DistanceValue = 30; x.DistanceUnit = Distances.MILES; });
            Segment loop = Save(Loop(FINISH, 2, 3, "Loop", 0, 10));
            Save(Point(FINISH, 1, "Out", 0, loop));
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            foreach (int t in new[] { 1000, 1300, 2000, 2300, 3000 })
            {
                ReadAt(Chip("1"), t);
            }

            ProcessDistance();

            Assert.Equal(["Loop 1", "Out 2", "Loop 2", "Out 3", "Finish"], For("1").Select(r => r.SegmentName));
            Rescored(ProcessDistance);
        }

        // A Pigtails Challenge style course: an out and back, then a loop through an aid station three times.
        private (Segment Loop, Segment Aid, int AidLocation) Pigtails()
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 4; });
            int aid = Location("Aid", 3);
            Distance d = AddRaceDistance("50K", x => { x.FinishOccurrence = 4; x.DistanceValue = 20; x.DistanceUnit = Distances.MILES; });
            Save(new Segment(TheEvent.Identifier, -1, FINISH, 1, 5, 5, Distances.MILES, "Out and back", "", ""));
            Segment loop = Save(Loop(FINISH, 1, 3, "Pigtail", 5, 5));
            Segment aidPoint = Save(Point(aid, 1, "Aid", 2, loop));
            AddRunner(d, "1");
            AddRunner(d, "2", first: "Second");
            return (loop, aidPoint, aid);
        }

        [Fact]
        public void A_distance_race_names_each_time_through_a_loop()
        {
            (Segment loop, Segment aidPoint, int aid) = Pigtails();
            ReadAt(Chip("1"), 5);
            foreach ((int t, int at) in new[] { (1000, FINISH), (1300, aid), (1600, FINISH), (1900, aid), (2200, FINISH), (2500, aid), (2800, FINISH) })
            {
                ReadAt(Chip("1"), t, at);
            }

            ProcessDistance();

            Assert.Equal(["Out and back", "Aid 1", "Pigtail 1", "Aid 2", "Pigtail 2", "Aid 3", "Finish"], For("1").Select(r => r.SegmentName));
            Assert.Equal([aidPoint.Identifier, loop.Identifier], For("1").Where(r => r.Loop == 2).Select(r => r.SegmentId));
            Rescored(ProcessDistance);
        }

        [Fact]
        public void A_missed_read_in_a_loop_is_caught_up()
        {
            (_, _, int aid) = Pigtails();
            ReadAt(Chip("1"), 5);
            // Not seen at the aid station on the second time through.
            foreach ((int t, int at) in new[] { (1000, FINISH), (1300, aid), (1600, FINISH), (2200, FINISH), (2500, aid), (2800, FINISH) })
            {
                ReadAt(Chip("1"), t, at);
            }

            ProcessDistance();

            Assert.Equal(["Out and back", "Aid 1", "Pigtail 1", "Pigtail 2", "Aid 3", "Finish"], For("1").Select(r => r.SegmentName));
        }

        [Fact]
        public void Each_time_through_a_loop_is_placed_on_its_own()
        {
            (_, Segment aidPoint, int aid) = Pigtails();
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("2"), 5);
            foreach ((string bib, int t, int at) in new[] { ("1", 1000, FINISH), ("2", 1050, FINISH), ("1", 1300, aid), ("2", 1400, aid), ("2", 1600, FINISH), ("1", 1700, FINISH), ("2", 1900, aid), ("1", 2000, aid) })
            {
                ReadAt(Chip(bib), t, at);
            }

            ProcessDistance();

            TimeResult Aid(string bib, int loop) => Assert.Single(For(bib), r => r.SegmentId == aidPoint.Identifier && r.Loop == loop);
            Assert.Equal((1, 2), (Aid("1", 1).Place, Aid("2", 1).Place));
            Assert.Equal((2, 1), (Aid("1", 2).Place, Aid("2", 2).Place));
        }

        [Fact]
        public void A_time_based_lap_crossing_the_finish_twice_counts_one_lap()
        {
            SetupEvent(TIME, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 10; e.FinishIgnoreWithin = 60; });
            Distance d = AddRaceDistance("Day", x => { x.EndSeconds = 86400; x.FinishOccurrence = 2; x.DistanceValue = 4; });
            Save(Point(FINISH, 1, "Halfway", 2));
            AddRunner(d, "1");
            AddRunner(d, "2", first: "Second");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("2"), 5);
            foreach (int t in new[] { 600, 1200, 1800, 2400 }) ReadAt(Chip("1"), t);
            foreach (int t in new[] { 700, 1300, 1900 }) ReadAt(Chip("2"), t);

            ProcessTime();

            Assert.Equal(["Halfway 1", "4 Miles - Lap 1", "Halfway 2", "8 Miles - Lap 2"], For("1").Select(r => r.SegmentName));
            Assert.Equal([1, 2], LapsFor("1").Select(r => r.Lap));
            Assert.Equal("0:20:00.000", LapsFor("1")[1].LapTime);
            // Two laps beats one, though the second runner crossed the finish three times.
            Assert.Equal((1, 2), (LapsFor("1")[1].Place, LapsFor("2")[0].Place));
            Rescored(ProcessTime);
        }

        [Fact]
        public void A_time_based_missed_read_is_pushed_to_the_next_lap()
        {
            SetupEvent(TIME, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 10; e.FinishIgnoreWithin = 60; });
            int aid = Location("Aid", 10);
            Distance d = AddRaceDistance("Day", x => { x.EndSeconds = 86400; x.DistanceValue = 4; });
            Save(Point(aid, 1, "Aid", 2));
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 600, aid);
            ReadAt(Chip("1"), 1200);
            // Missed at the aid station on the second lap.
            ReadAt(Chip("1"), 2400);
            ReadAt(Chip("1"), 3000, aid);

            ProcessTime();

            Assert.Equal([(1, 1), (3, 3)], For("1").Where(r => r.LocationId == aid).Select(r => (r.Occurrence, r.Loop)));

            // Seen at the aid station again without crossing the finish: the crossing count carries on from the one caught up to.
            ReadAt(Chip("1"), 4200, aid);
            ProcessTime();

            Assert.Equal([1, 3, 4], For("1").Where(r => r.LocationId == aid).Select(r => r.Occurrence));
        }

        [Fact]
        public void Points_in_a_backyard_hour_start_over_each_hour()
        {
            SetupEvent(BACKYARD);
            int aid = Location("Aid", 10);
            Distance d = AddRaceDistance("Backyard", x => x.DistanceValue = 4.167);
            Segment outbound = Save(Point(aid, 1, "Aid out"));
            Segment back = Save(Point(aid, 2, "Aid back"));
            AddRunner(d, "1");
            foreach (int hour in new[] { 0, 1 })
            {
                ReadAt(Chip("1"), (hour * Hour) + 5);
                ReadAt(Chip("1"), (hour * Hour) + 900, aid);
                ReadAt(Chip("1"), (hour * Hour) + 1800, aid);
                ReadAt(Chip("1"), (hour * Hour) + 2700);
            }

            ProcessBackyard();

            List<TimeResult> atAid = [.. For("1").Where(r => r.LocationId == aid)];
            Assert.Equal([outbound.Identifier, back.Identifier, outbound.Identifier, back.Identifier], atAid.Select(r => r.SegmentId));
            Assert.Equal(["Aid out 1", "Aid back 1", "Aid out 2", "Aid back 2"], atAid.Select(r => r.SegmentName));
        }

        [Fact]
        public void Races_without_loops_score_the_same()
        {
            SetupEvent(TIME, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 10; e.FinishIgnoreWithin = 60; });
            int aid = Location("Aid", 10);
            Distance d = AddRaceDistance("Day", x => { x.EndSeconds = 86400; x.DistanceValue = 4; });
            Save(Point(aid, 1, "Aid"));
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            foreach (int t in new[] { 600, 1800 }) ReadAt(Chip("1"), t, aid);
            foreach (int t in new[] { 1200, 2400 }) ReadAt(Chip("1"), t);

            ProcessTime();

            Assert.Equal(["Aid 1", "4 Miles - Lap 1", "Aid 2", "8 Miles - Lap 2"], For("1").Select(r => r.SegmentName));
            Assert.Equal([1, 2], LapsFor("1").Select(r => r.Occurrence));
        }
    }
}
