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
    /// A segment on the course map.
    /// </summary>
    internal class CoursePin(Segment segment)
    {
        public Segment Segment { get; } = segment;
        /// <summary>Where it was put on the map, or null if it's only where its distance says it is.</summary>
        public Location? Place { get; set; }
        /// <summary>How many meters along the drawn line it is. Only used once it's been put somewhere.</summary>
        public double Along { get; set; }
        /// <summary>The distance in meters set by hand, or null to go by the map.</summary>
        public double? ByHand { get; set; }

        public CoursePin Copy()
        {
            return new CoursePin(Segment) { Place = Place, Along = Along, ByHand = ByHand };
        }
    }

    /// <summary>
    /// The segments on a course, and how far along it each one is. The drawn line is never quite as long as the official
    /// distance, so distances are fitted to it, and to any that were set by hand.
    /// </summary>
    /// <param name="officialMeters">How long the course is supposed to be, or 0 if that isn't known.</param>
    internal class CoursePins(double officialMeters)
    {
        // A line further than this from the official distance, as a part of it, is most likely not finished. It's measured as drawn.
        private const double FIT_LIMIT = 0.1;
        // The line passing this much further away than the closest it gets is another time past the same place.
        private const double SAME_PLACE_METERS = 15;
        // Parts of the line further apart than this, going along it, are different times past a place.
        private const double SAME_PASS_METERS = 50;
        // A pin further than this from where it was put isn't on the line anymore.
        private const double OFF_LINE_METERS = 30;

        private List<Location> line = [];
        // How far along the line each of its points is.
        private List<double> alongs = [];

        public List<CoursePin> Pins { get; private set; } = [];

        public double LengthMeters => 0 < alongs.Count ? alongs[^1] : 0;

        /// <summary>Whether there's a line to put segments on.</summary>
        public bool HasLine => 0 < LengthMeters;

        /// <summary>Whether distances are fitted to the official one, instead of being measured as drawn.</summary>
        public bool Fitted => 0 < officialMeters && Math.Abs(LengthMeters - officialMeters) <= officialMeters * FIT_LIMIT;

        public CoursePins Copy()
        {
            return new CoursePins(officialMeters)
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
            if (null != pin.Place)
            {
                output = pin.Along;
            }
            else if (0 < pin.Segment.CumulativeMeters)
            {
                List<(double Along, double Meters)> anchors = Anchors();
                for (int i = 0; i + 1 < anchors.Count && null == output; i++)
                {
                    if (pin.Segment.CumulativeMeters <= anchors[i + 1].Meters)
                    {
                        double fraction = (pin.Segment.CumulativeMeters - anchors[i].Meters) / (anchors[i + 1].Meters - anchors[i].Meters);
                        output = anchors[i].Along + (anchors[i + 1].Along - anchors[i].Along) * fraction;
                    }
                }
            }
            return output;
        }

        /// <summary>
        /// How many meters into the course a pin is.
        /// </summary>
        /// <returns>The distance, or null if it isn't on the course.</returns>
        public double? Distance(CoursePin pin)
        {
            double? along = Along(pin);
            if (null == along)
            {
                return null;
            }
            return null == pin.Place ? pin.Segment.CumulativeMeters : pin.ByHand ?? DistanceAt(along.Value);
        }

        /// <summary>
        /// How many meters into the course a spot on the line is.
        /// </summary>
        public double DistanceAt(double along)
        {
            List<(double Along, double Meters)> anchors = Anchors();
            int i = 0;
            while (i + 2 < anchors.Count && along > anchors[i + 1].Along)
            {
                i++;
            }
            double fraction = Math.Clamp((along - anchors[i].Along) / (anchors[i + 1].Along - anchors[i].Along), 0, 1);
            return anchors[i].Meters + (anchors[i + 1].Meters - anchors[i].Meters) * fraction;
        }

        /// <summary>
        /// The places on the line whose distances are known: the start, pins set by hand, and the end. Everything between
        /// two of them is fitted to them.
        /// </summary>
        /// <param name="without">A pin to leave out.</param>
        private List<(double Along, double Meters)> Anchors(CoursePin? without = null)
        {
            List<(double Along, double Meters)> output = [(0, 0)];
            foreach (CoursePin pin in Pins.Where(x => null != x.Place && null != x.ByHand && x != without).OrderBy(x => x.Along))
            {
                // One that's been moved past another doesn't fit, so it only counts for itself.
                if (pin.Along > output[^1].Along && pin.Along < LengthMeters && pin.ByHand > output[^1].Meters)
                {
                    output.Add((pin.Along, pin.ByHand!.Value));
                }
            }
            double end = Fitted ? officialMeters : LengthMeters;
            if (end <= output[^1].Meters)
            {
                end = output[^1].Meters + LengthMeters - output[^1].Along;
            }
            output.Add((LengthMeters, end));
            return output;
        }

        /// <summary>
        /// Puts a pin on the line.
        /// </summary>
        public void Put(CoursePin pin, double along)
        {
            pin.Along = Math.Clamp(along, 0, LengthMeters);
            pin.Place = SpotOn(line, alongs, pin.Along);
        }

        /// <summary>
        /// Puts a pin at the closest spot on the line to where it's being dragged. Where the course goes past more than
        /// once, it stays on the same time past.
        /// </summary>
        public void Drag(CoursePin pin, Location to)
        {
            Put(pin, Closest(Passes(to), Along(pin) ?? 0));
        }

        /// <summary>
        /// Finds the distances a pin's can be between when it's set by hand, so the segments stay in order.
        /// </summary>
        public (double Least, double Most) Limits(CoursePin pin)
        {
            double along = Along(pin) ?? 0;
            List<(double Along, double Meters)> anchors = Anchors(pin);
            double least = anchors.Where(x => x.Along <= along).Max(x => x.Meters);
            // An unfinished line's end doesn't say how far the course goes.
            double most = anchors.Where((x, i) => x.Along > along && (Fitted || i + 1 < anchors.Count)).Select(x => x.Meters).DefaultIfEmpty(double.MaxValue).Min();
            return (least, most);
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
            Put(pin, along.Value);
            pin.ByHand = meters;
            return true;
        }

        /// <summary>
        /// The distance to save for a pin's segment, in the segment's unit. It's only changed when the map says something
        /// different, so a more exact distance that was typed isn't rounded.
        /// </summary>
        public double SegmentDistance(CoursePin pin)
        {
            double output = pin.Segment.CumulativeDistance;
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
            foreach (CourseFile.SavedPin old in saved)
            {
                List<CoursePin> free = Pins.FindAll(x => null == x.Place);
                CoursePin? pin = free.Find(x => x.Segment.LocationId == old.LocationId && x.Segment.Occurrence == old.Occurrence)
                    ?? free.Find(x => 0 < old.Name.Length && x.Segment.Name == old.Name);
                if (null == pin)
                {
                    continue;
                }
                Put(pin, old.Along);
                pin.ByHand = old.ByHand ? old.Meters : null;
                // A distance typed on the segments page since then was meant, so the map doesn't change it back.
                if (0 < pin.Segment.CumulativeMeters && 0.01 < Math.Abs(pin.Segment.CumulativeMeters - old.Meters))
                {
                    pin.ByHand = pin.Segment.CumulativeMeters;
                }
            }
        }

        /// <summary>
        /// The pins to save with the course: the ones that were put somewhere. The rest go by their segment's distance.
        /// </summary>
        public List<CourseFile.SavedPin> ToSave()
        {
            List<CourseFile.SavedPin> output = [];
            foreach (CoursePin pin in Pins.Where(x => null != x.Place && HasLine))
            {
                output.Add(new CourseFile.SavedPin(pin.Segment.Name, pin.Segment.LocationId, pin.Segment.Occurrence, Spot(pin)!, pin.Along,
                    SegmentDistance(pin) * pin.Segment.UnitMeters, null != pin.ByHand));
            }
            return output;
        }
    }
}
