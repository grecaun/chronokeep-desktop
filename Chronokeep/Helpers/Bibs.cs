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
    internal static class Bibs
    {
        /// <summary>
        /// The way every bib is written: in capitals, so one that's typed or imported as a12 is the same as A12. Anything that
        /// holds a bib uses this, including for bibs saved before they were always in capitals.
        /// </summary>
        internal static string Normalize(string? bib) => bib?.ToUpperInvariant() ?? "";

        internal static bool HasLetters(string bib) => bib.Any(char.IsLetter);

        /// <summary>
        /// The order bibs are listed in: blank ones, then numbers from low to high, then ones with anything else in
        /// them by their text. Comparing numbers as numbers and the rest as text, with nothing to say which of the two is
        /// first, puts 9 before 10, 10 before 1A and 1A before 9, which can't be sorted.
        /// </summary>
        internal static int Compare(string? one, string? two)
        {
            int output = Group(one, out int numberOne).CompareTo(Group(two, out int numberTwo));
            if (output == 0)
            {
                output = numberOne.CompareTo(numberTwo);
            }
            // Two numbers are the same bib however they're written, such as 7 and 007.
            if (output == 0 && Group(one, out _) == 2)
            {
                output = string.Compare(one, two, StringComparison.Ordinal);
            }
            return output;
        }

        private static int Group(string? bib, out int number)
        {
            number = 0;
            if (string.IsNullOrEmpty(bib))
            {
                return 0;
            }
            return int.TryParse(bib, out number) ? 1 : 2;
        }
    }
}
