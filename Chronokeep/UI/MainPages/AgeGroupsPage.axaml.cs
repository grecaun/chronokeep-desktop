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
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.MainPages;

public partial class AgeGroupsPage : UserControl, IMainPage
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private readonly Event? theEvent;

    private bool touched;
    private bool fillingDistances;
    private int currentDistanceId = Constants.Timing.COMMON_AGEGROUPS_DISTANCEID;

    public AgeGroupsPage(IMainWindow mWindow, IdbInterface database)
    {
        InitializeComponent();
        this.mWindow = mWindow;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        UpdateView();
    }

    public void UpdateView()
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        if (!theEvent.CommonAgeGroups)
        {
            UpdateDistancesBox();
        }
        UpdateAgeGroupsList();
    }

    private void UpdateDistancesBox()
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        // The distance picked stays picked, and filling the box isn't picking one.
        int picked = currentDistanceId;
        fillingDistances = true;
        DistancesBox.Items.Clear();
        List<Distance> distances = database.GetDistances(theEvent.Identifier);
        distances.Sort();
        // Linked distances use the age groups of the distance they're linked to.
        foreach (Distance d in distances.Where(x => Constants.Timing.DISTANCE_NO_LINKED_ID == x.LinkedDistance))
        {
            DistancesBox.Items.Add(new ComboBoxItem()
            {
                Content = d.Name,
                Tag = d.Identifier.ToString()
            });
        }
        PickDistance(picked);
        currentDistanceId = SelectedDistance() ?? Constants.Timing.COMMON_AGEGROUPS_DISTANCEID;
        DistancesBox.IsVisible = !theEvent.CommonAgeGroups;
    }

    // Shows a distance as picked, or the first one if it's gone, without saving or changing the groups shown.
    private void PickDistance(int distanceId)
    {
        fillingDistances = true;
        DistancesBox.SelectedItem = DistancesBox.Items.Cast<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag! == distanceId.ToString())
            ?? DistancesBox.Items.FirstOrDefault();
        fillingDistances = false;
    }

    /// <summary>The distance picked, or null when there aren't any to pick.</summary>
    private int? SelectedDistance() =>
        DistancesBox.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out int distanceId) ? distanceId : null;

    /// <summary>
    /// Gets which distance's age groups are being changed.
    /// </summary>
    /// <param name="distanceId">The distance's id, or the one for every distance when they share age groups.</param>
    /// <returns>False if each distance has its own age groups and there aren't any distances.</returns>
    private bool TryGetGroupsDistance(out int distanceId)
    {
        distanceId = Constants.Timing.COMMON_AGEGROUPS_DISTANCEID;
        if (theEvent!.CommonAgeGroups) return true;
        if (SelectedDistance() is not int selected) return false;
        distanceId = selected;
        return true;
    }

    private void UpdateAgeGroupsList()
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        AgeGroupsBox.Items.Clear();
        List<AgeGroup> ageGroups = database.GetAgeGroups(theEvent.Identifier);
        ageGroups.RemoveAll(x => Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID == x.DistanceId);
        if (!theEvent.CommonAgeGroups)
        {
            Log.D("Age groups", "Attempting to figure out which distance we're looking for.");
            if (SelectedDistance() is int distanceId)
            {
                Log.D("Age groups", $"Distance found {distanceId}");
                ageGroups.RemoveAll(x => x.DistanceId != distanceId);
            }
            else
            {
                ageGroups.Clear();
            }
        }
        ageGroups.Sort();
        foreach (AgeGroup group in ageGroups)
        {
            AgeGroupsBox.Items.Add(new AgeGroupPart(this, group));
        }
    }

    internal void RemoveAgeGroup(AgeGroupPart group)
    {
        Log.D("UI.MainPages.AgeGroupsPage", "Removing Age Group from view.");
        AgeGroupsBox.Items.Remove(group);
    }

    private void Update_Click(object? sender, RoutedEventArgs? e)
    {
        Log.D("UI.MainPages.AgeGroupsPage", "Update age groups button clicked.");
        UpdateDatabase();
    }

    public void KeyboardCtrlA()
    {
        Add_Click(null, null);
    }

    public void KeyboardCtrlS()
    {
        UpdateDatabase();
    }

    public void KeyboardCtrlZ()
    {
        UpdateAgeGroupsList();
    }

    public void Closing()
    {
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        if (!touched) return;
        // Setup AgeGroup static variables
        Dictionary<(int, int), AgeGroup> ageGroups = [];
        Dictionary<int, AgeGroup> lastAgeGroup = [];
        foreach (AgeGroup g in database.GetAgeGroups(theEvent.Identifier))
        {
            for (int i = g.StartAge; i <= g.EndAge; i++)
            {
                ageGroups[(g.DistanceId, i)] = g;
            }
            if (lastAgeGroup.TryGetValue(g.DistanceId, out AgeGroup? lastAg) &&
                lastAg.StartAge >= g.StartAge) continue;
            lastAg = g;
            lastAgeGroup[g.DistanceId] = lastAg;
        }
        List<Participant> participants = database.GetParticipants(theEvent.Identifier);
        foreach (Participant person in participants)
        {
            int agDivId = theEvent.CommonAgeGroups ? Constants.Timing.COMMON_AGEGROUPS_DISTANCEID : person.EventSpecific.DistanceIdentifier;
            int age = person.GetAge(theEvent.Date);
            if (age < 0)
            {
                person.EventSpecific.AgeGroupId = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
                person.EventSpecific.AgeGroupName = "";
            }
            else if (ageGroups.TryGetValue((agDivId, age), out AgeGroup? group))
            {
                person.EventSpecific.AgeGroupId = group.GroupId;
                person.EventSpecific.AgeGroupName = group.PrettyName();
            }
            else if (AgeGroup.TooOldFor(lastAgeGroup.GetValueOrDefault(agDivId), age) is { } lGroup)
            {
                person.EventSpecific.AgeGroupId = lGroup.GroupId;
                person.EventSpecific.AgeGroupName = lGroup.PrettyName();
            }
            else
            {
                person.EventSpecific.AgeGroupId = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
                person.EventSpecific.AgeGroupName = "";
            }
        }
        database.UpdateParticipants(participants);
        TimingWorker.Recalculate(database, theEvent.Identifier);
        mWindow.NetworkClearResults();
        mWindow.NotifyTimingWorker();
    }

    private void Revert_Click(object? sender, RoutedEventArgs? e)
    {
        UpdateAgeGroupsList();
    }

    /// <summary>Saves the age groups shown.</summary>
    /// <returns>False if they can't be saved. The user is told why, and they stay as they are so they can be fixed.</returns>
    private bool UpdateDatabase()
    {
        // Without a distance there are no groups here to save.
        if (theEvent == null || theEvent.Identifier < 0 || !TryGetGroupsDistance(out _))
        {
            return true;
        }
        List<AgeGroup> ageGroups = [];
        List<AgeGroup> toAdd = [];
        foreach (object? aAge in AgeGroupsBox.Items)
        {
            if (aAge is AgeGroupPart group)
            {
                ageGroups.Add(group.GetAgeGroup());
            }
        }
        if (ageGroups.Any(x => x.EndAge < x.StartAge))
        {
            DialogBox.AsyncShow("An age group can't end before it starts. Unable to save.");
            return false;
        }
        ageGroups.Sort();
        // Only the oldest group is the last one; one that was last before may not be anymore.
        foreach (AgeGroup group in ageGroups)
        {
            group.LastGroup = false;
        }
        bool conflict = false;
        AgeGroup? previous = null;
        foreach (AgeGroup current in ageGroups)
        {
            if (previous != null)
            {
                if (previous.EndAge >= current.StartAge)
                {
                    conflict = true;
                    break;
                }
                if (previous.EndAge != current.StartAge - 1)
                {
                    toAdd.Add(new AgeGroup(current.EventId, current.DistanceId, previous.EndAge + 1, current.StartAge - 1));
                }
            }
            else if (current.StartAge > 1)
            {
                toAdd.Add(new AgeGroup(current.EventId, current.DistanceId, 0, current.StartAge - 1));
            }
            previous = current;
        }
        previous?.LastGroup = true;
        if (conflict)
        {
            DialogBox.AsyncShow("There is a conflict in the age groups. Unable to save.");
            return false;
        }
        ageGroups.AddRange(toAdd);
        int divId = Constants.Timing.COMMON_AGEGROUPS_DISTANCEID;
        if (!theEvent.CommonAgeGroups)
        {
            divId = currentDistanceId;
        }
        // Only rewrite the groups (and recalculate results when leaving) if they actually changed.
        IEnumerable<(int, int)> Ranges(IEnumerable<AgeGroup> groups) => groups.Select(g => (g.StartAge, g.EndAge)).Order();
        List<AgeGroup> savedGroups = database.GetAgeGroups(theEvent.Identifier, divId);
        if (Ranges(savedGroups).SequenceEqual(Ranges(ageGroups)))
        {
            UpdateAgeGroupsList();
            return true;
        }
        database.RemoveAgeGroups(theEvent.Identifier, divId);
        foreach (AgeGroup age in ageGroups)
        {
            age.DistanceId = divId;
            database.AddAgeGroup(age);
        }
        touched = true;
        UpdateAgeGroupsList();
        return true;
    }

    private void Add_Click(object? sender, RoutedEventArgs? e)
    {
        Log.D("UI.MainPages.AgeGroupsPage", "Adding group.");
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        if (!TryGetGroupsDistance(out int divId))
        {
            DialogBox.AsyncShow("Add a distance before adding age groups.");
            return;
        }
        AgeGroupsBox.Items.Add(new AgeGroupPart(this, new AgeGroup(theEvent.Identifier, divId, 0, 0)));
    }

    private void Distances_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (fillingDistances || SelectedDistance() is not int selected) return;
        Log.D("UI.MainPages.AgeGroupsPage", "Distance changed.");
        // Save the distance being left, but not on the first selection when the page loads.
        if (e.RemovedItems.Count > 0
            && database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE
            && !UpdateDatabase())
        {
            PickDistance(currentDistanceId);
            return;
        }
        // Change this after updating the database.
        currentDistanceId = selected;
        UpdateAgeGroupsList();
    }

    private void AddDefault_Click(object? sender, RoutedEventArgs? e)
    {
        Log.D("UI.MainPages.AgeGroupsPage", "Add default age groups button clicked.");
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        if (!TryGetGroupsDistance(out int divId))
        {
            DialogBox.AsyncShow("Add a distance before adding age groups.");
            return;
        }
        database.RemoveAgeGroups(theEvent.Identifier, divId);
        int increment = 5;
        switch (DefaultGroupsBox.SelectedIndex)
        {
            case 2:
                database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, 0, 39));
                database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, 40, 59));
                database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, 60, 99));
                break;
            case 3:
                database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, 0, 19));
                for (int i = 20; i < 80; i += increment)
                {
                    database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, i, i + increment - 1));
                }
                database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, 80, 99));
                break;
            case 0:
                increment = 10;
                goto default;
            default:
                for (int i = 0; i < 100; i += increment)
                {
                    database.AddAgeGroup(new AgeGroup(theEvent.Identifier, divId, i, i + increment - 1));
                }
                break;
        }
        touched = true;
        UpdateAgeGroupsList();
    }
}
