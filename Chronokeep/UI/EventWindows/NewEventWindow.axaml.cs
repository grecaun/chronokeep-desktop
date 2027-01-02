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
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.EventWindows;

public partial class NewEventWindow : ChronokeepWindow
{
    private readonly IdbInterface database;
    private readonly IWindowCallback window;

    private readonly Dictionary<string, Event> eventDict = new(StringComparer.OrdinalIgnoreCase);

    private NewEventWindow(IWindowCallback window, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        this.database = database;
        List<Event> events = database.GetEvents();
        events.Sort();
        List<string> eventNames = [];
        foreach (Event e in events)
        {
            string name = $"{e.YearCode} {e.Name}".Trim();
            // Events with the same name and year can still be on different days.
            if (eventDict.ContainsKey(name))
            {
                name = $"{name} ({e.Date})";
            }
            eventDict[name] = e;
            eventNames.Add(name);
        }
        OldEvent.ItemsSource = eventNames;
        TimeZoneBox.ShowTimeZones(TimeZones.Computer);
        // A new year of a race is usually in the same place.
        OldEvent.TextChanged += (_, _) =>
        {
            if (eventDict.TryGetValue(OldEvent.Text?.Trim() ?? "", out Event? old))
            {
                TimeZoneBox.ShowTimeZones(old.TimeZone);
            }
        };
    }

    public static NewEventWindow NewWindow(IWindowCallback window, IdbInterface database)
    {
        return new NewEventWindow(window, database);
    }

    private void Submit()
    {
        string nameString = NameBox.Text?.Trim() ?? "";
        string yearString = YearCodeBox.Text?.Trim() ?? "";
        // The picked date itself, not its text, which is in the computer's date format.
        long dateVal = (DatePicker.SelectedDate ?? DateTime.Now).Date.Ticks;
        Log.D("NewEventWindow", $"Name given for event: '{nameString}' Date Given: {dateVal} Date Value: {dateVal}");
        if (nameString == "")
        {
            DialogBox.AsyncShow("Please input a value in the name box.");
            return;
        }
        int oldEventId = -1;
        string oldName = OldEvent.Text?.Trim() ?? "";
        if (oldName.Length > 0)
        {
            if (!eventDict.TryGetValue(oldName, out Event? oEvent))
            {
                DialogBox.AsyncShow($"There's no event named {oldName} to copy from. Pick one from the list, or clear the box to start a new event without copying one.");
                return;
            }
            oldEventId = oEvent.Identifier;
        }
        Event newEvent = new(nameString, dateVal, yearString) { TimeZone = TimeZoneBox.PickedTimeZone() };
        int success = database.AddEvent(newEvent);
        if (success < 1)
        {
            DialogBox.AsyncShow("Event already exists.");
            return;
        }
        newEvent.Identifier = database.GetEventId(newEvent);
        // Copy all values from old event.
        if (oldEventId > 0)
        {
            // Copy old event values.
            Event oldEvent = database.GetEvent(oldEventId)!;
            newEvent.CopyFrom(oldEvent);
            newEvent.TimeZone = TimeZoneBox.PickedTimeZone();
            // Update database with current values.
            database.UpdateEvent(newEvent);
            // Get distances from old event
            List<Distance> distances = database.GetDistances(oldEventId);
            List<Distance> newDistances = [];
            // DistanceDict translates a distance name into the old distance identifier.
            Dictionary<string, int> distanceDict = [];
            // DistanceTranslationDict holds a new distance id and translates it from the old distance with the same name.
            Dictionary<int, int> distanceTranslationDict = [];
            foreach (Distance d in distances)
            {
                distanceDict[d.Name] = d.Identifier;
                d.Identifier = Constants.Timing.DISTANCE_DUMMYIDENTIFIER;
                d.EventIdentifier = newEvent.Identifier;
                newDistances.Add(d);
            }
            // Update database with new distances.
            database.AddDistances(newDistances);
            // Retrieve newly added distances.
            newDistances = database.GetDistances(newEvent.Identifier);
            foreach (Distance newD in newDistances)
            {
                // Set up a translation dictionary.
                distanceTranslationDict[distanceDict[newD.Name]] = newD.Identifier;
            }
            // Translate linked distance id's.
            // this is a separate process due to potential issues with ordering
            foreach (Distance newD in newDistances.Where(newD => Constants.Timing.DISTANCE_NO_LINKED_ID != newD.LinkedDistance))
            {
                newD.LinkedDistance = distanceTranslationDict.GetValueOrDefault(newD.LinkedDistance, Constants.Timing.DISTANCE_NO_LINKED_ID);
                database.UpdateDistance(newD);
            }
            // Get locations from old event.
            List<TimingLocation> locations = database.GetTimingLocations(oldEventId);
            List<TimingLocation> newLocations = [];
            // translates a location name into the old distance identifier
            Dictionary<string, int> locationDict = [];
            // translates the old location id to the new location id
            Dictionary<int, int> locationTranslationDict = [];
            foreach (TimingLocation loc in locations)
            {
                loc.EventIdentifier = newEvent.Identifier;
                newLocations.Add(loc);
                locationDict[loc.Name] = loc.Identifier;
            }
            // Update database with new locations
            database.AddTimingLocations(newLocations);
            // retrieve newly added locations
            newLocations = database.GetTimingLocations(newEvent.Identifier);
            foreach (TimingLocation newLoc in newLocations)
            {
                locationTranslationDict[locationDict[newLoc.Name]] = newLoc.Identifier;
            }
            // Get old segments from the database.
            List<Segment> segments = database.GetSegments(oldEventId);
            List<Segment> newSegments = [];
            foreach (Segment s in segments)
            {
                if (!distanceTranslationDict.TryGetValue(s.DistanceId, out int tDistId)) continue;
                s.EventId = newEvent.Identifier;
                s.DistanceId = tDistId;
                if (Constants.Timing.LOCATION_FINISH != s.LocationId && Constants.Timing.LOCATION_START != s.LocationId && locationTranslationDict.TryGetValue(s.LocationId, out int tLocId))
                {
                    s.LocationId = tLocId;
                }
                newSegments.Add(s);
            }
            // Update database with new segments.
            SegmentCopies.Add(database, newSegments);
            // The copy uses the same courses drawn on the map. They still belong to the event they were drawn for.
            foreach (Course course in database.GetCourses(oldEventId))
            {
                if (distanceTranslationDict.TryGetValue(course.DistanceId, out int tDistId))
                {
                    database.ShareCourse(course.Identifier, newEvent.Identifier, tDistId);
                }
            }
            // Get age groups from database.
            List<AgeGroup> ageGroups = database.GetAgeGroups(oldEventId);
            List<AgeGroup> newAgeGroups = [];
            foreach (AgeGroup ag in ageGroups)
            {
                ag.EventId = newEvent.Identifier;
                if (!newEvent.CommonAgeGroups && distanceTranslationDict.TryGetValue(ag.DistanceId, out int tDistId))
                {
                    ag.DistanceId = tDistId;
                }
                newAgeGroups.Add(ag);
            }
            // Update database with new age groups.
            database.AddAgeGroups(newAgeGroups);
        }
        else
        {
            database.AddDistance(new Distance("Default Distance", newEvent.Identifier));
        }
        database.SetCurrentEvent(newEvent.Identifier);
        window.WindowFinalize();
        Close();
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
    }

    private void Keyboard_Up(object? sender, KeyEventArgs e)
    {
        if (EnterReleased(e))
        {
            Submit();
        }
    }

    private void Submit_Click(object? sender, RoutedEventArgs e)
    {
        Submit();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
