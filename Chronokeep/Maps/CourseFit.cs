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

namespace Chronokeep.Maps
{
    /// <summary>
    /// How far into the course each spot on the drawn line is. Each loop is drawn once, so what's after one is pushed on
    /// by the other times it's run. Distances are fitted to the official one and to any that were set by hand.
    ///
    /// There are three ways to say where a spot is, all in meters: along the drawn line, once (a real distance, counting each loop a
    /// single time), and into the course (a real distance, counting every time through each loop).
    /// </summary>
    internal class CourseFit
    {
        // A line further than this from the official distance, as a part of it, is most likely not finished. It's measured as drawn.
        private const double FIT_LIMIT = 0.1;
        // Closer than this is the same spot.
        private const double SAME_SPOT = 0.01;

        /// <summary>A loop that's on the course.</summary>
        /// <param name="Once">Where it starts, counting the loops before it once.</param>
        /// <param name="Length">How long one time through is.</param>
        public record LoopSpan(CoursePin Pin, double Once, double Length)
        {
            /// <summary>How much further the course goes because it's run more than once.</summary>
            public double Extra => (Pin.Times - 1) * Length;
        }

        private readonly IReadOnlyList<CoursePin> pins;
        private readonly double lineMeters;
        // Places on the line and how far they are, counting loops once. Everything between two of them is fitted to them.
        private readonly List<(double Along, double Once)> knots = [(0, 0)];
        // The places with a known distance into the course: the start, pins set by hand, and the end.
        private readonly List<(double Along, double Meters)> anchors = [(0, 0)];
        // Loops that were put on the line, and ones that only have a length that was typed.
        private readonly List<CoursePin> drawn = [];
        private readonly List<CoursePin> typed = [];
        private readonly CoursePin? without;

        /// <summary>The loops on the course, in order.</summary>
        public List<LoopSpan> Loops { get; } = [];

        /// <summary>The loops run more than once that aren't on the course and don't have a length, so what's after them can't be known.</summary>
        public List<CoursePin> Unmeasured { get; } = [];

        /// <summary>How long the course is as it's drawn, counting every time through each loop.</summary>
        public double RunMeters { get; }

        /// <summary>Whether distances are fitted to the official one, instead of being measured as drawn.</summary>
        public bool Fitted { get; }

        /// <param name="officialMeters">How long the course is supposed to be, or 0 if that isn't known.</param>
        /// <param name="without">A pin whose distance set by hand is left out.</param>
        public CourseFit(IReadOnlyList<CoursePin> pins, double lineMeters, double officialMeters, CoursePin? without = null)
        {
            this.pins = pins;
            this.lineMeters = lineMeters;
            this.without = without;
            RunMeters = lineMeters;
            foreach (CoursePin loop in pins.Where(x => x.Segment.IsLoop).OrderBy(x => x.Along))
            {
                double? start = StartAlong(loop);
                if (null != loop.Place && null != start && loop.Along > start + SAME_SPOT && (0 == drawn.Count || start >= drawn[^1].Along - SAME_SPOT))
                {
                    drawn.Add(loop);
                    RunMeters += (loop.Times - 1) * (loop.Along - start.Value);
                }
                else if (null == loop.Place && 0 < loop.TypedMeters && (null != start || 0 < loop.Segment.CumulativeMeters))
                {
                    typed.Add(loop);
                    RunMeters += (loop.Times - 1) * loop.TypedMeters;
                }
                else if (1 < loop.Times)
                {
                    Unmeasured.Add(loop);
                }
            }
            Fitted = 0 < officialMeters && 0 == Unmeasured.Count && Math.Abs(RunMeters - officialMeters) <= officialMeters * FIT_LIMIT;

            foreach (CoursePin pin in pins.Where(x => x is { Segment.IsLoop: false, InLoop: null } && ByHand(x)).OrderBy(x => x.Along))
            {
                // One that's been moved past another doesn't fit, so it only counts for itself.
                if (pin.Along > anchors[^1].Along && pin.Along < lineMeters && !drawn.Exists(x => pin.Along > StartAlong(x) + SAME_SPOT && pin.Along < x.Along - SAME_SPOT))
                {
                    Reach(pin.Along, pin.ByHand);
                }
            }
            if (!Fitted || !Reach(lineMeters, officialMeters))
            {
                Fitted = false;
                Reach(lineMeters, null);
            }
            // Loops that only have a length go where it says they are.
            foreach (CoursePin loop in typed.OrderBy(x => x.Segment.CumulativeMeters))
            {
                double? start = StartAlong(loop);
                double? once = null != start ? OnceAt(start.Value) : FromMeters(loop.Segment.CumulativeMeters);
                if (null != once)
                {
                    Loops.Add(new LoopSpan(loop, once.Value, loop.TypedMeters));
                    Loops.Sort((one, two) => one.Once.CompareTo(two.Once));
                }
            }
        }

        private bool ByHand(CoursePin pin)
        {
            return null != pin.Place && null != pin.ByHand && pin != without;
        }

        /// <summary>
        /// Finds how far along the line a loop starts.
        /// </summary>
        /// <returns>Where it is, or null if what it starts at hasn't been put on the line.</returns>
        public double? StartAlong(CoursePin loop)
        {
            if (null == loop.StartsAt)
            {
                return 0;
            }
            CoursePin? start = pins.FirstOrDefault(x => ReferenceEquals(x.Segment, loop.StartsAt));
            return null == start?.Place ? null : start.Along;
        }

        // How much of the course between two known places is loops whose length is already known.
        private double Known(double from, double to, double fromMeters, double toMeters)
        {
            double output = 0;
            foreach (CoursePin loop in drawn.Where(x => ByHand(x) && StartAlong(x) >= from - SAME_SPOT && x.Along <= to + SAME_SPOT))
            {
                output += loop.Times * loop.ByHand!.Value;
            }
            foreach (CoursePin loop in typed.Where(x => x != without))
            {
                double? start = StartAlong(loop);
                if (null != start
                    ? start >= from && start < to
                    : loop.Segment.CumulativeMeters >= fromMeters - SAME_SPOT && loop.Segment.CumulativeMeters < toMeters - SAME_SPOT)
                {
                    // Once through it is part of the line, but where isn't known.
                    output += (loop.Times - 1) * loop.TypedMeters;
                }
            }
            return output;
        }

        /// <summary>
        /// Works out the line from the last known place to the next one.
        /// </summary>
        /// <param name="meters">How far into the course it is, or null to measure it as drawn.</param>
        /// <returns>False if there isn't room for what's between them. Nothing's changed then.</returns>
        private bool Reach(double to, double? meters)
        {
            (double along, double from) = anchors[^1];
            List<CoursePin> inside = drawn.FindAll(x => StartAlong(x) >= along - SAME_SPOT && x.Along <= to + SAME_SPOT);
            double known = Known(along, to, from, meters ?? double.MaxValue);
            // How much is run on parts that can be stretched to fit.
            double free = to - along;
            foreach (CoursePin loop in inside)
            {
                free += (loop.Along - StartAlong(loop)!.Value) * (ByHand(loop) ? -1 : loop.Times - 1);
            }
            double scale = 1;
            if (null != meters)
            {
                double left = meters.Value - from - known;
                if (free <= SAME_SPOT)
                {
                    if (Math.Abs(left) > SAME_SPOT)
                    {
                        return false;
                    }
                }
                else if (left <= 0)
                {
                    return false;
                }
                else
                {
                    scale = left / free;
                }
            }
            double once = knots[^1].Once;
            foreach (CoursePin loop in inside)
            {
                double start = StartAlong(loop)!.Value;
                once += (start - along) * scale;
                Knot(start, once);
                double length = ByHand(loop) ? loop.ByHand!.Value : (loop.Along - start) * scale;
                Loops.Add(new LoopSpan(loop, once, length));
                double before = 0;
                foreach (CoursePin point in pins.Where(x => ReferenceEquals(x.InLoop, loop.Segment) && ByHand(x)).OrderBy(x => x.Along))
                {
                    if (point.Along > knots[^1].Along && point.Along < loop.Along && point.ByHand > before && point.ByHand < length)
                    {
                        before = point.ByHand.Value;
                        Knot(point.Along, once + before);
                    }
                }
                once += length;
                along = loop.Along;
                Knot(along, once);
            }
            Knot(to, once + (to - along) * scale);
            anchors.Add((to, meters ?? from + known + free * scale));
            return true;
        }

        private void Knot(double along, double once)
        {
            if (along > knots[^1].Along && once > knots[^1].Once)
            {
                knots.Add((along, once));
            }
        }

        /// <summary>Finds how far a spot on the line is, counting each loop once.</summary>
        public double OnceAt(double along)
        {
            int i = 0;
            while (i + 2 < knots.Count && along > knots[i + 1].Along)
            {
                i++;
            }
            if (i + 1 >= knots.Count)
            {
                return 0;
            }
            double fraction = Math.Clamp((along - knots[i].Along) / (knots[i + 1].Along - knots[i].Along), 0, 1);
            return knots[i].Once + (knots[i + 1].Once - knots[i].Once) * fraction;
        }

        /// <summary>Finds the spot on the line that's a distance from the start, counting each loop once.</summary>
        /// <returns>How far along the line it is, or null if it's past the end.</returns>
        public double? AlongAt(double once)
        {
            for (int i = 0; i + 1 < knots.Count; i++)
            {
                if (once <= knots[i + 1].Once + (i + 2 == knots.Count ? SAME_SPOT : 0))
                {
                    double fraction = Math.Clamp((once - knots[i].Once) / (knots[i + 1].Once - knots[i].Once), 0, 1);
                    return knots[i].Along + (knots[i + 1].Along - knots[i].Along) * fraction;
                }
            }
            return null;
        }

        /// <summary>
        /// How far into the course a spot on the line is. In a loop it's the first time through, and where a loop ends it's after the last.
        /// </summary>
        public double MetersAt(double along)
        {
            double once = OnceAt(along);
            return once + Loops.Where(x => x.Once + x.Length <= once + SAME_SPOT).Sum(x => x.Extra);
        }

        /// <summary>
        /// Changes a distance into the course to one that counts each loop once.
        /// </summary>
        /// <returns>The distance, or null if it's partway through a loop.</returns>
        public double? FromMeters(double meters)
        {
            double extra = 0;
            foreach (LoopSpan loop in Loops)
            {
                double start = loop.Once + extra;
                if (meters <= start + SAME_SPOT)
                {
                    break;
                }
                if (meters < start + loop.Pin.Times * loop.Length - SAME_SPOT)
                {
                    return null;
                }
                extra += loop.Extra;
            }
            return meters - extra;
        }

        /// <summary>
        /// Finds what a pin's distance has to be between to fit with the ones around it that are known. Make the fit without
        /// the pin first.
        /// </summary>
        /// <param name="along">Where the pin is on the line.</param>
        public (double Least, double Most) Limits(CoursePin pin, double along)
        {
            if (null != pin.InLoop)
            {
                List<CoursePin> others = [.. pins.Where(x => ReferenceEquals(x.InLoop, pin.InLoop) && ByHand(x))];
                double least = others.Where(x => x.Along <= along).Select(x => x.ByHand!.Value).DefaultIfEmpty(0).Max();
                double most = others.Where(x => x.Along > along).Select(x => x.ByHand!.Value).DefaultIfEmpty(double.MaxValue).Min();
                LoopSpan? loop = Loops.Find(x => ReferenceEquals(x.Pin.Segment, pin.InLoop));
                // A loop that's measured as it's drawn doesn't say how long it really is.
                return (least, null != loop && (Fitted || null != loop.Pin.ByHand) ? Math.Min(most, loop.Length) : most);
            }
            double at = pin.Segment.IsLoop ? StartAlong(pin) ?? 0 : along;
            int before = Math.Max(0, anchors.FindLastIndex(x => x.Along <= at + (pin.Segment.IsLoop ? SAME_SPOT : 0)));
            before = Math.Min(before, anchors.Count - 2);
            (double from, double fromMeters) = anchors[before];
            (double to, double toMeters) = anchors[before + 1];
            // An unfinished line's end doesn't say how far the course goes.
            bool open = !Fitted && before + 2 == anchors.Count;
            if (pin.Segment.IsLoop)
            {
                double inside = pins.Where(x => ReferenceEquals(x.InLoop, pin.Segment) && ByHand(x)).Select(x => x.ByHand!.Value).DefaultIfEmpty(0).Max();
                double most = (toMeters - fromMeters - Known(from, to, fromMeters, toMeters)) / pin.Times;
                // Its laps can only fill everything between when there isn't anything else there.
                double rest = to - from - drawn.Where(x => (x == pin || ByHand(x)) && StartAlong(x) >= from - SAME_SPOT && x.Along <= to + SAME_SPOT).Sum(x => x.Along - StartAlong(x)!.Value);
                return (inside, open ? double.MaxValue : most + (rest <= SAME_SPOT ? SAME_SPOT / pin.Times : -SAME_SPOT));
            }
            double here = MetersAt(along);
            return (fromMeters + Known(from, along, fromMeters, here), open ? double.MaxValue : toMeters - Known(along, to, here, toMeters));
        }
    }
}
