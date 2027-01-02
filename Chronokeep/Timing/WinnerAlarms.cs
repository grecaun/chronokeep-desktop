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
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Timing
{
    /// <summary>
    /// Finds winners who just finished, so an alarm can sound for them. Each only counts once, even if everything is scored
    /// again. Only distance based distances have winners before the race is over.
    /// </summary>
    internal class WinnerAlarms
    {
        // Older finishes don't sound, such as ones from a log or that were there when the alarms were turned on.
        private const int RECENT_MINUTES = 1;

        // The event and entry of everyone found so far.
        private readonly HashSet<(int, int)> found = [];

        /// <summary>The bibs of winners who finished in the last minute and haven't been found before.</summary>
        public List<string> FindNew(Event theEvent, IdbInterface database)
        {
            List<string> output = [];
            List<Distance> distances = database.GetDistances(theEvent.Identifier);
            if (theEvent is { OverallWinnerAlarms: < 1, AgeGroupWinnerAlarms: < 1 } && !distances.Exists(x => x.HasWinnerAlarms))
            {
                return output;
            }
            DateTime recent = RaceClock.Now.AddMinutes(-RECENT_MINUTES);
            foreach (TimeResult winner in Winners(theEvent, distances, database.GetFinishTimes(theEvent.Identifier)))
            {
                if (winner.SystemTime > recent && found.Add((theEvent.Identifier, winner.EventSpecificId)))
                {
                    output.Add(winner.Bib);
                }
            }
            return output;
        }

        /// <summary>Everyone who's a winner for now in each distance, going by the places in <paramref name="finishes"/>.</summary>
        internal static List<TimeResult> Winners(Event theEvent, List<Distance> distances, List<TimeResult> finishes)
        {
            List<TimeResult> output = [];
            foreach (IGrouping<string, TimeResult> distance in finishes
                .Where(x => Constants.Timing.EVENT_TYPE_DISTANCE == theEvent.ResultScoringType(x) && x.GenderPlace > 0)
                .GroupBy(x => x.DistanceName))
            {
                Distance? own = distances.Find(x => x.Name == distance.Key && x.HasWinnerAlarms);
                int overall = own?.OverallWinnerAlarms ?? theEvent.OverallWinnerAlarms;
                int ageGroup = own?.AgeGroupWinnerAlarms ?? theEvent.AgeGroupWinnerAlarms;
                bool doubleDip = own?.WinnerAlarmsDoubleDip ?? theEvent.WinnerAlarmsDoubleDip;
                output.AddRange(distance.Where(x => x.GenderPlace <= overall));
                foreach (IGrouping<(int, string), TimeResult> group in distance
                    .Where(x => x.AgePlace > 0 && (doubleDip || x.GenderPlace > overall))
                    .GroupBy(x => (x.AgeGroupId, x.Gender)))
                {
                    output.AddRange(FirstPlaces([.. group.OrderBy(x => x.AgePlace)], ageGroup));
                }
            }
            return [.. output.Distinct()];
        }

        // The first few people, and anyone tied with the last of them.
        private static IEnumerable<TimeResult> FirstPlaces(List<TimeResult> inOrder, int count)
        {
            if (count < 1) return [];
            int last = inOrder[Math.Min(count, inOrder.Count) - 1].AgePlace;
            return inOrder.TakeWhile(x => x.AgePlace <= last);
        }
    }
}
