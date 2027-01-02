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

public partial class LocationsPage : UserControl, IMainPage, IHoldsEdits
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private readonly Event? theEvent;
    private int locationCount = 1;
    private bool updateTimingWorker;
    // A new name was saved, and the web pages haven't been told.
    private bool renamedSinceUpdate;

    public LocationsPage(IMainWindow mWindow, IdbInterface database)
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
        LocationsBox.Items.Clear();
        LocationsBox.Items.Add(new LocationPart(this, new TimingLocation(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", theEvent.StartMaxOccurrences, theEvent.StartWindow), theEvent));
        LocationsBox.Items.Add(new LocationPart(this, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin), theEvent));
        List<TimingLocation> locations = database.GetTimingLocations(theEvent.Identifier);
        locationCount = 1;
        locations.Sort();
        foreach (TimingLocation loc in locations)
        {
            LocationsBox.Items.Add(new LocationPart(this, loc, theEvent));
            locationCount = loc.Identifier > locationCount - 1 ? loc.Identifier + 1 : locationCount;
        }
    }

    internal void RemoveLocation(TimingLocation location)
    {
        Log.D("UI.MainPages.LocationsPage", "Removing a location.");
        string problem = LocationUse.Problem(location, mWindow.GetConnectedSystems(), database);
        if (problem.Length > 0)
        {
            DialogBox.AsyncShow(problem);
            return;
        }
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        if (location.Identifier is Constants.Timing.LOCATION_FINISH or Constants.Timing.LOCATION_START)
        {
            Log.E("UI.MainPages.LocationsPage", "Somehow they told us to delete the start/finish location.");
        }
        else
        {
            database.RemoveTimingLocation(location);
        }
        updateTimingWorker = true;
        UpdateView();
    }

    private void UpdateDatabase()
    {
        List<string> notRenamed = [];
        HashSet<int> renamed = [];
        List<(TimingLocation Location, string OldName, bool TimingChanged)> toSave = [];
        foreach (LocationPart? locItem in LocationsBox.Items.Cast<LocationPart?>())
        {
            // Each row reports what the user changed, so an unchanged page never recalculates or clears results.
            string oldName = locItem!.MyLocation.Name;
            (bool changed, bool timingChanged) = locItem.UpdateLocation(out string problem);
            if (problem.Length > 0)
            {
                DialogBox.AsyncShow(problem);
            }
            switch (locItem.MyLocation.Identifier)
            {
                case Constants.Timing.LOCATION_FINISH when !timingChanged:
                    continue;
                case Constants.Timing.LOCATION_FINISH:
                    theEvent!.FinishMaxOccurrences = locItem.MyLocation.MaxOccurrences;
                    theEvent.FinishIgnoreWithin = locItem.MyLocation.IgnoreWithin;
                    database.SetFinishOptions(theEvent);
                    break;
                case Constants.Timing.LOCATION_START when !timingChanged:
                    continue;
                case Constants.Timing.LOCATION_START:
                    theEvent!.StartWindow = locItem.MyLocation.IgnoreWithin;
                    theEvent.StartMaxOccurrences = locItem.MyLocation.MaxOccurrences;
                    database.SetStartOptions(theEvent);
                    break;
                default:
                    if (changed)
                    {
                        toSave.Add((locItem.MyLocation, oldName, timingChanged));
                    }
                    continue;
            }

            updateTimingWorker = true;
        }
        foreach (((TimingLocation location, string oldName, bool timingChanged), bool aside) in SaveOrder.Find(toSave, x => x.OldName, x => x.Location.Name))
        {
            if (aside)
            {
                // Two locations are trading names, so one gets a name nothing else has until the other's is saved.
                TimingLocation waiting = location.Clone();
                waiting.Name = $"{oldName} {Guid.NewGuid()}";
                database.UpdateTimingLocation(waiting);
                continue;
            }
            string typedName = location.Name;
            database.UpdateTimingLocation(location);
            // A name another location already has isn't saved.
            if (typedName != location.Name)
            {
                notRenamed.Add(typedName);
                continue;
            }
            if (oldName != location.Name)
            {
                renamed.Add(location.Identifier);
            }
            // A rename is saved, but only occurrence or ignore changes need results recalculated.
            if (timingChanged)
            {
                updateTimingWorker = true;
            }
        }
        if (renamed.Count > 0)
        {
            Rescore.LocationsRenamed(theEvent!, database, renamed);
            renamedSinceUpdate = true;
        }
        if (notRenamed.Count > 0)
        {
            DialogBox.AsyncShow($"Another location is already named {string.Join(", ", notRenamed)}, so those changes weren't saved.");
        }
    }

    string IHoldsEdits.HowToLetGo => "leave the Locations page";

    // Leaving saves every location as it's shown here, with the start window.
    bool IHoldsEdits.Holds(HeldEdit edit, int id) => edit is HeldEdit.Locations or HeldEdit.StartWindow;

    public void KeyboardCtrlA()
    {
        Add_Click(null, null);
    }

    public void KeyboardCtrlS()
    {
        UpdateDatabase();
        UpdateView();
        ShowRenamed();
    }

    public void KeyboardCtrlZ()
    {
        UpdateView();
    }

    public void Closing()
    {
        Log.D("UI.MainPages.LocationsPage", "Location page closing.");
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        if (!updateTimingWorker)
        {
            ShowRenamed();
            return;
        }
        Log.D("UI.MainPages.LocationsPage", "Resetting results.");
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        mWindow.NetworkClearResults();
        mWindow.NotifyTimingWorker();
    }

    // Shows new names on the web pages.
    private void ShowRenamed()
    {
        if (!renamedSinceUpdate) return;
        renamedSinceUpdate = false;
        mWindow.NetworkUpdateResults();
    }

    private void Add_Click(object? sender, RoutedEventArgs? e)
    {
        Log.D("UI.MainPages.LocationsPage", "Add Location clicked.");
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        database.AddTimingLocation(new TimingLocation(theEvent!.Identifier, $"Location {locationCount}"));
        updateTimingWorker = true;
        UpdateView();
    }

    private void Update_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.LocationsPage", "Update all clicked.");
        UpdateDatabase();
        UpdateView();
        ShowRenamed();
    }

    private void ResetBtn_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.LocationsPage", "Reset clicked.");
        UpdateView();
    }
}
