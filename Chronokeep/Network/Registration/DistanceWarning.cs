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

using System.Collections.Generic;

namespace Chronokeep.Network.Registration
{
    /// <summary>
    /// What to tell the user about distances a registration app sent that the event doesn't have.
    /// </summary>
    internal class DistanceWarning
    {
        /// <summary>The distances that were added for new people.</summary>
        public List<string> Added { get; } = [];

        /// <summary>The unknown distances sent for people who are already here.</summary>
        public SortedSet<string> Unknown { get; } = [];

        /// <summary>How many people stayed in the distance they have here.</summary>
        public int Kept { get; set; }

        /// <summary>How many new people were sent without a distance.</summary>
        public int Missing { get; set; }

        /// <returns>The warning, or "" if there's nothing to say.</returns>
        public string Message()
        {
            List<string> output = [];
            if (Added.Count > 0)
            {
                output.Add($"The registration app sent people in {(1 == Added.Count ? "a distance" : "distances")} this event didn't have, so "
                    + $"{(1 == Added.Count ? "it was" : "they were")} added: {string.Join(", ", Added)}. Check {(1 == Added.Count ? "it" : "them")} on the Distances page.");
            }
            if (Kept > 0)
            {
                output.Add($"{Kept} {(1 == Kept ? "person" : "people")} already in this event {(1 == Kept ? "was" : "were")} sent with a distance it doesn't have "
                    + $"({string.Join(", ", Unknown)}), and kept the distance {(1 == Kept ? "they're" : "they're each")} in here.");
            }
            if (Missing > 0)
            {
                output.Add($"{Missing} {(1 == Missing ? "person was" : "people were")} sent without a distance and {(1 == Missing ? "wasn't" : "weren't")} added.");
            }
            return string.Join("\n\n", output);
        }
    }
}
