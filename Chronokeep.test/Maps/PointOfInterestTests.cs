using Chronokeep.Maps;
using MapControl;

namespace Chronokeep.Test.Maps
{
    /// <summary>Points of interest, and keeping them in a course's file.</summary>
    public class PointOfInterestTests
    {
        private static readonly Location SPOT = CourseRouteTests.At(1000, 1000);

        private static CourseFile Saved(params PointOfInterest[] places)
        {
            CourseFile file = new() { Name = "Course" };
            file.Track.AddRange([CourseRouteTests.At(0, 0), CourseRouteTests.At(500, 0)]);
            file.Places.AddRange(places);
            return CourseFile.FromGpx(file.ToGpx());
        }

        private static PointOfInterest Read(string waypoint, string space = " xmlns=\"http://www.topografix.com/GPX/1/1\"") =>
            Assert.Single(CourseFile.FromGpx($"<gpx{space}><wpt lat=\"47.5\" lon=\"-121.5\">{waypoint}</wpt></gpx>").Places);

        [Fact]
        public void The_type_that_matters_most_is_the_one_its_shown_as()
        {
            Assert.Equal(["Aid Station", "Check-In", "Medical", "Water", "Restroom", "Parking", "Spectator Spot", "No Spectators", "Other"], PointOfInterest.KINDS.Select(x => x.Name));
            PointOfInterest place = new("", PlaceTypes.Spectator | PlaceTypes.Restroom | PlaceTypes.Aid | PlaceTypes.Medical, SPOT);
            Assert.Equal(("Aid Station", "Aid Station, Medical, Restroom, Spectator Spot"), (place.Title, place.About));
            Assert.Equal("Medical, Restroom, Spectator Spot", place.Also);
            Assert.Equal("", new PointOfInterest("water", PlaceTypes.Water, SPOT).Also);
            Assert.Equal("Restroom", (place with { Types = PlaceTypes.Parking | PlaceTypes.Restroom }).Title);
            Assert.Equal("Check-In", (place with { Types = PlaceTypes.Parking | PlaceTypes.CheckIn | PlaceTypes.Restroom }).Title);
            Assert.Equal("Rest Area", (place with { Name = " Rest Area " }).Title);
            Assert.Equal("Other", (place with { Types = PlaceTypes.None }).Title);
        }

        [Fact]
        public void They_come_back_from_a_file_the_same()
        {
            PointOfInterest named = new("Mile 5 & More", PlaceTypes.CheckIn | PlaceTypes.Parking, SPOT);
            PointOfInterest unnamed = new("", PlaceTypes.NoSpectators | PlaceTypes.Parking, SPOT);

            CourseFile file = Saved(named, unnamed);

            Assert.Empty(file.Pins);
            Assert.Equal([(named.Name, named.Types), (unnamed.Name, unnamed.Types)], file.Places.Select(x => (x.Name, x.Types)));
            Assert.All(file.Places, x => Assert.True(RoadNetwork.Haversine(SPOT, x.Place) < 1));
        }

        [Fact]
        public void Other_programs_can_read_what_they_are()
        {
            CourseFile file = new();
            file.Places.Add(new PointOfInterest("", PlaceTypes.Restroom | PlaceTypes.Aid, SPOT));
            string gpx = file.ToGpx();
            Assert.Matches("(?s)<name>Aid Station</name>.*<desc>Aid Station, Restroom</desc>.*<type>Aid Station</type>.*<extensions>", gpx);
        }

        [Theory]
        [InlineData("Aid Station", "", "Mile 5", (int)PlaceTypes.Aid)]
        [InlineData("AID_STATION", "", "Mile 5", (int)PlaceTypes.Aid)]
        [InlineData("First Aid", "", "Tent", (int)PlaceTypes.Medical)]
        [InlineData("", "Drinking Water", "Tap", (int)PlaceTypes.Water)]
        [InlineData("", "Restroom", "Building", (int)PlaceTypes.Restroom)]
        [InlineData("", "Parking Area", "Lot B", (int)PlaceTypes.Parking)]
        [InlineData("", "Flag, Blue", "Aid 3", (int)PlaceTypes.Aid)]
        [InlineData("", "", "Water Stop 2", (int)PlaceTypes.Water)]
        [InlineData("", "", "Water Street", (int)PlaceTypes.Other)]
        [InlineData("", "", "Spectator parking", (int)(PlaceTypes.Parking | PlaceTypes.Spectator))]
        [InlineData("", "", "No Spectators Past Here", (int)PlaceTypes.NoSpectators)]
        [InlineData("", "", "Check-In Tent", (int)PlaceTypes.CheckIn)]
        [InlineData("", "", "Packet Pickup", (int)PlaceTypes.CheckIn)]
        [InlineData("", "Summit", "Said Peak", (int)PlaceTypes.Other)]
        public void Ones_from_other_programs_keep_their_name_and_get_a_type(string type, string symbol, string name, int expected)
        {
            PointOfInterest place = Read($"<name>{name}</name><sym>{symbol}</sym><type>{type}</type>", " xmlns=\"http://www.topografix.com/GPX/1/0\"");
            Assert.Equal((name, (PlaceTypes)expected, 47.5), (place.Name, place.Types, place.Place.Latitude));
        }

        [Fact]
        public void One_without_anything_about_it_is_other_and_one_that_isnt_anywhere_is_left_out()
        {
            Assert.Equal("Other", Read("", "").Title);
            CourseFile file = CourseFile.FromGpx("<gpx><wpt lat=\"95\" lon=\"0\"/><wpt><name>Lost</name></wpt><wpt lat=\"1\" lon=\"NaN\"/></gpx>");
            Assert.Empty(file.Places);
        }

        [Fact]
        public async Task Changing_them_can_be_undone_along_with_the_line()
        {
            CourseRoute route = new(new RoadNetwork(new MapTestData().Data()));
            await route.Add(SPOT, false, null);
            await route.Add(CourseRouteTests.At(2000, 1000), false, null);
            PointOfInterest place = new("Tent", PlaceTypes.Aid, SPOT);
            route.ChangePlaces(places => places.Add(place));
            route.ChangePlaces(places => places[0] = place with { Name = "Big Tent" });
            Assert.Equal("Big Tent", Assert.Single(route.Places).Name);
            route.Clear();
            Assert.Empty(route.Places);
            route.Undo();
            Assert.Equal((2, "Big Tent"), (route.Points.Count, Assert.Single(route.Places).Name));
            route.Undo();
            Assert.Equal("Tent", Assert.Single(route.Places).Name);

            // An imported course only replaces them if it has some.
            CourseRoute other = new(new RoadNetwork(new MapTestData().Data()));
            route.Import(CourseFile.FromGpx(CourseRouteTests.OtherGpx()));
            Assert.Equal("Tent", Assert.Single(route.Places).Name);
            route.Import(Saved(place with { Name = "Imported" }));
            Assert.Equal("Imported", Assert.Single(route.Places).Name);
            other.Load(CourseFile.FromGpx(route.ToFile("").ToGpx()));
            Assert.Equal("Imported", Assert.Single(other.Places).Name);
        }
    }
}
