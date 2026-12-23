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
using System.Globalization;

namespace Chronokeep.Helpers
{
    /// <summary>Turns a country, however it was typed, into the three letter code other systems ask for.</summary>
    internal static class Countries
    {
        // Names people use that aren't the name or code the computer has for the country.
        private static readonly Dictionary<string, string> OtherNames = new(StringComparer.OrdinalIgnoreCase)
        {
            { "United States of America", "USA" },
            { "America", "USA" },
            { "UK", "GBR" },
            { "Great Britain", "GBR" },
            { "Britain", "GBR" },
            { "England", "GBR" },
            { "Scotland", "GBR" },
            { "Wales", "GBR" },
            { "Northern Ireland", "GBR" },
            { "Republic of Ireland", "IRL" },
            { "Holland", "NLD" },
            { "The Netherlands", "NLD" },
            { "Czech Republic", "CZE" },
            { "Turkey", "TUR" },
            { "Korea", "KOR" },
            { "Republic of Korea", "KOR" },
            { "Hong Kong", "HKG" },
            { "Macau", "MAC" },
            { "Russian Federation", "RUS" },
            { "Viet Nam", "VNM" },
            { "Trinidad and Tobago", "TTO" },
            { "Bosnia and Herzegovina", "BIH" },
        };

        private static readonly Lazy<Dictionary<string, string>> Names = new(LoadNames);

        /// <summary>
        /// The ISO-3 code of a country's name or two letter code. A three letter code is kept, since it may be
        /// an IOC or IAAF one (GER, SUI), and anything that isn't a country is blank.
        /// </summary>
        public static string ThreeLetterCode(string? country)
        {
            string output = "";
            string name = (country ?? "").Replace(".", "").Trim();
            if (OtherNames.TryGetValue(name, out string? other))
            {
                output = other;
            }
            else if (3 == name.Length && IsLetters(name))
            {
                output = name.ToUpperInvariant();
            }
            else if (2 == name.Length && IsLetters(name))
            {
                try
                {
                    output = new RegionInfo(name.ToUpperInvariant()).ThreeLetterISORegionName;
                }
                catch (ArgumentException)
                {
                    Log.D("Helpers.Countries", $"'{name}' isn't a country.");
                }
            }
            else if (Names.Value.TryGetValue(name, out string? code))
            {
                output = code;
            }
            // The computer answers with something else for some codes that aren't a country's.
            if (3 != output.Length || !IsLetters(output))
            {
                output = "";
            }
            return output;
        }

        private static bool IsLetters(string value)
        {
            foreach (char letter in value)
            {
                if (!char.IsAsciiLetter(letter))
                {
                    return false;
                }
            }
            return true;
        }

        // Every country's English name and the name it uses for itself.
        private static Dictionary<string, string> LoadNames()
        {
            Dictionary<string, string> output = new(StringComparer.OrdinalIgnoreCase);
            foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
            {
                try
                {
                    RegionInfo region = new(culture.Name);
                    output.TryAdd(region.EnglishName, region.ThreeLetterISORegionName);
                    output.TryAdd(region.NativeName, region.ThreeLetterISORegionName);
                }
                catch (ArgumentException)
                {
                    Log.D("Helpers.Countries", $"'{culture.Name}' doesn't belong to a country.");
                }
            }
            return output;
        }
    }
}
