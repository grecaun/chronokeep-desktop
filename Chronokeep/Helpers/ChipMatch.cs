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
using Chronokeep.Objects;
using System;
using System.Collections.Generic;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Tells when two chip numbers are the same chip. Capitals and zeros at the start don't matter, since a chip can be
    /// typed, imported, and sent by a reader in different ways.
    /// </summary>
    internal sealed class ChipMatch : IEqualityComparer<string>
    {
        /// <summary>For dictionaries and sets of chips.</summary>
        internal static readonly ChipMatch Comparer = new();

        private ChipMatch() { }

        /// <summary>Takes the zeros off the start of a chip. Zeros anywhere else are kept.</summary>
        internal static string WithoutLeadingZeros(string chip)
        {
            string output = chip.TrimStart('0');
            // A blank chip means there isn't one, so a chip that's all zeros keeps one.
            return output.Length < 1 && chip.Length > 0 ? "0" : output;
        }

        /// <summary>Finds the new links that would take a chip from a different bib.</summary>
        /// <param name="saved">The chips that are linked now.</param>
        /// <param name="links">The links to be saved.</param>
        /// <returns>Each of those links, with the bib that has the chip now.</returns>
        internal static List<(BibChipAssociation Link, string OldBib)> Replacing(List<BibChipAssociation> saved, List<BibChipAssociation> links)
        {
            Dictionary<string, string> bibs = new(Comparer);
            foreach (BibChipAssociation link in saved)
            {
                bibs[link.Chip] = link.Bib;
            }
            List<(BibChipAssociation, string)> output = [];
            foreach (BibChipAssociation link in links)
            {
                if (bibs.TryGetValue(link.Chip, out string? oldBib) && !oldBib.Equals(link.Bib, StringComparison.OrdinalIgnoreCase))
                {
                    output.Add((link, oldBib));
                }
            }
            return output;
        }

        public bool Equals(string? one, string? two)
        {
            if (one == null || two == null) return one == two;
            return WithoutLeadingZeros(one).Equals(WithoutLeadingZeros(two), StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode(string chip) => WithoutLeadingZeros(chip).GetHashCode(StringComparison.OrdinalIgnoreCase);
    }
}
