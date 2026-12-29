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

using MapControl;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Chronokeep.Maps
{
    /// <summary>What's at a point of interest. There can be more than one, and the first of them is the one it's shown as.</summary>
    [Flags]
    internal enum PlaceTypes
    {
        None = 0,
        Aid = 1,
        CheckIn = 2,
        Medical = 4,
        Water = 8,
        Restroom = 16,
        Parking = 32,
        Spectator = 64,
        NoSpectators = 128,
        Other = 256,
    }

    /// <summary>
    /// Somewhere worth knowing about that isn't a timing point, such as an aid station. It doesn't have to be on the course.
    /// </summary>
    /// <param name="Name">What it's called, or "" to go by what's there.</param>
    internal partial record PointOfInterest(string Name, PlaceTypes Types, Location Place)
    {
        /// <summary>
        /// A type of place, and how it's shown.
        /// </summary>
        /// <param name="Key">What it's called in files.</param>
        /// <param name="Icon">Its shape, which is 24 across and 24 down.</param>
        internal record Kind(PlaceTypes Type, string Key, string Name, string Color, string Icon);

        /// <summary>Every type of place, with the ones that matter most first. The website has the same list.</summary>
        internal static readonly IReadOnlyList<Kind> KINDS =
        [
            new(PlaceTypes.Aid, "aid", "Aid Station", "#b45309", "M12 3L22 9V12H2V9ZM4 13H6V21H4ZM18 13H20V21H18ZM7 15H17V17H7Z"),
            new(PlaceTypes.CheckIn, "checkin", "Check-In", "#15803d", "M5 4H8.5V2H15.5V4H19V22H5ZM7.2 13.2L11 17L17 11L15.3 9.3L11 13.6L8.9 11.5Z"),
            new(PlaceTypes.Medical, "medical", "Medical", "#c01c28", "M9 3H15V9H21V15H15V21H9V15H3V9H9Z"),
            new(PlaceTypes.Water, "water", "Water", "#0369a1", "M12 2C12 2 5 10 5 15A7 7 0 0 0 19 15C19 10 12 2 12 2Z"),
            new(PlaceTypes.Restroom, "restroom", "Restroom", "#4338ca",
                "M7 2A2 2 0 1 0 7 6A2 2 0 1 0 7 2ZM4 7.5H10V14H8.8V22H5.2V14H4ZM17 2A2 2 0 1 0 17 6A2 2 0 1 0 17 2ZM15.3 7.5H18.7L21 15H19V22H15V15H13Z"),
            new(PlaceTypes.Parking, "parking", "Parking", "#334155", "M7 3H13.5A5.5 5.5 0 0 1 13.5 14H10.5V21H7ZM10.5 6.3V10.7H13.3A2.2 2.2 0 0 0 13.3 6.3Z"),
            new(PlaceTypes.Spectator, "spectator", "Spectator Spot", "#0f766e",
                "M12 5C6.5 5 2.7 9.3 1.5 12C2.7 14.7 6.5 19 12 19C17.5 19 21.3 14.7 22.5 12C21.3 9.3 17.5 5 12 5ZM12 8A4 4 0 1 1 12 16A4 4 0 1 1 12 8ZM12 10A2 2 0 1 0 12 14A2 2 0 1 0 12 10Z"),
            new(PlaceTypes.NoSpectators, "nospectators", "No Spectators", "#831843", "M12 2A10 10 0 1 0 12 22A10 10 0 1 0 12 2ZM8.3 6.18A6.9 6.9 0 0 1 17.82 15.7ZM15.7 17.82A6.9 6.9 0 0 1 6.18 8.3Z"),
            new(PlaceTypes.Other, "other", "Other", "#475569", "M12 2.5L14.9 8.7L21.7 9.5L16.7 14.1L18 20.8L12 17.5L6 20.8L7.3 14.1L2.3 9.5L9.1 8.7Z"),
        ];

        /// <summary>The types that are there, with the ones that matter most first.</summary>
        public IReadOnlyList<Kind> Kinds
        {
            get
            {
                List<Kind> output = [.. KINDS.Where(x => Types.HasFlag(x.Type))];
                return 0 < output.Count ? output : [KINDS[^1]];
            }
        }

        /// <summary>The type it's shown as.</summary>
        public Kind Main => Kinds[0];

        /// <summary>Its name, or its main type if it doesn't have one.</summary>
        public string Title => string.IsNullOrWhiteSpace(Name) ? Main.Name : Name.Trim();

        /// <summary>Everything that's there.</summary>
        public string About => string.Join(", ", Kinds.Select(x => x.Name));

        /// <summary>What's there that its name doesn't say, or "" if that's nothing.</summary>
        public string Also => string.Join(", ", Kinds.Select(x => x.Name).Where(x => !Title.Equals(x, StringComparison.OrdinalIgnoreCase)));

        /// <summary>
        /// Reads the types that we saved.
        /// </summary>
        internal static PlaceTypes FromKeys(string keys)
        {
            PlaceTypes output = PlaceTypes.None;
            foreach (string key in keys.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                output |= KINDS.FirstOrDefault(x => x.Key == key)?.Type ?? PlaceTypes.None;
            }
            return output;
        }

        /// <summary>
        /// Works out what's at a waypoint from another program, going by its type and symbol, or its name if those don't say.
        /// </summary>
        internal static PlaceTypes Guess(string type, string symbol, string name)
        {
            PlaceTypes output = Described($"{type} {symbol}");
            if (PlaceTypes.None == output)
            {
                output = Described(name);
                // Plenty of streets and bridges have water in their name.
                if (output.HasFlag(PlaceTypes.Water) && !WaterStop().IsMatch(name))
                {
                    output &= ~PlaceTypes.Water;
                }
            }
            return PlaceTypes.None == output ? PlaceTypes.Other : output;
        }

        private static PlaceTypes Described(string text)
        {
            text = text.Replace('_', ' ').Replace('-', ' ');
            PlaceTypes output = PlaceTypes.None;
            output |= AidWords().IsMatch(text) ? PlaceTypes.Aid : PlaceTypes.None;
            output |= CheckInWords().IsMatch(text) ? PlaceTypes.CheckIn : PlaceTypes.None;
            output |= MedicalWords().IsMatch(text) ? PlaceTypes.Medical : PlaceTypes.None;
            output |= WaterWords().IsMatch(text) ? PlaceTypes.Water : PlaceTypes.None;
            output |= RestroomWords().IsMatch(text) ? PlaceTypes.Restroom : PlaceTypes.None;
            output |= ParkingWords().IsMatch(text) ? PlaceTypes.Parking : PlaceTypes.None;
            output |= SpectatorWords().IsMatch(text) ? PlaceTypes.Spectator : PlaceTypes.None;
            output |= NoSpectatorWords().IsMatch(text) ? PlaceTypes.NoSpectators : PlaceTypes.None;
            return output;
        }

        // First aid is medical.
        [GeneratedRegex(@"(?<!first )\baid\b", RegexOptions.IgnoreCase)]
        private static partial Regex AidWords();

        [GeneratedRegex(@"\b(check ?in|(packet|bib) pick ?up|registration)\b", RegexOptions.IgnoreCase)]
        private static partial Regex CheckInWords();

        [GeneratedRegex(@"\b(first aid|medical|medic|hospital)\b", RegexOptions.IgnoreCase)]
        private static partial Regex MedicalWords();

        [GeneratedRegex(@"\b(water|drinking)\b", RegexOptions.IgnoreCase)]
        private static partial Regex WaterWords();

        [GeneratedRegex(@"^\s*(drinking )?water\s*\d*\s*$|\bwater (stop|station|refill)\b", RegexOptions.IgnoreCase)]
        private static partial Regex WaterStop();

        [GeneratedRegex(@"\b(restrooms?|toilets?|bathrooms?|porta ?pott(y|ies))\b", RegexOptions.IgnoreCase)]
        private static partial Regex RestroomWords();

        [GeneratedRegex(@"\bparking\b", RegexOptions.IgnoreCase)]
        private static partial Regex ParkingWords();

        [GeneratedRegex(@"(?<!\bno )\b(spectators?|viewing)\b", RegexOptions.IgnoreCase)]
        private static partial Regex SpectatorWords();

        [GeneratedRegex(@"\bno (spectators?|viewing)\b", RegexOptions.IgnoreCase)]
        private static partial Regex NoSpectatorWords();
    }
}
