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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Participants;

/// <summary>Switches everyone selected to other distances, by the distance they're in.</summary>
public partial class ChangeMultiParticipantWindow : ChronokeepWindow, IHoldsEdits
{
    private readonly IMainWindow window;
    private readonly IdbInterface database;
    // The entries of the people selected.
    private readonly HashSet<int> selected;
    private readonly Event? theEvent;

    public ChangeMultiParticipantWindow(IMainWindow window, IdbInterface database, List<Participant> toChange)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        this.database = database;
        selected = [.. toChange.Select(x => x.EventSpecific.Identifier)];
        theEvent = database.GetCurrentEvent();
        if (theEvent == null) return;
        List<Distance> distances = database.GetDistances(theEvent.Identifier);
        Dictionary<int, int> counts = toChange.CountBy(x => x.EventSpecific.DistanceIdentifier).ToDictionary();
        foreach (Distance distance in distances.Where(d => counts.ContainsKey(d.Identifier)))
        {
            DistanceRows.Children.Add(new DistanceSwitchPart(distance, counts[distance.Identifier], distances));
        }
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
    }

    private void Change_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Participants.ChangeMultiParticipantWindow", "Change clicked.");
        Dictionary<int, int> switches = DistanceRows.Children.OfType<DistanceSwitchPart>().Where(row => row.From != row.To).ToDictionary(row => row.From, row => row.To);
        List<(Participant Person, int Distance)> changed = [];
        // They could have been changed since the window was opened, such as by a download.
        foreach (Participant person in database.GetParticipants(theEvent!.Identifier).Where(p => selected.Contains(p.EventSpecific.Identifier)))
        {
            if (!switches.TryGetValue(person.EventSpecific.DistanceIdentifier, out int distanceId)) continue;
            Participant next = person.Clone();
            next.EventSpecific.DistanceIdentifier = distanceId;
            // Mark it changed locally, as the participant window does, so an API download won't undo it.
            next.EventSpecific.Version += 1;
            changed.Add((next, distanceId));
        }
        if (changed.Count > 0)
        {
            Save(changed);
        }
        Close();
    }

    private void Save(List<(Participant Person, int Distance)> changed)
    {
        List<(Participant Person, int Distance)> waiting = changed;
        int before;
        // Someone in two distances can't move into the second one until their other entry has left it.
        do
        {
            before = waiting.Count;
            foreach ((Participant person, int distance) in waiting)
            {
                person.EventSpecific.DistanceIdentifier = distance;
            }
            database.UpdateParticipants([.. waiting.Select(x => x.Person)]);
            waiting = waiting.FindAll(x => x.Person.EventSpecific.DistanceIdentifier != x.Distance);
        }
        while (waiting.Count > 0 && waiting.Count < before);
        int kept = waiting.Count(x => !IsSwap(x, waiting));
        if (kept > 0)
        {
            DialogBox.AsyncShow($"{kept} {(kept == 1 ? "person wasn't" : "people weren't")} changed because the distance already has the same person with the same bib.");
        }
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        window.NetworkClearResults();
        window.NotifyTimingWorker();
    }

    /// <summary>
    /// Whether someone only trades distances with their own other entries, which leaves them in the same distances as before.
    /// </summary>
    private static bool IsSwap((Participant Person, int Distance) moving, List<(Participant Person, int Distance)> waiting)
    {
        List<(Participant Person, int Distance)> own = waiting.FindAll(x => x.Person.PersonKey() == moving.Person.PersonKey() && x.Person.Bib == moving.Person.Bib);
        int from = moving.Person.EventSpecific.DistanceIdentifier;
        int next = moving.Distance;
        for (int i = 0; i < own.Count && next != from; i++)
        {
            int index = own.FindIndex(x => x.Person.EventSpecific.DistanceIdentifier == next);
            if (index < 0) break;
            next = own[index].Distance;
        }
        return next == from;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Participants.ChangeMultiParticipantWindow", "Cancel clicked.");
        Close();
    }

    string IHoldsEdits.HowToLetGo => "close the window for changing distances";

    bool IHoldsEdits.Holds(HeldEdit edit, int id) => edit == HeldEdit.Person && selected.Contains(id);

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
