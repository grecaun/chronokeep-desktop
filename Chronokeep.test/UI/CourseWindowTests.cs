using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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

        [AvaloniaTheory]
        [InlineData(5, Constants.Distances.KILOMETERS, "Drawn: 0.00 / 5 km (0.00 mi)")]
        [InlineData(13.1, Constants.Distances.MILES, "Drawn: 0.00 / 13.1 mi (0.00 km)")]
        [InlineData(400, Constants.Distances.METERS, "Drawn: 0 / 400 m (0.00 km)")]
        [InlineData(0, Constants.Distances.MILES, "Drawn: 0.00 mi (0.00 km)")]
        public void The_length_is_out_of_the_distances_own_in_the_same_unit(double value, int unit, string expected)
        {
            Distance d = SeedEvent().Distance;
            d.DistanceValue = value;
            d.DistanceUnit = unit;

            Assert.Equal(expected, OpenCourse(d).FindControl<TextBlock>("LengthText")!.Text);
        }

        [AvaloniaFact]
        public void Help_shows_tips_and_opens_the_help_page()
        {
            CourseWindow window = OpenCourse(SeedEvent().Distance);
            Button help = window.FindControl<Button>("HelpButton")!;
            window.UpdateLayout();
            Avalonia.Point at = help.TranslatePoint(new Avalonia.Point(17, 17), window)!.Value;
            window.MouseMove(at);
            window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            window.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Pump();
            Assert.True(help.Flyout!.IsOpen);

            Button page = window.FindControl<Button>("HelpPageButton")!;
            page.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.False(help.Flyout.IsOpen);
            Uri opened = Assert.Single(OpenedPages);
            Assert.EndsWith("segments.html", opened.AbsolutePath);
            Assert.True(File.Exists(opened.LocalPath));
        }

        [AvaloniaFact]
        public void Hill_shading_is_off_until_its_turned_on_and_brings_its_credit()
        {
            CourseWindow window = OpenCourse(SeedEvent().Distance);
            Control credit = window.FindControl<Control>("ShadingCredit")!;
            ToggleSwitch shading = window.FindControl<ToggleSwitch>("ShadingBox")!;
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

            Assert.Contains("couldn't be read", window.FindControl<TextBlock>("MessageText")!.Text);
            Assert.True(window.FindControl<Control>("MessagePanel")!.IsVisible);
            Assert.Empty(window.Route.Points);
        }

        private int AddSegment(Event e, Distance d, string name, int occurrence, double distance) =>
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, occurrence, 0, distance, Constants.Distances.MILES, name, "", ""));

        [AvaloniaFact]
        public async Task Segments_put_on_the_map_save_their_distances_and_leave_the_rest_of_the_page_alone()
        {
            Db.SetAppSetting(Constants.Settings.MAP_DATA_URL, "http://127.0.0.1:1/");
            (Event e, Distance d) = SeedEvent();
            int first = AddSegment(e, d, "First", 1, 0);
            int second = AddSegment(e, d, "Second", 2, 0);
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            SegmentPart Row(int id) => page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<SegmentPart>().Single(x => x.MySegment.Identifier == id);
            Row(second).FindControl<TextBox>("SegName")!.Text = "Typed";
            page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<DistanceSegmentHolderPart>().First()
                .FindControl<Button>("CourseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            CourseWindow window = AddedWindow<CourseWindow>();
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            Avalonia.Controls.Primitives.ToggleButton toggle = window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("SegmentsToggle")!;
            List<SegmentMarker> Shown() => [.. window.FindControl<MapControl.Map>("CourseMap")!.Children.OfType<SegmentMarker>().Where(x => x.IsVisible)];
            Assert.Empty(Shown());

            // Putting one on the course shows them.
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, 1000));
            Assert.True(toggle.IsChecked);
            Assert.StartsWith("0.62 mi", Assert.Single(Shown()).DistanceText);
            Assert.Contains("1 segment isn't on the course", window.FindControl<TextBlock>("MessageText")!.Text);
            // It's only over the map while there's something to say.
            toggle.IsChecked = false;
            Assert.False(window.FindControl<Control>("MessagePanel")!.IsVisible);
            toggle.IsChecked = true;
            Assert.True(window.FindControl<Control>("MessagePanel")!.IsVisible);
            Assert.Contains("more than 0", window.SetDistance(0, "0"));
            Assert.Equal("", window.SetDistance(0, "0.7"));
            Assert.Equal("0.70 mi (set by hand)", Assert.Single(Shown()).DistanceText);
            Press(window, "SaveButton");
            Pump();

            Dictionary<int, Segment> saved = SavedDb.GetSegments(e.Identifier).ToDictionary(x => x.Identifier);
            Assert.Equal((0.7, 0.0), (saved[first].CumulativeDistance, saved[second].CumulativeDistance));
            Assert.Equal("Second", saved[second].Name);
            Assert.Equal("0.7", Row(first).FindControl<TextBox>("CumDistance")!.Text);
            Assert.Equal("Typed", Row(second).FindControl<TextBox>("SegName")!.Text);

            // It's shown straight away when it's opened again.
            CourseWindow again = Show(new CourseWindow(Db, d, service.Data(), [.. saved.Values]));
            Assert.True(again.FindControl<Avalonia.Controls.Primitives.ToggleButton>("SegmentsToggle")!.IsChecked);
            Assert.NotNull(again.Route.Pins.Pins.Single(x => x.Segment.Identifier == first).ByHand);
        }

        [AvaloniaFact]
        public async Task Right_clicking_the_line_puts_a_segment_there_and_right_clicking_the_segment_sets_its_distance()
        {
            (Event e, Distance d) = SeedEvent();
            Segment segment = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Bridge", "", "");
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [segment]));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1500, 1000);
            map.ZoomLevel = 14;
            // Out and back, so the middle is passed twice.
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            Pump();
            window.UpdateLayout();
            List<MenuItem> RightClick(MapControl.Location place, double up, ContextMenu menu)
            {
                Avalonia.Point at = map.TranslatePoint(map.LocationToView(place), window)!.Value - new Avalonia.Point(0, up);
                window.MouseMove(at);
                window.MouseDown(at, Avalonia.Input.MouseButton.Right);
                window.MouseUp(at, Avalonia.Input.MouseButton.Right);
                Pump();
                Assert.True(menu.IsOpen);
                List<MenuItem> items = [.. menu.Items.OfType<MenuItem>()];
                menu.Close();
                return items;
            }

            List<MenuItem> line = RightClick(CourseRouteTests.At(1000, 1000), 0, window.FindControl<MapControl.MapPolyline>("RouteLine")!.ContextMenu!);
            List<MenuItem> here = line.FindAll(x => x.Header!.ToString()!.StartsWith("Set Segment Here"));
            Assert.Equal(2, here.Count);
            Assert.NotEqual(here[0].Header, here[1].Header);
            MenuItem bridge = here[1].Items.OfType<MenuItem>().Single();
            Assert.Equal("Bridge", bridge.Header);
            bridge.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            window.UpdateLayout();
            // The second time past.
            CoursePin pin = window.Route.Pins.Pins[0];
            Assert.True(pin.Along > window.Route.LengthMeters() / 2);

            SegmentMarker marker = map.Children.OfType<SegmentMarker>().Single();
            List<MenuItem> items = RightClick(pin.Place!, 10, marker.ContextMenu!);
            Assert.Equal(["Set Distance..."], items.Select(x => x.Header));
            // It asks in a box by the segment, which stays open until the distance is one it can be.
            items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            TextBox box = window.DistanceBox!;
            Button set = ((Panel)box.Parent!).Children.OfType<Button>().Single();
            box.Text = "-1";
            set.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(window.Route.Pins.Pins[0].ByHand);
            Assert.True(box.IsAttachedToVisualTree());
            box.Text = "2";
            set.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.False(box.IsAttachedToVisualTree());
            Assert.Equal("2.00 mi (set by hand)", marker.DistanceText);
            items = RightClick(pin.Place!, 10, marker.ContextMenu!);
            Assert.Equal(["Set Distance...", "Use the Map's Distance"], items.Select(x => x.Header));
            items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(window.Route.Pins.Pins[0].ByHand);
        }

        [AvaloniaFact]
        public void Segments_wait_for_distances_with_loops_or_without_any()
        {
            (Event e, Distance d) = SeedEvent();
            Segment loop = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Loop", "", "") { Type = Constants.Timing.SEGMENT_TYPE_LOOP };

            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [loop]));

            Assert.False(window.FindControl<Control>("SegmentsToggle")!.IsEnabled);
            Assert.Empty(window.Route.Pins.Pins);
            Assert.False(OpenCourse(d).FindControl<Control>("SegmentsToggle")!.IsEnabled);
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
