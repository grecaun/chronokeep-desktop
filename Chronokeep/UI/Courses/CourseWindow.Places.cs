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
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Chronokeep.Maps;
using MapControl;
using System;
using System.Collections.Generic;
using System.Linq;
using Location = MapControl.Location;

namespace Chronokeep.UI.Courses;

// Points of interest on the course map.
public partial class CourseWindow
{
    // One for each point of interest, in the same order.
    private readonly List<PlaceMarker> placeMarkers = [];
    // The points of interest that have markers now.
    private List<PointOfInterest> shownPlaces = [];
    // The point of interest being dragged, or -1.
    private int draggingPlace = -1;
    // Where the map was last right-clicked.
    private Location? menuSpot = null;
    // Shows where what's being filled in is going.
    private readonly Border formSpot = new()
    {
        Width = 12,
        Height = 12,
        Background = Brushes.White,
        BorderBrush = Brushes.Black,
        BorderThickness = new Thickness(3),
        CornerRadius = new CornerRadius(6),
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>What a new segment or point of interest is being filled in on, or null when nothing is. Tests use it.</summary>
    internal StackPanel? Form { get; private set; }

    private void Places_Changed(object? sender, RoutedEventArgs e)
    {
        ShowPlaces();
    }

    // Shows the points of interest where they are now.
    private void ShowPlaces()
    {
        List<PointOfInterest> places = true == PlacesToggle.IsChecked ? [.. route.Places] : [];
        if (places.SequenceEqual(shownPlaces, ReferenceEqualityComparer.Instance))
        {
            return;
        }
        shownPlaces = places;
        foreach (PlaceMarker marker in placeMarkers)
        {
            CourseMap.Children.Remove(marker);
        }
        placeMarkers.Clear();
        foreach (PointOfInterest place in places)
        {
            PlaceMarker marker = new(place);
            marker.ContextMenu = PlaceMenu(marker);
            marker.PointerPressed += Place_PointerPressed;
            marker.PointerMoved += Place_PointerMoved;
            marker.PointerReleased += Place_PointerReleased;
            MapPanel.SetLocation(marker, place.Place);
            placeMarkers.Add(marker);
            // Under the course's points and segments, which are smaller or have to be on the line.
            CourseMap.Children.Insert(CourseMap.Children.IndexOf(RouteLine) + loopLines.Count + placeMarkers.Count, marker);
        }
    }

    /// <summary>
    /// Changes the points of interest and shows them.
    /// </summary>
    internal void ChangePlaces(Action<List<PointOfInterest>> change)
    {
        if (busy || locked)
        {
            return;
        }
        unsaved = true;
        route.ChangePlaces(change);
        PlacesToggle.IsChecked = true;
        ShowCourse();
    }

    private void Place_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (busy || locked || sender is not PlaceMarker marker || !e.GetCurrentPoint(marker).Properties.IsLeftButtonPressed)
        {
            return;
        }
        draggingPlace = placeMarkers.IndexOf(marker);
        dragged = false;
        grabOffset = e.GetPosition(CourseMap) - CourseMap.LocationToView(route.Places[draggingPlace].Place);
        e.Pointer.Capture(marker);
        e.Handled = true;
    }

    private void Place_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (-1 == draggingPlace)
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
            route.Places[draggingPlace] = route.Places[draggingPlace] with { Place = place };
            MapPanel.SetLocation(placeMarkers[draggingPlace], place);
        }
        e.Handled = true;
    }

    private void Place_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (-1 == draggingPlace)
        {
            return;
        }
        draggingPlace = -1;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (dragged)
        {
            ShowCourse();
        }
    }

    // The menu for anywhere on the map that doesn't have something on it.
    private ContextMenu MapMenu()
    {
        ContextMenu output = new();
        output.Opening += (_, e) =>
        {
            output.Items.Clear();
            if (busy || locked || null == menuSpot)
            {
                e.Cancel = true;
                return;
            }
            AddPlaceItem(output, menuSpot);
        };
        return output;
    }

    private ContextMenu PlaceMenu(PlaceMarker marker)
    {
        ContextMenu output = new();
        output.Opening += (_, e) =>
        {
            output.Items.Clear();
            int index = placeMarkers.IndexOf(marker);
            if (busy || locked || -1 == index)
            {
                e.Cancel = true;
                return;
            }
            MenuItem edit = Item("Edit...", "settings_16_regular");
            edit.Click += (_, _) => AskPlace(route.Places[index].Place, index);
            output.Items.Add(edit);
            MenuItem delete = Item("Delete", "delete_16_regular");
            delete.Click += (_, _) => ChangePlaces(places => places.RemoveAt(index));
            output.Items.Add(delete);
        };
        return output;
    }

    // Adds what puts a point of interest somewhere.
    private void AddPlaceItem(ContextMenu menu, Location spot)
    {
        if (0 < menu.Items.Count)
        {
            menu.Items.Add(new Separator());
        }
        MenuItem item = Item("Add Point of Interest...", "location_regular");
        item.Click += (_, _) => AskPlace(spot);
        menu.Items.Add(item);
    }

    /// <summary>
    /// Asks what a point of interest is called and what's there.
    /// </summary>
    /// <param name="index">The one to change, or -1 to add one.</param>
    internal void AskPlace(Location spot, int index = -1)
    {
        PointOfInterest place = -1 == index ? new PointOfInterest("", PlaceTypes.None, spot) : route.Places[index];
        TextBox name = new() { Name = "PlaceName", Text = place.Name, MaxLength = 100 };
        List<CheckBox> types = [.. PointOfInterest.KINDS.Select(x => new CheckBox
        {
            Content = x.Name,
            Tag = x.Type,
            IsChecked = place.Types.HasFlag(x.Type),
            MinWidth = 130,
        })];
        PlaceTypes Picked() => types.Where(x => true == x.IsChecked).Aggregate(PlaceTypes.None, (all, x) => all | (PlaceTypes)x.Tag!);
        // It's called this if it isn't given a name.
        void ShowName() => name.PlaceholderText = PlaceTypes.None == Picked() ? "Name" : (place with { Name = "", Types = Picked() }).Title;
        types.ForEach(x => x.IsCheckedChanged += (_, _) => ShowName());
        // It can't be both.
        CheckBox watch = types.Find(x => PlaceTypes.Spectator.Equals(x.Tag))!;
        CheckBox stay = types.Find(x => PlaceTypes.NoSpectators.Equals(x.Tag))!;
        watch.IsCheckedChanged += (_, _) => stay.IsChecked = true != watch.IsChecked && true == stay.IsChecked;
        stay.IsCheckedChanged += (_, _) => watch.IsChecked = true != stay.IsChecked && true == watch.IsChecked;
        ShowName();
        StackPanel form = new() { Spacing = 8, Width = 290 };
        form.Children.Add(new TextBlock { Text = -1 == index ? "New Point of Interest" : "Point of Interest", FontWeight = FontWeight.SemiBold });
        form.Children.Add(name);
        form.Children.Add(new TextBlock { Text = "What's there? Pick everything that is." });
        WrapPanel kinds = new() { ItemWidth = 145 };
        kinds.Children.AddRange(types);
        form.Children.Add(kinds);
        ShowForm(spot, form, name, -1 == index ? "Add" : "Save", () =>
        {
            PlaceTypes picked = Picked();
            string typed = name.Text?.Trim() ?? "";
            if (PlaceTypes.None == picked && 0 == typed.Length)
            {
                return "Enter a name or pick what's there.";
            }
            PointOfInterest changed = place with { Name = typed, Types = PlaceTypes.None == picked ? PlaceTypes.Other : picked };
            ChangePlaces(places =>
            {
                if (-1 == index)
                {
                    places.Add(changed);
                }
                else
                {
                    places[index] = changed;
                }
            });
            return "";
        });
    }

    // Shows a form next to a spot on the map, with a button to finish it and what's wrong if it can't be.
    private void ShowForm(Location spot, StackPanel form, Control first, string action, Func<string> finish)
    {
        TextBlock problem = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
        Button done = new() { Name = "FormDone", Content = action, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        form.Children.Add(problem);
        form.Children.Add(done);
        CourseMap.Children.Remove(formSpot);
        CourseMap.Children.Add(formSpot);
        MapPanel.SetLocation(formSpot, spot);
        // The spot has to be on the map before the form can be put by it.
        UpdateLayout();
        Flyout output = new() { Content = form, Placement = PlacementMode.RightEdgeAlignedTop };
        output.Opened += (_, _) => first.Focus();
        output.Closed += (_, _) =>
        {
            CourseMap.Children.Remove(formSpot);
            Form = null;
        };
        done.Click += (_, _) =>
        {
            if (busy)
            {
                return;
            }
            problem.Text = finish();
            problem.IsVisible = 0 < problem.Text.Length;
            if (!problem.IsVisible)
            {
                output.Hide();
            }
        };
        Form = form;
        output.ShowAt(formSpot);
    }
}
