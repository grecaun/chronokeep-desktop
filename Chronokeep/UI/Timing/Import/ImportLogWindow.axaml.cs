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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.Timing.Remote;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Chronokeep.UI.Timing.Import;

public partial class ImportLogWindow : ChronokeepWindow
{
    private readonly IMainWindow window;
    private readonly IdbInterface database;
    private readonly LogImporter importer;

    private readonly Event theEvent;
    private int locationId = Constants.Timing.LOCATION_DUMMY;

    [GeneratedRegex("\\d{4}-\\d{2}-\\d{2}")]
    private static partial Regex DateRegex();

    private ImportLogWindow(IMainWindow window, LogImporter importer, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        this.importer = importer;
        this.database = database;
        theEvent = database.GetCurrentEvent()!;
        List<TimingLocation> locations = database.GetTimingLocations(theEvent.Identifier);
        if (!theEvent.CommonStartFinish)
        {
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", 0, theEvent.StartWindow));
        }
        else
        {
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Start/Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
        }
        Frame.Content = new ImportLogPage1(this, importer, locations);
    }

    public void Update()
    {
        if (Frame.Content!.GetType() != typeof(ImportLogPage1)) return;
        Log.D("UI.Timing.Import.ImportLogWindow", "Updating locations on page.");
        List<TimingLocation> locations = database.GetTimingLocations(theEvent.Identifier);
        if (!theEvent.CommonStartFinish)
        {
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", 0, theEvent.StartWindow));
        }
        else
        {
            locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Start/Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
        }
        ((ImportLogPage1)Frame.Content).UpdateLocations(locations);
    }

    public static ImportLogWindow NewWindow(IMainWindow window, LogImporter importer, IdbInterface database)
    {
        return new ImportLogWindow(window, importer, database);
    }

    public void Cancel()
    {
        this.Close();
    }

    public void Next(int iLocationId)
    {
        locationId = iLocationId;
        importer.Kind = LogImporter.Type.CUSTOM;
        Frame.Content = new ImportLogPage2(this, importer);
    }

    /// <summary>
    /// The status to give a read from a saved log. The ones set by hand are kept, the rest are worked out again.
    /// </summary>
    /// <param name="saved">The status in the log.</param>
    /// <returns>The status for the read.</returns>
    private static int SavedStatus(string saved)
    {
        int output = Constants.Timing.CHIPREAD_STATUS_NONE;
        if (int.TryParse(saved, out int status)
            && status is Constants.Timing.CHIPREAD_STATUS_IGNORE
                or Constants.Timing.CHIPREAD_STATUS_DNF
                or Constants.Timing.CHIPREAD_STATUS_DNS
                or Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE
                or Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE)
        {
            output = status;
        }
        return output;
    }

    /// <summary>Reads a line of an IPICO log, or null if it isn't a whole one.</summary>
    private ChipRead? ReadIpico(string line)
    {
        if (line.Length < 34
            || !DateTime.TryParseExact(line.Substring(20, 12), "yyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            || !int.TryParse(line.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int antenna))
        {
            return null;
        }
        _ = int.TryParse(line.AsSpan(32, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hundredths);
        return new ChipRead(
            theEvent.Identifier,
            locationId,
            ChipMatch.WithoutLeadingZeros(line.Substring(4, 12)),
            date.AddMilliseconds(hundredths * 10),
            antenna,
            line.Length == 36 ? 0 : 1
        );
    }

    /// <summary>Reads a line of a log Chronokeep saved.</summary>
    private ChipRead ReadChronokeep(string[] line) => new(theEvent.Identifier, // event id
        locationId, // location id
        SavedStatus(line[1]), // status
        line[2].Trim(), // chip number
        Convert.ToInt64(line[3]), // seconds
        Convert.ToInt32(line[4]), // milliseconds
        Convert.ToInt64(line[5]), // time_seconds
        Convert.ToInt32(line[6]), // time_milliseconds
        Convert.ToInt32(line[7]), // antenna
        line[8], // reader
        line[9], // box
        Convert.ToInt32(line[10]), // log_index
        line[11], // rssi
        Convert.ToInt32(line[12]), // is_rewind
        line[13], // reader_time
        Convert.ToInt64(line[14]), // start_time
        line[15], // read_bib
        Convert.ToInt32(line[16]) // placeholder
    );

    public async void Import(LogImporter.Type type, int iLocationId, int chipColumn, int timeColumn)
    {
        // It's off while importing, so clicking twice doesn't read the file twice at once.
        Control page = (Control)Frame.Content!;
        if (!page.IsEnabled) return;
        page.IsEnabled = false;
        try
        {
            Log.D("UI.Timing.Import.ImportLogWindow", $"Type is {type} ChipIx {chipColumn} TimeIx {timeColumn}");
            int skipped = 0;
            await Task.Run(() =>
            {
                importer.FetchData();
                ImportData data = importer.Data!;
                int chip = chipColumn, time = timeColumn;
                locationId = iLocationId != Constants.Timing.LOCATION_DUMMY ? iLocationId : locationId;
                List<ChipRead> chipReads = [];
                switch (type)
                {
                    case LogImporter.Type.IPICO:
                    {
                        foreach (string line in data.Data.Select(x => x[1]).Prepend(data.Headers[1]))
                        {
                            if (ReadIpico(line) is ChipRead read)
                            {
                                chipReads.Add(read);
                            }
                            // An empty line isn't a read that was lost.
                            else if (line.Length > 0)
                            {
                                skipped++;
                            }
                        }
                        break;
                    }
                    case LogImporter.Type.CHRONOKEEP:
                        foreach (string[] line in data.Data.Where(x => x.Any(value => value.Length > 0)))
                        {
                            try
                            {
                                chipReads.Add(ReadChronokeep(line));
                            }
                            catch (Exception ex) when (ex is FormatException or OverflowException or IndexOutOfRangeException)
                            {
                                Log.E("UI.Timing.Import.ImportLogWindow", $"Skipping a line that couldn't be read. {ex.Message}");
                                skipped++;
                            }
                        }
                        break;
                    case LogImporter.Type.RFID:
                    case LogImporter.Type.CUSTOM:
                    default:
                    {
                        if (type == LogImporter.Type.RFID)
                        {
                            if (importer.Data!.Headers.Length < 4)
                            {
                                chip = 1;
                                time = 2;
                            }
                            else
                            {
                                chip = 2;
                                time = 4;
                            }
                        }
                        // Each time may or may not include its date. The first line is a read unless it's
                        // column names, so skip it when its time doesn't parse rather than failing the import.
                        // A time without a date is on the event's day, read the same on every computer.
                        string eventDay = EventDates.TryParse(theEvent.Date, out DateTime day) ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
                        bool TryReadTime(string value, out DateTime readTime)
                        {
                            readTime = default;
                            // A blank time would be midnight.
                            if (string.IsNullOrWhiteSpace(value)) return false;
                            return DateRegex().IsMatch(value)
                                ? DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out readTime)
                                : DateTime.TryParse($"{eventDay} {value.Trim()}", CultureInfo.InvariantCulture, DateTimeStyles.None, out readTime)
                                    || DateTime.TryParse($"{eventDay} {value.Trim()}", out readTime);
                        }
                        if (TryReadTime(data.Headers[time], out DateTime date))
                        {
                            chipReads.Add(new ChipRead(theEvent.Identifier, locationId, data.Headers[chip], date));
                        }
                        int numEntries = data.Data.Count;
                        for (int counter = 0; counter < numEntries; counter++)
                        {
                            if (!TryReadTime(data.Data[counter][time], out date))
                            {
                                Log.E("UI.Timing.Import.ImportLogWindow", $"Skipping line with an unreadable time: {data.Data[counter][time]}");
                                if (data.Data[counter].Any(value => value.Length > 0)) skipped++;
                                continue;
                            }
                            chipReads.Add(new ChipRead(theEvent.Identifier, locationId, data.Data[counter][chip], date));
                        }

                        break;
                    }
                }
                chipReads = RemoteReadsController.RemoveIgnored(chipReads, database);
                // Someone may already have been scored with an earlier DNF.
                bool hasDnf = chipReads.Exists(x => Constants.Timing.CHIPREAD_STATUS_DNF == x.Status);
                database.AddChipReads(chipReads);
                if (hasDnf)
                {
                    TimingWorker.Recalculate(database, theEvent.Identifier);
                }
            });
            window.NotifyTimingWorker();
            window.UpdateTiming();
            Close();
            if (skipped > 0)
            {
                DialogBox.AsyncShow(skipped == 1
                    ? "1 line in the log couldn't be read, so it was skipped."
                    : $"{skipped} lines in the log couldn't be read, so they were skipped.");
            }
        }
        catch (Exception)
        {
            Log.D("UI.Timing.Import.ImportLogWindow", "Error importing.");
            DialogBox.AsyncShow("Unable to import the log.");
            // The file's already been read, so trying again means opening it again.
            Close();
        }
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        importer.Finish();
        window.WindowFinalize();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
