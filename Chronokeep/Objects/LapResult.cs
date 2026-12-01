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
using System.Globalization;
using System.Linq;

namespace Chronokeep.Objects
{
    /// <summary>
    /// How a runner did in a time based event or a backyard ultra, worked out from their last completed lap.
    /// </summary>
    internal class LapResult(Event theEvent, Distance distance, Participant person, TimeResult? lastLap, bool unofficial, bool didNotStart)
    {
        public Participant Person { get; } = person;
        /// <summary>The last lap completed, or null if they never completed one.</summary>
        public TimeResult? LastLap { get; } = lastLap;
        /// <summary>The runner is in an unranked distance.</summary>
        public bool Unofficial { get; } = unofficial;
        public bool DidNotStart { get; } = didNotStart;
        public int Place => LastLap is { Place: > 0 } ? LastLap.Place : 0;

        /// <summary>
        /// The number of laps completed. In a backyard ultra each loop has two occurrences, an even one
        /// for its start and an odd one for its finish.
        /// </summary>
        public int Laps
        {
            get
            {
                int output = 0;
                if (LastLap != null)
                {
                    output = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType ? (LastLap.Occurrence + 1) / 2 : LastLap.Occurrence;
                }
                return output;
            }
        }

        /// <summary>The distance covered in the distance's unit, or 0 if the length of a lap isn't set.</summary>
        public double Covered => Laps * Math.Max(0, distance.DistanceValue);
        public string CoveredString => Covered.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        /// The time used to rank people with the same number of laps, without milliseconds.
        /// </summary>
        public string RankedTime
        {
            get
            {
                string output = "0";
                if (LastLap != null)
                {
                    output = Constants.Timing.SecondsToTime(RankingType.Clock == theEvent.RankedBy ? LastLap.Seconds : LastLap.ChipSeconds);
                }
                return output;
            }
        }

        /// <summary>
        /// The average pace per mile or kilometer. Backyard ultras use the cumulative time so rest between
        /// loops isn't counted. Blank if the length of a lap or its unit isn't set.
        /// </summary>
        public string Pace
        {
            get
            {
                double paceDistance = distance.DistanceUnit switch
                {
                    Constants.Distances.MILES => Covered,
                    Constants.Distances.YARDS => Covered / 1760,
                    Constants.Distances.FEET => Covered / 5280,
                    Constants.Distances.KILOMETERS => Covered,
                    Constants.Distances.METERS => Covered / 1000,
                    _ => 0,
                };
                string output = "";
                if (LastLap != null && paceDistance > 0)
                {
                    bool clock = RankingType.Clock == theEvent.RankedBy && Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA != theEvent.EventType;
                    long milliseconds = clock
                        ? (LastLap.Seconds * 1000) + LastLap.Milliseconds
                        : (LastLap.ChipSeconds * 1000) + LastLap.ChipMilliseconds;
                    long pace = (long)(milliseconds / 1000.0 / paceDistance);
                    output = $"{pace / 60}:{pace % 60:D2}";
                }
                return output;
            }
        }

        /// <summary>
        /// Gets the result of everyone in a distance who has been recorded at least once. People removed
        /// from registration are left out.
        /// </summary>
        /// <param name="theEvent">The time based event or backyard ultra.</param>
        /// <param name="distance">The main distance. People in distances linked to it are included.</param>
        /// <param name="participants">Everyone in the event.</param>
        /// <param name="results">Every result in the event.</param>
        /// <returns>The results in order of place, with the people who don't have one at the end.</returns>
        internal static List<LapResult> GetResults(Event theEvent, Distance distance, List<Participant> participants, List<TimeResult> results)
        {
            Dictionary<int, Participant> people = [];
            foreach (Participant person in participants)
            {
                people[person.EventSpecific.Identifier] = person;
            }
            List<LapResult> output = [];
            foreach (IGrouping<int, TimeResult> group in results
                .Where(x => x.DistanceName == distance.Name)
                .GroupBy(x => x.EventSpecificId))
            {
                if (!people.TryGetValue(group.Key, out Participant? person) || person.EventSpecific.IsRemoved) continue;
                // DNF and DNS are saved as finishes, but they aren't laps the runner completed.
                TimeResult? lastLap = group
                    .Where(x => x.Finish && x.Occurrence > 0
                        && Constants.Timing.TIMERESULT_STATUS_DNF != x.Status
                        && Constants.Timing.TIMERESULT_STATUS_DNS != x.Status)
                    .MaxBy(x => x.Occurrence);
                bool unofficial = group.Any(x => Constants.Timing.DISTANCE_TYPE_UNOFFICIAL == x.Type);
                bool didNotStart = null == lastLap && group.Any(x => Constants.Timing.TIMERESULT_STATUS_DNS == x.Status);
                output.Add(new LapResult(theEvent, distance, person, lastLap, unofficial, didNotStart));
            }
            return [.. output
                .OrderBy(x => 0 == x.Place ? int.MaxValue : x.Place)
                .ThenByDescending(x => x.Laps)
                .ThenBy(x => x.Person.Bib, StringComparer.Ordinal)];
        }
    }
}
