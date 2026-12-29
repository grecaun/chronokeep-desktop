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

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Chronokeep.Maps;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Courses;

// Adding segments from the course map.
public partial class CourseWindow
{
    // Segments that were added here. They aren't the distance's until the course is saved.
    private readonly HashSet<Segment> added = new(ReferenceEqualityComparer.Instance);
    // Every segment's marker, including ones that undoing took away.
    private readonly Dictionary<Segment, SegmentMarker> allMarkers = new(ReferenceEqualityComparer.Instance);

    /// <summary>Where new segments can go, or null if they can't be added here.</summary>
    internal NewSegments? NewSegments { get; init; }

    // Makes the marker for a segment. It's shown once the segment is on the course.
    private void AddMarker(Segment segment, SegmentMarker.Shape shape)
    {
        SegmentMarker marker = new(SegmentName(segment), shape) { IsVisible = false };
        marker.ContextMenu = SegmentMenu(marker);
        marker.PointerPressed += Segment_PointerPressed;
        marker.PointerMoved += Segment_PointerMoved;
        marker.PointerReleased += Segment_PointerReleased;
        allMarkers[segment] = marker;
        segmentMarkers.Add(marker);
    }

    // Has a marker for each segment there is now, since undoing can take away one that was added or bring it back.
    private void MatchMarkers()
    {
        List<SegmentMarker> now = route.Pins.Pins.ConvertAll(x => allMarkers[x.Segment]);
        foreach (SegmentMarker marker in segmentMarkers.Except(now))
        {
            CourseMap.Children.Remove(marker);
        }
        segmentMarkers.Clear();
        segmentMarkers.AddRange(now);
        SegmentsToggle.IsEnabled = 0 < segmentMarkers.Count;
        ToolTip.SetTip(SegmentsToggle, SegmentsToggle.IsEnabled ? "Show the segments on the course. Drag one to move it, and right-click it to set its distance."
            : "Right-click the course to add a segment, or add them to this distance on the Segments page.");
    }

    // A segment that doesn't exist, for showing distances the way the segments on the course do.
    private Segment UnitSegment()
    {
        int unit = 0 < Constants.Distances.Meters(distance.DistanceUnit) ? distance.DistanceUnit : Constants.Distances.MILES;
        return 0 < route.Pins.Pins.Count ? route.Pins.Pins[0].Segment
            : new Segment(distance.EventIdentifier, distance.Identifier, Constants.Timing.LOCATION_DUMMY, 0, 0, 0, unit, "", "", "");
    }

    // Adds what makes a new segment at a spot on the line. The course can go past it more than once.
    private void AddNewSegmentItems(ContextMenu menu, List<double> alongs)
    {
        if (null == NewSegments || !route.Pins.HasLine)
        {
            return;
        }
        if (0 == segmentMarkers.Count)
        {
            menu.Items.Add(new Separator());
        }
        foreach (double along in alongs)
        {
            MenuItem item = Item(1 < alongs.Count ? $"New Segment Here, {DistanceText(UnitSegment(), route.Pins.DistanceAt(along))} In..." : "New Segment Here...", "add_16_regular");
            item.Click += (_, _) => AskSegment(along);
            menu.Items.Add(item);
        }
    }

    /// <summary>
    /// Asks what a new segment is called and where it's read.
    /// </summary>
    /// <param name="along">How many meters along the line it goes.</param>
    internal void AskSegment(double along)
    {
        if (null == NewSegments)
        {
            return;
        }
        // On a loop, it's a point in the loop.
        CoursePin? loop = route.Pins.Pins.Find(x => x.Segment.IsLoop && route.Pins.Part(x) is (double start, double end) && along > start + 1 && along < end - 1);
        List<Segment> others = CurrentSegments();
        int unit = null != loop ? loop.Segment.DistanceUnit : 0 < Constants.Distances.Meters(distance.DistanceUnit) ? distance.DistanceUnit : Constants.Distances.MILES;
        Segment segment = new(distance.EventIdentifier, distance.Identifier, Constants.Timing.LOCATION_DUMMY, 1, 0, 0, unit, "", "", "")
        {
            ParentId = loop?.Segment.Identifier ?? Constants.Timing.SEGMENT_NO_PARENT,
        };
        double meters = route.Pins.DistanceAt(along) - (null == loop ? 0 : route.Pins.DistanceAt(route.Pins.Part(loop)!.Value.Start));
        segment.CumulativeDistance = meters / segment.UnitMeters;

        TextBox name = new() { Name = "SegmentName", PlaceholderText = "Name", MaxLength = 100 };
        ComboBox location = new() { Name = "SegmentLocation", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = NewSegments.Locations.ConvertAll(x => x.Name) };
        ComboBox occurrence = new() { Name = "SegmentOccurrence", HorizontalAlignment = HorizontalAlignment.Stretch };
        location.SelectionChanged += (_, _) =>
        {
            if (0 > location.SelectedIndex)
            {
                return;
            }
            segment.LocationId = NewSegments.Locations[location.SelectedIndex].Identifier;
            List<int> free = NewSegments.Free(others, segment);
            occurrence.ItemsSource = free;
            occurrence.SelectedItem = 0 < free.Count ? NewSegments.Suggest(others, segment, free) : null;
        };
        // Most segments are somewhere other than the start and finish.
        List<TimingLocation> open = NewSegments.Locations.FindAll(x =>
        {
            segment.LocationId = x.Identifier;
            return 0 < NewSegments.Free(others, segment).Count;
        });
        TimingLocation? likely = open.Find(x => 0 < x.Identifier) ?? open.FirstOrDefault() ?? NewSegments.Locations.Find(x => 0 < x.Identifier);
        location.SelectedIndex = null == likely ? 0 : NewSegments.Locations.IndexOf(likely);
        StackPanel form = new() { Spacing = 8, Width = 260 };
        form.Children.Add(new TextBlock
        {
            Text = null == loop ? $"New Segment at {DistanceText(segment, meters)}" : $"New Point in {SegmentName(loop.Segment)}, {DistanceText(segment, meters)} In",
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        form.Children.Add(name);
        form.Children.Add(new TextBlock { Text = "Location" });
        form.Children.Add(location);
        form.Children.Add(new TextBlock { Text = null == loop ? "Occurrence" : "Occurrence each time through the loop" });
        form.Children.Add(occurrence);
        ShowForm(route.Pins.LineBetween(along, along)[0], form, name, "Add", () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                return "Enter a name.";
            }
            if (occurrence.SelectedItem is not int picked)
            {
                return $"{location.SelectedItem} doesn't have an occurrence that isn't used. Pick another location, or raise its occurrences on the Locations page.";
            }
            segment.Name = name.Text.Trim();
            segment.Occurrence = picked;
            // Saving works the distance out from the map.
            segment.CumulativeDistance = 0;
            AddSegment(segment, loop?.Segment, along);
            return "";
        });
    }

    private void AddSegment(Segment segment, Segment? inLoop, double along)
    {
        if (busy || locked)
        {
            return;
        }
        unsaved = true;
        added.Add(segment);
        AddMarker(segment, SegmentMarker.Shape.Whole);
        route.AddSegment(segment, inLoop, along);
        SegmentsToggle.IsChecked = true;
        ShowCourse();
    }

    // The distance's segments with the distances they have on the map now.
    private List<Segment> CurrentSegments()
    {
        return route.Pins.Pins.ConvertAll(pin =>
        {
            Segment output = pin.Segment.Clone();
            double value = route.Pins.SegmentDistance(pin);
            if (output.IsLoop)
            {
                output.SegmentDistance = value;
            }
            else
            {
                output.CumulativeDistance = value;
            }
            return output;
        });
    }

    // Takes a segment off the course. One that was added here is deleted, since it isn't the distance's yet.
    private void TakeOff(int index)
    {
        ChangeSegment(index, (pins, pin) =>
        {
            if (added.Contains(pin.Segment))
            {
                pins.Pins.Remove(pin);
            }
            else
            {
                pins.Remove(pin);
            }
        });
    }

    // Saves the segments that were added and are on the course.
    private void SaveNewSegments()
    {
        List<Segment> output = [];
        foreach (CoursePin pin in route.Pins.Pins.Where(x => added.Contains(x.Segment) && null != x.Place && route.Pins.HasLine))
        {
            pin.Segment.CumulativeDistance = route.Pins.SegmentDistance(pin);
            output.Add(pin.Segment);
        }
        if (0 < output.Count)
        {
            NewSegments?.Save(output);
        }
    }
}
