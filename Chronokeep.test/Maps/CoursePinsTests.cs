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
    }
}
