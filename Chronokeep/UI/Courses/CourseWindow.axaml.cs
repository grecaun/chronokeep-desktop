/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.Util;
using MapControl;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Location = MapControl.Location;

namespace Chronokeep.UI.Courses;

/// <summary>
/// Draws a distance's course on a map. Clicking adds points, and the line between them follows roads and trails. Points
/// can be dragged, and right-clicking a point or the line has more that can be done with it. The distance's segments can
/// be put on the line too, which works out how far into the course they are.
/// </summary>
public partial class CourseWindow : ChronokeepWindow
{
    // How much space is left on each side of a course that's fitted in view, as a part of its size.
    private const double FIT_MARGIN = 0.1;
    // Saving asks about the distance's length when the course is further from it than this many meters (a tenth of a mile), or
    // this much of its length, whichever is less.
    private const double LENGTH_LIMIT_METERS = 160.9344;
    private const double LENGTH_LIMIT = 0.02;
    internal static readonly IBrush LOOP_COLOR = new SolidColorBrush(Color.FromRgb(0x8a, 0x3c, 0xc4));
    // How close to where a loop starts its finish has to be put. It's moved the rest of the way.
    private const double FINISH_METERS = 50;
    // How well segments can be seen while something else is being moved.
    private const double FAINT = 0.35;
    // How close to a point or the line a click past the segments has to be.
    private const double CLOSE_PIXELS = 12;
    // Segments closer together than this have their labels stacked.
    private const double SAME_SPOT_METERS = 15;
    // A course that finishes this close to where it starts has one pin for both.
    private const double TOGETHER_METERS = 1;
    // The longest saving waits for heights. The course is saved without them after that.
    private static readonly TimeSpan HEIGHTS_WAIT = TimeSpan.FromSeconds(10);
    internal static readonly IBrush COURSE_COLOR = new SolidColorBrush(Color.FromRgb(0xdc, 0x28, 0x28));

    // About as dark as a forest in the photos.
    private static readonly IBrush PHOTO_BACKGROUND = new SolidColorBrush(Color.FromRgb(0x24, 0x33, 0x2a));

    private readonly IdbInterface database;
    private readonly Distance distance;
    private readonly CourseRoute route;
    // Whether the distance is how long a lap is. With a loop, that's one time through it.
    private readonly bool laps;
    private readonly int scoringType;
    private readonly MapTileLayer mapTiles;
    private readonly MapTileLayer shading;
    private readonly MapTileLayer photos;
    // What's behind the map without photos.
    private readonly IBrush? mapBackground;
    // Roads and trails over the photos.
    private readonly MapTileLayer photoRoads;
    private readonly Elevation elevation;
    private readonly CoursePictures pictures;
    // How high the course is, and the line that's for. The course can have changed since.
    private ElevationProfile? profile = null;
    private List<Location> profileLine = [];
    // The line heights were last asked for, so they're only looked up once.
    private List<Location> askedLine = [];
    // Where on the course the elevation is being pointed at.
    private readonly Border pointedAt = new()
    {
        Width = 14,
        Height = 14,
        Background = Brushes.White,
        BorderBrush = COURSE_COLOR,
        BorderThickness = new Thickness(3),
        CornerRadius = new CornerRadius(7),
        IsVisible = false,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly List<Ellipse> markers = [];
    // One for each of the course's segments, in the same order. Those that aren't on the course are hidden.
    private readonly List<SegmentMarker> segmentMarkers = [];
    // Where loops that start at the start do so. Other loops start at a segment or loop that has its own marker.
    private readonly Dictionary<CoursePin, SegmentMarker> loopStarts = [];
    // Where the course starts and finishes. Clicks go through them to the points.
    private readonly SegmentMarker courseStart = new("Start", color: SegmentMarker.COURSE_COLOR) { IsVisible = false, IsHitTestVisible = false };
    private readonly SegmentMarker courseFinish = new("Finish", color: SegmentMarker.COURSE_COLOR) { IsVisible = false, IsHitTestVisible = false };
    // The parts of the line that are loops, drawn over it.
    private readonly List<MapPolyline> loopLines = [];
    private readonly Action<Dictionary<Segment, double>>? saveDistances;
    // The segment being dragged, or -1.
    private int draggingSegment = -1;
    // The point being dragged, or -1, and whether it's moved yet.
    private int dragging = -1;
    private bool dragged = false;
    // How far the pointer was from the middle of the point it grabbed, so the point doesn't jump to it.
    private Point grabOffset = new(0, 0);
    // The last click on the map, if Shift was held for it.
    private PointerPressedEventArgs? pastSegments = null;
    // Where the line was right-clicked, to add a point there.
    private Location? lineSpot = null;
    private bool busy = false;
    private bool unsaved = false;
    private bool leaving = false;
    // The course this distance uses, if it's saved.
    private Course? saved = null;
    // A copy of another distance's course that hasn't been saved, which takes the place of this distance's.
    private readonly Course? copied;
    // Whether the course belongs to another event, so it can only be looked at.
    private bool locked = false;

    /// <summary>Finishes when the change being made is done. Tests wait on it.</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>Finishes when the course's heights have been looked up, or couldn't be.</summary>
    internal Task Heights { get; private set; } = Task.CompletedTask;

    internal CourseRoute Route => route;

    /// <summary>Called when the distance's own length was changed to the course's.</summary>
    internal Action? LengthSaved { get; init; }

    /// <summary>Called once everything about the course has been saved, or it's been removed.</summary>
    internal Action? CourseSaved { get; init; }

    /// <summary>What a segment's distance was last typed into. Tests use it.</summary>
    internal TextBox? DistanceBox { get; private set; }

    /// <summary>What last asked which time past a spot a segment is. Tests use it.</summary>
    internal ContextMenu? PassMenu { get; private set; }

    /// <param name="segments">The distance's segments and loops.</param>
    /// <param name="saveDistances">Given the segments whose distances the map changed, and what they are now, when the course is saved. A loop's is how long it is.</param>
    /// <param name="startsAt">The segment or loop each loop starts at, or null for the start.</param>
    /// <param name="copied">A copy of another distance's course to show instead of the saved one, or null.</param>
    internal CourseWindow(IdbInterface database, Distance distance, MapData data, List<Segment>? segments = null, Action<Dictionary<Segment, double>>? saveDistances = null,
        IReadOnlyDictionary<Segment, Segment?>? startsAt = null, Course? copied = null)
    {
        InitializeComponent();
        ChronokeepInitialize();
        CanResize = true;
        // Questions about the course open over this window, so it can't stay on top of them.
        Topmost = false;
        this.database = database;
        this.distance = distance;
        this.saveDistances = saveDistances;
        this.copied = copied;
        scoringType = database.GetEvent(distance.EventIdentifier)?.ScoringType(distance, database.GetDistance) ?? Constants.Timing.EVENT_TYPE_DISTANCE;
        laps = Constants.Timing.EVENT_TYPE_TIME == scoringType;
        route = new CourseRoute(new RoadNetwork(data), distance.DistanceValue * Constants.Distances.Meters(distance.DistanceUnit), laps);
        elevation = new Elevation(data);
        pictures = new CoursePictures(data);
        Chart.Pointed = ShowPointedAt;
        AddSegments(segments ?? [], startsAt);
        CourseTitle.Text = distance.Name;

        VectorTileSource tiles = new(data);
        mapTiles = new MapTileLayer { TileSource = tiles, MaxZoomLevel = (int)MapView.MAX_ZOOM };
        CourseMap.MapLayer = mapTiles;
        mapBackground = CourseMap.Background;
        shading = new MapTileLayer { TileSource = new HillShadingSource(data), MaxZoomLevel = HillShadingSource.MAX_ZOOM, IsHitTestVisible = false };
        photos = new MapTileLayer { TileSource = new SatelliteSource(data, tiles), MaxZoomLevel = (int)MapView.MAX_ZOOM, IsHitTestVisible = false };
        photoRoads = new MapTileLayer { TileSource = new VectorTileSource(data, true), MaxZoomLevel = (int)MapView.MAX_ZOOM, IsHitTestVisible = false };
        Labels.Attach(CourseMap, tiles);
        CourseMap.Tapped += Map_Tapped;
        // The map zooms in on a double-click, which moves it under quick clicks while drawing.
        CourseMap.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (true == DrawToggle.IsChecked && 1 < e.ClickCount)
            {
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        RouteLine.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(RouteLine).Properties.IsRightButtonPressed)
            {
                lineSpot = CourseMap.ViewToLocation(e.GetPosition(CourseMap));
            }
        }, RoutingStrategies.Tunnel);
        RouteLine.ContextMenu = LineMenu();
        CourseMap.ContextMenu = MapMenu();
        // Segments can cover the points and line, so holding Shift goes past them.
        CourseMap.AddHandler(PointerPressedEvent, (_, e) => pastSegments = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e : null, RoutingStrategies.Tunnel, true);
        CourseMap.AddHandler(ContextRequestedEvent, (_, e) =>
        {
            menuSpot = e.TryGetPosition(CourseMap, out Point clicked) ? CourseMap.ViewToLocation(clicked) : null;
            if (null != pastSegments && (e.Source as Visual)?.FindAncestorOfType<SegmentMarker>(true) is not null && e.TryGetPosition(CourseMap, out Point at))
            {
                e.Handled = true;
                OpenMenuUnder(at, pastSegments);
            }
        }, RoutingStrategies.Tunnel);

        LoadCourse();
    }

    /// <summary>
    /// Opens the course editor for a distance over the window a page is in.
    /// </summary>
    internal static CourseWindow Open(Control from, IdbInterface database, Distance distance, List<Segment> segments, Action<Dictionary<Segment, double>> saveDistances,
        IReadOnlyDictionary<Segment, Segment?> startsAt, NewSegments newSegments, Action lengthSaved, Action courseSaved, Course? copied)
    {
        CourseWindow output = new(database, distance, MapData.Create(), segments, saveDistances, startsAt, copied) { NewSegments = newSegments, LengthSaved = lengthSaved, CourseSaved = courseSaved };
        if (TopLevel.GetTopLevel(from) is Window owner)
        {
            _ = output.ShowDialog(owner);
        }
        else
        {
            output.Show();
        }
        return output;
    }

    // Gets the segments ready to go on the course.
    private void AddSegments(List<Segment> segments, IReadOnlyDictionary<Segment, Segment?>? startsAt)
    {
        foreach (CoursePin pin in CourseSegments.Pins(segments, startsAt))
        {
            Segment segment = pin.Segment;
            route.Pins.Pins.Add(pin);
            if (segment.IsLoop)
            {
                MapPolyline loopLine = new() { Stroke = LOOP_COLOR, StrokeThickness = 4, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round, IsHitTestVisible = false };
                loopLines.Add(loopLine);
                CourseMap.Children.Insert(CourseMap.Children.IndexOf(RouteLine) + loopLines.Count, loopLine);
                if (null == pin.StartsAt)
                {
                    loopStarts[pin] = new SegmentMarker($"{SegmentName(segment)} Start", SegmentMarker.Shape.LoopStart) { IsVisible = false, IsHitTestVisible = false };
                }
            }
            bool startsLoop = null != startsAt && startsAt.Values.Any(x => ReferenceEquals(x, segment));
            // One that's both the end of a loop and the start of another is a whole pin.
            AddMarker(segment, segment.IsLoop == startsLoop ? SegmentMarker.Shape.Whole : startsLoop ? SegmentMarker.Shape.LoopStart : SegmentMarker.Shape.LoopFinish);
        }
    }

    // Shows the saved course, or somewhere useful to start drawing one.
    private void LoadCourse()
    {
        List<Location> shown = [];
        string problem = "";
        List<Course> courses = database.GetCourses(distance.EventIdentifier);
        if (null != copied)
        {
            courses.RemoveAll(x => x.DistanceId == distance.Identifier);
            courses.Add(copied);
        }
        // Another distance's course is most likely close to where this one will be.
        foreach (Course course in courses.OrderBy(x => x.DistanceId == distance.Identifier ? 0 : 1))
        {
            try
            {
                CourseFile file = CourseFile.FromGpx(course.Gpx);
                if (course.DistanceId == distance.Identifier)
                {
                    saved = course;
                    file.UseLocations(database.GetTimingLocations(distance.EventIdentifier));
                    route.Load(file);
                    UseHeights(file.Profile);
                    SegmentsToggle.IsChecked = route.Pins.Pins.Exists(x => null != x.Place);
                }
                shown = file.Track;
            }
            catch (FormatException e)
            {
                Log.E("UI.Courses.CourseWindow", $"Unable to read a saved course. {e.Message}");
                if (course.DistanceId == distance.Identifier)
                {
                    problem = "The saved course couldn't be read. Saving a new one replaces it.";
                }
            }
            if (0 < shown.Count)
            {
                break;
            }
        }
        MapView view = MapView.Parse(database.GetAppSetting(Constants.Settings.MAP_VIEW)?.Value) ?? MapView.START;
        if (0 < shown.Count)
        {
            view = new MapView(shown[0], MapView.COURSE_ZOOM);
            // The map can't fit a course in view until it knows how big it is.
            Opened += (_, _) => FitInView(shown);
        }
        CourseMap.Center = view.Center;
        CourseMap.ZoomLevel = view.Zoom;
        Lock(null != saved && saved.IsShared);
        if (0 < problem.Length)
        {
            ShowMessage(problem);
        }
    }

    // Stops the course from being changed, or lets it be.
    private void Lock(bool on)
    {
        locked = on;
        DrawToggle.IsChecked = !on;
        DrawToggle.IsEnabled = !on;
        SnapBox.IsEnabled = !on;
        ImportButton.IsVisible = !on;
        UndoButton.IsVisible = !on;
        ClearButton.IsVisible = !on;
        SaveButton.IsVisible = !on;
        NewCourseButton.IsVisible = on;
        CancelButton.Content = on ? "Close" : "Cancel";
        ShowCourse();
    }

    private void NewCourse_Click(object? sender, RoutedEventArgs e)
    {
        // It's a new course once it's saved, since this distance doesn't own the one it has.
        unsaved = true;
        Lock(false);
    }

    private static string EventName(Event? theEvent)
    {
        return null == theEvent ? "another event" : $"{theEvent.YearCode} {theEvent.Name}".Trim();
    }

    // Moves the map to show a whole course.
    private void FitInView(List<Location> course)
    {
        double south = course.Min(x => x.Latitude), north = course.Max(x => x.Latitude);
        double west = course.Min(x => x.Longitude), east = course.Max(x => x.Longitude);
        // Leaves space around the course, so none of it is against an edge or under the credits.
        double tall = (north - south) * FIT_MARGIN, wide = (east - west) * FIT_MARGIN;
        // The controls cover the top of the map and a message can cover the bottom, so the course goes between them.
        double height = Math.Max(1, CourseMap.Bounds.Height);
        double top = Math.Min(0.4, Controls.Bounds.Bottom / height);
        double bottom = MessagePanel.IsVisible ? Math.Min(0.4, (height - MessagePanel.Bounds.Top) / height) : 0;
        double degrees = (north - south + 2 * tall) / (1 - top - bottom);
        CourseMap.ZoomToBounds(new BoundingBox(south - tall - degrees * bottom, west - wide, north + tall + degrees * top, east + wide));
    }

    /// <summary>
    /// Makes a change to the course and shows it. Other changes can't be made until it's done, since it may have to wait
    /// for roads to load.
    /// </summary>
    private async Task Change(Func<Task> change)
    {
        if (busy)
        {
            return;
        }
        busy = true;
        unsaved = true;
        LengthText.Text = "Loading roads and trails...";
        int finished = route.Pins.Pins.Count(x => x.Segment.IsLoop && null != x.Place);
        SaveButton.IsEnabled = false;
        ImportButton.IsEnabled = false;
        ExportButton.IsEnabled = false;
        UndoButton.IsEnabled = false;
        ClearButton.IsEnabled = false;
        try
        {
            await change();
        }
        catch (Exception e)
        {
            Log.E("UI.Courses.CourseWindow", $"Error changing the course. {e.Message}");
        }
        busy = false;
        SaveButton.IsEnabled = true;
        ImportButton.IsEnabled = true;
        if (finished < route.Pins.Pins.Count(x => x.Segment.IsLoop && null != x.Place))
        {
            // A loop's finish was added, which should be seen.
            SegmentsToggle.IsChecked = true;
        }
        ShowCourse();
    }

    /// <summary>
    /// Shows the line, its points and how long it is.
    /// </summary>
    private void ShowCourse()
    {
        MatchMarkers();
        ShowLine();
        foreach (Ellipse marker in markers)
        {
            CourseMap.Children.Remove(marker);
        }
        markers.Clear();
        foreach (CourseRoute.CoursePoint point in route.Points)
        {
            Ellipse marker = new()
            {
                Width = 12,
                Height = 12,
                // Filled points are the ones that don't follow roads.
                Fill = point.Snapped ? Brushes.White : COURSE_COLOR,
                Stroke = COURSE_COLOR,
                StrokeThickness = 2,
                Cursor = new Cursor(StandardCursorType.Hand),
                // They're only for changing the course.
                IsVisible = !locked,
                // Centered on the point. The map puts the top left corner there otherwise.
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            marker.ContextMenu = PointMenu(marker);
            marker.PointerPressed += Marker_PointerPressed;
            marker.PointerMoved += Marker_PointerMoved;
            marker.PointerReleased += Marker_PointerReleased;
            MapPanel.SetLocation(marker, point.Place);
            markers.Add(marker);
            CourseMap.Children.Add(marker);
        }
        ShowPlaces();
        // They go over the points.
        foreach (SegmentMarker marker in loopStarts.Values.Prepend(courseFinish).Prepend(courseStart).Concat(segmentMarkers))
        {
            CourseMap.Children.Remove(marker);
            CourseMap.Children.Add(marker);
        }
        CourseMap.Children.Remove(pointedAt);
        CourseMap.Children.Add(pointedAt);
        FindHeights();
        ShowSegments();
        UndoButton.IsEnabled = route.CanUndo;
        ClearButton.IsEnabled = 0 < route.Points.Count + route.Places.Count;
        ExportButton.IsEnabled = 1 < route.Points.Count;
        ShowStatus();
    }

    // Says what went wrong or is missing.
    private void ShowStatus()
    {
        string output = 0 < route.Problem.Length ? route.Problem : SegmentsNote();
        if (locked)
        {
            output = $"This course belongs to {EventName(database.GetEvent(saved!.OwnerEventId))}. Make a new one to change it.";
        }
        ShowMessage(output);
    }

    // Shows a message over the map.
    private void ShowMessage(string message)
    {
        MessageText.Text = message;
        MessagePanel.IsVisible = 0 < message.Length;
    }

    // Puts the segments where they are on the line now.
    private void ShowSegments()
    {
        bool showing = true == SegmentsToggle.IsChecked;
        List<CoursePin> pins = route.Pins.Pins;
        List<Location> taken = [];
        ShowEnds(showing, taken);
        List<CoursePin> loops = pins.FindAll(x => x.Segment.IsLoop);
        for (int i = 0; i < loops.Count; i++)
        {
            (double Start, double End)? part = showing ? route.Pins.Part(loops[i]) : null;
            loopLines[i].Locations = null == part ? [] : route.Pins.LineBetween(part.Value.Start, part.Value.End);
            // Loops are found by their segments, since undoing changes the pins.
            SegmentMarker? start = loopStarts.FirstOrDefault(x => ReferenceEquals(x.Key.Segment, loops[i].Segment)).Value;
            if (null != start)
            {
                Mark(start, null == part ? null : route.Pins.StartSpot(null), DistanceText(loops[i].Segment, 0), taken);
            }
        }
        for (int i = 0; i < segmentMarkers.Count; i++)
        {
            string text = PinText(pins[i], route.Pins.Distance(pins[i]) ?? 0) + (null != pins[i].ByHand ? " (set by hand)" : "");
            foreach (CoursePin loop in loops.Where(x => ReferenceEquals(x.StartsAt, pins[i].Segment)))
            {
                text += $", {SegmentName(loop.Segment)} starts";
            }
            Mark(segmentMarkers[i], showing ? route.Pins.Spot(pins[i]) : null, text, taken);
        }
        ShowHeights();
    }

    // The heights for the line as it is now, or null if they aren't known.
    private ElevationProfile? CurrentHeights()
    {
        return SameLine(profileLine, route.Line()) ? profile : null;
    }

    private static bool SameLine(List<Location> one, List<Location> two)
    {
        return one.Count == two.Count && !one.Where((x, i) => x.Latitude != two[i].Latitude || x.Longitude != two[i].Longitude).Any();
    }

    // Uses heights that came with the course, if it has them.
    private void UseHeights(ElevationProfile? heights)
    {
        if (null != heights)
        {
            profile = heights;
            profileLine = route.Line();
        }
    }

    // Looks up the course's heights if the line has changed.
    private void FindHeights()
    {
        List<Location> line = route.Line();
        if (0 == route.LengthMeters())
        {
            profile = null;
            profileLine = [];
            askedLine = [];
        }
        else if (null == CurrentHeights() && (Heights.IsCompleted || !SameLine(askedLine, line)))
        {
            askedLine = line;
            Heights = LookUpHeights(line);
        }
    }

    private async Task LookUpHeights(List<Location> line)
    {
        ElevationProfile? found = null;
        try
        {
            found = await Task.Run(() => elevation.Along(line));
        }
        catch (Exception e)
        {
            Log.D("UI.Courses.CourseWindow", $"Unable to look up heights. {e.Message}");
        }
        // The course could have been changed while they were looked up, which looks them up again.
        if (ReferenceEquals(askedLine, line))
        {
            profile = found;
            profileLine = null == found ? [] : line;
            ShowHeights(null == found);
        }
    }

    // Shows how high the course is, and how much climbing there is. While new heights are looked up the last ones stay.
    private void ShowHeights(bool failed = false)
    {
        ElevationProfile? heights = CurrentHeights();
        if (null == heights)
        {
            if (failed || null == profile)
            {
                Chart.Show(null, [], false, [], (_, _) => "");
                ClimbText.Text = "Elevation";
                ClimbNote.Text = failed ? "Heights couldn't be downloaded." : 0 == route.LengthMeters() ? "Shows once there's a course." : "Finding heights...";
            }
            return;
        }
        bool showing = true == SegmentsToggle.IsChecked;
        List<ElevationProfile.Loop> loops = [];
        // Which loop each one is, for the points in it.
        Dictionary<Segment, ElevationProfile.Loop> bySegment = [];
        Dictionary<ElevationProfile.Loop, double> lengths = [];
        // How many laps are run isn't set, so it's one of them, like the length.
        foreach (CoursePin pin in route.Pins.Pins.Where(x => x.Segment.IsLoop))
        {
            if (route.Pins.Part(pin) is (double start, double end))
            {
                ElevationProfile.Loop loop = new(start, end, laps ? 1 : pin.Times);
                loops.Add(loop);
                bySegment[pin.Segment] = loop;
                lengths[loop] = route.Pins.Distance(pin) ?? end - start;
            }
        }
        List<ElevationProfile.Part> parts = heights.Run(loops);
        Dictionary<int, int> loopEnds = LoopEnds();
        List<(string, double)> marks = [];
        foreach (CoursePin pin in route.Pins.Pins)
        {
            if (route.Pins.Along(pin) is not double along)
            {
                continue;
            }
            Segment? around = pin.Segment.IsLoop ? pin.Segment : pin.InLoop;
            int times = null != around && bySegment.TryGetValue(around, out ElevationProfile.Loop? inside) ? inside.Times : 0;
            if (0 == times)
            {
                marks.Add((SegmentName(pin.Segment), ElevationProfile.RunAt(parts, along, 0)));
            }
            for (int time = 1; time <= times; time++)
            {
                string name = SegmentName(pin.Segment);
                marks.Add((1 < times ? CourseLayout.NameOf(name, pin.Segment, time, loopEnds.GetValueOrDefault(pin.Segment.Identifier), distance, scoringType) : name,
                    ElevationProfile.RunAt(parts, along, time)));
            }
        }
        double from = 0, to = heights.LengthMeters;
        if (Lap() is CoursePin { Place: not null } lap && route.Pins.Part(lap) is (double lapStart, double lapEnd))
        {
            from = lapStart;
            to = lapEnd;
        }
        (double up, double down) = heights.Climb(from, to, loops);
        ClimbText.Text = $"↑ {HeightText(up)}  ↓ {HeightText(down)}";
        ClimbNote.Text = $"Between {HeightText(heights.Heights.Min())} and {HeightText(heights.Heights.Max())}";
        if (loops.Exists(x => 1 < x.Times))
        {
            ClimbNote.Text += "\nClimb is with every loop";
        }
        Chart.Show(heights, parts, showing, showing ? marks : [], (part, along) => DescribeSpot(part, along, null == part.Around ? 0 : lengths[part.Around]));
    }

    // The crossing each loop finishes on the last time through, by the loop's identifier.
    private Dictionary<int, int> LoopEnds()
    {
        Dictionary<int, int> output = [];
        if (database.GetEvent(distance.EventIdentifier) is not Event theEvent) return output;
        foreach (Segment segment in CourseLayout.Course(theEvent, route.Pins.Pins.Select(x => x.Segment), [distance]).Values.SelectMany(x => x).Where(x => x.IsLoop))
        {
            output[segment.Identifier] = segment.LoopEnd;
        }
        return output;
    }

    // A height in feet, or meters if that's what the distance is in.
    private string HeightText(double meters)
    {
        bool metric = distance.DistanceUnit is Constants.Distances.KILOMETERS or Constants.Distances.METERS;
        int unit = metric ? Constants.Distances.METERS : Constants.Distances.FEET;
        return $"{meters / Constants.Distances.Meters(unit):#,0} {Constants.Distances.Abbreviation(unit)}";
    }

    // How far into the course a spot along the line is, and how high. Each time through a loop is further in than the last.
    private string DescribeSpot(ElevationProfile.Part part, double along, double loopMeters)
    {
        double far = route.Pins.DistanceAt(along);
        if (null != part.Around)
        {
            double start = route.Pins.DistanceAt(part.Around.Start);
            // The loop's end is after the last time through it, so this goes by how far into it is.
            far = start + loopMeters * (part.Time - 1 + (along - part.From) / (part.To - part.From));
        }
        int unit = 0 < Constants.Distances.Meters(distance.DistanceUnit) ? distance.DistanceUnit : Constants.Distances.MILES;
        double unitMeters = Constants.Distances.Meters(unit);
        return $"{(far / unitMeters).ToString(1000 <= unitMeters ? "0.00" : "0")} {Constants.Distances.Abbreviation(unit)}, {HeightText(profile?.At(along) ?? 0)}";
    }

    // Shows where on the map the elevation is being pointed at.
    private void ShowPointedAt(double? along)
    {
        Location? spot = null == along || null == CurrentHeights() ? null : route.Pins.LineBetween(0, along.Value).LastOrDefault();
        pointedAt.IsVisible = null != spot;
        if (null != spot)
        {
            MapPanel.SetLocation(pointedAt, spot);
        }
    }

    // Waits for heights that are being looked up, so they're saved with the course.
    private async Task WaitForHeights()
    {
        if (Heights.IsCompleted)
        {
            return;
        }
        busy = true;
        SaveButton.IsEnabled = false;
        string length = LengthText.Text ?? "";
        LengthText.Text = "Finding heights...";
        await Task.WhenAny(Heights, Task.Delay(HEIGHTS_WAIT));
        LengthText.Text = length;
        SaveButton.IsEnabled = true;
        busy = false;
    }

    // Shows where the course starts and finishes along with the segments. They're one pin when that's the same place.
    private void ShowEnds(bool showing, List<Location> taken)
    {
        Location? start = showing && 0 < route.Points.Count ? route.Points[0].Place : null;
        Location? finish = showing && 1 < route.Points.Count ? route.Points[^1].Place : null;
        bool together = null != start && null != finish && RoadNetwork.Haversine(start, finish) < TOGETHER_METERS;
        courseStart.Title = together ? "Start/Finish" : "Start";
        Mark(courseStart, start, "", taken);
        Mark(courseFinish, together ? null : finish, "", taken);
    }

    // Puts a marker at a spot, with its label over any that are already there, or hides it if it doesn't have one.
    private void Mark(SegmentMarker marker, Location? spot, string text, List<Location> taken)
    {
        marker.IsVisible = null != spot;
        if (null == spot)
        {
            return;
        }
        bool moving = -1 != draggingSegment && dragged;
        // The one being moved is easier to see when the rest are faint. The labels stay as they are until it's dropped.
        marker.Opacity = (moving && !MovesTogether(segmentMarkers.IndexOf(marker), draggingSegment)) || (-1 != dragging && dragged) ? FAINT : 1;
        if (!moving)
        {
            marker.Stack(taken.Count(x => RoadNetwork.Haversine(x, spot) < SAME_SPOT_METERS));
        }
        marker.DistanceText = text;
        MapPanel.SetLocation(marker, spot);
        taken.Add(spot);
    }

    // Whether two segments are the same one, or a loop and what it starts at.
    private bool MovesTogether(int one, int two)
    {
        List<CoursePin> pins = route.Pins.Pins;
        return one == two || (-1 != one && (ReferenceEquals(pins[one].StartsAt, pins[two].Segment) || ReferenceEquals(pins[two].StartsAt, pins[one].Segment)));
    }

    // What there is to know about the segments being shown, or "" if there's nothing.
    private string SegmentsNote()
    {
        List<string> output = [];
        if (true == SegmentsToggle.IsChecked && route.Pins.HasLine)
        {
            if (0 < route.Pins.Problem().Length)
            {
                output.Add(route.Pins.Problem());
            }
            int missing = route.Pins.Pins.Count(x => null == route.Pins.Spot(x));
            if (0 < missing)
            {
                output.Add($"{missing} {(1 == missing ? "segment isn't" : "segments aren't")} on the course. Right-click the line to add {(1 == missing ? "it" : "them")}.");
            }
            CourseFit fit = route.Pins.Fit();
            if (0 < fit.Unmeasured.Count)
            {
                output.Add($"Distances don't count every time through {string.Join(" or ", fit.Unmeasured.Select(x => SegmentName(x.Segment)))} until it's on the course.");
            }
            if (0 < distance.DistanceValue && !fit.Fitted && null != fit.Measured)
            {
                output.Add(null == Lap()
                    ? "The course isn't close to the distance's length, so segments are measured along the line as it's drawn."
                    : $"{SegmentName(Lap()!.Segment)} is a lap, and it isn't as long as the distance.");
            }
        }
        return string.Join("\n", output);
    }

    // The loop that's a lap in a time based race, or null if there isn't one.
    private CoursePin? Lap()
    {
        return laps ? CourseFit.Lap(route.Pins.Pins) : null;
    }

    private static string SegmentName(Segment segment)
    {
        return string.IsNullOrWhiteSpace(segment.Name) ? "Unnamed Segment" : segment.Name;
    }

    // A distance in a segment's unit.
    private static string DistanceText(Segment segment, double meters)
    {
        string unit = Constants.Distances.Abbreviation(segment.DistanceUnit);
        return $"{(meters / segment.UnitMeters).ToString(1000 <= segment.UnitMeters ? "0.00" : "0")} {unit}";
    }

    // How far a pin is, and what that means if it isn't how far into the course it is.
    private static string PinText(CoursePin pin, double meters)
    {
        string output = DistanceText(pin.Segment, meters);
        if (pin.Segment.IsLoop)
        {
            output += $" long, {(1 == pin.Times ? "once" : $"{pin.Times} times")}";
        }
        else if (null != pin.InLoop)
        {
            output += " into the loop";
        }
        return output;
    }

    private void ShowLine()
    {
        RouteLine.Locations = route.Line();
        // Loops are drawn once but run more than that.
        double drawn = route.LengthMeters(), meters = Math.Max(drawn, route.Pins.Fit().RunMeters);
        bool loops = laps && route.Pins.Pins.Exists(x => x.Segment.IsLoop);
        string title = "Drawn";
        if (loops)
        {
            // How many laps are run isn't set, so only the lap is shown once it's on the course.
            meters = drawn;
            if (Lap() is CoursePin { Place: not null } lap && route.Pins.Part(lap) is (double start, double end))
            {
                title = SegmentName(lap.Segment);
                drawn = meters = end - start;
                loops = false;
            }
        }
        int official = 0 < distance.DistanceValue && !loops ? distance.DistanceUnit : Constants.Distances.UNKNOWN;
        // How much is drawn out of how much there should be, in the distance's unit, then what's drawn in the other one.
        int unit = Constants.Distances.UNKNOWN == official ? Constants.Distances.MILES : official;
        int other = Constants.Distances.KILOMETERS == unit ? Constants.Distances.MILES : Constants.Distances.KILOMETERS;
        string length = $"{title}: {(meters / Constants.Distances.Meters(unit)).ToString(1000 <= Constants.Distances.Meters(unit) ? "0.00" : "0")}";
        if (Constants.Distances.UNKNOWN != official)
        {
            length += $" / {distance.DistanceValue:0.##}";
        }
        length += $" {Constants.Distances.Abbreviation(unit)} ({meters / Constants.Distances.Meters(other):0.00} {Constants.Distances.Abbreviation(other)})";
        if (0.5 < meters - drawn)
        {
            length += " with every loop";
        }
        LengthText.Text = length;
    }

    // The part of the map being shown, or null before it's been laid out.
    private MapArea? Shown()
    {
        Location? topLeft = CourseMap.ViewToLocation(new Point(0, 0));
        Location? bottomRight = CourseMap.ViewToLocation(new Point(CourseMap.Bounds.Width, CourseMap.Bounds.Height));
        return null == topLeft || null == bottomRight ? null : new MapArea(bottomRight.Latitude, topLeft.Longitude, topLeft.Latitude, bottomRight.Longitude);
    }

    private void Map_Tapped(object? sender, TappedEventArgs e)
    {
        if (true != DrawToggle.IsChecked || busy || -1 != dragging || -1 != draggingSegment || -1 != draggingPlace || e.Source is Ellipse
            || (e.Source as Visual)?.FindAncestorOfType<SegmentMarker>(true) is not null
            || (e.Source as Visual)?.FindAncestorOfType<PlaceMarker>(true) is not null)
        {
            return;
        }
        Location? place = CourseMap.ViewToLocation(e.GetPosition(CourseMap));
        if (null != place)
        {
            bool snapped = true == SnapBox.IsChecked && !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            Working = AddPoint(place, snapped);
        }
    }

    internal async Task AddPoint(Location place, bool snapped)
    {
        await Change(() => route.Add(place, snapped, Shown()));
        // Drawing can carry on while these are looked up.
        await Heights;
    }

    private void Marker_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // The right button opens the point's menu instead.
        if (busy || sender is not Ellipse marker || !e.GetCurrentPoint(marker).Properties.IsLeftButtonPressed)
        {
            return;
        }
        dragging = markers.IndexOf(marker);
        dragged = false;
        grabOffset = e.GetPosition(CourseMap) - CourseMap.LocationToView(route.Points[dragging].Place);
        e.Pointer.Capture(marker);
        e.Handled = true;
    }

    private void Marker_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (-1 == dragging)
        {
            return;
        }
        Location? place = CourseMap.ViewToLocation(e.GetPosition(CourseMap) - grabOffset);
        if (null != place)
        {
            if (!dragged)
            {
                dragged = true;
                route.StartDrag();
            }
            route.Drag(dragging, place);
            ShowLine();
            ShowSegments();
            for (int i = 0; i < markers.Count; i++)
            {
                MapPanel.SetLocation(markers[i], route.Points[i].Place);
            }
        }
        e.Handled = true;
    }

    private void Marker_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (-1 == dragging)
        {
            return;
        }
        int index = dragging;
        dragging = -1;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (dragged)
        {
            Location place = CourseMap.ViewToLocation(e.GetPosition(CourseMap) - grabOffset) ?? route.Points[index].Place;
            Working = Change(() => route.Drop(index, place, Shown()));
        }
    }

    private void Segment_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (busy || locked || sender is not SegmentMarker marker || !e.GetCurrentPoint(marker).Properties.IsLeftButtonPressed)
        {
            return;
        }
        int index = segmentMarkers.IndexOf(marker);
        Location? spot = route.Pins.Spot(route.Pins.Pins[index]);
        if (null == spot)
        {
            return;
        }
        draggingSegment = index;
        dragged = false;
        grabOffset = e.GetPosition(CourseMap) - CourseMap.LocationToView(spot);
        e.Pointer.Capture(marker);
        e.Handled = true;
    }

    private void Segment_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (-1 == draggingSegment)
        {
            return;
        }
        Location? place = CourseMap.ViewToLocation(e.GetPosition(CourseMap) - grabOffset);
        if (null != place)
        {
            if (!dragged)
            {
                dragged = true;
                unsaved = true;
                route.StartDrag();
            }
            route.Pins.Drag(route.Pins.Pins[draggingSegment], place);
            ShowSegments();
        }
        e.Handled = true;
    }

    private void Segment_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (-1 == draggingSegment)
        {
            return;
        }
        int index = draggingSegment;
        draggingSegment = -1;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (dragged)
        {
            route.JoinLoops();
            ShowCourse();
            AskPass(index);
        }
    }

    /// <summary>
    /// Changes where a segment is, or its distance, and shows it.
    /// </summary>
    internal void ChangeSegment(int index, Action<CoursePins, CoursePin> change)
    {
        if (busy)
        {
            return;
        }
        unsaved = true;
        route.ChangePins(pins => change(pins, pins.Pins[index]));
        SegmentsToggle.IsChecked = true;
        ShowCourse();
    }

    // Asks which time past a segment that was just dropped is, when the course goes past there more than once. It stays where it
    // is if nothing's picked.
    private void AskPass(int index)
    {
        List<MenuItem> passes = PassItems(index);
        if (0 == passes.Count)
        {
            return;
        }
        ContextMenu output = new() { Placement = PlacementMode.Bottom };
        foreach (MenuItem pass in passes)
        {
            output.Items.Add(pass);
        }
        PassMenu = output;
        output.Open(segmentMarkers[index]);
    }

    // Makes what picks which time past a spot a segment is, by its distance there. There aren't any if the course only goes past once.
    private List<MenuItem> PassItems(int index)
    {
        List<MenuItem> output = [];
        CoursePin pin = route.Pins.Pins[index];
        List<double> choices = route.Pins.Choices(pin);
        if (2 > choices.Count || route.Pins.Along(pin) is not double now)
        {
            return output;
        }
        double closest = choices.MinBy(x => Math.Abs(x - now));
        foreach (double along in choices)
        {
            MenuItem item = new()
            {
                Header = PinText(pin, route.Pins.DistanceIfAt(pin, along) ?? 0),
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = along.Equals(closest),
            };
            item.Click += (_, _) =>
            {
                // Picking the one it's at keeps a distance that was set by hand.
                if (!along.Equals(closest))
                {
                    ChangeSegment(index, (pins, changed) =>
                    {
                        changed.ByHand = null;
                        pins.Put(changed, along);
                    });
                }
            };
            output.Add(item);
        }
        return output;
    }

    private ContextMenu SegmentMenu(SegmentMarker marker)
    {
        ContextMenu output = new();
        output.Opening += (_, e) =>
        {
            output.Items.Clear();
            int index = segmentMarkers.IndexOf(marker);
            if (busy || locked)
            {
                e.Cancel = true;
                return;
            }
            List<MenuItem> passes = PassItems(index);
            foreach (MenuItem pass in passes)
            {
                output.Items.Add(pass);
            }
            if (0 < passes.Count)
            {
                output.Items.Add(new Separator());
            }
            MenuItem set = Item(route.Pins.Pins[index].Segment.IsLoop ? "Set Length..." : "Set Distance...", "ruler_regular");
            set.Click += (_, _) => AskDistance(index);
            output.Items.Add(set);
            if (null != route.Pins.Pins[index].ByHand)
            {
                MenuItem map = Item(route.Pins.Pins[index].Segment.IsLoop ? "Use the Map's Length" : "Use the Map's Distance", "map_regular");
                map.Click += (_, _) => ChangeSegment(index, (_, pin) => pin.ByHand = null);
                output.Items.Add(map);
            }
            MenuItem remove = Item(added.Contains(route.Pins.Pins[index].Segment) ? "Delete Segment" : "Take Off the Course", "delete_16_regular");
            remove.Click += (_, _) => TakeOff(index);
            output.Items.Add(remove);
        };
        return output;
    }

    // Asks for a segment's distance next to its pin.
    private void AskDistance(int index)
    {
        CoursePin pin = route.Pins.Pins[index];
        TextBox box = new()
        {
            Width = 100,
            Text = Math.Round((route.Pins.Distance(pin) ?? 0) / pin.Segment.UnitMeters, 2).ToString(CultureInfo.InvariantCulture),
        };
        TextBlock problem = new() { IsVisible = false, MaxWidth = 230, TextWrapping = TextWrapping.Wrap };
        Button set = new() { Content = "Set", IsDefault = true };
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = Constants.Distances.DistanceString(pin.Segment.DistanceUnit), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(set);
        StackPanel content = new() { Spacing = 8 };
        content.Children.Add(row);
        content.Children.Add(problem);
        Flyout output = new() { Content = content, Placement = PlacementMode.Bottom };
        output.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        set.Click += (_, _) =>
        {
            problem.Text = SetDistance(index, box.Text);
            problem.IsVisible = 0 < problem.Text.Length;
            if (!problem.IsVisible)
            {
                output.Hide();
            }
        };
        DistanceBox = box;
        output.ShowAt(segmentMarkers[index]);
    }

    /// <summary>
    /// Sets a segment's distance to what was typed.
    /// </summary>
    /// <returns>What's wrong with it, or "" if it was set.</returns>
    internal string SetDistance(int index, string? typed)
    {
        CoursePin pin = route.Pins.Pins[index];
        if (!double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || 0 >= value)
        {
            return "Enter a distance more than 0.";
        }
        double meters = value * pin.Segment.UnitMeters;
        (double least, double most) = route.Pins.Limits(pin);
        if (meters <= least || meters >= most)
        {
            return double.MaxValue == most
                ? $"It has to be more than {DistanceText(pin.Segment, least)}, going by the segments around it."
                : $"It has to be between {DistanceText(pin.Segment, least)} and {DistanceText(pin.Segment, most)}, going by the segments around it.";
        }
        ChangeSegment(index, (pins, changed) => pins.SetByHand(changed, meters));
        return "";
    }

    // Adds what puts a segment at a spot on the line. The course can go past it more than once, and each time is a different distance.
    private void AddSegmentItems(ContextMenu menu, List<double> alongs)
    {
        if (0 == segmentMarkers.Count || !route.Pins.HasLine)
        {
            return;
        }
        menu.Items.Add(new Separator());
        foreach (double along in alongs)
        {
            string header = "Set Segment Here";
            if (1 < alongs.Count)
            {
                header += $", {DistanceText(route.Pins.Pins[0].Segment, route.Pins.DistanceAt(along))} In";
            }
            MenuItem here = Item(header, "location_regular");
            for (int i = 0; i < segmentMarkers.Count; i++)
            {
                int index = i;
                CoursePin pin = route.Pins.Pins[i];
                double? now = route.Pins.Distance(pin);
                (double Least, double Most)? room = route.Pins.Room(pin);
                string name = SegmentName(pin.Segment) + (pin.Segment.IsLoop ? " Finish" : "");
                bool fits = true;
                string about = null == now ? "" : $" (now {(pin.Segment.IsLoop ? "" : "at ")}{PinText(pin, now.Value)})";
                if (null == room)
                {
                    about = $" (put {SegmentName((pin.StartsAt ?? pin.InLoop)!)} on the course first)";
                }
                else if (pin.Segment.IsLoop)
                {
                    // It finishes where it starts, so this has to be one of the times the course comes back there.
                    List<double> finishes = route.Pins.Finishes(pin);
                    // Picking the start is close enough, since it's the same spot.
                    fits = 0 < finishes.Count && (Math.Abs(room.Value.Least - along) <= FINISH_METERS || finishes.Exists(x => Math.Abs(x - along) <= FINISH_METERS));
                    about = fits ? about : 0 == finishes.Count ? " (the course doesn't come back to where it starts)" : " (this isn't where it starts)";
                }
                else if (along < room.Value.Least || along > room.Value.Most)
                {
                    fits = false;
                    about = $" (this isn't in {SegmentName(pin.InLoop!)})";
                }
                else if (1 < alongs.Count && !route.Pins.ComesBack(along)
                    && route.Pins.Pins.Find(x => ReferenceEquals(x.StartsAt, pin.Segment)) is CoursePin loop)
                {
                    about += $" ({SegmentName(loop.Segment)} couldn't finish after this)";
                }
                MenuItem item = new() { Header = name + about, IsEnabled = null != room && fits };
                item.Click += (_, _) => ChangeSegment(index, (pins, changed) => pins.Put(changed, along));
                here.Items.Add(item);
            }
            menu.Items.Add(here);
        }
    }

    // Opens the menu of the point at a spot on the map, or of the line if there isn't one. There's nothing to open if neither is close.
    private void OpenMenuUnder(Point at, PointerPressedEventArgs click)
    {
        double Away(Location place)
        {
            Point there = CourseMap.LocationToView(place);
            return Math.Sqrt(Math.Pow(there.X - at.X, 2) + Math.Pow(there.Y - at.Y, 2));
        }
        int closest = -1;
        for (int i = 0; i < route.Points.Count; i++)
        {
            // Later points are drawn over the ones before them.
            if (Away(route.Points[i].Place) <= CLOSE_PIXELS && (-1 == closest || Away(route.Points[i].Place) <= Away(route.Points[closest].Place)))
            {
                closest = i;
            }
        }
        Location? spot = CourseMap.ViewToLocation(at);
        if (-1 != closest && !locked)
        {
            markers[closest].RaiseEvent(new ContextRequestedEventArgs(click));
        }
        else if (null != spot && route.Pins.HasLine
            && Away(route.Pins.LineBetween(route.Pins.Passes(spot)[0], route.Pins.Passes(spot)[0])[0]) <= CLOSE_PIXELS)
        {
            lineSpot = spot;
            RouteLine.RaiseEvent(new ContextRequestedEventArgs(click));
        }
    }

    // The items are worked out when it opens, since they depend on where the point is in the course.
    private ContextMenu PointMenu(Ellipse marker)
    {
        ContextMenu output = new();
        output.Opening += (_, e) =>
        {
            output.Items.Clear();
            int index = markers.IndexOf(marker);
            if (-1 == index || busy)
            {
                e.Cancel = true;
                return;
            }
            if (0 < index)
            {
                output.Items.Add(Item("Add Point Before", "add_16_regular", () => route.Insert(index, route.Midpoint(index), Shown())));
            }
            if (index + 1 < route.Points.Count)
            {
                output.Items.Add(Item("Add Point After", "add_16_regular", () => route.Insert(index + 1, route.Midpoint(index + 1), Shown())));
            }
            if (0 < index)
            {
                bool snapped = route.Points[index].Snapped;
                output.Items.Add(Item(snapped ? "Go Straight to Here" : "Follow Roads to Here", snapped ? "ruler_regular" : "map_regular",
                    () => route.SetSnapped(index, !snapped, Shown())));
            }
            if (0 < output.Items.Count)
            {
                output.Items.Add(new Separator());
            }
            output.Items.Add(Item("Delete Point", "delete_16_regular", () => route.Delete(index, Shown())));
            AddSegmentItems(output, route.AlongsAt(index));
            AddNewSegmentItems(output, route.AlongsAt(index));
            AddTakeOffItems(output, route.Points[index].Place);
            AddPlaceItem(output, route.Points[index].Place);
        };
        return output;
    }

    private ContextMenu LineMenu()
    {
        ContextMenu output = new();
        output.Opening += (_, e) =>
        {
            output.Items.Clear();
            int index = null == lineSpot ? -1 : route.LineNearest(lineSpot);
            if (-1 == index || busy || locked)
            {
                e.Cancel = true;
                return;
            }
            Location spot = lineSpot!;
            bool snapped = route.Points[index].Snapped;
            output.Items.Add(Item("Add Point Here", "add_16_regular", () => route.Insert(index, spot, Shown())));
            output.Items.Add(Item(snapped ? "Make This Part Straight" : "Follow Roads Here", snapped ? "ruler_regular" : "map_regular",
                () => route.SetSnapped(index, !snapped, Shown())));
            List<double> passes = route.Pins.Passes(spot);
            AddSegmentItems(output, passes);
            AddNewSegmentItems(output, passes);
            AddTakeOffItems(output, spot);
            AddLapItems(output, passes);
            AddPlaceItem(output, spot);
        };
        return output;
    }

    // Adds what takes off the segments at a spot.
    private void AddTakeOffItems(ContextMenu menu, Location spot)
    {
        if (true != SegmentsToggle.IsChecked)
        {
            return;
        }
        foreach (CoursePin pin in route.Pins.PinsAt(spot, SAME_SPOT_METERS))
        {
            int index = route.Pins.Pins.IndexOf(pin);
            MenuItem item = Item($"Take {SegmentName(pin.Segment)}{(pin.Segment.IsLoop ? " Finish" : "")} Off the Course", "delete_16_regular");
            item.Click += (_, _) => TakeOff(index);
            menu.Items.Add(item);
        }
    }

    // Adds what takes out laps that were recorded more than once. Each loop should only be on the course a single time.
    private void AddLapItems(ContextMenu menu, List<double> passes)
    {
        if (2 > passes.Count || !route.Pins.Pins.Exists(x => x.Segment.IsLoop))
        {
            return;
        }
        MenuItem laps = Item("Take Out Extra Lap", "delete_16_regular");
        for (int i = 0; i + 1 < passes.Count; i++)
        {
            double from = passes[i], to = passes[i + 1];
            Segment unit = route.Pins.Pins[0].Segment;
            MenuItem item = new() { Header = $"Drawn From {DistanceText(unit, from)} to {DistanceText(unit, to)}" };
            item.Click += (_, _) => Working = Change(() =>
            {
                route.TakeOut(from, to);
                return Task.CompletedTask;
            });
            laps.Items.Add(item);
        }
        menu.Items.Add(laps);
    }

    private MenuItem Item(string header, string icon, Func<Task> change)
    {
        MenuItem output = Item(header, icon);
        output.Click += (_, _) => Working = Change(change);
        return output;
    }

    private static MenuItem Item(string header, string icon)
    {
        MenuItem output = new() { Header = header };
        if (Application.Current!.TryGetResource(icon, null, out object? shape) && shape is Geometry geometry)
        {
            output.Icon = new PathIcon { Data = geometry, Width = 16, Height = 16 };
        }
        return output;
    }

    private void HelpPage_Click(object? sender, RoutedEventArgs e)
    {
        HelpButton.Flyout?.Hide();
        HelpPages.OpenPage(HelpPages.Segments);
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                FileTypeFilter = [Utils.GpxType, FilePickerFileTypes.All],
                AllowMultiple = false,
            });
            if (0 == files.Count)
            {
                return;
            }
            using StreamReader reader = new(await files[0].OpenReadAsync());
            ImportCourse(await reader.ReadToEndAsync());
        }
        catch (Exception ex)
        {
            Log.E("UI.Courses.CourseWindow", $"Unable to open a file to import. {ex.Message}");
            ShowMessage("That file couldn't be opened.");
        }
    }

    /// <summary>
    /// Uses the course from a GPX file, after asking if there's already one here.
    /// </summary>
    internal void ImportCourse(string contents)
    {
        CourseFile file;
        try
        {
            file = CourseFile.FromGpx(contents);
            file.UseLocations(database.GetTimingLocations(distance.EventIdentifier));
        }
        catch (FormatException e)
        {
            Log.E("UI.Courses.CourseWindow", $"Unable to import a course. {e.Message}");
            ShowMessage("That file couldn't be read. Courses can be imported from GPX files.");
            return;
        }
        if (2 > file.Track.Count && 0 < file.Places.Count)
        {
            // Points of interest can be in a file of their own.
            ChangePlaces(places => places.AddRange(file.Places));
            ShowMessage($"Added {file.Places.Count} {(1 == file.Places.Count ? "point" : "points")} of interest. That file doesn't have a course in it.");
            return;
        }
        if (2 > file.Track.Count)
        {
            ShowMessage("That file doesn't have a course in it.");
            return;
        }
        if (0 == route.Points.Count)
        {
            UseImported(file);
            return;
        }
        DialogBox question = new("Do you want to replace this course with the one from the file?", "Replace", "Keep Course", true, () => UseImported(file));
        _ = question.ShowDialog(this);
    }

    private void UseImported(CourseFile file)
    {
        // The map can still be used while the file's being picked and read.
        if (busy || -1 != dragging || -1 != draggingSegment || -1 != draggingPlace)
        {
            return;
        }
        route.Import(file);
        UseHeights(file.Profile);
        unsaved = true;
        // Segments that came with the course are worth seeing.
        SegmentsToggle.IsChecked = true == SegmentsToggle.IsChecked || (0 < file.Pins.Count && route.Pins.Pins.Exists(x => null != x.Place));
        ShowCourse();
        if (1 < file.Tracks)
        {
            ShowMessage($"That file has {file.Tracks} courses in it. The longest one was used.");
        }
        // Finds out how much of the map a message covers.
        UpdateLayout();
        FitInView(file.Track);
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Constants.Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            string name = $"{EventName(database.GetEvent(distance.EventIdentifier))} {distance.Name}";
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.GpxType],
                SuggestedFileName = $"{string.Join("", name.Split(System.IO.Path.GetInvalidFileNameChars()))}.gpx",
                SuggestedStartLocation = startingFolder,
            });
            if (null == file)
            {
                return;
            }
            await WaitForHeights();
            await using StreamWriter writer = new(await file.OpenWriteAsync());
            await writer.WriteAsync(Gpx());
        }
        catch (Exception ex)
        {
            Log.E("UI.Courses.CourseWindow", $"Unable to export a course. {ex.Message}");
            ShowMessage("The course couldn't be exported to that file.");
        }
    }

    /// <summary>
    /// The course as it's shown, as a GPX file.
    /// </summary>
    internal string Gpx()
    {
        CourseFile output = route.ToFile(distance.Name);
        output.Profile = CurrentHeights();
        output.NameLocations(database.GetTimingLocations(distance.EventIdentifier));
        return output.ToGpx();
    }

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        Undo();
    }

    private void Undo()
    {
        if (busy || -1 != dragging || -1 != draggingSegment || -1 != draggingPlace || !route.CanUndo)
        {
            return;
        }
        route.Undo();
        unsaved = true;
        ShowCourse();
    }

    private void Clear_Click(object? sender, RoutedEventArgs e)
    {
        if (busy)
        {
            // It could be being saved, and there's no undo after that.
            return;
        }
        // Undo brings it back, so it doesn't ask first.
        route.Clear();
        unsaved = true;
        ShowCourse();
    }

    private void Segments_Changed(object? sender, RoutedEventArgs e)
    {
        ShowSegments();
        ShowStatus();
    }

    private void Satellite_Changed(object? sender, RoutedEventArgs e)
    {
        bool satellite = true == SatelliteToggle.IsChecked;
        PhotoCredit.IsVisible = satellite;
        // The map is light and photos are dark, so it would show as thin lines between them.
        mapTiles.IsVisible = !satellite;
        CourseMap.Background = satellite ? PHOTO_BACKGROUND : mapBackground;
        if (satellite && !CourseMap.Children.Contains(photos))
        {
            // Under everything else.
            CourseMap.Children.Insert(CourseMap.Children.IndexOf(mapTiles) + 1, photos);
            CourseMap.Children.Insert(CourseMap.Children.IndexOf(Labels), photoRoads);
        }
        else if (!satellite)
        {
            CourseMap.Children.Remove(photos);
            CourseMap.Children.Remove(photoRoads);
        }
    }

    private void Shading_Changed(object? sender, RoutedEventArgs e)
    {
        bool shaded = true == ShadingBox.IsChecked;
        ShowShadingCredit();
        if (shaded && !CourseMap.Children.Contains(shading))
        {
            // Over the map or photos, and under the roads on them, the names and the course.
            CourseMap.Children.Insert(CourseMap.Children.IndexOf(CourseMap.Children.Contains(photos) ? photos : mapTiles) + 1, shading);
        }
        else if (!shaded)
        {
            CourseMap.Children.Remove(shading);
        }
    }

    private void Elevation_Changed(object? sender, RoutedEventArgs e)
    {
        ElevationPanel.IsVisible = true == ElevationToggle.IsChecked;
        ShowShadingCredit();
    }

    // Heights and hill shading are from the same place.
    private void ShowShadingCredit()
    {
        ShadingCredit.IsVisible = true == ShadingBox.IsChecked || true == ElevationToggle.IsChecked;
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (Key.Z == e.Key && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            Undo();
            e.Handled = true;
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (busy)
        {
            return;
        }
        if (0 == route.Points.Count && 0 < route.Places.Count)
        {
            // They're saved in the course.
            ShowMessage("Draw the course before saving, or delete the points of interest.");
            return;
        }
        if (0 < route.Pins.Problem().Length)
        {
            // Segments can't be scored where they are now.
            SegmentsToggle.IsChecked = true;
            ShowCourse();
            return;
        }
        await WaitForHeights();
        if (!IsVisible)
        {
            return;
        }
        // Copied events use this course too. They keep it if it's cleared here.
        List<int> others = unsaved && null != saved && !saved.IsShared && 0 < route.Points.Count ? database.GetCourseEvents(saved.Identifier) : [];
        others.Remove(distance.EventIdentifier);
        if (0 == others.Count)
        {
            AskLength();
            return;
        }
        string names = string.Join(", ", others.Select(x => EventName(database.GetEvent(x))));
        DialogBox question = new($"This course is also used by {names}. Saving changes it there too.", "Save", "Keep Editing", true, AskLength);
        _ = question.ShowDialog(this);
    }

    // Saves the course, after asking if the distance should be as long as it is when they aren't close. If the length is kept it's
    // the official one, and the course is still fitted to it unless they're nowhere near each other.
    private void AskLength()
    {
        CourseFit fit = route.Pins.Fit();
        int unit = 0 < Constants.Distances.Meters(distance.DistanceUnit) ? distance.DistanceUnit : Constants.Distances.MILES;
        double unitMeters = Constants.Distances.Meters(unit);
        double official = distance.DistanceValue * unitMeters;
        double value = Math.Round(((fit.Fitted ? fit.Drawn : fit.Measured) ?? 0) / unitMeters, 1000 <= unitMeters ? 2 : 0);
        bool close = fit.Fitted && (null == fit.Drawn || Math.Abs(fit.Drawn.Value - official) <= Math.Min(LENGTH_LIMIT_METERS, official * LENGTH_LIMIT));
        if (close || 0 >= value || value.Equals(distance.DistanceValue))
        {
            Save();
            return;
        }
        string name = Constants.Distances.Abbreviation(unit);
        string what = Lap() is CoursePin lap ? SegmentName(lap.Segment) : "This course";
        bool blank = 0 >= distance.DistanceValue;
        DialogBox question = new(
            blank
                ? $"{what} is {value:0.##} {name}, and {distance.Name} doesn't have a length. Do you want to set it?"
                : $"{what} is {value:0.##} {name}, but {distance.Name} is set to {distance.DistanceValue:0.##} {name}. Do you want to change it?",
            $"Use {value:0.##} {name}", blank ? "Leave Blank" : $"Keep {distance.DistanceValue:0.##} {name}", true, () => SaveLength(value, unit), Save);
        _ = question.ShowDialog(this);
    }

    private void SaveLength(double value, int unit)
    {
        if (route.Pins.Fitted)
        {
            // Segments were stretched to fit the old length.
            route.Pins.OfficialMeters = value * Constants.Distances.Meters(unit);
        }
        // Otherwise segments are saved the way they're shown now, before the distance changes.
        AskDistances(() => SaveWithLength(value, unit));
    }

    private void SaveWithLength(double value, int unit)
    {
        SaveCourse();
        distance.DistanceValue = value;
        distance.DistanceUnit = unit;
        // Only the length is changed, in case something else about the distance has been since the page opened.
        if (database.GetDistance(distance.Identifier) is Distance current)
        {
            current.DistanceValue = value;
            current.DistanceUnit = unit;
            database.UpdateDistance(current);
        }
        LengthSaved?.Invoke();
        CourseSaved?.Invoke();
    }

    private void Save()
    {
        AskDistances(() =>
        {
            SaveCourse();
            CourseSaved?.Invoke();
        });
    }

    // Asks before the map changes distances segments already have, then saves. Ones that were typed on the map were meant.
    private void AskDistances(Action save)
    {
        List<CoursePin> changed = route.Pins.Pins.FindAll(x => !added.Contains(x.Segment) && 0 < x.Saved && !route.Pins.SegmentDistance(x).Equals(x.Saved)
            && (null == x.ByHand || x.Removed));
        if (0 == changed.Count)
        {
            save();
            return;
        }
        IEnumerable<string> lines = changed.Select(x => $"{SegmentName(x.Segment)}: {ExactText(x.Segment, x.Saved)} to "
            + (0 < route.Pins.SegmentDistance(x) ? ExactText(x.Segment, route.Pins.SegmentDistance(x)) : "none"));
        DialogBox question = new($"Saving this course changes {(1 == changed.Count ? "this segment's distance" : "these segments' distances")}:\n\n{string.Join("\n", lines)}",
            "Change Distances", "Keep Distances", true, () => save(), () =>
            {
                route.ChangePins(pins => pins.KeepSaved(changed.ConvertAll(x => pins.Find(x.Segment)!)));
                unsaved = true;
                if (0 < route.Pins.Problem().Length)
                {
                    // It can't be scored that way, so it isn't saved until that's fixed.
                    SegmentsToggle.IsChecked = true;
                    ShowCourse();
                    return;
                }
                save();
            });
        _ = question.ShowDialog(this);
    }

    // A distance in a segment's unit, with as much of it as was typed.
    private static string ExactText(Segment segment, double value)
    {
        return $"{value:0.00##} {Constants.Distances.Abbreviation(segment.DistanceUnit)}";
    }

    private void SaveCourse()
    {
        Log.D("UI.Courses.CourseWindow", "Saving course.");
        if (0 == route.Points.Count)
        {
            database.RemoveCourse(distance.Identifier);
        }
        else
        {
            Course course = new(distance.EventIdentifier, distance.Identifier, Gpx());
            if (null != copied)
            {
                CourseCopy.Replace(database, course);
            }
            else
            {
                database.SaveCourse(course);
            }
            // The web server's pages can show it at the race without a connection.
            pictures.Prepare(route.Line());
        }
        SaveNewSegments();
        Dictionary<Segment, double> changed = new(ReferenceEqualityComparer.Instance);
        foreach (CoursePin pin in route.Pins.Pins.Where(x => !added.Contains(x.Segment)))
        {
            double value = route.Pins.SegmentDistance(pin);
            if (!value.Equals(pin.Saved))
            {
                changed[pin.Segment] = value;
            }
        }
        if (0 < changed.Count)
        {
            saveDistances?.Invoke(changed);
        }
        unsaved = false;
        Close();
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        // Nothing's asked when the program or computer is closing, since that would stop it.
        if (unsaved && !leaving && e.CloseReason is WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)
        {
            e.Cancel = true;
            DialogBox question = new("This course has changes that haven't been saved.", "Discard Changes", "Keep Editing", true, () =>
            {
                leaving = true;
                Close();
            });
            _ = question.ShowDialog(this);
            return;
        }
        database.SetAppSetting(Constants.Settings.MAP_VIEW, new MapView(CourseMap.Center, CourseMap.ZoomLevel).ToString());
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
