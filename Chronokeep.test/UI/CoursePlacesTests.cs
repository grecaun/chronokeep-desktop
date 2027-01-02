using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Test.Maps;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Courses;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Adding points of interest and segments from the course map.</summary>
    public class CoursePlacesTests : UiTestBase
    {
        private readonly MapTestData service = new() { Ground = (_, _) => 10 };

        private static MapControl.Map Map(CourseWindow window) => window.FindControl<MapControl.Map>("CourseMap")!;

        private static async Task Draw(CourseWindow window)
        {
            Map(window).Center = CourseRouteTests.At(1500, 1000);
            Map(window).ZoomLevel = 14;
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            await window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            Settle(window);
        }

        private static void Settle(CourseWindow window)
        {
            Pump();
            window.UpdateLayout();
        }

        private static Avalonia.Point View(CourseWindow window, double x, double y) =>
            Map(window).TranslatePoint(Map(window).LocationToView(CourseRouteTests.At(x, y)), window)!.Value;

        private static List<MenuItem> RightClick(CourseWindow window, double x, double y, ContextMenu menu, double up = 0)
        {
            Avalonia.Point at = View(window, x, y) - new Avalonia.Point(0, up);
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Pump();
            Assert.True(menu.IsOpen);
            List<MenuItem> output = [.. menu.Items.OfType<MenuItem>()];
            menu.Close();
            Pump();
            return output;
        }

        private static void Pick(CourseWindow window, List<MenuItem> items, string name)
        {
            items.Single(x => x.Header!.ToString()!.StartsWith(name)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Settle(window);
        }

        private static T Part<T>(CourseWindow window, string name) where T : Control => window.Form!.Children.OfType<T>().Single(x => x.Name == name);

        private static void Tick(CourseWindow window, params string[] names)
        {
            foreach (CheckBox box in window.Form!.Children.OfType<WrapPanel>().Single().Children.OfType<CheckBox>())
            {
                box.IsChecked = names.Contains(box.Content);
            }
        }

        private static void Finish(CourseWindow window)
        {
            Part<Button>(window, "FormDone").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle(window);
        }

        private static List<PlaceMarker> Places(CourseWindow window) => [.. Map(window).Children.OfType<PlaceMarker>()];

        private static void Save(CourseWindow window)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(5);
            while (!window.Heights.IsCompleted && DateTime.UtcNow < end)
            {
                Pump();
                Thread.Sleep(5);
            }
            window.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            // The line isn't as long as the distance.
            Press("Use ", "RightButton");
            // Segments that had a distance get the map's.
            Press("Change Distances", "LeftButton");

            void Press(string asked, string answer)
            {
                window.OwnedWindows.OfType<DialogBox>().FirstOrDefault(x => x.FindControl<Button>("LeftButton")!.Content!.ToString()!.StartsWith(asked))
                    ?.FindControl<Button>(answer)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
            }
        }

        [AvaloniaFact]
        public async Task A_course_cant_be_cleared_while_its_being_saved()
        {
            (Event e, Distance d) = SeedEvent();
            using ManualResetEventSlim gate = new(false);
            // One wait is enough, this is asked for every spot on a tile.
            bool waited = false;
            MapTestData slow = new() { Ground = (_, _) => { waited = waited || gate.Wait(5000) || true; return 10; } };
            CourseWindow window = Show(new CourseWindow(Db, d, slow.Data()));
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            // Heights are looked up once there's a line, and saving waits for them.
            Task adding = window.AddPoint(CourseRouteTests.At(3000, 1000), false);
            Settle(window);
            window.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.False(window.Heights.IsCompleted);

            window.FindControl<Button>("ClearButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, window.Route.Points.Count);
            gate.Set();
            await WaitUntil(() =>
            {
                window.OwnedWindows.OfType<DialogBox>().FirstOrDefault()?.FindControl<Button>("RightButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return !window.IsVisible;
            }, because: "the course to be saved");
            await adding;

            Assert.Single(SavedDb.GetCourses(e.Identifier));
        }

        [AvaloniaFact]
        public async Task A_point_of_interest_is_added_changed_and_deleted_with_a_right_click()
        {
            (Event e, Distance d) = SeedEvent();
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data()));
            await Draw(window);

            // Off the course.
            Pick(window, RightClick(window, 1500, 1800, Map(window).ContextMenu!), "Add Point of Interest");
            Assert.Equal("Name", Part<TextBox>(window, "PlaceName").PlaceholderText);
            Finish(window);
            Assert.Empty(window.Route.Places);
            Assert.Contains(window.Form!.Children.OfType<TextBlock>(), x => x.IsVisible && x.Text == "Enter a name or pick what's there.");
            Tick(window, "Restroom", "Aid Station", "Spectator Spot");
            // What it's called without a name.
            Assert.Equal("Aid Station", Part<TextBox>(window, "PlaceName").PlaceholderText);
            Finish(window);
            Assert.Null(window.Form);
            PointOfInterest place = Assert.Single(window.Route.Places);
            Assert.Equal(("", PlaceTypes.Aid | PlaceTypes.Restroom | PlaceTypes.Spectator), (place.Name, place.Types));
            Assert.True(RoadNetwork.Haversine(CourseRouteTests.At(1500, 1800), place.Place) < 5);
            Assert.Equal("Aid Station", Assert.Single(Places(window)).Title);

            // On the line and on a point too.
            Assert.Contains(RightClick(window, 1000, 1000, window.FindControl<MapControl.MapPolyline>("RouteLine")!.ContextMenu!), x => x.Header!.ToString() == "Add Point of Interest...");
            Assert.Contains(RightClick(window, 3000, 1000, Map(window).Children.OfType<Avalonia.Controls.Shapes.Ellipse>().Last().ContextMenu!), x => x.Header!.ToString() == "Add Point of Interest...");

            List<MenuItem> items = RightClick(window, 1500, 1800, Places(window)[0].ContextMenu!);
            Assert.Equal(["Edit...", "Delete"], items.Select(x => x.Header));
            Pick(window, items, "Edit");
            Part<TextBox>(window, "PlaceName").Text = "Big Tent";
            // It can't be for spectators and not.
            List<CheckBox> boxes = [.. window.Form!.Children.OfType<WrapPanel>().Single().Children.OfType<CheckBox>()];
            CheckBox watch = boxes.Single(x => "Spectator Spot".Equals(x.Content));
            CheckBox stay = boxes.Single(x => "No Spectators".Equals(x.Content));
            Assert.Equal((true, false), (watch.IsChecked, stay.IsChecked));
            stay.IsChecked = true;
            Assert.Equal((false, true), (watch.IsChecked, stay.IsChecked));
            watch.IsChecked = true;
            Assert.Equal((true, false), (watch.IsChecked, stay.IsChecked));
            Tick(window, "Water");
            Finish(window);
            Assert.Equal(("Big Tent", PlaceTypes.Water), (window.Route.Places[0].Name, window.Route.Places[0].Types));
            Assert.Equal("Big Tent", Assert.Single(Places(window)).Title);
            Pick(window, RightClick(window, 1500, 1800, Places(window)[0].ContextMenu!), "Delete");
            Assert.Empty(Places(window));
            window.FindControl<Button>("UndoButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Single(Places(window));

            Save(window);
            Assert.False(window.IsVisible);
            Assert.Equal("Big Tent", Assert.Single(CourseFile.FromGpx(Assert.Single(SavedDb.GetCourses(e.Identifier)).Gpx).Places).Name);
        }

        [AvaloniaFact]
        public async Task A_point_of_interest_is_dragged_without_adding_to_the_course_and_can_be_hidden()
        {
            (_, Distance d) = SeedEvent();
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data()));
            await Draw(window);
            window.ChangePlaces(places => places.Add(new PointOfInterest("Lot", PlaceTypes.Parking, CourseRouteTests.At(1500, 1800))));
            Settle(window);
            void Drag(double x, double y, double toX, double toY)
            {
                window.MouseMove(View(window, x, y));
                window.MouseDown(View(window, x, y), MouseButton.Left);
                window.MouseMove(View(window, toX, toY));
                window.MouseUp(View(window, toX, toY), MouseButton.Left);
                Settle(window);
            }

            Drag(1500, 1800, 2000, 2200);
            Assert.True(RoadNetwork.Haversine(CourseRouteTests.At(2000, 2200), window.Route.Places[0].Place) < 5);
            // Clicking it doesn't draw to it.
            window.MouseDown(View(window, 2000, 2200), MouseButton.Left);
            window.MouseUp(View(window, 2000, 2200), MouseButton.Left);
            Settle(window);
            Assert.Equal(2, window.Route.Points.Count);
            window.FindControl<Button>("UndoButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(RoadNetwork.Haversine(CourseRouteTests.At(1500, 1800), window.Route.Places[0].Place) < 1);

            ToggleSwitch toggle = window.FindControl<ToggleSwitch>("PlacesToggle")!;
            toggle.IsChecked = false;
            Assert.Empty(Places(window));
            Assert.Single(window.Route.Places);
            // Adding one shows them again.
            window.ChangePlaces(places => places.Add(new PointOfInterest("", PlaceTypes.Water, CourseRouteTests.At(500, 1800))));
            Assert.Equal((true, 2), (toggle.IsChecked, Places(window).Count));
        }

        [AvaloniaFact]
        public void Points_of_interest_arent_saved_without_a_course()
        {
            (Event e, Distance d) = SeedEvent();
            CourseWindow window = Show(new CourseWindow(Db, d, service.Data()));
            window.ChangePlaces(places => places.Add(new PointOfInterest("", PlaceTypes.Water, CourseRouteTests.At(500, 1800))));
            Assert.True(window.FindControl<Button>("ClearButton")!.IsEnabled);
            Save(window);
            Assert.True(window.IsVisible);
            Assert.StartsWith("Draw the course before saving", window.FindControl<TextBlock>("MessageText")!.Text);
            Assert.Empty(SavedDb.GetCourses(e.Identifier));
        }

        private (SegmentsPage Page, CourseWindow Window) OpenFromPage()
        {
            SegmentsPage page = new(MainWindow, Db);
            Host(page);
            page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<DistanceSegmentHolderPart>().First()
                .FindControl<Button>("CourseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            return (page, AddedWindow<CourseWindow>());
        }

        [AvaloniaFact]
        public async Task A_distances_first_segment_can_be_added_from_the_map()
        {
            (Event e, Distance d) = SeedEvent();
            int aid = Db.AddTimingLocation(new TimingLocation(-1, e.Identifier, "Aid", 2, 0));
            (SegmentsPage page, CourseWindow window) = OpenFromPage();
            await Draw(window);
            Assert.False(window.FindControl<ToggleSwitch>("SegmentsToggle")!.IsEnabled);

            Pick(window, RightClick(window, 1500, 1000, window.FindControl<MapControl.MapPolyline>("RouteLine")!.ContextMenu!), "New Segment Here");
            Finish(window);
            Assert.Empty(window.Route.Pins.Pins);
            Part<TextBox>(window, "SegmentName").Text = " Bridge ";
            // Somewhere other than the start or finish is picked first.
            Assert.Equal(("Aid", 1), (Part<ComboBox>(window, "SegmentLocation").SelectedItem, Part<ComboBox>(window, "SegmentOccurrence").SelectedItem));
            Finish(window);
            Assert.True(window.FindControl<ToggleSwitch>("SegmentsToggle")!.IsEnabled);
            Assert.Contains(Map(window).Children.OfType<SegmentMarker>(), x => x is { IsVisible: true, Title: "Bridge" });
            window.FindControl<Button>("UndoButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.DoesNotContain(Map(window).Children.OfType<SegmentMarker>(), x => x.Title == "Bridge");
            Assert.False(window.FindControl<ToggleSwitch>("SegmentsToggle")!.IsEnabled);

            window.AskSegment(window.Route.LengthMeters() / 2);
            Part<TextBox>(window, "SegmentName").Text = "Bridge";
            Finish(window);
            window.AskSegment(window.Route.LengthMeters() * 0.75);
            Part<TextBox>(window, "SegmentName").Text = "Tower";
            Assert.Equal(2, Part<ComboBox>(window, "SegmentOccurrence").SelectedItem);
            Finish(window);
            // There aren't any left.
            window.AskSegment(window.Route.LengthMeters() * 0.9);
            Part<TextBox>(window, "SegmentName").Text = "Extra";
            Finish(window);
            Assert.Contains(window.Form!.Children.OfType<TextBlock>(), x => x.IsVisible && x.Text!.StartsWith("Aid doesn't have an occurrence"));
            // Nothing's the distance's until the course is saved.
            Assert.Empty(SavedDb.GetSegments(e.Identifier));
            double half = window.Route.LengthMeters() / 2 / 1609.344;
            Save(window);

            List<Segment> saved = [.. SavedDb.GetSegments(e.Identifier).OrderBy(x => x.Occurrence)];
            Assert.Equal([("Bridge", aid, 1), ("Tower", aid, 2)], saved.Select(x => (x.Name, x.LocationId, x.Occurrence)));
            Assert.Equal((d.Identifier, TC.SEGMENT_NO_PARENT), (saved[0].DistanceId, saved[0].ParentId));
            Assert.Equal(half, saved[0].CumulativeDistance * saved[0].UnitMeters / 1609.344, 0.02);
            List<SegmentPart> rows = [.. page.FindControl<ListBox>("SegmentsBox")!.Items.OfType<SegmentPart>()];
            Assert.Equal(saved.Select(x => x.Identifier), rows.Select(x => x.MySegment.Identifier));
            // They're still on the course the next time.
            CourseWindow again = Show(new CourseWindow(Db, d, service.Data(), saved));
            Assert.All(again.Route.Pins.Pins, x => Assert.NotNull(x.Place));
        }

        [AvaloniaFact]
        public async Task A_segment_added_on_a_loop_is_a_point_in_it()
        {
            (Event e, Distance d) = SeedEvent();
            int aid = Db.AddTimingLocation(new TimingLocation(-1, e.Identifier, "Aid", 5, 0));
            int loop = Db.AddSegment(new Segment(e.Identifier, d.Identifier, TC.LOCATION_FINISH, 1, 1, 0, Constants.Distances.MILES, "Lap", "", "")
            {
                Type = TC.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            });
            (_, CourseWindow window) = OpenFromPage();
            await Draw(window);
            await window.AddPoint(CourseRouteTests.At(0, 1000), false);
            window.ChangeSegment(0, (pins, pin) => pins.Put(pin, window.Route.LengthMeters()));

            window.AskSegment(window.Route.LengthMeters() / 4);
            Assert.Contains(window.Form!.Children.OfType<TextBlock>(), x => x.Text!.StartsWith("New Point in Lap"));
            Part<TextBox>(window, "SegmentName").Text = "Tower";
            Finish(window);
            Save(window);

            Segment saved = Assert.Single(SavedDb.GetSegments(e.Identifier), x => x.Name == "Tower");
            Assert.Equal((loop, aid, 1), (saved.ParentId, saved.LocationId, saved.Occurrence));
            Assert.True(saved.CumulativeDistance > 0);
        }

        [AvaloniaFact]
        public async Task Canceling_or_deleting_a_new_segment_doesnt_add_it()
        {
            (Event e, _) = SeedEvent();
            Db.AddTimingLocation(new TimingLocation(-1, e.Identifier, "Aid", 2, 0));
            (_, CourseWindow window) = OpenFromPage();
            await Draw(window);
            void Add(string name)
            {
                window.AskSegment(window.Route.LengthMeters() / 2);
                Part<TextBox>(window, "SegmentName").Text = name;
                Finish(window);
            }
            Add("Gone");
            SegmentMarker marker = Map(window).Children.OfType<SegmentMarker>().Single(x => x.Title == "Gone");
            Pick(window, RightClick(window, 1500, 1000, marker.ContextMenu!, 10), "Delete Segment");
            Assert.Empty(window.Route.Pins.Pins);
            Save(window);
            Assert.False(window.IsVisible);
            Assert.Empty(SavedDb.GetSegments(e.Identifier));
        }
    }
}
