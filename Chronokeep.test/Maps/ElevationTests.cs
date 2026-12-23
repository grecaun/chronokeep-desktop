using Chronokeep.Maps;
using MapControl;

namespace Chronokeep.Test.Maps
{
    /// <summary>How high a course is along it.</summary>
    public class ElevationTests
    {
        private readonly MapTestData service = new();

        // How many meters across a pixel of the tiles is at a latitude.
        private static double PixelMeters(double latitude) => 2 * Math.PI * 6371008.8 * Math.Cos(latitude * Math.PI / 180) / (256 << 13);

        private static double PixelsAcross(Location place) => (place.Longitude + 180) / 360 * (256 << 13) - 0.5;

        [Fact]
        public async Task Heights_are_evenly_spaced_and_follow_the_ground_across_tiles()
        {
            // The ground goes up steadily to the east.
            Location west = new(47.5, -121.85), east = new(47.5, -121.75);
            double start = PixelsAcross(west);
            service.Ground = (x, _) => 100 + (x - start) * 0.5;

            ElevationProfile profile = await new Elevation(service.Data()).Along([west, new Location(47.5, -121.80), east]);

            double length = RoadNetwork.Haversine(west, new Location(47.5, -121.80)) + RoadNetwork.Haversine(new Location(47.5, -121.80), east);
            Assert.Equal(length, profile.LengthMeters, 3);
            Assert.InRange(profile.Spacing, 20, 25);
            Assert.True(service.Requests.Distinct().Count() > 1);
            for (int i = 0; i < profile.Heights.Length; i++)
            {
                Assert.Equal(100 + i * profile.Spacing / PixelMeters(47.5) * 0.5, profile.Heights[i], 0.2);
            }
            (double up, double down) = profile.Climb(0, length, []);
            Assert.Equal((profile.Heights[^1] - profile.Heights[0], 0), (up, down), new Near(3));
        }

        [Fact]
        public async Task Long_courses_dont_have_too_many_heights()
        {
            service.Ground = (_, _) => 10;
            ElevationProfile profile = await new Elevation(service.Data()).Along([new Location(47.5, -122.5), new Location(47.5, -121.5)]);
            Assert.Equal(2000, profile.Heights.Length);
        }

        [Fact]
        public async Task A_tile_that_failed_is_asked_for_again()
        {
            Elevation elevation = new(service.Data());
            Location[] line = [new(47.5, -121.85), new(47.5, -121.849)];
            await Assert.ThrowsAnyAsync<Exception>(() => elevation.Along(line));
            service.Ground = (_, _) => 10;
            // The one that failed is forgotten when it's next asked for.
            try { await elevation.Along(line); } catch (HttpRequestException) { }
            Assert.All((await elevation.Along(line)).Heights, x => Assert.Equal(10, x));
        }

        [Fact]
        public void Climb_counts_each_time_through_a_loop_and_ignores_wobbles()
        {
            // Flat, then up and down a 100 meter hill, then flat.
            double[] hill = [.. Enumerable.Range(0, 401).Select(i => i is > 100 and < 300 ? 100.0 - Math.Abs(200 - i) : 0)];
            ElevationProfile profile = new(hill, 25);
            Assert.Equal((100, 100), profile.Climb(0, profile.LengthMeters, []), new Near(3));
            Assert.Equal((300, 300), profile.Climb(0, profile.LengthMeters, [new(100 * 25, 300 * 25, 3)]), new Near(6));
            // Only part of it.
            Assert.Equal((100, 0), profile.Climb(0, 200 * 25, []), new Near(3));

            ElevationProfile bumpy = new([.. Enumerable.Range(0, 400).Select(i => i % 2 * 1.0)], 25);
            Assert.InRange(bumpy.Climb(0, bumpy.LengthMeters, []).Up, 0, 50);
        }

        [Fact]
        public void Loops_repeat_in_the_order_theyre_run()
        {
            ElevationProfile profile = new([.. Enumerable.Range(0, 101).Select(i => (double)i)], 10);
            ElevationProfile.Loop loop = new(200, 500, 3), last = new(900, 1000, 2);
            List<ElevationProfile.Part> parts = profile.Run([last, loop]);
            Assert.Equal([(0, 200, 0, 0), (200, 500, 200, 1), (200, 500, 500, 2), (200, 500, 800, 3), (500, 900, 1100, 0), (900, 1000, 1500, 1), (900, 1000, 1600, 2)],
                parts.Select(x => ((int)x.From, (int)x.To, (int)x.Start, x.Time)));
            Assert.Equal(1700, parts[^1].End);
            Assert.Equal((200, 500, 750, 1100, 1200),
                (ElevationProfile.RunAt(parts, 200, 0), ElevationProfile.RunAt(parts, 500, 1), ElevationProfile.RunAt(parts, 450, 2), ElevationProfile.RunAt(parts, 500, 3), ElevationProfile.RunAt(parts, 600, 0)));
            // Without loops it's the whole line, once.
            Assert.Equal(new ElevationProfile.Part(0, 1000, 0, null, 0), Assert.Single(profile.Run([])));
        }

        [Fact]
        public void Heights_are_kept_in_the_file()
        {
            CourseFile file = new() { Name = "Hill" };
            file.Track.AddRange([new Location(47.5, -121.85), new Location(47.5, -121.84)]);
            file.Points.AddRange([new CourseFile.ClickedPoint(0, false), new CourseFile.ClickedPoint(1, false)]);
            double length = RoadNetwork.Haversine(file.Track[0], file.Track[1]);
            file.Profile = new ElevationProfile([100, 250.5, 120], length / 2);

            string gpx = file.ToGpx();
            CourseFile read = CourseFile.FromGpx(gpx);

            Assert.Equal(file.Profile.Heights, read.Profile!.Heights);
            Assert.Equal(file.Profile.Spacing, read.Profile.Spacing);
            Assert.Equal(2, read.Track.Count);
            Assert.Contains("<ele>100.0</ele>", gpx);
            Assert.Contains("<ele>120.0</ele>", gpx);
            // The file is the same when nothing's changed, so it isn't uploaded again.
            Assert.Equal(gpx, read.ToGpx());

            // Heights for another line aren't used, and neither are ones that can't be known.
            Assert.Null(CourseFile.FromGpx(gpx.Replace("lon=\"-121.8400000\"", "lon=\"-121.8300000\"")).Profile);
            file.Profile = null;
            Assert.DoesNotContain("ele", file.ToGpx());
        }

        private class Near(double by) : IEqualityComparer<(double, double)>
        {
            public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= by && Math.Abs(a.Item2 - b.Item2) <= by;
            public int GetHashCode((double, double) x) => 0;
        }
    }
}
