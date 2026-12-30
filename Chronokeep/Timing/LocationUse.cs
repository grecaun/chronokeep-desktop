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

using Chronokeep.Database;
using Chronokeep.Objects;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Timing
{
    /// <summary>
    /// Finds what's using a location. Its reads would be left without a location if it was removed.
    /// </summary>
    internal static class LocationUse
    {
        /// <summary>
        /// Says what has to be done before a location can be removed.
        /// </summary>
        /// <param name="location">The location.</param>
        /// <param name="readers">The readers on the Timing page, connected or not.</param>
        /// <param name="database">The database.</param>
        /// <returns>What to tell the user, or an empty string if nothing is using it.</returns>
        public static string Problem(TimingLocation location, List<TimingSystem> readers, IdbInterface database)
        {
            List<string> problems = [];
            // One that's still connecting is about to save reads there too.
            List<string> connected = [.. readers
                .Where(x => SYSTEM_STATUS.DISCONNECTED != x.Status && x.LocationId == location.Identifier)
                .Select(x => $"{Constants.Readers.SYSTEM_NAMES.GetValueOrDefault(x.Type, x.Type)} {x.IpAddress}")];
            if (connected.Count > 0)
            {
                problems.Add($"Disconnect these readers on the Timing page:\n{string.Join("\n", connected)}");
            }
            List<string> remote = [.. database.GetRemoteReaders(location.EventIdentifier)
                .Where(x => x.LocationId == location.Identifier)
                .Select(x => x.Name)];
            if (remote.Count > 0)
            {
                problems.Add($"Click Remote Readers on the Timing page, and switch off these readers or change their location:\n{string.Join("\n", remote)}");
            }
            int reads = database.GetChipReads(location.EventIdentifier).Count(x => x.LocationId == location.Identifier);
            if (reads > 0)
            {
                problems.Add($"Click Raw Data on the Timing page and delete this location's reads. There {(1 == reads ? "is 1 read" : $"are {reads} reads")}.");
            }
            return problems.Count < 1
                ? ""
                : $"{location.Name} is being used, so it can't be removed. If you still want to remove it, do this first:\n\n{string.Join("\n\n", problems)}";
        }
    }
}
