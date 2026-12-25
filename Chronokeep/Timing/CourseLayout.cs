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
    /// Where each crossing of each reader falls on one distance's course: which segment it is, and which time through a loop.
    ///
    /// A normal segment is one crossing of a reader. A loop segment is a part of the course that's run more than once. Each
    /// reader it uses is crossed as many times in one time through as the loop says (its own occurrence at its start/finish
    /// reader, and the highest sub-segment occurrence at any other reader), starting after the last normal segment before the
    /// loop at that reader. So a loop crossing the finish twice, after a segment that's the first crossing of the finish, has
    /// a sub-segment on crossing 2 and finishes its first time through on crossing 3.
    ///
    /// A loop starts at the start, or where the segment or loop before it at its reader is, which <see cref="PlaceLoops"/> works
    /// out from the crossings. Nothing outside it can be partway through it.
    ///
    /// In a time based race without loop segments the whole course is the loop, run until time is up: the finish is crossed as
    /// many times in a lap as the distance's finish occurrence, and other readers as many times as their highest segment.
    /// </summary>
    public class CourseLayout
    {
        /// <summary>A crossing's segment (or SEGMENT_NONE/SEGMENT_FINISH) and the lap or time through a loop it's in (0 for none).</summary>
        public readonly record struct Spot(int SegmentId, int Loop);

        // Most times through a loop that are written out for distance based scoring.
        internal const int MAX_EXPANDED_LOOPS = 500;
        // Distances closer than this, in meters, are the same spot. Distances in different units don't convert exactly.
        private const double SAME_SPOT = 0.01;

        private sealed class LoopRun(Segment loop)
        {
            public readonly Segment Loop = loop;
            public readonly Dictionary<(int Location, int Position), Segment> Subs = [];
            // Crossings of each reader before the loop starts, and how many each time through.
            public readonly Dictionary<int, int> Before = [];
            public readonly Dictionary<int, int> Each = [];
            // A loop has to be run a set number of times. One that isn't, which saving doesn't allow, covers no crossings.
            public int Times => Math.Max(0, Loop.LoopCount);
            public int Last(int location) => Before[location] + Times * Each[location];
            public bool Covers(int location, int crossing) =>
                Each.ContainsKey(location) && crossing > Before[location] && crossing <= Last(location);
        }

        private readonly int scoringType;
        private readonly int finishOccurrence;
        // Normal segments that aren't in a loop, by reader and crossing.
        private readonly Dictionary<(int Location, int Occurrence), Segment> points = [];
        private readonly List<LoopRun> loops = [];
        // Loops whose first crossing, the first time through, is the start line.
        private readonly HashSet<int> fromStart = [];
        // Time based without loop segments: how many times each reader is crossed in a lap.
        private readonly Dictionary<int, int> perLap = [];

        /// <summary>Things that make the segments impossible to score. Saving should be stopped.</summary>
        public List<string> Errors { get; } = [];
        /// <summary>Things that will score, but might not be what was meant.</summary>
        public List<string> Warnings { get; } = [];
        public bool HasLoops => loops.Count > 0;
        /// <summary>
        /// Whether a loop starts at the start line: the first time through it, its point at 0 into it is the start, not a crossing of its reader.
        /// </summary>
        public bool StartsAtStartLine(int loopId) => fromStart.Contains(loopId);
        private bool Repeats => Constants.Timing.EVENT_TYPE_TIME == scoringType && loops.Count == 0;

        /// <param name="segments">The distance's segments: normal ones, loops and their sub-segments.</param>
        /// <param name="scoringType">How the distance is scored (distance, time or backyard).</param>
        /// <param name="finishOccurrence">The distance's finish occurrence. For time based, how many times the finish is crossed in a lap.</param>
        /// <param name="maxOccurrences">How many times each reader can be crossed, when known.</param>
        /// <param name="locationName">Names a reader for messages.</param>
        /// <param name="startReader">The reader the start is read on, from <see cref="StartReader"/>. Unknown, a loop is never taken to start at the start line.</param>
        public CourseLayout(IEnumerable<Segment> segments, int scoringType, int finishOccurrence,
            IReadOnlyDictionary<int, int>? maxOccurrences = null, Func<int, string>? locationName = null,
            int startReader = Constants.Timing.LOCATION_DUMMY)
        {
            this.scoringType = scoringType;
            this.finishOccurrence = Math.Max(1, finishOccurrence);
            locationName ??= id => id == Constants.Timing.LOCATION_FINISH ? "Finish" : $"Location {id}";
            List<Segment> all = [.. segments];
            foreach (Segment seg in all.Where(s => s is { IsLoop: false, IsSubSegment: false }))
            {
                points.TryAdd((seg.LocationId, seg.Occurrence), seg);
            }
            foreach (Segment loop in all.Where(s => s.IsLoop).OrderBy(Meters).ThenBy(s => s.Identifier))
            {
                LoopRun run = new(loop);
                int each = Math.Max(1, loop.Occurrence);
                run.Each[loop.LocationId] = each;
                foreach (Segment sub in all.Where(s => s.ParentId == loop.Identifier && !s.IsLoop))
                {
                    if (sub.Occurrence < 1)
                    {
                        Errors.Add($"{sub.Name} has to be at least the first crossing of {locationName(sub.LocationId)} in {loop.Name}.");
                        continue;
                    }
                    if (sub.LocationId == loop.LocationId && sub.Occurrence >= each)
                    {
                        Errors.Add($"{sub.Name} is crossing {sub.Occurrence} of {locationName(sub.LocationId)} in {loop.Name}, but {loop.Name} finishes on crossing {each} there.");
                        continue;
                    }
                    if (!run.Subs.TryAdd((sub.LocationId, sub.Occurrence), sub))
                    {
                        Errors.Add($"{sub.Name} and {run.Subs[(sub.LocationId, sub.Occurrence)].Name} are both crossing {sub.Occurrence} of {locationName(sub.LocationId)} in {loop.Name}.");
                        continue;
                    }
                    if (sub.LocationId != loop.LocationId)
                    {
                        run.Each[sub.LocationId] = Math.Max(run.Each.GetValueOrDefault(sub.LocationId), sub.Occurrence);
                    }
                }
                loops.Add(run);
            }
            // Where each loop starts at each of its readers: after the normal segments before it, and the loops before it.
            for (int i = 0; i < loops.Count; i++)
            {
                LoopRun run = loops[i];
                foreach (int location in run.Each.Keys)
                {
                    int before = points.Values
                        .Where(p => p.LocationId == location && Meters(p) <= Meters(run.Loop) + SAME_SPOT)
                        .Select(p => p.Occurrence)
                        .DefaultIfEmpty(0).Max();
                    for (int j = 0; j < i; j++)
                    {
                        if (loops[j].Each.ContainsKey(location))
                        {
                            before = Math.Max(before, loops[j].Last(location));
                        }
                    }
                    run.Before[location] = before;
                }
                // A loop that starts the course on the start reader, with a point at 0 into it on that reader, leaves from the
                // start line the first time through. The start read is that point, so the loop's first crossing of the reader
                // is the end of the first time through. Only when the loop has a length, so 0 is a distance that was set.
                if ((Constants.Timing.EVENT_TYPE_DISTANCE == scoringType || Constants.Timing.EVENT_TYPE_TIME == scoringType)
                    && run.Loop.LocationId == startReader
                    && run.Loop.CumulativeDistance <= 0
                    && run.Before[run.Loop.LocationId] == 0
                    && run.Subs.TryGetValue((run.Loop.LocationId, 1), out Segment? leaving)
                    && LeavesFromStart(run.Loop, leaving))
                {
                    run.Before[run.Loop.LocationId] = -1;
                    fromStart.Add(run.Loop.Identifier);
                }
                CheckLoop(run, maxOccurrences, locationName);
            }
            if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType || Constants.Timing.EVENT_TYPE_TIME == scoringType)
            {
                CheckWhereLoopsAre(locationName);
            }
            CheckType(locationName);
            if (Repeats)
            {
                foreach (Segment point in points.Values.Where(p => p.LocationId != Constants.Timing.LOCATION_FINISH))
                {
                    perLap[point.LocationId] = Math.Max(perLap.GetValueOrDefault(point.LocationId, 1), point.Occurrence);
                }
                perLap[Constants.Timing.LOCATION_FINISH] = this.finishOccurrence;
            }
        }

        private void CheckLoop(LoopRun run, IReadOnlyDictionary<int, int>? maxOccurrences, Func<int, string> locationName)
        {
            Segment loop = run.Loop;
            if (loop.LoopCount < 1)
            {
                Errors.Add($"{loop.Name} needs to be run at least once.");
            }
            if (loop.LoopCount > MAX_EXPANDED_LOOPS)
            {
                Errors.Add($"{loop.Name} is run {loop.LoopCount} times, the most is {MAX_EXPANDED_LOOPS}.");
            }
            if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType || Constants.Timing.EVENT_TYPE_TIME == scoringType)
            {
                if (loop.CumulativeDistance <= 0
                    && points.Values.Where(p => p.LocationId == loop.LocationId && p.Occurrence > 0 && p.CumulativeDistance <= 0).MaxBy(p => p.Occurrence) is { } before)
                {
                    Warnings.Add($"{before.Name} is before {loop.Name} but doesn't have a distance, so how far into the course {loop.Name} starts can't be worked out.");
                }
                if (loop.SegmentDistance <= 0)
                {
                    Warnings.Add($"{loop.Name} doesn't say how long it is, so the distances for each time through it can't be worked out.");
                }
            }
            foreach ((int location, int each) in run.Each)
            {
                int before = run.Before[location];
                foreach (Segment point in points.Values.Where(p => p.LocationId == location && p.Occurrence > Math.Max(0, before) && p.Occurrence <= run.Last(location)))
                {
                    Errors.Add($"{point.Name} is crossing {point.Occurrence} of {locationName(location)}, which is one of {loop.Name}'s crossings there ({Math.Max(1, before + 1)} to {run.Last(location)}).");
                }
                if (maxOccurrences != null && maxOccurrences.TryGetValue(location, out int max) && run.Last(location) > max)
                {
                    Errors.Add($"{loop.Name} needs {run.Last(location)} crossings of {locationName(location)}, but it only allows {max}.");
                }
            }
        }

        // Nothing outside a loop can be partway through it.
        private void CheckWhereLoopsAre(Func<int, string> locationName)
        {
            foreach (LoopRun run in loops)
            {
                Segment loop = run.Loop;
                double start = Meters(loop);
                double end = EndMeters(loop);
                foreach (Segment point in points.Values.Where(p => Meters(p) > start + SAME_SPOT && Meters(p) < end - SAME_SPOT).OrderBy(Meters))
                {
                    Errors.Add($"{point.Name} is {At(point, point.CumulativeDistance)} into the course, partway through {loop.Name}, which goes from {loop.CumulativeDistance:0.##} to {At(loop, End(loop))}. "
                        + $"Add it as a point in {loop.Name} or change its distance.");
                }
                // Loops are in the order they start in.
                foreach (Segment other in loops.Skip(loops.IndexOf(run) + 1).Select(r => r.Loop).Where(l => Meters(l) < end - SAME_SPOT))
                {
                    Errors.Add($"{other.Name} starts {At(other, other.CumulativeDistance)} into the course, before {loop.Name} is done at {At(loop, End(loop))}.");
                }
            }
        }

        private static string At(Segment seg, double distance) => $"{distance:0.##} {Constants.Distances.DistanceString(seg.DistanceUnit)}".Trim();

        private static double UnitMeters(Segment seg) =>
            Constants.Distances.Meters(seg.DistanceUnit) is > 0 and var meters ? meters : Constants.Distances.Meters(Constants.Distances.MILES);

        private static double Meters(Segment seg) => seg.CumulativeDistance * UnitMeters(seg);

        // Where a segment is, or where a loop is done, in its own unit.
        private static double End(Segment seg) =>
            seg.IsLoop ? seg.CumulativeDistance + (Math.Max(0, seg.LoopCount) * seg.SegmentDistance) : seg.CumulativeDistance;

        private static double EndMeters(Segment seg) => End(seg) * UnitMeters(seg);

        /// <summary>
        /// Puts each loop of a course where it starts: where the segment or loop before it at its reader is, or the start when
        /// nothing is. The crossings say which that is, since the loop takes the first ones in a row that no segment has. One
        /// that only fits past the last crossing goes on the first crossing without a segment, so what's in its way is an error.
        /// </summary>
        /// <param name="segments">One distance's segments. The loops' distances are changed.</param>
        /// <param name="finishOccurrence">The crossing of the finish a distance based race ends on.</param>
        /// <param name="maxOccurrences">How many times each reader can be crossed.</param>
        /// <returns>What each loop starts at, null for the start.</returns>
        public static Dictionary<Segment, Segment?> PlaceLoops(IReadOnlyCollection<Segment> segments, int scoringType, int finishOccurrence,
            IReadOnlyDictionary<int, int> maxOccurrences, int startReader)
        {
            Dictionary<Segment, Segment?> output = new(ReferenceEqualityComparer.Instance);
            // The last loop at each reader, and the crossing it's done on.
            Dictionary<int, (int Crossing, Segment Loop)> done = [];
            // Loops stay in the order they're in. New ones are counted down from a negative identifier.
            foreach (Segment loop in segments.Where(s => s.IsLoop).OrderBy(Meters).ThenBy(s => Math.Abs((long)s.Identifier)).ToList())
            {
                int location = loop.LocationId;
                List<Segment> there = [.. segments
                    .Where(s => s is { IsLoop: false, IsSubSegment: false, Occurrence: > 0 } && s.LocationId == location)
                    .OrderBy(s => s.Occurrence)];
                HashSet<int> taken = [.. there.Select(s => s.Occurrence)];
                int highest = there.Count > 0 ? there[^1].Occurrence : 0;
                int last = maxOccurrences.GetValueOrDefault(location, int.MaxValue);
                // A finish crossing before the last segment isn't set up for this course.
                if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType && Constants.Timing.LOCATION_FINISH == location && finishOccurrence >= highest)
                {
                    last = Math.Min(last, finishOccurrence);
                }
                int crossings = Math.Max(1, loop.Occurrence) * Math.Clamp(loop.LoopCount, 1, MAX_EXPANDED_LOOPS);
                bool fromStartLine = location == startReader && segments.Any(s => LeavesFromStart(loop, s));
                // The last crossing the loop would take if it started after another one.
                int LastAfter(int crossing) => crossing + crossings - (crossing == 0 && fromStartLine ? 1 : 0);
                bool hasLoop = done.TryGetValue(location, out (int Crossing, Segment Loop) before);
                List<(int Crossing, Segment? At)> places = [(hasLoop ? before.Crossing : 0, hasLoop ? before.Loop : null),
                    .. there.Where(s => !hasLoop || s.Occurrence > before.Crossing).Select(s => (s.Occurrence, (Segment?)s))];
                int place = places.FindIndex(p => LastAfter(p.Crossing) <= last && !taken.Any(t => t > p.Crossing && t <= LastAfter(p.Crossing)));
                if (place < 0)
                {
                    place = places.FindIndex(p => !taken.Contains(p.Crossing + 1));
                }
                (int start, Segment? at) = places[place];
                double distance = at == null ? 0 : at.DistanceUnit == loop.DistanceUnit ? End(at) : EndMeters(at) / UnitMeters(loop);
                // Converting between units doesn't change a loop that's already there.
                if (Math.Abs((distance * UnitMeters(loop)) - Meters(loop)) > SAME_SPOT)
                {
                    loop.CumulativeDistance = distance;
                }
                output[loop] = at;
                done[location] = (LastAfter(start), loop);
            }
            return output;
        }

        // Whether a segment is the point that makes a loop starting the course leave from the start line.
        private static bool LeavesFromStart(Segment loop, Segment point) =>
            point.ParentId == loop.Identifier && !point.IsLoop && point.LocationId == loop.LocationId && point.Occurrence == 1
            && point.CumulativeDistance <= 0 && loop.SegmentDistance > 0;

        private void CheckType(Func<int, string> locationName)
        {
            switch (scoringType)
            {
                case Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA:
                    // Each hour starts the course over, so the hour is the loop.
                    foreach (LoopRun run in loops)
                    {
                        Errors.Add($"{run.Loop.Name} can't be used in a backyard ultra: every hour is already a loop, so use normal segments for the points in it.");
                    }
                    foreach (Segment point in points.Values.Where(p => p.LocationId == Constants.Timing.LOCATION_FINISH))
                    {
                        Errors.Add($"{point.Name} can't be at the finish in a backyard ultra, every crossing there starts or finishes an hour.");
                    }
                    break;
                case Constants.Timing.EVENT_TYPE_TIME when loops.Count == 0:
                    foreach (Segment point in points.Values.Where(p => p.LocationId == Constants.Timing.LOCATION_FINISH))
                    {
                        if (point.Occurrence > finishOccurrence)
                        {
                            Errors.Add($"{point.Name} is crossing {point.Occurrence} of the finish, but a lap is {finishOccurrence} crossing{(finishOccurrence == 1 ? "" : "s")} of it.");
                        }
                        else if (point.Occurrence == finishOccurrence)
                        {
                            Warnings.Add($"{point.Name} is never used, crossing {point.Occurrence} of the finish is the end of a lap.");
                        }
                    }
                    break;
                case Constants.Timing.EVENT_TYPE_TIME:
                    if (finishOccurrence > 1)
                    {
                        Warnings.Add($"The finish occurrence ({finishOccurrence}) isn't used when there's a loop segment, the loop says how many times the finish is crossed.");
                    }
                    break;
                case Constants.Timing.EVENT_TYPE_DISTANCE:
                {
                    List<int> used = [.. points.Values.Where(p => p.LocationId == Constants.Timing.LOCATION_FINISH).Select(p => p.Occurrence)];
                    bool loopAtFinish = false;
                    foreach (LoopRun run in loops.Where(r => r.Times > 0 && r.Each.ContainsKey(Constants.Timing.LOCATION_FINISH)))
                    {
                        loopAtFinish = true;
                        used.Add(run.Last(Constants.Timing.LOCATION_FINISH));
                    }
                    // Without a loop, segments past the finish are normal: distances sharing segments finish on different crossings.
                    if (!loopAtFinish)
                    {
                        break;
                    }
                    int last = used.Max();
                    if (last > finishOccurrence)
                    {
                        Warnings.Add($"The segments use crossing {last} of the finish, but the distance finishes on crossing {finishOccurrence}.");
                    }
                    else if (last < finishOccurrence)
                    {
                        Warnings.Add($"The segments end on crossing {last} of the finish, but the distance finishes on crossing {finishOccurrence}, so there's more course after the last segment.");
                    }
                    break;
                }
            }
        }

        /// <summary>The segment and lap or loop for crossing number <paramref name="crossing"/> (from 1) of a reader.</summary>
        public Spot Locate(int location, int crossing)
        {
            if (crossing < 1)
            {
                return new(Constants.Timing.SEGMENT_NONE, 0);
            }
            if (Repeats)
            {
                int each = perLap.GetValueOrDefault(location, 1);
                int position = ((crossing - 1) % each) + 1;
                int lap = ((crossing - 1) / each) + 1;
                if (Constants.Timing.LOCATION_FINISH == location && position == each)
                {
                    return new(Constants.Timing.SEGMENT_FINISH, lap);
                }
                return new(points.TryGetValue((location, position), out Segment? point) ? point.Identifier : Constants.Timing.SEGMENT_NONE, lap);
            }
            Spot spot = InCourse(location, crossing);
            // In a time based race every crossing of the finish that isn't a point on the course is a lap.
            if (Constants.Timing.EVENT_TYPE_TIME == scoringType && Constants.Timing.LOCATION_FINISH == location && IsLap(spot))
            {
                int laps = 0;
                for (int i = 1; i <= crossing; i++)
                {
                    if (IsLap(InCourse(location, i)))
                    {
                        laps++;
                    }
                }
                return new(Constants.Timing.SEGMENT_FINISH, laps);
            }
            return spot;
        }

        /// <summary>
        /// The crossing a read at <paramref name="location"/> should be when the person was last seen on crossing
        /// <paramref name="seenCrossing"/> of <paramref name="seenLocation"/>. Reads are taken to be in order, so the next
        /// crossing is used unless they've already been seen past it, which means a read here was missed. Only time based
        /// laps without loop segments are worked out here, distance based scoring does it from the segment order. A point
        /// without a distance can't be put in order, so it never pushes a crossing forward.
        /// </summary>
        public int CatchUp(int location, int crossing, int seenLocation, int seenCrossing)
        {
            if (!Repeats || location == seenLocation || Order(seenLocation, seenCrossing) is not { } seen)
            {
                return crossing;
            }
            int each = perLap.GetValueOrDefault(location, 1);
            for (int next = crossing; next <= crossing + each; next++)
            {
                if (Order(location, next) is not { } here)
                {
                    return crossing;
                }
                if (here.CompareTo(seen) > 0)
                {
                    return next;
                }
            }
            return crossing;
        }

        // How far along the course a crossing is: its lap, then how far into the lap. The end of a lap is past every point in it.
        private (int Lap, double Into)? Order(int location, int crossing)
        {
            if (crossing < 1)
            {
                return null;
            }
            int each = perLap.GetValueOrDefault(location, 1);
            int position = ((crossing - 1) % each) + 1;
            int lap = ((crossing - 1) / each) + 1;
            if (Constants.Timing.LOCATION_FINISH == location && position == each)
            {
                return (lap, double.MaxValue);
            }
            return points.TryGetValue((location, position), out Segment? point) && point.CumulativeDistance > 0
                ? (lap, point.CumulativeDistance)
                : null;
        }

        private bool IsLap(Spot spot) => spot.SegmentId == Constants.Timing.SEGMENT_NONE || loops.Any(r => r.Loop.Identifier == spot.SegmentId);

        private Spot InCourse(int location, int crossing)
        {
            foreach (LoopRun run in loops)
            {
                if (!run.Covers(location, crossing)) continue;
                int each = run.Each[location];
                int into = crossing - run.Before[location] - 1;
                int position = (into % each) + 1;
                int time = (into / each) + 1;
                if (location == run.Loop.LocationId && position == each)
                {
                    return new(run.Loop.Identifier, time);
                }
                return new(run.Subs.TryGetValue((location, position), out Segment? sub) ? sub.Identifier : Constants.Timing.SEGMENT_NONE, time);
            }
            return new(points.TryGetValue((location, crossing), out Segment? point) ? point.Identifier : Constants.Timing.SEGMENT_NONE, 0);
        }

        /// <summary>
        /// Every point on the course in order, with each time through a loop written out: the normal segments, then for each time
        /// through each loop, its sub-segments and the loop's finish. Each one made for a loop is a copy with the crossing it is,
        /// how far into the course it is (in the loop's unit, when the loop has a length) and which time through it is.
        /// </summary>
        public List<Segment> Expand()
        {
            List<Segment> output = [.. points.Values];
            foreach (LoopRun run in loops)
            {
                Segment loop = run.Loop;
                int times = Math.Min(run.Times, MAX_EXPANDED_LOOPS);
                for (int time = 1; time <= times; time++)
                {
                    double start = loop.CumulativeDistance + ((time - 1) * loop.SegmentDistance);
                    foreach (((int location, int position), Segment sub) in run.Subs)
                    {
                        // Leaving from the start line the first time through is the start, not a crossing.
                        if (run.Before[location] + ((time - 1) * run.Each[location]) + position < 1)
                        {
                            continue;
                        }
                        output.Add(Copy(sub, run, run.Before[location] + ((time - 1) * run.Each[location]) + position, time,
                            loop.SegmentDistance > 0 ? start + sub.CumulativeDistance : 0, loop.DistanceUnit));
                    }
                    output.Add(Copy(loop, run, run.Last(loop.LocationId) - ((run.Times - time) * run.Each[loop.LocationId]), time,
                        loop.SegmentDistance > 0 ? start + loop.SegmentDistance : 0, loop.DistanceUnit));
                }
            }
            return output;
        }

        /// <summary>
        /// Each distance's points on the course in order, with each time through a loop written out, by distance.
        /// </summary>
        public static Dictionary<int, List<Segment>> Course(Event theEvent, IEnumerable<Segment> segments, IEnumerable<Distance> distances)
        {
            Dictionary<int, Distance> byId = [];
            foreach (Distance d in distances)
            {
                byId[d.Identifier] = d;
            }
            return segments.GroupBy(seg => seg.DistanceId).ToDictionary(g => g.Key,
                g => new CourseLayout(g, Constants.Timing.EVENT_TYPE_DISTANCE, 1, startReader: StartReader(theEvent, byId.GetValueOrDefault(g.Key))).Expand());
        }

        /// <summary>The reader a distance's start is read on.</summary>
        public static int StartReader(Event theEvent, Distance? distance) =>
            theEvent.CommonStartFinish ? Constants.Timing.LOCATION_FINISH : distance?.StartLocation ?? Constants.Timing.LOCATION_START;

        /// <summary>
        /// A segment's name with the time through its loop it's from, like "Aid 2". Results and everything that lists a course's
        /// points use this, so their names match. When a loop is run twice and ends at the distance's finish, the second time is
        /// the finish, so the first time is just the loop's name.
        /// </summary>
        /// <param name="name">What the segment is called without a number.</param>
        /// <param name="time">Which time through the loop it is. 0 when it isn't in one.</param>
        /// <param name="loopEnd">The crossing the loop finishes on the last time through.</param>
        /// <param name="distance">The distance the segments are from.</param>
        /// <param name="scoringType">How the distance is scored.</param>
        public static string NameOf(string name, Segment segment, int time, int loopEnd, Distance? distance, int scoringType)
        {
            if (time < 1) return name;
            bool onlyOnce = segment is { IsLoop: true, LoopCount: 2, LocationId: Constants.Timing.LOCATION_FINISH }
                && 1 == time
                && Constants.Timing.EVENT_TYPE_DISTANCE == scoringType
                && distance?.FinishOccurrence == loopEnd;
            // Without a number, one of these couldn't be told apart from the finish.
            bool needsNumber = string.IsNullOrWhiteSpace(name) || name.Trim().Equals("Finish", StringComparison.OrdinalIgnoreCase);
            return onlyOnce && !needsNumber ? name.Trim() : $"{name.Trim()} {time}";
        }

        private static Segment Copy(Segment seg, LoopRun run, int crossing, int time, double cumulative, int unit)
        {
            Segment copy = seg.Clone();
            copy.Occurrence = crossing;
            copy.LoopNumber = time;
            copy.LoopEnd = run.Last(run.Loop.LocationId);
            copy.CumulativeDistance = cumulative;
            if (cumulative > 0)
            {
                copy.DistanceUnit = unit;
            }
            return copy;
        }
    }
}
