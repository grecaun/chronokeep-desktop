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
using Avalonia.Interactivity;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.UI.MainPages.Timing;

public partial class TimingResultsPage : UserControl, ISubPage
{
    private readonly TimingPage parent;
    private readonly IdbInterface database;
    private readonly Event? theEvent;
    private readonly IMainWindow mWindow;

    private int resultCount;
    private int lastUpdate;
    private int shownUpdate;
    // What was selected the last time the list had anything in it. It's empty for a moment while results are worked out again.
    private HashSet<(int, int, int, int, string)> selected = [];

    public TimingResultsPage(TimingPage parent, IdbInterface database, IMainWindow mWindow)
    {
        InitializeComponent();
        this.parent = parent;
        this.database = database;
        this.mWindow = mWindow;
        theEvent = database.GetCurrentEvent();
        new ListColumns(database, Constants.Settings.RESULTS_COLUMNS, Columns(theEvent!)).Attach<TimeResult>(UpdateListView, HeaderPanel, ShowRemoved);
        UpdateView();
    }

    private static List<ListColumn> Columns(Event theEvent)
    {
        string chipTime = theEvent switch
        {
            { EventType: Constants.Timing.EVENT_TYPE_TIME or Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA } => "Lap Time",
            { IsMixed: true } => "Chip / Lap Time",
            _ => "Chip Time",
        };
        // Places are left out when the event doesn't show them.
        bool places = theEvent.DisplayPlacements;
        return
        [
            new ListColumn<TimeResult>("Location", "Loc", "Location", 90, r => r.LocationName),
            new ListColumn<TimeResult>("Occurrence", "Occ", "Occurrence", 32, r => r.Occurrence.ToString()),
            new ListColumn<TimeResult>("SystemTime", "System Time", "System Time", 140, r => r.SysTime),
            new ListColumn<TimeResult>("Time", "Time", "Time", 90, r => r.Time),
            new ListColumn<TimeResult>("ChipTime", chipTime, chipTime, 90, r => r.ChipLapTime),
            new ListColumn<TimeResult>("Bib", "Bib", "Bib", 50, r => r.Bib),
            new ListColumn<TimeResult>("Name", "Name", "Name", 130, r => r.ParticipantName),
            new ListColumn<TimeResult>("Place", "Pl", "Place", 40, r => r.PlaceStr) { Available = places },
            new ListColumn<TimeResult>("Gender", "G", "Gender", 25, r => r.PrettyGender),
            new ListColumn<TimeResult>("GenderPlace", "GP", "Gender Place", 40, r => r.GenderPlaceStr) { Available = places },
            new ListColumn<TimeResult>("AgeGroup", "Age Grp", "Age Group", 60, r => r.AgeGroupName),
            new ListColumn<TimeResult>("AgeGroupPlace", "AP", "Age Group Place", 40, r => r.AgePlaceStr) { Available = places },
            new ListColumn<TimeResult>("Division", "Division", "Division", 80, r => r.Division, hidden: true),
            new ListColumn<TimeResult>("DivisionPlace", "DP", "Division Place", 40, r => r.DivisionPlaceStr, hidden: true) { Available = places },
            new ListColumn<TimeResult>("Distance", "Distance", "Distance", 110, r => r.DistanceName),
            new ListColumn<TimeResult>("Type", "T", "Type", 20, r => r.PrettyType),
            new ListColumn<TimeResult>("Segment", "Segment", "Segment", 120, r => r.SegmentName),
            new ListColumn<TimeResult>("DistanceCompleted", "Completed", "Distance Completed", 100, r => r.DistanceCompleted),
        ];
    }

    private static void ShowRemoved(ColumnRow<TimeResult> row, TimeResult result)
    {
        row.Classes.Set("removed", result.Removed);
        ToolTip.SetTip(row, result.RemovedTip);
    }

    public void Closing() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    /// <summary>The latest result of everyone in a time based distance. Results aren't kept in the order they happened.</summary>
    private static HashSet<TimeResult> LastResults(IEnumerable<TimeResult> results)
    {
        Dictionary<(int, string), TimeResult> output = [];
        foreach (TimeResult result in results.Where(result => Constants.Timing.EVENT_TYPE_TIME == result.ScoringType))
        {
            // Bibs and chips nobody has all share the same person, so they're told apart by their own id.
            (int, string) who = (result.EventSpecificId, TimeResult.IsKnown(result) ? "" : result.UnknownId);
            if (!output.TryGetValue(who, out TimeResult? last)
                || (result.SystemTime, result.Occurrence).CompareTo((last.SystemTime, last.Occurrence)) > 0)
            {
                output[who] = result;
            }
        }
        return new(output.Values, ReferenceEqualityComparer.Instance);
    }

    private void Customize(
        SortType sortType,
        PeopleType peopleType,
        List<TimeResult> newResults,
        string search,
        string location)
    {
        switch (peopleType)
        {
            case PeopleType.DEFAULT:
                newResults.RemoveAll(TimeResult.StartTimes);
                break;
            case PeopleType.KNOWN:
                newResults.RemoveAll(TimeResult.IsNotKnown);
                break;
            case PeopleType.UNKNOWN:
                newResults.RemoveAll(TimeResult.IsKnown);
                break;
            case PeopleType.UNKNOWN_FINISHES when theEvent!.Scores(Constants.Timing.EVENT_TYPE_TIME):
                {
                    Log.D("UI.Timing.TimingResultsPage", "Time based event.");
                    // Bibs and chips nobody has only show their last lap too.
                    newResults.RemoveAll(TimeResult.IsNotFinishOrKnown);
                    HashSet<TimeResult> last = LastResults(newResults);
                    newResults.RemoveAll(x => Constants.Timing.EVENT_TYPE_TIME == x.ScoringType && !last.Contains(x));
                    break;
                }
            case PeopleType.UNKNOWN_FINISHES:
                newResults.RemoveAll(TimeResult.IsNotFinishOrKnown);
                break;
            case PeopleType.UNKNOWN_STARTS:
                newResults.RemoveAll(TimeResult.IsNotStartOrKnown);
                break;
            case PeopleType.FINISHES when theEvent!.Scores(Constants.Timing.EVENT_TYPE_TIME):
                {
                    Log.D("UI.Timing.TimingResultsPage", "Time based event.");
                    // People in time based distances only show their last lap.
                    newResults.RemoveAll(TimeResult.IsNotFinish);
                    HashSet<TimeResult> last = LastResults(newResults.Where(TimeResult.IsKnown));
                    newResults.RemoveAll(x => Constants.Timing.EVENT_TYPE_TIME == x.ScoringType && !last.Contains(x));
                    break;
                }
            case PeopleType.FINISHES:
                newResults.RemoveAll(TimeResult.IsNotFinish);
                break;
            case PeopleType.STARTS:
                newResults.RemoveAll(TimeResult.IsNotStart);
                break;
            case PeopleType.ALL:
            default:
                break;
        }
        newResults.RemoveAll(result => result.IsNotMatch(search));
        Log.D("UI.Timing.TimingResultsPage", $"Removing all location based items. {location}");
        if (location.Length > 0 && !location.Equals("All Locations", StringComparison.OrdinalIgnoreCase))
        {
            newResults.RemoveAll(read => !read.LocationName.Equals(location, StringComparison.OrdinalIgnoreCase));
        }
        switch (sortType)
        {
            case SortType.BIB:
                newResults.Sort(TimeResult.CompareByBib);
                break;
            case SortType.GUNTIME:
                newResults.Sort(TimeResult.CompareByGunTime);
                break;
            case SortType.DISTANCE:
                newResults.Sort(TimeResult.CompareByDistance);
                break;
            case SortType.AGEGROUP:
                newResults.Sort(TimeResult.CompareByAgeGroup);
                break;
            case SortType.GENDER:
                newResults.Sort(TimeResult.CompareByGender);
                break;
            case SortType.PLACE:
                // Every loop of a backyard ultra is listed, and only someone's last one has a place.
                bool onePerPerson = PeopleType.FINISHES == peopleType && Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA != theEvent!.EventType;
                newResults.Sort(onePerPerson ? TimeResult.CompareFinishesByPlace : TimeResult.CompareByDistancePlace);
                break;
            case SortType.SYSTIME:
            default:
                newResults.Sort(TimeResult.CompareBySystemTime);
                break;
        }
    }

    public async void UpdateView()
    {
        try
        {
            int update = ++lastUpdate;
            bool hadResults = resultCount > 0;
            List<TimeResult> newResults = [];
            SortType sortType = parent.GetSortType();
            PeopleType peopleType = parent.GetPeopleType();
            string search = parent.GetSearchValue();
            string location = parent.GetLocation();
            await Task.Run(() =>
            {
                newResults = database.GetTimingResults(theEvent!.Identifier);
                // Nothing comes back when the database is busy, so check again before clearing the list.
                if (newResults.Count < 1 && hadResults)
                {
                    newResults = database.GetTimingResults(theEvent.Identifier);
                }
            });
            await Task.Run(() =>
            {
                Customize(sortType, peopleType, newResults, search, location);
            });
            // A later update can finish first, and what it shows is newer.
            if (update < shownUpdate) return;
            shownUpdate = update;
            int oldCount = resultCount;
            resultCount = newResults.Count;
            // Replaced all at once, so the list is only laid out once.
            ShowResults(newResults);
            // With nothing selected it follows the newest results.
            if (newResults.Count > 0 && newResults.Count > oldCount && selected.Count < 1)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    UpdateListView.ScrollIntoView(newResults.Count - 1);
                });
            }
        }
        catch (Exception)
        {
            Log.D("UI.Timing.TimingResultsPage", "Error updating view.");
        }
    }

    /// <summary>Replaces what's in the list, keeping what's selected.</summary>
    private void ShowResults(List<TimeResult> results)
    {
        if (UpdateListView.ItemCount > 0)
        {
            selected = [.. Selected().Select(Key)];
        }
        UpdateListView.ItemsSource = results;
        if (selected.Count < 1) return;
        UpdateListView.Selection.BeginBatchUpdate();
        for (int i = 0; i < results.Count; i++)
        {
            if (selected.Contains(Key(results[i])))
            {
                UpdateListView.Selection.Select(i);
            }
        }
        UpdateListView.Selection.EndBatchUpdate();
    }

    // What makes it the same result after everything is worked out again.
    private static (int, int, int, int, string) Key(TimeResult r) => (r.EventSpecificId, r.LocationId, r.SegmentId, r.Occurrence, r.UnknownId);

    private List<TimeResult> Selected() => [.. UpdateListView.SelectedItems?.OfType<TimeResult>() ?? []];

    public void CancelableUpdateView(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        UpdateView();
    }

    public void Search(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        UpdateView();
    }

    private void UpdateListView_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (UpdateListView.SelectedItem == null) return;
        EditPerson((TimeResult)UpdateListView.SelectedItem);
    }

    /// <summary>One result for each person or bib selected. Bibs nobody has are left out when there's someone to edit.</summary>
    private List<TimeResult> SelectedPeople()
    {
        List<TimeResult> output = [.. Selected().DistinctBy(r => (r.EventSpecificId, r.UnknownId))];
        return output.Exists(TimeResult.IsKnown) ? [.. output.Where(TimeResult.IsKnown).DistinctBy(r => r.EventSpecificId)] : output;
    }

    private void ContextMenu_Opening(object? sender, CancelEventArgs e)
    {
        List<TimeResult> people = SelectedPeople();
        e.Cancel = people.Count < 1;
        // Nobody has these bibs, so there's nobody to change. Just one opens the window to add them.
        EditItem.IsEnabled = 1 == people.Count || people.Exists(TimeResult.IsKnown);
    }

    private void Edit_Click(object? sender, RoutedEventArgs e)
    {
        List<TimeResult> people = SelectedPeople();
        if (people.Count < 1) return;
        if (1 == people.Count)
        {
            EditPerson(people[0]);
            return;
        }
        HashSet<int> ids = [.. people.Select(r => r.EventSpecificId)];
        List<Participant> toChange = database.GetParticipants(theEvent!.Identifier).FindAll(p => ids.Contains(p.EventSpecific.Identifier));
        ChangeMultiParticipantWindow window = new(mWindow, database, toChange);
        window.Closed += (_, _) => StopSelecting();
        mWindow.AddWindow(window);
        window.ShowDialog((Window)mWindow);
    }

    // The list follows the newest results again.
    private void StopSelecting()
    {
        selected = [];
        UpdateListView.SelectedItems?.Clear();
    }

    private void EditPerson(TimeResult result)
    {
        ModifyParticipantWindow modifyParticipant = new(parent, database, result.EventSpecificId, result.Bib);
        modifyParticipant.Closed += (_, _) => StopSelecting();
        // Owned by the Timing page's window so it closes with Chronokeep instead of keeping it running.
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            modifyParticipant.Show(owner);
        }
        else
        {
            modifyParticipant.Show();
        }
    }
}
