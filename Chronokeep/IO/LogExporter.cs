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
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Chronokeep.IO
{
    /// <summary>
    /// Saves chip reads the way Import Log reads them.
    /// </summary>
    internal static partial class LogExporter
    {
        private static readonly string[] Headers =
        [
            "status",
            "chip_number",
            "seconds",
            "milliseconds",
            "time_seconds",
            "time_milliseconds",
            "antenna",
            "reader",
            "box",
            "log_index",
            "rssi",
            "is_rewind",
            "reader_time",
            "start_time",
            "read_bib",
            "type"
        ];

        [GeneratedRegex(@"[^\p{L}\p{M}\p{N}\-.]")]
        private static partial Regex FileSaveRegex();

        /// <summary>
        /// Saves chip reads to a file, or to a file for each location when there's more than one.
        /// </summary>
        /// <param name="chipReads">The reads to save.</param>
        /// <param name="chosenPath">The file picked in the save window.</param>
        internal static void Save(List<ChipRead> chipReads, string chosenPath)
        {
            Dictionary<string, List<ChipRead>> locationReads = [];
            foreach (ChipRead read in chipReads)
            {
                if (!locationReads.TryGetValue(read.LocationName, out List<ChipRead>? reads))
                {
                    reads = [];
                    locationReads[read.LocationName] = reads;
                }
                reads.Add(read);
            }
            if (locationReads.Count == 1)
            {
                SaveFile(chipReads, chosenPath);
                return;
            }
            // Multiple locations, save each individually.
            HashSet<string> used = [];
            foreach (string location in locationReads.Keys)
            {
                string path = LocationPath(chosenPath, location, used);
                Log.D("IO.LogExporter", $"Saving file to: {path}");
                SaveFile(locationReads[location], path);
            }
        }

        private static void SaveFile(List<ChipRead> chipReads, string path)
        {
            List<object[]> data = [.. chipReads.Select(read => (object[])[read.Status, read.ChipNumber, read.Seconds, read.Milliseconds, read.TimeSeconds, read.TimeMilliseconds, read.Antenna, read.Reader, read.Box, read.LogId, read.Rssi, read.IsRewind, read.ReaderTime, read.StartTime, read.ReadBib, read.Type])];
            CsvExporter exporter = new();
            exporter.SetData(Headers, data);
            exporter.ExportData(path);
        }

        /// <summary>
        /// Where a location's chip reads are saved when a log has more than one location.
        /// </summary>
        /// <param name="chosenPath">The file picked in the save window.</param>
        /// <param name="locationName">The location the reads are from.</param>
        /// <param name="used">The names already given to this log's other locations. The one returned is added.</param>
        /// <returns>A file in the same folder with the location's name added to the front of the file's name.</returns>
        internal static string LocationPath(string chosenPath, string locationName, HashSet<string> used)
        {
            // A name can't start with a period, which would hide the file.
            string name = FileSaveRegex().Replace(locationName.ToLowerInvariant(), "").TrimStart('.');
            if (name.Length < 1) name = "location";
            string location = name;
            for (int i = 2; !used.Add(location); i++)
            {
                location = $"{name}-{i}";
            }
            return Path.Combine(Path.GetDirectoryName(chosenPath) ?? "", $"{location}-{Path.GetFileName(chosenPath)}");
        }
    }
}
