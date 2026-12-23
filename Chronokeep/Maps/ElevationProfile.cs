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
using System.Linq;

namespace Chronokeep.Maps
{
    /// <summary>
    /// How high a course is all the way along it.
    /// </summary>
    /// <param name="Heights">Heights in meters, evenly spaced from the start of the line to the end of it.</param>
    /// <param name="Spacing">How many meters apart they are.</param>
    internal record ElevationProfile(double[] Heights, double Spacing)
    {
        // How many heights on each side of one it's averaged with when adding up the climb.
        private const int SMOOTH = 2;
        // Closer than this is the same spot on the line.
        private const double SAME_SPOT = 0.01;

        /// <summary>A part of the line that's run more than once.</summary>
        public record Loop(double Start, double End, int Times);

        /// <summary>
        /// A part of the line, where it is in the order the course is run. Each time through a loop is its own part.
        /// </summary>
        /// <param name="From">How far along the line it starts.</param>
        /// <param name="To">How far along the line it ends.</param>
        /// <param name="Start">How many meters have been run when it starts.</param>
        /// <param name="Around">The loop it's a time through, or null if it isn't in one.</param>
        /// <param name="Time">Which time through the loop it is, from 1.</param>
        public record Part(double From, double To, double Start, Loop? Around, int Time)
        {
            public double End => Start + To - From;
        }

        public double LengthMeters => (Heights.Length - 1) * Spacing;

        /// <summary>
        /// The height some meters along the line.
        /// </summary>
        public double At(double along)
        {
            double place = Math.Clamp(0 < Spacing ? along / Spacing : 0, 0, Heights.Length - 1);
            int before = Math.Min((int)place, Heights.Length - 2);
            return Heights[before] + (Heights[before + 1] - Heights[before]) * (place - before);
        }

        /// <summary>
        /// Puts the line in the order it's run, with every time through each loop.
        /// </summary>
        public List<Part> Run(IEnumerable<Loop> loops)
        {
            List<Part> output = [];
            double along = 0, run = 0;
            foreach (Loop loop in loops.OrderBy(x => x.Start))
            {
                if (loop.Start < along - SAME_SPOT || loop.End <= loop.Start)
                {
                    continue;
                }
                Add(loop.Start, null, 0);
                for (int time = 1; time <= loop.Times; time++)
                {
                    along = loop.Start;
                    Add(loop.End, loop, time);
                }
            }
            Add(LengthMeters, null, 0);
            return output;

            void Add(double to, Loop? loop, int time)
            {
                if (to > along)
                {
                    output.Add(new Part(along, to, run, loop, time));
                    run += to - along;
                    along = to;
                }
            }
        }

        /// <summary>
        /// Finds how many meters have been run at a spot along the line. Where a loop ends it's after the last time through.
        /// </summary>
        /// <param name="time">Which time through the loop it's in, or 0 if it isn't in one.</param>
        public static double RunAt(IReadOnlyList<Part> parts, double along, int time)
        {
            Part? part = parts.LastOrDefault(x => time == x.Time && along >= x.From - SAME_SPOT && along <= x.To + SAME_SPOT)
                ?? parts.LastOrDefault(x => along >= x.From && along <= x.To);
            return null == part ? 0 : part.Start + Math.Clamp(along, part.From, part.To) - part.From;
        }

        /// <summary>
        /// How many meters a part of the line goes up and down. Heights are averaged with the ones around them first, since
        /// ground data wobbles a little and every wobble would count as climbing.
        /// </summary>
        /// <param name="loops">The loops, whose climbs count for every time through them.</param>
        public (double Up, double Down) Climb(double from, double to, IReadOnlyList<Loop> loops)
        {
            double up = 0, down = 0;
            double last = Smoothed(0);
            for (int i = 1; i < Heights.Length; i++)
            {
                double height = Smoothed(i);
                double middle = (i - 0.5) * Spacing;
                if (from <= middle && middle <= to)
                {
                    int times = 1;
                    foreach (Loop loop in loops)
                    {
                        if (loop.Start <= middle && middle <= loop.End)
                        {
                            times = loop.Times;
                        }
                    }
                    up += Math.Max(0, height - last) * times;
                    down += Math.Max(0, last - height) * times;
                }
                last = height;
            }
            return (up, down);
        }

        private double Smoothed(int index)
        {
            int first = Math.Max(0, index - SMOOTH), last = Math.Min(Heights.Length - 1, index + SMOOTH);
            double output = 0;
            for (int i = first; i <= last; i++)
            {
                output += Heights[i];
            }
            return output / (last - first + 1);
        }
    }
}
