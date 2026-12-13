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

using Chronokeep.Constants;
using Chronokeep.Objects;
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Chronokeep.Agents
{
    /// <summary>How fast people can run, for telling when a time can't be right.</summary>
    internal static partial class Pace
    {
        // About the fastest anyone has run each distance, in meters and seconds.
        private static readonly (double Meters, double Seconds)[] Records =
        [
            (100, 9.58), (200, 19.19), (400, 43.03), (800, 100.9), (1609.344, 223.1), (5000, 755.4), (10000, 1571), (21097.5, 3400), (42195, 7200), (100000, 21900), (160934.4, 39000),
        ];

        /// <summary>The fastest anyone could cover a distance.</summary>
        internal static double RecordSeconds(double meters)
        {
            if (meters <= Records[0].Meters) return meters * Records[0].Seconds / Records[0].Meters;
            for (int i = 1; i < Records.Length; i++)
            {
                if (meters > Records[i].Meters && i < Records.Length - 1) continue;
                // Times grow by a steady power of the distance between records, and past the last one.
                (double shortMeters, double shortSeconds) = Records[i - 1];
                (double longMeters, double longSeconds) = Records[i];
                double power = Math.Log(longSeconds / shortSeconds) / Math.Log(longMeters / shortMeters);
                return shortSeconds * Math.Pow(meters / shortMeters, power);
            }
            return 0;
        }

        /// <summary>
        /// How many times longer than the record the best people of someone's age and gender take. Kept on the fast side, so
        /// anyone faster is very likely not who ran it.
        /// </summary>
        internal static double Allowance(int age, string gender)
        {
            double byAge = age switch { < 0 => 1, < 10 => 1.3, < 13 => 1.15, >= 80 => 1.6, >= 70 => 1.35, >= 60 => 1.2, >= 50 => 1.1, _ => 1 };
            bool woman = gender.StartsWith("W", StringComparison.OrdinalIgnoreCase) || gender.StartsWith("F", StringComparison.OrdinalIgnoreCase);
            return byAge * (woman ? 1.1 : 1);
        }

        /// <summary>A pace for people to read, such as 7:30/mile (4:40/km), or null without a distance or time.</summary>
        internal static string? Text(double? meters, double seconds)
        {
            if (meters is not > 0 || seconds <= 0) return null;
            string Per(double unit)
            {
                int pace = (int)Math.Round(seconds / meters.Value * unit);
                return $"{pace / 60}:{pace % 60:D2}";
            }
            return $"{Per(Distances.Meters(Distances.MILES))}/mile ({Per(1000)}/km)";
        }

        /// <summary>How long a distance is going by its name, such as Santa Run 5k, or null when the name doesn't say.</summary>
        internal static double? MetersFromName(string name)
        {
            Match match = NamedLength().Match(name);
            if (match.Success && double.TryParse(match.Groups["number"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) && number > 0)
            {
                return number * Distances.Meters(match.Groups["unit"].Value.StartsWith('k') || match.Groups["unit"].Value.StartsWith('K') ? Distances.KILOMETERS : Distances.MILES);
            }
            if (name.Contains("half marathon", StringComparison.OrdinalIgnoreCase)) return 21097.5;
            // Relays and quarter marathons aren't a marathon for each person.
            return MarathonOnly().IsMatch(name) ? 42195 : null;
        }

        [GeneratedRegex(@"(?<![\d.])(?<number>\d+(\.\d+)?)[\s-]*(?<unit>km?|kilomet(er|re)s?|mi|milers?|miles?)\b", RegexOptions.IgnoreCase)]
        private static partial Regex NamedLength();

        [GeneratedRegex(@"^\s*(full\s+)?marathon\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex MarathonOnly();
    }
}
