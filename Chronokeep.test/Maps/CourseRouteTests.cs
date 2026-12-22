using Chronokeep.Maps;
using MapControl;

namespace Chronokeep.Test.Maps
{
    /// <summary>Drawing a course on a made up street grid (see <see cref="MapTestData"/>).</summary>
    public class CourseRouteTests
    {
        private const int TILE_X = 2650, TILE_Y = 5750;
        private readonly MapTestData service = new();
        private readonly CourseRoute route;

        public CourseRouteTests()
        {
            route = new CourseRoute(new RoadNetwork(service.Data()));
        }

        /// <summary>A spot in a zoom 14 tile, given in the 4096 units across it.</summary>
        internal static Location At(double x, double y)
        {
            double n = 1 << 14;
            return new Location(
                Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (TILE_Y + y / 4096) / n))) * 180 / Math.PI,
                (TILE_X + x / 4096) / n * 360 - 180);
        }

        private static void AssertAt(Location expected, Location actual) =>
            Assert.True(RoadNetwork.Haversine(expected, actual) < 1, $"{actual} is {RoadNetwork.Haversine(expected, actual):0.0} m from {expected}.");

        private static double Meters(params Location[] line) => line.Zip(line.Skip(1), RoadNetwork.Haversine).Sum();

        [Fact]
        public async Task Snapped_points_move_onto_roads_and_the_line_follows_them()
        {
            await route.Add(At(1200, 1040), true, null);
            await route.Add(At(3060, 2500), true, null);

            Assert.Equal("", route.Problem);
            AssertAt(At(1200, 1024), route.Points[0].Place);
            AssertAt(At(3072, 2500), route.Points[1].Place);
            // Around a corner, not across the block.
            Assert.Equal(Meters(At(1200, 1024), At(3072, 1024), At(3072, 2500)), route.LengthMeters(), 1.0);
        }

        [Fact]
        public async Task Free_points_go_straight_and_need_no_roads()
        {
            await route.Add(At(100, 100), false, null);
            await route.Add(At(3000, 3500), false, null);

            Assert.Equal(2, route.Line().Count);
            Assert.Equal(Meters(At(100, 100), At(3000, 3500)), route.LengthMeters(), 0.1);
            Assert.Empty(service.Requests);
        }

        [Fact]
        public async Task A_snapped_line_carries_on_into_the_next_tile()
        {
            await route.Add(At(3500, 1024), true, null);
            await route.Add(At(5000, 1024), true, null);

            Assert.Equal(Meters(At(3500, 1024), At(5000, 1024)), route.LengthMeters(), 1.0);
        }

        [Fact]
        public async Task Moving_a_point_moves_the_line_on_both_sides_and_undo_puts_it_back()
        {
            await route.Add(At(1024, 1024), true, null);
            await route.Add(At(2048, 1024), true, null);
            await route.Add(At(3072, 1024), true, null);
            double before = route.LengthMeters();

            route.StartDrag();
            route.Drag(1, At(2048, 1500));
            route.Drag(1, At(2048, 2040));
            await route.Drop(1, At(2048, 2040), null);

            AssertAt(At(2048, 2040), route.Points[1].Place);
            Assert.Equal(2 * Meters(At(1024, 1024), At(2048, 1024), At(2048, 2040)), route.LengthMeters(), 25.0);
            route.Undo();
            Assert.Equal(before, route.LengthMeters(), 0.01);
            Assert.Equal(3, route.Points.Count);
        }

        [Fact]
        public async Task Points_can_be_added_in_the_middle_deleted_and_made_straight()
        {
            await route.Add(At(1024, 1024), true, null);
            await route.Add(At(3072, 3072), true, null);
            double snapped = route.LengthMeters();

            await route.Insert(1, route.Midpoint(1), null);
            Assert.Equal((3, true), (route.Points.Count, route.Points[1].Snapped));
            Assert.Equal(snapped, route.LengthMeters(), 1.0);

            await route.Delete(1, null);
            Assert.Equal(snapped, route.LengthMeters(), 1.0);

            await route.SetSnapped(1, false, null);
            Assert.Equal(Meters(At(1024, 1024), At(3072, 3072)), route.LengthMeters(), 1.0);
            Assert.Equal(1, route.LineNearest(At(2000, 2100)));

            await route.Delete(0, null);
            Assert.Single(route.Line());
            Assert.Equal(-1, route.LineNearest(At(0, 0)));
        }

        [Fact]
        public async Task With_no_connection_the_line_is_straight_and_it_says_so()
        {
            service.Offline = true;

            await route.Add(At(100, 100), true, null);
            await route.Add(At(2000, 2000), true, null);

            Assert.Contains("Unable to load roads", route.Problem);
            Assert.Equal(2, route.Line().Count);
            route.Undo();
            Assert.Equal("", route.Problem);
        }

        [Fact]
        public async Task Points_too_far_apart_say_so()
        {
            await route.Add(new Location(47, -122), false, null);
            await route.Add(new Location(45, -110), true, null);

            Assert.Contains("too far apart", route.Problem);
        }

        [Fact]
        public async Task A_zoomed_out_view_only_loads_the_roads_near_the_points()
        {
            await route.Add(At(1024, 1024), true, new MapArea(-80, -170, 80, 170));

            Assert.Equal("", route.Problem);
            Assert.InRange(service.Requests.Count, 2, 20);
        }

        [Fact]
        public async Task A_saved_course_comes_back_the_same_and_can_be_edited()
        {
            await route.Add(At(1024, 1024), true, null);
            await route.Add(At(3072, 2048), true, null);
            await route.Add(At(3500, 3900), false, null);

            CourseRoute loaded = new(new RoadNetwork(service.Data()));
            loaded.Load(CourseFile.FromGpx(route.ToFile("10K & Half").ToGpx()));

            Assert.Equal(route.LengthMeters(), loaded.LengthMeters(), 0.1);
            Assert.Equal([true, true, false], loaded.Points.Select(x => x.Snapped));
            Assert.Equal(route.Points.Select(x => x.Path.Count), loaded.Points.Select(x => x.Path.Count));
            Assert.False(loaded.CanUndo);
            await loaded.Delete(1, null);
            Assert.Equal(2, loaded.Points.Count);
        }

        [Fact]
        public void Other_programs_files_can_be_read_and_anything_else_is_refused()
        {
            CourseFile file = CourseFile.FromGpx("<gpx xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><trkseg><trkpt lat=\"47.1\" lon=\"-121.5\"/>"
                + "<trkpt lat=\"47.2\" lon=\"-121.5\"/><trkpt lat=\"47.3\" lon=\"-121.6\"/></trkseg></trk></gpx>");

            Assert.Equal([0, 2], file.Points.Select(x => x.TrackIndex));
            Assert.Throws<FormatException>(() => CourseFile.FromGpx("not a course"));
            Assert.Throws<FormatException>(() => CourseFile.FromGpx("<gpx xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><trkseg><trkpt/></trkseg></trk></gpx>"));
        }
    }
}
