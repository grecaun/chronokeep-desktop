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
using Chronokeep.Timing;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Chronokeep.UI.Export;

public partial class ExportResults : ChronokeepWindow
{
    private readonly IMainWindow window;
    private readonly IdbInterface database;
    private readonly Event? theEvent;

    private readonly bool noOpen;

    private readonly List<string> commonHeaders =
    [
        "Place", "Age Group Place", "Gender Place",
            "Bib", "Distance", "Status", "First", "Last", "Birthday",
            "Age", "Gender", "Start", "Street", "Apartment",
            "City", "State", "Zip", "Country", "Mobile", "Email", "Parent", "Comments",
            "Other", "Owes", "Emergency Contact Name", "Emergency Contact Phone",
            "Anonymous", "Apparel", "Division"
    ];
    private readonly List<string> distanceHeaders =
    [
        "Clock Finish", "Chip Finish"
    ];
    private readonly List<string> timeHeaders =
    [
        "Laps Completed", "Elapsed Time (Clock)", "Elapsed Time (Chip)"
    ];

    public ExportResults(IMainWindow window, IdbInterface database)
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
        // Check if we're distance based or time based. A mixed event has both.
        bool byDistance = theEvent.Scores(Constants.Timing.EVENT_TYPE_DISTANCE);
        if (byDistance)
        {
            commonHeaders.InsertRange(10, distanceHeaders);
            // Get the maximum number of segments.
            // if greater than 0, add (SEGMENT 1...X GUN TIME, SEGMENT 1...X
            // CHIP TIME and SEGMENT 1...X NAME) to the list of common headers
            // Each time through a loop has its own columns.
            int maxNumSegments1 = Course(theEvent).Values.Select(x => x.Count).DefaultIfEmpty(0).Max();
            if (maxNumSegments1 > 0)
            {
                // Go backwards so we don't have to recalculate where the insert is each lap
                for (int i = maxNumSegments1; i > 0; i--)
                {
                    commonHeaders.Insert(10, $"Segment {i} Chip Time");
                    commonHeaders.Insert(10, $"Segment {i} Clock Time");
                }
                // then do it again so we can add to the end in the right order
                for (int i = 1; i <= maxNumSegments1; i++)
                {
                    commonHeaders.Add($"Segment {i} Name");
                }
            }
        }
        if (!byDistance || theEvent.IsMixed) // Time based
        {
            commonHeaders.InsertRange(10, timeHeaders);
            // Remove "Chip Finish" and "Clock Finish" from the headers list.
            if (!byDistance)
            {
                commonHeaders.Remove("Chip Finish");
                commonHeaders.Remove("");
            }
            // Get the maximum number of laps a person completed.
            // if greater than 0, add LAP 1...X to the list of common headers
            int maxNumSegments1 = database.GetSegmentTimes(theEvent.Identifier, Constants.Timing.SEGMENT_FINISH).Select(result => GetLap(theEvent, result)).Prepend(0).Max();
            for (int i = maxNumSegments1; i > 0; i--)
            {
                commonHeaders.Insert(10, $"Lap {i}");
            }
        }
        foreach (string name in commonHeaders)
        {
            HeadersList.Items.Add(new Parts.HeaderPart(name));
        }
    }

    public bool SetupError()
    {
        return noOpen;
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
    }

    private async void Done_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.Export.ExportResults", "Done clicked.");
            List<string> headersToOutput = [];
            headersToOutput.AddRange(from headerBox in HeadersList.Items.Cast<Parts.HeaderPart>() where headerBox.Include.IsChecked == true select headerBox.NameValue);
            TopLevel? topLevel = GetTopLevel(this);
            if (topLevel != null)
            {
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
                    FileTypeChoices = [Utils.CsvType, Utils.ExcelSaveType],
                    SuggestedFileName = Utils.SafeFileName($"{theEvent!.YearCode} {theEvent.Name} Results.csv"),
                    SuggestedStartLocation = startingFolder,
                });
                if (file is not null)
                {
                    try
                    {
                        WriteResults(headersToOutput, file.TryGetLocalPath()!);
                        DialogBox.AsyncShow("File saved.");
                    }
                    catch (Exception ex)
                    {
                        Log.E("UI.Export.ExportResults.Error", ex.ToString());
                        DialogBox.AsyncShow("Error saving file.");
                        return;
                    }
                }
            }
            Close();
        }
        catch (Exception)
        {
            Log.D("UI.Export.ExportResults", "Error finishing export.");
        }
    }

    // Unknown runners share an event specific id, so they're told apart by their bib.
    private static (int, string) ResultKey(int eventSpecificId, string bib) =>
        (eventSpecificId, Constants.Timing.TIMERESULT_DUMMYPERSON == eventSpecificId ? bib : "");

    // How someone is scored, from their results. Everyone else is scored the way the event scores people it doesn't know.
    private static int ScoringType(Event theEvent, Dictionary<(int, string), List<TimeResult>> resultDictionary, (int, string) key)
        => resultDictionary.TryGetValue(key, out List<TimeResult>? scored) && scored.Count > 0 ? theEvent.ResultScoringType(scored[0]) : theEvent.ScoringType(null);

    // Each distance's points on the course, with each time through a loop written out.
    private Dictionary<int, List<Segment>> Course(Event theEvent) =>
        CourseLayout.Course(theEvent, database.GetSegments(theEvent.Identifier), database.GetDistances(theEvent.Identifier));

    // The lap a result is the finish of, or 0 if it didn't finish one. Each loop of a backyard ultra has two
    // occurrences, an even one for its start and an odd one for its finish. DNF and DNS aren't laps.
    private static int GetLap(Event theEvent, TimeResult result)
    {
        int output = 0;
        if (result.Finish && !result.IsDnf() && !result.IsDns())
        {
            output = result.Lap;
            if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType)
            {
                output = result.Occurrence % 2 == 1 ? (result.Occurrence + 1) / 2 : 0;
            }
        }
        return output;
    }

    /// <summary>
    /// How long a lap took. Loops of a backyard ultra don't have lap times, so theirs is what the loop added to the time
    /// they've spent running.
    /// </summary>
    /// <param name="theEvent">The event.</param>
    /// <param name="result">The finish of the lap.</param>
    /// <param name="previous">The finish of the lap they completed before it, or null if it's their first.</param>
    /// <returns>The time of the lap.</returns>
    private static string LapTime(Event theEvent, TimeResult result, TimeResult? previous)
    {
        string output = result.LapTime;
        if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType)
        {
            long milliseconds = (result.ChipSeconds * 1000) + result.ChipMilliseconds;
            if (previous != null)
            {
                milliseconds -= (previous.ChipSeconds * 1000) + previous.ChipMilliseconds;
            }
            output = Constants.Timing.ToTime(milliseconds / 1000, (int)(milliseconds % 1000));
        }
        return output;
    }

    /// <summary>
    /// Writes the chosen columns for every participant who wasn't removed from registration, and
    /// for every bib with results that isn't a participant, to <paramref name="path"/>: Excel for .xls/.xlsx, CSV otherwise.
    /// </summary>
    internal void WriteResults(List<string> headersToOutput, string path)
    {
        Event theEvent = this.theEvent!;
        Dictionary<string, int> headerIndex = [];
        List<Participant> participants = database.GetParticipants(theEvent.Identifier);
        List<TimeResult> results = ExportDistanceResults.GetResults(database, theEvent.Identifier);
        // People removed from registration are left out.
        participants.RemoveAll(x => x.EventSpecific.IsRemoved);
        //results.RemoveAll(x => x.EventSpecificId == Constants.Timing.TIMERESULT_DUMMYPERSON);
        results.Sort(TimeResult.CompareBySystemTime);
        // People are told apart by their entry, since more than one can be without a bib. Unknown runners only have a bib.
        Dictionary<(int, string), List<TimeResult>> resultDictionary = [];
        List<string> unknownBibs = [];
        // (Key, Lap) - for Time Based Race exporting. The start is lap 0.
        Dictionary<((int, string), int), TimeResult> lapResultDictionary = [];
        int maxLaps = 0;
        foreach (TimeResult result in results)
        {
            (int, string) key = ResultKey(result.EventSpecificId, result.Bib);
            if (!resultDictionary.TryGetValue(key, out List<TimeResult>? value))
            {
                value = [];
                resultDictionary[key] = value;
                if (Constants.Timing.TIMERESULT_DUMMYPERSON == result.EventSpecificId)
                {
                    unknownBibs.Add(result.Bib);
                }
            }
            value.Add(result);
            if (Constants.Timing.SEGMENT_START == result.SegmentId && 0 == result.Occurrence)
            {
                lapResultDictionary[(key, 0)] = result;
            }
            int lap = GetLap(theEvent, result);
            if (lap > 0)
            {
                lapResultDictionary[(key, lap)] = result;
                maxLaps = lap > maxLaps ? lap : maxLaps;
            }
        }
        string[] headers = new string[headersToOutput.Count];
        foreach (string header in headersToOutput)
        {
            headerIndex[header] = headersToOutput.IndexOf(header);
            headers[headerIndex[header]] = header;
        }
        List<object[]> data = [];
        Dictionary<int, List<Segment>> distanceSegmentDict = Course(theEvent);
        // By segment and time through its loop (0 when it isn't in one).
        Dictionary<(int, int), int> segmentNumberDict = [];
        foreach (List<Segment> segments in distanceSegmentDict.Values)
        {
            // Compared in meters, since segments can have different units.
            segments.Sort((a, b) =>
                // ReSharper disable once CompareOfFloatsByEqualityOperator
                a.CumulativeMeters == b.CumulativeMeters ? a.Occurrence.CompareTo(b.Occurrence) : a.CumulativeMeters.CompareTo(b.CumulativeMeters)
            );
            int count = 1;
            foreach (Segment segment in segments)
            {
                segmentNumberDict[(segment.Identifier, segment.LoopNumber)] = count;
                count += 1;
            }
        }
        // Output all known participants
        foreach (Participant participant in participants)
        {
            (int, string) partKey = ResultKey(participant.EventSpecific.Identifier, participant.Bib);
            object[] line = new object[headersToOutput.Count];
            if (headerIndex.TryGetValue("Bib", out int bibIx))
            {
                line[bibIx] = participant.Bib;
            }
            if (headerIndex.TryGetValue("Distance", out int distIx))
            {
                line[distIx] = participant.Distance;
            }
            if (headerIndex.TryGetValue("Status", out int statIx))
            {
                line[statIx] = participant.EventSpecific.StatusStr;
            }
            if (headerIndex.TryGetValue("First", out int firstIx))
            {
                line[firstIx] = participant.FirstName;
            }
            if (headerIndex.TryGetValue("Last", out int lastIx))
            {
                line[lastIx] = participant.LastName;
            }
            if (headerIndex.TryGetValue("Birthday", out int bdayIx))
            {
                line[bdayIx] = participant.Birthdate;
            }
            if (headerIndex.TryGetValue("Age", out int agIx))
            {
                line[agIx] = participant.Age(theEvent.Date);
            }
            if (headerIndex.TryGetValue("Gender", out int gndIx))
            {
                line[gndIx] = participant.Gender;
            }
            if (headerIndex.TryGetValue("Street", out int streetIx))
            {
                line[streetIx] = participant.Street;
            }
            if (headerIndex.TryGetValue("Apartment", out int apartmentIx))
            {
                line[apartmentIx] = participant.Street2;
            }
            if (headerIndex.TryGetValue("City", out int cityIx))
            {
                line[cityIx] = participant.City;
            }
            if (headerIndex.TryGetValue("State", out int stateIx))
            {
                line[stateIx] = participant.State;
            }
            if (headerIndex.TryGetValue("Zip", out int zipIx))
            {
                line[zipIx] = participant.Zip;
            }
            if (headerIndex.TryGetValue("Country", out int countryIx))
            {
                line[countryIx] = participant.Country;
            }
            if (headerIndex.TryGetValue("Mobile", out int mobileIx))
            {
                line[mobileIx] = participant.Mobile;
            }
            if (headerIndex.TryGetValue("Email", out int emailIx))
            {
                line[emailIx] = participant.Email;
            }
            if (headerIndex.TryGetValue("Parent", out int parentIx))
            {
                line[parentIx] = participant.Parent;
            }
            if (headerIndex.TryGetValue("Comments", out int commentsIx))
            {
                line[commentsIx] = participant.Comments;
            }
            if (headerIndex.TryGetValue("Other", out int otherIx))
            {
                line[otherIx] = participant.Other;
            }
            if (headerIndex.TryGetValue("Owes", out int owesIx))
            {
                line[owesIx] = participant.Owes;
            }
            if (headerIndex.TryGetValue("Emergency Contact Name", out int emergencyNameIx))
            {
                line[emergencyNameIx] = participant.EcName;
            }
            if (headerIndex.TryGetValue("Emergency Contact Phone", out int emergencyPhoneIx))
            {
                line[emergencyPhoneIx] = participant.EcPhone;
            }
            if (headerIndex.TryGetValue("Anonymous", out int anonymousIx))
            {
                line[anonymousIx] = participant.PrettyAnonymous;
            }
            if (headerIndex.TryGetValue("Apparel", out int apparelIx))
            {
                line[apparelIx] = participant.EventSpecific.Apparel;
            }
            if (headerIndex.TryGetValue("Division", out int divIx))
            {
                line[divIx] = participant.EventSpecific.Division;
            }
            if (Constants.Timing.EVENT_TYPE_DISTANCE == ScoringType(theEvent, resultDictionary, partKey))
            {
                if (resultDictionary.TryGetValue(partKey, out List<TimeResult>? oResList))
                {
                    int segmentNum = 1;
                    foreach (TimeResult result in oResList)
                    {
                        switch (result.SegmentId)
                        {
                            case Constants.Timing.SEGMENT_START:
                            {
                                if (headerIndex.TryGetValue("Start", out int startIx))
                                {
                                    line[startIx] = result.Time;
                                }

                                break;
                            }
                            case Constants.Timing.SEGMENT_FINISH:
                            {
                                if (headerIndex.TryGetValue("Place", out int placeIx))
                                {
                                    line[placeIx] = result.Place == -1 ? "" : result.Place;
                                }
                                if (headerIndex.TryGetValue("Age Group Place", out int agPlIx))
                                {
                                    line[agPlIx] = result.AgePlace == -1 ? "" : result.AgePlace;
                                }
                                if (headerIndex.TryGetValue("Gender Place", out int gndPlIx))
                                {
                                    line[gndPlIx] = result.GenderPlace == -1 ? "" : result.GenderPlace;
                                }
                                if (headerIndex.TryGetValue("Chip Finish", out int chipFinIx))
                                {
                                    line[chipFinIx] = result.ChipTime;
                                }
                                if (headerIndex.TryGetValue("Clock Finish", out int clockFinIx))
                                {
                                    line[clockFinIx] = result.Time;
                                }

                                break;
                            }
                            default:
                            {
                                if (Constants.Timing.SEGMENT_NONE != result.SegmentId)
                                {
                                    if (segmentNumberDict.TryGetValue((result.SegmentId, result.Loop), out int segNumber))
                                    {
                                        segmentNum = segNumber;
                                    }
                                    string key = $"Segment {segmentNum} Chip Time";
                                    if (headerIndex.TryGetValue(key, out int segChipTimeIx))
                                    {
                                        line[segChipTimeIx] = result.ChipTime;
                                    }
                                    key = $"Segment {segmentNum} Clock Time";
                                    if (headerIndex.TryGetValue(key, out int segTimeIx))
                                    {
                                        line[segTimeIx] = result.Time;
                                    }
                                    key = $"Segment {segmentNum++} Name";
                                    if (headerIndex.TryGetValue(key, out int segNameIx))
                                    {
                                        line[segNameIx] = result.SegmentName;
                                    }
                                }

                                break;
                            }
                        }
                    }
                }
            }
            else // Time Based
            {
                int finalLap = -1;
                TimeResult? previousLap = null;
                if (headerIndex.TryGetValue("Start", out int startIx) && lapResultDictionary.TryGetValue((partKey, 0), out TimeResult? startRes))
                {
                    line[startIx] = startRes.Time;
                }
                for (int i = 1; i <= maxLaps; i++)
                {
                    string key = $"Lap {i}";
                    if (!lapResultDictionary.TryGetValue((partKey, i),
                            out TimeResult? occRes)) continue;
                    finalLap = i;
                    if (headerIndex.TryGetValue(key, out int occIx))
                    {
                        line[occIx] = LapTime(theEvent, occRes, previousLap);
                    }
                    previousLap = occRes;
                }
                if (lapResultDictionary.TryGetValue((partKey, finalLap), out TimeResult? finalLapRes))
                {
                    if (headerIndex.TryGetValue("Place", out int placeIx))
                    {
                        line[placeIx] = finalLapRes.Place == Constants.Timing.TIMERESULT_DUMMYPLACE ? "" : finalLapRes.Place;
                    }
                    if (headerIndex.TryGetValue("Age Group Place", out int agePlaceIx))
                    {
                        line[agePlaceIx] = finalLapRes.AgePlace == Constants.Timing.TIMERESULT_DUMMYPLACE ? "" : finalLapRes.AgePlace;
                    }
                    if (headerIndex.TryGetValue("Gender Place", out int genderPlaceIx))
                    {
                        line[genderPlaceIx] = finalLapRes.GenderPlace == Constants.Timing.TIMERESULT_DUMMYPLACE ? "" : finalLapRes.GenderPlace;
                    }
                    if (headerIndex.TryGetValue("Laps Completed", out int lapsCompletedIx))
                    {
                        line[lapsCompletedIx] = finalLap;
                    }
                    if (headerIndex.TryGetValue("Elapsed Time (Clock)", out int clockElapsedIx))
                    {
                        line[clockElapsedIx] = finalLapRes.Time;
                    }
                    if (headerIndex.TryGetValue("Elapsed Time (Chip)", out int chipElapsedIx))
                    {
                        line[chipElapsedIx] = finalLapRes.ChipTime;
                    }
                }
            }
            data.Add(line);
        }
        // Add data for unknown runners
        foreach (string bib in unknownBibs)
        {
            // Bibs with results that aren't participants get their own line. Reads without a bib can't be
            // told apart, so they're left out. This was inverted, which dropped every unknown bib.
            if (string.IsNullOrEmpty(bib)) continue;
            (int, string) bibKey = ResultKey(Constants.Timing.TIMERESULT_DUMMYPERSON, bib);
            object[] line = new object[headersToOutput.Count];
            if (headerIndex.TryGetValue("Bib", out int bibIx))
            {
                line[bibIx] = bib;
            }
            if (Constants.Timing.EVENT_TYPE_DISTANCE == ScoringType(theEvent, resultDictionary, bibKey))
            {
                if (resultDictionary.TryGetValue(bibKey, out List<TimeResult>? resList))
                {
                    int segmentNum = 1;
                    foreach (TimeResult result in resList)
                    {
                        switch (result.SegmentId)
                        {
                            case Constants.Timing.SEGMENT_START:
                            {
                                if (headerIndex.TryGetValue("Start", out int startIx))
                                {
                                    line[startIx] = result.Time;
                                }

                                break;
                            }
                            case Constants.Timing.SEGMENT_FINISH:
                            {
                                if (headerIndex.TryGetValue("Place", out int plIx))
                                {
                                    line[plIx] = result.Place == -1 ? "" : result.Place;
                                }
                                if (headerIndex.TryGetValue("Age Group Place", out int agPlIx))
                                {
                                    line[agPlIx] = result.AgePlace == -1 ? "" : result.AgePlace;
                                }
                                if (headerIndex.TryGetValue("Gender Place", out int gndPlIx))
                                {
                                    line[gndPlIx] = result.GenderPlace == -1 ? "" : result.GenderPlace;
                                }
                                if (headerIndex.TryGetValue("Chip Finish", out int chipFinIx))
                                {
                                    line[chipFinIx] = result.ChipTime;
                                }
                                if (headerIndex.TryGetValue("Clock Finish", out int clockFinIx))
                                {
                                    line[clockFinIx] = result.Time;
                                }

                                break;
                            }
                            default:
                            {
                                if (Constants.Timing.SEGMENT_NONE != result.SegmentId)
                                {
                                    if (segmentNumberDict.TryGetValue((result.SegmentId, result.Loop), out int segNumber))
                                    {
                                        segmentNum = segNumber;
                                    }
                                    string key = $"Segment {segmentNum} Chip Time";
                                    if (headerIndex.TryGetValue(key, out int segChipTimeIx))
                                    {
                                        line[segChipTimeIx] = result.ChipTime;
                                    }
                                    key = $"Segment {segmentNum} Clock Time";
                                    if (headerIndex.TryGetValue(key, out int segTimeIx))
                                    {
                                        line[segTimeIx] = result.Time;
                                    }
                                    key = $"Segment {segmentNum++} Name";
                                    if (headerIndex.TryGetValue(key, out int segNameIx))
                                    {
                                        line[segNameIx] = result.SegmentName;
                                    }
                                }

                                break;
                            }
                        }
                    }
                }
            }
            else // Time Based
            {
                int finalLap = -1;
                TimeResult? previousLap = null;
                if (headerIndex.TryGetValue("Start", out int startIx) && lapResultDictionary.TryGetValue((bibKey, 0), out TimeResult? startRes))
                {
                    line[startIx] = startRes.Time;
                }
                for (int i = 1; i <= maxLaps; i++)
                {
                    string key = $"Lap {i}";
                    if (!lapResultDictionary.TryGetValue((bibKey, i), out TimeResult? lapRes))
                        continue;
                    finalLap = i;
                    if (headerIndex.TryGetValue(key, out int lapTimeIx))
                    {
                        line[lapTimeIx] = LapTime(theEvent, lapRes, previousLap);
                    }
                    previousLap = lapRes;
                }
                if (lapResultDictionary.TryGetValue((bibKey, finalLap), out TimeResult? finRes))
                {
                    if (headerIndex.TryGetValue("Place", out int plIx))
                    {
                        line[plIx] = finRes.Place == Constants.Timing.TIMERESULT_DUMMYPLACE ? "" : finRes.Place;
                    }
                    if (headerIndex.TryGetValue("Age Group Place", out int agePlaceIx))
                    {
                        line[agePlaceIx] = finRes.AgePlace == Constants.Timing.TIMERESULT_DUMMYPLACE ? "" : finRes.AgePlace;
                    }
                    if (headerIndex.TryGetValue("Gender Place", out int genderPlaceIx))
                    {
                        line[genderPlaceIx] = finRes.GenderPlace == Constants.Timing.TIMERESULT_DUMMYPLACE ? "" : finRes.GenderPlace;
                    }
                    if (headerIndex.TryGetValue("Laps Completed", out int lapsCompletedIx))
                    {
                        line[lapsCompletedIx] = finalLap;
                    }
                    if (headerIndex.TryGetValue("Elapsed Time (Clock)", out int clockElapsedIx))
                    {
                        line[clockElapsedIx] = finRes.Time;
                    }
                    if (headerIndex.TryGetValue("Elapsed Time (Chip)", out int chipElapsedIx))
                    {
                        line[chipElapsedIx] = finRes.ChipTime;
                    }
                }
            }
            data.Add(line);
        }
        IDataExporter exporter;
        string extension = Path.GetExtension(path);
        Log.D("UI.Export.ExportResults", $"Extension is '{extension}'");
        if (extension.Contains("xls", StringComparison.OrdinalIgnoreCase))
        {
            exporter = new ExcelExporter();
        }
        else
        {
            exporter = new CsvExporter();
        }
        exporter.SetData(headers, data);
        exporter.ExportData(path);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Export.ExportResults", "Cancel clicked.");
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
