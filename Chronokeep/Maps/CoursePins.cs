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
        // A loop's finish can be this far from its start, since a line isn't always drawn right back to where it was.
        internal const double LOOP_GAP_METERS = 50;
        // A distance that was typed is for a spot the map has within this many meters of it, or this much of the distance.
        private const double MATCH_METERS = 160.9344;
        private const double MATCH_PART = 0.05;
        // Segments can be this far into a loop they aren't in, or past the ends of one they are.
        private const double LOOP_END_METERS = 1;

        private List<Location> line = [];
        // How far along the line each of its points is.
        private List<double> alongs = [];

        /// <summary>How long the course is supposed to be, or 0 if that isn't known.</summary>
        public double OfficialMeters { get; set; } = officialMeters;

        public List<CoursePin> Pins { get; private set; } = [];

        public double LengthMeters => 0 < alongs.Count ? alongs[^1] : 0;

        /// <summary>Whether there's a line to put segments on.</summary>
        public bool HasLine => 0 < LengthMeters;

        /// <summary>Whether distances are fitted to the official one, instead of being measured as drawn.</summary>
        public bool Fitted => Fit().Fitted;

        /// <summary>How distances work out with the pins as they are now.</summary>
        public CourseFit Fit(CoursePin? without = null)
        {
            return new CourseFit(Pins, LengthMeters, OfficialMeters, without, laps);
        }

        public CoursePin? Find(Segment? segment)
        {
            return null == segment ? null : Pins.Find(x => ReferenceEquals(x.Segment, segment));
        }

        public CoursePins Copy()
        {
            return new CoursePins(OfficialMeters, laps)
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
            CloseLoops();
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
            return Pins.FindAll(x => (Spot(x) is Location shown && RoadNetwork.Haversine(shown, place) <= meters)
                || (LineSpot(x) is Location spot && RoadNetwork.Haversine(spot, place) <= meters));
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

        // Only looks at the line between two of its points. The line has to be within a distance of the spot, or as close as it gets.
        private List<double> Passes(Location spot, int first, int last, double? within = null)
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
            double limit = within ?? closest.Min(x => x.Away) + SAME_PLACE_METERS;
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
        /// Finds where a pin is shown. A loop's start and finish are both shown between the two, since the line doesn't always come
        /// back to the exact same spot.
        /// </summary>
        /// <returns>Its place on the map, or null if it isn't on the course.</returns>
        public Location? Spot(CoursePin pin)
        {
            Location? output = LineSpot(pin);
            CoursePin? start = Start(pin);
            if (null != output && (null != start || pin.Segment.IsLoop))
            {
                Location? together = StartSpot(start);
                Location? from = null == start ? SpotOn(line, alongs, 0) : LineSpot(start);
                output = null != together && null != from && RoadNetwork.Haversine(from, output) <= LOOP_GAP_METERS ? together : output;
            }
            return output;
        }

        /// <summary>
        /// Finds where the start of loops is shown.
        /// </summary>
        /// <param name="start">What they start at, or null for the start line.</param>
        /// <returns>The middle of where they start and finish, or null if the start isn't on the course.</returns>
        public Location? StartSpot(CoursePin? start)
        {
            Location? from = !HasLine ? null : null == start ? SpotOn(line, alongs, 0) : LineSpot(start);
            if (null == from)
            {
                return null;
            }
            List<Location> spots = [from];
            foreach (CoursePin loop in Pins.Where(x => x.Segment.IsLoop && Start(x) == start))
            {
                if (LineSpot(loop) is Location finish && RoadNetwork.Haversine(from, finish) <= LOOP_GAP_METERS)
                {
                    spots.Add(finish);
                }
            }
            return new Location(spots.Average(x => x.Latitude), spots.Average(x => x.Longitude));
        }

        /// <summary>
        /// Finds where a loop that was put on the line starts and finishes on it.
        /// </summary>
        /// <returns>How far along the line each is, or null if it isn't on it.</returns>
        public (double Start, double Finish)? Ends(CoursePin loop)
        {
            return HasLine && null != loop.Place && Fit().StartAlong(loop) is double start && start < loop.Along ? (start, loop.Along) : null;
        }

        /// <summary>
        /// Puts a loop's start or finish right at a spot on the line, after the line was changed to go through it.
        /// </summary>
        public void MoveTo(CoursePin pin, double along)
        {
            Place(pin, along);
        }

        // Finds what a loop starts at. For one that starts where another finishes, it's what the first one starts at.
        private CoursePin? Start(CoursePin pin)
        {
            CoursePin? output = pin;
            while (null != output && output.Segment.IsLoop)
            {
                output = Find(output.StartsAt);
            }
            return output;
        }

        // Where a pin is on the line.
        private Location? LineSpot(CoursePin pin)
        {
            double? along = Along(pin);
            return null == along ? null : SpotOn(line, alongs, along.Value);
        }

        // A pin that hasn't been put anywhere is where its segment's distance falls on the line.
        public double? Along(CoursePin pin)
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
        /// Finds where a loop can finish: each time the course comes back to where it starts.
        /// </summary>
        /// <returns>How far along the line each one is. There aren't any if it doesn't come back, or it isn't known where it starts.</returns>
        public List<double> Finishes(CoursePin loop)
        {
            List<double> output = [];
            if (Room(loop) is (double start, _))
            {
                output = Returns(start, SAME_PLACE_METERS);
                if (0 == output.Count)
                {
                    output = Returns(start, LOOP_GAP_METERS);
                }
            }
            return output;
        }

        /// <summary>
        /// Checks if the course comes back to a spot on it, so a loop could start there.
        /// </summary>
        public bool ComesBack(double along)
        {
            return 0 < Returns(along, SAME_PLACE_METERS).Count || 0 < Returns(along, LOOP_GAP_METERS).Count;
        }

        /// <summary>
        /// Puts the finishes of loops that aren't on the course yet where it first comes back to their starts. Ones that were taken
        /// off stay off.
        /// </summary>
        public void AddFinishes()
        {
            // While it's being drawn, a line that's only getting close isn't back yet.
            foreach (CoursePin loop in Pins.Where(x => x.Segment.IsLoop && !x.Removed && null == Along(x)))
            {
                if ((null == loop.StartsAt || null != Find(loop.StartsAt)?.Place) && Room(loop) is (double start, _)
                    && Returns(start, SAME_PLACE_METERS) is List<double> finishes && 0 < finishes.Count)
                {
                    Place(loop, finishes[0]);
                }
            }
        }

        // Finds each time the course comes back to within a distance of a spot on it.
        private List<double> Returns(double along, double within)
        {
            return Passes(SpotOn(line, alongs, along), 0, line.Count - 1, within).FindAll(x => x > along + within);
        }

        // Whether a loop that's on the line finishes where it starts.
        private bool Closed(CoursePin loop)
        {
            return null != loop.Place && Fit().StartAlong(loop) is double start
                && RoadNetwork.Haversine(loop.Place, SpotOn(line, alongs, start)) <= SAME_PLACE_METERS;
        }

        // Moves the loops' finishes to where the course comes back to their starts. One that it doesn't come back to is left where it is.
        private void CloseLoops()
        {
            // Loops are in course order, and one can start where another finishes.
            foreach (CoursePin loop in Pins.Where(x => x.Segment.IsLoop && null != x.Place))
            {
                List<double> finishes = Finishes(loop);
                if (0 < finishes.Count)
                {
                    Place(loop, Closest(finishes, loop.Along));
                }
            }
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
                if (LOOP_GAP_METERS < RoadNetwork.Haversine(loop.Place!, SpotOn(line, alongs, Fit().StartAlong(loop) ?? 0)))
                {
                    return $"{loop.Segment.Name} has to finish where it starts, but the course doesn't come back to that spot.";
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
        /// Puts a pin on the line. What a loop starts at, and the loop a point is in, are kept where they are on it too. A loop
        /// finishes where it starts, so it goes to the closest time the course comes back there.
        /// </summary>
        /// <returns>False if there's nowhere on the line it can go yet. Nothing's changed then.</returns>
        public bool Put(CoursePin pin, double along)
        {
            List<double> finishes = pin.Segment.IsLoop ? Finishes(pin) : [];
            if (null == Room(pin) || (pin.Segment.IsLoop && 0 == finishes.Count) || !Keep(pin.StartsAt ?? pin.InLoop))
            {
                return false;
            }
            bool added = null == pin.Place;
            Place(pin, pin.Segment.IsLoop ? Closest(finishes, along) : along);
            CloseLoops();
            FinishFrom(pin, added);
            return true;
        }

        // Puts the finishes of loops that start at a pin where the course first comes back to it, if they aren't on the course. Ones
        // that were taken off are only put back when what they start at is.
        private void FinishFrom(CoursePin start, bool added)
        {
            foreach (CoursePin loop in Pins.Where(x => ReferenceEquals(x.StartsAt, start.Segment) && null == Along(x) && (added || !x.Removed)))
            {
                List<double> finishes = Finishes(loop);
                if (0 < finishes.Count)
                {
                    Place(loop, finishes[0]);
                    FinishFrom(loop, added);
                }
            }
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
        /// once, it stays on the same time past. A loop's start and finish are in the same place, so dragging one takes the other
        /// along, and they only go where the course comes back to.
        /// </summary>
        public void Drag(CoursePin pin, Location to)
        {
            if (pin.Segment.IsLoop)
            {
                DragFinish(pin, to);
                return;
            }
            if (Room(pin) is not (double least, double most))
            {
                return;
            }
            List<double> passes = Passes(to);
            List<double> inside = passes.FindAll(x => x >= least && x <= most);
            double along = Math.Clamp(Closest(0 < inside.Count ? inside : passes, Along(pin) ?? least), least, most);
            if (!Pins.Exists(x => ReferenceEquals(x.StartsAt, pin.Segment) && Closed(x)) || 0 < Returns(along, SAME_PLACE_METERS).Count)
            {
                Put(pin, along);
            }
        }

        // Moves a loop's start and finish to where the course goes past a spot twice. Nothing's moved where it doesn't.
        private void DragFinish(CoursePin loop, Location to)
        {
            CoursePin? start = Find(loop.StartsAt);
            double? startAlong = null == start ? 0 : Along(start), along = Along(loop);
            if (null == startAlong || null == along)
            {
                return;
            }
            double finish = Closest(Passes(to), along.Value);
            if (null == start || start.Segment.IsLoop)
            {
                // It starts somewhere that isn't its own to move.
                Put(loop, finish);
                return;
            }
            // Finds the spot on the way back first, then the time past it that's closest to where the loop starts now.
            List<double> before = Passes(SpotOn(line, alongs, finish), 0, line.Count - 1, SAME_PLACE_METERS).FindAll(x => x < finish - SAME_PLACE_METERS);
            if (0 < before.Count)
            {
                Put(start, Closest(before, startAlong.Value));
                Put(loop, finish);
            }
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
            if (null == along || meters <= least || meters >= most)
            {
                return false;
            }
            if (!Put(pin, along.Value))
            {
                // A loop's length can be set before the rest of it is drawn.
                if (!pin.Segment.IsLoop || !Keep(pin.StartsAt))
                {
                    return false;
                }
                Place(pin, along.Value);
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

        private static bool Matches(double measured, double typed)
        {
            return Math.Abs(measured - typed) <= Math.Max(MATCH_METERS, typed * MATCH_PART);
        }

        /// <summary>
        /// Finds the spots on the line a pin could be at without moving on the map: each time the course goes past it, or for a
        /// loop each time it comes back to where it starts.
        /// </summary>
        /// <returns>How far along the line each one is, in order.</returns>
        public List<double> Choices(CoursePin pin)
        {
            if (pin.Segment.IsLoop)
            {
                return Finishes(pin);
            }
            return LineSpot(pin) is Location spot && Room(pin) is (double least, double most)
                ? Passes(spot).FindAll(x => x >= least - LOOP_END_METERS && x <= most + LOOP_END_METERS)
                : [];
        }

        /// <summary>
        /// Finds what a pin's distance would be at a spot on the line, going by the map.
        /// </summary>
        public double? DistanceIfAt(CoursePin pin, double along)
        {
            CoursePins moved = Copy();
            CoursePin copy = moved.Find(pin.Segment)!;
            moved.Place(copy, along);
            copy.ByHand = null;
            return moved.Distance(copy);
        }

        /// <summary>
        /// Gives a pin on the line the distance that was typed for its segment. It goes to the time past its spot that's closest to
        /// that distance, or to where the distance is on the line if none of them are close.
        /// </summary>
        /// <returns>False if the distance isn't anywhere on the line, so it was left where it was.</returns>
        public bool Match(CoursePin pin, double meters)
        {
            if (!pin.Segment.IsLoop)
            {
                List<(double Along, double Away)> choices = [.. Choices(pin).Select(x => (x, Math.Abs((DistanceIfAt(pin, x) ?? double.MaxValue) - meters)))];
                double along = 0 < choices.Count ? choices.MinBy(x => x.Away).Along : pin.Along;
                if (!Matches(DistanceIfAt(pin, along) ?? double.MaxValue, meters))
                {
                    Location? place = pin.Place;
                    pin.Place = null;
                    pin.ByHand = null;
                    if (null != Along(pin))
                    {
                        return true;
                    }
                    pin.Place = place;
                    pin.ByHand = meters;
                    return false;
                }
                Place(pin, along);
            }
            pin.ByHand = meters;
            return true;
        }

        /// <summary>
        /// Goes back to segments' distances from before the map was opened. The others keep theirs too.
        /// </summary>
        public void KeepSaved(List<CoursePin> changed)
        {
            foreach (CoursePin pin in changed)
            {
                pin.Removed = false;
                if (null != pin.Place)
                {
                    Match(pin, pin.TypedMeters);
                }
            }
            Settle();
            KeepTyped(Pins);
        }

        // Sets distances by hand where the map would change one that's already there.
        private void KeepTyped(IEnumerable<CoursePin> pins)
        {
            // Loops go first, since the points in them are measured from where they start.
            foreach (CoursePin pin in pins.Where(x => null != x.Place && null == x.ByHand && 0 < x.Typed).OrderBy(x => x.Segment.IsLoop ? 0 : 1))
            {
                if (!SegmentDistance(pin).Equals(pin.Typed))
                {
                    pin.ByHand = pin.TypedMeters;
                }
            }
        }

        /// <summary>
        /// Puts the segments that were on a saved course back where they were.
        /// </summary>
        /// <returns>The ones whose distance was changed since then to one that isn't on the course.</returns>
        public List<CoursePin> Load(IEnumerable<CourseFile.SavedPin> saved)
        {
            List<CoursePin> output = [];
            if (!HasLine)
            {
                return output;
            }
            List<CoursePin> typed = [];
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
                if (0 < pin.TypedMeters && 0.01 < Math.Abs(pin.TypedMeters - old.Meters))
                {
                    pin.ByHand = pin.Segment.IsLoop ? pin.TypedMeters : null;
                    typed.Add(pin);
                }
                if (0 < old.Loop)
                {
                    loops[old.Loop] = pin;
                }
            }
            // A distance typed on the segments page since then was meant, so the map doesn't change it back.
            output.AddRange(typed.Where(x => !Match(x, x.TypedMeters)));
            Settle();
            if (0 < typed.Count)
            {
                // The line is fitted to what was typed, which would move the rest.
                KeepTyped(Pins);
            }
            return output;
        }

        // Puts the segments that are only where their distance says they are on the line there, without changing their distances.
        private void PutShown()
        {
            List<(CoursePin Pin, double Along)> shown = [];
            foreach (CoursePin pin in Pins.Where(x => null == x.Place))
            {
                if (Along(pin) is not double along)
                {
                    continue;
                }
                if (pin.Segment.IsLoop)
                {
                    // One that doesn't finish where it starts isn't ready to be put anywhere.
                    List<double> finishes = Finishes(pin);
                    if (0 == finishes.Count || !Matches(Closest(finishes, along), along))
                    {
                        continue;
                    }
                    along = Closest(finishes, along);
                }
                shown.Add((pin, along));
            }
            foreach ((CoursePin pin, double along) in shown)
            {
                Place(pin, along);
            }
            Settle();
            KeepTyped(shown.Select(x => x.Pin));
        }

        /// <summary>
        /// The pins to save with the course: all of the ones that are shown on it, whether they were put there or only go by
        /// their segment's distance.
        /// </summary>
        public List<CourseFile.SavedPin> ToSave()
        {
            CoursePins all = Copy();
            if (HasLine)
            {
                all.PutShown();
            }
            return all.Placed();
        }

        private List<CourseFile.SavedPin> Placed()
        {
            List<CourseFile.SavedPin> output = [];
            List<Segment> loops = [.. Pins.Where(x => x.Segment.IsLoop).Select(x => x.Segment)];
            foreach (CoursePin pin in Pins.Where(x => null != x.Place && HasLine))
            {
                output.Add(new CourseFile.SavedPin(pin.Segment.Name, pin.Segment.LocationId, pin.Segment.Occurrence, SpotOn(line, alongs, pin.Along), pin.Along,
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
