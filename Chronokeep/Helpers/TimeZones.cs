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
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// The time zones events can be in. They're saved by their IANA name, such as America/New_York, which every kind of computer knows.
    /// </summary>
    internal static class TimeZones
    {
        /// <summary>A time zone to pick from a list, which shows what this prints.</summary>
        internal sealed record Choice(string Id, string Name)
        {
            public override string ToString() => Name;
        }

        public const string UTC = "UTC";

        // What current names start with. Others, such as US/Pacific, are old ones that some computers don't know.
        private static readonly string[] REGIONS =
            ["Africa/", "America/", "Antarctica/", "Arctic/", "Asia/", "Atlantic/", "Australia/", "Europe/", "Indian/", "Pacific/"];

        /// <summary>The time zone this computer is set to.</summary>
        public static string Computer => IanaName(TimeZoneInfo.Local.Id);

        /// <summary>Gets a time zone, or UTC if this computer doesn't know it.</summary>
        public static TimeZoneInfo Find(string id)
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? zone))
            {
                return zone;
            }
            Log.E("Helpers.TimeZones", $"Unknown time zone {id}, so UTC is used.");
            return TimeZoneInfo.Utc;
        }

        private static readonly Lazy<HashSet<string>> MainIds = new(FindMainIds);

        /// <summary>
        /// The time zones to pick from, from west to east. Computers know hundreds that are the same as another, so there's only
        /// one of each, as well as the computer's and any in <paramref name="include"/>.
        /// </summary>
        public static List<Choice> Choices(params string[] include)
        {
            HashSet<string> ids = [UTC, Computer, .. MainIds.Value, .. include];
            return [.. ids.Select(x => (Id: x, Zone: Find(x)))
                .OrderBy(x => x.Zone.BaseUtcOffset)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .Select(x => new Choice(x.Id, Describe(x.Id, x.Zone)))];
        }

        // Windows has one name for each group of time zones that are the same, and each has a main one.
        private static HashSet<string> FindMainIds()
        {
            HashSet<string> output = [];
            foreach (TimeZoneInfo zone in TimeZoneInfo.GetSystemTimeZones())
            {
                if (TimeZoneInfo.TryConvertIanaIdToWindowsId(IanaName(zone.Id), out string? group)
                    && TimeZoneInfo.TryConvertWindowsIdToIanaId(group, out string? main))
                {
                    output.Add(IanaName(main));
                }
            }
            return output;
        }

        private static string Describe(string id, TimeZoneInfo zone)
        {
            TimeSpan offset = zone.BaseUtcOffset;
            string city = id.Split('/')[^1].Replace('_', ' ');
            return UTC == id ? UTC : $"(UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}) {zone.StandardName.Replace(" Standard", "")} - {city}";
        }

        /// <summary>The current IANA name of a time zone that may have its Windows name or an old one.</summary>
        internal static string IanaName(string id)
        {
            if (REGIONS.Any(x => id.StartsWith(x, StringComparison.Ordinal)))
            {
                return id;
            }
            string windows = TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out string? group) ? group : id;
            string output = TimeZoneInfo.TryConvertWindowsIdToIanaId(windows, out string? iana) ? iana : id;
            return "Etc/UTC" == output ? UTC : output;
        }
    }
}
