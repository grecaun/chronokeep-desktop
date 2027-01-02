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
using Chronokeep.Timing.API;
using Chronokeep.UI.Courses;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>The window a distance's course is drawn in.</summary>
    public class CourseWindowTests : UiTestBase
    {
        private readonly MapTestData service = new() { Ground = (_, _) => 10 };

        private CourseWindow OpenCourse(Distance distance) => Show(new CourseWindow(Db, distance, service.Data()));

        private static void Press(Window window, string name) =>
            window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // Saving waits for heights that are being looked up.
        private static void PressSave(CourseWindow window)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(5);
            while (!window.Heights.IsCompleted && DateTime.UtcNow < end)
            {
                Pump();
                Thread.Sleep(5);
            }
            Press(window, "SaveButton");
        }

        // The lines here are shorter than the distance, so saving asks about its length. It's left as it is.
        private static void Save(CourseWindow window)
        {
            PressSave(window);
            Pump();
            KeepLength(window);
            AnswerDistances(window, true);
        }

        private static DialogBox? DistancesQuestion(CourseWindow window) =>
            window.OwnedWindows.OfType<DialogBox>().FirstOrDefault(x => "Change Distances" == x.FindControl<Button>("LeftButton")!.Content!.ToString());

        // Saving asks before it changes distances segments already have.
        private static void AnswerDistances(CourseWindow window, bool change)
        {
            if (DistancesQuestion(window) is DialogBox question)
            {
                Press(question, change ? "LeftButton" : "RightButton");
                Pump();
            }
        }

        private static void KeepLength(CourseWindow window)
        {
            DialogBox? question = window.OwnedWindows.OfType<DialogBox>().FirstOrDefault(x => x.FindControl<Button>("LeftButton")!.Content!.ToString()!.StartsWith("Use "));
            if (null != question)
            {
                Press(question, "RightButton");
                Pump();
            }
        }

        [AvaloniaFact]
        public async Task Saving_asks_to_change_the_distances_length_unless_its_close_to_the_course()
        {
            (Event e, Distance d) = SeedEvent();
            d.DistanceValue = 15;
            d.DistanceUnit = Constants.Distances.MILES;
            Db.UpdateDistance(d);
            int told = 0;
            List<(int Courses, double Length)> saved = [];
            Segment loop = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Loop", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 5,
            };
            CourseWindow Opened() => Show(new CourseWindow(Db, d, service.Data(), [loop]) 
            {
                LengthSaved = () => told++,
                // The web server reads everything again when it's told, so it has to be saved by then.
                CourseSaved = () => saved.Add((SavedDb.GetCourses(e.Identifier).Count, SavedDb.GetDistance(d.Identifier)!.DistanceValue)),
            });
            CourseWindow window = Opened();
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(1500, 1000), false);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, window.Route.LengthMeters()));
            double miles = Math.Round(window.Route.LengthMeters() * 5 / 1609.344, 2);

            PressSave(window);
            Pump();
            DialogBox question = Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows));
            Assert.Equal(($"Use {miles:0.##} mi", "Keep 15 mi"), (question.FindControl<Button>("LeftButton")!.Content, question.FindControl<Button>("RightButton")!.Content));
            Press(question, "LeftButton");
            Pump();

            Assert.False(window.IsVisible);
            Assert.Equal((1, miles, miles), (told, d.DistanceValue, SavedDb.GetDistance(d.Identifier)!.DistanceValue));
            Assert.Single(SavedDb.GetCourses(e.Identifier));
            Assert.Equal([(1, miles)], saved);

            // It matches now, so it isn't asked again.
            window = Opened();
            Assert.True(window.Route.Pins.Fitted);
            PressSave(window);
            Pump();
            Assert.False(window.IsVisible);
            Assert.Equal(2, saved.Count);

            // Keeping it saves the course and leaves the length.
            d.DistanceValue = 0;
            Db.UpdateDistance(d);
            window = Opened();
            PressSave(window);
            Pump();
            Assert.Equal("Leave Blank", Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows)).FindControl<Button>("RightButton")!.Content);
            KeepLength(window);
            Assert.False(window.IsVisible);
            Assert.Equal((1, 0.0), (told, SavedDb.GetDistance(d.Identifier)!.DistanceValue));
        }

        [AvaloniaTheory]
        // The lines are 8.1 and 2.5 miles. A tenth of a mile is less than 2% of the long one, and more than it of the short one.
        [InlineData(32000, 0.09, false)]
        [InlineData(32000, 0.12, true)]
        [InlineData(32000, -0.12, true)]
        [InlineData(10000, 0.04, false)]
        [InlineData(10000, 0.07, true)]
        public async Task Saving_asks_about_small_differences_and_measures_segments_again(int across, double longer, bool asks)
        {
            (Event e, Distance d) = SeedEvent();
            Segment half = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Half", "", "");
            half.Identifier = Db.AddSegment(half);
            Dictionary<Segment, double> changed = [];
            CourseWindow Opened() => Show(new CourseWindow(Db, d, service.Data(), [half], x => changed = x));
            CourseWindow window = Opened();
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(across, 1000), false);
            double drawn = Math.Round(window.Route.LengthMeters() / 1609.344, 2);
            Save(window);
            d.DistanceValue = drawn + longer;
            d.DistanceUnit = Constants.Distances.MILES;
            Db.UpdateDistance(d);

            window = Opened();
            Assert.True(window.Route.Pins.Fitted);
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, window.Route.LengthMeters() / 2));
            PressSave(window);
            Pump();
            Assert.Equal(asks, window.IsVisible);
            if (asks)
            {
                DialogBox question = Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows));
                Assert.Equal($"Use {drawn:0.##} mi", question.FindControl<Button>("LeftButton")!.Content);
                Press(question, "LeftButton");
                Pump();
                Assert.False(window.IsVisible);
            }
            double length = SavedDb.GetDistance(d.Identifier)!.DistanceValue;
            Assert.Equal(asks ? drawn : drawn + longer, length, 0.0001);
            Assert.Equal(length / 2, changed[half], 0.011);
        }

        // The pins where the course starts and finishes, which aren't segments.
        private static readonly string[] ENDS = ["Start", "Finish", "Start/Finish"];

        [AvaloniaFact]
        public async Task Pins_show_where_the_course_starts_and_finishes()
        {
            (Event e, Distance d) = SeedEvent();
            Segment segment = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Bridge", "", "");
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [segment]));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            Avalonia.Controls.Primitives.ToggleButton toggle = window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("SegmentsToggle")!;
            List<(string, MapControl.Location)> Ends() => [.. map.Children.OfType<SegmentMarker>().Where(x => x.IsVisible)
                .Select(x => (x.Title, MapControl.MapPanel.GetLocation(x)!))];
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            // They're shown with the segments.
            toggle.IsChecked = false;
            Assert.Empty(Ends());
            toggle.IsChecked = true;
            Assert.Equal([("Start", window.Route.Points[0].Place)], Ends());
            await window.AddPoint(CourseRouteTests.At(2000, 1000), false);
            await window.AddPoint(CourseRouteTests.At(2000, 2500), false);
            Assert.Equal([("Start", window.Route.Points[0].Place), ("Finish", window.Route.Points[2].Place)], Ends());
            map.Center = CourseRouteTests.At(1000, 1500);
            map.ZoomLevel = 14;
            Pump();
            window.UpdateLayout();
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            Assert.Equal([("Start/Finish", window.Route.Points[0].Place)], Ends());
            Press(window, "UndoButton");
            Assert.Equal(["Start", "Finish"], Ends().Select(x => x.Item1));
        }

        [AvaloniaFact]
        public async Task A_drawn_course_is_saved_and_opens_again()
        {
            (Event e, Distance d) = SeedEvent();
            CourseWindow window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(1024, 1024), true);
            await window.AddPoint(CourseRouteTests.At(3072, 2048), true);
            string length = window.FindControl<TextBlock>("LengthText")!.Text!;

            Save(window);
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
            Save(again);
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

        [AvaloniaTheory]
        [InlineData("HelpButton")]
        [InlineData("ImportButton")]
        [InlineData("ExportButton")]
        [InlineData("UndoButton")]
        [InlineData("ClearButton")]
        [InlineData("NewCourseButton")]
        public void Tooltips_at_the_bottom_dont_cover_their_buttons(string name)
        {
            CourseWindow window = OpenCourse(SeedEvent().Distance);
            Button button = window.FindControl<Button>(name)!;
            button.IsVisible = true;
            window.UpdateLayout();

            Rect shown = AreaOfTip(button);
            Assert.False(shown.Intersects(AreaOf(button)), $"The tooltip at {shown} covers the button at {AreaOf(button)}.");
        }

        [AvaloniaFact]
        public async Task Importing_fills_an_empty_course_and_asks_before_replacing_one()
        {
            (Event e, Distance d) = SeedEvent();
            Segment near = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Near", "", "");
            Segment far = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 2, 0, 0, Constants.Distances.MILES, "Far", "", "");
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [near, far]));
            TextBlock message = window.FindControl<TextBlock>("MessageText")!;
            window.ImportCourse("a photo");
            Assert.Contains("couldn't be read", message.Text);
            window.ImportCourse("<gpx></gpx>");
            Assert.Contains("doesn't have a course", message.Text);
            Assert.Empty(window.Route.Points);

            window.ImportCourse(CourseRouteTests.OtherGpx(2));
            Assert.Contains("2 courses", message.Text);
            Assert.Empty(window.OwnedWindows);
            int imported = window.Route.Points.Count;
            Assert.True(4 < imported);

            Press(window, "ClearButton");
            await window.AddPoint(CourseRouteTests.At(1000, 1500), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1500), false);
            await window.AddPoint(CourseRouteTests.At(3000, 4000), false);
            CoursePins pins = window.Route.Pins;
            pins.Put(pins.Pins[0], pins.Passes(CourseRouteTests.At(2000, 1500))[0]);
            pins.Put(pins.Pins[1], pins.Passes(CourseRouteTests.At(3000, 3900))[0]);
            foreach (bool replace in new[] { false, true })
            {
                window.ImportCourse(CourseRouteTests.OtherGpx());
                Pump();
                DialogBox question = Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows));
                Press(question, replace ? "LeftButton" : "RightButton");
                Pump();
                Assert.Equal(replace ? imported : 3, window.Route.Points.Count);
            }
            // Segments stay where they were if the new course goes there.
            Assert.Equal((true, false), (null != window.Route.Pins.Pins[0].Place, null != window.Route.Pins.Pins[1].Place));
            Press(window, "UndoButton");
            Assert.Equal((3, true), (window.Route.Points.Count, null != window.Route.Pins.Pins[1].Place));
        }

        [AvaloniaFact]
        public async Task A_copied_events_course_is_locked_until_a_new_one_is_made()
        {
            (Event e, Distance d) = SeedEvent();
            Event copy = new("Copied Race", DateTime.Now.Ticks, "2031");
            Db.AddEvent(copy);
            copy.Identifier = Db.GetEventId(copy);
            Db.AddDistances([new Distance("5K", copy.Identifier)]);
            Distance copied = Db.GetDistances(copy.Identifier).Single();
            // The same place has another id in the copy, and the segment has no name to go by.
            int Location(Event at)
            {
                TimingLocation bridge = new(at.Identifier, "Bridge");
                return Db.AddTimingLocation(bridge);
            }
            Segment At(Event at, Distance on, int location) => new(at.Identifier, on.Identifier, location, 1, 0, 0, Constants.Distances.MILES, "", "", "");
            Segment first = At(e, d, Location(e)), second = At(copy, copied, Location(copy));
            Assert.NotEqual(first.LocationId, second.LocationId);

            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [first]));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            window.Route.ChangePins(pins => pins.Put(pins.Pins[0], 1000));
            string exported = window.Gpx();
            Save(window);
            Db.ShareCourse(Db.GetCourses(e.Identifier).Single().Identifier, copy.Identifier, copied.Identifier);

            window = Show(new CourseWindow(Db, copied, service.Data(), [second]));
            Assert.NotNull(window.Route.Pins.Pins[0].Place);
            Assert.Contains($"belongs to {e.YearCode} {e.Name}".Replace("  ", " "), window.FindControl<TextBlock>("MessageText")!.Text);
            bool Shown(string name) => window.FindControl<Control>(name)!.IsVisible;
            Assert.Equal((false, false, false, false, true, true),
                (Shown("SaveButton"), Shown("ImportButton"), Shown("ClearButton"), Shown("UndoButton"), Shown("ExportButton"), Shown("NewCourseButton")));
            Assert.Equal((false, false), (window.FindControl<ToggleSwitch>("DrawToggle")!.IsChecked, window.FindControl<ToggleSwitch>("DrawToggle")!.IsEnabled));

            Press(window, "NewCourseButton");
            Assert.True(Shown("SaveButton"));
            await window.AddPoint(CourseRouteTests.At(3000, 3000), false);
            Save(window);
            Pump();
            Assert.False(window.IsVisible);
            Assert.Equal((false, true), (Db.GetCourses(copy.Identifier).Single().IsShared, Db.GetCourses(e.Identifier).Single().Gpx == exported));

            // An exported course brings its segments back.
            window = Show(new CourseWindow(Db, copied, service.Data(), [second]));
            window.ImportCourse(exported);
            Pump();
            Press(Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows)), "LeftButton");
            Pump();
            Assert.Equal(2, window.Route.Points.Count);
            Assert.Equal(1000, window.Route.Pins.Pins[0].Along, 1.0);
        }

        [AvaloniaFact]
        public async Task Changing_a_course_that_copies_use_asks_first()
        {
            (Event e, Distance d) = SeedEvent();
            Event copy = new("Copied Race", DateTime.Now.Ticks, "2031");
            Db.AddEvent(copy);
            copy.Identifier = Db.GetEventId(copy);
            Db.AddDistances([new Distance("5K", copy.Identifier)]);
            CourseWindow window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            Save(window);
            Db.ShareCourse(Db.GetCourses(e.Identifier).Single().Identifier, copy.Identifier, Db.GetDistances(copy.Identifier).Single().Identifier);
            string before = Db.GetCourses(copy.Identifier).Single().Gpx;

            window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(3000, 3000), false);
            Save(window);
            Pump();
            DialogBox question = Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows));
            Assert.Contains("2031 Copied Race", DialogText(question));
            Assert.Equal(before, Db.GetCourses(copy.Identifier).Single().Gpx);
            Press(question, "LeftButton");
            Pump();
            KeepLength(window);
            Assert.False(window.IsVisible);
            Assert.NotEqual(before, Db.GetCourses(copy.Identifier).Single().Gpx);
        }

        [AvaloniaFact]
        public void Hill_shading_is_off_until_its_turned_on_and_brings_its_credit()
        {
            CourseWindow window = OpenCourse(SeedEvent().Distance);
            Control credit = window.FindControl<Control>("ShadingCredit")!;
            ToggleSwitch shading = window.FindControl<ToggleSwitch>("ShadingBox")!;
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            int layers = map.Children.Count;
            // Elevation comes from the same place, so it needs the credit too.
            Assert.Equal((false, true), (shading.IsChecked!.Value, credit.IsVisible));
            window.FindControl<ToggleSwitch>("ElevationToggle")!.IsChecked = false;
            Assert.False(credit.IsVisible);

            shading.IsChecked = true;
            Assert.Equal((layers + 1, true), (map.Children.Count, credit.IsVisible));
            shading.IsChecked = false;
            Assert.Equal((layers, false), (map.Children.Count, credit.IsVisible));
        }

        [AvaloniaFact]
        public void Satellite_photos_go_right_over_the_map_and_say_who_theyre_from()
        {
            CourseWindow window = OpenCourse(SeedEvent().Distance);
            HyperlinkButton credit = window.FindControl<HyperlinkButton>("PhotoCredit")!;
            ToggleSwitch satellite = window.FindControl<ToggleSwitch>("SatelliteToggle")!;
            ToggleSwitch shading = window.FindControl<ToggleSwitch>("ShadingBox")!;
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            Control[] before = [.. map.Children];
            Type[] Under() => [.. map.Children.Except(before).Cast<MapControl.MapTileLayer>().Select(x => x.TileSource!.GetType())];
            Assert.Equal((false, false), (satellite.IsChecked!.Value, credit.IsVisible));

            // They're in the same order whichever is turned on first.
            shading.IsChecked = true;
            satellite.IsChecked = true;
            Assert.Equal([typeof(SatelliteSource), typeof(HillShadingSource), typeof(VectorTileSource)], Under());
            shading.IsChecked = false;
            shading.IsChecked = true;
            Assert.Equal([typeof(SatelliteSource), typeof(HillShadingSource), typeof(VectorTileSource)], Under());
            // The map is first, and everything else is over the photos.
            Assert.Same(map.MapLayer, map.Children[0]);
            Assert.Equal(before.Skip(1), map.Children.Skip(4));
            Assert.Equal((true, "USGS The National Map"), (credit.IsVisible, credit.Content));
            Assert.False(before[0].IsVisible);

            shading.IsChecked = false;
            satellite.IsChecked = false;
            Assert.Equal(before, map.Children);
            Assert.Equal((false, true), (credit.IsVisible, before[0].IsVisible));
        }

        [AvaloniaFact]
        public async Task Places_without_a_photo_show_the_map()
        {
            service.PhotoZoom = 0;
            MapData data = service.Data();
            SatelliteSource source = new(data, new VectorTileSource(data));

            Assert.NotNull(await source.LoadImageAsync(14, 100, 50));
            Assert.Contains("https://map.test/v1/14/100/50.pbf", service.Requests);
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
            List<SegmentMarker> Shown() => [.. window.FindControl<MapControl.Map>("CourseMap")!.Children.OfType<SegmentMarker>().Where(x => x.IsVisible && !ENDS.Contains(x.Title))];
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
            Save(window);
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

            SegmentMarker marker = map.Children.OfType<SegmentMarker>().Single(x => !ENDS.Contains(x.Title));
            List<MenuItem> items = RightClick(pin.Place!, 10, marker.ContextMenu!);
            // It can be moved to the other time past, and the one it's at is marked.
            Assert.Equal(["Set Distance...", "Take Off the Course"], items.Skip(2).Select(x => x.Header));
            Assert.Equal([false, true], items.Take(2).Select(x => x.IsChecked));
            Assert.Equal(marker.DistanceText, items[1].Header);
            items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(items[0].Header, marker.DistanceText);
            Assert.True(window.Route.Pins.Pins[0].Along < window.Route.LengthMeters() / 2);
            window.Route.Undo();
            pin = window.Route.Pins.Pins[0];
            window.ChangeSegment(0, (_, _) => { });
            items = [.. items.Skip(2)];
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
            Assert.Equal(["Set Distance...", "Use the Map's Distance", "Take Off the Course"], items.Skip(2).Select(x => x.Header));
            items[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(window.Route.Pins.Pins[0].ByHand);
        }

        [AvaloniaFact]
        public void A_distance_without_segments_has_none_to_show_and_points_of_a_removed_loop_are_left_out()
        {
            (Event e, Distance d) = SeedEvent();
            Segment orphan = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Orphan", "", "") { ParentId = 99 };

            Assert.Empty(Show(new CourseWindow(Db, d, service.Data(), [orphan])).Route.Pins.Pins);
            Assert.False(OpenCourse(d).FindControl<Control>("SegmentsToggle")!.IsEnabled);
        }

        [AvaloniaFact]
        public async Task A_loop_is_put_on_the_map_once_and_saves_its_length_and_where_it_starts()
        {
            (Event e, Distance d) = SeedEvent();
            e.FinishMaxOccurrences = 6;
            Db.UpdateEvent(e);
            d.FinishOccurrence = 6;
            Db.UpdateDistance(d);
            int start = AddSegment(e, d, "Out", 1, 0);
            int loop = Db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 3,
            });
            int after = AddSegment(e, d, "Bridge", 5, 9);
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<DistanceSegmentHolderPart>().First()
                .FindControl<Button>("CourseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            CourseWindow window = AddedWindow<CourseWindow>();
            foreach ((double x, double y) in new[] { (0.0, 1000.0), (1000, 1000), (1000, 2000), (2000, 2000), (2000, 1000), (1000, 1000), (1000, 0) })
            {
                await window.AddPoint(CourseRouteTests.At(x, y), false);
            }
            int Index(int id) => window.Route.Pins.Pins.FindIndex(x => x.Segment.Identifier == id);
            List<double> passes = window.Route.Pins.Passes(CourseRouteTests.At(1000, 1000));
            Assert.Equal(2, passes.Count);
            window.ChangeSegment(Index(after), (pins, pin) => pins.Put(pin, window.Route.LengthMeters() - 200));
            Assert.Contains("every time through Pigtail", window.FindControl<TextBlock>("MessageText")!.Text);
            window.ChangeSegment(Index(start), (pins, pin) => pins.Put(pin, passes[0]));
            window.ChangeSegment(Index(loop), (pins, pin) => pins.Put(pin, passes[1]));

            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            List<SegmentMarker> markers = [.. map.Children.OfType<SegmentMarker>().Where(x => x.IsVisible && !ENDS.Contains(x.Title))];
            Assert.Equal(3, markers.Count);
            Assert.Contains(markers, x => x.DistanceText.EndsWith(", Pigtail starts"));
            Assert.Contains(markers, x => x.DistanceText.EndsWith(" long, 3 times"));
            Assert.Contains("with every loop", window.FindControl<TextBlock>("LengthText")!.Text);
            Assert.True(5 <= map.Children.OfType<MapControl.MapPolyline>().Single(x => "RouteLine" != x.Name).Locations!.Count());

            // It can't be saved with a segment partway through the loop.
            window.ChangeSegment(Index(after), (pins, pin) => pins.Put(pin, passes[0] + 100));
            Save(window);
            Pump();
            Assert.True(window.IsVisible);
            Assert.StartsWith("Bridge is partway through Pigtail.", window.FindControl<TextBlock>("MessageText")!.Text);
            window.ChangeSegment(Index(after), (pins, pin) => pins.Put(pin, window.Route.LengthMeters() - 200));
            double whole = window.Route.LengthMeters();
            Save(window);
            Pump();

            const double MILE = 1609.344;
            Dictionary<int, Segment> saved = SavedDb.GetSegments(e.Identifier).ToDictionary(x => x.Identifier);
            Assert.Equal(passes[0] / MILE, saved[start].CumulativeDistance, 0.006);
            Assert.Equal((passes[1] - passes[0]) / MILE, saved[loop].SegmentDistance, 0.006);
            Assert.Equal(saved[start].CumulativeDistance, saved[loop].CumulativeDistance, 0.0001);
            Assert.Equal((whole - 200 + 2 * (passes[1] - passes[0])) / MILE, saved[after].CumulativeDistance, 0.006);
        }

        [AvaloniaFact]
        public async Task Holding_shift_right_clicks_whats_under_a_segment()
        {
            (Event e, Distance d) = SeedEvent();
            Segment segment = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Bridge", "", "");
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [segment]));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1500, 1000);
            map.ZoomLevel = 14;
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(1500, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            List<string> RightClick(double x, double up, Avalonia.Input.RawInputModifiers held)
            {
                Pump();
                window.UpdateLayout();
                Avalonia.Point at = map.TranslatePoint(map.LocationToView(CourseRouteTests.At(x, 1000)), window)!.Value - new Avalonia.Point(0, up);
                window.MouseMove(at, held);
                window.MouseDown(at, Avalonia.Input.MouseButton.Right, held);
                window.MouseUp(at, Avalonia.Input.MouseButton.Right, held);
                Pump();
                ContextMenu? open = map.Children.Select(c => c.ContextMenu).SingleOrDefault(m => true == m?.IsOpen);
                List<string> items = [.. open?.Items.OfType<MenuItem>().Select(i => i.Header!.ToString()!) ?? []];
                open?.Close();
                return items;
            }
            void PutAt(double x) => window.ChangeSegment(0, (pins, pin) => pins.Put(pin, pins.Passes(CourseRouteTests.At(x, 1000))[0]));

            // Over a point.
            PutAt(1500);
            Assert.Equal(["Set Distance...", "Take Off the Course"], RightClick(1500, 4, Avalonia.Input.RawInputModifiers.None));
            List<string> point = RightClick(1500, 4, Avalonia.Input.RawInputModifiers.Shift);
            Assert.Contains("Delete Point", point);
            Assert.Contains("Set Segment Here", point);
            Assert.Contains("Take Bridge Off the Course", point);
            // Over the line.
            PutAt(750);
            List<string> line = RightClick(750, 4, Avalonia.Input.RawInputModifiers.Shift);
            Assert.Contains("Add Point Here", line);
            Assert.Contains("Set Segment Here", line);
            // Its label isn't over either.
            Assert.Empty(RightClick(750, 45, Avalonia.Input.RawInputModifiers.Shift));
            Assert.Equal(["Set Distance...", "Take Off the Course"], RightClick(750, 45, Avalonia.Input.RawInputModifiers.None));
        }

        [AvaloniaTheory]
        [InlineData(14)]
        [InlineData(17.3)]
        [InlineData(19)]
        public async Task The_halves_of_a_loops_pin_line_up_when_the_line_doesnt_quite_close(double zoom)
        {
            (Event e, Distance d) = SeedEvent();
            Segment start = new(1, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Out", "", "");
            Segment loop = new(2, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Long Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            };
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [start, loop], null, new Dictionary<Segment, Segment?> { [loop] = start }));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1003, 1007);
            map.ZoomLevel = zoom;
            foreach ((double x, double y) in new[] { (0.0, 1000.0), (1000, 1000), (1000, 2000), (2000, 2000), (2000, 1020), (1010, 1020) })
            {
                await window.AddPoint(CourseRouteTests.At(x, y), false);
            }
            window.Route.Pins.Put(window.Route.Pins.Pins[0], window.Route.Pins.Passes(CourseRouteTests.At(1000, 1000))[0]);
            // One that was saved before the line was joined there.
            Assert.True(window.Route.Pins.Put(window.Route.Pins.Pins[1], window.Route.LengthMeters()));
            Avalonia.Controls.Primitives.ToggleButton toggle = window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("SegmentsToggle")!;
            toggle.IsChecked = false;
            toggle.IsChecked = true;
            Pump();
            window.UpdateLayout();

            Avalonia.Point[] tips = [.. map.Children.OfType<SegmentMarker>().Where(x => x.IsVisible && !ENDS.Contains(x.Title))
                .Select(x => x.Children[1]).Select(x => x.TranslatePoint(new Avalonia.Point(11, x.Bounds.Height), window)!.Value)];

            Assert.Equal(2, tips.Length);
            Assert.Equal(tips[0].X, tips[1].X, 0.01);
            Assert.Equal(tips[0].Y, tips[1].Y, 0.01);
            // They're between the two ends.
            Avalonia.Point middle = map.TranslatePoint(map.LocationToView(CourseRouteTests.At(1005, 1010)), window)!.Value;
            Assert.Equal(middle.X, tips[0].X, 1.5);
            Assert.Equal(middle.Y, tips[0].Y, 1.5);
        }

        [AvaloniaFact]
        public async Task A_loop_can_be_put_back_where_its_points_were_joined()
        {
            (Event e, Distance d) = SeedEvent();
            Segment start = new(1, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Out", "", "");
            Segment loop = new(2, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            };
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [start, loop], null, new Dictionary<Segment, Segment?> { [loop] = start }));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1500, 1000);
            map.ZoomLevel = 14;
            foreach ((double x, double y) in new[] { (0.0, 1000.0), (1000, 1000), (1000, 2000), (2000, 2000), (2000, 1010), (1010, 1010), (1010, 0) })
            {
                await window.AddPoint(CourseRouteTests.At(x, y), false);
            }
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, window.Route.AlongTo(1)));
            window.ChangeSegment(0, (pins, pin) => pins.Remove(pin));
            Assert.All(window.Route.Pins.Pins, x => Assert.Null(x.Place));
            Pump();
            window.UpdateLayout();
            Avalonia.Point at = map.TranslatePoint(map.LocationToView(window.Route.Points[1].Place), window)!.Value;
            window.MouseMove(at);
            window.MouseDown(at, Avalonia.Input.MouseButton.Right);
            window.MouseUp(at, Avalonia.Input.MouseButton.Right);
            Pump();
            ContextMenu menu = map.Children.OfType<Avalonia.Controls.Shapes.Ellipse>().Select(x => x.ContextMenu!).Single(x => x.IsOpen);

            List<MenuItem> passes = [.. menu.Items.OfType<MenuItem>().Where(x => x.Header!.ToString()!.StartsWith("Set Segment Here"))];
            Assert.Equal(2, passes.Count);
            passes[0].Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();

            Assert.All(window.Route.Pins.Pins, x => Assert.NotNull(x.Place));
            Assert.Equal(window.Route.AlongTo(5), window.Route.Pins.Pins[1].Along, 0.01);
        }

        [AvaloniaFact]
        public async Task Moving_a_loops_finish_takes_its_start_along_and_fades_the_rest()
        {
            (Event e, Distance d) = SeedEvent();
            Segment start = new(1, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Out", "", "");
            Segment loop = new(2, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            };
            Segment bridge = new(3, e.Identifier, d.Identifier, 5, 1, 0, 0, Constants.Distances.MILES, "Bridge", "", "");
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [start, loop, bridge], null, new Dictionary<Segment, Segment?> { [loop] = start }));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1500, 1000);
            map.ZoomLevel = 14;
            foreach ((double x, double y) in new[] { (0.0, 1000.0), (2000, 1000), (2000, 2000), (1000, 2000), (1000, 1000), (2000, 1000) })
            {
                await window.AddPoint(CourseRouteTests.At(x, y), false);
            }
            List<double> passes = window.Route.Pins.Passes(CourseRouteTests.At(1200, 1000));
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, passes[0]));
            window.ChangeSegment(1, (pins, pin) => pins.Put(pin, passes[1]));
            window.ChangeSegment(2, (pins, pin) => pins.Put(pin, 100));
            Pump();
            window.UpdateLayout();
            List<SegmentMarker> markers = [.. map.Children.OfType<SegmentMarker>().Where(x => x.IsVisible && !ENDS.Contains(x.Title))];
            Avalonia.Point View(MapControl.Location place) => map.TranslatePoint(map.LocationToView(place), window)!.Value;
            // The finish's label is over the start's.
            Avalonia.Point grab = View(CourseRouteTests.At(1200, 1000)) - new Avalonia.Point(0, 95);
            Avalonia.Point to = grab + View(CourseRouteTests.At(1700, 1000)) - View(CourseRouteTests.At(1200, 1000));

            window.MouseMove(grab);
            window.MouseDown(grab, Avalonia.Input.MouseButton.Left);
            window.MouseMove(to, Avalonia.Input.RawInputModifiers.LeftMouseButton);
            Pump();
            Assert.Equal([1, 1, 0.35], markers.Select(x => x.Opacity));
            Assert.All(markers.Take(2), x => Assert.True(RoadNetwork.Haversine(MapControl.MapPanel.GetLocation(x)!, CourseRouteTests.At(1700, 1000)) < 5));
            window.MouseUp(to, Avalonia.Input.MouseButton.Left);
            Pump();

            Assert.All(markers, x => Assert.Equal(1, x.Opacity));
            Assert.True(window.Route.Pins.Pins[0].Along > passes[0] + 100);
            Assert.True(window.Route.Pins.Pins[1].Along > passes[1] + 100);
        }

        [AvaloniaTheory]
        [InlineData(1.3, Constants.Distances.MILES, 1, true)]
        [InlineData(1.609, Constants.Distances.KILOMETERS, 1, false)]
        [InlineData(0, Constants.Distances.MILES, 1, false)]
        [InlineData(1.3, Constants.Distances.MILES, 0, false)]
        public void The_segments_page_warns_when_a_lap_isnt_as_long_as_the_distance(double length, int unit, double official, bool warns)
        {
            (Event e, Distance d) = SeedEvent();
            e.EventType = Constants.Timing.EVENT_TYPE_TIME;
            e.FinishMaxOccurrences = 10;
            Db.UpdateEvent(e);
            d.DistanceValue = official;
            d.DistanceUnit = Constants.Distances.MILES;
            Db.UpdateDistance(d);
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, length, 0, unit, "Lap", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 5,
            });
            SegmentsPage page = new(MainWindow, Db);
            Host(page);

            List<string> found = page.CourseProblems().Warnings.FindAll(x => x.Contains("They should match"));

            Assert.Equal(warns ? [$"{d.Name}: Lap is 1.3 mi long, but the distance is set to 1 mi. They should match, since the distance is how long a lap is."] : [], found);
        }

        [AvaloniaFact]
        public async Task A_segment_taken_off_the_course_loses_its_distance()
        {
            (Event e, Distance d) = SeedEvent();
            Segment segment = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0.5, Constants.Distances.MILES, "Bridge", "", "");
            Dictionary<Segment, double> changed = [];
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [segment], x => changed = x));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            CoursePin Pin() => window.Route.Pins.Pins[0];
            Assert.NotNull(window.Route.Pins.Spot(Pin()));

            window.ChangeSegment(0, (pins, pin) => pins.Remove(pin));
            Assert.Null(window.Route.Pins.Spot(Pin()));
            Assert.Contains("1 segment isn't on the course", window.FindControl<TextBlock>("MessageText")!.Text);
            Press(window, "UndoButton");
            Assert.NotNull(window.Route.Pins.Spot(Pin()));
            window.ChangeSegment(0, (pins, pin) => pins.Remove(pin));
            Save(window);

            Assert.Equal((segment, 0.0), (Assert.Single(changed).Key, changed.Values.Single()));
        }

        [AvaloniaFact]
        public async Task In_a_time_based_race_saving_checks_the_loop_against_the_distance()
        {
            (Event e, Distance d) = SeedEvent();
            e.EventType = Constants.Timing.EVENT_TYPE_TIME;
            Db.UpdateEvent(e);
            d.DistanceValue = 5;
            d.DistanceUnit = Constants.Distances.MILES;
            Db.UpdateDistance(d);
            Segment loop = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Lap", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 10,
            };
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [loop]));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(1500, 1000), false);
            string Length() => window.FindControl<TextBlock>("LengthText")!.Text!;
            Assert.StartsWith("Drawn: ", Length());
            Assert.DoesNotContain("/", Length());
            // The lap finishes once it's back at the start.
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            double miles = Math.Round(window.Route.LengthMeters() / 1609.344, 2);
            Assert.StartsWith($"Lap: {miles:0.00} / 5 mi", Length());
            Assert.DoesNotContain("every loop", Length());
            Assert.Contains("isn't as long as the distance", window.FindControl<TextBlock>("MessageText")!.Text);

            PressSave(window);
            Pump();
            DialogBox question = Assert.IsType<DialogBox>(Assert.Single(window.OwnedWindows));
            Assert.StartsWith($"Lap is {miles:0.##} mi, but {d.Name} is set to 5 mi.", DialogText(question));
            Press(question, "LeftButton");
            Pump();

            Assert.Equal(miles, SavedDb.GetDistance(d.Identifier)!.DistanceValue);
            window = Show(new CourseWindow(Db, d, service.Data(), [loop]));
            Assert.True(window.Route.Pins.Fitted);
        }

        [AvaloniaFact]
        public async Task Right_clicking_only_offers_a_loop_and_its_points_where_they_can_go()
        {
            (Event e, Distance d) = SeedEvent();
            Segment start = new(1, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Out", "", "");
            Segment loop = new(2, e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            };
            Segment aid = new(3, e.Identifier, d.Identifier, 5, 1, 0, 0, Constants.Distances.MILES, "Aid", "", "") { ParentId = 2 };
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [start, loop, aid], null, new Dictionary<Segment, Segment?> { [loop] = start }));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1500, 1000);
            map.ZoomLevel = 14;
            // There, back, and there again.
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            Pump();
            window.UpdateLayout();
            List<MenuItem> RightClick()
            {
                // Their labels can cover the line.
                window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("SegmentsToggle")!.IsChecked = false;
                window.UpdateLayout();
                ContextMenu menu = window.FindControl<MapControl.MapPolyline>("RouteLine")!.ContextMenu!;
                Avalonia.Point at = map.TranslatePoint(map.LocationToView(CourseRouteTests.At(1000, 1000)), window)!.Value;
                window.MouseMove(at);
                window.MouseDown(at, Avalonia.Input.MouseButton.Right);
                window.MouseUp(at, Avalonia.Input.MouseButton.Right);
                Pump();
                Assert.True(menu.IsOpen);
                List<MenuItem> items = [.. menu.Items.OfType<MenuItem>()];
                menu.Close();
                return items;
            }
            List<(string, bool)> Offered(int pass) => [.. RightClick().FindAll(x => x.Header!.ToString()!.StartsWith("Set Segment Here"))[pass]
                .Items.OfType<MenuItem>().Select(x => (x.Header!.ToString()!, x.IsEnabled))];

            Assert.Equal([("Out", true), ("Pigtail Finish (put Out on the course first)", false), ("Aid (put Pigtail on the course first)", false)], Offered(0));
            void Start(double x) => window.ChangeSegment(0, (pins, pin) => pins.Put(pin, pins.Passes(CourseRouteTests.At(x, 1000))[0]));
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, window.Route.LengthMeters() - 100));
            Assert.Equal(("Pigtail Finish (the course doesn't come back to where it starts)", false), Offered(0)[1]);
            // The finish is added where the course comes back.
            Start(1000);
            Assert.All(new int[] { 0, 1 }, x => Assert.StartsWith("Pigtail Finish (now ", Offered(x)[1].Item1));
            Assert.DoesNotContain("couldn't finish", Offered(0)[0].Item1);
            Assert.EndsWith("(Pigtail couldn't finish after this)", Offered(1)[0].Item1);
            window.ChangeSegment(1, (pins, pin) => pins.Remove(pin));
            Assert.Equal([("Pigtail Finish", true), ("Pigtail Finish", true)], new int[] { 0, 1 }.Select(x => Offered(x)[1]));
            window.ChangeSegment(1, (pins, pin) => pins.Put(pin, 0));
            // The finish goes with the start.
            Start(1500);
            Assert.Equal(("Pigtail Finish (this isn't where it starts)", false), Offered(0)[1]);
            Assert.Equal(("Aid (this isn't in Pigtail)", false), Offered(0)[2]);
            Start(500);
            Assert.Equal(("Aid", true), Offered(0)[2]);
            Assert.Equal(("Aid", true), Offered(1)[2]);

            // The recorded lap between the two times past is taken out.
            double before = window.Route.LengthMeters();
            MenuItem lap = RightClick().Single(x => "Take Out Extra Lap" == x.Header!.ToString()).Items.OfType<MenuItem>().Single();
            lap.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            Assert.True(window.Route.LengthMeters() < before / 2);
        }

        [AvaloniaFact]
        public void The_segments_page_opens_it_for_a_distance()
        {
            SeedEvent();
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            DistanceSegmentHolderPart row = page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<DistanceSegmentHolderPart>().First();

            row.FindControl<Button>("CourseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();

            Assert.True(AddedWindow<CourseWindow>().IsVisible);
        }

        private static ElevationChart Chart(CourseWindow window) => window.FindControl<ElevationChart>("Chart")!;

        private static string Text(CourseWindow window, string name) => window.FindControl<TextBlock>(name)!.Text ?? "";

        [AvaloniaFact]
        public async Task Heights_show_while_drawing_and_are_saved_with_the_course()
        {
            (Event e, Distance d) = SeedEvent();
            d.DistanceUnit = Constants.Distances.MILES;
            // The ground goes up to the east, a meter every pixel of the tiles.
            service.Ground = (x, _) => x % 1000;
            CourseWindow window = OpenCourse(d);
            Assert.Null(Chart(window).Profile);
            Assert.Equal("Shows once there's a course.", Text(window, "ClimbNote"));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            Assert.Null(Chart(window).Profile);
            await window.AddPoint(CourseRouteTests.At(1000, 1000), false);

            ElevationProfile profile = Chart(window).Profile!;
            Assert.Equal(window.Route.LengthMeters(), profile.LengthMeters, 3);
            Assert.StartsWith("↑ ", Text(window, "ClimbText"));
            Assert.Contains(" ft", Text(window, "ClimbText"));
            Assert.StartsWith("Between ", Text(window, "ClimbNote"));

            // A longer line has more heights, and undoing goes back.
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            Assert.True(profile.LengthMeters < Chart(window).Profile!.LengthMeters);
            Press(window, "UndoButton");
            await window.Heights;
            Assert.Equal(profile.Heights, Chart(window).Profile!.Heights);

            // Pointing at the chart shows where that is.
            Avalonia.Point middle = Chart(window).TranslatePoint(new Avalonia.Point(Chart(window).Bounds.Width / 2, 40), window)!.Value;
            window.MouseMove(middle);
            Border spot = Assert.Single(window.FindControl<MapControl.Map>("CourseMap")!.Children.OfType<Border>(), x => x.Width == 14);
            Assert.True(spot.IsVisible);
            Assert.Equal(window.Route.LengthMeters() / 2, RoadNetwork.Haversine(window.Route.Points[0].Place, MapControl.MapPanel.GetLocation(spot)!), 5.0);
            window.MouseMove(new Avalonia.Point(5, 5));
            Assert.False(spot.IsVisible);

            Save(window);
            Assert.False(window.IsVisible);
            string saved = Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx;
            Assert.Contains("<ele>", saved);

            // They come with the course, so they aren't looked up again.
            service.Requests.Clear();
            CourseWindow again = OpenCourse(d);
            Assert.True(again.Heights.IsCompleted);
            Assert.Equal(profile.Heights.Length, Chart(again).Profile!.Heights.Length);
            string[] asked;
            // The map is still getting its tiles.
            lock (service.Requests) asked = [.. service.Requests];
            Assert.DoesNotContain(asked, x => x.Contains("/shading/"));
            Assert.Equal(saved, again.Gpx());
            // Nothing is shown once it's cleared.
            Press(again, "ClearButton");
            Assert.Null(Chart(again).Profile);
        }

        [AvaloniaFact]
        public async Task A_course_is_saved_without_heights_when_they_cant_be_downloaded()
        {
            (Event e, Distance d) = SeedEvent();
            service.Ground = null;
            CourseWindow window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(1000, 1000), false);
            Assert.Equal("Heights couldn't be downloaded.", Text(window, "ClimbNote"));
            Save(window);
            Assert.False(window.IsVisible);
            Assert.DoesNotContain("<ele>", Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx);

            // They're found the next time it's opened.
            service.Ground = (_, _) => 50;
            CourseWindow again = OpenCourse(d);
            await again.Heights;
            Assert.All(Chart(again).Profile!.Heights, x => Assert.Equal(50, x));
        }

        [AvaloniaFact]
        public async Task Saving_right_after_drawing_waits_for_the_heights()
        {
            (Event e, Distance d) = SeedEvent();
            using ManualResetEventSlim ready = new(false);
            service.Ground = (_, _) =>
            {
                ready.Wait(5000);
                return 20;
            };
            CourseWindow window = OpenCourse(d);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            Task drawn = window.AddPoint(CourseRouteTests.At(1000, 1000), false);
            await WaitUntil(() => window.FindControl<Button>("SaveButton")!.IsEnabled && !window.Heights.IsCompleted, because: "the line to be drawn");
            Press(window, "SaveButton");
            Pump();
            Assert.True(window.IsVisible);
            Assert.Equal("Finding heights...", Text(window, "LengthText"));
            Assert.Empty(SavedDb.GetCourses(e.Identifier));

            ready.Set();
            await drawn;
            await WaitUntil(() => window.OwnedWindows.Count > 0 || !window.IsVisible, because: "saving to carry on");
            KeepLength(window);
            Assert.Contains("<ele>20.0</ele>", Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx);
        }

        [AvaloniaFact]
        public async Task Climb_counts_every_time_through_a_loop()
        {
            (Event e, Distance d) = SeedEvent();
            d.DistanceUnit = Constants.Distances.KILOMETERS;
            Segment loop = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Pigtail", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 3,
            };
            service.Ground = (x, _) => x % 1000;
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [loop]));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(1000, 1000), false);
            // It isn't back at the start, so the loop isn't on the course.
            Assert.DoesNotContain("every loop", Text(window, "ClimbNote"));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            Assert.NotNull(window.Route.Pins.Pins[0].Place);

            double once = Chart(window).Profile!.Climb(0, window.Route.LengthMeters(), []).Up;
            Assert.True(10 < once);
            Assert.Contains("every loop", Text(window, "ClimbNote"));
            Assert.StartsWith($"↑ {once * 3:#,0} m ", Text(window, "ClimbText"));
            // The chart has each time through it.
            double lap = window.Route.LengthMeters();
            Assert.Equal(["Pigtail 1", "Pigtail 2", "Pigtail 3"], Chart(window).Marks.Select(x => x.Name));
            Assert.All(Chart(window).Marks.Select((x, i) => x.Run - lap * (i + 1)), x => Assert.Equal(0, x, 1.0));
            Assert.Equal(lap * 3, Chart(window).Parts[^1].End, 1.0);
            window.FindControl<ToggleSwitch>("SegmentsToggle")!.IsChecked = false;
            Assert.Empty(Chart(window).Marks);
        }

        [AvaloniaFact]
        public async Task The_chart_names_a_loop_run_twice_to_the_finish_like_results_do()
        {
            (Event e, Distance d) = SeedEvent();
            d.FinishOccurrence = 2;
            Segment loop = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Half", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            };
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [loop]));
            foreach (int x in new[] { 0, 1000, 0 })
            {
                await window.AddPoint(CourseRouteTests.At(x, 1000), false);
            }

            Assert.Equal(["Half", "Half 2"], Chart(window).Marks.Select(x => x.Name));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Saving_asks_before_it_changes_a_distance_and_can_keep_it(bool change)
        {
            (Event e, Distance d) = SeedEvent();
            Segment moved = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0.5, Constants.Distances.MILES, "Bridge", "", "");
            Segment blank = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 2, 0, 0, Constants.Distances.MILES, "New", "", "");
            Dictionary<Segment, double> changed = [];
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [moved, blank], x => changed = x));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, window.Route.LengthMeters() * 0.9));
            window.ChangeSegment(1, (pins, pin) => pins.Put(pin, window.Route.LengthMeters() * 0.95));
            string shown = $"{window.Route.Pins.SegmentDistance(window.Route.Pins.Pins[0]):0.00}";
            PressSave(window);
            Pump();
            KeepLength(window);

            // Nothing's saved yet, and one that didn't have a distance isn't asked about.
            Assert.Empty(Db.GetCourses(e.Identifier));
            Assert.Equal($"Saving this course changes this segment's distance:\n\nBridge: 0.50 mi to {shown} mi", DistancesQuestion(window)!.FindControl<TextBlock>("MessageBox")!.Text);
            AnswerDistances(window, change);

            Assert.False(window.IsVisible);
            Assert.Equal(change, changed.ContainsKey(moved));
            Assert.True(changed[blank] > 0);
            CourseFile.SavedPin saved = CourseFile.FromGpx(Assert.Single(Db.GetCourses(e.Identifier)).Gpx).Pins.Single(x => "Bridge" == x.Name);
            Assert.Equal((change ? changed[moved] : 0.5) * 1609.344, saved.Meters, 0.01);
        }

        [AvaloniaFact]
        public async Task A_distance_typed_on_the_map_isnt_asked_about()
        {
            (Event e, Distance d) = SeedEvent();
            Segment segment = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0.5, Constants.Distances.MILES, "Bridge", "", "");
            Dictionary<Segment, double> changed = [];
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [segment], x => changed = x));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            Assert.Equal("", window.SetDistance(0, "0.6"));
            PressSave(window);
            Pump();
            KeepLength(window);

            Assert.Null(DistancesQuestion(window));
            Assert.Equal(0.6, changed[segment]);
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Dropping_a_segment_where_the_course_passes_twice_asks_which_by_distance(bool twice)
        {
            (Event e, Distance d) = SeedEvent();
            Segment segment = new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 0, Constants.Distances.MILES, "Bridge", "", "");
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data(), [segment]));
            MapControl.Map map = window.FindControl<MapControl.Map>("CourseMap")!;
            map.Center = CourseRouteTests.At(1500, 1000);
            map.ZoomLevel = 14;
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            if (twice)
            {
                await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            }
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, pins.Passes(CourseRouteTests.At(1000, 1000))[0]));
            Pump();
            window.UpdateLayout();
            Avalonia.Point At(double x) => map.TranslatePoint(map.LocationToView(CourseRouteTests.At(x, 1000)), window)!.Value - new Avalonia.Point(0, 10);

            window.MouseMove(At(1000));
            window.MouseDown(At(1000), Avalonia.Input.MouseButton.Left);
            window.MouseMove(At(1300));
            window.MouseUp(At(1300), Avalonia.Input.MouseButton.Left);
            Pump();

            if (!twice)
            {
                Assert.Null(window.PassMenu);
                return;
            }
            List<MenuItem> passes = [.. window.PassMenu!.Items.OfType<MenuItem>()];
            Assert.Equal([true, false], passes.Select(x => x.IsChecked));
            Assert.All(passes, x => Assert.Matches(@"^\d+\.\d\d mi$", x.Header!.ToString()));
            double line = window.Route.LengthMeters();
            Assert.True(window.Route.Pins.Pins[0].Along < line / 2);
            passes[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(window.Route.Pins.Pins[0].Along > line / 2);
            Assert.Equal(passes[1].Header, map.Children.OfType<SegmentMarker>().Single(x => "Bridge" == x.Title).DistanceText);
        }

        // A distance with a map, and a segment that was put on it on the way out instead of the way back.
        private (Event Event, Distance Distance, int Segment) SeedWrongPass()
        {
            AllowDialogs();
            (Event e, Distance d) = SeedEvent();
            // The course is about 1.5 miles out and back, so the other time past it is at 0.89.
            int id = AddSegment(e, d, "Bridge", 1, 0.62);
            CourseFile file = new() { Name = "Course" };
            file.Track.AddRange([CourseRouteTests.At(0, 1000), CourseRouteTests.At(3000, 1000), CourseRouteTests.At(0, 1000)]);
            file.Points.AddRange([new(0, false), new(1, false), new(2, false)]);
            file.Pins.Add(new CourseFile.SavedPin("Bridge", Constants.Timing.LOCATION_FINISH, 1, CourseRouteTests.At(1000, 1000), 1000, 0.62 * 1609.344, false));
            Db.SaveCourse(new Course(e.Identifier, d.Identifier, file.ToGpx()));
            return (e, d, id);
        }

        private double SavedAlong(Event e) => CourseFile.FromGpx(Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx).Pins.Single().Along;

        private SegmentsPage TypeDistance(int segment, string distance)
        {
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<SegmentPart>().Single(x => x.MySegment.Identifier == segment).FindControl<TextBox>("CumDistance")!.Text = distance;
            page.KeyboardCtrlS();
            Pump();
            return page;
        }

        [AvaloniaFact]
        public void Saving_segments_moves_them_on_the_map()
        {
            (Event e, _, int id) = SeedWrongPass();
            TypeDistance(id, "0.89");

            Assert.InRange(SavedAlong(e), 1400, 1460);
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public void Saving_segments_says_when_one_isnt_on_the_map()
        {
            (Event e, _, int id) = SeedWrongPass();
            string before = Db.GetCourses(e.Identifier)[0].Gpx;
            TypeDistance(id, "20");

            Assert.Contains("Bridge's distance isn't anywhere on the map.", DialogText(Assert.Single(OpenDialogs())));
            Assert.Equal(before, Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx);
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Saving_segments_asks_before_changing_a_map_another_event_uses(bool change)
        {
            (Event e, Distance d, int id) = SeedWrongPass();
            Event next = AddEvent("Next Year");
            Distance same = AddDistance(next.Identifier, d.Name);
            Db.ShareCourse(Db.GetCourses(e.Identifier)[0].Identifier, next.Identifier, same.Identifier);
            TypeDistance(id, "0.89");

            DialogBox question = Assert.Single(OpenDialogs());
            Assert.Contains("Next Year", DialogText(question));
            Assert.InRange(SavedAlong(e), 999, 1001);
            Answer(question, change);
            Pump();
            Assert.InRange(SavedAlong(e), change ? 1400 : 999, change ? 1460 : 1001);
            Assert.Equal(SavedAlong(e), SavedAlong(next));
        }

        private static List<string> PinNames(string gpx) => [.. CourseFile.FromGpx(gpx).Pins.Select(x => x.Name)];

        /// <summary>Whether leaving the page saves its changes doesn't matter, since removing a segment is saved right away.</summary>
        [AvaloniaTheory]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(true, false, false)]
        public void Removing_segments_takes_them_off_the_map(bool another, bool clear, bool saveOnLeaving)
        {
            (Event e, Distance d, int id) = SeedWrongPass();
            Db.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, saveOnLeaving ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
            if (another)
            {
                AddSegment(e, d, "Turn", 2, 0.9);
                Db.SaveCourse(new Course(e.Identifier, d.Identifier,
                    CourseSegments.Fit(e, d, Db.GetSegments(e.Identifier), Db.GetTimingLocations(e.Identifier), Db.GetCourses(e.Identifier)[0].Gpx).Gpx));
                Assert.Equal(["Bridge", "Turn"], PinNames(Db.GetCourses(e.Identifier)[0].Gpx).Order());
            }
            SegmentsPage page = new(MainWindow, Db);
            Host(page);

            if (clear)
            {
                page.ClearSegments(d.Identifier);
                Pump();
                foreach (DialogBox question in OpenDialogs())
                {
                    Answer(question, true);
                }
            }
            else
            {
                page.RemoveSegment(page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<SegmentPart>().Single(x => x.MySegment.Identifier == id).MySegment);
            }
            Pump();
            page.Closing();
            Pump();

            string[] left = another ? ["Turn"] : [];
            Assert.Equal(left, SavedDb.GetSegments(e.Identifier).Select(x => x.Name));
            Assert.Equal(left, PinNames(Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx));
            Assert.Equal(left, PinNames(Assert.Single(CourseUpload.ToSend(Db, e, ["a", "b"]).Courses).Gpx));
        }
    }
}
