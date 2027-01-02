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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Chronokeep.UI.MainPages.Timing;

public partial class AlarmsPage : UserControl, ISubPage
{
    private readonly IdbInterface database;
    private readonly TimingPage parent;
    private readonly Event? theEvent;

    public AlarmsPage(TimingPage parent, IdbInterface database)
    {
        InitializeComponent();
        this.parent = parent;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null || theEvent.Identifier < 0)
        {
            Log.E("UI.Timing.AlarmsPage", "Something went wrong and no proper event was returned.");
            return;
        }
        parent.SetReaders([], false);
        UpdateAlarms();
    }

    public void CancelableUpdateView(CancellationToken token) { }

    public void Search(CancellationToken token) { }

    public void UpdateView() { }

    public void UpdateAlarms()
    {
        Log.D("UI.Timing.AlarmsPage", "Updating View.");
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        AlarmsBox.Items.Clear();
        List<Alarm> alarms = Alarm.GetAlarms();
        alarms.Sort();
        foreach (Alarm alarm in alarms)
        {
            AlarmsBox.Items.Add(new AlarmPart(this, alarm));
        }
        UpdateWinnerAlarms();
    }

    // Winners are only known while racing in distance based distances, and linked ones are placed with the one they're linked to.
    private void UpdateWinnerAlarms()
    {
        WinnerRows.Children.Clear();
        WinnerPanel.IsVisible = theEvent!.Scores(Constants.Timing.EVENT_TYPE_DISTANCE);
        if (!WinnerPanel.IsVisible) return;
        List<Distance> distances = [.. database.GetDistances(theEvent.Identifier)
            .Where(x => Constants.Timing.DISTANCE_NO_LINKED_ID == x.LinkedDistance && Constants.Timing.EVENT_TYPE_DISTANCE == theEvent.ScoringType(x))
            .Order()];
        bool several = distances.Count > 1;
        WinnerHint.Text = "Sounds an alarm when a winner finishes. Leave a box blank for none."
            + (several ? " Each Distance is for every distance that doesn't have its own numbers." : "");
        WinnerRows.Children.Add(new WinnerAlarmPart(theEvent, several ? "Each Distance" : "Winners"));
        // One distance can use the event's, unless it already has its own.
        foreach (Distance distance in distances.Where(x => several || x.HasWinnerAlarms))
        {
            WinnerRows.Children.Add(new WinnerAlarmPart(distance));
        }
    }

    private void SaveWinnerAlarms()
    {
        foreach (WinnerAlarmPart row in WinnerRows.Children.Cast<WinnerAlarmPart>())
        {
            if (row.DistanceId is not int distanceId)
            {
                theEvent!.OverallWinnerAlarms = row.Overall;
                theEvent.AgeGroupWinnerAlarms = row.AgeGroup;
                theEvent.WinnerAlarmsDoubleDip = row.DoubleDip;
                database.UpdateEvent(theEvent);
            }
            else if (database.GetDistance(distanceId) is Distance distance)
            {
                distance.OverallWinnerAlarms = row.Overall;
                distance.AgeGroupWinnerAlarms = row.AgeGroup;
                distance.WinnerAlarmsDoubleDip = row.DoubleDip;
                database.UpdateDistance(distance);
            }
        }
    }

    /// <summary>Shows which alarms have gone off, without losing changes that haven't been saved.</summary>
    public void UpdateEnabled()
    {
        foreach (AlarmPart? alarm in AlarmsBox.Items.Cast<AlarmPart?>())
        {
            alarm!.UpdateEnabled();
        }
    }

    public void Closing()
    {
        Log.D("UI.Timing.AlarmsPage", "Closing Page.");
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value !=
            Constants.Settings.SETTING_TRUE) return;
        if (theEvent == null || theEvent.Identifier < 0) return;
        // The page is going away, so everything that can be saved is.
        List<AlarmPart> rows = [.. AlarmsBox.Items.Cast<AlarmPart>()];
        HashSet<(string, string)> repeated = Repeated(rows);
        SaveAlarms([.. rows.Where(x => !repeated.Contains(Watched(x)))]);
        if (repeated.Count > 0)
        {
            DialogBox.AsyncShow($"There's more than one alarm for {Names(repeated)}, so changes to those weren't saved.");
        }
    }

    // The bib and chip in a row's boxes.
    private static (string Bib, string Chip) Watched(AlarmPart row)
    {
        Alarm alarm = row.GetUpdatedAlarm();
        return (alarm.Bib, alarm.Chip);
    }

    private static bool IsBlank((string Bib, string Chip) watched) => watched.Bib.Length == 0 && watched.Chip.Length == 0;

    /// <summary>Gets the bibs and chips that are in more than one row.</summary>
    private static HashSet<(string Bib, string Chip)> Repeated(List<AlarmPart> rows) =>
        [.. rows.Select(Watched).Where(x => !IsBlank(x)).GroupBy(x => (x.Bib, ChipMatch.WithoutLeadingZeros(x.Chip).ToUpperInvariant())).Where(x => x.Count() > 1).SelectMany(x => x)];

    private static string Names(IEnumerable<(string Bib, string Chip)> watched) =>
        string.Join(", ", watched.Select(x => x.Bib.Length > 0 ? $"bib {x.Bib}" : $"chip {x.Chip}"));

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS()
    {
        Log.D("UI.Timing.AlarmsPage", "Ctrl+S pressed.");
        if (AlarmErrors())
        {
            return;
        }
        SaveAlarms([.. AlarmsBox.Items.Cast<AlarmPart>()]);
    }

    internal void RemoveAlarm(AlarmPart alarm)
    {
        // What was saved, since the bib or chip may have been changed since.
        Alarm saved = alarm.Saved;
        Log.D("UI.Timing.AlarmsPage", $"Alarm has ID of {saved.Identifier}");
        if (saved.Identifier >= 0)
        {
            database.DeleteAlarm(saved);
        }
        Alarm.RemoveAlarm(saved);
        AlarmsBox.Items.Remove(alarm);
    }

    public void KeyboardCtrlZ()
    {
        Log.D("UI.Timing.AlarmsPage", "Ctrl+Z pressed.");
        UpdateAlarms();
    }

    // Rows without a bib or chip are left out, since they'd never go off.
    private void SaveAlarms(List<AlarmPart> toSave)
    {
        Log.D("UI.Timing.AlarmsPage", "Saving Alarms.");
        List<(AlarmPart Row, Alarm Updated)> rows = [.. toSave.Select(x => (x, x.GetUpdatedAlarm()))];
        // Saving only replaces alarms with the same bib and chip, so ones changed to another are removed first.
        foreach ((AlarmPart row, Alarm updated) in rows)
        {
            if (row.Saved.Identifier >= 0 && (row.Saved.Bib != updated.Bib || row.Saved.Chip != updated.Chip))
            {
                database.DeleteAlarm(row.Saved);
            }
        }
        Alarm.ClearAlarms();
        foreach ((AlarmPart row, Alarm updated) in rows)
        {
            if (!IsBlank((updated.Bib, updated.Chip)))
            {
                Alarm.AddAlarm(updated);
            }
            row.SetSaved(updated);
        }
        Alarm.SaveAlarms(theEvent!.Identifier, database);
        SaveWinnerAlarms();
    }

    // Says which bibs or chips are in more than one row, so they can be fixed before saving.
    private bool AlarmErrors()
    {
        HashSet<(string, string)> repeated = Repeated([.. AlarmsBox.Items.Cast<AlarmPart>()]);
        if (repeated.Count < 1) return false;
        DialogBox.AsyncShow($"Unable to save, there's more than one alarm for {Names(repeated)}.");
        return true;
    }

    private void DoneButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.AlarmsPage", "Done clicked.");
        parent.LoadMainDisplay();
    }

    private void SaveButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.AlarmsPage", "Save button clicked.");
        if (AlarmErrors())
        {
            return;
        }
        SaveAlarms([.. AlarmsBox.Items.Cast<AlarmPart>()]);
        UpdateAlarms();
    }

    private void AddButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.AlarmsPage", "Add button clicked.");
        AlarmsBox.Items.Add(new AlarmPart(this, new Alarm(-1, "", "", true, 0)));
    }
}
