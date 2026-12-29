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
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Chronokeep.Maps
{
    /// <summary>
    /// A course as a GPX file. Anything that reads GPX sees the course line; our own additions are what the editor needs
    /// to carry on editing it: the points that were clicked, and whether each one follows roads.
    /// </summary>
    internal class CourseFile
    {
        private static readonly XNamespace GPX = "http://www.topografix.com/GPX/1/1";
        private static readonly XNamespace CK = "urn:chronokeep:course:1";
        private const string SEGMENT_TYPE = "segment";
        // A line from another program is only thinned out by this much, since a watch adds a point every second.
        private const double THIN_METERS = 1;
        // How far a line from another program can be from the ones between its points, and how many points it can have.
        // They're for dragging, so a long course gets fewer of them for its size.
        private const double CORNER_METERS = 20;
        private const int MAX_CORNERS = 30;

        public string Name { get; set; } = "";
        /// <summary>The whole course line, in order.</summary>
        public List<Location> Track { get; } = [];
        public List<ClickedPoint> Points { get; } = [];
        /// <summary>How many tracks the file has. Only the longest is the course.</summary>
        public int Tracks { get; private set; } = 0;
        /// <summary>The segments that were put on the course.</summary>
        public List<SavedPin> Pins { get; } = [];
        /// <summary>Places that aren't timing points, such as aid stations.</summary>
        public List<PointOfInterest> Places { get; } = [];

        /// <summary>How high the course is along the track, or null if that isn't known.</summary>
        public ElevationProfile? Profile { get; set; }

        /// <summary>
        /// A clicked point: where it is in the track, and whether the way to it follows roads and trails.
        /// </summary>
        public record ClickedPoint(int TrackIndex, bool Snapped);

        /// <summary>
        /// A segment on the course.
        /// </summary>
        /// <param name="Along">How many meters along the track it is, since a course can go past the same place twice.</param>
        /// <param name="Meters">Its distance, which is fitted to the official one.</param>
        /// <param name="ByHand">Whether the distance was set by hand.</param>
        /// <param name="LocationName">What its location is called, since a copied event's locations have other ids.</param>
        public record SavedPin(string Name, int LocationId, int Occurrence, Location Place, double Along, double Meters, bool ByHand, string LocationName = "")
        {
            /// <summary>Which of the course's loops it is, from 1, or 0 if it isn't one. Along is then where it finishes and Meters is how long it is.</summary>
            public int Loop { get; init; }
            /// <summary>Which loop it's a point in, or 0 if it isn't in one. Meters is then how far into the loop it is.</summary>
            public int InLoop { get; init; }
            /// <summary>How many meters along the track a loop starts.</summary>
            public double Start { get; init; }
            /// <summary>How many times a loop is run. It's only drawn once.</summary>
            public int Times { get; init; }
        }

        /// <summary>
        /// Keeps the names of the locations the segments are at.
        /// </summary>
        public void NameLocations(List<TimingLocation> locations)
        {
            for (int i = 0; i < Pins.Count; i++)
            {
                string? name = locations.Find(x => x.Identifier == Pins[i].LocationId)?.Name;
                Pins[i] = Pins[i] with { LocationName = name ?? "" };
            }
        }

        /// <summary>
        /// Changes the segments' locations to an event's own, by name. The start and finish are the same in every event.
        /// </summary>
        public void UseLocations(List<TimingLocation> locations)
        {
            for (int i = 0; i < Pins.Count; i++)
            {
                if (0 < Pins[i].LocationName.Length)
                {
                    int? id = locations.Find(x => x.Name == Pins[i].LocationName)?.Identifier;
                    Pins[i] = Pins[i] with { LocationId = id ?? Constants.Timing.LOCATION_DUMMY };
                }
            }
        }

        public string ToGpx()
        {
            XElement track = new(GPX + "trkseg");
            double along = 0;
            for (int i = 0; i < Track.Count; i++)
            {
                along += 0 < i ? RoadNetwork.Haversine(Track[i - 1], Track[i]) : 0;
                // Other programs get heights from here.
                track.Add(null == Profile ? Point("trkpt", Track[i])
                    : Point("trkpt", Track[i], new XElement(GPX + "ele", Profile.At(along).ToString("0.0", CultureInfo.InvariantCulture))));
            }
            // The track only has points where the course turns, so hills between them are kept here.
            XElement? heights = null == Profile ? null : new XElement(GPX + "extensions",
                new XElement(CK + "heights",
                    new XAttribute("spacing", Profile.Spacing),
                    string.Join(' ', Profile.Heights.Select(x => x.ToString("0.0", CultureInfo.InvariantCulture)))));
            XElement clicks = new(GPX + "rte", new XElement(GPX + "name", "Clicked points"));
            foreach (ClickedPoint clicked in Points)
            {
                clicks.Add(Point("rtept", Track[clicked.TrackIndex],
                    new XElement(GPX + "extensions",
                        new XElement(CK + "trackIndex", clicked.TrackIndex),
                        new XElement(CK + "snapped", clicked.Snapped ? "true" : "false"))));
            }
            List<XElement> pins = [];
            foreach (SavedPin pin in Pins)
            {
                pins.Add(Point("wpt", pin.Place,
                    new XElement(GPX + "name", pin.Name),
                    new XElement(GPX + "type", SEGMENT_TYPE),
                    new XElement(GPX + "extensions",
                        new XElement(CK + "location", pin.LocationId),
                        0 < pin.LocationName.Length ? new XElement(CK + "locationName", pin.LocationName) : null,
                        new XElement(CK + "occurrence", pin.Occurrence),
                        new XElement(CK + "along", pin.Along),
                        new XElement(CK + "distance", pin.Meters),
                        new XElement(CK + "byHand", pin.ByHand ? "true" : "false"),
                        0 < pin.Loop ? new XElement(CK + "loop", pin.Loop) : null,
                        0 < pin.Loop ? new XElement(CK + "start", pin.Start) : null,
                        0 < pin.Loop ? new XElement(CK + "times", pin.Times) : null,
                        0 < pin.InLoop ? new XElement(CK + "inLoop", pin.InLoop) : null)));
            }
            foreach (PointOfInterest place in Places)
            {
                // Other programs only have one type for each, so the rest are in the description too.
                pins.Add(Point("wpt", place.Place,
                    new XElement(GPX + "name", place.Title),
                    new XElement(GPX + "desc", place.About),
                    new XElement(GPX + "type", place.Main.Name),
                    new XElement(GPX + "extensions", new XElement(CK + "types", string.Join(' ', place.Kinds.Select(x => x.Key))))));
            }
            XElement gpx = new(GPX + "gpx",
                new XAttribute("version", "1.1"),
                new XAttribute("creator", "Chronokeep"),
                new XAttribute(XNamespace.Xmlns + "ck", CK.NamespaceName),
                new XElement(GPX + "metadata", new XElement(GPX + "name", Name)),
                pins,
                clicks,
                new XElement(GPX + "trk", new XElement(GPX + "name", Name), heights, track));
            return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n{gpx.ToString(SaveOptions.DisableFormatting)}";
        }

        /// <summary>
        /// Reads a GPX file. One without our additions gets a point at each of its main corners, and its line is kept
        /// between them. Files with a route instead of a track use that.
        /// </summary>
        /// <exception cref="FormatException">The file isn't a course.</exception>
        public static CourseFile FromGpx(string contents)
        {
            CourseFile output = new();
            try
            {
                XElement gpx = XDocument.Parse(contents).Root!;
                output.Name = gpx.Element(GPX + "metadata")?.Element(GPX + "name")?.Value ?? "";
                List<List<Location>> tracks = Lines(gpx, "trk", "trkpt");
                if (0 == tracks.Count)
                {
                    tracks = Lines(gpx, "rte", "rtept");
                }
                output.Tracks = tracks.Count;
                output.Track.AddRange(tracks.MaxBy(Length) ?? []);
                output.Profile = SavedHeights(gpx, Length(output.Track));
                foreach (XElement point in gpx.Elements().Where(x => "wpt" == x.Name.LocalName))
                {
                    XElement? extensions = point.Element(GPX + "extensions");
                    // Waypoints that aren't segments don't have these.
                    if (SEGMENT_TYPE == point.Element(GPX + "type")?.Value
                        && int.TryParse(extensions?.Element(CK + "location")?.Value, out int location)
                        && int.TryParse(extensions?.Element(CK + "occurrence")?.Value, out int occurrence)
                        && double.TryParse(extensions?.Element(CK + "along")?.Value, CultureInfo.InvariantCulture, out double along)
                        && double.TryParse(extensions?.Element(CK + "distance")?.Value, CultureInfo.InvariantCulture, out double meters))
                    {
                        output.Pins.Add(new SavedPin(point.Element(GPX + "name")?.Value ?? "", location, occurrence,
                            new Location(Degrees(point, "lat"), Degrees(point, "lon")), along, meters, "true" == extensions?.Element(CK + "byHand")?.Value,
                            extensions?.Element(CK + "locationName")?.Value ?? "")
                        {
                            Loop = Whole(extensions, "loop"),
                            InLoop = Whole(extensions, "inLoop"),
                            Start = double.TryParse(extensions?.Element(CK + "start")?.Value, CultureInfo.InvariantCulture, out double start) ? start : 0,
                            Times = Whole(extensions, "times"),
                        });
                    }
                    else if (ReadPlace(point, extensions) is PointOfInterest place)
                    {
                        output.Places.Add(place);
                    }
                }
                int previous = -1;
                foreach (XElement point in gpx.Elements(GPX + "rte").Elements(GPX + "rtept"))
                {
                    XElement? extensions = point.Element(GPX + "extensions");
                    // They're in order along the track.
                    if (int.TryParse(extensions?.Element(CK + "trackIndex")?.Value, out int index) && index > previous && index < output.Track.Count)
                    {
                        output.Points.Add(new ClickedPoint(index, "true" == extensions?.Element(CK + "snapped")?.Value));
                        previous = index;
                    }
                }
            }
            catch (Exception e) when (e is not FormatException)
            {
                throw new FormatException($"This isn't a course. {e.Message}", e);
            }
            if (0 == output.Points.Count && 0 < output.Track.Count)
            {
                List<Location> thinned = [.. Corners(output.Track, THIN_METERS).Select(x => output.Track[x])];
                output.Track.Clear();
                output.Track.AddRange(thinned);
                double tolerance = CORNER_METERS;
                List<int> corners = Corners(thinned, tolerance);
                while (MAX_CORNERS < corners.Count)
                {
                    tolerance *= 1.5;
                    corners = Corners(thinned, tolerance);
                }
                output.Points.AddRange(corners.Select(x => new ClickedPoint(x, false)));
            }
            if (0 < output.Track.Count)
            {
                if (0 == output.Points.Count || 0 != output.Points[0].TrackIndex)
                {
                    output.Points.Insert(0, new ClickedPoint(0, false));
                }
                if (output.Track.Count - 1 != output.Points[^1].TrackIndex)
                {
                    output.Points.Add(new ClickedPoint(output.Track.Count - 1, false));
                }
            }
            return output;
        }

        // A waypoint that isn't a segment, or null if it isn't anywhere. Ones from other programs only say what's there in words.
        private static PointOfInterest? ReadPlace(XElement point, XElement? extensions)
        {
            if (!double.TryParse(point.Attribute("lat")?.Value, CultureInfo.InvariantCulture, out double latitude) || !(90 >= Math.Abs(latitude))
                || !double.TryParse(point.Attribute("lon")?.Value, CultureInfo.InvariantCulture, out double longitude) || !(180 >= Math.Abs(longitude)))
            {
                return null;
            }
            string Text(string name) => point.Elements().FirstOrDefault(x => name == x.Name.LocalName)?.Value.Trim() ?? "";
            string name = Text("name");
            PlaceTypes types = PointOfInterest.FromKeys(extensions?.Element(CK + "types")?.Value ?? "");
            if (PlaceTypes.None == types)
            {
                types = PointOfInterest.Guess(Text("type"), Text("sym"), name);
            }
            PointOfInterest output = new(name, types, new Location(latitude, longitude));
            // One without a name is saved with its main type's, which can change.
            return output.Main.Name == name ? output with { Name = "" } : output;
        }

        // The heights we put in a file, or null if there aren't any or they're for a different line.
        private static ElevationProfile? SavedHeights(XElement gpx, double length)
        {
            ElevationProfile? output = null;
            XElement? saved = gpx.Elements(GPX + "trk").Elements(GPX + "extensions").Elements(CK + "heights").FirstOrDefault();
            if (null != saved && double.TryParse(saved.Attribute("spacing")?.Value, CultureInfo.InvariantCulture, out double spacing))
            {
                double[] heights = [.. saved.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
                // Places are rounded in the file, which changes how long the line is a little.
                if (1 < heights.Length && 0 < spacing && Math.Abs((heights.Length - 1) * spacing - length) <= 1 + length * 0.001)
                {
                    output = new ElevationProfile(heights, spacing);
                }
            }
            return output;
        }

        // Every track or route in a file that has points. Files from other programs can be an older version of GPX, which has
        // the same names in a different namespace, or not have a namespace.
        private static List<List<Location>> Lines(XElement gpx, string kind, string point)
        {
            List<List<Location>> output = [];
            foreach (XElement line in gpx.Elements().Where(x => kind == x.Name.LocalName))
            {
                List<Location> places = [];
                foreach (XElement place in line.Descendants().Where(x => point == x.Name.LocalName))
                {
                    places.Add(new Location(Degrees(place, "lat"), Degrees(place, "lon")));
                }
                if (0 < places.Count)
                {
                    output.Add(places);
                }
            }
            return output;
        }

        private static double Length(List<Location> line)
        {
            double output = 0;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                output += RoadNetwork.Haversine(line[i], line[i + 1]);
            }
            return output;
        }

        /// <summary>
        /// Finds the points a line needs to stay within a distance of where it was. The first and last are always kept.
        /// </summary>
        private static List<int> Corners(List<Location> line, double meters)
        {
            SortedSet<int> output = [0, line.Count - 1];
            Stack<(int First, int Last)> parts = new([(0, line.Count - 1)]);
            while (0 < parts.Count)
            {
                (int first, int last) = parts.Pop();
                double most = meters;
                int farthest = -1;
                for (int i = first + 1; i < last; i++)
                {
                    double away = Away(line[i], line[first], line[last]);
                    if (away > most)
                    {
                        most = away;
                        farthest = i;
                    }
                }
                if (-1 != farthest)
                {
                    output.Add(farthest);
                    parts.Push((first, farthest));
                    parts.Push((farthest, last));
                }
            }
            return [.. output];
        }

        // How many meters a spot is from the line between two others.
        private static double Away(Location spot, Location from, Location to)
        {
            double shrink = Math.Cos(spot.Latitude * Math.PI / 180);
            double ax = (from.Longitude - spot.Longitude) * shrink, ay = from.Latitude - spot.Latitude;
            double dx = (to.Longitude - from.Longitude) * shrink, dy = to.Latitude - from.Latitude;
            double lengthSquared = dx * dx + dy * dy;
            double fraction = 0 < lengthSquared ? Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1) : 0;
            return RoadNetwork.Haversine(spot, new Location(
                from.Latitude + (to.Latitude - from.Latitude) * fraction,
                from.Longitude + (to.Longitude - from.Longitude) * fraction
                ));
        }

        private static XElement Point(string name, Location location, params object[] content)
        {
            return new XElement(GPX + name,
                new XAttribute("lat", location.Latitude.ToString("0.0000000", CultureInfo.InvariantCulture)),
                new XAttribute("lon", location.Longitude.ToString("0.0000000", CultureInfo.InvariantCulture)),
                content);
        }

        // One of our own whole numbers, or 0 if it isn't there.
        private static int Whole(XElement? extensions, string name)
        {
            return int.TryParse(extensions?.Element(CK + name)?.Value, out int output) ? output : 0;
        }

        private static double Degrees(XElement point, string name)
        {
            double output = double.Parse(point.Attribute(name)!.Value, CultureInfo.InvariantCulture);
            if (!(Math.Abs(output) <= ("lat" == name ? 90 : 180)))
            {
                throw new FormatException($"{output} isn't somewhere on a map.");
            }
            return output;
        }
    }
}
