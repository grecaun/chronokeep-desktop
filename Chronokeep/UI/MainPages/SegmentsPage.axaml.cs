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

using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Maps;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using Chronokeep.UI.Courses;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Chronokeep.UI.MainPages;

public partial class SegmentsPage : UserControl, IMainPage, IHoldsEdits
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private readonly Event? theEvent;
    private readonly List<TimingLocation>? locations;
    private readonly List<Distance> distances = [];

    private bool updateTimingWorker;
    // The person was shown what's wrong with the segments and chose to leave anyway.
    private bool askedToLeave;

    private readonly Dictionary<int, List<Segment>> allSegments = [];
    // Saved segments that copies on the page take the place of. They're removed when the copies are saved.
    private readonly List<Segment> replacedSegments = [];
    // The saved segments before any were removed, or null if the course maps have been changed to match since.
    private List<Segment>? beforeRemoving;
    // Courses copied from another distance, by the distance they're for. They're saved with the segments.
    private readonly Dictionary<int, Course> copiedCourses = [];
    // Loops that aren't saved yet get an identifier below this, so the points in them can say which loop they're in.
    private const int NEW_LOOP_IDENTIFIER = -1000;
    private int nextLoopIdentifier = NEW_LOOP_IDENTIFIER;
    // What each loop starts at: the segment or loop before it at its reader, or null for the start.
    private readonly Dictionary<Segment, Segment?> loopStarts = new(ReferenceEqualityComparer.Instance);
    // How many times each reader can be crossed.
    private readonly Dictionary<int, int> maxOccurrences = [];
    // The rows shown: each distance, its column names and its segments.
    private readonly ObservableCollection<UserControl> rows = [];
    private bool updateWaiting;
    private bool sortWaiting;
    private bool pointerDown;

    public SegmentsPage(IMainWindow mWindow, IdbInterface database)
    {
        InitializeComponent();
        this.mWindow = mWindow;
        this.database = database;
        // Rows don't move while the mouse is down, or what's being clicked would move out from under it.
        AddHandler(PointerPressedEvent, (_, _) => pointerDown = true, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, (_, _) => PointerUp(), RoutingStrategies.Tunnel, true);
        SegmentsBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) SegmentChanged();
        };
        theEvent = database.GetCurrentEvent();
        if (theEvent != null)
        {
            locations = database.GetTimingLocations(theEvent.Identifier);
            foreach (TimingLocation loc in locations)
            {
                maxOccurrences[loc.Identifier] = loc.MaxOccurrences;
            }
            maxOccurrences[Constants.Timing.LOCATION_FINISH] = theEvent.FinishMaxOccurrences;
            maxOccurrences[Constants.Timing.LOCATION_START] = theEvent.StartMaxOccurrences;
            if (theEvent.CommonStartFinish)
            {
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Start/Finish", theEvent.FinishMaxOccurrences - 1, theEvent.FinishIgnoreWithin));
            }
            else
            {
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences - 1, theEvent.FinishIgnoreWithin));
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", theEvent.StartMaxOccurrences - 1, theEvent.FinishIgnoreWithin));
            }
            distances = database.GetDistances(theEvent.Identifier);
            distances.Sort((x1, x2) => string.Compare(x1.Name, x2.Name, StringComparison.Ordinal));
            distances.RemoveAll(x => x.LinkedDistance != Constants.Timing.DISTANCE_NO_LINKED_ID);
            if (theEvent.ApiId > 0 && theEvent.ApiEventId.Length > 1)
            {
                ApiPanel.IsVisible = true;
            }
            else
            {
                ApiPanel.IsVisible = false;
            }
        }
        UpdateSegments();
        UpdateView();
    }

    public void UpdateView()
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        rows.Clear();
        foreach (DistanceSegmentHolderPart newHolder in distances.Select(d => new DistanceSegmentHolderPart(theEvent, this, d, distances, allSegments[d.Identifier], locations!)))
        {
            rows.Add(newHolder);
            foreach (UserControl row in newHolder.SegmentItems)
            {
                rows.Add(row);
            }
        }
        SegmentsBox.ItemsSource = rows;
        UpdateLoopNotes();
    }

    /// <summary>Something's being typed into a segment, so what's said about the loops could be different.</summary>
    internal void SegmentTyped()
    {
        if (updateWaiting) return;
        updateWaiting = true;
        Dispatcher.UIThread.Post(() =>
        {
            updateWaiting = false;
            UpdateLoopNotes();
            if (sortWaiting && !pointerDown) SortRows();
        }, DispatcherPriority.Background);
    }

    /// <summary>A change to a segment is finished, so it could belong somewhere else in the list.</summary>
    internal void SegmentChanged()
    {
        sortWaiting = true;
        SegmentTyped();
    }

    private void PointerUp()
    {
        pointerDown = false;
        if (sortWaiting) SegmentTyped();
    }

    // Puts the rows in order. The row being used isn't taken out of the list, the others move around it, so it keeps the
    // cursor.
    private void SortRows()
    {
        sortWaiting = false;
        ShownSegments(typing: true);
        Dictionary<Segment, UserControl> rowOf = new(ReferenceEqualityComparer.Instance);
        foreach (UserControl row in rows)
        {
            if (SegmentOf(row) is { } segment) rowOf[segment] = row;
        }
        List<UserControl> wanted = [];
        List<Segment> course = [];
        foreach (UserControl row in rows)
        {
            if (SegmentOf(row) is { } segment)
            {
                course.Add(segment);
                continue;
            }
            AddCourse();
            wanted.Add(row);
        }
        AddCourse();
        if (wanted.SequenceEqual(rows)) return;
        UserControl? inUse = rows.FirstOrDefault(x => x.IsKeyboardFocusWithin);
        IInputElement? focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        (int Start, int End)? selection = focused is TextBox box ? (box.SelectionStart, box.SelectionEnd) : null;
        int stays = inUse == null ? wanted.Count : wanted.IndexOf(inUse);
        for (int i = 0; i < stays; i++)
        {
            if (!ReferenceEquals(rows[i], wanted[i])) rows.Move(rows.IndexOf(wanted[i]), i);
        }
        for (int i = wanted.Count - 1; i > stays; i--)
        {
            if (!ReferenceEquals(rows[i], wanted[i])) rows.Move(rows.IndexOf(wanted[i]), i);
        }
        if (inUse == null) return;
        UpdateLayout();
        SegmentsBox.ScrollIntoView(inUse);
        UpdateLayout();
        // The list drops rows that are scrolled out of view, so a row that moves a long way has to be given the cursor back.
        if (focused is { IsFocused: false })
        {
            focused.Focus();
            if (focused is TextBox text && selection is { } range)
            {
                text.SelectionStart = range.Start;
                text.SelectionEnd = range.End;
            }
        }
        return;

        void AddCourse()
        {
            wanted.AddRange(DistanceSegmentHolderPart.InOrder(course).Select(x => rowOf[x]));
            course.Clear();
        }
    }

    private static Segment? SegmentOf(UserControl row) => row switch
    {
        SegmentPart part => part.MySegment,
        LoopSegmentPart loop => loop.MySegment,
        _ => null,
    };

    /// <summary>
    /// Shows where each loop starts, and the note on each loop that starts at the start line.
    /// </summary>
    internal void UpdateLoopNotes()
    {
        if (theEvent == null || !SegmentsBox.Items.OfType<LoopSegmentPart>().Any())
        {
            return;
        }
        List<Segment> shown = ShownSegments(typing: true);
        foreach (LoopSegmentPart part in SegmentsBox.Items.OfType<LoopSegmentPart>())
        {
            Segment loop = part.MySegment;
            part.ShowStart(loopStarts.GetValueOrDefault(loop));
            Distance? d = distances.Find(x => x.Identifier == loop.DistanceId);
            CourseLayout layout = new(shown.Where(x => x.DistanceId == loop.DistanceId),
                theEvent.ScoringType(d, id => distances.Find(x => x.Identifier == id)),
                d?.FinishOccurrence ?? 1,
                startReader: CourseLayout.StartReader(theEvent, d));
            Segment? leaving = layout.StartsAtStartLine(loop.Identifier)
                ? shown.Find(x => x.ParentId == loop.Identifier && x.LocationId == loop.LocationId && x.Occurrence == 1)
                : null;
            part.ShowStartNote(leaving?.Name);
        }
    }

    // Moves the loops to where they start, going by the rest of the segments.
    private void PlaceLoops(List<Segment> shown)
    {
        loopStarts.Clear();
        foreach (IGrouping<int, Segment> course in shown.GroupBy(x => x.DistanceId).Where(g => g.Any(x => x.IsLoop)))
        {
            Distance? d = distances.Find(x => x.Identifier == course.Key);
            foreach ((Segment loop, Segment? at) in CourseLayout.PlaceLoops([.. course], theEvent!.ScoringType(d, id => distances.Find(x => x.Identifier == id)),
                         d?.FinishOccurrence ?? 1, maxOccurrences, CourseLayout.StartReader(theEvent, d)))
            {
                loopStarts[loop] = at;
            }
        }
    }

    private void UpdateSegments()
    {
        allSegments.Clear();
        replacedSegments.Clear();
        copiedCourses.Clear();
        List<Segment> segments = database.GetSegments(theEvent!.Identifier);
        foreach (Distance d in distances)
        {
            allSegments[d.Identifier] = [];
        }
        foreach (Segment seg in segments)
        {
            if (!allSegments.TryGetValue(seg.DistanceId, out List<Segment>? segList))
            {
                segList = [];
                allSegments[seg.DistanceId] = segList;
            }
            segList.Add(seg);
        }
    }

    internal void RemoveSegment(Segment mySegment)
    {
        Log.D("UI.MainPages.SegmentsPage", "Removing segment.");
        // Keep what's been typed, the rows are made again.
        ShownSegments();
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        List<Segment> segments = allSegments[mySegment.DistanceId];
        // A loop's points go with it.
        List<Segment> removed = [mySegment, .. mySegment.IsLoop ? segments.Where(x => x.ParentId == mySegment.Identifier) : []];
        foreach (Segment seg in removed)
        {
            // Segments at the same place are equal, so this goes by which one it is.
            segments.RemoveAll(x => ReferenceEquals(x, seg) || (seg.Identifier > 0 && x.Identifier == seg.Identifier));
            if (seg.Identifier > 0)
            {
                beforeRemoving ??= SavedSegments();
                database.RemoveSegment(seg);
                updateTimingWorker = true;
            }
        }
        UpdateView();
    }

    /// <summary>Removes all of a distance's segments and loops.</summary>
    internal void ClearSegments(int distanceId)
    {
        Log.D("UI.MainPages.SegmentsPage", "Clearing a distance's segments.");
        // Keep what's been typed for the other distances, the rows are made again.
        ShownSegments();
        List<Segment> saved = [.. allSegments[distanceId].Where(x => x.Identifier > 0), .. replacedSegments.Where(x => x.DistanceId == distanceId)];
        replacedSegments.RemoveAll(x => x.DistanceId == distanceId);
        copiedCourses.Remove(distanceId);
        allSegments[distanceId].Clear();
        if (saved.Count > 0)
        {
            beforeRemoving ??= SavedSegments();
            database.RemoveSegments(saved);
            updateTimingWorker = true;
        }
        UpdateView();
    }

    /// <summary>The segments shown on the page, loops included, with what's been typed into them and the loops where they start.</summary>
    /// <param name="typing">Something could be half typed, so nothing's said about values that aren't right yet.</param>
    internal List<Segment> ShownSegments(bool typing = false)
    {
        List<Segment> shown = [];
        foreach (object? item in SegmentsBox.Items)
        {
            switch (item)
            {
                case SegmentPart part:
                    part.UpdateSegment(typing);
                    shown.Add(part.MySegment);
                    break;
                case LoopSegmentPart loop:
                    loop.UpdateSegment();
                    shown.Add(loop.MySegment);
                    break;
            }
        }
        PlaceLoops(shown);
        return shown;
    }

    // Copies, since saving changes the ones in memory.
    private List<Segment> SavedSegments() => [.. database.GetSegments(theEvent!.Identifier).Select(x => x.Clone())];

    /// <summary>
    /// Saves new segments and segments whose values differ from the database. Only an actual change
    /// marks results for recalculation, so leaving the page without edits doesn't clear results.
    /// </summary>
    private void UpdateDatabase()
    {
        List<Segment> before = beforeRemoving ?? SavedSegments();
        beforeRemoving = null;
        // The copies can be at the same places as the segments they replace, so those go first.
        if (replacedSegments.Count > 0)
        {
            database.RemoveSegments([.. replacedSegments]);
            replacedSegments.Clear();
            updateTimingWorker = true;
        }
        SaveCopiedCourses();
        Dictionary<int, Segment> saved = database.GetSegments(theEvent!.Identifier).ToDictionary(s => s.Identifier);
        List<Segment> shown = ShownSegments();
        // New loops are saved first, so the points in them can be given the loop's identifier.
        Dictionary<int, int> newLoops = [];
        foreach (Segment loop in shown.Where(x => x is { IsLoop: true, Identifier: < 1 }))
        {
            int temporary = loop.Identifier;
            loop.Identifier = database.AddSegment(loop);
            newLoops[temporary] = loop.Identifier;
            updateTimingWorker = true;
        }
        foreach (Segment sub in shown.Where(x => newLoops.ContainsKey(x.ParentId)))
        {
            sub.ParentId = newLoops[sub.ParentId];
        }
        List<Segment> upSegments = [];
        List<Segment> newSegments = [];
        foreach (Segment thisSegment in shown.Where(x => !newLoops.ContainsValue(x.Identifier) || !x.IsLoop))
        {
            if (thisSegment.Identifier < 1)
            {
                newSegments.Add(thisSegment);
            }
            else if (!saved.TryGetValue(thisSegment.Identifier, out Segment? old) || !SameValues(old, thisSegment))
            {
                upSegments.Add(thisSegment);
            }
        }
        newSegments.RemoveAll(x => x.Occurrence < 0);
        // Ones that move go first, since a new one can be where another was.
        if (upSegments.Count > 0)
        {
            List<(int, int)> typed = [.. upSegments.Select(x => (x.LocationId, x.Occurrence))];
            database.UpdateSegments(InSaveOrder(upSegments, saved));
            updateTimingWorker = true;
            // A location and occurrence another segment of the distance already has isn't saved.
            List<string> notMoved = [];
            for (int i = 0; i < upSegments.Count; i++)
            {
                if (typed[i] != (upSegments[i].LocationId, upSegments[i].Occurrence))
                {
                    notMoved.Add(upSegments[i].Name);
                }
            }
            if (notMoved.Count > 0)
            {
                DialogBox.AsyncShow($"Another segment is already at that location and occurrence, so these weren't changed: {string.Join(", ", notMoved)}.");
            }
        }
        List<string> notAdded = [];
        if (newSegments.Count > 0)
        {
            database.AddSegments(newSegments);
            updateTimingWorker = true;
            // One that's where another segment is isn't saved, and is given the other one's identifier. It's still new, so
            // it can be saved once it's somewhere else.
            HashSet<int> used = [.. saved.Keys];
            foreach (Segment thisSegment in newSegments.Where(x => !used.Add(x.Identifier)))
            {
                thisSegment.Identifier = -1;
                // Ones that haven't been filled in yet all start out in the same place.
                if (!string.IsNullOrWhiteSpace(thisSegment.Name))
                {
                    notAdded.Add(thisSegment.Name);
                }
            }
        }
        if (notAdded.Count > 0)
        {
            DialogBox.AsyncShow($"Another segment is already at that location and occurrence, so these weren't saved: {string.Join(", ", notAdded)}.");
        }
        UpdateCourseMaps(before);
    }

    /// <summary>
    /// Changes the course maps to match the saved segments. It asks first when another event uses the same one.
    /// </summary>
    /// <param name="before">The event's segments before they were saved. Maps of distances whose segments are still the same are left alone.</param>
    private void UpdateCourseMaps(List<Segment> before)
    {
        List<Course> changed = [];
        List<string> problems = [];
        List<string> names = [];
        HashSet<int> others = [];
        List<Segment> segments = database.GetSegments(theEvent!.Identifier);
        List<TimingLocation> places = database.GetTimingLocations(theEvent.Identifier);
        foreach (Course course in database.GetCourses(theEvent.Identifier))
        {
            List<Segment> old = before.FindAll(x => x.DistanceId == course.DistanceId);
            List<Segment> now = segments.FindAll(x => x.DistanceId == course.DistanceId);
            bool same = old.Count == now.Count && now.TrueForAll(x => old.Exists(y => x.Identifier == y.Identifier && SameValues(x, y)));
            if (same || database.GetDistance(course.DistanceId) is not Distance distance)
            {
                continue;
            }
            CourseSegments.Result fitted = CourseSegments.Fit(theEvent, distance, segments, places, course.Gpx);
            problems.AddRange(fitted.Problems.Select(x => $"{distance.Name}: {x}"));
            if (fitted.Gpx == course.Gpx)
            {
                continue;
            }
            Course next = new(theEvent.Identifier, distance.Identifier, fitted.Gpx);
            List<int> sharing = [.. database.GetCourseEvents(course.Identifier).Where(x => x != theEvent.Identifier)];
            if (0 == sharing.Count)
            {
                database.SaveCourse(next);
                mWindow.NetworkUpdateResults();
                continue;
            }
            changed.Add(next);
            names.Add(distance.Name);
            others.UnionWith(sharing);
        }
        if (0 < problems.Count)
        {
            DialogBox.AsyncShow($"These course maps couldn't be changed to match their segments. Open Course Map to fix them.\n\n{string.Join("\n", problems)}");
        }
        if (0 < changed.Count)
        {
            string events = string.Join(", ", others.Select(database.GetEvent).Select(x => $"{x?.YearCode} {x?.Name}".Trim()));
            DialogBox.AskNext($"The course {(1 == changed.Count ? "map" : "maps")} for {string.Join(", ", names)} can be changed to match the segments you saved, but {events} "
                + $"{(1 == others.Count ? "uses" : "use")} the same {(1 == changed.Count ? "one" : "ones")}. Do you want to change {(1 == changed.Count ? "it" : "them")}?",
                "Change Map", "Keep Map", () =>
                {
                    changed.ForEach(database.SaveCourse);
                    mWindow.NetworkUpdateResults();
                });
        }
    }

    private void SaveCopiedCourses()
    {
        if (copiedCourses.Count < 1) return;
        foreach (Course course in copiedCourses.Values)
        {
            CourseCopy.Replace(database, course);
        }
        copiedCourses.Clear();
        mWindow.NetworkUpdateResults();
    }

    // Puts segments that moved in an order where each one's new place is free by the time it's saved.
    private static List<Segment> InSaveOrder(List<Segment> moved, Dictionary<int, Segment> saved)
    {
        // Loops can share a place.
        static (int, int, int, int, int) Place(Segment x) => (x.DistanceId, x.LocationId, x.Occurrence, x.ParentId, x.IsLoop ? x.Identifier : 0);
        List<Segment> output = [];
        foreach ((Segment segment, bool aside) in SaveOrder.Find(moved, x => Place(saved.GetValueOrDefault(x.Identifier, x)), Place))
        {
            Segment next = segment;
            if (aside)
            {
                next = segment.Clone();
                // Nothing else has an occurrence below 0. They're all saved together, so it's never left there.
                next.Occurrence = -1 - segment.Identifier;
            }
            output.Add(next);
        }
        return output;
    }

    private static bool SameValues(Segment one, Segment two) =>
        one.Name == two.Name
        && one.LocationId == two.LocationId
        && one.Occurrence == two.Occurrence
        && one.CumulativeDistance.Equals(two.CumulativeDistance)
        && one.SegmentDistance.Equals(two.SegmentDistance)
        && one.DistanceUnit == two.DistanceUnit
        && one.DistanceId == two.DistanceId
        && one.Gps == two.Gps
        && one.MapLink == two.MapLink
        && one.Type == two.Type
        && one.ParentId == two.ParentId
        && one.LoopCount == two.LoopCount;

    /// <summary>
    /// Checks how the segments on the page lay out each distance's course: errors are things that can't be scored, like a
    /// segment on one of a loop's crossings, and warnings are things that might not be what was meant.
    /// </summary>
    internal (List<string> Errors, List<string> Warnings) CourseProblems()
    {
        List<string> errors = [];
        List<string> warnings = [];
        if (theEvent == null)
        {
            return (errors, warnings);
        }
        List<Segment> shown = ShownSegments();
        string LocationName(int id) => locations?.FirstOrDefault(loc => loc.Identifier == id)?.Name ?? "an unknown location";
        foreach (Distance d in distances)
        {
            List<Segment> course = [.. shown.Where(x => x.DistanceId == d.Identifier)];
            if (course.Count == 0) continue;
            int scoringType = theEvent.ScoringType(d, id => distances.Find(x => x.Identifier == id));
            CourseLayout layout = new(course, scoringType, d.FinishOccurrence, maxOccurrences, LocationName, CourseLayout.StartReader(theEvent, d));
            errors.AddRange(layout.Errors.Select(x => $"{d.Name}: {x}"));
            warnings.AddRange(layout.Warnings.Select(x => $"{d.Name}: {x}"));
            // In a time based race the distance is how long a lap is, so the loop that's a lap has to be as long.
            double official = d.DistanceValue * Constants.Distances.Meters(d.DistanceUnit);
            if (Constants.Timing.EVENT_TYPE_TIME == scoringType && CourseFit.Lap(course) is Segment lap
                && 0 < lap.SegmentDistance && 0 < official && !CourseFit.SameLap(lap.SegmentDistance * lap.UnitMeters, official))
            {
                warnings.Add($"{d.Name}: {lap.Name} is {lap.SegmentDistance:0.##} {Constants.Distances.Abbreviation(lap.DistanceUnit)} long, but the distance is set to "
                    + $"{d.DistanceValue:0.##} {Constants.Distances.Abbreviation(d.DistanceUnit)}. They should match, since the distance is how long a lap is.");
            }
        }
        return ([.. errors.Distinct()], [.. warnings.Distinct()]);
    }

    string IHoldsEdits.HowToLetGo => "leave the Segments page";

    // Leaving saves every segment as it's shown here.
    bool IHoldsEdits.Holds(HeldEdit edit, int id) => edit == HeldEdit.Segments;

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS()
    {
        UpdateDatabase();
        UpdateView();
    }

    public void KeyboardCtrlZ()
    {
        UpdateSegments();
        UpdateView();
    }

    /// <summary>
    /// Leaving the page saves the segments, so if anything's wrong with them they're shown first, with the choice to stay
    /// and fix them or to leave anyway.
    /// </summary>
    public bool ReadyToLeave(Action leave)
    {
        if (askedToLeave || theEvent == null || database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value != Constants.Settings.SETTING_TRUE)
        {
            return true;
        }
        (List<string> errors, List<string> warnings) = CourseProblems();
        string warning = MixedUnitsWarning();
        if (warning.Length > 0)
        {
            warnings.Insert(0, warning);
        }
        if (errors.Count == 0 && warnings.Count == 0)
        {
            return true;
        }
        List<string> notes = [];
        if (errors.Count > 0)
        {
            notes.Add("These segments can't be scored until they're fixed:\n\n" + string.Join("\n", errors));
        }
        notes.AddRange(warnings);
        DialogBox.AsyncShow($"{string.Join("\n\n", notes)}\n\nLeaving saves the segments as they are.", "Leave Anyway", "Stay Here", () =>
        {
            askedToLeave = true;
            leave();
        });
        return false;
    }

    public void Closing()
    {
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            // Leaving the page saves without asking, so the warnings and errors come after, unless they were shown before leaving.
            string warning = askedToLeave ? "" : MixedUnitsWarning();
            (List<string> errors, List<string> warnings) = askedToLeave ? (new List<string>(), new List<string>()) : CourseProblems();
            UpdateDatabase();
            if (errors.Count > 0)
            {
                DialogBox.AsyncShow("These segments were saved, but they can't be scored until they're fixed:\n\n" + string.Join("\n", errors));
            }
            List<string> notes = [.. warnings];
            if (warning.Length > 0)
            {
                notes.Insert(0, warning);
            }
            if (notes.Count > 0)
            {
                DialogBox.AsyncShow(string.Join("\n\n", notes));
            }
            bool occurrenceError = false;
            foreach (object? seg in SegmentsBox.Items)
            {
                if (seg is not SegmentPart part) continue;
                Segment thisSegment = part.MySegment;
                // A point in a loop counts its crossings from the start of the loop.
                if (!thisSegment.IsSubSegment && thisSegment.LocationId == Constants.Timing.LOCATION_FINISH && thisSegment.Occurrence >= theEvent!.FinishMaxOccurrences)
                {
                    occurrenceError = true;
                }
                Log.D("UI.MainPages.SegmentsPage", $"Distance ID {part.MySegment.DistanceId} Segment Name {part.MySegment.Name} segment ID {part.MySegment.Identifier}");
            }
            if (occurrenceError)
            {
                DialogBox.AsyncShow($"Your finish line has one or more segments beyond the maximum number it supports ({theEvent!.FinishMaxOccurrences - 1}).  These will not be added. Update locations and max occurrences to fix this.");
            }
        }
        // Removing a segment is saved right away, even when leaving the page doesn't save anything else.
        if (beforeRemoving != null)
        {
            UpdateCourseMaps(beforeRemoving);
            beforeRemoving = null;
        }
        if (!updateTimingWorker) return;
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        mWindow.NetworkClearResults();
        mWindow.NotifyTimingWorker();
    }

    public void AddSegment(int distanceId)
    {
        Log.D("UI.MainPages.SegmentsPage", "Adding segment.");
        ShownSegments();
        Segment newSeg = new(theEvent!.Identifier, distanceId, Constants.Timing.LOCATION_FINISH, 0, 0.0, 0.0, Constants.Distances.MILES, "", "", "");
        allSegments[distanceId].Add(newSeg);
        UpdateView();
    }

    /// <summary>Adds a loop: a part of the course run more than once. It's run once until it's told otherwise.</summary>
    public void AddLoop(int distanceId)
    {
        Log.D("UI.MainPages.SegmentsPage", "Adding loop.");
        // Keep what's been typed, the rows are made again.
        ShownSegments();
        // It goes after the loops there already are.
        double after = allSegments[distanceId].Where(x => x.IsLoop).Select(x => x.CumulativeDistance).DefaultIfEmpty(0).Max();
        allSegments[distanceId].Add(new Segment(theEvent!.Identifier, distanceId, Constants.Timing.LOCATION_FINISH, 1, 0.0, after, Constants.Distances.MILES, "Loop", "", "")
        {
            Identifier = nextLoopIdentifier--,
            Type = Constants.Timing.SEGMENT_TYPE_LOOP,
            LoopCount = 1,
        });
        UpdateView();
    }

    /// <summary>Adds a point inside a loop, the first crossing of the loop's reader until it's told otherwise.</summary>
    public void AddSubSegment(Segment loop)
    {
        Log.D("UI.MainPages.SegmentsPage", "Adding a point in a loop.");
        ShownSegments();
        allSegments[loop.DistanceId].Add(new Segment(theEvent!.Identifier, loop.DistanceId, loop.LocationId, 1, 0.0, 0.0, loop.DistanceUnit, "", "", "")
        {
            ParentId = loop.Identifier,
        });
        UpdateView();
    }

    /// <summary>Opens the map a distance's course is drawn on. What's been typed on the page is left as it is.</summary>
    internal void OpenCourse(Distance distance)
    {
        List<Segment> segments = DistanceSegmentHolderPart.InOrder(ShownSegments(typing: true).Where(x => x.DistanceId == distance.Identifier));
        mWindow.AddWindow(CourseWindow.Open(this, database, distance, segments, SaveMapDistances, new Dictionary<Segment, Segment?>(loopStarts, ReferenceEqualityComparer.Instance),
            new NewSegments(theEvent!, distance, theEvent!.ScoringType(distance, id => distances.Find(x => x.Identifier == id)), locations!, maxOccurrences, AddMapSegments),
            () => updateTimingWorker = true, () => CourseSaved(distance.Identifier), copiedCourses.GetValueOrDefault(distance.Identifier)));
    }

    private void CourseSaved(int distanceId)
    {
        // What was saved on the map replaces a copy that was waiting.
        copiedCourses.Remove(distanceId);
        mWindow.NetworkUpdateResults();
    }

    /// <summary>
    /// Adds and saves segments made on the course map. Anything else that's been typed is still waiting to be saved.
    /// </summary>
    private void AddMapSegments(List<Segment> added)
    {
        Log.D("UI.MainPages.SegmentsPage", "Adding segments from the course map.");
        ShownSegments(typing: true);
        HashSet<int> used = [.. database.GetSegments(theEvent!.Identifier).Select(x => x.Identifier)];
        // Points in a loop that isn't saved yet are saved with it.
        List<Segment> ready = added.FindAll(x => !x.IsSubSegment || used.Contains(x.ParentId));
        if (0 < ready.Count)
        {
            database.AddSegments(ready);
            updateTimingWorker = true;
            // One where another is saved now is given that one's identifier. It's saved with the page, once that one's moved.
            foreach (Segment segment in ready.Where(x => !used.Add(x.Identifier)))
            {
                segment.Identifier = -1;
            }
        }
        foreach (Segment segment in added)
        {
            allSegments[segment.DistanceId].Add(segment);
        }
        UpdateView();
    }

    /// <summary>
    /// Saves the distances worked out on the course map. Only the distances are saved, so anything else that's been typed
    /// is still waiting to be saved.
    /// </summary>
    internal void SaveMapDistances(Dictionary<Segment, double> changed)
    {
        Log.D("UI.MainPages.SegmentsPage", "Saving segment distances from the course map.");
        Dictionary<int, Segment> saved = database.GetSegments(theEvent!.Identifier).ToDictionary(x => x.Identifier);
        ShownSegments(typing: true);
        List<Segment> updated = [];
        foreach ((Segment segment, double value) in changed)
        {
            SetDistance(segment, value);
            // New segments are saved with the rest of the page.
            if (saved.TryGetValue(segment.Identifier, out Segment? old))
            {
                SetDistance(old, value);
                old.DistanceUnit = segment.DistanceUnit;
                updated.Add(old);
            }
        }
        if (0 < updated.Count)
        {
            // Loops start where the segments before them are, which could have moved.
            HashSet<int> changedDistances = [.. updated.Select(x => x.DistanceId)];
            List<Segment> loops = [.. saved.Values.Where(x => x.IsLoop && changedDistances.Contains(x.DistanceId))];
            PlaceLoops([.. saved.Values.Where(x => changedDistances.Contains(x.DistanceId))]);
            updated.AddRange(loops.Where(x => !updated.Exists(y => y.Identifier == x.Identifier)));
            database.UpdateSegments(updated);
            updateTimingWorker = true;
        }
        UpdateView();
    }

    // Changes how far a segment is, or how long a loop is.
    private static void SetDistance(Segment segment, double value)
    {
        if (segment.IsLoop)
        {
            segment.SegmentDistance = value;
        }
        else
        {
            segment.CumulativeDistance = value;
        }
    }

    /// <summary>
    /// Copies another distance's segments, loops and course. It asks before replacing a course the distance already has.
    /// </summary>
    public void CopyFromDistance(int intoDistance, int fromDistance)
    {
        Course? from = CourseOf(fromDistance);
        if (from == null)
        {
            CopySegments(intoDistance, fromDistance);
            return;
        }
        Distance into = distances.Find(x => x.Identifier == intoDistance)!;
        if (CourseOf(intoDistance) == null)
        {
            CopyAll();
            return;
        }
        string fromName = distances.Find(x => x.Identifier == fromDistance)!.Name;
        DialogBox.AsyncShow($"{into.Name} already has a course map. Do you want to replace it with a copy of the one for {fromName}? The segments are copied either way.",
            "Replace It", "Keep It", CopyAll, () => CopySegments(intoDistance, fromDistance));
        return;

        void CopyAll()
        {
            CopySegments(intoDistance, fromDistance);
            copiedCourses[intoDistance] = CourseCopy.Make(from, into);
        }
    }

    // The course a distance has, or the copy that's waiting to be saved.
    private Course? CourseOf(int distanceId) =>
        copiedCourses.GetValueOrDefault(distanceId) ?? database.GetCourses(theEvent!.Identifier).Find(x => x.DistanceId == distanceId);

    private void CopySegments(int intoDistance, int fromDistance)
    {
        Log.D("UI.MainPages.SegmentsPage", "Copying segments.");
        // Keep what's been typed, the rows are made again.
        ShownSegments();
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        // They're still saved until the copies are, so leaving or resetting keeps them.
        replacedSegments.AddRange(allSegments[intoDistance].Where(x => x.Identifier > 0));
        allSegments[intoDistance].Clear();
        // Copied loops are new, so their points are pointed at the copies.
        Dictionary<int, int> loopCopies = [];
        foreach (Segment loop in allSegments[fromDistance].Where(x => x.IsLoop))
        {
            loopCopies[loop.Identifier] = nextLoopIdentifier--;
        }
        foreach (Segment newSeg in allSegments[fromDistance].Select(seg => new Segment(seg)
                 {
                     DistanceId = intoDistance,
                     Identifier = seg.IsLoop ? loopCopies[seg.Identifier] : -1,
                     ParentId = loopCopies.GetValueOrDefault(seg.ParentId, seg.ParentId),
                 }))
        {
            allSegments[intoDistance].Add(newSeg);
        }
        UpdateView();
    }

    private async void UploadButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.SegmentsPage", "Uploading segments.");
            if (UploadButton.Content!.ToString() != "Upload") return;
            UploadButton.IsEnabled = false;
            UploadButton.Content = "Working...";
            if (theEvent!.ApiId < 0 || theEvent.ApiEventId.Length < 1)
            {
                UploadButton.Content = "Error";
                return;
            }
            ApiObject api = database.GetApi(theEvent.ApiId)!;
            string[] eventIds = theEvent.ApiEventId.Split(',');
            if (eventIds.Length != 2)
            {
                UploadButton.Content = "Error";
                return;
            }
            // Save segments displayed. Ones that couldn't be saved stay on the page.
            UpdateDatabase();
            UpdateView();
            // Distances and courses go up with them
            try
            {
                if (!await CourseUpload.Send(api, eventIds, database, theEvent))
                {
                    DialogBox.AsyncShow("This results API doesn't take courses yet. The distances and segments were uploaded without them.");
                }
            }
            catch (ApiException ex)
            {
                DialogBox.AsyncShow(ex.Message);
            }
            UploadButton.IsEnabled = true;
            UploadButton.Content = "Upload";
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.SegmentsPage", "Error uploading segments.");
            UploadButton.IsEnabled = true;
            UploadButton.Content = "Upload";
            DialogBox.AsyncShow("Unable to upload the segments.");
        }
    }

    private async void DeleteButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.SegmentsPage", "Deleting uploaded segments.");
            if (DeleteButton.Content!.ToString() != "Delete Uploaded") return;
            DeleteButton.IsEnabled = false;
            DeleteButton.Content = "Working...";
            if (theEvent!.ApiId < 0 || theEvent.ApiEventId.Length < 1)
            {
                DeleteButton.Content = "Error";
                return;
            }
            ApiObject api = database.GetApi(theEvent.ApiId)!;
            string[] eventIds = theEvent.ApiEventId.Split(',');
            if (eventIds.Length != 2)
            {
                DeleteButton.Content = "Error";
                return;
            }
            // Delete old information from the API
            try
            {
                await CourseUpload.Delete(api, eventIds);
            }
            catch (ApiException ex)
            {
                DialogBox.AsyncShow(ex.Message);
            }
            DeleteButton.IsEnabled = true;
            DeleteButton.Content = "Delete Uploaded";
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.SegmentsPage", "Error deleting segments");
            DeleteButton.IsEnabled = true;
            DeleteButton.Content = "Delete Uploaded";
            DialogBox.AsyncShow("Unable to delete the uploaded segments.");
        }
    }

    /// <summary>
    /// Describes the segments on the page whose unit isn't the one the rest of their distance uses, or "" when every
    /// distance's segments are in one unit. One in the wrong unit is put out of order, which can make scoring skip a lap.
    /// </summary>
    internal string MixedUnitsWarning()
    {
        List<Segment> shown = ShownSegments();
        Dictionary<int, int> distanceUnits = distances.ToDictionary(d => d.Identifier, d => d.DistanceUnit);
        Dictionary<int, List<Segment>> mismatched = SegmentUnits.Mismatched(shown, distanceUnits);
        if (mismatched.Count == 0)
        {
            return "";
        }
        List<string> lines = [];
        foreach ((int distanceId, List<Segment> odd) in mismatched)
        {
            string distance = distances.FirstOrDefault(d => d.Identifier == distanceId)?.Name ?? "All distances";
            int unit = SegmentUnits.MostUsed(shown.Where(x => x.DistanceId == distanceId).Select(x => x.DistanceUnit), distanceUnits.GetValueOrDefault(distanceId));
            lines.Add($"{distance}: {string.Join(", ", odd.Select(x => $"{x.Name} ({Constants.Distances.DistanceString(x.DistanceUnit)})"))} - the others are in {Constants.Distances.DistanceString(unit)}");
        }
        return "These segments aren't in the same unit as the rest of their distance, which puts them out of order and can make scoring skip a lap:\n\n"
            + string.Join("\n", lines);
    }

    private void Update_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        (List<string> errors, List<string> warnings) = CourseProblems();
        if (errors.Count > 0)
        {
            DialogBox.AsyncShow("These segments can't be saved:\n\n" + string.Join("\n", errors));
            return;
        }
        string warning = MixedUnitsWarning();
        if (warning.Length > 0)
        {
            warnings.Insert(0, warning);
        }
        if (warnings.Count > 0)
        {
            DialogBox.AsyncShow($"{string.Join("\n\n", warnings)}\n\nSave anyway?", "Save", "Cancel", SaveSegments);
            return;
        }
        SaveSegments();
    }

    private void SaveSegments()
    {
        UpdateDatabase();
        UpdateSegments();
        foreach (object? seg in SegmentsBox.Items)
        {
            if (seg is not SegmentPart segment || segment.MySegment.IsSubSegment) continue;
            Segment thisSegment = segment.MySegment;
            switch (thisSegment.LocationId)
            {
                case Constants.Timing.LOCATION_FINISH when thisSegment.Occurrence >= theEvent!.FinishMaxOccurrences:
                    DialogBox.AsyncShow($"Your finish line has one or more segments beyond the maximum number it supports ({theEvent.FinishMaxOccurrences - 1}).  This could cause errors.");
                    break;
                case Constants.Timing.LOCATION_START when thisSegment.Occurrence >= theEvent!.StartMaxOccurrences:
                    DialogBox.AsyncShow($"Your start line has one or more segments beyond the maximum number it supports ({theEvent.StartMaxOccurrences - 1}).  This could cause errors.");
                    break;
            }
            Log.D("UI.MainPages.SegmentsPage", $"Distance ID {segment.MySegment.DistanceId} Segment Name {segment.MySegment.Name} segment ID {segment.MySegment.Identifier}");
        }
        UpdateView();
    }

    private void Reset_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        UpdateSegments();
        UpdateView();
    }
}
