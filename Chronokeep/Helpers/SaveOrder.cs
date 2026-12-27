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

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Works out how to save things that can't share a spot, such as a name or a crossing, when several change at once.
    /// </summary>
    internal static class SaveOrder
    {
        /// <summary>
        /// Puts items in an order where each one's new spot is free by the time it's saved. When they trade spots with each
        /// other, one of them is also moved aside first.
        /// </summary>
        /// <param name="saved">Gets the spot an item has now.</param>
        /// <param name="wanted">Gets the spot it's moving to.</param>
        /// <returns>What to save in order. An item to move aside is in it twice, and has to be put somewhere unused the first time.</returns>
        internal static List<(T Item, bool Aside)> Find<T, TSpot>(IReadOnlyList<T> items, Func<T, TSpot> saved, Func<T, TSpot> wanted) where TSpot : notnull
        {
            List<(T, bool)> output = [];
            List<int> waiting = [];
            Dictionary<TSpot, int> holders = [];
            for (int i = 0; i < items.Count; i++)
            {
                waiting.Add(i);
                holders[saved(items[i])] = i;
            }
            while (0 < waiting.Count)
            {
                int free = waiting.FindIndex(x => !holders.TryGetValue(wanted(items[x]), out int holder) || holder == x);
                List<int> next = -1 == free ? Circle(waiting[0], x => holders[wanted(items[x])]) : [waiting[free]];
                if (1 < next.Count)
                {
                    output.Add((items[next[^1]], true));
                }
                foreach (int item in next)
                {
                    output.Add((items[item], false));
                    holders.Remove(saved(items[item]));
                    waiting.Remove(item);
                }
            }
            return output;
        }

        // Finds items that are each waiting for another one's spot, in the order to save them once the last one is moved aside.
        private static List<int> Circle(int start, Func<int, int> waitsFor)
        {
            List<int> output = [];
            int item = start;
            while (!output.Contains(item))
            {
                output.Add(item);
                item = waitsFor(item);
            }
            output.RemoveRange(0, output.IndexOf(item));
            // Each one waits for the one after it, so the last to be found goes first.
            output.Reverse();
            return output;
        }
    }
}
