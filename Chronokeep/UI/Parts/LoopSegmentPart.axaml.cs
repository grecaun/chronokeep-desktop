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
using System.Linq;
using System.Text.RegularExpressions;

namespace Chronokeep.UI.Parts;

/// <summary>
/// A loop segment: a part of the course that's run more than once. Its points are the segment rows under it.
/// </summary>
public partial class LoopSegmentPart : UserControl
{
    private readonly SegmentsPage page;
    public readonly Segment MySegment;
    private readonly Dictionary<string, int> locationDictionary = [];

    [GeneratedRegex("[^0-9.]+")]
    private static partial Regex AllowedChars();

    public LoopSegmentPart(SegmentsPage page, Segment segment, List<TimingLocation> locations)
    {
        InitializeComponent();
        LoopLength.FilterTyping(DoubleValidation);
        LoopCount.FilterTyping(NumberValidation);
        this.page = page;
        MySegment = segment;
        ComboBoxItem? selected = null;
        foreach (TimingLocation loc in locations)
        {
            ComboBoxItem current = new()
            {
                Content = loc.Name,
                Tag = loc.Identifier.ToString()
            };
            Location.Items.Add(current);
            if (MySegment.LocationId == loc.Identifier)
            {
                selected = current;
            }
            // The page leaves the start and finish's last crossing off, since a normal segment can't be there, but a loop's last time through can.
            locationDictionary[loc.Identifier.ToString()] = loc.Identifier is Constants.Timing.LOCATION_FINISH or Constants.Timing.LOCATION_START
                ? loc.MaxOccurrences + 1
                : loc.MaxOccurrences;
        }
        if (selected != null)
        {
            Location.SelectedItem = selected;
        }
        FillOccurrences();
        SegName.Text = MySegment.Name;
        LoopLength.Text = MySegment.SegmentDistance.ToString(CultureInfo.InvariantCulture);
        LoopCount.Text = MySegment.LoopCount.ToString(CultureInfo.InvariantCulture);
        DistanceUnit.SelectedIndex = MySegment.DistanceUnit switch
        {
            Constants.Distances.KILOMETERS => 1,
            Constants.Distances.METERS => 2,
            Constants.Distances.YARDS => 3,
            Constants.Distances.FEET => 4,
            _ => 0
        };
        // Where the loop starts depends on its reader and how many crossings it takes, and a loop after it starts where it's done.
        Location.SelectionChanged += (_, _) => page.SegmentChanged();
        Occurrence.SelectionChanged += (_, _) => page.SegmentChanged();
        SegName.TextChanged += (_, _) => page.SegmentTyped();
        LoopLength.TextChanged += (_, _) => page.SegmentTyped();
        LoopCount.TextChanged += (_, _) => page.SegmentTyped();
        LoopLength.LostFocus += (_, _) => page.SegmentChanged();
        LoopCount.LostFocus += (_, _) => page.SegmentChanged();
        DistanceUnit.SelectionChanged += (_, _) => page.SegmentChanged();
    }

    /// <summary>Shows where the loop starts.</summary>
    /// <param name="at">The segment or loop it starts at, or null for the start.</param>
    public void ShowStart(Segment? at)
    {
        if (at == null)
        {
            StartsAt.Text = "Start";
        }
        else
        {
            string name = string.IsNullOrWhiteSpace(at.Name) ? $"Crossing {at.Occurrence}" : at.Name.Trim();
            string distance = MySegment.CumulativeDistance > 0
                ? $" ({MySegment.CumulativeDistance:0.##} {Constants.Distances.DistanceString(MySegment.DistanceUnit)})" : "";
            StartsAt.Text = $"{(at.IsLoop ? "End of " : "")}{name}{distance}";
        }
        ToolTip.SetTip(StartsAt, StartsAt.Text);
    }

    /// <summary>Says the point is the start line the first time through the loop, or hides that when there's no point.</summary>
    public void ShowStartNote(string? pointName)
    {
        string name = string.IsNullOrWhiteSpace(pointName) ? "The first point" : pointName.Trim();
        string reader = Location.SelectedItem is ComboBoxItem { Content: string location } ? location : "its reader";
        StartNote.Text = $"The first time through, {name} is the start line, so the first crossing of {reader} finishes the first time through.";
        StartNote.IsVisible = pointName != null;
    }

    // How many times the reader is crossed in one time through the loop, from 1 to as many as the reader allows.
    private void FillOccurrences()
    {
        Occurrence.Items.Clear();
        if (Location.SelectedItem == null || !locationDictionary.TryGetValue((string)((ComboBoxItem)Location.SelectedItem).Tag!, out int maxOccurrences))
        {
            maxOccurrences = 1;
        }
        int selectedIndex = 0;
        for (int i = 1; i <= Math.Max(1, maxOccurrences); i++)
        {
            Occurrence.Items.Add(new ComboBoxItem
            {
                Content = i.ToString(),
                Tag = i.ToString()
            });
            if (i == MySegment.Occurrence)
            {
                selectedIndex = i - 1;
            }
        }
        Occurrence.SelectedIndex = selectedIndex;
    }

    public void UpdateSegment()
    {
        try
        {
            MySegment.Name = SegName.Text ?? "";
            MySegment.LocationId = Location.SelectedItem is ComboBoxItem { Tag: string tag } ? Convert.ToInt32(tag) : Constants.Timing.LOCATION_DUMMY;
            MySegment.Occurrence = Occurrence.SelectedItem is ComboBoxItem { Tag: string occ } ? Convert.ToInt32(occ) : 1;
            MySegment.SegmentDistance = double.TryParse(LoopLength.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double length) ? length : 0;
            MySegment.LoopCount = int.TryParse(LoopCount.Text, out int count) ? count : 0;
            MySegment.DistanceUnit = DistanceUnit.SelectedIndex switch
            {
                1 => Constants.Distances.KILOMETERS,
                2 => Constants.Distances.METERS,
                3 => Constants.Distances.YARDS,
                4 => Constants.Distances.FEET,
                _ => Constants.Distances.MILES,
            };
        }
        catch
        {
            DialogBox.AsyncShow("Error with values given.");
        }
    }

    private void SelectAll(object? sender, FocusChangedEventArgs e)
    {
        ((TextBox)e.Source!).SelectAll();
    }

    private void Location_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (MySegment == null) return;
        FillOccurrences();
    }

    private void DoubleValidation(object? sender, TextInputEventArgs e)
    {
        e.Handled = AllowedChars().IsMatch(e.Text!);
    }

    private void NumberValidation(object? sender, TextInputEventArgs e)
    {
        e.Handled = !e.Text!.All(char.IsDigit);
    }

    private void AddPoint_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Parts.LoopSegmentPart", "Adding a point to a loop.");
        page.AddSubSegment(MySegment);
    }

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Parts.LoopSegmentPart", "Removing a loop.");
        page.RemoveSegment(MySegment);
    }
}
