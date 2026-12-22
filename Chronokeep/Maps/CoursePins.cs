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
using MapControl;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Maps
{
    /// <summary>
    /// A segment on the course map. A loop's pin is where it finishes, since where it starts is worked out from the other segments.
    /// </summary>
    internal class CoursePin(Segment segment)
    {
        public Segment Segment { get; } = segment;
        /// <summary>The segment or loop a loop starts at, or null if it starts at the start.</summary>
        public Segment? StartsAt { get; init; }
        /// <summary>The loop this is a point in, or null if it isn't in one.</summary>
        public Segment? InLoop { get; init; }
        /// <summary>Where it was put on the map, or null if it's only where its distance says it is.</summary>
        public Location? Place { get; set; }
        /// <summary>How many meters along the drawn line it is. Only used once it's been put somewhere.</summary>
        public double Along { get; set; }
        /// <summary>
        /// The distance in meters set by hand, or null to go by the map. It's how long a loop is, how far into its loop a point in one
        /// is, and how far into the course anything else is.
        /// </summary>
        public double? ByHand { get; set; }

        /// <summary>How many times a loop is run.</summary>
        public int Times => Segment.IsLoop ? Math.Max(1, Segment.LoopCount) : 1;
        /// <summary>Whether it was taken off the course, which takes its distance away too.</summary>
        public bool Removed { get; set; }

        /// <summary>The segment's distance as it was when the map opened, in its own unit. For a loop it's how long it is.</summary>
        public double Saved => Segment.IsLoop ? Segment.SegmentDistance : Segment.CumulativeDistance;
        /// <summary>The distance to go by when it hasn't been put on the map.</summary>
        public double Typed => Removed ? 0 : Saved;
        public double TypedMeters => Typed * Segment.UnitMeters;

        public CoursePin Copy()
        {
            return new CoursePin(Segment) { StartsAt = StartsAt, InLoop = InLoop, Place = Place, Along = Along, ByHand = ByHand, Removed = Removed };
        }
    }

    /// <summary>
    /// The segments on a course, and how far along it each one is. The drawn line is never quite as long as the official
    /// distance, so distances are fitted to it, and to any that were set by hand.
    /// </summary>
    /// <param name="officialMeters">How long the course is supposed to be, or 0 if that isn't known.</param>
    /// <param name="laps">Whether that's how long a lap is, as in a time based race.</param>
    internal class CoursePins(double officialMeters, bool laps = false)
    {
        // The line passing this much further away than the closest it gets is another time past the same place.
        private const double SAME_PLACE_METERS = 15;
        // Parts of the line further apart than this, going along it, are different times past a place.
        private const double SAME_PASS_METERS = 50;
        // A pin further than this from where it was put isn't on the line anymore.
        private const double OFF_LINE_METERS = 30;
        // A pin this far from a course that was imported was for a different one.
        private const double OTHER_COURSE_METERS = 100;
        // Segments can be this far into a loop they aren't in, or past the ends of one they are.
        private const double LOOP_END_METERS = 1;

        private List<Location> line = [];
        // How far along the line each of its points is.
        private List<double> alongs = [];

        public List<CoursePin> Pins { get; private set; } = [];

        public double LengthMeters => 0 < alongs.Count ? alongs[^1] : 0;

        /// <summary>Whether there's a line to put segments on.</summary>
        public bool HasLine => 0 < LengthMeters;

        /// <summary>Whether distances are fitted to the official one, instead of being measured as drawn.</summary>
        public bool Fitted => Fit().Fitted;

        /// <summary>How distances work out with the pins as they are now.</summary>
        public CourseFit Fit(CoursePin? without = null)
        {
            return new CourseFit(Pins, LengthMeters, officialMeters, without, laps);
        }

        private CoursePin? Find(Segment? segment)
        {
            return null == segment ? null : Pins.Find(x => ReferenceEquals(x.Segment, segment));
        }

        public CoursePins Copy()
        {
            return new CoursePins(officialMeters, laps)
            {
                line = line,
                alongs = alongs,
                Pins = Pins.ConvertAll(pin => pin.Copy()),
            };
        }

        /// <summary>
        /// Moves to a changed line. Pins on parts that didn't change stay where they are, even where the course goes past
        /// the same place more than once. Pins on the part that did go to the closest spot on it to where they were put.
        /// </summary>
        public void FollowLine(List<Location> changed)
        {
            List<Location> old = line;
            double oldLength = LengthMeters;
            List<double> oldAlongs = alongs;
            line = changed;
            alongs = [];
            double total = 0;
            for (int i = 0; i < line.Count; i++)
            {
                total += 0 < i ? RoadNetwork.Haversine(line[i - 1], line[i]) : 0;
                alongs.Add(total);
            }
            if (!HasLine)
            {
                return;
            }
            // How many points at the start and end are the same as before.
            int most = Math.Min(old.Count, line.Count);
            int start = 0;
            while (start < most && Same(old[start], line[start]))
            {
                start++;
            }
            int end = 0;
            while (end < most - start && Same(old[^(end + 1)], line[^(end + 1)]))
            {
                end++;
            }
            double sameUntil = 0 < start ? oldAlongs[start - 1] : -1;
            double sameFrom = 0 < end ? oldAlongs[^end] : double.MaxValue;
            foreach (CoursePin pin in Pins.Where(x => null != x.Place))
            {
                bool onLine = 1 < old.Count && RoadNetwork.Haversine(SpotOn(old, oldAlongs, pin.Along), pin.Place!) <= OFF_LINE_METERS;
                if (!onLine)
                {
                    pin.Along = Closest(Passes(pin.Place!), pin.Along);
                }
                else if (pin.Along >= sameFrom)
                {
                    pin.Along += LengthMeters - oldLength;
                }
                else if (pin.Along > sameUntil)
                {
                    pin.Along = Closest(Passes(pin.Place!, Math.Max(0, start - 1), Math.Min(line.Count - 1, line.Count - end)), pin.Along);
                }
            }
        }

        /// <summary>
        /// Takes off the pins that aren't anywhere near the line, after it's been replaced with another one. They go by
        /// their segment's distance until they're put on it.
        /// </summary>
        public void TakeOffFar()
        {
            foreach (CoursePin pin in Pins.Where(x => null != x.Place && HasLine))
            {
                if (OTHER_COURSE_METERS < RoadNetwork.Haversine(Spot(pin)!, pin.Place!))
                {
                    pin.Place = null;
                    pin.ByHand = null;
                }
            }
            Settle();
        }

        /// <summary>
        /// Takes a segment off the course, as if it was never put there. It doesn't have a distance until it's put back on. Loops
        /// that start at it and the points in a loop come off with it, since where they go depends on it.
        /// </summary>
        public void Remove(CoursePin pin)
        {
            pin.Place = null;
            pin.ByHand = null;
            pin.Removed = true;
            foreach (CoursePin other in Pins.Where(x => !x.Removed && ReferenceEquals(x.StartsAt ?? x.InLoop, pin.Segment)))
            {
                Remove(other);
            }
        }

        /// <summary>
        /// Finds the segments that are at a place on the map.
        /// </summary>
        public List<CoursePin> PinsAt(Location place, double meters)
        {
            return Pins.FindAll(x => Spot(x) is Location spot && RoadNetwork.Haversine(spot, place) <= meters);
        }

        // Takes off loops that don't have anywhere to start, and points in loops that aren't on the line.
        private void Settle()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (CoursePin pin in Pins.Where(x => null != x.Place))
                {
                    if (null != (pin.StartsAt ?? pin.InLoop) && null == Find(pin.StartsAt ?? pin.InLoop)?.Place)
                    {
                        pin.Place = null;
                        pin.ByHand = null;
                        changed = true;
                    }
                }
            }
        }

        /// <summary>
        /// Takes every pin off, so they go by their segment's distance.
        /// </summary>
        public void TakeOff()
        {
            foreach (CoursePin pin in Pins)
            {
                pin.Place = null;
                pin.ByHand = null;
            }
        }

        private static bool Same(Location one, Location two)
        {
            return one.Latitude.Equals(two.Latitude) && one.Longitude.Equals(two.Longitude);
        }

        private static double Closest(List<double> passes, double along)
        {
            return passes.MinBy(x => Math.Abs(x - along));
        }

        /// <summary>
        /// Finds how far along the course a spot is. A course that goes past it more than once has one for each time.
        /// </summary>
        public List<double> Passes(Location spot)
        {
            return Passes(spot, 0, line.Count - 1);
        }

        // Only looks at the line between two of its points.
        private List<double> Passes(Location spot, int first, int last)
        {
            if (first >= last)
            {
                return [alongs[Math.Clamp(first, 0, alongs.Count - 1)]];
            }
            List<(double Along, double Away)> closest = [];
            double shrink = Math.Cos(spot.Latitude * Math.PI / 180);
            for (int i = first; i < last; i++)
            {
                double ax = (line[i].Longitude - spot.Longitude) * shrink, ay = line[i].Latitude - spot.Latitude;
                double dx = (line[i + 1].Longitude - line[i].Longitude) * shrink, dy = line[i + 1].Latitude - line[i].Latitude;
                double lengthSquared = dx * dx + dy * dy;
                double fraction = 0 < lengthSquared ? Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1) : 0;
                closest.Add((
                    alongs[i] + (alongs[i + 1] - alongs[i]) * fraction,
                    RoadNetwork.Haversine(spot, Between(line[i], line[i + 1], fraction))
                    ));
            }
            double limit = closest.Min(x => x.Away) + SAME_PLACE_METERS;
            List<double> output = [];
            double previous = double.MinValue, bestAway = 0;
            foreach ((double along, double away) in closest.Where(x => x.Away <= limit))
            {
                if (0 == output.Count || SAME_PASS_METERS < along - previous)
                {
                    output.Add(along);
                    bestAway = away;
                }
                else if (away < bestAway)
                {
                    output[^1] = along;
                    bestAway = away;
                }
                previous = along;
            }
            return output;
        }

        private static Location Between(Location from, Location to, double fraction)
        {
            return new Location(
                from.Latitude + (to.Latitude - from.Latitude) * fraction,
                from.Longitude + (to.Longitude - from.Longitude) * fraction
                );
        }

        private static Location SpotOn(List<Location> line, List<double> alongs, double along)
        {
            for (int i = 0; i + 1 < line.Count; i++)
            {
                double piece = alongs[i + 1] - alongs[i];
                if (along <= alongs[i + 1] && 0 < piece)
                {
                    return Between(line[i], line[i + 1], Math.Clamp((along - alongs[i]) / piece, 0, 1));
                }
            }
            return line[^1];
        }

        /// <summary>
        /// Finds where a pin is.
        /// </summary>
        /// <returns>Its place on the line, or null if it isn't on the course.</returns>
        public Location? Spot(CoursePin pin)
        {
            double? along = Along(pin);
            return null == along ? null : SpotOn(line, alongs, along.Value);
        }

        // A pin that hasn't been put anywhere is where its segment's distance falls on the line.
        private double? Along(CoursePin pin)
        {
            double? output = null;
            if (!HasLine)
            {
                return output;
            }
            CourseFit fit = Fit();
            if (null != pin.Place)
            {
                output = pin.Along;
            }
            else if (pin.Segment.IsLoop || null != pin.InLoop)
            {
                CourseFit.LoopSpan? loop = fit.Loops.Find(x => ReferenceEquals(x.Pin.Segment, pin.InLoop ?? pin.Segment));
                // The first crossing of a loop's own reader, with no distance, is where a loop from the start line starts.
                if (null != loop && !pin.Removed && null != pin.InLoop && null == loop.Pin.StartsAt && 0 >= pin.TypedMeters
                    && pin.Segment.LocationId == pin.InLoop.LocationId && 1 == pin.Segment.Occurrence)
                {
                    output = fit.AlongAt(loop.Once);
                }
                else if (null != loop && 0 < pin.TypedMeters && pin.TypedMeters <= loop.Length + 0.01)
                {
                    output = fit.AlongAt(loop.Once + pin.TypedMeters);
                }
            }
            else if (0 < pin.TypedMeters && fit.FromMeters(pin.TypedMeters) is double once)
            {
                output = fit.AlongAt(once);
            }
            return output;
        }

        /// <summary>
        /// How far a pin is in meters: how long a loop is, how far into its loop a point in one is, and how far into the course
        /// anything else is.
        /// </summary>
        /// <returns>The distance, or null if it isn't on the course.</returns>
        public double? Distance(CoursePin pin)
        {
            double? along = Along(pin);
            if (null == along)
            {
                return null;
            }
            double? output = null == pin.Place ? pin.TypedMeters : pin.ByHand;
            if (null == output)
            {
                CourseFit fit = Fit();
                CourseFit.LoopSpan? loop = fit.Loops.Find(x => ReferenceEquals(x.Pin.Segment, pin.InLoop ?? pin.Segment));
                output = pin.Segment.IsLoop ? loop?.Length
                    : null == pin.InLoop ? fit.MetersAt(along.Value)
                    : null == loop ? null
                    : Math.Max(0, fit.OnceAt(along.Value) - loop.Once);
            }
            return output;
        }

        /// <summary>
        /// How many meters into the course a spot on the line is.
        /// </summary>
        public double DistanceAt(double along)
        {
            return Fit().MetersAt(along);
        }

        /// <summary>
        /// The part of the line a loop is on.
        /// </summary>
        /// <returns>Where it starts and finishes, or null if it isn't on the course.</returns>
        public (double Start, double End)? Part(CoursePin loop)
        {
            if (!HasLine || Fit() is not CourseFit fit || fit.Loops.Find(x => x.Pin == loop) is not CourseFit.LoopSpan span)
            {
                return null;
            }
            double? start = fit.AlongAt(span.Once), end = fit.AlongAt(span.Once + span.Length);
            return null == start || null == end ? null : (start.Value, end.Value);
        }

        /// <summary>
        /// The line between two spots on it.
        /// </summary>
        public List<Location> LineBetween(double from, double to)
        {
            return [SpotOn(line, alongs, from), .. line.Where((_, i) => alongs[i] > from && alongs[i] < to), SpotOn(line, alongs, to)];
        }

        /// <summary>
        /// Finds the part of the line a pin can go on. A point in a loop has to be on the loop, and a loop finishes after it starts.
        /// </summary>
        /// <returns>Where it starts and ends, or null if the loop, or what it starts at, isn't on the course yet.</returns>
        public (double Least, double Most)? Room(CoursePin pin)
        {
            if (null != pin.InLoop)
            {
                return Find(pin.InLoop) is CoursePin loop ? Part(loop) : null;
            }
            double? start = null == pin.StartsAt ? 0 : Find(pin.StartsAt) is CoursePin at ? Along(at) : null;
            return !HasLine || null == start ? null : (start.Value, LengthMeters);
        }

        /// <summary>
        /// Finds what's wrong with where the segments are, since they can't be scored that way.
        /// </summary>
        /// <returns>What has to be fixed, or "" if nothing does.</returns>
        public string Problem()
        {
            if (!HasLine)
            {
                return "";
            }
            foreach (CoursePin loop in Pins.Where(x => x.Segment.IsLoop && null != x.Place))
            {
                if (loop.Along <= (Fit().StartAlong(loop) ?? 0) + LOOP_END_METERS)
                {
                    return $"{loop.Segment.Name} has to finish further along the course than it starts.";
                }
            }
            foreach (CoursePin loop in Pins.Where(x => x.Segment.IsLoop))
            {
                if (Part(loop) is not (double start, double end))
                {
                    continue;
                }
                foreach (CoursePin pin in Pins.Where(x => null != x.Place && x != loop))
                {
                    if (ReferenceEquals(pin.InLoop, loop.Segment) && (pin.Along < start - LOOP_END_METERS || pin.Along > end + LOOP_END_METERS))
                    {
                        return $"{pin.Segment.Name} is a point in {loop.Segment.Name}, but it's on a different part of the course.";
                    }
                    if (null == pin.InLoop && pin.Along > start + LOOP_END_METERS && pin.Along < end - LOOP_END_METERS)
                    {
                        return $"{pin.Segment.Name} is partway through {loop.Segment.Name}. Move it, or make it a point in the loop on the Segments page.";
                    }
                }
            }
            return "";
        }

        /// <summary>
        /// Puts a pin on the line. What a loop starts at, and the loop a point is in, are kept where they are on it too.
        /// </summary>
        /// <returns>False if there's nowhere on the line it can go yet. Nothing's changed then.</returns>
        public bool Put(CoursePin pin, double along)
        {
            if (null == Room(pin) || !Keep(pin.StartsAt ?? pin.InLoop))
            {
                return false;
            }
            Place(pin, along);
            return true;
        }

        private void Place(CoursePin pin, double along)
        {
            pin.Removed = false;
            pin.Along = Math.Clamp(along, 0, LengthMeters);
            pin.Place = SpotOn(line, alongs, pin.Along);
        }

        // Puts a segment that's only where its distance says it is on the line there. The distance was typed, so it's kept.
        private bool Keep(Segment? segment)
        {
            CoursePin? pin = Find(segment);
            if (null == pin || null != pin.Place)
            {
                return true;
            }
            double? along = Along(pin);
            if (null == along || !Keep(pin.StartsAt ?? pin.InLoop))
            {
                return false;
            }
            Place(pin, along.Value);
            pin.ByHand = pin.TypedMeters;
            return true;
        }

        /// <summary>
        /// Puts a pin at the closest spot on the line to where it's being dragged. Where the course goes past more than
        /// once, it stays on the same time past.
        /// </summary>
        public void Drag(CoursePin pin, Location to)
        {
            if (Room(pin) is not (double least, double most))
            {
                return;
            }
            List<double> passes = Passes(to);
            List<double> inside = passes.FindAll(x => x >= least && x <= most);
            double along = Closest(0 < inside.Count ? inside : passes, Along(pin) ?? least);
            Put(pin, Math.Clamp(along, least, most));
        }

        /// <summary>
        /// Finds the distances a pin's can be between when it's set by hand, so the segments stay in order.
        /// </summary>
        public (double Least, double Most) Limits(CoursePin pin)
        {
            return Fit(pin).Limits(pin, Along(pin) ?? 0);
        }

        /// <summary>
        /// Sets a pin's distance by hand.
        /// </summary>
        /// <returns>False if it doesn't fit between the ones on each side of it.</returns>
        public bool SetByHand(CoursePin pin, double meters)
        {
            (double least, double most) = Limits(pin);
            double? along = Along(pin);
            if (null == along || meters <= least || meters >= most || !Put(pin, along.Value))
            {
                return false;
            }
            pin.ByHand = meters;
            return true;
        }

        /// <summary>
        /// The distance to save for a pin's segment, in the segment's unit. For a loop it's how long it is. It's only changed when the map says something
        /// different, so a more exact distance that was typed isn't rounded.
        /// </summary>
        public double SegmentDistance(CoursePin pin)
        {
            double output = pin.Typed;
            double? meters = Distance(pin);
            if (null == pin.Place || null == meters)
            {
                return output;
            }
            double unit = pin.Segment.UnitMeters;
            // A hundredth of a mile or kilometer, or a whole foot, yard or meter, is as close as a drawn line gets.
            int digits = null != pin.ByHand ? 4 : 1000 <= unit ? 2 : 0;
            double value = meters.Value / unit;
            if (Math.Abs(output - value) > Math.Pow(10, -digits) / 2)
            {
                output = Math.Round(value, digits);
            }
            return output;
        }

        /// <summary>
        /// Puts the segments that were on a saved course back where they were.
        /// </summary>
        public void Load(IEnumerable<CourseFile.SavedPin> saved)
        {
            if (!HasLine)
            {
                return;
            }
            // Loops go first, since the points in one are found by which loop it was.
            Dictionary<int, CoursePin> loops = [];
            foreach (CourseFile.SavedPin old in saved.OrderBy(x => 0 < x.Loop ? 0 : 1))
            {
                loops.TryGetValue(old.InLoop, out CoursePin? parent);
                if (0 < old.InLoop && null == parent)
                {
                    continue;
                }
                List<CoursePin> free = Pins.FindAll(x => null == x.Place && x.Segment.IsLoop == 0 < old.Loop && ReferenceEquals(x.InLoop, parent?.Segment));
                List<CoursePin> there = free.FindAll(x => x.Segment.LocationId == old.LocationId && x.Segment.Occurrence == old.Occurrence);
                // Loops at the same location usually have the same crossings.
                CoursePin? pin = there.Find(x => x.Segment.Name == old.Name)
                    ?? there.FirstOrDefault()
                    ?? free.Find(x => 0 < old.Name.Length && x.Segment.Name == old.Name);
                if (null == pin)
                {
                    continue;
                }
                Place(pin, old.Along);
                pin.ByHand = old.ByHand ? old.Meters : null;
                // A distance typed on the segments page since then was meant, so the map doesn't change it back.
                if (0 < pin.TypedMeters && 0.01 < Math.Abs(pin.TypedMeters - old.Meters))
                {
                    pin.ByHand = pin.TypedMeters;
                }
                if (0 < old.Loop)
                {
                    loops[old.Loop] = pin;
                }
            }
            Settle();
        }

        /// <summary>
        /// The pins to save with the course: the ones that were put somewhere. The rest go by their segment's distance.
        /// </summary>
        public List<CourseFile.SavedPin> ToSave()
        {
            List<CourseFile.SavedPin> output = [];
            List<Segment> loops = [.. Pins.Where(x => x.Segment.IsLoop).Select(x => x.Segment)];
            foreach (CoursePin pin in Pins.Where(x => null != x.Place && HasLine))
            {
                output.Add(new CourseFile.SavedPin(pin.Segment.Name, pin.Segment.LocationId, pin.Segment.Occurrence, Spot(pin)!, pin.Along,
                    SegmentDistance(pin) * pin.Segment.UnitMeters, null != pin.ByHand)
                {
                    Loop = loops.FindIndex(x => ReferenceEquals(x, pin.Segment)) + 1,
                    InLoop = loops.FindIndex(x => ReferenceEquals(x, pin.InLoop)) + 1,
                    Start = pin.Segment.IsLoop ? Fit().StartAlong(pin) ?? 0 : 0,
                    Times = pin.Segment.IsLoop ? pin.Times : 0,
                });
            }
            return output;
        }
    }
}
