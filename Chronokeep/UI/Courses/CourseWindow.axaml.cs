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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.UI.Util;
using MapControl;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Location = MapControl.Location;

namespace Chronokeep.UI.Courses;

/// <summary>
/// Draws a distance's course on a map. Clicking adds points, and the line between them follows roads and trails. Points
/// can be dragged, and right-clicking a point or the line has more that can be done with it.
/// </summary>
public partial class CourseWindow : ChronokeepWindow
{
    private const string INSTRUCTIONS = "Click the map to start the course. Drag a point to move it, and right-click a point or the line for more.";
    // How much space is left on each side of a course that's fitted in view, as a part of its size.
    private const double FIT_MARGIN = 0.1;
    private static readonly IBrush COURSE_COLOR = new SolidColorBrush(Color.FromRgb(0xdc, 0x28, 0x28));

    private readonly IdbInterface database;
    private readonly Distance distance;
    private readonly CourseRoute route;
    private readonly MapTileLayer shading;
    private readonly List<Ellipse> markers = [];
    // The point being dragged, or -1, and whether it's moved yet.
    private int dragging = -1;
    private bool dragged = false;
    // How far the pointer was from the middle of the point it grabbed, so the point doesn't jump to it.
    private Point grabOffset = new(0, 0);
    // Where the line was right-clicked, to add a point there.
    private Location? lineSpot = null;
    private bool busy = false;
    private bool unsaved = false;
    private bool leaving = false;

    /// <summary>Finishes when the change being made is done. Tests wait on it.</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    internal CourseRoute Route => route;

    internal CourseWindow(IdbInterface database, Distance distance, MapData data)
    {
        InitializeComponent();
        ChronokeepInitialize();
        CanResize = true;
        // Questions about the course open over this window, so it can't stay on top of them.
        Topmost = false;
        this.database = database;
        this.distance = distance;
        route = new CourseRoute(new RoadNetwork(data));
        CourseTitle.Text = $"{distance.Name} Course";

        VectorTileSource tiles = new(data);
        CourseMap.MapLayer = new MapTileLayer { TileSource = tiles, MaxZoomLevel = (int)MapView.MAX_ZOOM };
        shading = new MapTileLayer { TileSource = new HillShadingSource(data), MaxZoomLevel = HillShadingSource.MAX_ZOOM, IsHitTestVisible = false };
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

        LoadCourse();
    }

    /// <summary>
    /// Opens the course editor for a distance over the window a page is in.
    /// </summary>
    internal static CourseWindow Open(Control from, IdbInterface database, Distance distance)
    {
        CourseWindow output = new(database, distance, MapData.FromSettings(database));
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

    // Shows the saved course, or somewhere useful to start drawing one.
    private void LoadCourse()
    {
        List<Location> shown = [];
        string problem = "";
        List<Course> courses = database.GetCourses(distance.EventIdentifier);
        // Another distance's course is most likely close to where this one will be.
        foreach (Course course in courses.OrderBy(x => x.DistanceId == distance.Identifier ? 0 : 1))
        {
            try
            {
                CourseFile file = CourseFile.FromGpx(course.Gpx);
                if (course.DistanceId == distance.Identifier)
                {
                    route.Load(file);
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
            double south = shown.Min(x => x.Latitude), north = shown.Max(x => x.Latitude);
            double west = shown.Min(x => x.Longitude), east = shown.Max(x => x.Longitude);
            // Leaves space around the course, so none of it is against an edge or under the credits.
            double tall = (north - south) * FIT_MARGIN, wide = (east - west) * FIT_MARGIN;
            // The map can't fit a course in view until it knows how big it is.
            Opened += (_, _) => CourseMap.ZoomToBounds(new BoundingBox(south - tall, west - wide, north + tall, east + wide));
        }
        CourseMap.Center = view.Center;
        CourseMap.ZoomLevel = view.Zoom;
        ShowCourse();
        if (0 < problem.Length)
        {
            StatusText.Text = problem;
        }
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
        StatusText.Text = "Loading roads and trails...";
        SaveButton.IsEnabled = false;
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
        ShowCourse();
    }

    /// <summary>
    /// Shows the line, its points and how long it is.
    /// </summary>
    private void ShowCourse()
    {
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
        UndoButton.IsEnabled = route.CanUndo;
        ClearButton.IsEnabled = 0 < route.Points.Count;
        StatusText.Text = 0 < route.Problem.Length ? route.Problem : 0 == route.Points.Count ? INSTRUCTIONS : "";
    }

    private void ShowLine()
    {
        RouteLine.Locations = route.Line();
        double meters = route.LengthMeters();
        double miles = meters / Constants.Distances.Meters(Constants.Distances.MILES);
        double kilometers = meters / Constants.Distances.Meters(Constants.Distances.KILOMETERS);
        string length = $"Drawn: {miles:0.00} mi ({kilometers:0.00} km)";
        if (0 < distance.DistanceValue && Constants.Distances.UNKNOWN != distance.DistanceUnit)
        {
            length += $"    Distance: {distance.DistanceValue:0.##} {Constants.Distances.DistanceString(distance.DistanceUnit)}";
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
        if (true != DrawToggle.IsChecked || busy || -1 != dragging || e.Source is Ellipse)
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

    internal Task AddPoint(Location place, bool snapped)
    {
        return Change(() => route.Add(place, snapped, Shown()));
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
            for (int i = dragging; i <= dragging + 1 && i < markers.Count; i++)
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
            if (-1 == index || busy)
            {
                e.Cancel = true;
                return;
            }
            Location spot = lineSpot!;
            bool snapped = route.Points[index].Snapped;
            output.Items.Add(Item("Add Point Here", "add_16_regular", () => route.Insert(index, spot, Shown())));
            output.Items.Add(Item(snapped ? "Make This Part Straight" : "Follow Roads Here", snapped ? "ruler_regular" : "map_regular",
                () => route.SetSnapped(index, !snapped, Shown())));
        };
        return output;
    }

    private MenuItem Item(string header, string icon, Func<Task> change)
    {
        MenuItem output = new() { Header = header };
        if (Application.Current!.TryGetResource(icon, null, out object? shape) && shape is Geometry geometry)
        {
            output.Icon = new PathIcon { Data = geometry, Width = 16, Height = 16 };
        }
        output.Click += (_, _) => Working = Change(change);
        return output;
    }

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        Undo();
    }

    private void Undo()
    {
        if (busy || -1 != dragging || !route.CanUndo)
        {
            return;
        }
        route.Undo();
        unsaved = true;
        ShowCourse();
    }

    private void Clear_Click(object? sender, RoutedEventArgs e)
    {
        // Undo brings it back, so it doesn't ask first.
        route.Clear();
        unsaved = true;
        ShowCourse();
    }

    private void Shading_Changed(object? sender, RoutedEventArgs e)
    {
        bool shaded = true == ShadingBox.IsChecked;
        ShadingCredit.IsVisible = shaded;
        if (shaded && !CourseMap.Children.Contains(shading))
        {
            // Over the map, and under the names and the course.
            CourseMap.Children.Insert(CourseMap.Children.IndexOf(Labels), shading);
        }
        else if (!shaded)
        {
            CourseMap.Children.Remove(shading);
        }
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (Key.Z == e.Key && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            Undo();
            e.Handled = true;
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (busy)
        {
            return;
        }
        Log.D("UI.Courses.CourseWindow", "Saving course.");
        if (0 == route.Points.Count)
        {
            database.RemoveCourse(distance.Identifier);
        }
        else
        {
            database.SaveCourse(new Course(distance.EventIdentifier, distance.Identifier, route.ToFile(distance.Name).ToGpx()));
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
