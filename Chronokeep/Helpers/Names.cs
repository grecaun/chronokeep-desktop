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
using System.Linq;

namespace Chronokeep.Helpers
{
    /// <summary>Checks names typed for events, distances and locations.</summary>
    internal static class Names
    {
        // Every event has these, and the website tells results apart by location name. DNF is what it's sent for
        // someone who's marked finished.
        private static readonly string[] BuiltInLocations = ["Start", "Finish", "Start/Finish", "Announcer", "DNF"];

        /// <summary>Gets the name to save: what was typed without spaces around it, or the current name if it's blank.</summary>
        public static string ToSave(string? typed, string current)
        {
            string output = typed?.Trim() ?? "";
            // Only having spaces around it isn't a different name.
            return output.Length < 1 || output == current.Trim() ? current : output;
        }

        /// <summary>Whether a location can't be given a name because every event already has a location or result with it.</summary>
        public static bool IsBuiltInLocation(string name) => BuiltInLocations.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
    }
}
