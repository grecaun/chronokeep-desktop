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

using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Puts a distance's segments on its saved course the way they are now, without opening the map.
    /// </summary>
    internal static class CourseSegments
    {
        // Spots on the line closer together than this are the same one.
        private const double SAME_SPOT_METERS = 1;
        private const double SAME_DISTANCE_METERS = 0.01;

        /// <summary>A course with its segments put on it.</summary>
        /// <param name="Gpx">The course, or what was given if it didn't need to be changed or couldn't be.</param>
        /// <param name="Problems">What's wrong with where the segments are, in sentences.</param>
        internal record Result(string Gpx, List<string> Problems);

        /// <summary>
        /// Makes the pins for a distance's segments. A point whose loop was removed isn't part of the course.
        /// </summary>
        /// <param name="startsAt">The segment or loop each loop starts at, or null for the start.</param>
        public static List<CoursePin> Pins(List<Segment> segments, IReadOnlyDictionary<Segment, Segment?>? startsAt)
        {
            List<CoursePin> output = [];
            foreach (Segment segment in segments)
            {
                bool inside = segment is { IsSubSegment: true, IsLoop: false };
                Segment? inLoop = inside ? segments.Find(x => x.IsLoop && x.Identifier == segment.ParentId) : null;
                if (!inside || null != inLoop)
                {
                    output.Add(new CoursePin(segment) { InLoop = inLoop, StartsAt = segment.IsLoop ? startsAt?.GetValueOrDefault(segment) : null });
                }
            }
            return output;
        }

        /// <summary>
        /// Puts a distance's saved segments on a course. Ones that are missing are added, ones whose distance has changed are
        /// moved, and ones that were removed are taken off. Nothing's saved.
        /// </summary>
        /// <param name="segments">The event's segments. They aren't changed.</param>
        /// <param name="locations">The event's locations.</param>
        public static Result Fit(Event theEvent, Distance distance, List<Segment> segments, List<TimingLocation> locations, string gpx)
        {
            Result output = new(gpx, []);
            List<Segment> course = [.. segments.Where(x => x.DistanceId == distance.Identifier).Select(x => x.Clone()).Order()];
            CourseFile file;
            try
            {
                file = CourseFile.FromGpx(gpx);
            }
            catch (FormatException e)
            {
                // The map says when a course can't be read.
                Log.E("Maps.CourseSegments", $"Unable to put segments on a course. {e.Message}");
                return output;
            }
            if (2 > file.Track.Count)
            {
                return output;
            }
            if (0 == course.Count)
            {
                if (0 < file.Pins.Count)
                {
                    file.Pins.Clear();
                    output = output with { Gpx = file.ToGpx() };
                }
                return output;
            }
            file.UseLocations(locations);
            int scoringType = theEvent.ScoringType(distance);
            Dictionary<int, int> maxOccurrences = locations.ToDictionary(x => x.Identifier, x => x.MaxOccurrences);
            maxOccurrences[Constants.Timing.LOCATION_FINISH] = theEvent.FinishMaxOccurrences;
            maxOccurrences[Constants.Timing.LOCATION_START] = theEvent.StartMaxOccurrences;
            Dictionary<Segment, Segment?> startsAt = CourseLayout.PlaceLoops(course, scoringType, distance.FinishOccurrence, maxOccurrences,
                CourseLayout.StartReader(theEvent, distance));
            CoursePins pins = new(distance.DistanceValue * Constants.Distances.Meters(distance.DistanceUnit), Constants.Timing.EVENT_TYPE_TIME == scoringType);
            pins.Pins.AddRange(Pins(course, startsAt));
            pins.FollowLine(file.Track);
            foreach (CoursePin pin in pins.Load(file.Pins))
            {
                output.Problems.Add($"{pin.Segment.Name}'s distance isn't anywhere on the map.");
            }
            string problem = pins.Problem();
            if (0 < problem.Length)
            {
                output.Problems.Add(problem);
            }
            List<CourseFile.SavedPin> now = pins.ToSave();
            if (0 == output.Problems.Count && !Same(file.Pins, now))
            {
                file.Pins.Clear();
                file.Pins.AddRange(now);
                file.NameLocations(locations);
                output = output with { Gpx = file.ToGpx() };
            }
            return output;
        }

        private static bool Same(List<CourseFile.SavedPin> one, List<CourseFile.SavedPin> two)
        {
            return one.Count == two.Count && two.TrueForAll(x => one.Exists(y => x.Name == y.Name
                && x.LocationId == y.LocationId
                && x.Occurrence == y.Occurrence
                && x.Loop == y.Loop
                && x.InLoop == y.InLoop
                && x.Times == y.Times
                && Math.Abs(x.Along - y.Along) <= SAME_SPOT_METERS
                && Math.Abs(x.Start - y.Start) <= SAME_SPOT_METERS
                && Math.Abs(x.Meters - y.Meters) <= SAME_DISTANCE_METERS));
        }
    }
}
