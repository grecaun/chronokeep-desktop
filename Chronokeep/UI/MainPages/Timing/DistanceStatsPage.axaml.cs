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
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Chronokeep.UI.MainPages.Timing;

public partial class DistanceStatsPage : UserControl, ISubPage
{
    private readonly IdbInterface database;
    private readonly IMainWindow window;
    private readonly TimingPage parent;
    private readonly Event? theEvent;
    private readonly int distanceId;
    private readonly bool condensed;

    private readonly ObservableCollection<StatsParticipant> activeParticipants = [];
    private readonly ObservableCollection<Participant> dnsParticipants = [];
    private readonly ObservableCollection<Participant> unknownParticipants = [];
    private readonly ObservableCollection<Participant> dnfParticipants = [];
    private readonly ObservableCollection<Participant> finishedParticipants = [];

    public DistanceStatsPage(TimingPage parent, IMainWindow window, IdbInterface database, int distanceId, string distanceName, bool condensed = false)
    {
        InitializeComponent();
        ActiveListView.Attach<StatsParticipant>(new ListColumns(database, Constants.Settings.STATS_ACTIVE_COLUMNS,
        [
            new ListColumn<StatsParticipant>("Bib", "Bib", "Bib", 60, p => p.Bib),
            new ListColumn<StatsParticipant>("First", "First", "First Name", 100, p => p.FirstName),
            new ListColumn<StatsParticipant>("Last", "Last", "Last Name", 120, p => p.LastName),
            new ListColumn<StatsParticipant>("Age", "Age", "Age", 40, p => p.CurrentAge),
            new ListColumn<StatsParticipant>("Gender", "Gender", "Gender", 60, p => p.Gender),
            new ListColumn<StatsParticipant>("Phone", "Phone", "Phone", 140, p => p.Phone),
            new ListColumn<StatsParticipant>("Mobile", "Mobile", "Mobile", 140, p => p.Mobile),
            new ListColumn<StatsParticipant>("Where", "Where", "Last Seen Where", 100, p => p.LastSeen),
            new ListColumn<StatsParticipant>("When", "When", "Last Seen When", 150, p => p.LastSeenTime),
        ]));
        // The other lists show the same things, so they share their columns: resizing one resizes them all.
        ListColumns people = new(database, Constants.Settings.STATS_PEOPLE_COLUMNS,
        [
            new ListColumn<Participant>("Bib", "Bib", "Bib", 60, p => p.Bib),
            new ListColumn<Participant>("First", "First", "First Name", 100, p => p.FirstName),
            new ListColumn<Participant>("Last", "Last", "Last Name", 120, p => p.LastName),
            new ListColumn<Participant>("Age", "Age", "Age", 40, p => p.CurrentAge),
            new ListColumn<Participant>("Gender", "Gender", "Gender", 60, p => p.Gender),
            new ListColumn<Participant>("Phone", "Phone", "Phone", 140, p => p.Phone),
            new ListColumn<Participant>("Mobile", "Mobile", "Mobile", 140, p => p.Mobile),
        ]);
        DnsListView.Attach<Participant>(people);
        UnknownListView.Attach<Participant>(people);
        DnfListView.Attach<Participant>(people);
        FinishedListView.Attach<Participant>(people);
        this.parent = parent;
        this.window = window;
        this.database = database;
        this.distanceId = distanceId;
        this.condensed = condensed;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null || theEvent.Identifier < 0)
        {
            Log.E("UI.Timing.DivisionStatsPage", "Something went wrong and no proper event was returned.");
            return;
        }
        Participant.SetCurrentEventDate(theEvent.Date);
        ActiveListView.ItemsSource = activeParticipants;
        DnsListView.ItemsSource = dnsParticipants;
        UnknownListView.ItemsSource = unknownParticipants;
        DnfListView.ItemsSource = dnfParticipants;
        FinishedListView.ItemsSource = finishedParticipants;
        this.DistanceName.Text = distanceName;
        parent.SetReaders([], false);
        UpdateView();
    }

    public void CancelableUpdateView(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        UpdateView();
    }

    public void Search(CancellationToken token) { }

    public void Closing() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    /// <summary>The person a row in one of the lists is for.</summary>
    private static Participant? PersonOf(object? row) => row is StatsParticipant stats ? stats.GetParticipant() : row as Participant;

    public void UpdateView()
    {
        // The page updates as reads come in, so whoever is selected stays selected.
        ColumnList[] lists = [ActiveListView, DnsListView, UnknownListView, DnfListView, FinishedListView];
        int?[] selected = [.. lists.Select(x => PersonOf(x.SelectedItem)?.EventSpecific.Identifier)];
        activeParticipants.Clear();
        dnsParticipants.Clear();
        unknownParticipants.Clear();
        dnfParticipants.Clear();
        finishedParticipants.Clear();
        Dictionary<int, List<Participant>> partDict = database.GetDistanceParticipantsStatus(theEvent!.Identifier, distanceId);
        if (condensed)
        {
            foreach (Distance d in database.GetDistances(theEvent.Identifier))
            {
                if (d.LinkedDistance == Constants.Timing.DISTANCE_DUMMYIDENTIFIER ||
                    d.LinkedDistance != distanceId) continue;
                Dictionary<int, List<Participant>> partDictLinked = database.GetDistanceParticipantsStatus(theEvent.Identifier, d.Identifier);
                foreach (int status in partDictLinked.Keys)
                {
                    if (!partDict.TryGetValue(status, out List<Participant>? pList))
                    {
                        pList = [];
                    }
                    pList.AddRange(partDictLinked[status]);
                    pList.Sort(Participant.CompareByName);
                    partDict[status] = pList;
                }
            }
        }
        // Bib dictionary to add LastSeen string to active participants for display.
        Dictionary<string, TimeResult> lastSeenDictionary = [];
        foreach (TimeResult timeResult in database.GetLastSeenResults(theEvent.Identifier).Where(timeResult => timeResult.Bib != Constants.Timing.CHIPREAD_DUMMYBIB && timeResult.Bib.Length > 0))
        {
            lastSeenDictionary[timeResult.Bib] = timeResult;
        }
        if (partDict.TryGetValue(Constants.Timing.EVENTSPECIFIC_STARTED, out List<Participant>? oActiveList)) // ACTIVE
        {
            ActivePanel.IsVisible = true;
            foreach (Participant p in InCourseOrder(oActiveList))
            {
                bool lastSeenExists = lastSeenDictionary.TryGetValue(p.Bib, out TimeResult? oLastSeenRes);
                string lastSeen = lastSeenExists ? oLastSeenRes!.SegmentName : "";
                string lastSeenTime = lastSeenExists ? oLastSeenRes!.SysTime : "";
                activeParticipants.Add(new StatsParticipant(p, lastSeen, lastSeenTime));
            }
        }
        else
        {
            ActivePanel.IsVisible = false;
        }
        if (partDict.TryGetValue(Constants.Timing.EVENTSPECIFIC_DNS, out List<Participant>? oDnsList)) // DNS
        {
            DnsPanel.IsVisible = true;
            foreach (Participant p in oDnsList)
            {
                dnsParticipants.Add(p);
            }
        }
        else
        {
            DnsPanel.IsVisible = false;
        }
        if (partDict.TryGetValue(Constants.Timing.EVENTSPECIFIC_UNKNOWN, out List<Participant>? oUnknownList)) // UNKNOWN
        {
            UnknownPanel.IsVisible = true;
            foreach (Participant p in oUnknownList)
            {
                unknownParticipants.Add(p);
            }
        }
        else
        {
            UnknownPanel.IsVisible = false;
        }
        if (partDict.TryGetValue(Constants.Timing.EVENTSPECIFIC_DNF, out List<Participant>? oDnfList)) // DNF
        {
            DnfPanel.IsVisible = true;
            foreach (Participant p in oDnfList)
            {
                dnfParticipants.Add(p);
            }
        }
        else
        {
            DnfPanel.IsVisible = false;
        }
        if (partDict.TryGetValue(Constants.Timing.EVENTSPECIFIC_FINISHED, out List<Participant>? oFinishedList)) // FINISHED
        {
            FinishedPanel.IsVisible = true;
            foreach (Participant p in oFinishedList)
            {
                finishedParticipants.Add(p);
            }
        }
        else
        {
            FinishedPanel.IsVisible = false;
        }
        for (int i = 0; i < lists.Length; i++)
        {
            if (selected[i] is not int id) continue;
            lists[i].SelectedItem = lists[i].ItemsSource!.Cast<object>().FirstOrDefault(x => PersonOf(x)?.EventSpecific.Identifier == id);
        }
    }

    /// <summary>
    /// Puts people in the order they're expected to come in, from the farthest place each one was read. People who haven't been
    /// read are last, by name.
    /// </summary>
    private IEnumerable<Participant> InCourseOrder(List<Participant> people)
    {
        Dictionary<string, TimeResult> farthest = [];
        foreach (TimeResult result in database.GetTimingResults(theEvent!.Identifier))
        {
            if (!farthest.TryGetValue(result.Bib, out TimeResult? found) || TimeResult.CompareByWhereOnCourse(result, found) < 0)
            {
                farthest[result.Bib] = result;
            }
        }
        List<Participant> seen = [.. people.Where(p => p.Bib.Length > 0 && farthest.ContainsKey(p.Bib))];
        return seen.OrderBy(p => farthest[p.Bib], Comparer<TimeResult>.Create(TimeResult.CompareByWhereOnCourse)).Concat(people.Except(seen));
    }

    private void ListView_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        Log.D("UI.Timing.DistanceStatsPage", "Mouse double clicked in a listview.");
        if (sender is not ColumnList listView) return;
        if (listView.SelectedItem == null) return;
        ModifyParticipantWindow modifyParticipant = new(window, database, PersonOf(listView.SelectedItem)!);
        modifyParticipant.ShowDialog((Window)window);
    }

    private void DoneButton_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Timing.DistanceStatsPage", "Done button clicked.");
        parent.LoadMainDisplay();
    }
}
