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
using Avalonia.Platform.Storage;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.IO;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Chronokeep.Constants;

namespace Chronokeep.UI.Export;

public partial class ExportDistanceResults : ChronokeepWindow
{
    private readonly IMainWindow window;
    private readonly IdbInterface database;
    private readonly Event? theEvent;

    private readonly OutputType type;

    private readonly bool noOpen;

    private readonly Dictionary<string, Distance>? distanceDictionary;

    public ExportDistanceResults(IMainWindow window, IdbInterface database, OutputType type = OutputType.Boston)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null || theEvent.Identifier == -1)
        {
            noOpen = true;
            return;
        }
        distanceDictionary = [];
        Log.D("ExportDistanceResults", "Adding distances to combobox.");
        foreach (Distance distance in database.GetDistances(theEvent.Identifier).Where(distance => Constants.Timing.DISTANCE_NO_LINKED_ID == distance.LinkedDistance))
        {
            distanceDictionary[distance.Identifier.ToString()] = distance;
            DistanceBox.Items.Add(new ComboBoxItem()
            {
                Content = distance.Name,
                Tag = distance.Identifier.ToString(),
            });
        }
        this.type = type;
        this.CanResize = false;
        bool supported = false;
        switch (type)
        {
            case OutputType.UltraSignup:
                Title = "Export UltraSignup Results";
                supported = true;
                break;
            case OutputType.RunSignup:
                Title = "Export RunSignup Results";
                supported = true;
                break;
            case OutputType.Abbott:
                Title = "Export AbbottWMM Results";
                break;
            case OutputType.Boston:
            default:
                Title = "Export Boston Results";
                break;
        }
        switch (theEvent.EventType)
        {
            case Constants.Timing.EVENT_TYPE_TIME when !supported:
                DialogBox.AsyncShow("Exporting for a Time based event is not supported.");
                noOpen = true;
                return;
            case Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA when !supported:
                DialogBox.AsyncShow("Exporting for a Backyard Ultra event is not supported.");
                noOpen = true;
                return;
            case Constants.Timing.EVENT_TYPE_MIXED when !supported:
                // Only the distance based distances of a mixed event can be exported this way.
                foreach (ComboBoxItem item in DistanceBox.Items.Cast<ComboBoxItem>().ToList()
                    .Where(item => Constants.Timing.EVENT_TYPE_TIME == theEvent.ScoringType(distanceDictionary[(string)item.Tag!])))
                {
                    DistanceBox.Items.Remove(item);
                    // All only saves the distances listed.
                    distanceDictionary.Remove((string)item.Tag!);
                }
                goto default;
            default:
                switch (DistanceBox.Items.Count)
                {
                    case < 1:
                        DialogBox.AsyncShow("Oops, you don't appear to have any distances set up.");
                        noOpen = true;
                        return;
                    // don't open the window if we've only got one to output
                    case 1:
                    {
                        DistanceBox.SelectedIndex = 0;
                        Distance selected;
                        if (DistanceBox.SelectedItem != null && distanceDictionary.TryGetValue((string)((ComboBoxItem)DistanceBox.SelectedItem).Tag!, out Distance? oDist))
                        {
                            selected = oDist;
                        }
                        else
                        {
                            DialogBox.AsyncShow("Something went wrong with the distance. Exiting.");
                            noOpen = true;
                            return;
                        }
                        switch (type)
                        {
                            case OutputType.Boston:
                                SaveBoston(selected.Name);
                                break;
                            case OutputType.UltraSignup:
                                SaveUltraSignup(selected.Name);
                                break;
                            case OutputType.RunSignup:
                                SaveRunSignup(selected.Name);
                                break;
                            case OutputType.Abbott:
                                SaveAbbot(selected.Name);
                                break;
                            default:
                                DialogBox.AsyncShow("Something went wrong. No known output type specified.");
                                break;
                        }
                        noOpen = true;
                        break;
                    }
                }

                DistanceBox.Items.Insert(0, new ComboBoxItem()
                {
                    Content = "All",
                    Tag = "ALL_DISTANCES",
                });
                break;
        }
    }

    public bool SetupError()
    {
        return noOpen;
    }

    private async void SaveAllBoston()
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType, Utils.ExcelSaveType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} Boston.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string extension = Path.GetExtension(file.Name);
            string fileName = Path.GetFileNameWithoutExtension(file.Name);
            string filePath = file.TryGetLocalPath()!;
            filePath = filePath[..(filePath.Length - fileName.Length - extension.Length)];
            foreach (Distance distance in distanceDictionary!.Values)
            {
                SaveBostonInternal(
                    distance.Name,
                    Path.Combine(filePath, $"{fileName} {distance.Name}{extension}"),
                    extension
                );
            }
            DialogBox.AsyncShow("Files saved.");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving all boston.");
            DialogBox.AsyncShow("Unable to save the files.");
        }
    }

    private async void SaveAllUltraSignup()
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} UltraSignup.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string extension = Path.GetExtension(file.Name);
            string fileName = Path.GetFileNameWithoutExtension(file.Name);
            string filePath = file.TryGetLocalPath()!;
            filePath = filePath[..(filePath.Length - fileName.Length - extension.Length)];
            foreach (Distance distance in distanceDictionary!.Values)
            {
                SaveUltraSignupInternal(
                    distance.Name,
                    Path.Combine(filePath, $"{fileName} {distance.Name}{extension}")
                );
            }
            DialogBox.AsyncShow($"Files saved.{UltraSignupWarning([.. distanceDictionary.Values.Select(d => d.Name)])}");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving all UltraSignup.");
            DialogBox.AsyncShow("Unable to save the files.");
        }
    }

    private async void SaveAllRunSignup()
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} RunSignup.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string extension = Path.GetExtension(file.Name);
            string fileName = Path.GetFileNameWithoutExtension(file.Name);
            string filePath = file.TryGetLocalPath()!;
            filePath = filePath[..(filePath.Length - fileName.Length - extension.Length)];
            foreach (Distance distance in distanceDictionary!.Values)
            {
                SaveRunSignupInternal(
                    distance.Name,
                    Path.Combine(filePath, $"{fileName} {distance.Name}{extension}")
                );
            }
            DialogBox.AsyncShow("Files saved.");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving all RunSignup.");
            DialogBox.AsyncShow("Unable to save the files.");
        }
    }

    private async void SaveAbbot(string distance)
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType, Utils.ExcelSaveType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} {distance} AbbotWMM.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            SaveAbbotInternal(distance, file.TryGetLocalPath()!, Path.GetExtension(file.Name));
            DialogBox.AsyncShow("File saved.");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving abbot.");
            DialogBox.AsyncShow("Unable to save the file.");
        }
    }
    /// <summary>
    /// The one-letter gender every one of these exports (RunSignup, UltraSignup, Boston, Abbott WMM) uses:
    /// M, F or X. Events can label genders Man/Woman or Male/Female, so both map; a woman is always F,
    /// never W. Anything else, such as Not Specified, is left blank.
    /// </summary>
    internal static string GenderCode(string gender)
    {
        if (gender.Equals("Man", StringComparison.OrdinalIgnoreCase) || gender.Equals("Male", StringComparison.OrdinalIgnoreCase))
        {
            return "M";
        }
        if (gender.Equals("Woman", StringComparison.OrdinalIgnoreCase) || gender.Equals("Female", StringComparison.OrdinalIgnoreCase))
        {
            return "F";
        }
        return gender.Equals("Non-Binary", StringComparison.OrdinalIgnoreCase) ? "X" : "";
    }

    internal void SaveAbbotInternal(string distance, string fileName, string extension)
    {
        string[] headers =
        [
            "name_prefix",  // leave empty
            "name_suffix",  // leave empty
            "first_name",
            "last_name",
            "email",        // leave empty
            "start_num",    // bib
            "date_of_birth",// DD/MM/YYYY or MM/DD/YYYY
            "nationality",  // IOC Code, ISO-3 CODE or IAAF Code
            "gender",       // M, F or X
            "finish_time",  // Chip time
            "place",        // overall
            "place_no_sex"  // gender place
        ];
        List<object[]> data = [];
        List<Participant> participants = database.GetParticipants(theEvent!.Identifier);
        Dictionary<string, Participant> participantDictionary = [];
        // Someone removed may still hold a bib given to someone else, so the person in the race is put in last.
        foreach (Participant person in participants.OrderByDescending(x => x.EventSpecific.IsRemoved))
        {
            participantDictionary[person.Bib] = person;
        }
        List<TimeResult> results = GetResults();
        foreach (TimeResult result in results)
        {
            if (Constants.Timing.SEGMENT_FINISH != result.SegmentId ||
                !participantDictionary.TryGetValue(result.Bib, out Participant? oPart) ||
                (result.DistanceName != distance) || result.Time.Length <= 4) continue;
            string country = oPart.Country;
            if (country.Length != 3)
            {
                if (country.Equals("ca", StringComparison.OrdinalIgnoreCase) || country.Equals("canada", StringComparison.OrdinalIgnoreCase))
                {
                    country = "CAN";
                }
                else if (country.Equals("ae", StringComparison.OrdinalIgnoreCase))
                {
                    country = "ARE";
                }
                else if (country.Equals("au", StringComparison.OrdinalIgnoreCase))
                {
                    country = "AUS";
                }
                else if (country.Equals("br", StringComparison.OrdinalIgnoreCase))
                {
                    country = "BRA";
                }
                else if (country.Equals("United States of America", StringComparison.OrdinalIgnoreCase))
                {
                    country = "USA";
                }
                else if (country.Equals("cr", StringComparison.OrdinalIgnoreCase))
                {
                    country = "CRI";
                }
                else if (country.Equals("cw", StringComparison.OrdinalIgnoreCase))
                {
                    country = "CUW";
                }
                else if (country.Equals("ch", StringComparison.OrdinalIgnoreCase))
                {
                    country = "CHE";
                }
                else if (country.Equals("de", StringComparison.OrdinalIgnoreCase))
                {
                    country = "DEU";
                }
                else if (country.Equals("do", StringComparison.OrdinalIgnoreCase))
                {
                    country = "DOM";
                }
                else if (country.Equals("es", StringComparison.OrdinalIgnoreCase))
                {
                    country = "ESP";
                }
                else if (country.Equals("gb", StringComparison.OrdinalIgnoreCase))
                {
                    country = "GBR";
                }
                else if (country.Equals("hn", StringComparison.OrdinalIgnoreCase))
                {
                    country = "HND";
                }
                else if (country.Equals("ie", StringComparison.OrdinalIgnoreCase))
                {
                    country = "IRL";
                }
                else if (country.Equals("jp", StringComparison.OrdinalIgnoreCase))
                {
                    country = "JPN";
                }
                else if (country.Equals("lv", StringComparison.OrdinalIgnoreCase))
                {
                    country = "LVA";
                }
                else if (country.Equals("mx", StringComparison.OrdinalIgnoreCase))
                {
                    country = "MEX";
                }
                else if (country.Equals("nl", StringComparison.OrdinalIgnoreCase))
                {
                    country = "NLD";
                }
                else if (country.Equals("nz", StringComparison.OrdinalIgnoreCase))
                {
                    country = "NZL";
                }
                else if (country.Equals("ru", StringComparison.OrdinalIgnoreCase))
                {
                    country = "RUS";
                }
                else if (country.Equals("tw", StringComparison.OrdinalIgnoreCase))
                {
                    country = "TWN";
                }
                else if (country.Equals("um", StringComparison.OrdinalIgnoreCase))
                {
                    country = "UMI";
                }
                else if (country.Equals("za", StringComparison.OrdinalIgnoreCase))
                {
                    country = "ZAF";
                }
                else
                {
                    country = "";
                }
            }
            data.Add(
            [
                "",
                "",
                result.First,   // first_name
                result.Last,    // last_name
                "",
                result.Bib,
                Birthdates.ToMonthDayYear(oPart.Birthdate),
                country,
                GenderCode(result.Gender),
                result.ChipTime[..(result.ChipTime.Length > 4 ? result.ChipTime.Length -4 : 0)],
                result.PlaceStr,
                result.GenderPlaceStr
            ]);
        }
        IDataExporter exporter;
        Log.D("UI.Export.ExportDistanceResults", $"Extension is '{extension}'");
        if (extension.Contains("xls", StringComparison.OrdinalIgnoreCase))
        {
            exporter = new ExcelExporter();
        }
        else
        {
            exporter = new CsvExporter();
        }
        exporter.SetData(headers, data);
        exporter.ExportData(fileName);
    }

    private async void SaveBoston(string distance)
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType, Utils.ExcelSaveType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} {distance} Boston.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            SaveBostonInternal(distance, file.TryGetLocalPath()!, Path.GetExtension(file.Name));
            DialogBox.AsyncShow("File saved.");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving boston.");
            DialogBox.AsyncShow("Unable to save the file.");
        }
    }

    internal void SaveBostonInternal(string distance, string fileName, string extension)
    {
        Distance? dist = database.GetDistances(theEvent!.Identifier).FirstOrDefault(d => d.Name == distance);
        List<string> headers =
        [
            theEvent.Name,         // event name
                "", "", "", "", "", "", "", "", ""
        ];
        List<Segment> segments = database.GetSegments(theEvent.Identifier);
        segments.RemoveAll(x => dist == null || x.DistanceId != dist.Identifier);
        segments.Sort((a, b) => a.CumulativeDistance.CompareTo(b.CumulativeDistance));
        for (int i = 0; i < segments.Count; i++)
        {
            headers.Add("");
        }
        List<object[]> data = [];
        List<string> tmp =
        [
            EventDates.ToMonthDayYear(theEvent.Date), // event date, as MM/dd/yyyy like the birthdates
            "", "", "", "", "", "", "", "", ""
        ];
        for (int i = 0; i < segments.Count; i++)
        {
            tmp.Add("");
        }
        data.Add([.. tmp]);
        tmp =
        [
            "INSERT EVENT CERTIFICATION HERE",         // event certification number
            "", "", "", "", "", "", "", "", ""
        ];
        for (int i = 0; i < segments.Count; i++)
        {
            tmp.Add("");
        }
        data.Add([.. tmp]);
        // actual header
        tmp =
        [
            "Last Name",
            "First Name",
            "City",
            "State/Province",
            "Gender",
            "Date of Birth",
            "Age",
            "Clock Time",
            "Chip/Net Time",
            "Wheelchair"
        ];
        // Get segments for header.
        foreach (Segment seg in segments)
        {
            Log.D("UI.Export.ExportDistanceResults", $"Segment:  {seg.Name}");
            tmp.Add($"{seg.CumulativeDistance} {Distances.DistanceString(seg.DistanceUnit)}");
        }
        data.Add([.. tmp]);
        List<Participant> participants = database.GetParticipants(theEvent.Identifier);
        Dictionary<string, Participant> participantDictionary = [];
        // Someone removed may still hold a bib given to someone else, so the person in the race is put in last.
        foreach (Participant person in participants.OrderByDescending(x => x.EventSpecific.IsRemoved))
        {
            participantDictionary[person.Bib] = person;
        }
        Dictionary<(string, int), TimeResult> segmentResults = [];
        List<TimeResult> results = GetResults();
        foreach (TimeResult result in results)
        {
            segmentResults[(result.Bib, result.SegmentId)] = result;
        }
        foreach (TimeResult result in results)
        {
            if (Constants.Timing.SEGMENT_FINISH != result.SegmentId ||
                !participantDictionary.TryGetValue(result.Bib, out Participant? tPart) ||
                (result.DistanceName != distance) || result.Time.Length <= 4) continue;
            List<string> values =
            [
                result.Last,
                result.First,
                tPart.City,
                tPart.State,
                GenderCode(result.Gender),
                Birthdates.ToMonthDayYear(tPart.Birthdate),
                result.Age(theEvent.Date).ToString(),
                result.Time[..(result.Time.Length > 4 ? result.Time.Length - 4 : 0)],
                result.ChipTime[..(result.ChipTime.Length > 4 ? result.ChipTime.Length -4 : 0)],
                ""
            ];
            values.AddRange(segments.Select(seg => segmentResults.TryGetValue((result.Bib, seg.Identifier), out TimeResult? res)
                ? res.ChipTime[..(res.ChipTime.Length > 4 ? res.ChipTime.Length - 4 : 0)]
                : ""));
            data.Add([.. values]);
        }
        IDataExporter exporter;
        Log.D("UI.Export.ExportDistanceResults", $"Extension is '{extension}'");
        if (extension.Contains("xls", StringComparison.OrdinalIgnoreCase))
        {
            exporter = new ExcelExporter();
        }
        else
        {
            exporter = new CsvExporter();
        }
        exporter.SetData([.. headers], data);
        exporter.ExportData(fileName);
    }

    private async void SaveUltraSignup(string distance)
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} {distance} UltraSignup.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string filename = file.TryGetLocalPath()!;
            filename = CsvFileName(filename);
            SaveUltraSignupInternal(distance, filename);
            DialogBox.AsyncShow($"File saved.{UltraSignupWarning([distance])}");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving UltraSignup.");
            DialogBox.AsyncShow("Unable to save the file.");
        }
    }

    private async void SaveRunSignup(string distance)
    {
        try
        {
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel == null) return;
            IStorageFolder? startingFolder;
            try
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(database.GetAppSetting(Settings.DEFAULT_EXPORT_DIR)!.Value));
            }
            catch
            {
                startingFolder = null;
            }
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                FileTypeChoices = [Utils.CsvType],
                SuggestedFileName = $"{theEvent!.YearCode} {theEvent.Name} {distance} RunSignup.csv",
                SuggestedStartLocation = startingFolder,
            });
            if (file is null) return;
            string filename = file.TryGetLocalPath()!;
            filename = CsvFileName(filename);
            SaveRunSignupInternal(distance, filename);
            DialogBox.AsyncShow("File saved.");
        }
        catch (Exception)
        {
            Log.D("ExportDistanceResults", "Error saving RunSignup.");
            DialogBox.AsyncShow("Unable to save the file.");
        }
    }

    /// <summary>
    /// Makes sure a file name ends with .csv. Any other dots in the path are left alone.
    /// </summary>
    /// <param name="fileName">The file picked in the save window.</param>
    /// <returns>The file name ending with .csv.</returns>
    internal static string CsvFileName(string fileName)
    {
        string output = fileName;
        if (!output.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            output = $"{output}.csv";
        }
        return output;
    }

    /// <summary>
    /// If the distance is one where people are ranked by how many laps they complete.
    /// </summary>
    private bool IsLapDistance(string distance)
    {
        Distance? found = distanceDictionary?.Values.FirstOrDefault(d => d.Name == distance);
        return theEvent!.ScoringType(found) is Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA or Constants.Timing.EVENT_TYPE_TIME;
    }

    /// <summary>
    /// Gets every result except those of people removed from registration. Results only find out that someone was removed
    /// when they're scored again, so this checks the people.
    /// </summary>
    internal static List<TimeResult> GetResults(IdbInterface database, int eventId)
    {
        HashSet<int> removed = [.. database.GetParticipants(eventId).Where(x => x.EventSpecific.IsRemoved).Select(x => x.EventSpecific.Identifier)];
        return [.. database.GetTimingResults(eventId).Where(x => !removed.Contains(x.EventSpecificId))];
    }

    private List<TimeResult> GetResults() => GetResults(database, theEvent!.Identifier);

    private List<LapResult> GetLapResults(string distance)
    {
        List<LapResult> output = [];
        Distance? lapDistance = database.GetDistances(theEvent!.Identifier).FirstOrDefault(d => distance == d.Name);
        if (lapDistance != null)
        {
            output = LapResult.GetResults(theEvent, lapDistance, database.GetParticipants(theEvent.Identifier), database.GetTimingResults(theEvent.Identifier));
        }
        return output;
    }

    /// <summary>
    /// Describes anything in the exported files that UltraSignup won't accept.
    /// </summary>
    /// <param name="distances">The names of the distances that were exported.</param>
    /// <returns>A message to add to the end of another, or nothing if there are no problems.</returns>
    internal string UltraSignupWarning(List<string> distances)
    {
        string output = "";
        HashSet<string> people = [];
        bool noLength = false;
        // UltraSignup refuses the whole file for an empty gender, or an age that's empty, 0 or 1.
        bool Refused(string gender, string ageString) =>
            GenderCode(gender).Length < 1 || !int.TryParse(ageString, out int age) || age < 2;
        List<string> lapDistances = distances.FindAll(IsLapDistance);
        {
            foreach (LapResult result in lapDistances.SelectMany(GetLapResults))
            {
                noLength = noLength || (result.Laps > 0 && result.Covered <= 0);
                if (Refused(result.Person.Gender, result.Person.Age(theEvent!.Date)))
                {
                    people.Add(result.Person.Bib);
                }
            }
        }
        {
            foreach (TimeResult result in GetResults()
                .Where(x => x.Finish && distances.Contains(x.DistanceName) && !lapDistances.Contains(x.DistanceName)
                    && Constants.Timing.EVENTSPECIFIC_UNKNOWN != x.EventSpecificId
                    && Constants.Timing.TIMERESULT_DUMMYPERSON != x.EventSpecificId))
            {
                if (Refused(result.Gender, result.Age(theEvent!.Date).ToString()))
                {
                    people.Add(result.Bib);
                }
            }
        }
        if (noLength)
        {
            output += "\n\nThe length of a lap isn't set on the Distances page, so every distance is 0.";
        }
        if (people.Count > 0)
        {
            output += $"\n\nUltraSignup won't accept the file until everyone has a gender and an age. Check these bibs: {string.Join(", ", people)}";
        }
        return output;
    }

    /// <summary>
    /// Saves a time based event or backyard ultra for UltraSignup. Their format only allows the columns here, and
    /// numbers for the distance and time. Non-finishers have 0 for both, along with their place.
    /// </summary>
    private void SaveUltraSignupLaps(string distance, string fileName)
    {
        string[] headers =
        [
            "place",
            "distance",
            "distance_time",
            "first",
            "last",
            "gender",
            "age",
            "dob",
            "bib",
            "city",
            "state",
            "status"
        ];
        List<object[]> data = [];
        foreach (LapResult result in GetLapResults(distance))
        {
            // 1 = Finished, 2 = DNF, 3 = DNS, 4 = Unofficial Finish
            int status = 1;
            if (result.DidNotStart)
            {
                status = 3;
            }
            else if (0 == result.Laps)
            {
                status = 2;
            }
            else if (result.Unofficial)
            {
                status = 4;
            }
            data.Add(
            [
                result.Place,
                result.CoveredString,
                result.RankedTime,
                result.Person.FirstName,
                result.Person.LastName,
                GenderCode(result.Person.Gender),
                result.Person.Age(theEvent!.Date),
                Birthdates.ToMonthDayYear(result.Person.Birthdate),
                result.Person.Bib,
                result.Person.City,
                result.Person.State,
                status
            ]);
        }
        CsvExporter exporter = new();
        exporter.SetData(headers, data);
        exporter.ExportData(fileName);
    }

    /// <summary>
    /// Saves a time based event or backyard ultra for RunSignup. Laps and distance aren't RunSignup's own columns
    /// so they're added using the import heading. The pace is included so RunSignup doesn't work out its own
    /// from the length of the event.
    /// </summary>
    private void SaveRunSignupLaps(string distance, string fileName)
    {
        string[] headers =
        [
            "place",
            "clock time",
            "chip time",
            "first",
            "last",
            "gender",
            "age",
            "bib",
            "city",
            "state",
            "laps",
            "distance",
            "avg pace"
        ];
        List<object[]> data = [];
        foreach (LapResult result in GetLapResults(distance))
        {
            string noLaps = result.DidNotStart ? "DNS" : "DNF";
            data.Add(
            [
                result.Place > 0 ? result.Place.ToString() : "",
                result.LastLap?.Time ?? noLaps,
                result.LastLap?.ChipTime ?? noLaps,
                result.Person.FirstName,
                result.Person.LastName,
                GenderCode(result.Person.Gender),
                result.Person.Age(theEvent!.Date),
                result.Person.Bib,
                result.Person.City,
                result.Person.State,
                result.Laps,
                result.Laps > 0 && result.Covered <= 0 ? "" : result.CoveredString,
                result.Pace
            ]);
        }
        CsvExporter exporter = new();
        exporter.SetData(headers, data);
        exporter.ExportData(fileName);
    }

    internal void SaveUltraSignupInternal(string distance, string fileName)
    {
        if (IsLapDistance(distance))
        {
            SaveUltraSignupLaps(distance, fileName);
            return;
        }
        string[] headers =
        [
            "place",
                "time",
                "first",
                "last",
                "gender",
                "age",
                "dob",
                "bib",
                "city",
                "state",
                "status"
        ];
        Dictionary<string, Participant> participantDictionary = [];
        // Someone removed may still hold a bib given to someone else, so the person in the race is put in last.
        foreach (Participant person in database.GetParticipants(theEvent!.Identifier).OrderByDescending(x => x.EventSpecific.IsRemoved))
        {
            participantDictionary[person.Bib] = person;
        }
        List<object[]> data = [];
        List<TimeResult> results = GetResults();
        foreach (TimeResult result in results)
        {
            if (Constants.Timing.SEGMENT_FINISH != result.SegmentId ||
                !participantDictionary.TryGetValue(result.Bib, out Participant? yPart) ||
                (result.DistanceName != distance)) continue;
            // 1 = Finished, 2 = DNF, 3 = DNS, 4 = Unofficial Finish
            // Only numbers and times are allowed for the place and time, so they're 0 without a finish.
            int status = 1;
            string place = result.Place > 0 ? result.Place.ToString() : "0";
            string time = result.ChipTime;
            if (Constants.Timing.TIMERESULT_STATUS_DNF == result.Status)
            {
                status = 2;
                place = "0";
                time = "0";
            }
            else if (Constants.Timing.TIMERESULT_STATUS_DNS == result.Status)
            {
                status = 3;
                place = "0";
                time = "0";
            }
            else if (Constants.Timing.DISTANCE_TYPE_UNOFFICIAL == result.Type)
            {
                status = 4;
            }
            object[] newLine =
            [
                place,
                time,
                result.First,
                result.Last,
                GenderCode(result.Gender),
                result.Age(theEvent.Date),
                Birthdates.ToMonthDayYear(yPart.Birthdate),
                result.Bib,
                yPart.City,
                yPart.State,
                status
            ];
            data.Add(newLine);
        }
        CsvExporter exporter = new();
        exporter.SetData(headers, data);
        exporter.ExportData(fileName);
    }

    internal void SaveRunSignupInternal(string distance, string fileName)
    {
        if (IsLapDistance(distance))
        {
            SaveRunSignupLaps(distance, fileName);
            return;
        }
        string[] headers =
        [
            "place",
            "clock time",
            "chip time",
            "first",
            "last",
            "gender",
            "age",
            "bib",
            "city",
            "state"
        ];
        Dictionary<string, Participant> participantDictionary = [];
        // Someone removed may still hold a bib given to someone else, so the person in the race is put in last.
        foreach (Participant person in database.GetParticipants(theEvent!.Identifier).OrderByDescending(x => x.EventSpecific.IsRemoved))
        {
            participantDictionary[person.Bib] = person;
        }
        List<object[]> data = [];
        foreach (TimeResult result in GetResults())
        {
            if (Constants.Timing.SEGMENT_FINISH == result.SegmentId && participantDictionary.TryGetValue(result.Bib, out Participant? zPart) && (result.DistanceName == distance))
            {
                data.Add(
                [
                    result.Place > 0 ? result.Place.ToString() : "",
                        result.Time,
                        result.ChipTime,
                        result.First,
                        result.Last,
                        GenderCode(result.Gender),
                        result.Age(theEvent.Date),
                        result.Bib,
                        zPart.City,
                        zPart.State,
                    ]);
            }
        }

        CsvExporter exporter = new();
        exporter.SetData(headers, data);
        exporter.ExportData(fileName);
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
    }

    private void Done_Click(object? sender, RoutedEventArgs e)
    {
        if (DistanceBox.SelectedItem == null)
        {
            DialogBox.AsyncShow("Please pick a distance to export.");
            return;
        }
        // Check if that distance is known.
        if (distanceDictionary!.TryGetValue((string)((ComboBoxItem)DistanceBox.SelectedItem).Tag!, out Distance? tDist))
        {
            switch (type)
            {
                case OutputType.Boston:
                    SaveBoston(tDist.Name);
                    break;
                case OutputType.UltraSignup:
                    SaveUltraSignup(tDist.Name);
                    break;
                case OutputType.RunSignup:
                    SaveRunSignup(tDist.Name);
                    break;
                case OutputType.Abbott:
                    SaveAbbot(tDist.Name);
                    break;
                default:
                    DialogBox.AsyncShow("Something went wrong. No known output type specified.");
                    break;
            }
        }
        // Check if they've told us to save all distances.
        else if ((string)((ComboBoxItem)DistanceBox.SelectedItem).Tag! == "ALL_DISTANCES")
        {
            switch (type)
            {
                case OutputType.Boston:
                    SaveAllBoston();
                    break;
                case OutputType.UltraSignup:
                    SaveAllUltraSignup();
                    break;
                case OutputType.RunSignup:
                    SaveAllRunSignup();
                    break;
                case OutputType.Abbott:
                    DialogBox.AsyncShow("Exporting all for Abbott is not supported.");
                    return;
                default:
                    DialogBox.AsyncShow("Something went wrong. No known output type specified.");
                    break;
            }
        }
        else
        {
            DialogBox.AsyncShow("Something went wrong with the distance. Exiting.");
        }
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Export.ExportDistanceResults", "Cancel clicked.");
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
public enum OutputType
{
    Boston,
    UltraSignup,
    RunSignup,
    Abbott
}
