using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Test.Maps;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Courses;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Globalization;
using Segment = Chronokeep.Objects.Segment;

namespace Chronokeep.Test.UI
{
    /// <summary>Copy from on the Segments page, which copies the course map along with the segments.</summary>
    public class CourseCopyTests : UiTestBase
    {
        private Event theEvent = null!;
        private const double THREE_MILES = 3 * 1609.344;
        private Distance fiveK = null!, tenK = null!;

        private void Seed(bool autoSave = false)
        {
            AllowDialogs();
            theEvent = AddEvent(makeCurrent: true);
            fiveK = AddDistance(theEvent.Identifier, "5K");
            tenK = AddDistance(theEvent.Identifier, "10K");
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, autoSave ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
            Db.AddSegment(new Segment(theEvent.Identifier, tenK.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 3, Constants.Distances.MILES, "Halfway", "", ""));
        }

        // A straight course, told apart by how far east it goes.
        private static string Gpx(string name, double east)
        {
            double length = RoadNetwork.Haversine(new(40, -75), new(40, east));
            CourseFile file = new() { Name = name, Profile = new ElevationProfile([10, 20], length) };
            file.Track.AddRange([new(40, -75), new(40, east)]);
            file.Points.AddRange([new(0, true), new(1, true)]);
            file.Pins.Add(new CourseFile.SavedPin("Halfway", Constants.Timing.LOCATION_FINISH, 1, new(40, -75 + (east + 75) * THREE_MILES / length), THREE_MILES, THREE_MILES, false));
            return file.ToGpx();
        }

        private void AddCourse(Distance distance, double east) =>
            Db.SaveCourse(new Course(theEvent.Identifier, distance.Identifier, Gpx(distance.Name, east)));

        // How far east a distance's saved course goes, or an empty string if it doesn't have one.
        private string East(Distance distance)
        {
            Course? course = SavedDb.GetCourses(distance.EventIdentifier).Find(x => x.DistanceId == distance.Identifier);
            return course == null ? "" : CourseFile.FromGpx(course.Gpx).Track[^1].Longitude.ToString(CultureInfo.InvariantCulture);
        }

        private int Segments(Distance distance) => SavedDb.GetSegments(theEvent.Identifier).Count(x => x.DistanceId == distance.Identifier);

        private SegmentsPage Open()
        {
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private void CopyInto(SegmentsPage page)
        {
            page.CopyFromDistance(fiveK.Identifier, tenK.Identifier);
            Pump();
        }

        [AvaloniaTheory]
        [InlineData("save", "-74.9")]
        [InlineData("reset", "")]
        [InlineData("clear", "")]
        [InlineData("leave", "")]
        [InlineData("leave saving", "-74.9")]
        public void The_course_is_copied_when_the_segments_are_saved(string action, string east)
        {
            Seed(autoSave: "leave saving" == action);
            AddCourse(tenK, -74.9);
            SegmentsPage page = Open();

            CopyInto(page);
            Assert.Empty(OpenDialogs());
            Assert.Equal("", East(fiveK));
            if ("reset" == action) page.KeyboardCtrlZ();
            if ("clear" == action) page.ClearSegments(fiveK.Identifier);
            if ("save" == action || "reset" == action || "clear" == action) page.KeyboardCtrlS();
            page.Closing();

            Assert.Equal(east, East(fiveK));
            Assert.Equal(east.Length > 0 ? 1 : 0, Segments(fiveK));
            Assert.Equal("-74.9", East(tenK));
            Assert.Equal(east.Length > 0, MainWindow.NetworkUpdateResultsCalls > 0);
        }

        [AvaloniaFact]
        public void The_copy_is_a_separate_course_with_everything_in_it()
        {
            Seed();
            AddCourse(tenK, -74.9);
            SegmentsPage page = Open();
            CopyInto(page);
            page.KeyboardCtrlS();

            Course copy = SavedDb.GetCourses(theEvent.Identifier).Single(x => x.DistanceId == fiveK.Identifier);
            Assert.False(copy.IsShared);
            Assert.Equal(Gpx("5K", -74.9), copy.Gpx);
            AddCourse(tenK, -74.8);
            Assert.Equal("-74.9", East(fiveK));
        }

        [AvaloniaTheory]
        [InlineData(true, "-74.9")]
        [InlineData(false, "-74.5")]
        public void Replacing_a_course_asks_first_and_copies_the_segments_either_way(bool replace, string east)
        {
            Seed();
            AddCourse(tenK, -74.9);
            AddCourse(fiveK, -74.5);
            // Last year's event was copied from this one, so it uses the same course.
            Event other = AddEvent("Other");
            Distance otherFiveK = AddDistance(other.Identifier, "5K");
            Db.ShareCourse(Db.GetCourses(theEvent.Identifier).Single(x => x.DistanceId == fiveK.Identifier).Identifier, other.Identifier, otherFiveK.Identifier);
            SegmentsPage page = Open();

            CopyInto(page);
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.StartsWith("5K already has a course map.", DialogText(box));
            Answer(box, replace);
            Pump();
            page.KeyboardCtrlS();

            Assert.Equal(east, East(fiveK));
            Assert.Equal(1, Segments(fiveK));
            Assert.Equal("-74.5", East(otherFiveK));
        }

        [AvaloniaFact]
        public void Nothing_is_asked_when_theres_no_course_to_copy()
        {
            Seed();
            AddCourse(fiveK, -74.5);
            SegmentsPage page = Open();

            CopyInto(page);
            page.KeyboardCtrlS();

            Assert.Empty(OpenDialogs());
            Assert.Equal("-74.5", East(fiveK));
            Assert.Equal(1, Segments(fiveK));
        }

        [AvaloniaFact]
        public void A_copy_that_isnt_saved_yet_can_be_copied_and_shows_on_the_map()
        {
            Seed();
            AddCourse(tenK, -74.9);
            Distance mile = AddDistance(theEvent.Identifier, "Mile");
            SegmentsPage page = Open();
            CopyInto(page);

            page.CopyFromDistance(mile.Identifier, fiveK.Identifier);
            Pump();
            page.OpenCourse(fiveK);
            CourseWindow window = AddedWindow<CourseWindow>();
            Assert.Equal(-74.9, window.Route.Points[^1].Place.Longitude, 5);
            window.Close();
            page.KeyboardCtrlS();

            Assert.Equal(("-74.9", "-74.9"), (East(fiveK), East(mile)));
        }

        [AvaloniaFact]
        public async Task What_is_saved_on_the_map_isnt_replaced_by_the_copy()
        {
            Seed();
            AddCourse(tenK, -74.9);
            SegmentsPage page = Open();
            CopyInto(page);
            page.OpenCourse(fiveK);
            CourseWindow window = AddedWindow<CourseWindow>();
            Click(window.FindControl<Button>("ClearButton")!);
            Click(window.FindControl<Button>("SaveButton")!);
            await WaitUntil(() => !window.IsVisible, because: "the course to be saved");

            page.KeyboardCtrlS();

            Assert.Equal("", East(fiveK));
            Assert.Equal(1, Segments(fiveK));
        }
    }
}
