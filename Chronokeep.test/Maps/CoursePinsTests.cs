using Chronokeep.Maps;
using Chronokeep.Objects;
using MapControl;

namespace Chronokeep.Test.Maps
{
    /// <summary>Segments on a course, on free lines so no roads are needed.</summary>
    public class CoursePinsTests
    {
        private static Location At(double x, double y) => CourseRouteTests.At(x, y);

        private static double Meters(Location a, Location b) => RoadNetwork.Haversine(a, b);

        private static Segment Seg(string name, double distance = 0, int occurrence = 1, int unit = Constants.Distances.METERS) =>
            new(1, 1, Constants.Timing.LOCATION_FINISH, occurrence, 0, distance, unit, name, "", "");

        private static async Task<CourseRoute> Route(double official, Segment[] segments, params Location[] points)
        {
            CourseRoute route = new(new RoadNetwork(new MapTestData().Data()), official);
            route.Pins.Pins.AddRange(segments.Select(x => new CoursePin(x)));
            foreach (Location point in points)
            {
                await route.Add(point, false, null);
            }
            return route;
        }

        private static readonly double ACROSS = Meters(At(0, 1000), At(2000, 1000));

        [Fact]
        public async Task A_segment_with_a_distance_is_where_it_falls_on_the_fitted_line_and_isnt_changed()
        {
            // The line is 5% short of the official distance.
            double official = ACROSS / 0.95;
            CourseRoute route = await Route(official, [Seg("Half", official / 2), Seg("New", 0, 2), Seg("Too far", official * 2, 3)], At(0, 1000), At(2000, 1000));

            Assert.True(route.Pins.Fitted);
            Assert.True(Meters(At(1000, 1000), route.Pins.Spot(route.Pins.Pins[0])!) < 1);
            Assert.Null(route.Pins.Spot(route.Pins.Pins[1]));
            Assert.Null(route.Pins.Spot(route.Pins.Pins[2]));
            Assert.Equal(official / 2, route.Pins.SegmentDistance(route.Pins.Pins[0]));
            Assert.Empty(route.ToFile("").Pins);
        }

        [Fact]
        public async Task An_unfinished_line_is_measured_as_its_drawn()
        {
            CourseRoute route = await Route(ACROSS * 3, [Seg("A")], At(0, 1000), At(2000, 1000));
            route.ChangePins(pins => pins.Drag(pins.Pins[0], At(1000, 1010)));

            Assert.False(route.Pins.Fitted);
            Assert.Equal(ACROSS / 2, route.Pins.Distance(route.Pins.Pins[0])!.Value, 0.5);
            Assert.Equal(Math.Round(ACROSS / 2), route.Pins.SegmentDistance(route.Pins.Pins[0]));
        }

        [Fact]
        public async Task An_out_and_back_has_two_distances_at_each_spot_and_a_pin_keeps_its_own()
        {
            CourseRoute route = await Route(0, [Seg("Out"), Seg("Back", 0, 2)], At(0, 1000), At(2000, 1000), At(0, 1000));

            List<double> passes = route.Pins.Passes(At(500, 1000));
            Assert.Equal(2, passes.Count);
            Assert.Equal(ACROSS * 0.25, passes[0], 0.5);
            Assert.Equal(ACROSS * 1.75, passes[1], 0.5);

            route.ChangePins(pins => pins.Put(pins.Pins[0], passes[0]));
            route.ChangePins(pins => pins.Put(pins.Pins[1], passes[1]));
            route.Pins.Drag(route.Pins.Pins[1], At(1000, 1000));
            Assert.Equal(ACROSS * 1.5, route.Pins.Distance(route.Pins.Pins[1])!.Value, 0.5);

            // Which time past it is survives saving.
            CourseRoute again = await Route(0, [Seg("Out"), Seg("Back", 0, 2)]);
            again.Load(CourseFile.FromGpx(route.ToFile("").ToGpx()));
            Assert.Equal(ACROSS * 0.25, again.Pins.Distance(again.Pins.Pins[0])!.Value, 0.5);
            Assert.Equal(ACROSS * 1.5, again.Pins.Distance(again.Pins.Pins[1])!.Value, 0.5);
        }

        [Fact]
        public async Task A_pin_stays_at_its_place_when_the_course_before_it_gets_longer_and_undo_puts_everything_back()
        {
            CourseRoute route = await Route(0, [Seg("A")], At(0, 1000), At(1000, 1000), At(2000, 1000), At(0, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], ACROSS * 0.75));
            Location before = route.Pins.Spot(route.Pins.Pins[0])!;

            await route.Insert(1, At(500, 2000), null);

            Assert.True(Meters(before, route.Pins.Spot(route.Pins.Pins[0])!) < 1);
            double detour = Meters(At(0, 1000), At(500, 2000)) + Meters(At(500, 2000), At(1000, 1000)) - ACROSS / 2;
            Assert.Equal(ACROSS * 0.75 + detour, route.Pins.Distance(route.Pins.Pins[0])!.Value, 0.5);
            route.Undo();
            Assert.Equal(ACROSS * 0.75, route.Pins.Distance(route.Pins.Pins[0])!.Value, 0.5);
            route.Undo();
            Assert.Null(route.Pins.Spot(route.Pins.Pins[0]));
        }

        [Fact]
        public async Task A_pin_follows_the_part_of_the_line_its_on_and_goes_back_with_it()
        {
            CourseRoute route = await Route(0, [Seg("A")], At(0, 1000), At(2000, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], ACROSS / 2));

            route.StartDrag();
            route.Drag(1, At(2000, 2000));
            // It's on the line, wherever that is now.
            Location moved = route.Pins.Spot(route.Pins.Pins[0])!;
            Assert.True(Meters(moved, At(1000, 1000)) > 10);
            route.Drag(1, At(2000, 1000));
            await route.Drop(1, At(2000, 1000), null);

            Assert.True(Meters(route.Pins.Spot(route.Pins.Pins[0])!, At(1000, 1000)) < 1);
        }

        [Fact]
        public async Task Clearing_and_drawing_again_puts_a_pin_back_where_it_was()
        {
            CourseRoute route = await Route(0, [Seg("A")], At(0, 1000), At(2000, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], ACROSS * 0.75));

            route.Clear();
            Assert.Null(route.Pins.Spot(route.Pins.Pins[0]));
            await route.Add(At(0, 1000), false, null);
            await route.Add(At(1000, 1000), false, null);
            await route.Add(At(2000, 1000), false, null);

            Assert.True(Meters(route.Pins.Spot(route.Pins.Pins[0])!, At(1500, 1000)) < 1);
        }

        [Fact]
        public async Task A_distance_set_by_hand_pulls_the_ones_around_it_along()
        {
            CourseRoute route = await Route(ACROSS, [Seg("A"), Seg("B", 0, 2), Seg("C", 0, 3)], At(0, 1000), At(2000, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], ACROSS * 0.25));
            route.ChangePins(pins => pins.Put(pins.Pins[1], ACROSS * 0.5));
            route.ChangePins(pins => pins.Put(pins.Pins[2], ACROSS * 0.75));

            Assert.True(route.Pins.SetByHand(route.Pins.Pins[1], ACROSS * 0.6));

            Assert.Equal(ACROSS * 0.3, route.Pins.Distance(route.Pins.Pins[0])!.Value, 0.5);
            Assert.Equal(ACROSS * 0.6, route.Pins.Distance(route.Pins.Pins[1])!.Value, 0.01);
            Assert.Equal(ACROSS * 0.8, route.Pins.Distance(route.Pins.Pins[2])!.Value, 0.5);
            // It has to stay in order with the others set by hand, and on the course.
            Assert.False(route.Pins.SetByHand(route.Pins.Pins[0], ACROSS * 0.7));
            Assert.False(route.Pins.SetByHand(route.Pins.Pins[2], ACROSS * 1.1));
            Assert.Equal(ACROSS * 0.3, route.Pins.Distance(route.Pins.Pins[0])!.Value, 0.5);

            CourseRoute again = await Route(ACROSS, [Seg("A"), Seg("B", 0, 2), Seg("C", 0, 3)]);
            again.Load(CourseFile.FromGpx(route.ToFile("").ToGpx()));
            Assert.NotNull(again.Pins.Pins[1].ByHand);
            Assert.Null(again.Pins.Pins[0].ByHand);
            Assert.Equal(ACROSS * 0.8, again.Pins.Distance(again.Pins.Pins[2])!.Value, 0.5);
        }

        [Fact]
        public async Task Distances_are_rounded_but_an_exact_one_that_still_fits_is_kept()
        {
            Segment miles = Seg("A", 0, 1, Constants.Distances.MILES);
            CourseRoute route = await Route(0, [miles], At(0, 1000), At(4000, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], 1000));
            Assert.Equal(0.62, route.Pins.SegmentDistance(route.Pins.Pins[0]));

            miles.CumulativeDistance = 0.6214;
            Assert.Equal(0.6214, route.Pins.SegmentDistance(route.Pins.Pins[0]));
        }

        [Fact]
        public async Task A_distance_typed_on_the_page_since_the_course_was_saved_is_kept()
        {
            CourseRoute route = await Route(ACROSS, [Seg("A")], At(0, 1000), At(2000, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], ACROSS / 2));
            string gpx = route.ToFile("").ToGpx();
            double saved = Math.Round(ACROSS / 2);

            CourseRoute same = await Route(ACROSS, [Seg("Renamed", saved)]);
            same.Load(CourseFile.FromGpx(gpx));
            Assert.Null(same.Pins.Pins[0].ByHand);

            CourseRoute typed = await Route(ACROSS, [Seg("A", saved + 20)]);
            typed.Load(CourseFile.FromGpx(gpx));
            Assert.Equal(saved + 20, typed.Pins.SegmentDistance(typed.Pins.Pins[0]));
            Assert.True(Meters(typed.Pins.Spot(typed.Pins.Pins[0])!, At(1000, 1000)) < 1);
        }

        [Fact]
        public async Task Waypoints_from_other_programs_are_left_out_and_a_removed_segments_pin_is_forgotten()
        {
            CourseRoute route = await Route(0, [Seg("A")], At(0, 1000), At(2000, 1000));
            route.ChangePins(pins => pins.Put(pins.Pins[0], 100));
            string gpx = route.ToFile("").ToGpx().Replace("<rte>", "<wpt lat=\"1\" lon=\"2\"><name>Water</name></wpt><rte>");

            Assert.Equal("A", Assert.Single(CourseFile.FromGpx(gpx).Pins).Name);
            CourseRoute again = await Route(0, [Seg("Other", 0, 5)]);
            again.Load(CourseFile.FromGpx(gpx));
            Assert.Null(again.Pins.Spot(again.Pins.Pins[0]));
        }

        private static Segment Loop(string name, int times, double length = 0, int id = 10) =>
            new(id, 1, 1, Constants.Timing.LOCATION_FINISH, 1, length, 0, Constants.Distances.METERS, name, "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = times,
            };

        // A straight line stands in for a course: a lead in to Start, a loop from there, then the way to the finish.
        private static async Task<CourseRoute> LoopRoute(double official, Segment start, Segment loop, Segment point, Segment after, bool draw = true)
        {
            CourseRoute route = new(new RoadNetwork(new MapTestData().Data()), official);
            route.Pins.Pins.AddRange([new CoursePin(start), new CoursePin(loop) { StartsAt = start }, new CoursePin(point) { InLoop = loop }, new CoursePin(after)]);
            if (draw)
            {
                await route.Add(At(0, 1000), false, null);
                await route.Add(At(2000, 1000), false, null);
            }
            return route;
        }

        private static void PutAll(CourseRoute route, params double[] fractions)
        {
            for (int i = 0; i < fractions.Length; i++)
            {
                int index = i;
                route.ChangePins(pins => Assert.True(pins.Put(pins.Pins[index], ACROSS * fractions[index])));
            }
        }

        private static double At(CourseRoute route, int pin) => route.Pins.Distance(route.Pins.Pins[pin])!.Value / ACROSS;

        [Fact]
        public async Task A_loop_is_drawn_once_and_pushes_on_whats_after_it_by_its_other_laps()
        {
            CourseRoute route = await LoopRoute(0, Seg("Start"), Loop("Loop", 3), Seg("Aid"), Seg("After", 0, 5));
            PutAll(route, 0.25, 0.5, 0.35, 0.75);

            Assert.Equal(0.25, At(route, 0), 0.001);
            Assert.Equal(0.25, At(route, 1), 0.001);
            Assert.Equal(0.1, At(route, 2), 0.001);
            Assert.Equal(1.25, At(route, 3), 0.001);
            Assert.Equal(ACROSS * 1.5, route.Pins.Fit().RunMeters, 0.5);
            Assert.Equal("", route.Pins.Problem());

            // Fitted to an official distance 4% longer, every lap is stretched the same.
            CourseRoute fitted = await LoopRoute(ACROSS * 1.56, Seg("Start"), Loop("Loop", 3), Seg("Aid"), Seg("After", 0, 5));
            PutAll(fitted, 0.25, 0.5, 0.35, 0.75);
            Assert.True(fitted.Pins.Fitted);
            Assert.Equal(0.26, At(fitted, 1), 0.001);
            Assert.Equal(0.104, At(fitted, 2), 0.001);
            Assert.Equal(1.3, At(fitted, 3), 0.001);
        }

        [Fact]
        public async Task A_loops_length_set_by_hand_is_used_for_every_lap_and_the_rest_is_fitted_around_it()
        {
            CourseRoute route = await LoopRoute(ACROSS * 1.5, Seg("Start"), Loop("Loop", 3), Seg("Aid"), Seg("After", 0, 5));
            PutAll(route, 0.25, 0.5, 0.375, 0.75);

            route.ChangePins(pins => Assert.True(pins.SetByHand(pins.Pins[1], ACROSS * 0.3)));

            // 0.9 of the 1.5 is the loop, so the 0.75 that's left of the line is 0.6.
            Assert.Equal(0.3, At(route, 1), 0.001);
            Assert.Equal(0.2, At(route, 0), 0.001);
            Assert.Equal(0.15, At(route, 2), 0.001);
            Assert.Equal(1.3, At(route, 3), 0.001);
            // Three laps have to fit in the course, and a point in the loop has to be in it.
            Assert.False(route.Pins.SetByHand(route.Pins.Pins[1], ACROSS * 0.5));
            Assert.False(route.Pins.SetByHand(route.Pins.Pins[2], ACROSS * 0.31));
            Assert.True(route.Pins.SetByHand(route.Pins.Pins[2], ACROSS * 0.2));
            Assert.Equal(0.2, At(route, 2), 0.001);
            // What's after it can't be closer than the laps before it.
            Assert.False(route.Pins.SetByHand(route.Pins.Pins[3], ACROSS * 0.85));
            Assert.True(route.Pins.SetByHand(route.Pins.Pins[3], ACROSS * 1.35));
            Assert.Equal(1.35, At(route, 3), 0.001);
            Assert.Equal(0.3, At(route, 1), 0.001);
        }

        [Fact]
        public async Task A_loop_that_is_the_whole_course_can_be_set_to_its_share_of_it()
        {
            CourseRoute route = new(new RoadNetwork(new MapTestData().Data()), ACROSS * 3.06);
            route.Pins.Pins.Add(new CoursePin(Loop("Lap", 3)));
            await route.Add(At(0, 1000), false, null);
            await route.Add(At(2000, 1000), false, null);
            PutAll(route, 1);
            Assert.Equal(1.02, At(route, 0), 0.001);

            Assert.True(route.Pins.SetByHand(route.Pins.Pins[0], ACROSS * 1.02));
            Assert.Equal(1.02, At(route, 0), 0.0001);
            Assert.True(route.Pins.Fitted);
            Assert.False(route.Pins.SetByHand(route.Pins.Pins[0], ACROSS * 1.1));
        }

        [Fact]
        public async Task A_loop_with_a_typed_length_shows_where_it_falls_and_nothing_is_changed()
        {
            Segment start = Seg("Start", ACROSS * 0.25), loop = Loop("Loop", 3, ACROSS * 0.25), aid = Seg("Aid", ACROSS * 0.1), after = Seg("After", ACROSS * 1.25, 5);
            loop.CumulativeDistance = ACROSS * 0.25;
            CourseRoute route = await LoopRoute(ACROSS * 1.5, start, loop, aid, after);

            double[] expected = [500, 1000, 700, 1500];
            for (int i = 0; i < 4; i++)
            {
                Assert.True(Meters(At(expected[i], 1000), route.Pins.Spot(route.Pins.Pins[i])!) < 1);
                Assert.Equal(route.Pins.Pins[i].Typed, route.Pins.SegmentDistance(route.Pins.Pins[i]));
            }
            Assert.Empty(route.ToFile("").Pins);

            // Moving a point in it keeps the loop, and what it starts at, where their distances say.
            route.ChangePins(pins => pins.Drag(pins.Pins[2], At(800, 1010)));
            Assert.Equal(0.15, At(route, 2), 0.001);
            Assert.Equal(ACROSS * 0.25, route.Pins.SegmentDistance(route.Pins.Pins[1]), 0.01);
            Assert.Equal(3, route.ToFile("").Pins.Count);
            // It can't leave the loop.
            route.Pins.Drag(route.Pins.Pins[2], At(1900, 1000));
            Assert.Equal(0.25, At(route, 2), 0.001);
        }

        [Fact]
        public async Task A_loop_needs_what_it_starts_at_first_and_whats_wrong_is_said()
        {
            CourseRoute route = await LoopRoute(ACROSS * 1.5, Seg("Start"), Loop("Loop", 3), Seg("Aid"), Seg("After", 0, 5));

            Assert.False(route.Pins.Put(route.Pins.Pins[1], ACROSS / 2));
            Assert.False(route.Pins.Put(route.Pins.Pins[2], ACROSS / 2));
            Assert.False(route.Pins.Fitted);
            Assert.Single(route.Pins.Fit().Unmeasured);

            PutAll(route, 0.25, 0.5, 0.35, 0.4);
            Assert.StartsWith("After is partway through Loop.", route.Pins.Problem());
            route.Pins.Put(route.Pins.Pins[3], ACROSS * 0.5);
            Assert.Equal("", route.Pins.Problem());
            route.Pins.Put(route.Pins.Pins[1], ACROSS * 0.3);
            Assert.StartsWith("Aid is a point in Loop", route.Pins.Problem());
            route.Pins.Put(route.Pins.Pins[0], ACROSS * 0.6);
            Assert.StartsWith("Loop has to finish", route.Pins.Problem());
        }

        [Fact]
        public async Task Loops_at_the_same_reader_and_their_points_survive_saving()
        {
            Segment[] Course()
            {
                Segment a = Loop("A", 2), b = Loop("B", 3, 0, 11);
                return [a, Seg("In A"), b, Seg("In B"), Seg("Out")];
            }
            CourseRoute Route()
            {
                Segment[] all = Course();
                CourseRoute output = new(new RoadNetwork(new MapTestData().Data()));
                output.Pins.Pins.AddRange([new CoursePin(all[0]), new CoursePin(all[1]) { InLoop = all[0] },
                    new CoursePin(all[2]) { StartsAt = all[0] }, new CoursePin(all[3]) { InLoop = all[2] }, new CoursePin(all[4])]);
                return output;
            }
            CourseRoute route = Route();
            await route.Add(At(0, 1000), false, null);
            await route.Add(At(2000, 1000), false, null);
            PutAll(route, 0.25, 0.1, 0.5, 0.3, 0.75);
            double[] expected = [0.25, 0.1, 0.25, 0.05, 1.5];

            string gpx = route.ToFile("").ToGpx();
            CourseRoute again = Route();
            again.Load(CourseFile.FromGpx(gpx));

            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], At(route, i), 0.001);
                Assert.Equal(expected[i], At(again, i), 0.001);
            }
            CourseFile.SavedPin b = CourseFile.FromGpx(gpx).Pins.Single(x => "B" == x.Name);
            Assert.Equal((2, 3, 0), (b.Loop, b.Times, b.InLoop));
            Assert.Equal(ACROSS * 0.25, b.Start, 0.5);

            // Undoing doesn't mix up which loop is which.
            again.ChangePins(pins => pins.Put(pins.Pins[2], ACROSS * 0.6));
            Assert.Equal(1.7, At(again, 4), 0.001);
            again.Undo();
            Assert.Equal(1.5, At(again, 4), 0.001);
        }

        [Fact]
        public async Task An_extra_lap_can_be_taken_out_of_a_recorded_course()
        {
            // In, twice around a square, and out.
            Location[] lap = [At(1000, 2000), At(2000, 2000), At(2000, 1000), At(1000, 1000)];
            CourseRoute route = await Route(0, [Seg("Out")], [At(0, 1000), At(1000, 1000), .. lap, .. lap, At(1000, 0)]);
            double whole = route.LengthMeters();
            List<double> passes = route.Pins.Passes(At(1000, 1000));
            Assert.Equal(3, passes.Count);
            route.ChangePins(pins => pins.Put(pins.Pins[0], whole - 100));

            route.TakeOut(passes[0], passes[1]);

            Assert.Equal(whole - (passes[1] - passes[0]), route.LengthMeters(), 1.0);
            Assert.Equal(2, route.Pins.Passes(At(1000, 1000)).Count);
            Assert.Equal(route.LengthMeters() - 100, route.Pins.Distance(route.Pins.Pins[0])!.Value, 1.0);
            route.Undo();
            Assert.Equal(whole, route.LengthMeters(), 0.01);
        }

        [Fact]
        public async Task In_a_time_based_race_the_loop_at_the_finish_matches_the_distance()
        {
            async Task<CourseRoute> Laps(double lap, params Segment[] loops)
            {
                Segment intro = Seg("Intro");
                CourseRoute output = new(new RoadNetwork(new MapTestData().Data()), lap, true);
                output.Pins.Pins.Add(new CoursePin(intro));
                output.Pins.Pins.AddRange(loops.Select(x => new CoursePin(x) { StartsAt = intro }));
                await output.Add(At(0, 1000), false, null);
                await output.Add(At(2000, 1000), false, null);
                PutAll(output, 0.4, 0.9);
                return output;
            }
            // The drawn lap is half the line, however many times it's run. The rest is measured as it's drawn.
            CourseRoute close = await Laps(ACROSS * 0.52, Loop("Lap", 20));
            Assert.True(close.Pins.Fitted);
            Assert.Equal(0.52, At(close, 1), 0.0001);
            Assert.Equal(0.4, At(close, 0), 0.0001);

            CourseRoute far = await Laps(ACROSS, Loop("Lap", 1));
            Assert.False(far.Pins.Fitted);
            Assert.Equal(ACROSS * 0.5, far.Pins.Fit().Measured!.Value, 0.5);
            // A length set by hand is meant, so it has to match.
            Assert.True(close.Pins.SetByHand(close.Pins.Pins[1], ACROSS * 0.55));
            Assert.False(close.Pins.Fitted);
            Assert.Equal(ACROSS * 0.55, close.Pins.Fit().Measured!.Value, 0.01);
            Assert.True(close.Pins.SetByHand(close.Pins.Pins[1], ACROSS * 0.52));
            Assert.True(close.Pins.Fitted);

            // It can't be told which of two loops is the lap. Without any, the course is.
            Assert.Null((await Laps(ACROSS, Loop("A", 2), Loop("B", 2, 0, 11))).Pins.Fit().Measured);
            CourseRoute whole = new(new RoadNetwork(new MapTestData().Data()), ACROSS * 1.02, true);
            await whole.Add(At(0, 1000), false, null);
            await whole.Add(At(2000, 1000), false, null);
            Assert.True(whole.Pins.Fitted);
            Assert.Equal(ACROSS * 1.02, whole.Pins.Fit().Measured!.Value, 0.01);
        }

        [Fact]
        public async Task Taking_off_what_a_loop_starts_at_takes_the_loop_and_its_points_off_too()
        {
            Segment start = Seg("Start", ACROSS * 0.25), loop = Loop("Loop", 3, ACROSS * 0.25), aid = Seg("Aid", ACROSS * 0.1), after = Seg("After", ACROSS * 0.2, 5);
            loop.CumulativeDistance = ACROSS * 0.25;
            CourseRoute route = await LoopRoute(0, start, loop, aid, after);
            route.ChangePins(pins => pins.Put(pins.Pins[2], ACROSS * 0.4));

            route.ChangePins(pins => pins.Remove(pins.Pins[0]));

            Assert.All(route.Pins.Pins.Take(3), x => Assert.Null(route.Pins.Spot(x)));
            Assert.NotNull(route.Pins.Spot(route.Pins.Pins[3]));
            Assert.Equal(0, route.Pins.SegmentDistance(route.Pins.Pins[0]));
            Assert.Equal(0, route.Pins.SegmentDistance(route.Pins.Pins[1]));
            // Putting it back doesn't bring back the loop, since it might not finish in the same place.
            route.ChangePins(pins => Assert.True(pins.Put(pins.Pins[0], ACROSS * 0.3)));
            Assert.All(route.Pins.Pins.Skip(1).Take(2), x => Assert.Null(route.Pins.Spot(x)));
            route.ChangePins(pins => Assert.True(pins.Put(pins.Pins[1], ACROSS * 0.6)));
            Assert.Equal(0.3, At(route, 1), 0.001);
            Assert.Null(route.Pins.Spot(route.Pins.Pins[2]));
        }
    }
}
