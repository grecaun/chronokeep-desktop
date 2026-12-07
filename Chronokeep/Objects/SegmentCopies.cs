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

using Chronokeep.Database;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Objects
{
    internal static class SegmentCopies
    {
        /// <summary>
        /// Adds copies of segments to the database, the loops first so the points in them can be given the copied loop's
        /// identifier. Returns each copied loop's new identifier by its old one.
        /// </summary>
        internal static Dictionary<int, int> Add(IdbInterface database, List<Segment> segments)
        {
            Dictionary<int, int> loops = [];
            foreach (Segment loop in segments.Where(seg => seg.IsLoop))
            {
                int old = loop.Identifier;
                loop.Identifier = database.AddSegment(loop);
                loops[old] = loop.Identifier;
            }
            // A point whose loop wasn't copied has nothing to be in, so it isn't copied either.
            List<Segment> rest = [.. segments.Where(seg => !seg.IsLoop && (!seg.IsSubSegment || loops.ContainsKey(seg.ParentId)))];
            foreach (Segment sub in rest.Where(seg => seg.IsSubSegment))
            {
                sub.ParentId = loops[sub.ParentId];
            }
            database.AddSegments(rest);
            return loops;
        }
    }
}
