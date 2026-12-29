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
using MapControl;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// A course being drawn: the points that were clicked and the line between them, which follows roads and trails
    /// wherever it's asked to. Only one change can be made at a time, so wait for each to finish.
    /// </summary>
    /// <param name="officialMeters">How long the course is supposed to be, or 0 if that isn't known.</param>
    /// <param name="laps">Whether that's how long a lap is, as in a time based race.</param>
    internal class CourseRoute(RoadNetwork network, double officialMeters = 0, bool laps = false)
    {
        private const int MAX_UNDO = 100;
        // A path that starts this close to where the course already is starts at the same spot.
        private const double SAME_SPOT_METERS = 0.5;

        // A loop's finish uses a point this close to it, instead of adding one.
        private const double NEAR_POINT_METERS = 15;

        private List<CoursePoint> points = [];
        // The points being moved, and the ends of loops that are at them. Null when nothing is.
        private List<int>? moving;
        private List<(CoursePin Pin, int Point)> riding = [];
        private readonly List<(List<CoursePoint> Points, CoursePins Pins, List<PointOfInterest> Places)> undo = [];

        /// <summary>
        /// A clicked point and the line that leads to it.
        /// </summary>
        internal class CoursePoint(Location place, bool snapped)
        {
            public Location Place { get; set; } = place;
            /// <summary>Whether the line to this point follows roads and trails.</summary>
            public bool Snapped { get; set; } = snapped;
            /// <summary>The line from the point before to this one. It ends at this point and doesn't have the one before in it.</summary>
            public List<Location> Path { get; set; } = [place];

            public CoursePoint Copy()
            {
                return new CoursePoint(Place, Snapped) { Path = Path };
            }
        }

        public IReadOnlyList<CoursePoint> Points => points;

        /// <summary>The segments on the course. They move with the line when it's changed.</summary>
        public CoursePins Pins { get; private set; } = new(officialMeters, laps);

        /// <summary>Places on or near the course that aren't timing points. They stay where they are when the line's changed.</summary>
        public List<PointOfInterest> Places { get; private set; } = [];

        public bool CanUndo => 0 < undo.Count;

        /// <summary>What went wrong with the last change, for the person drawing, or "" when nothing did.</summary>
        public string Problem { get; private set; } = "";

        /// <summary>The whole course line.</summary>
        public List<Location> Line()
        {
            List<Location> output = [];
            foreach (CoursePoint point in points)
            {
                output.AddRange(point.Path);
            }
            return output;
        }

        public double LengthMeters()
        {
            List<Location> line = Line();
            double output = 0;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                output += RoadNetwork.Haversine(line[i], line[i + 1]);
            }
            return output;
        }

        /// <summary>
        /// Adds a point to the end of the course.
        /// </summary>
        /// <param name="view">The part of the map being shown, so its roads can be loaded at the same time.</param>
        public async Task Add(Location place, bool snapped, MapArea? view)
        {
            Remember();
            points.Add(new CoursePoint(place, snapped));
            await Rebuild(points.Count - 1, points.Count - 1, view);
            Finish();
        }

        /// <summary>
        /// Puts a new point in before the given one. It follows roads if the line it's put on does. A line that came from
        /// a file keeps its shape.
        /// </summary>
        public async Task Insert(int index, Location place, MapArea? view)
        {
            Remember();
            if (0 < index && !points[index].Snapped && 1 < points[index].Path.Count)
            {
                Split(index, place);
                Pins.FollowLine(Line());
                return;
            }
            points.Insert(index, new CoursePoint(place, points[index].Snapped));
            await Rebuild(index, index + 1, view);
            Finish();
        }

        // Finishes loops that the line comes back to the start of now.
        private void Finish()
        {
            Pins.AddFinishes();
            JoinLoops();
        }

        // Puts a point on the line to another one, at the closest spot to a place.
        private void Split(int index, Location place)
        {
            List<Location> line = [points[index - 1].Place, .. points[index].Path];
            double shrink = Math.Cos(place.Latitude * Math.PI / 180);
            double bestDistance = double.MaxValue;
            int best = 0;
            Location spot = place;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                double ax = (line[i].Longitude - place.Longitude) * shrink, ay = line[i].Latitude - place.Latitude;
                double dx = (line[i + 1].Longitude - line[i].Longitude) * shrink, dy = line[i + 1].Latitude - line[i].Latitude;
                double lengthSquared = dx * dx + dy * dy;
                double fraction = 0 < lengthSquared ? Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1) : 0;
                double distance = Math.Pow(ax + fraction * dx, 2) + Math.Pow(ay + fraction * dy, 2);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                    spot = new Location(
                        line[i].Latitude + (line[i + 1].Latitude - line[i].Latitude) * fraction,
                        line[i].Longitude + (line[i + 1].Longitude - line[i].Longitude) * fraction
                        );
                }
            }
            points.Insert(index, new CoursePoint(spot, false) { Path = [.. points[index].Path.Take(best), spot] });
            points[index + 1].Path = points[index + 1].Path.GetRange(best, points[index + 1].Path.Count - best);
        }

        /// <summary>
        /// Takes out a point. The points beside it are joined by a new line, except where the line came from a file, which keeps
        /// its shape.
        /// </summary>
        public async Task Delete(int index, MapArea? view)
        {
            Remember();
            CoursePoint deleted = points[index];
            points.RemoveAt(index);
            if (0 < index && index < points.Count && !deleted.Snapped && !points[index].Snapped && (1 < deleted.Path.Count || 1 < points[index].Path.Count))
            {
                points[index].Path = [.. deleted.Path, .. points[index].Path];
            }
            else if (index < points.Count)
            {
                await Rebuild(index, index, view);
            }
            Pins.FollowLine(Line());
        }

        /// <summary>
        /// Makes the line to a point follow roads, or go straight there.
        /// </summary>
        public async Task SetSnapped(int index, bool snapped, MapArea? view)
        {
            Remember();
            points[index].Snapped = snapped;
            // The point can move onto a road, which the line after it follows from. One that doesn't follow roads stays as it is.
            bool next = index + 1 < points.Count && points[index + 1].Snapped;
            await Rebuild(index, next ? index + 1 : index, view);
        }

        /// <summary>
        /// Starts moving a point or a segment. Call it once, before it's first moved.
        /// </summary>
        public void StartDrag()
        {
            moving = null;
            Remember();
        }

        /// <summary>
        /// Moves a point while it's being dragged. Lines that follow roads do so where the roads are loaded, and are
        /// straight anywhere else until the point is dropped. Where a loop starts and finishes, both of its points move.
        /// </summary>
        public void Drag(int index, Location place)
        {
            Hold(index);
            foreach (int point in moving!)
            {
                points[point].Place = place;
            }
            foreach (int point in moving.SelectMany(x => new int[] { x, x + 1 }).Distinct().Order())
            {
                Build(point);
            }
            Pins.FollowLine(Line());
            Ride();
        }

        // Finds what moves with a point. It's only the point, unless it's where a loop starts and finishes.
        private void Hold(int index)
        {
            if (null != moving && moving.Contains(index))
            {
                return;
            }
            moving = [index];
            riding = [];
            foreach (CoursePin loop in Pins.Pins.Where(x => x.Segment.IsLoop))
            {
                if (Pins.Ends(loop) is not (double start, double finish))
                {
                    continue;
                }
                int first = PointAt(start), last = PointAt(finish);
                if (-1 == first || -1 == last || (index != first && index != last)
                    || SAME_SPOT_METERS < RoadNetwork.Haversine(points[first].Place, points[last].Place))
                {
                    continue;
                }
                moving = [.. moving.Union([first, last])];
                riding.Add((loop, last));
                if (Pins.Find(loop.StartsAt) is CoursePin at && null != at.Place)
                {
                    riding.Add((at, first));
                }
            }
        }

        // Keeps the ends of loops at the points they were at.
        private void Ride()
        {
            foreach ((CoursePin pin, int point) in riding)
            {
                Pins.MoveTo(pin, AlongTo(point));
            }
        }

        // Finds the point that's at a spot on the line, or -1 if there isn't one.
        private int PointAt(double along, double within = SAME_SPOT_METERS)
        {
            int output = -1;
            double closest = within;
            for (int i = 0; i < points.Count; i++)
            {
                double away = Math.Abs(AlongTo(i) - along);
                if (away <= closest)
                {
                    closest = away;
                    output = i;
                }
            }
            return output;
        }

        /// <summary>
        /// Moves the line's points where loops finish onto the spots they start at, if they're close. The rest of the line keeps
        /// its shape.
        /// </summary>
        public void JoinLoops()
        {
            foreach (CoursePin loop in Pins.Pins.Where(x => x.Segment.IsLoop))
            {
                if (Pins.Ends(loop) is not (double start, double finish))
                {
                    continue;
                }
                // The start can be just off of its point.
                int first = PointAt(start);
                Location spot = -1 == first ? Pins.LineBetween(start, start)[0] : points[first].Place;
                double gap = RoadNetwork.Haversine(spot, Pins.LineBetween(finish, finish)[0]);
                if (0.01 > gap || CoursePins.LOOP_GAP_METERS < gap)
                {
                    continue;
                }
                int last = PointAt(finish, NEAR_POINT_METERS);
                if (-1 == last || AlongTo(last) <= start + NEAR_POINT_METERS)
                {
                    last = SplitAt(finish);
                }
                // The part between the point and the finish would be a spur.
                List<Location> before = [.. PathWithAlongs(last).SkipLast(1).Where(x => x.Along < finish).Select(x => x.Place), spot];
                if (last + 1 < points.Count)
                {
                    List<(Location Place, double Along)> after = PathWithAlongs(last + 1);
                    points[last + 1].Path = [.. after.SkipLast(1).Where(x => x.Along > finish).Select(x => x.Place), after[^1].Place];
                }
                points[last].Path = before;
                points[last].Place = spot;
                if (-1 == first)
                {
                    // Then the two can be moved together.
                    first = SplitAt(start);
                    last++;
                }
                Pins.FollowLine(Line());
                Pins.MoveTo(loop, AlongTo(last));
                if (Pins.Find(loop.StartsAt) is CoursePin at && null != at.Place)
                {
                    Pins.MoveTo(at, AlongTo(first));
                }
            }
        }

        // The line to a point, with how far along the course each part of it is.
        private List<(Location Place, double Along)> PathWithAlongs(int index)
        {
            List<(Location, double)> output = [];
            double along = 0 < index ? AlongTo(index - 1) : 0;
            Location previous = 0 < index ? points[index - 1].Place : points[0].Place;
            foreach (Location next in points[index].Path)
            {
                along += RoadNetwork.Haversine(previous, next);
                previous = next;
                output.Add((next, along));
            }
            return output;
        }

        // Adds a point to the line without changing its shape.
        private int SplitAt(double along)
        {
            int output = 1;
            while (output + 1 < points.Count && AlongTo(output) < along)
            {
                output++;
            }
            Location spot = Pins.LineBetween(along, along)[0];
            List<(Location Place, double Along)> path = PathWithAlongs(output);
            points[output].Path = [.. path.SkipLast(1).Where(x => x.Along > along).Select(x => x.Place), path[^1].Place];
            points.Insert(output, new CoursePoint(spot, points[output].Snapped) { Path = [.. path.Where(x => x.Along < along).Select(x => x.Place), spot] });
            return output;
        }

        /// <summary>
        /// Changes where a segment is, or its distance. The line is joined where a loop starts and finishes.
        /// </summary>
        public void ChangePins(Action<CoursePins> change)
        {
            Remember();
            change(Pins);
            JoinLoops();
        }

        /// <summary>
        /// Adds, changes or takes out points of interest.
        /// </summary>
        public void ChangePlaces(Action<List<PointOfInterest>> change)
        {
            Remember();
            change(Places);
        }

        /// <summary>
        /// Adds a segment that isn't one of the distance's yet, and puts it on the course.
        /// </summary>
        /// <param name="inLoop">The loop it's a point in, or null if it isn't in one.</param>
        /// <param name="along">How many meters along the line it goes.</param>
        public void AddSegment(Segment segment, Segment? inLoop, double along)
        {
            Remember();
            CoursePin pin = new(segment) { InLoop = inLoop };
            Pins.Pins.Add(pin);
            Pins.Put(pin, along);
        }

        /// <summary>
        /// Finishes moving a point.
        /// </summary>
        public async Task Drop(int index, Location place, MapArea? view)
        {
            Problem = "";
            Hold(index);
            foreach (int point in moving!)
            {
                points[point].Place = place;
            }
            foreach (int point in moving)
            {
                await Rebuild(point, point + 1, view);
            }
            Ride();
            moving = null;
            Finish();
        }

        /// <summary>
        /// Takes out the part of the course between two times it goes past the same place, such as a lap that was recorded more
        /// than once. The rest of the line stays as it is.
        /// </summary>
        /// <param name="from">How many meters along the line the part starts.</param>
        /// <param name="to">How many meters along the line it ends.</param>
        public void TakeOut(double from, double to)
        {
            Remember();
            List<CoursePoint> kept = [];
            List<Location> path = [];
            double along = 0;
            bool joined = false;
            Location previous = points[0].Place;
            foreach (CoursePoint point in points)
            {
                foreach (Location next in point.Path)
                {
                    along += RoadNetwork.Haversine(previous, next);
                    previous = next;
                    if (along > from && !joined)
                    {
                        // The two ends are joined with a point, so they can be moved.
                        joined = true;
                        if (SAME_SPOT_METERS < from)
                        {
                            Location join = Pins.LineBetween(from, from)[0];
                            path.Add(join);
                            kept.Add(new CoursePoint(join, false) { Path = path });
                            path = [];
                        }
                    }
                    if (along <= from || along > to)
                    {
                        path.Add(next);
                    }
                }
                if (0 < path.Count && ReferenceEquals(path[^1], point.Path[^1]))
                {
                    kept.Add(new CoursePoint(point.Place, point.Snapped) { Path = path });
                    path = [];
                }
            }
            points = kept;
            Pins.FollowLine(Line());
        }

        public void Clear()
        {
            Remember();
            points.Clear();
            Places.Clear();
            Pins.FollowLine([]);
        }

        /// <summary>
        /// Takes back the last change.
        /// </summary>
        public void Undo()
        {
            Problem = "";
            if (CanUndo)
            {
                (points, Pins, Places) = undo[^1];
                undo.RemoveAt(undo.Count - 1);
            }
        }

        // Keeps the course as it is now, so the change about to be made can be undone.
        private void Remember()
        {
            Problem = "";
            undo.Add((points.ConvertAll(point => point.Copy()), Pins.Copy(), [.. Places]));
            if (MAX_UNDO < undo.Count)
            {
                undo.RemoveAt(0);
            }
        }

        /// <summary>
        /// How many meters along the line a point is.
        /// </summary>
        public double AlongTo(int index)
        {
            double output = 0;
            Location previous = points[0].Place;
            for (int i = 0; i <= index; i++)
            {
                foreach (Location next in points[i].Path)
                {
                    output += RoadNetwork.Haversine(previous, next);
                    previous = next;
                }
            }
            return output;
        }

        /// <summary>
        /// How many meters along the line each time it goes through a point's spot is. There's more than one where a loop's start and
        /// finish were joined.
        /// </summary>
        public List<double> AlongsAt(int index)
        {
            Location place = points[index].Place;
            List<double> output = Pins.HasLine
                ? Pins.Passes(place).FindAll(x => RoadNetwork.Haversine(Pins.LineBetween(x, x)[0], place) <= SAME_SPOT_METERS)
                : [];
            return 1 < output.Count ? output : [AlongTo(index)];
        }

        /// <summary>
        /// The spot halfway along the line to a point.
        /// </summary>
        public Location Midpoint(int index)
        {
            List<Location> line = [points[index - 1].Place, .. points[index].Path];
            double remaining = 0;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                remaining += RoadNetwork.Haversine(line[i], line[i + 1]) / 2;
            }
            for (int i = 0; i + 1 < line.Count; i++)
            {
                double piece = RoadNetwork.Haversine(line[i], line[i + 1]);
                if (remaining <= piece && 0 < piece)
                {
                    double fraction = remaining / piece;
                    return new Location(
                        line[i].Latitude + (line[i + 1].Latitude - line[i].Latitude) * fraction,
                        line[i].Longitude + (line[i + 1].Longitude - line[i].Longitude) * fraction
                        );
                }
                remaining -= piece;
            }
            return points[index].Place;
        }

        /// <summary>
        /// Finds the point whose line passes closest to a spot.
        /// </summary>
        /// <returns>The point's index, or -1 if there's no line yet.</returns>
        public int LineNearest(Location spot)
        {
            // A degree of longitude is shorter than one of latitude, except at the equator.
            double shrink = Math.Cos(spot.Latitude * Math.PI / 180);
            double bestDistance = double.MaxValue;
            int output = -1;
            for (int index = 1; index < points.Count; index++)
            {
                Location previous = points[index - 1].Place;
                foreach (Location next in points[index].Path)
                {
                    double ax = (previous.Longitude - spot.Longitude) * shrink, ay = previous.Latitude - spot.Latitude;
                    double dx = (next.Longitude - previous.Longitude) * shrink, dy = next.Latitude - previous.Latitude;
                    double lengthSquared = dx * dx + dy * dy;
                    double fraction = 0 < lengthSquared ? Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1) : 0;
                    double distance = Math.Pow(ax + fraction * dx, 2) + Math.Pow(ay + fraction * dy, 2);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        output = index;
                    }
                    previous = next;
                }
            }
            return output;
        }

        // Loads the roads some points' lines need, then works the lines out.
        private async Task Rebuild(int first, int last, MapArea? view)
        {
            for (int index = first; index <= last && index < points.Count; index++)
            {
                Location place = points[index].Place;
                Location from = 0 < index ? points[index - 1].Place : place;
                if (points[index].Snapped && (!network.Covers(place) || !network.Covers(from)))
                {
                    try
                    {
                        await network.LoadAround(from, place, view);
                    }
                    catch (InvalidOperationException e)
                    {
                        Problem = e.Message;
                    }
                    catch (Exception e)
                    {
                        Log.E("Maps.CourseRoute", $"Unable to load roads. {e.Message}");
                        Problem = "Unable to load roads and trails, so that line is straight. Check the internet connection.";
                    }
                }
                Build(index);
            }
            Pins.FollowLine(Line());
        }

        /// <summary>
        /// Works out the line to a point from the one before it. One that follows roads moves its point onto the nearest
        /// road or trail. It's straight if it doesn't follow roads, no roads are loaded there, or none join the points.
        /// </summary>
        private void Build(int index)
        {
            if (index >= points.Count)
            {
                return;
            }
            CoursePoint point = points[index];
            Location? from = 0 < index ? points[index - 1].Place : null;
            point.Path = [point.Place];
            if (!point.Snapped || !network.Covers(point.Place) || (null != from && !network.Covers(from)))
            {
                return;
            }
            List<Location>? path = network.Route(from ?? point.Place, point.Place);
            if (null == path)
            {
                Problem = "No road or trail joins those points, so that line is straight.";
                return;
            }
            point.Place = path[^1];
            if (null != from && RoadNetwork.Haversine(path[0], from) < SAME_SPOT_METERS)
            {
                path.RemoveAt(0);
            }
            point.Path = null != from && 0 < path.Count ? path : [point.Place];
        }

        /// <summary>
        /// The course as a file, to save it.
        /// </summary>
        public CourseFile ToFile(string name)
        {
            CourseFile output = new() { Name = name };
            foreach (CoursePoint point in points)
            {
                output.Track.AddRange(point.Path);
                output.Points.Add(new CourseFile.ClickedPoint(output.Track.Count - 1, point.Snapped));
            }
            output.Pins.AddRange(Pins.ToSave());
            output.Places.AddRange(Places);
            return output;
        }

        /// <summary>
        /// Starts from a saved course. The line is the saved one, even if the roads have changed since.
        /// </summary>
        public void Load(CourseFile file)
        {
            Problem = "";
            undo.Clear();
            SetPoints(file);
            Pins.FollowLine(Line());
            Pins.Load(file.Pins);
            Places = [.. file.Places];
        }

        /// <summary>
        /// Replaces the course with one from a file. It can be undone. If the file has segments, they're put where it has them.
        /// Its points of interest replace the ones here, unless it doesn't have any.
        /// </summary>
        public void Import(CourseFile file)
        {
            Remember();
            SetPoints(file);
            Pins.FollowLine(Line());
            Pins.TakeOffFar();
            if (0 < file.Places.Count)
            {
                Places = [.. file.Places];
            }
            if (0 < file.Pins.Count)
            {
                Pins.TakeOff();
                Pins.Load(file.Pins);
            }
        }

        private void SetPoints(CourseFile file)
        {
            points.Clear();
            int start = 0;
            foreach (CourseFile.ClickedPoint clicked in file.Points)
            {
                points.Add(new CoursePoint(file.Track[clicked.TrackIndex], clicked.Snapped)
                {
                    Path = file.Track.GetRange(start, clicked.TrackIndex - start + 1)
                });
                start = clicked.TrackIndex + 1;
            }
        }
    }
}
