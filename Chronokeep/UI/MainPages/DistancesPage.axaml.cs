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
using Avalonia.Interactivity;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Timing.API;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.MainPages;

public partial class DistancesPage : UserControl, IMainPage
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private readonly Event? theEvent;
    private readonly Dictionary<int, Distance> distanceDictionary = [];
    private readonly Dictionary<int, List<Distance>> subDistanceDictionary = [];
    private readonly HashSet<int> distancesChanged = [];
    private List<Distance>? distances;
    private bool updateTimingWorker;
    private int distanceCount = 1;

    public DistancesPage(IMainWindow mWindow, IdbInterface database)
    {
        InitializeComponent();
        this.mWindow = mWindow;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent!.ApiId > 0 && theEvent.ApiEventId.Length > 1)
        {
            ApiPanel.IsVisible = true;
        }
        else
        {
            ApiPanel.IsVisible = false;
        }
        UpdateView();
    }

    public void UpdateView()
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        DistancesBox.Items.Clear();
        distances = database.GetDistances(theEvent.Identifier);
        distanceCount = 1;
        distances.Sort();
        distanceDictionary.Clear();
        subDistanceDictionary.Clear();
        List<Distance> superDivs = [];
        foreach (Distance div in distances)
        {
            // Check if we're a linked distance
            if (div.LinkedDistance > 0)
            {
                if (!subDistanceDictionary.TryGetValue(div.LinkedDistance, out List<Distance>? oSubDistList))
                {
                    oSubDistList = [];
                    subDistanceDictionary[div.LinkedDistance] = oSubDistList;
                }
                oSubDistList.Add(div);
            }
            else
            {
                superDivs.Add(div);
            }
        }
        foreach (Distance div in superDivs)
        {
            distanceDictionary[div.Identifier] = div;
            DistancePart parent = new(this, div, theEvent.FinishMaxOccurrences, distances, distanceDictionary, theEvent, null);
            DistancesBox.Items.Add(parent);
            distanceCount = div.Identifier > distanceCount - 1 ? div.Identifier + 1 : distanceCount;
            // Add linked distances
            if (!subDistanceDictionary.TryGetValue(div.Identifier, out List<Distance>? tSubDistList)) continue;
            foreach (Distance sub in tSubDistList)
            {
                DistancesBox.Items.Add(new DistancePart(this, sub, theEvent.FinishMaxOccurrences, distances, distanceDictionary, theEvent, parent));
                distanceCount = sub.Identifier > distanceCount - 1 ? sub.Identifier + 1 : distanceCount;
            }
        }
        if (theEvent.EventType == Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA && distances.Count > 0)
        {
            Add.IsEnabled = false;
        }
        else
        {
            Add.IsEnabled = true;
        }
        ShowWaveWarning();
        ShowFinishWarning();
    }

    /// <summary>Says which waves have distances that start at different times, with what's typed now.</summary>
    internal void ShowWaveWarning()
    {
        List<int> waves = [.. DistancesBox.Items.OfType<DistancePart>()
            .Where(x => x.WaveShown != null)
            .GroupBy(x => x.WaveShown!.Value)
            .Where(x => x.Select(y => y.StartShown).Distinct().Count() > 1)
            .Select(x => x.Key)
            .Order()];
        WaveWarning.IsVisible = waves.Count > 0;
        WaveWarning.Text = waves.Count == 1
            ? $"The distances in wave {waves[0]} don't all start at the same time. Give them the same start, or different wave numbers."
            : $"The distances in waves {string.Join(", ", waves)} don't all start at the same time. Give each wave one start, or use different wave numbers.";
    }

    /// <summary>Says which distances finish on a crossing past the most the finish allows, with what's picked now.</summary>
    internal void ShowFinishWarning()
    {
        int max = theEvent!.FinishMaxOccurrences;
        List<string> names = [.. DistancesBox.Items.OfType<DistancePart>()
            .Where(x => x.FinishShown > max)
            .Select(x => $"{x.DistanceName.Text} (occurrence {x.FinishShown})")];
        FinishWarning.IsVisible = names.Count > 0;
        FinishWarning.Text = $"Nobody can finish {string.Join(", ", names)}, since the finish's Max Occurrences is {max}. Pick a lower occurrence, or raise Max Occurrences on the Locations page.";
    }

    internal void RemoveDistance(Distance distance)
    {
        Log.D("UI.MainPages.DistancesPage", "Remove distance clicked.");
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        // A distance goes with the distances linked to it. Ask once if any of them has participants.
        List<Distance> toRemove = [.. database.GetDistances(theEvent!.Identifier)
            .Where(d => d.LinkedDistance >= 0 && d.LinkedDistance == distance.Identifier)];
        toRemove.Add(distance);
        if (toRemove.Any(d => database.GetParticipants(theEvent.Identifier, d.Identifier).Count > 0))
        {
            DialogBox.AsyncShow(
                "Distance has participants, continue?",
                "Yes",
                "No",
                () => RemoveDistances(toRemove)
            );
            return;
        }
        RemoveDistances(toRemove);
    }

    private void RemoveDistances(List<Distance> distances)
    {
        foreach (Distance d in distances)
        {
            database.RemoveDistance(d);
        }
        updateTimingWorker = true;
        UpdateView();
    }

    /// <summary>Whether saving a distance changes how its results are worked out.</summary>
    private static bool ResultsChange(Distance saved, Distance changed) =>
        saved.StartOffsetSeconds != changed.StartOffsetSeconds
        || saved.StartOffsetMilliseconds != changed.StartOffsetMilliseconds
        || saved.FinishOccurrence != changed.FinishOccurrence
        || saved.EndSeconds != changed.EndSeconds
        || saved.Type != changed.Type
        || saved.Ranking != changed.Ranking
        || !saved.DistanceValue.Equals(changed.DistanceValue)
        || saved.DistanceUnit != changed.DistanceUnit
        || saved.ScoringType != changed.ScoringType;

    private void UpdateDatabase()
    {
        Dictionary<int, Distance> oldDistances = [];
        foreach (Distance distance in database.GetDistances(theEvent!.Identifier))
        {
            oldDistances[distance.Identifier] = distance;
        }
        List<string> notRenamed = [];
        foreach (DistancePart listDiv in DistancesBox.Items.Cast<DistancePart>())
        {
            listDiv.UpdateDistance();
            int divId = listDiv.GetDistance().Identifier;
            string typedName = listDiv.GetDistance().Name;
            if (oldDistances.TryGetValue(divId, out Distance? oDist) && ResultsChange(oDist, listDiv.GetDistance()))
            {
                distancesChanged.Add(divId);
                updateTimingWorker = true;
            }
            database.UpdateDistance(listDiv.GetDistance());
            // A name another distance already has isn't saved.
            if (typedName != listDiv.GetDistance().Name)
            {
                notRenamed.Add(typedName);
            }
        }
        if (notRenamed.Count > 0)
        {
            DialogBox.AsyncShow($"Another distance is already named {string.Join(", ", notRenamed)}, so those changes weren't saved.");
        }
    }

    public void KeyboardCtrlA()
    {
        Log.D("UI.MainPages.DistancesPage", "Ctrl + A Passed to this page.");
        Add_Click(null, null);
    }

    public void KeyboardCtrlS()
    {
        Log.D("UI.MainPages.DistancesPage", "Ctrl + S Passed to this page.");
        UpdateDatabase();
        UpdateView();
    }

    public void KeyboardCtrlZ()
    {
        UpdateView();
    }

    public void Closing()
    {
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        if (!updateTimingWorker && distancesChanged.Count <= 0) return;
        database.ResetTimingResultsEvent(theEvent!.Identifier);
        mWindow.NotifyTimingWorker();
        mWindow.UpdateRegistrationDistances();
        mWindow.NetworkUpdateResults();
    }

    /// <summary>
    /// Saves what's been typed when auto-save is on, so it isn't lost when the page is reloaded.
    /// </summary>
    public void SaveIfAutoSaving()
    {
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
    }

    public void UpdateDistance(Distance distance)
    {
        int divId = distance.Identifier;
        Distance oldDiv = database.GetDistance(divId)!;
        if (ResultsChange(oldDiv, distance))
        {
            distancesChanged.Add(divId);
        }
        database.UpdateDistance(distance);
        UpdateView();
    }

    public void AddSubDistance(Distance theDistance)
    {
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        database.AddDistance(new Distance($"{theDistance.Name} Linked {distanceCount}", theDistance.EventIdentifier, theDistance.Identifier, Constants.Timing.DISTANCE_TYPE_EARLY, 1, theDistance.Wave, theDistance.StartOffsetSeconds, theDistance.StartOffsetMilliseconds) { ScoringType = theDistance.ScoringType });
        updateTimingWorker = true;
        UpdateView();
    }

    private void Update_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.DistancesPage", "Update clicked.");
        UpdateDatabase();
        UpdateView();
        mWindow.NetworkUpdateResults();
    }

    private void Revert_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.DistancesPage", "Revert clicked.");
        UpdateView();
    }

    private async void DeleteButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.DistancesPage", "Deleting uploaded distances.");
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
            Log.D("UI.MainPages.DistancesPage", "Error deleting uploaded.");
        }
    }

    private async void UploadButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.DistancesPage", "Uploading distances.");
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
            // Save distances displayed
            UpdateDatabase();
            UpdateView();
            // Segments and courses go up with them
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
            Log.D("UI.MainPages.DistancesPage", "Error uploading distances.");
        }
    }

    private void Add_Click(object? sender, RoutedEventArgs? e)
    {
        Log.D("UI.MainPages.DistancesPage", "Add distance clicked.");
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
        database.AddDistance(new Distance($"New Distance {distanceCount}", theEvent!.Identifier) { ScoringType = theEvent.ScoringType(null) });
        updateTimingWorker = true;
        UpdateView();
    }
}
