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
using Avalonia.Interactivity;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Parts;

public partial class DistanceSegmentHolderPart : UserControl
{
    private readonly Distance distance;
    private readonly SegmentsPage page;
    public readonly List<UserControl> SegmentItems = [];

    public DistanceSegmentHolderPart(Event theEvent, SegmentsPage page, Distance distance,
                List<Distance> distances, List<Segment> segments, List<TimingLocation> locations)
    {
        InitializeComponent();
        // Filter typing before the box adds the text; a XAML TextInput handler runs too late to block it.
        NumAdd.FilterTyping(NumberValidation);
        this.distance = distance;
        this.page = page;
        List<Distance> otherDistances1 = [.. distances];
        otherDistances1.RemoveAll(x => x.Identifier == distance.Identifier);
        DistanceName.Text = distance.Name;
        ClearButton.IsEnabled = segments.Count > 0;
        CopyFromDistance.Items.Add(new ComboBoxItem()
        {
            Content = "",
            Tag = "-1"
        });
        foreach (Distance d in otherDistances1)
        {
            CopyFromDistance.Items.Add(new ComboBoxItem()
            {
                Content = d.Name,
                Tag = d.Identifier.ToString()
            });
        }
        CopyFromDistance.SelectedIndex = 0;
        int finishOccurrences = 0;
        int scoringType = theEvent.ScoringType(distance, id => distances.Find(d => d.Identifier == id));
        SegmentItems.Add(new SegmentHeaderPart(scoringType));
        //segmentHolder.Items.Add(new ASegmentHeader(theEvent));
        segments.Sort((x1, x2) => x1.CompareTo(x2));
        HashSet<int> loopIds = [.. segments.Where(s => s.IsLoop).Select(s => s.Identifier)];
        // Loops are in course order with the other segments, and each one's points are listed under it.
        foreach (Segment s in segments.Where(s => !s.IsSubSegment))
        {
            if (s.IsLoop)
            {
                SegmentItems.Add(new LoopSegmentPart(page, s, locations));
                foreach (Segment sub in segments.Where(sub => sub.ParentId == s.Identifier && !sub.IsLoop))
                {
                    SegmentItems.Add(new SegmentPart(theEvent, scoringType, page, sub, locations));
                }
                continue;
            }
            SegmentPart newSeg = new(theEvent, scoringType, page, s, locations);
            SegmentItems.Add(newSeg);
            if (s.LocationId == Constants.Timing.LOCATION_FINISH || s.LocationId == Constants.Timing.LOCATION_START)
            {
                finishOccurrences = s.Occurrence > finishOccurrences ? s.Occurrence : finishOccurrences;
            }
            finishOccurrences++;
        }
        // Points whose loop is gone are left at the end so they can be removed.
        foreach (Segment sub in segments.Where(sub => sub.IsSubSegment && !loopIds.Contains(sub.ParentId)))
        {
            SegmentItems.Add(new SegmentPart(theEvent, scoringType, page, sub, locations));
        }
    }

    private void AddLoopClick(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SegmentsPage", "Add loop clicked.");
        page.AddLoop(distance.Identifier);
    }

    private void AddClick(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SegmentsPage", "Add segment clicked.");
        _ = int.TryParse(NumAdd.Text, out int count);
        for (int i = 0; i < count; i++)
        {
            page.AddSegment(distance.Identifier);
        }
    }

    private void ClearClick(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SegmentsPage", "Clear segments clicked.");
        DialogBox.AsyncShow($"Remove all of the segments and loops for {distance.Name}? This can't be undone.", "Remove", "Cancel",
            () => page.ClearSegments(distance.Identifier));
    }

    private void CopyFromDistanceSelected(object? sender, SelectionChangedEventArgs e)
    {
        Log.D("UI.MainPages.SegmentsPage", "Copy from distance changed.");
        if (CopyFromDistance.SelectedIndex < 1)
        {
            return;
        }
        page.CopyFromDistance(distance.Identifier, Convert.ToInt32(((ComboBoxItem)CopyFromDistance.SelectedItem!).Tag!));
    }

    private void NumberValidation(object? sender, Avalonia.Input.TextInputEventArgs e)
    {
        e.Handled = !e.Text!.All(char.IsDigit);
    }
}
