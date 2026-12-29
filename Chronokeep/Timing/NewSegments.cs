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
using System.Linq;

namespace Chronokeep.Timing
{
    /// <summary>
    /// Where a distance's new segments can be read, and what saves them.
    /// </summary>
    /// <param name="locations">The event's locations, with the most occurrences a segment at each can have.</param>
    /// <param name="maxOccurrences">How many times each reader can be crossed.</param>
    /// <param name="save">Saves the segments that were added.</param>
    internal class NewSegments(Event theEvent, Distance distance, int scoringType, List<TimingLocation> locations, IReadOnlyDictionary<int, int> maxOccurrences,
        Action<List<Segment>> save)
    {
        // The most occurrences that are tried. Nobody picks from a list longer than this.
        private const int MOST_TRIED = 100;

        public List<TimingLocation> Locations => locations;

        public void Save(List<Segment> added) => save(added);

        /// <summary>
        /// Finds the occurrences a new segment can have at its location: ones that nothing else has, that don't break the
        /// distance's loops or change what they start at.
        /// </summary>
        /// <param name="others">The distance's other segments, with their distances. They aren't changed.</param>
        public List<int> Free(List<Segment> others, Segment added)
        {
            int most = Math.Min(MOST_TRIED, locations.Find(x => x.Identifier == added.LocationId)?.MaxOccurrences ?? 0);
            HashSet<int> taken = [.. others.Where(x => !x.IsLoop && x.LocationId == added.LocationId && x.ParentId == added.ParentId).Select(x => x.Occurrence)];
            List<int> output = [.. Enumerable.Range(1, Math.Max(0, most)).Where(x => !taken.Contains(x))];
            if (others.Exists(x => x.IsLoop))
            {
                (int errors, List<int> starts) = Check(others);
                output.RemoveAll(occurrence =>
                {
                    Segment tried = added.Clone();
                    tried.Occurrence = occurrence;
                    (int now, List<int> moved) = Check([.. others, tried]);
                    return now > errors || !moved.SequenceEqual(starts);
                });
            }
            return output;
        }

        /// <summary>
        /// Picks the occurrence that's most likely, going by the segments before it at the same location.
        /// </summary>
        /// <param name="free">The ones it can have, in order.</param>
        /// <returns>The occurrence, or 0 if there aren't any.</returns>
        public static int Suggest(List<Segment> others, Segment added, List<int> free)
        {
            int before = others.Where(x => !x.IsLoop && x.LocationId == added.LocationId && x.ParentId == added.ParentId && x.CumulativeMeters <= added.CumulativeMeters)
                .Select(x => x.Occurrence).DefaultIfEmpty(0).Max();
            int output = free.Find(x => x > before);
            return 0 == output ? free.FirstOrDefault() : output;
        }

        // How many things are wrong with a course, and which segment each of its loops starts at, by where it is in the list.
        private (int Errors, List<int> Starts) Check(List<Segment> segments)
        {
            // Placing loops moves them.
            List<Segment> copies = segments.ConvertAll(x => x.Clone());
            int startReader = CourseLayout.StartReader(theEvent, distance);
            Dictionary<Segment, Segment?> starts = CourseLayout.PlaceLoops(copies, scoringType, distance.FinishOccurrence, maxOccurrences, startReader);
            CourseLayout layout = new(copies, scoringType, distance.FinishOccurrence, maxOccurrences, null, startReader);
            return (layout.Errors.Count, [.. copies.Where(x => x.IsLoop).Select(x => copies.FindIndex(y => ReferenceEquals(y, starts.GetValueOrDefault(x))))]);
        }
    }
}
