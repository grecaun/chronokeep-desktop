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

using Chronokeep.UI.Parts;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using Chronokeep.UI.API.Windows;
using Chronokeep.UI.EventWindows;
using Chronokeep.UI.MainPages.Dashboard;
using Chronokeep.UI.UhfRfidReader;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.UI.MainPages;

public partial class DashboardPage : UserControl, IMainPage
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;
    private Event? theEvent;

    private bool loaded = false;

    public DashboardPage(IMainWindow mainWindow, IdbInterface db)
    {
        InitializeComponent();
        mWindow = mainWindow;
        database = db;
        theEvent = database.GetCurrentEvent();
        UpdateView();
    }

    public void UpdateView()
    {
        int oldEventId = theEvent?.Identifier ?? -1;
        theEvent = database.GetCurrentEvent();
        if (theEvent != null && oldEventId != -1 && oldEventId != theEvent.Identifier)
        {
            mWindow.NotifyTimingWorker();
        }
        // There's nothing to save without an event.
        SaveEvent.IsEnabled = theEvent != null && theEvent.Identifier != -1;
        if (theEvent == null || theEvent.Identifier == -1)
        {
            LeftPanel.IsVisible = false;
            RightPanel.IsVisible = false;
            return;
        }
        LeftPanel.IsVisible = true;
        RightPanel.IsVisible = true;
        // The fields go back to what's saved, so they aren't being edited anymore, and changing the type below isn't
        // someone picking a different one.
        loaded = false;
        DisableEditableFields();
        EventNameTextBox.Text = theEvent.Name;
        EventYearCodeTextBox.Text = theEvent.YearCode;
        EventDatePicker.SelectedDate = EventDates.Parse(theEvent.Date);
        TimeZoneBox.ShowTimeZones(theEvent.TimeZone);
        RankBox.Items.Clear();
        if (theEvent.EventType == Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA)
        {
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Elapsed"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Cumulative"
            });
            if (theEvent.RankedBy == RankingType.Clock)
            {
                RankBox.SelectedIndex = 0;
            }
            else
            {
                RankBox.SelectedIndex = 1;
            }
        }
        else
        {
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Clock"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Chip"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Mixed"
            });
            RankBox.SelectedIndex = theEvent.RankedBy switch
            {
                RankingType.Chip => 1,
                RankingType.Mixed => 2,
                _ => 0
            };
        }
        CommonAgeCheckBox.IsChecked = theEvent.CommonAgeGroups;
        CommonStartCheckBox.IsChecked = theEvent.CommonStartFinish;
        PlacementsCheckBox.IsChecked = theEvent.DisplayPlacements;
        UploadSpecificDistanceResults.IsChecked = theEvent.UploadSpecific;
        if (TypeBox.Items.Count < 1)
        {
            TypeBox.Items.Add(new ComboBoxItem
            {
                Content = "Distance",
                Tag = Constants.Timing.EVENT_TYPE_DISTANCE
            });
            TypeBox.Items.Add(new ComboBoxItem
            {
                Content = "Time",
                Tag = Constants.Timing.EVENT_TYPE_TIME
            });
            TypeBox.Items.Add(new ComboBoxItem
            {
                Content = "Backyard Ultra",
                Tag = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA
            });
            TypeBox.Items.Add(new ComboBoxItem
            {
                Content = "Mixed",
                Tag = Constants.Timing.EVENT_TYPE_MIXED
            });
        }
        ComboBoxItem? eventType = null;
        foreach (object? item in TypeBox.Items)
        {
            if (item is ComboBoxItem combo)
            {
                if (combo.Tag != null && (int)combo.Tag == theEvent.EventType)
                {
                    eventType = combo;
                }
            }
        }
        if (eventType != null)
        {
            TypeBox.SelectedItem = eventType;
        }
        else
        {
            TypeBox.SelectedIndex = 0;
        }
        EditButton.Content = Constants.DashboardLabels.EDIT;
        CancelButton.IsVisible = false;
        if (theEvent.ApiId > 0 && theEvent.ApiEventId != "")
        {
            ApiLinkButton.Content = "Event Linked";
        }
        else
        {
            ApiLinkButton.Content = "Link to API Event";
        }
        RunsignupLinkButton.Content = theEvent.IsRegistrationLinked ? "Edit Runsignup Link" : "Link to Runsignup";
        RegistrationButton.Content = mWindow.IsRegistrationRunning() ? "Stop Registration" : "Start Registration";
        GenderBox.SelectedIndex = theEvent.UseMaleFemale ? 1 : 0;
        loaded = true;
    }

    private void DisableEditableFields()
    {
        EventNameTextBox.IsEnabled = false;
        EventYearCodeTextBox.IsEnabled = false;
        EventDatePicker.IsEnabled = false;
        TimeZoneBox.IsEnabled = false;
        RankBox.IsEnabled = false;
        CommonAgeCheckBox.IsEnabled = false;
        CommonStartCheckBox.IsEnabled = false;
        PlacementsCheckBox.IsEnabled = false;
        UploadSpecificDistanceResults.IsEnabled = false;
        TypeBox.IsEnabled = false;
        GenderBox.IsEnabled = false;
    }

    private void EnableEditableFields()
    {
        EventNameTextBox.IsEnabled = true;
        EventYearCodeTextBox.IsEnabled = true;
        EventDatePicker.IsEnabled = true;
        TimeZoneBox.IsEnabled = true;
        RankBox.IsEnabled = true;
        if (TypeBox.SelectedItem != null && (int)((ComboBoxItem)TypeBox.SelectedItem).Tag! == Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA)
        {
            CommonAgeCheckBox.IsEnabled = false;
            CommonStartCheckBox.IsEnabled = false;
        }
        else
        {
            CommonAgeCheckBox.IsEnabled = true;
            CommonStartCheckBox.IsEnabled = true;
        }
        TypeBox.IsEnabled = true;
        PlacementsCheckBox.IsEnabled = true;
        UploadSpecificDistanceResults.IsEnabled = true;
        GenderBox.IsEnabled = true;
    }

    /// <summary>If the event is being changed to a backyard ultra, but has more than one distance. Linked ones don't count.</summary>
    private bool TooManyForBackyard()
    {
        return Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA != theEvent!.EventType
            && TypeBox.SelectedItem is ComboBoxItem { Tag: Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA }
            && database.GetDistances(theEvent.Identifier).Count(x => Constants.Timing.DISTANCE_NO_LINKED_ID == x.LinkedDistance) > 1;
    }

    private bool CancelEventChangeAsync(EventClickType clickType)
    {
        Log.D("UI.DashboardPage", "Checking if we need to cancel the change.");
        if (!mWindow.BackgroundProcessesRunning()) return false;
        DialogBox.AsyncShow(
            "There are processes running in the background. Do you wish to stop these and continue?",
            "Yes",
            "No",
            async void () =>
            {
                try
                {
                    mWindow.StopBackgroundProcesses();
                    switch (clickType)
                    {
                        case EventClickType.NewEvent:
                            NewEventWindow newEventWindow = NewEventWindow.NewWindow(mWindow, database);
                            mWindow.AddWindow(newEventWindow);
                            _ = newEventWindow.ShowDialog((Window)mWindow);
                            break;
                        case EventClickType.ImportEvent:
                            await PickAndImportAsync();
                            break;
                        case EventClickType.ChangeEvent:
                            ChangeEventWindow changeEventWindow = ChangeEventWindow.NewWindow(mWindow, database);
                            mWindow.AddWindow(changeEventWindow);
                            _ = changeEventWindow.ShowDialog((Window)mWindow);
                            break;
                        case EventClickType.DeleteEvent:
                            try
                            {
                                Log.D("UI.DashboardPage", "Attempting to delete.");
                                DialogBox.AsyncShow(
                                    "Are you sure you want to delete this event? This cannot be undone.",
                                    "Yes",
                                    "No",
                                    () =>
                                    {
                                        database.RemoveEvent(theEvent!.Identifier);
                                        database.SetCurrentEvent(-1);
                                        mWindow.WindowFinalize();
                                    }
                                );
                            }
                            catch
                            {
                                Log.D("UI.DashboardPage", "Unable to remove the event.");
                                DialogBox.AsyncShow("Unable to remove the event.");
                            }
                            UpdateView();
                            mWindow.UpdateStatus();
                            break;
                    }
                }
                catch (Exception)
                {
                    Log.D("UI.DashboardPage", "Unable to remove the event.");
                }
            }
        );
        return true;
    }

    private enum EventClickType
    {
        NewEvent,
        ImportEvent,
        ChangeEvent,
        DeleteEvent,
    }

    /// <summary>
    /// Copies an event and everything in it from one database to another (Save Event and Import Event), apart from
    /// alarms, which are only for while a race is happening. Returns the new event's id, or -1 without copying
    /// anything if an event with the same name and date is already there.
    /// </summary>
    internal static int Save_Event(Event oldEvent, IdbInterface loadFrom, IdbInterface saveTo)
    {
        // Make some modifications, note that we cannot guarantee API compatibility between events.
        // The other database doesn't have this one's APIs, so drop both the results and registration links.
        Event newEvent = new();
        newEvent.CopyAll(oldEvent);
        newEvent.ApiEventId = Constants.ApiConstants.NULL_EVENT_ID;
        newEvent.ApiId = Constants.ApiConstants.NULL_ID;
        newEvent.RegistrationApiId = Constants.ApiConstants.NULL_ID;
        newEvent.RegistrationRaceId = Constants.ApiConstants.NULL_EVENT_ID;
        newEvent.RegistrationCommentFields = "";
        newEvent.Identifier = -1;
        // The event is added through the cache so it shows up in the list of events. Everything else goes straight
        // from database to database. The cache only holds the current event, and its objects are the ones in use.
        if (saveTo.AddEvent(newEvent) <= 0) return -1;
        if (loadFrom is MemStore.MemStore loadStore)
        {
            loadFrom = loadStore.Saved;
        }
        if (saveTo is MemStore.MemStore saveStore)
        {
            saveTo = saveStore.Saved;
        }
        newEvent.Identifier = saveTo.GetEventId(newEvent);
        if (newEvent.Identifier <= 0) return -1;
        // Get all the parts that don't depend on other parts, then parts that do.
        // Order of operation matters here.
        // Bib chip associations do not have any linked ID's.
        Log.D("UI.DashboardPage", "Adding bib chip associations.");
        List<BibChipAssociation> bibChipAssociations = loadFrom.GetBibChips(oldEvent.Identifier);
        saveTo.AddBibChipAssociation(newEvent.Identifier, bibChipAssociations);
        // Distances can link to themselves. DistanceID is also used by EVENT_SPECIFIC, SEGMENTS, and AGE_GROUPS
        Log.D("UI.DashboardPage", "Adding distances.");
        Dictionary<int, int> distanceIdTranslation = [];
        Dictionary<string, int> oldDistanceIdDictionary = [];
        List<Distance> normalDistances = [];
        List<Distance> linkedDistances = [];
        foreach (Distance item in loadFrom.GetDistances(oldEvent.Identifier))
        {
            // Set event identifier to new event id.
            item.EventIdentifier = newEvent.Identifier;
            // Check if it's a linked distance and place it in the correct list.
            if (item.LinkedDistance == Constants.Timing.DISTANCE_NO_LINKED_ID)
            {
                normalDistances.Add(item);
            }
            else
            {
                linkedDistances.Add(item);
            }
            // Set it so we can get the old ID by the name of the distance.
            oldDistanceIdDictionary[item.Name] = item.Identifier;
        }
        // Insert the old distances
        saveTo.AddDistances(normalDistances);
        // Loop through all the distances we just added and update our dictionary with their new ids.
        foreach (Distance item in saveTo.GetDistances(newEvent.Identifier))
        {
            if (oldDistanceIdDictionary.TryGetValue(item.Name, out int oldDistId))
            {
                distanceIdTranslation[oldDistId] = item.Identifier;
            }
        }
        // Update linked distances to their new division ID or set it to no linked if we can't find it.
        foreach (Distance item in linkedDistances)
        {
            item.LinkedDistance = distanceIdTranslation.GetValueOrDefault(item.LinkedDistance, Constants.Timing.DISTANCE_NO_LINKED_ID);
        }
        saveTo.AddDistances(linkedDistances);
        foreach (Distance item in saveTo.GetDistances(newEvent.Identifier))
        {
            if (oldDistanceIdDictionary.TryGetValue(item.Name, out int oldDistId))
            {
                distanceIdTranslation[oldDistId] = item.Identifier;
            }
        }
        // Courses drawn on the map rely only on the event, and the distance. The other database might not have the event
        // that owns a shared one, so this event gets its own.
        Log.D("UI.DashboardPage", "Adding courses.");
        foreach (Course course in loadFrom.GetCourses(oldEvent.Identifier))
        {
            if (distanceIdTranslation.TryGetValue(course.DistanceId, out int courseDistId))
            {
                saveTo.SaveCourse(new Course(newEvent.Identifier, courseDistId, course.Gpx));
            }
        }
        // Age groups rely only on the event, and the distance.
        // Age group id is used by EVENT_SPECIFIC
        Log.D("UI.DashboardPage", "Adding age groups.");
        List<AgeGroup> ageGroups = [];
        Dictionary<int, int> ageGroupIdTranslation = [];
        List<int> oldAgeGroupIds = [];
        foreach (AgeGroup item in loadFrom.GetAgeGroups(oldEvent.Identifier))
        {
            item.EventId = newEvent.Identifier;
            // Common and custom age groups don't belong to a distance.
            if (item.DistanceId != Constants.Timing.COMMON_AGEGROUPS_DISTANCEID && item.DistanceId != Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID)
            {
                if (!distanceIdTranslation.TryGetValue(item.DistanceId, out int oDistId)) continue;
                item.DistanceId = oDistId;
            }
            ageGroups.Add(item);
            oldAgeGroupIds.Add(item.GroupId);
        }
        ageGroups = saveTo.AddAgeGroups(ageGroups);
        for (int i = 0; i < ageGroups.Count; i++)
        {
            ageGroupIdTranslation[oldAgeGroupIds[i]] = ageGroups[i].GroupId;
        }
        // Locations are relied upon by SEGMENTS, CHIP_READS, and TIME_RESULTS
        Log.D("UI.DashboardPage", "Adding locations.");
        List<TimingLocation> locations = loadFrom.GetTimingLocations(oldEvent.Identifier);
        Dictionary<int, int> locationIdTranslation = [];
        Dictionary<string, int> oldLocationDictionary = [];
        foreach (TimingLocation item in locations)
        {
            item.EventIdentifier = newEvent.Identifier;
            oldLocationDictionary[item.Name] = item.Identifier;
        }
        saveTo.AddTimingLocations(locations);
        // Update the location translation dictionary with oldID key and new id value.
        foreach (TimingLocation item in saveTo.GetTimingLocations(newEvent.Identifier))
        {
            if (oldLocationDictionary.TryGetValue(item.Name, out int oLocId))
            {
                locationIdTranslation[oLocId] = item.Identifier;
            }
        }
        locationIdTranslation[Constants.Timing.LOCATION_FINISH] = Constants.Timing.LOCATION_FINISH;
        locationIdTranslation[Constants.Timing.LOCATION_START] = Constants.Timing.LOCATION_START;
        locationIdTranslation[Constants.Timing.LOCATION_ANNOUNCER] = Constants.Timing.LOCATION_ANNOUNCER;
        locationIdTranslation[Constants.Timing.LOCATION_DUMMY] = Constants.Timing.LOCATION_DUMMY;
        // Segments rely on Locations and Distances
        // Segment ids are used by TIME_RESULTS
        Log.D("UI.DashboardPage", "Adding segments");
        List<Segment> segments = [];
        Dictionary<int, int> segmentIdTranslator = [];
        // key here is DISTANCE_ID, LOCATION_ID, OCCURRENCE, TYPE, PARENT (new values, old parent)
        Dictionary<(int, int, int, int, int), int> oldSegmentDictionary = [];
        foreach (Segment item in loadFrom.GetSegments(oldEvent.Identifier))
        {
            item.EventId = newEvent.Identifier;
            // only insert segments when there were no issues with the distance and location translations
            if (!distanceIdTranslation.TryGetValue(item.DistanceId, out int tDistId) ||
                !locationIdTranslation.TryGetValue(item.LocationId, out int tLocId)) continue;
            item.DistanceId = tDistId;
            item.LocationId = tLocId;
            segments.Add(item);
        }
        // Results point at segments by id, so the copies are matched to the old ones by what they are.
        foreach (Segment item in segments)
        {
            oldSegmentDictionary[(item.DistanceId, item.LocationId, item.Occurrence, item.Type, item.ParentId)] = item.Identifier;
        }
        Dictionary<int, int> loopCopies = SegmentCopies.Add(saveTo, segments);
        foreach ((int oldLoop, int newLoop) in loopCopies)
        {
            segmentIdTranslator[oldLoop] = newLoop;
        }
        Dictionary<int, int> newToOldLoops = loopCopies.ToDictionary(x => x.Value, x => x.Key);
        // Update our segmentIDTranslator
        foreach (Segment item in saveTo.GetSegments(newEvent.Identifier).Where(x => !x.IsLoop))
        {
            int oldParent = newToOldLoops.GetValueOrDefault(item.ParentId, item.ParentId);
            if (oldSegmentDictionary.TryGetValue((item.DistanceId, item.LocationId, item.Occurrence, item.Type, oldParent), out int oSegId))
            {
                segmentIdTranslator[oSegId] = item.Identifier;
            }
        }
        segmentIdTranslator[Constants.Timing.SEGMENT_FINISH] = Constants.Timing.SEGMENT_FINISH;
        segmentIdTranslator[Constants.Timing.SEGMENT_START] = Constants.Timing.SEGMENT_START;
        segmentIdTranslator[Constants.Timing.SEGMENT_NONE] = Constants.Timing.SEGMENT_NONE;
        // Participants contain EVENT_SPECIFIC which relies on distance and age groups.
        // EventSpecific ID is used by TIME_RESULT
        Log.D("UI.DashboardPage", "Adding participants.");
        List<Participant> participants = [];
        Dictionary<int, int> eventSpecificIdTranslation = [];
        List<int> oldEventSpecificIds = [];
        foreach (Participant item in loadFrom.GetParticipants(oldEvent.Identifier))
        {
            item.EventSpecific.EventIdentifier = newEvent.Identifier;

            // Only add the participant if we can translate their distance identifier.
            if (!distanceIdTranslation.TryGetValue(item.EventSpecific.DistanceIdentifier, out int oDistId)) continue;
            item.EventSpecific.DistanceIdentifier = oDistId;
            item.EventSpecific.AgeGroupId = ageGroupIdTranslation.GetValueOrDefault(item.EventSpecific.AgeGroupId, Constants.Timing.TIMERESULT_DUMMYAGEGROUP);
            participants.Add(item);
            oldEventSpecificIds.Add(item.EventSpecific.Identifier);
        }
        participants = saveTo.AddParticipants(participants);
        // Adding someone doesn't save whether they've started or finished.
        saveTo.UpdateParticipants(participants);
        // Translate old ID's to new ID's
        for (int i = 0; i < participants.Count; i++)
        {
            eventSpecificIdTranslation[oldEventSpecificIds[i]] = participants[i].EventSpecific.Identifier;
        }
        eventSpecificIdTranslation[Constants.Timing.TIMERESULT_DUMMYPERSON] = Constants.Timing.TIMERESULT_DUMMYPERSON;
        // ChipReads depend on location_id.
        Log.D("UI.DashboardPage", "Adding ChipReads.");
        List<ChipRead> chipReads = [];
        Dictionary<int, int> readIdTranslation = [];
        List<int> oldReadIds = [];
        foreach (ChipRead item in loadFrom.GetChipReads(oldEvent.Identifier))
        {
            item.EventId = newEvent.Identifier;

            // If the location is not a pre-set location, i.e. a custom location
            if (item.LocationId != Constants.Timing.LOCATION_START && item.LocationId != Constants.Timing.LOCATION_FINISH && item.LocationId != Constants.Timing.LOCATION_ANNOUNCER)
            {
                if (!locationIdTranslation.TryGetValue(item.LocationId, out int oLocId)) continue;
                item.LocationId = oLocId;
            }
            // this is a known location (start, finish, or announce)
            chipReads.Add(item);
            oldReadIds.Add(item.ReadId);
        }
        chipReads = saveTo.AddChipReads(chipReads);
        for (int i = 0; i < chipReads.Count; i++)
        {
            readIdTranslation[oldReadIds[i]] = chipReads[i].ReadId;
        }
        // Results that didn't come from a read, such as DNFs.
        readIdTranslation[Constants.Timing.TIMERESULT_DUMMYREAD] = Constants.Timing.TIMERESULT_DUMMYREAD;
        // Results rely upon read_id, location_id, and segment_id.
        Log.D("UI.DashboardPage", "Adding results.");
        List<TimeResult> results = [];
        foreach (TimeResult item in loadFrom.GetTimingResults(oldEvent.Identifier))
        {
            item.EventIdentifier = newEvent.Identifier;
            if (!readIdTranslation.TryGetValue(item.ReadId, out int tReadId) || !locationIdTranslation.TryGetValue(
                                                                                 item.LocationId, out int tLocId)
                                                                             || !segmentIdTranslator.TryGetValue(
                                                                                 item.SegmentId, out int tSegId) ||
                                                                             !eventSpecificIdTranslation.TryGetValue(
                                                                                 item.EventSpecificId, out int tEsId))
                continue;
            item.ReadId = tReadId;
            item.LocationId = tLocId;
            item.SegmentId = tSegId;
            item.EventSpecificId = tEsId;
            // The copy isn't linked to the website the results were uploaded to.
            item.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_FALSE;
            results.Add(item);
        }
        saveTo.AddTimingResults(results);
        return newEvent.Identifier;
    }

    public static void UpdateDatabase() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    public void Closing()
    {
        if (database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE)
        {
            UpdateDatabase();
        }
    }

    private void NewEvent_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "New event clicked.");
        if (CancelEventChangeAsync(EventClickType.NewEvent))
        {
            return;
        }
        NewEventWindow newEventWindow = NewEventWindow.NewWindow(mWindow, database);
        mWindow.AddWindow(newEventWindow);
        newEventWindow.ShowDialog((Window)mWindow);
    }

    private void ChangeEvent_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Change event clicked.");
        if (CancelEventChangeAsync(EventClickType.ChangeEvent))
        {
            return;
        }
        ChangeEventWindow changeEventWindow = ChangeEventWindow.NewWindow(mWindow, database);
        mWindow.AddWindow(changeEventWindow);
        changeEventWindow.ShowDialog((Window)mWindow);
    }

    private async void SaveEvent_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.DashboardPage", "Saving event.");
            if (theEvent == null || theEvent.Identifier == -1)
            {
                DialogBox.AsyncShow("Open an event to save it.");
                return;
            }
            TopLevel? topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Constants.Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.SqLiteType],
                SuggestedFileName = Utils.SafeFileName($"{theEvent.YearCode} {theEvent.Name}.sqlite"),
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string? filePath = file.TryGetLocalPath();
            if (filePath == null)
            {
                DialogBox.AsyncShow("Unable to save to that location. Pick a folder on this computer.");
                return;
            }
            SaveEventToFile(filePath);
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Error saving file. {ex.Message}");
            DialogBox.AsyncShow("Unable to save the event.");
        }
    }

    /// <summary>
    /// Saves the open event to a file. It's saved to a temporary file that's moved into place once it's done,
    /// so a save that fails doesn't leave a half written file or harm the file it was replacing, and the file
    /// isn't left locked.
    /// </summary>
    internal void SaveEventToFile(string filePath)
    {
        Event? currentEvent = database.GetCurrentEvent();
        if (currentEvent == null || currentEvent.Identifier == -1)
        {
            DialogBox.AsyncShow("Open an event to save it.");
            return;
        }
        string fileName = Path.GetFileName(filePath);
        // Saving starts with an empty file, so saving over the database in use would delete every event in it.
        if (IsDatabaseInUse(filePath))
        {
            DialogBox.AsyncShow($"{fileName} is where Chronokeep keeps all of its events, so the event can't be saved over it. Pick another file.");
            return;
        }
        Log.D("UI.DashboardPage", "Creating database file.");
        string tempPath = Path.Combine(Path.GetTempPath(), $"chronokeep-save-{Guid.NewGuid():N}.sqlite");
        try
        {
            SQLiteConnection.CreateFile(tempPath);
            SqLiteInterface savedDatabase = new(tempPath);
            savedDatabase.Initialize();
            if (Save_Event(currentEvent, database, savedDatabase) <= 0)
            {
                throw new InvalidOperationException("The event wasn't added to the file.");
            }
            ReleaseSqLiteFiles();
            File.Move(tempPath, filePath, true);
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Unable to save the event to {filePath}. {ex.Message}");
            DeleteTempFile(tempPath);
            DialogBox.AsyncShow($"Unable to save the event to {fileName}. Check that the file isn't open in another program and that you can save to that folder.");
            return;
        }
        Log.D("UI.DashboardPage", "Done saving file.");
        DialogBox.AsyncShow("Event saved successfully.");
    }

    /// <summary>
    /// Whether a path is the database file Chronokeep is using.
    /// </summary>
    private bool IsDatabaseInUse(string path)
    {
        IdbInterface inUse = database is MemStore.MemStore store ? store.Saved : database;
        if (inUse is not SqLiteInterface sqLite)
        {
            return false;
        }
        return string.Equals(Path.GetFullPath(path), Path.GetFullPath(sqLite.DatabasePath), StringComparison.OrdinalIgnoreCase);
    }


    private async void ImportEvent_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.DashboardPage", "Import event clicked.");
            if (CancelEventChangeAsync(EventClickType.ImportEvent))
            {
                return;
            }
            await PickAndImportAsync();
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Error importing. {ex.Message}");
        }
    }

    /// <summary>
    /// Asks for an event file and imports the events in it.
    /// </summary>
    private async Task PickAndImportAsync()
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        IStorageFolder? startingFolder;
        try
        {
            startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Constants.Settings.DEFAULT_EXPORT_DIR)!.Value));
        }
        catch
        {
            startingFolder = null;
        }
        IReadOnlyList<IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            FileTypeFilter = [Utils.SqLiteType, FilePickerFileTypes.All],
            AllowMultiple = false,
            SuggestedStartLocation = startingFolder,
        });
        if (files.Count <= 0) return;
        string? path = files[0].TryGetLocalPath();
        if (path == null) return;
        ImportFromFile(path);
    }

    /// <summary>
    /// Imports the events in an event file. The file is copied first and the copy is read, so the file picked
    /// isn't changed (opening an older file upgrades it) or left locked. Events that already exist, with the
    /// same name and date, aren't imported, and the user is told which.
    /// </summary>
    internal void ImportFromFile(string path)
    {
        string fileName = Path.GetFileName(path);
        string copyPath = Path.Combine(Path.GetTempPath(), $"chronokeep-import-{Guid.NewGuid():N}.sqlite");
        SqLiteInterface savedDatabase = new(copyPath);
        try
        {
            File.Copy(path, copyPath);
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Unable to copy {path} to import it. {ex.Message}");
            DialogBox.AsyncShow($"Unable to read {fileName}.");
            return;
        }
        List<UpdateQuestion> questions;
        try
        {
            // Opening a file without Chronokeep's tables would make them, so check for them first.
            if (!HasEventsTable(copyPath))
            {
                DeleteTempFile(copyPath);
                DialogBox.AsyncShow($"{fileName} isn't a Chronokeep event file.");
                return;
            }
            questions = UpdateQuestions.For(copyPath);
        }
        catch (Exception ex)
        {
            CantReadEventFile(fileName, copyPath, ex);
            return;
        }
        if (questions.Count == 0)
        {
            ImportFromCopy(savedDatabase, copyPath, fileName, questions);
            return;
        }
        UpdateWizard wizard = new(questions, $"This is about the events in {fileName}. The file isn't changed.");
        wizard.Closed += (_, _) =>
        {
            if (wizard.Answered)
            {
                ImportFromCopy(savedDatabase, copyPath, fileName, questions);
            }
            else
            {
                DeleteTempFile(copyPath);
            }
        };
        mWindow.AddWindow(wizard);
        wizard.Show();
    }

    private static void CantReadEventFile(string fileName, string copyPath, Exception ex)
    {
        Log.E("UI.DashboardPage", $"Unable to read {fileName} as an event file. {ex.Message}");
        DeleteTempFile(copyPath);
        DialogBox.AsyncShow($"{fileName} isn't a Chronokeep event file.");
    }

    /// <summary>Imports the events in the copy of an event file, updating the copy with the user's answers first if it's from an older version.</summary>
    private void ImportFromCopy(SqLiteInterface savedDatabase, string copyPath, string fileName, List<UpdateQuestion> answers)
    {
        List<Event> events;
        try
        {
            savedDatabase.Initialize(answers);
            events = savedDatabase.GetEvents();
        }
        catch (InvalidDatabaseVersion)
        {
            DeleteTempFile(copyPath);
            DialogBox.AsyncShow($"{fileName} was saved by a newer version of Chronokeep. Update Chronokeep to import it.");
            return;
        }
        catch (Exception ex)
        {
            CantReadEventFile(fileName, copyPath, ex);
            return;
        }
        if (0 == events.Count)
        {
            DeleteTempFile(copyPath);
            DialogBox.AsyncShow($"There are no events in {fileName}.");
            return;
        }
        List<Event> haveEvents = database.GetEvents();
        List<Event> existing = [.. events.Where(ev => haveEvents.Any(have => have.Name == ev.Name && have.Date == ev.Date))];
        List<string> messages = [];
        if (existing.Count < events.Count)
        {
            messages.AddRange(ImportEvents(savedDatabase, [.. events.Except(existing)], copyPath));
        }
        else
        {
            DeleteTempFile(copyPath);
        }
        if (existing.Count > 0)
        {
            string names = string.Join(", ", existing.Select(ev => $"{ev.Name} on {ev.LongDate}"));
            messages.Add(1 == existing.Count
                ? $"There's already an event named {names}, so it wasn't imported."
                : $"These events already exist, so they weren't imported: {names}.");
        }
        if (messages.Count > 0)
        {
            DialogBox.AsyncShow(string.Join("\n\n", messages));
        }
    }

    /// <summary>
    /// Copies the events from the copy of the event file, opens the last one, and deletes the copy. An event that can't
    /// all be copied is left out, and the others still are.
    /// </summary>
    /// <returns>What to tell the user about the events that couldn't be imported.</returns>
    private List<string> ImportEvents(SqLiteInterface savedDatabase, List<Event> events, string copyPath)
    {
        List<string> output = [];
        try
        {
            int lastId = -1;
            HashSet<int> known = [.. database.GetEvents().Select(x => x.Identifier)];
            foreach (Event ev in events)
            {
                try
                {
                    int id = Save_Event(ev, savedDatabase, database);
                    if (id > 0) lastId = id;
                }
                catch (Exception ex)
                {
                    Log.E("UI.DashboardPage", $"Error importing {ev.Name}. {ex}");
                    output.Add($"Event {ev.Name} failed to import because {ImportProblem(ex, copyPath)}.");
                    RemovePartlyImported(ev, known);
                }
            }
            if (lastId > 0)
            {
                database.SetCurrentEvent(lastId);
            }
            UpdateView();
            mWindow.UpdateStatus();
            mWindow.NotifyTimingWorker();
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Error opening the imported event. {ex.Message}");
            output.Add("Unable to open the imported event.");
        }
        finally
        {
            DeleteTempFile(copyPath);
        }
        return output;
    }

    /// <summary>Takes out what was added of an event that couldn't all be imported, so it can be imported again.</summary>
    /// <param name="ev">The event from the file.</param>
    /// <param name="known">The events that were here before importing, which are never removed.</param>
    private void RemovePartlyImported(Event ev, HashSet<int> known)
    {
        try
        {
            foreach (Event added in database.GetEvents().Where(x => x.Name == ev.Name && x.Date == ev.Date && !known.Contains(x.Identifier)))
            {
                database.RemoveEvent(added.Identifier);
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Unable to remove what was imported of {ev.Name}. {ex.Message}");
        }
    }

    /// <summary>Why an event couldn't be imported, to go after "because".</summary>
    private static string ImportProblem(Exception ex, string copyPath)
    {
        if (IsDamaged(copyPath)) return "the file is damaged";
        return ex is SQLiteException { ResultCode: SQLiteErrorCode.Full }
            ? "there isn't enough space left on this computer"
            : $"of an error: {ex.Message.ReplaceLineEndings(" ").Trim().TrimEnd('.')}";
    }

    /// <summary>Whether SQLite finds anything wrong with a database file.</summary>
    private static bool IsDamaged(string path)
    {
        try
        {
            using SQLiteConnection connection = new($"Data Source={path};Version=3;FailIfMissing=True");
            connection.Open();
            using SQLiteCommand command = new("PRAGMA quick_check(1);", connection);
            return !"ok".Equals(command.ExecuteScalar()?.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        catch (SQLiteException ex)
        {
            return ex.ResultCode is SQLiteErrorCode.Corrupt or SQLiteErrorCode.NotADb;
        }
    }

    /// <summary>
    /// Whether a SQLite file has an events table, which every Chronokeep database has.
    /// </summary>
    private static bool HasEventsTable(string path)
    {
        bool output;
        using (SQLiteConnection connection = new($"Data Source={path};Version=3;Foreign Keys=False;FailIfMissing=True"))
        {
            connection.Open();
            using SQLiteCommand command = new("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='events';", connection);
            output = 0 < Convert.ToInt64(command.ExecuteScalar());
        }
        return output;
    }

    /// <summary>
    /// Lets go of SQLite files that are no longer being used. SQLite holds on to a file until the commands
    /// that used it are cleaned up, which otherwise only happens whenever the garbage collector runs.
    /// </summary>
    private static void ReleaseSqLiteFiles()
    {
        SQLiteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>
    /// Deletes a temporary file made to import or save an event.
    /// </summary>
    private static void DeleteTempFile(string path)
    {
        try
        {
            ReleaseSqLiteFiles();
            File.Delete(path);
        }
        catch (Exception ex)
        {
            Log.E("UI.DashboardPage", $"Unable to delete {path}. {ex.Message}");
        }
    }

    private void DeleteEvent_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Delete event clicked.");
        if (CancelEventChangeAsync(EventClickType.DeleteEvent))
        {
            return;
        }
        try
        {
            Log.D("UI.DashboardPage", "Attempting to delete.");
            DialogBox.AsyncShow(
                "Are you sure you want to delete this event? This cannot be undone.",
                "Yes",
                "No",
                () =>
                {
                    database.RemoveEvent(theEvent!.Identifier);
                    database.SetCurrentEvent(-1);
                    mWindow.WindowFinalize();
                }
                );
        }
        catch
        {
            Log.D("UI.DashboardPage", "Unable to remove the event.");
            DialogBox.AsyncShow("Unable to remove the event.");
        }
        UpdateView();
        mWindow.UpdateStatus();
    }

    private void TypeBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        Log.D("UI.DashboardPage", "TypeBox selection changed.");
        if (theEvent == null) { return; }
        if (!loaded) { return; }
        int eventType = 0;
        try
        {
            eventType = TypeBox.SelectedIndex;
        }
        catch
        {
            CommonAgeCheckBox.IsEnabled = true;
            CommonStartCheckBox.IsEnabled = true;
        }
        // Common age groups when backyard ultra is the event type.
        RankBox.Items.Clear();
        if (eventType == Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA)
        {
            CommonAgeCheckBox.IsEnabled = false;
            CommonAgeCheckBox.IsChecked = true;
            CommonStartCheckBox.IsEnabled = false;
            CommonStartCheckBox.IsChecked = true;
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Elapsed"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Cumulative"
            });
            if (theEvent.RankedBy == RankingType.Clock)
            {
                RankBox.SelectedIndex = 0;
            }
            else
            {
                RankBox.SelectedIndex = 1;
            }
        }
        else if (EditButton != null && EditButton.Content!.ToString() == Constants.DashboardLabels.SAVE)
        {
            CommonAgeCheckBox.IsEnabled = true;
            CommonStartCheckBox.IsEnabled = true;
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Clock"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Chip"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Mixed"
            });
            RankBox.SelectedIndex = theEvent.RankedBy switch
            {
                RankingType.Chip => 1,
                RankingType.Mixed => 2,
                _ => 0
            };
        }
        else
        {
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Clock"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Chip"
            });
            RankBox.Items.Add(new ComboBoxItem
            {
                Content = "Mixed"
            });
            RankBox.SelectedIndex = theEvent.RankedBy switch
            {
                RankingType.Chip => 1,
                RankingType.Mixed => 2,
                _ => 0
            };
        }
    }

    private void EditButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Edit Button Clicked.");
        if (EditButton.Content!.ToString() == Constants.DashboardLabels.EDIT)
        {
            Log.D("UI.DashboardPage", "Editing.");
            EditButton.Content = Constants.DashboardLabels.WORKING;
            EnableEditableFields();
            EditButton.Content = Constants.DashboardLabels.SAVE;
            CancelButton.IsVisible = true;
        }
        else if (EditButton.Content.ToString() == Constants.DashboardLabels.SAVE)
        {
            Log.D("UI.DashboardPage", "Saving");
            if (string.IsNullOrWhiteSpace(EventNameTextBox.Text))
            {
                DialogBox.AsyncShow("The event needs a name.");
                return;
            }
            if (TooManyForBackyard())
            {
                DialogBox.AsyncShow("A backyard ultra can only have one distance. Remove the others on the Distances page before changing the event's type.");
                return;
            }
            // Checked on a copy, so the event isn't half changed.
            Event moved = new();
            moved.CopyAll(theEvent!);
            if (!moved.ChangeTimeZone(TimeZoneBox.PickedTimeZone()))
            {
                DialogBox.AsyncShow("The race would have started on a different day than the event's date in that time zone. If the start time is wrong, fix it on the Timing page first.");
                return;
            }
            EditButton.Content = Constants.DashboardLabels.WORKING;
            DisableEditableFields();
            // The event is the one in use everywhere, so remember what it was to know what's changed.
            Event oldEvent = new();
            oldEvent.CopyAll(theEvent!);
            theEvent!.ChangeTimeZone(moved.TimeZone);
            theEvent.Name = Names.ToSave(EventNameTextBox.Text, theEvent.Name);
            theEvent.YearCode = EventYearCodeTextBox.Text!;
            theEvent.Date = EventDates.From(EventDatePicker.SelectedDate ?? DateTime.Now);
            theEvent.RankedBy = RankBox.SelectedIndex switch
            {
                1 => RankingType.Chip,
                2 => RankingType.Mixed,
                _ => RankingType.Clock
            };
            theEvent.CommonAgeGroups = CommonAgeCheckBox.IsChecked ?? false;
            theEvent.CommonStartFinish = CommonStartCheckBox.IsChecked ?? false;
            theEvent.DisplayPlacements = PlacementsCheckBox.IsChecked ?? true;
            theEvent.UploadSpecific = UploadSpecificDistanceResults.IsChecked ?? false;
            theEvent.UseMaleFemale = GenderBox.SelectedIndex == 1;
            try
            {
                theEvent.EventType = (int)((ComboBoxItem)TypeBox.SelectedItem!).Tag!;
            }
            catch
            {
                theEvent.EventType = Constants.Timing.EVENT_TYPE_DISTANCE;
            }
            Log.D("UI.DashboardPage", "Updating database.");
            string typedName = theEvent.Name;
            string typedDate = theEvent.Date;
            database.UpdateEvent(theEvent);
            // None of the changes are saved if another event already has the name and date, so nothing else is changed either.
            if (typedName != theEvent.Name || typedDate != theEvent.Date)
            {
                DialogBox.AsyncShow($"There's already an event named {typedName} on {EventDates.Display(typedDate)}, so the changes weren't saved.");
                UpdateView();
                return;
            }
            if (oldEvent.UseMaleFemale != theEvent.UseMaleFemale)
            {
                List<Participant> participants = database.GetParticipants(theEvent.Identifier);
                foreach (Participant part in participants)
                {
                    part.FormatData(theEvent.UseMaleFemale);
                }
                database.UpdateParticipants(participants);
                // Results keep their own copy of each runner's gender, so they're built again below.
            }
            // Every distance is scored the event's way unless it's mixed, which keeps what each distance has.
            if (!theEvent.IsMixed)
            {
                foreach (Distance d in database.GetDistances(theEvent.Identifier).Where(d => d.ScoringType != theEvent.EventType))
                {
                    d.ScoringType = theEvent.EventType;
                    database.UpdateDistance(d);
                }
            }
            bool ageGroupsChanged = oldEvent.CommonAgeGroups != theEvent.CommonAgeGroups;
            if (ageGroupsChanged)
            {
                Log.D("UI.DashboardPage", "Common Age Groups value has changed.");
                // Custom groups are for awards and don't depend on this setting.
                database.RemoveAgeGroups(database.GetAgeGroups(theEvent.Identifier).FindAll(x => Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID != x.DistanceId));
            }
            // People's ages depend on the date.
            if (ageGroupsChanged || oldEvent.Date != theEvent.Date)
            {
                List<Participant> participants = database.GetParticipants(theEvent.Identifier);
                if (ageGroupsChanged)
                {
                    foreach (Participant part in participants)
                    {
                        part.EventSpecific.AgeGroupId = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
                        part.EventSpecific.AgeGroupName = "";
                    }
                }
                database.UpdateParticipants(participants);
            }
            // Anything that changes how results are worked out starts them over.
            if (ageGroupsChanged
                || oldEvent.CommonStartFinish != theEvent.CommonStartFinish
                || oldEvent.RankedBy != theEvent.RankedBy
                || oldEvent.EventType != theEvent.EventType
                || oldEvent.Date != theEvent.Date
                || oldEvent.UseMaleFemale != theEvent.UseMaleFemale)
            {
                Log.D("UI.DashboardPage", "Results need to be recalculated.");
                database.UpdateStart();
                TimingWorker.Recalculate(database, theEvent.Identifier);
                mWindow.NetworkClearResults();
            }
            else
            {
                // Places are only shown and uploaded while Display Placements is on, so the website is brought up to date.
                bool placementsChanged = oldEvent.DisplayPlacements != theEvent.DisplayPlacements;
                if (placementsChanged)
                {
                    Rescore.MarkNotUploaded(theEvent, database);
                }
                // The web pages show these.
                if (placementsChanged || oldEvent.Name != theEvent.Name || oldEvent.YearCode != theEvent.YearCode || oldEvent.TimeZone != theEvent.TimeZone)
                {
                    mWindow.NetworkUpdateResults();
                }
            }
            Log.D("UI.DashboardPage", "Updating view.");
            mWindow.NotifyTimingWorker();
            UpdateView();
            if (theEvent.UploadSpecific && !oldEvent.UploadSpecific)
            {
                AskToRemoveResults(theEvent);
            }
        }
        else
        {
            Log.D("UI.DashboardPage", "Crying.");
        }
    }

    /// <summary>
    /// Asks if the results of distances that were uploaded along with the rest, but aren't one of the ones picked to upload,
    /// should be removed from the website.
    /// </summary>
    private void AskToRemoveResults(Event uploading)
    {
        List<Distance> off = UploadsOff.OnWebsite(uploading, database, database.GetDistances(uploading.Identifier).Where(x => !x.Upload));
        if (off.Count < 1) return;
        DialogBox.AsyncShow(UploadsOff.Question(off), "Remove Them", "Leave Them", async () =>
        {
            try
            {
                List<Distance> kept = await Task.Run(() => UploadsOff.Remove(uploading, database, off));
                if (kept.Count > 0)
                {
                    DialogBox.AsyncShow(UploadsOff.NotRemoved(kept));
                }
            }
            catch (Exception ex)
            {
                Log.E("UI.DashboardPage", $"Error removing results. {ex.Message}");
                DialogBox.AsyncShow("Unable to remove the results from the website.");
            }
        });
    }

    private void ApiPageButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Results API button clicked.");
        mWindow.SwitchPage(() => new ApiPage(mWindow, database));
    }

    private void CancelButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Cancel clicked.");
        UpdateView();
        EditButton.Content = Constants.DashboardLabels.EDIT;
        CancelButton.IsVisible = false;
    }

    private void ApiLinkButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Link/Edit API Event.");
        if (theEvent!.ApiId > 0 && theEvent.ApiEventId != "")
        {
            EditApiWindow editWindow = EditApiWindow.NewWindow(mWindow, database);
            mWindow.AddWindow(editWindow);
            editWindow.ShowDialog((Window)mWindow);
        }
        else
        {
            ApiWindow apiWindow = ApiWindow.NewWindow(mWindow, database);
            mWindow.AddWindow(apiWindow);
            apiWindow.ShowDialog((Window)mWindow);
        }
    }

    private void RunsignupLinkButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Link/Edit Runsignup.");
        if (UI.Runsignup.RunsignupLinkWindow.NewWindow(mWindow, database) is not { } linkWindow) return;
        mWindow.AddWindow(linkWindow);
        linkWindow.ShowDialog((Window)mWindow);
    }

    private void TagTesterButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.DashboardPage", "Tag Tester clicked.");
        ChipReaderWindow crWindow = ChipReaderWindow.NewWindow(mWindow, database);
        mWindow.AddWindow(crWindow);
        crWindow.Show();
    }

    private async void RegistrationButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.MainPages.DashboardPage", "Registration button clicked.");
        RegistrationButton.IsEnabled = false;
        try
        {
            if (mWindow.IsRegistrationRunning())
            {
                mWindow.StopRegistration();
            }
            // Starting can wait a moment for the last one to finish stopping.
            else if (!await Task.Run(mWindow.StartRegistration))
            {
                DialogBox.AsyncShow("Unable to start registration. Another program may be using the port it needs.");
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.MainPages.DashboardPage", $"Error starting or stopping registration. {ex.Message}");
        }
        finally
        {
            RegistrationButton.IsEnabled = true;
            // Show what actually happened, so a start that fails doesn't look like it's running.
            RegistrationButton.Content = mWindow.IsRegistrationRunning() ? "Stop Registration" : "Start Registration";
        }
    }
}
