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
using System.Linq;

namespace Chronokeep.Objects
{
    /// <summary>
    /// Segments are put in order by how far along they are, in meters. A distance whose segments use more than one unit
    /// is almost always a typo (a "60k" saved in miles), which puts that segment in the wrong place and can make scoring
    /// skip a lap, so it's warned about when saving and fixed in older databases.
    /// </summary>
    internal static class SegmentUnits
    {
        /// <summary>
        /// The unit most of a distance's segments use. A segment without a unit doesn't count. When units are tied, the
        /// distance's own unit wins if it's one of them, otherwise the first one used. Returns
        /// Constants.Distances.UNKNOWN when none has a unit.
        /// </summary>
        internal static int MostUsed(IEnumerable<int> units, int distanceUnit)
        {
            List<IGrouping<int, int>> counts = [.. units.Where(u => u != Constants.Distances.UNKNOWN).GroupBy(u => u)];
            if (counts.Count == 0)
            {
                return Constants.Distances.UNKNOWN;
            }
            int most = counts.Max(g => g.Count());
            List<int> tied = [.. counts.Where(g => g.Count() == most).Select(g => g.Key)];
            return tied.Contains(distanceUnit) ? distanceUnit : tied[0];
        }

        /// <summary>
        /// The segments whose unit isn't the one most of their distance's segments use, by distance identifier.
        /// Distances with every segment in one unit aren't included.
        /// </summary>
        internal static Dictionary<int, List<Segment>> Mismatched(IEnumerable<Segment> segments, IReadOnlyDictionary<int, int> distanceUnits)
        {
            Dictionary<int, List<Segment>> output = [];
            foreach (IGrouping<int, Segment> distance in segments.GroupBy(s => s.DistanceId))
            {
                int unit = MostUsed(distance.Select(s => s.DistanceUnit), distanceUnits.GetValueOrDefault(distance.Key, Constants.Distances.UNKNOWN));
                List<Segment> odd = [.. distance.Where(s => s.DistanceUnit != Constants.Distances.UNKNOWN && s.DistanceUnit != unit)];
                if (odd.Count > 0)
                {
                    output[distance.Key] = odd;
                }
            }
            return output;
        }
    }
}
