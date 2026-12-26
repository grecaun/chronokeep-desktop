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
    /// Works out how long ago the race, or one of its distances, started.
    /// </summary>
    internal class WaveClock
    {
        private readonly Dictionary<int, (long seconds, int milliseconds)> starts = [];
        private int waves;

        /// <summary>What the clock can count from: the race's start, then each distance's.</summary>
        public List<TimeRelativeWave> Choices { get; private set; } = [];

        /// <summary>If there's more than one wave or start to pick from.</summary>
        public bool HasWaves => waves > 1 || starts.Values.Distinct().Count() > 1;

        /// <summary>
        /// Gets when each distance starts.
        /// </summary>
        /// <returns>If the choices are different from before.</returns>
        public bool Update(List<Distance> distances)
        {
            starts.Clear();
            waves = distances.Select(x => x.Wave).Distinct().Count();
            List<TimeRelativeWave> choices =
            [
                new TimeRelativeWave
                {
                    Name = "Start Time",
                    DistanceId = -1
                }
            ];
            foreach (Distance div in distances)
            {
                choices.Add(new TimeRelativeWave
                {
                    Name = $"{div.Name} (Wave {div.Wave})",
                    DistanceId = div.Identifier
                });
                starts[div.Identifier] = (div.StartOffsetSeconds, div.StartOffsetMilliseconds);
            }
            bool output = !choices.Select(x => (x.Name, x.DistanceId)).SequenceEqual(Choices.Select(x => (x.Name, x.DistanceId)));
            if (output)
            {
                Choices = choices;
            }
            return output;
        }

        /// <summary>
        /// The seconds between a start and now, which count down to a start that hasn't happened yet.
        /// </summary>
        /// <param name="now">The time to count to.</param>
        /// <param name="start">When the race started.</param>
        /// <param name="distanceId">The distance to count from, or -1 for the race's start.</param>
        public long Elapsed(DateTime now, DateTime start, int distanceId)
        {
            long output = (now.Ticks / TimeSpan.TicksPerMillisecond) - (start.Ticks / TimeSpan.TicksPerMillisecond);
            if (starts.TryGetValue(distanceId, out (long seconds, int milliseconds) value))
            {
                output -= value.seconds * 1000;
                output -= value.milliseconds;
            }
            return Math.Abs(output / 1000);
        }
    }
}
