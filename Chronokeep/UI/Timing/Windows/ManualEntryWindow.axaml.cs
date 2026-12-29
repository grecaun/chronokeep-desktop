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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.UI.Util;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Timing.Windows;

public partial class ManualEntryWindow : ChronokeepWindow
{
    private readonly IMainWindow window;
    private readonly IdbInterface database;
    private readonly Event? theEvent;

    private readonly HashSet<string> bibsAdded = [];

    private readonly bool dnf;
    // True while asking what to do about someone who's already marked DNF.
    private bool asking;

    private ManualEntryWindow(IMainWindow window, IdbInterface database, List<TimingLocation> locations)
    {
        InitializeComponent();
        ChronokeepInitialize();
        Topmost = true;
        this.window = window;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null)
        {
            return;
        }
        DateBox.SelectedDate = EventDates.Parse(theEvent.Date);
        UpdateLocations(locations);
    }

    // For Add DNF Entry use
    private ManualEntryWindow(IMainWindow window, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        Topmost = true;
        this.window = window;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null)
        {
            return;
        }
        dnf = true;
        List<TimingLocation> locations = database.GetTimingLocations(theEvent.Identifier);
        locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
        UpdateLocations(locations);
    }

    private void ClearBib()
    {
        BibBox.Clear();
        BibBox.Focus();
    }

    private void UpdateLocations(List<TimingLocation> locations)
    {
        int selectedLoc;
        try
        {
            selectedLoc = LocationBox.SelectedIndex < 0 ? Constants.Timing.LOCATION_FINISH : Convert.ToInt32(((ComboBoxItem)LocationBox.SelectedItem!).Tag);
        }
        catch
        {
            selectedLoc = Constants.Timing.LOCATION_FINISH;
        }

        ComboBoxItem? selected = null;
        LocationBox.Items.Clear();
        foreach (TimingLocation loc in locations)
        {
            ComboBoxItem current = new()
            {
                Content = loc.Name,
                Tag = loc.Identifier.ToString()
            };
            LocationBox.Items.Add(current);
            if (loc.Identifier == selectedLoc)
            {
                selected = current;
            }
        }
        if (selected != null)
        {
            LocationBox.SelectedItem = selected;
        }
        else
        {
            LocationBox.SelectedIndex = 0;
        }
    }

    public static ManualEntryWindow NewWindow(IMainWindow window, IdbInterface database, List<TimingLocation>? locations = null)
    {
        return locations == null ? new ManualEntryWindow(window, database) : new ManualEntryWindow(window, database, locations);
    }

    /// <summary>
    /// Finds the bib someone is registered with, since it might have been typed in a different case.
    /// </summary>
    /// <param name="typed">The bib that was typed.</param>
    /// <returns>The bib as it was registered, or the bib that was typed if nobody has it.</returns>
    private string MatchBib(string typed)
    {
        List<string> bibs = [.. database.GetParticipants(theEvent!.Identifier).Select(x => x.Bib)];
        return bibs.Find(x => x == typed)
            ?? bibs.Find(x => x.Equals(typed, StringComparison.OrdinalIgnoreCase))
            ?? typed;
    }

    /// <summary>
    /// Finds how long after the event someone's distance started.
    /// </summary>
    /// <param name="bib">The bib of the person.</param>
    /// <returns>The offset, or 0 if nobody has the bib.</returns>
    private (int seconds, int milliseconds) GetStartOffset(string bib)
    {
        (int seconds, int milliseconds) output = (0, 0);
        List<Distance> distances = database.GetDistances(theEvent!.Identifier);
        // Someone removed from registration may still hold a bib that's been given to someone else.
        Participant? person = database.GetParticipants(theEvent.Identifier)
            .OrderBy(x => x.EventSpecific.IsRemoved)
            .FirstOrDefault(x => x.Bib == bib);
        Distance? distance = distances.Find(x => x.Identifier == person?.EventSpecific.DistanceIdentifier);
        // Late starts are counted from when the distance they're linked to started.
        if (distance != null && Constants.Timing.DISTANCE_TYPE_LATE == distance.Type)
        {
            distance = distances.Find(x => x.Identifier == distance.LinkedDistance) ?? distance;
        }
        // The start offset of a backyard ultra is its interval.
        if (distance != null && Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA != theEvent.EventType)
        {
            output = (distance.StartOffsetSeconds, distance.StartOffsetMilliseconds);
        }
        return output;
    }

    private void AddDnf()
    {
        Log.D("UI.Timing.ManualEntryWindow", "DNF entry detected.");
        if (asking) return;
        string bib = MatchBib(BibBox.Text?.Trim() ?? "");
        if (string.IsNullOrEmpty(bib))
        {
            DialogBox.AsyncShow("Invalid bib value given.");
            return;
        }
        string timeVal = TimeBox.Text!.Replace('_', '0');
        int locationId = Convert.ToInt32(((ComboBoxItem)LocationBox.SelectedItem!).Tag);
        DateTime time;
        long hours = Convert.ToInt32(timeVal[..2]);
        long minutes = Convert.ToInt32(timeVal.Substring(3, 2));
        long seconds = Convert.ToInt32(timeVal.Substring(6, 2));
        long milliseconds = Convert.ToInt32(timeVal.Substring(9, 3));
        if (hours == minutes && minutes == seconds && seconds == milliseconds && milliseconds == 0)
        {
            time = RaceClock.Now;
        }
        else
        {
            if (NetTimeButton.IsChecked == true)
            {
                (int seconds, int milliseconds) startOffset = GetStartOffset(bib);
                time = EventDates.Parse(theEvent!.Date);
                milliseconds += theEvent.StartMilliseconds + startOffset.milliseconds;
                // -1 is a race that hasn't started yet, which is counted from midnight.
                seconds += (minutes * 60) + (hours * 3600) + Math.Max(0, theEvent.StartSeconds) + startOffset.seconds;
            }
            else if (ClockTimeButton.IsChecked == true)
            {
                time = EventDates.Parse(theEvent!.Date);
                milliseconds += theEvent.StartMilliseconds;
                seconds += (minutes * 60) + (hours * 3600) + Math.Max(0, theEvent.StartSeconds);
            }
            else
            {
                time = DateTime.Parse($"{DateBox.SelectedDate?.ToString("yyyy/M/d", CultureInfo.InvariantCulture) ?? DateTime.Now.ToString("yyyy/M/d", CultureInfo.InvariantCulture)} 00:00:00.000", CultureInfo.InvariantCulture);
                if (hours > 23)
                {
                    hours = 23;
                }
                seconds += (minutes * 60) + (hours * 3600);
            }
            time = time.AddSeconds(seconds);
            time = time.AddMilliseconds(milliseconds);
        }
        ChipRead newEntry = new(theEvent!.Identifier, locationId, bib, time, Constants.Timing.CHIPREAD_STATUS_DNF);
        Log.D("UI.Timing.ManualEntryWindow", $"Bib {BibBox} LocationId {locationId} Time {newEntry.TimeString}");
        if (GetDnfs(bib).LastOrDefault() is { } earlier)
        {
            AskToReplace(earlier, newEntry);
            return;
        }
        database.AddChipRead(newEntry);
        bibsAdded.Add(bib);
        ClearBib();
    }

    /// <summary>Gets the entries that mark a bib as DNF, in the order they happened.</summary>
    private List<ChipRead> GetDnfs(string bib) =>
        [.. database.GetChipReads(theEvent!.Identifier)
            .Where(x => x.Bib == bib && Constants.Timing.CHIPREAD_STATUS_DNF == x.Status)
            .OrderBy(x => x.Time)];

    /// <summary>
    /// Asks what to do about a DNF for someone who already has one, since only one of them counts.
    /// </summary>
    private void AskToReplace(ChipRead earlier, ChipRead newEntry)
    {
        asking = true;
        string marked = Constants.Timing.EVENT_TYPE_TIME == theEvent!.EventType ? "finished" : "DNF";
        string place = earlier.LocationName.Length > 0 ? $" at {earlier.LocationName}" : "";
        DialogBox.AsyncShow(
            $"Bib {newEntry.Bib} was already marked {marked}{place} at {earlier.Time:HH:mm:ss}. Do you want to replace that with this new entry at {newEntry.Time:HH:mm:ss}?",
            "Replace",
            "Keep Old Entry",
            () =>
            {
                asking = false;
                ReplaceDnf(newEntry);
                ClearBib();
            },
            () =>
            {
                asking = false;
                ClearBib();
            });
    }

    /// <summary>
    /// Ignores someone's earlier DNF entries, adds the new one, and scores everything again right away, since what was
    /// scored used the earlier ones.
    /// </summary>
    private void ReplaceDnf(ChipRead newEntry)
    {
        List<ChipRead> earlier = GetDnfs(newEntry.Bib);
        foreach (ChipRead read in earlier)
        {
            read.Status = Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE;
        }
        database.SetChipReadStatuses(earlier);
        database.AddChipRead(newEntry);
        Recalculate();
    }

    private void Recalculate()
    {
        database.ResetTimingResultsEvent(theEvent!.Identifier);
        window.NotifyTimingWorker();
    }

    private void AddEntry()
    {
        Log.D("UI.Timing.ManualEntryWindow", "Manual entry detected.");
        string bib = MatchBib(BibBox.Text?.Trim() ?? "");
        if (bib.Length < 1)
        {
            DialogBox.AsyncShow("Invalid bib value given.");
            return;
        }
        string timeVal = TimeBox.Text!.Replace('_', '0');
        int locationId = Convert.ToInt32(((ComboBoxItem)LocationBox.SelectedItem!).Tag);
        DateTime time;
        long hours = Convert.ToInt32(timeVal[..2]);
        long minutes = Convert.ToInt32(timeVal.Substring(3, 2));
        long seconds = Convert.ToInt32(timeVal.Substring(6, 2));
        long milliseconds = Convert.ToInt32(timeVal.Substring(9, 3));
        if (hours == minutes && minutes == seconds && seconds == milliseconds && milliseconds == 0)
        {
            DialogBox.AsyncShow("No time value specified.");
            return;
        }
        if (NetTimeButton.IsChecked == true)
        {
            (int seconds, int milliseconds) startOffset = GetStartOffset(bib);
            time = EventDates.Parse(theEvent!.Date);
            milliseconds += theEvent.StartMilliseconds + startOffset.milliseconds;
            // -1 is a race that hasn't started yet, which is counted from midnight.
            seconds += (minutes * 60) + (hours * 3600) + Math.Max(0, theEvent.StartSeconds) + startOffset.seconds;
        }
        else if (ClockTimeButton.IsChecked == true)
        {
            time = EventDates.Parse(theEvent!.Date);
            milliseconds += theEvent.StartMilliseconds;
            seconds += (minutes * 60) + (hours * 3600) + Math.Max(0, theEvent.StartSeconds);
        }
        else
        {
            time = DateTime.Parse($"{DateBox.SelectedDate?.ToString("yyyy/M/d", CultureInfo.InvariantCulture) ?? DateTime.Now.ToString("yyyy/M/d", CultureInfo.InvariantCulture)} 00:00:00.000", CultureInfo.InvariantCulture);
            if (hours > 23)
            {
                hours = 23;
            }
            seconds += (minutes * 60) + (hours * 3600);
        }
        time = time.AddSeconds(seconds);
        time = time.AddMilliseconds(milliseconds);
        ChipRead newEntry = new(theEvent!.Identifier, locationId, bib, time, Constants.Timing.CHIPREAD_STATUS_NONE);
        Log.D("UI.Timing.ManualEntryWindow", $"Bib {BibBox} LocationId {locationId} Time {newEntry.TimeString}");
        database.AddChipRead(newEntry);
        bibsAdded.Add(bib);
        ClearBib();
    }

    private void Window_Closing(object sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
        if (bibsAdded.Count <= 0) return;
        Recalculate();
    }

    private void Enter_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (dnf)
        {
            AddDnf();
        }
        else
        {
            AddEntry();
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (dnf)
        {
            AddDnf();
        }
        else
        {
            AddEntry();
        }
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
