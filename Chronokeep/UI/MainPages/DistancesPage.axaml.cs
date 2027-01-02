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
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.UI.MainPages;

public partial class DistancesPage : UserControl, IMainPage, IHoldsEdits
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private readonly Event? theEvent;
    private readonly Dictionary<int, Distance> distanceDictionary = [];
    private readonly Dictionary<int, List<Distance>> subDistanceDictionary = [];
    private readonly HashSet<int> distancesChanged = [];
    private List<Distance>? distances;
    private bool updateTimingWorker;
    // A new name was saved, and the web pages haven't been told.
    private bool renamedSinceUpdate;
    private int distanceCount = 1;
    // The person was told what renaming affects and chose to go ahead.
    private bool askedToRename;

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
        ShowTypeWarning();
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

    /// <summary>Says which linked distances have a type that can't be used with how they're scored, with what's picked now.</summary>
    internal void ShowTypeWarning()
    {
        List<string> names = [.. DistancesBox.Items.OfType<DistancePart>()
            .Where(x => x.WrongTypeShown != null)
            .Select(x => $"{x.DistanceName.Text} ({x.WrongTypeShown})")];
        TypeWarning.IsVisible = names.Count > 0;
        TypeWarning.Text = $"Time based distances can't be an early or late start. Pick another type for {string.Join(", ", names)}.";
    }

    /// <summary>Shows a distance's linked distances as scored the way it is now, since they're scored the same.</summary>
    internal void ShowLinkedScoringType(DistancePart main)
    {
        foreach (DistancePart linked in DistancesBox.Items.OfType<DistancePart>().Where(x => x.IsLinkedTo(main)))
        {
            linked.ShowScoringType(main.ScoringTypeShown);
        }
        ShowTypeWarning();
    }

    /// <summary>
    /// Does something that saves what's typed. It's asked about first when renaming a distance could cause problems
    /// with registration, and nothing is done if they don't want to. Then it asks about results on the website that
    /// wouldn't be uploaded anymore.
    /// </summary>
    /// <param name="save">Saves the changes.</param>
    /// <param name="copied">The distance another's settings are being copied to and the upload setting it's getting, if that's what is saved.</param>
    internal void AskBeforeSaving(Action save, (int DistanceId, bool Upload)? copied = null)
    {
        string warning = RenameWarning();
        if (warning.Length < 1)
        {
            AskToRemoveResults(TurnedOff(copied), save);
            return;
        }
        DialogBox.AsyncShow(warning, "Rename Anyway", "Cancel", () => AskToRemoveResults(TurnedOff(copied), () =>
        {
            askedToRename = true;
            try
            {
                save();
            }
            finally
            {
                askedToRename = false;
            }
        }));
    }

    /// <summary>
    /// Finds the distances that have results on the website and would stop being uploaded if what's picked now was saved.
    /// </summary>
    private List<Distance> TurnedOff((int DistanceId, bool Upload)? copied = null)
    {
        if (!theEvent!.UploadSpecific) return [];
        List<Distance> off = [];
        foreach (DistancePart part in DistancesBox.Items.OfType<DistancePart>())
        {
            int id = part.GetDistance().Identifier;
            // Without auto-save, copying only saves the distance that's copied to.
            if (copied != null && copied.Value.DistanceId != id && !AutoSaving) continue;
            bool upload = copied?.DistanceId == id ? copied.Value.Upload : part.UploadShown;
            if (!upload && database.GetDistance(id) is { Upload: true } saved)
            {
                off.Add(saved);
            }
        }
        return UploadsOff.OnWebsite(theEvent, database, off);
    }

    // Asks if the results of distances that aren't uploaded anymore should be removed, then saves whatever the answer is.
    private void AskToRemoveResults(List<Distance> off, Action save)
    {
        if (off.Count < 1)
        {
            save();
            return;
        }
        DialogBox.AsyncShow(UploadsOff.Question(off), "Remove Them", "Leave Them", () =>
        {
            // Saved first, so an automatic upload doesn't put them back.
            save();
            RemoveResults(off);
        }, () => save());
    }

    private async void RemoveResults(List<Distance> off)
    {
        try
        {
            List<Distance> kept = await Task.Run(() => UploadsOff.Remove(theEvent!, database, off));
            if (kept.Count < 1) return;
            foreach (DistancePart part in DistancesBox.Items.OfType<DistancePart>().Where(x => kept.Exists(y => y.Identifier == x.GetDistance().Identifier)))
            {
                part.UploadShown = true;
            }
            DialogBox.AsyncShow(UploadsOff.NotRemoved(kept));
        }
        catch (Exception ex)
        {
            Log.E("UI.MainPages.DistancesPage", $"Error removing results. {ex.Message}");
            DialogBox.AsyncShow("Unable to remove the results from the website.");
        }
    }

    // For changes that only save what's typed when auto-save is on.
    private void AskIfAutoSaving(Action change)
    {
        if (AutoSaving)
        {
            AskBeforeSaving(change);
            return;
        }
        change();
    }

    private bool AutoSaving => database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE;

    /// <summary>Says what the new names typed could cause problems with, or returns an empty string if it's nothing.</summary>
    private string RenameWarning()
    {
        List<(Distance Saved, string NewName)> renamed = [];
        foreach (DistancePart part in DistancesBox.Items.OfType<DistancePart>())
        {
            if (database.GetDistance(part.GetDistance().Identifier) is not Distance saved) continue;
            string name = Names.ToSave(part.DistanceName.Text, saved.Name);
            if (name != saved.Name)
            {
                renamed.Add((saved, name));
            }
        }
        List<string> problems = [];
        if (renamed.Count > 0 && mWindow.IsRegistrationRunning())
        {
            problems.Add("Registration is running, and the registration app would still have the old names. People could be put in the wrong distance, or in a new one with the old name. If you rename, stop registration and start it again from the Dashboard.");
        }
        List<string> uploaded = [.. renamed.Where(x => HasUploadedPeople(x.Saved)).Select(x => x.Saved.Name)];
        if (ApiPanel.IsVisible && uploaded.Count > 0)
        {
            problems.Add($"Participants in {string.Join(", ", uploaded)} have been uploaded. The website would still have the old name, and downloading participants would bring it back. If you rename, upload participants again from the Participants page.");
        }
        return problems.Count < 1
            ? ""
            : $"You're renaming {string.Join(", ", renamed.Select(x => $"{x.Saved.Name} to {x.NewName}"))}. This can cause problems, so only do it if you're sure.\n\n{string.Join("\n\n", problems)}";
    }

    // Whether the website has people in a distance, who'd still be under its old name.
    private bool HasUploadedPeople(Distance distance) =>
        database.GetParticipants(theEvent!.Identifier, distance.Identifier).Any(x => !x.EventSpecific.IsRemoved && x.EventSpecific.IsOnWebsite);

    public bool ReadyToLeave(Action leave)
    {
        if (!AutoSaving) return true;
        List<Distance> off = TurnedOff();
        string warning = askedToRename ? "" : RenameWarning();
        if (warning.Length < 1)
        {
            if (off.Count < 1) return true;
            AskToRemoveResults(off, leave);
            return false;
        }
        DialogBox.AsyncShow($"{warning}\n\nLeaving saves the new names.", "Rename Anyway", "Stay Here", () =>
        {
            askedToRename = true;
            AskToRemoveResults(off, leave);
        });
        return false;
    }

    internal void RemoveDistance(Distance distance)
    {
        Log.D("UI.MainPages.DistancesPage", "Remove distance clicked.");
        AskIfAutoSaving(() => SaveAndRemove(distance));
    }

    private void SaveAndRemove(Distance distance)
    {
        string messages = "";
        if (AutoSaving)
        {
            messages = SaveDistances();
        }
        // A distance goes with the distances linked to it. Ask once if any of them has participants.
        List<Distance> toRemove = [.. database.GetDistances(theEvent!.Identifier)
            .Where(d => d.LinkedDistance >= 0 && d.LinkedDistance == distance.Identifier)];
        toRemove.Add(distance);
        if (toRemove.Any(d => database.GetParticipants(theEvent.Identifier, d.Identifier).Count > 0))
        {
            // One box, since two opened together take the focus from each other on macOS.
            DialogBox.AsyncShow(
                messages.Length > 0 ? $"{messages}\n\nDistance has participants, continue?" : "Distance has participants, continue?",
                "Yes",
                "No",
                () => AskAboutUploaded(toRemove, "")
            );
            return;
        }
        AskAboutUploaded(toRemove, messages);
    }

    // Asks if the results on the website should go too, then removes the distances whatever the answer is.
    private void AskAboutUploaded(List<Distance> toRemove, string messages)
    {
        List<Distance> uploaded = UploadsOff.OnWebsite(theEvent!, database, toRemove);
        if (uploaded.Count < 1)
        {
            ShowMessages(messages);
            RemoveDistances(toRemove, uploaded);
            return;
        }
        string question = UploadsOff.RemovedQuestion(uploaded);
        DialogBox.AsyncShow(messages.Length > 0 ? $"{messages}\n\n{question}" : question, "Remove Them", "Leave Them", () =>
        {
            RemoveDistances(toRemove, uploaded);
            RemoveGoneResults(uploaded);
        }, () => RemoveDistances(toRemove, uploaded));
    }

    private async void RemoveGoneResults(List<Distance> removed)
    {
        try
        {
            List<Distance> kept = await Task.Run(() => UploadsOff.RemoveGone(theEvent!, database, removed));
            if (kept.Count > 0)
            {
                DialogBox.AsyncShow(UploadsOff.GoneNotRemoved(kept));
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.MainPages.DistancesPage", $"Error removing results. {ex.Message}");
            DialogBox.AsyncShow("Unable to remove the results from the website.");
        }
    }

    private void RemoveDistances(List<Distance> distances, List<Distance> uploaded)
    {
        foreach (Distance d in distances)
        {
            database.RemoveDistance(d);
        }
        // They were asked about these, so they aren't cleared from the website for being gone.
        Rescore.ForgetDistances(theEvent!.Identifier, [.. uploaded.Select(x => x.Name)]);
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

    private void UpdateDatabase() => ShowMessages(SaveDistances());

    private static void ShowMessages(string messages)
    {
        if (messages.Length > 0)
        {
            DialogBox.AsyncShow(messages);
        }
    }

    /// <summary>Saves every distance as shown.</summary>
    /// <returns>What to tell the user about what was saved, or an empty string.</returns>
    private string SaveDistances()
    {
        Dictionary<int, Distance> oldDistances = [];
        foreach (Distance distance in database.GetDistances(theEvent!.Identifier))
        {
            oldDistances[distance.Identifier] = distance;
        }
        List<string> notRenamed = [];
        List<string> blank = [];
        List<(Distance Saved, string OldName)> renamed = [];
        foreach (DistancePart listDiv in DistancesBox.Items.Cast<DistancePart>())
        {
            listDiv.UpdateDistance();
            if (string.IsNullOrWhiteSpace(listDiv.DistanceName.Text))
            {
                blank.Add(listDiv.GetDistance().Name);
            }
        }
        List<Distance> shown = [.. DistancesBox.Items.Cast<DistancePart>().Select(x => x.GetDistance())];
        foreach ((Distance distance, bool aside) in SaveOrder.Find(shown, x => oldDistances.GetValueOrDefault(x.Identifier, x).Name, x => x.Name))
        {
            int divId = distance.Identifier;
            if (aside)
            {
                // Two distances are trading names, so one gets a name nothing else has until the other's is saved.
                Distance waiting = oldDistances[divId].Clone();
                waiting.Name = $"{waiting.Name} {Guid.NewGuid()}";
                database.UpdateDistance(waiting);
                continue;
            }
            string typedName = distance.Name;
            if (oldDistances.TryGetValue(divId, out Distance? oDist) && ResultsChange(oDist, distance))
            {
                distancesChanged.Add(divId);
                updateTimingWorker = true;
            }
            database.UpdateDistance(distance);
            // A name another distance already has isn't saved.
            if (typedName != distance.Name)
            {
                notRenamed.Add(typedName);
            }
            if (oDist != null && oDist.Name != distance.Name)
            {
                renamed.Add((distance, oDist.Name));
            }
        }
        List<string> messages = [];
        if (notRenamed.Count > 0)
        {
            messages.Add($"Another distance is already named {string.Join(", ", notRenamed)}, so those changes weren't saved.");
        }
        if (blank.Count > 0)
        {
            messages.Add($"A distance's name can't be blank, so these weren't renamed: {string.Join(", ", blank)}.");
        }
        string warning = DistancesRenamed(renamed);
        if (warning.Length > 0)
        {
            messages.Add(warning);
        }
        return string.Join("\n\n", messages);
    }

    /// <summary>
    /// Uploads the results of renamed distances again.
    /// </summary>
    /// <returns>What to tell the user if the website has participants under the old names, or an empty string.</returns>
    private string DistancesRenamed(List<(Distance Saved, string OldName)> renamed)
    {
        string output = "";
        if (renamed.Count < 1) return output;
        // Results of linked distances go up under the main distance's name.
        Rescore.DistancesRenamed(theEvent!, database, [.. renamed
            .Where(x => Constants.Timing.DISTANCE_NO_LINKED_ID == x.Saved.LinkedDistance)
            .Select(x => (x.OldName, x.Saved.Name))]);
        renamedSinceUpdate = true;
        if (!ApiPanel.IsVisible || askedToRename) return output;
        List<string> names = [.. renamed
            .Where(x => HasUploadedPeople(x.Saved))
            .Select(x => $"{x.OldName} to {x.Saved.Name}")];
        if (names.Count > 0)
        {
            output = $"You renamed {string.Join(", ", names)}. Upload participants again from the Participants page. Until then the website has the old name, and downloading participants would bring it back.";
        }
        return output;
    }

    string IHoldsEdits.HowToLetGo => "leave the Distances page";

    // Leaving saves every distance as it's shown here, with when its wave starts.
    bool IHoldsEdits.Holds(HeldEdit edit, int id) => edit is HeldEdit.Distances or HeldEdit.WaveStarts;

    public void KeyboardCtrlA()
    {
        Log.D("UI.MainPages.DistancesPage", "Ctrl + A Passed to this page.");
        Add_Click(null, null);
    }

    public void KeyboardCtrlS()
    {
        Log.D("UI.MainPages.DistancesPage", "Ctrl + S Passed to this page.");
        AskBeforeSaving(() =>
        {
            UpdateDatabase();
            UpdateView();
            ShowRenamed();
        });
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
        if (!updateTimingWorker && distancesChanged.Count <= 0)
        {
            ShowRenamed();
            return;
        }
        TimingWorker.Recalculate(database, theEvent!.Identifier);
        mWindow.NotifyTimingWorker();
        mWindow.UpdateRegistrationDistances();
        mWindow.NetworkUpdateResults();
    }

    // Shows new names on the web pages.
    private void ShowRenamed()
    {
        if (!renamedSinceUpdate) return;
        renamedSinceUpdate = false;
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
        // Linked distances are scored the same way as the distance they're linked to.
        foreach (Distance linked in database.GetDistances(theEvent!.Identifier)
            .Where(x => x.LinkedDistance == divId && x.ScoringType != distance.ScoringType))
        {
            linked.ScoringType = distance.ScoringType;
            database.UpdateDistance(linked);
        }
        if (oldDiv.Name != distance.Name)
        {
            ShowMessages(DistancesRenamed([(distance, oldDiv.Name)]));
        }
        UpdateView();
    }

    public void AddSubDistance(Distance theDistance) => AskIfAutoSaving(() => SaveAndAddLinked(theDistance));

    private void SaveAndAddLinked(Distance theDistance)
    {
        SaveIfAutoSaving();
        int type = Distance.AllowsType(theEvent!.ScoringType(theDistance), Constants.Timing.DISTANCE_TYPE_EARLY)
            ? Constants.Timing.DISTANCE_TYPE_EARLY
            : Constants.Timing.DISTANCE_TYPE_UNOFFICIAL;
        database.AddDistance(new Distance($"{theDistance.Name} Linked {distanceCount}", theDistance.EventIdentifier, theDistance.Identifier, type, 1, theDistance.Wave, theDistance.StartOffsetSeconds, theDistance.StartOffsetMilliseconds) { ScoringType = theDistance.ScoringType });
        updateTimingWorker = true;
        UpdateView();
    }

    private void Update_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.DistancesPage", "Update clicked.");
        AskBeforeSaving(() =>
        {
            UpdateDatabase();
            UpdateView();
            renamedSinceUpdate = false;
            mWindow.NetworkUpdateResults();
        });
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

    private void UploadButton_Click(object? sender, RoutedEventArgs e) => AskBeforeSaving(Upload);

    private async void Upload()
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
        AskIfAutoSaving(SaveAndAdd);
    }

    private void SaveAndAdd()
    {
        SaveIfAutoSaving();
        database.AddDistance(new Distance($"New Distance {distanceCount}", theEvent!.Identifier) { ScoringType = theEvent.ScoringType(null) });
        updateTimingWorker = true;
        UpdateView();
    }
}
