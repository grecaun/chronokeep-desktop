using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Test.Maps;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Courses;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>The window a distance's course is drawn in.</summary>
    public class CourseWindowTests : UiTestBase
    {
        private readonly MapTestData service = new();

        private CourseWindow OpenCourse(Distance distance) => Show(new CourseWindow(Db, distance, service.Data()));

        private static void Press(Window window, string name) =>
            window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        [AvaloniaFact]
        public async Task A_drawn_course_is_saved_and_opens_again()
        {
            (Event e, Distance d) = SeedEvent();
            CourseWindow window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(1024, 1024), true);
            await window.AddPoint(CourseRouteTests.At(3072, 2048), true);
            string length = window.FindControl<TextBlock>("LengthText")!.Text!;

            Press(window, "SaveButton");
            Pump();

            Assert.False(window.IsVisible);
            Assert.Equal(d.Identifier, Assert.Single(SavedDb.GetCourses(e.Identifier)).DistanceId);
            Assert.NotNull(MapView.Parse(Db.GetAppSetting(Constants.Settings.MAP_VIEW)?.Value));
            CourseWindow again = OpenCourse(d);
            Assert.Equal(2, again.Route.Points.Count);
            Assert.Equal(length, again.FindControl<TextBlock>("LengthText")!.Text);
            // It fills most of the map, with space around it. The map glides there, so this looks at where it's going.
            MapControl.Map map = again.FindControl<MapControl.Map>("CourseMap")!;
            double degrees = again.Route.Points.Max(x => x.Place.Longitude) - again.Route.Points.Min(x => x.Place.Longitude);
            double wide = degrees / 360 * 256 * Math.Pow(2, map.TargetZoomLevel);
            Assert.InRange(wide / map.Bounds.Width, 0.7, 0.9);

            // Saving it empty removes it.
            Press(again, "ClearButton");
            Press(again, "SaveButton");
            Pump();
            Assert.Empty(SavedDb.GetCourses(e.Identifier));
        }

        [AvaloniaFact]
        public async Task Closing_with_changes_asks_first_and_undo_takes_a_point_back()
        {
            (Event e, Distance d) = SeedEvent();
            CourseWindow window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(1024, 1024), false);
            await window.AddPoint(CourseRouteTests.At(2048, 1024), false);
            Press(window, "UndoButton");
            Assert.Single(window.Route.Points);

            Press(window, "CancelButton");
            Pump();

            Assert.True(window.IsVisible);
            DialogBox question = Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows));
            Press(question, "LeftButton");
            Pump();
            Assert.False(window.IsVisible);
            Assert.Empty(SavedDb.GetCourses(e.Identifier));
        }

        [AvaloniaFact]
        public void Hill_shading_is_off_until_its_turned_on_and_brings_its_credit()
        {
            CourseWindow window = OpenCourse(SeedEvent().Distance);
            Control credit = window.FindControl<Control>("ShadingCredit")!;
            CheckBox shading = window.FindControl<CheckBox>("ShadingBox")!;
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            int layers = map.Children.Count;
            Assert.Equal((false, false), (shading.IsChecked!.Value, credit.IsVisible));

            shading.IsChecked = true;
            Assert.Equal((layers + 1, true), (map.Children.Count, credit.IsVisible));
            shading.IsChecked = false;
            Assert.Equal((layers, false), (map.Children.Count, credit.IsVisible));
        }

        [AvaloniaFact]
        public void A_course_that_cant_be_read_says_so()
        {
            (Event e, Distance d) = SeedEvent();
            Db.SaveCourse(new Course(e.Identifier, d.Identifier, "broken"));

            CourseWindow window = OpenCourse(d);

            Assert.Contains("couldn't be read", window.FindControl<TextBlock>("StatusText")!.Text);
            Assert.Empty(window.Route.Points);
        }

        [AvaloniaFact]
        public void The_segments_page_opens_it_for_a_distance()
        {
            // No map service to reach, so nothing's downloaded.
            Db.SetAppSetting(Constants.Settings.MAP_DATA_URL, "http://127.0.0.1:1/");
            SeedEvent();
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            DistanceSegmentHolderPart row = page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<DistanceSegmentHolderPart>().First();

            row.FindControl<Button>("CourseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();

            Assert.True(AddedWindow<CourseWindow>().IsVisible);
        }
    }
}
