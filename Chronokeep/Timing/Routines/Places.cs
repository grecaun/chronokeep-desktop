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

namespace Chronokeep.Timing.Routines
{
    /// <summary>
    /// Hands out the places of one group of people, such as an age group. People with identical times share a
    /// place and the places they'd have taken up are skipped (1, 1, 3).
    /// </summary>
    internal class Places
    {
        private int count;
        private int place;
        private TimeResult? last;

        /// <summary>
        /// Gets the place of the next result.
        /// </summary>
        /// <param name="result">The next result, in order from the best to the worst.</param>
        /// <param name="tied">Checks if two results are a tie.</param>
        /// <returns>The result's place.</returns>
        public int Next(TimeResult result, Func<TimeResult, TimeResult, bool> tied)
        {
            count++;
            if (null == last || !tied(last, result))
            {
                place = count;
            }
            last = result;
            return place;
        }

        /// <summary>
        /// Gets the place of the next result in a group, starting the group if it's the first.
        /// </summary>
        public static int Next<T>(Dictionary<T, Places> groups, T group, TimeResult result, Func<TimeResult, TimeResult, bool> tied) where T : notnull
        {
            if (!groups.TryGetValue(group, out Places? places))
            {
                places = new Places();
                groups[group] = places;
            }
            return places.Next(result, tied);
        }

        public static bool SameClock(TimeResult one, TimeResult two)
        {
            return one.Seconds == two.Seconds && one.Milliseconds == two.Milliseconds;
        }

        public static bool SameChip(TimeResult one, TimeResult two)
        {
            return one.ChipSeconds == two.ChipSeconds && one.ChipMilliseconds == two.ChipMilliseconds;
        }
    }

    /// <summary>
    /// Remembers the places results had, so the ones that change can be uploaded again.
    /// </summary>
    internal class SavedPlaces
    {
        private readonly Dictionary<TimeResult, (int, int, int, int)> saved = new(ReferenceEqualityComparer.Instance);

        public SavedPlaces(List<TimeResult> results)
        {
            foreach (TimeResult result in results)
            {
                saved[result] = Get(result);
            }
        }

        private static (int, int, int, int) Get(TimeResult result)
        {
            return (result.Place, result.GenderPlace, result.AgePlace, result.DivisionPlace);
        }

        /// <summary>
        /// Marks every result with a place that changed as not uploaded.
        /// </summary>
        /// <returns>The results that changed.</returns>
        public List<TimeResult> MarkChanged()
        {
            List<TimeResult> output = [];
            foreach (TimeResult result in saved.Keys)
            {
                if (saved[result] != Get(result))
                {
                    result.Uploaded = Constants.Timing.TIMERESULT_UPLOADED_FALSE;
                    output.Add(result);
                }
            }
            return output;
        }
    }
}
