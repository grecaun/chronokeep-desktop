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

using MapControl;
using System;
using System.Collections.Generic;
using System.Globalization;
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

        public string Name { get; set; } = "";
        /// <summary>The whole course line, in order.</summary>
        public List<Location> Track { get; } = [];
        public List<ClickedPoint> Points { get; } = [];
        /// <summary>The segments that were put on the course.</summary>
        public List<SavedPin> Pins { get; } = [];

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
        public record SavedPin(string Name, int LocationId, int Occurrence, Location Place, double Along, double Meters, bool ByHand);

        public string ToGpx()
        {
            XElement track = new(GPX + "trkseg");
            foreach (Location location in Track)
            {
                track.Add(Point("trkpt", location));
            }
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
                        new XElement(CK + "occurrence", pin.Occurrence),
                        new XElement(CK + "along", pin.Along),
                        new XElement(CK + "distance", pin.Meters),
                        new XElement(CK + "byHand", pin.ByHand ? "true" : "false"))));
            }
            XElement gpx = new(GPX + "gpx",
                new XAttribute("version", "1.1"),
                new XAttribute("creator", "Chronokeep"),
                new XAttribute(XNamespace.Xmlns + "ck", CK.NamespaceName),
                new XElement(GPX + "metadata", new XElement(GPX + "name", Name)),
                pins,
                clicks,
                new XElement(GPX + "trk", new XElement(GPX + "name", Name), track));
            return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n{gpx.ToString(SaveOptions.DisableFormatting)}";
        }

        /// <summary>
        /// Reads a GPX file. One without our additions comes in as a single straight run through its track points.
        /// </summary>
        /// <exception cref="FormatException">The file isn't a course.</exception>
        public static CourseFile FromGpx(string contents)
        {
            CourseFile output = new();
            try
            {
                XElement gpx = XDocument.Parse(contents).Root!;
                output.Name = gpx.Element(GPX + "metadata")?.Element(GPX + "name")?.Value ?? "";
                foreach (XElement point in gpx.Descendants(GPX + "trkpt"))
                {
                    output.Track.Add(new Location(Degrees(point, "lat"), Degrees(point, "lon")));
                }
                foreach (XElement point in gpx.Elements(GPX + "wpt"))
                {
                    XElement? extensions = point.Element(GPX + "extensions");
                    // Waypoints that aren't ours don't have these.
                    if (SEGMENT_TYPE == point.Element(GPX + "type")?.Value
                        && int.TryParse(extensions?.Element(CK + "location")?.Value, out int location)
                        && int.TryParse(extensions?.Element(CK + "occurrence")?.Value, out int occurrence)
                        && double.TryParse(extensions?.Element(CK + "along")?.Value, CultureInfo.InvariantCulture, out double along)
                        && double.TryParse(extensions?.Element(CK + "distance")?.Value, CultureInfo.InvariantCulture, out double meters))
                    {
                        output.Pins.Add(new SavedPin(point.Element(GPX + "name")?.Value ?? "", location, occurrence,
                            new Location(Degrees(point, "lat"), Degrees(point, "lon")), along, meters, "true" == extensions?.Element(CK + "byHand")?.Value));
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

        private static XElement Point(string name, Location location, params object[] content)
        {
            return new XElement(GPX + name,
                new XAttribute("lat", location.Latitude.ToString("0.0000000", CultureInfo.InvariantCulture)),
                new XAttribute("lon", location.Longitude.ToString("0.0000000", CultureInfo.InvariantCulture)),
                content);
        }

        private static double Degrees(XElement point, string name)
        {
            return double.Parse(point.Attribute(name)!.Value, CultureInfo.InvariantCulture);
        }
    }
}
