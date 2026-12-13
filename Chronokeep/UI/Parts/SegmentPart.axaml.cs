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
using Avalonia.Input;
using Avalonia.Interactivity;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Chronokeep.UI.Parts;

public partial class SegmentPart : UserControl
{
    private readonly SegmentsPage page;
    public readonly Segment MySegment;
    private readonly Dictionary<string, int> locationDictionary;
    private readonly Event theEvent;
    private readonly int scoringType;

    [GeneratedRegex("[^0-9.]+")]
    private static partial Regex AllowedChars();

    public SegmentPart(Event theEvent, int scoringType, SegmentsPage page, Segment segment, List<TimingLocation> locations)
    {
        InitializeComponent();
        // Filter typing before the box adds the text; a XAML TextInput handler runs too late to block it.
        CumDistance.FilterTyping(DoubleValidation);
        this.page = page;
        this.theEvent = theEvent;
        this.scoringType = scoringType;
        MySegment = segment;
        locationDictionary = [];

        ComboBoxItem? selected = null, current;
        foreach (TimingLocation loc in locations)
        {
            current = new ComboBoxItem()
            {
                Content = loc.Name,
                Tag = loc.Identifier.ToString()
            };
            Location.Items.Add(current);
            if (MySegment.LocationId == loc.Identifier)
            {
                selected = current;
            }
            locationDictionary[loc.Identifier.ToString()] = loc.MaxOccurrences;
        }
        if (selected != null)
        {
            Location.SelectedItem = selected;
        }
        SegName.Text = MySegment.Name;
        // A point in a loop is moved in, and named for the time through the loop it's on.
        if (MySegment.IsSubSegment)
        {
            SegmentPanel.Margin = new Avalonia.Thickness(40, 0, 0, 0);
            SegmentPanel.Width = 1010;
            SegName.Width = 150;
        }
        // Occurrence. In a time based race it's the crossing in a lap, and in a backyard ultra the crossing in the hour.
        Occurrence.Items.Clear();
        {
            if (Location.SelectedItem == null || !locationDictionary.TryGetValue((string)((ComboBoxItem)Location.SelectedItem).Tag!, out int maxOccurrences))
            {
                maxOccurrences = 1;
            }
            selected = null;
            int start = 1;
            if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType && !MySegment.IsSubSegment
                && ((theEvent.CommonStartFinish && MySegment.LocationId == Constants.Timing.LOCATION_FINISH)
                || MySegment.LocationId == Constants.Timing.LOCATION_START))
            {
                start = 0;
            }
            for (int i = start; i <= maxOccurrences; i++)
            {
                current = new ComboBoxItem
                {
                    Content = i.ToString(),
                    Tag = i.ToString()
                };
                if (i == MySegment.Occurrence)
                {
                    selected = current;
                }
                Occurrence.Items.Add(current);
            }
            // Keep a crossing past the most the location allows, instead of changing it to the first one.
            if (selected == null && MySegment.Occurrence > maxOccurrences)
            {
                selected = new ComboBoxItem
                {
                    Content = MySegment.Occurrence.ToString(),
                    Tag = MySegment.Occurrence.ToString()
                };
                Occurrence.Items.Add(selected);
            }
            if (selected != null)
            {
                Occurrence.SelectedItem = selected;
            }
            else
            {
                Occurrence.SelectedIndex = 0;
            }
        }
        CumDistance.Text = MySegment.CumulativeDistance.ToString(CultureInfo.InvariantCulture);
        DistanceUnit.SelectedIndex = MySegment.DistanceUnit switch
        {
            Constants.Distances.KILOMETERS => 1,
            Constants.Distances.METERS => 2,
            Constants.Distances.YARDS => 3,
            Constants.Distances.FEET => 4,
            _ => 0
        };
        Gps.Text = MySegment.Gps;
        MapLink.Text = MySegment.MapLink;
        // A loop can start at this segment, and a point in a loop can make the loop start at the start line.
        SegName.TextChanged += (_, _) => page.SegmentTyped();
        CumDistance.TextChanged += (_, _) => page.SegmentTyped();
        CumDistance.LostFocus += (_, _) => page.SegmentChanged();
        Location.SelectionChanged += (_, _) => page.SegmentChanged();
        Occurrence.SelectionChanged += (_, _) => page.SegmentChanged();
        DistanceUnit.SelectionChanged += (_, _) => page.SegmentChanged();
    }

    /// <summary>Puts what's been typed into the segment.</summary>
    /// <param name="typing">A distance that isn't a number yet is still being typed, so it's left as it was without saying so.</param>
    public void UpdateSegment(bool typing = false)
    {
        Log.D("UI.MainPages.SegmentsPage", "Segments - Updating segment.");
        try
        {
            MySegment.Name = SegName.Text!;
            try
            {
                MySegment.LocationId = Convert.ToInt32(((ComboBoxItem)Location.SelectedItem!).Tag!);
            }
            catch
            {
                MySegment.LocationId = Constants.Timing.LOCATION_DUMMY;
            }
            if (!typing) MySegment.CumulativeDistance = Convert.ToDouble(CumDistance.Text, CultureInfo.InvariantCulture);
            else if (double.TryParse(CumDistance.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double distance)) MySegment.CumulativeDistance = distance;
            MySegment.DistanceUnit = DistanceUnit.SelectedIndex switch
            {
                1 => Constants.Distances.KILOMETERS,
                2 => Constants.Distances.METERS,
                3 => Constants.Distances.YARDS,
                4 => Constants.Distances.FEET,
                _ => Constants.Distances.MILES,
            };
            if (Occurrence is { SelectedItem: not null }) MySegment.Occurrence = Convert.ToInt32(((ComboBoxItem)Occurrence.SelectedItem).Tag!);
            else MySegment.Occurrence = -1;
            MySegment.Gps = Gps.Text!;
            MySegment.MapLink = MapLink.Text!;
        }
        catch
        {
            DialogBox.AsyncShow("Error with values given.");
        }
    }

    private void SelectAll(object? sender, FocusChangedEventArgs e)
    {
        TextBox src = (TextBox)e.Source!;
        src.SelectAll();
    }

    private void Location_Changed(object? sender, SelectionChangedEventArgs e)
    {
        Occurrence.Items.Clear();
        if (Location.SelectedItem == null || !locationDictionary.TryGetValue((string)((ComboBoxItem)Location.SelectedItem).Tag!, out int maxOccurrences))
        {
            maxOccurrences = 1;
        }
        // The location just picked, which isn't saved to the segment yet.
        int locationId = Location.SelectedItem != null && int.TryParse((string)((ComboBoxItem)Location.SelectedItem).Tag!, out int selectedId) ? selectedId : MySegment.LocationId;
        int start = 1;
        if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType && MySegment is { IsSubSegment: false }
            && ((theEvent.CommonStartFinish && Constants.Timing.LOCATION_FINISH == locationId)
            || Constants.Timing.LOCATION_START == locationId))
        {
            start = 0;
        }
        for (int i = start; i <= maxOccurrences; i++)
        {
            Occurrence.Items.Add(new ComboBoxItem()
            {
                Content = i.ToString(),
                Tag = i.ToString()
            });
        }
        Occurrence.SelectedIndex = 0;
    }

    private void DoubleValidation(object? sender, TextInputEventArgs e)
    {
        e.Handled = AllowedChars().IsMatch(e.Text!);
    }

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SegmentsPage", "Removing an item.");
        page.RemoveSegment(MySegment);
    }
}
