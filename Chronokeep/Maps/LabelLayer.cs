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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using MapControl;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Location = MapControl.Location;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Place, peak and water names drawn over the map, so they're the same size at every zoom (names drawn into
    /// tiles grow up to twice as big before the next zoom level's tiles take over). Overlaps are checked across the
    /// whole view, biggest places first.
    /// </summary>
    public class LabelLayer : Control
    {
        private const int DATA_MAX_ZOOM = 14;
        // the most vector tiles looked at for one view
        private const int MAX_TILES = 64;

        private static readonly Typeface REGULAR = new(FontFamily.Default);
        private static readonly Typeface BOLD = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        private static readonly Typeface ITALIC = new(FontFamily.Default, FontStyle.Italic);
        private static readonly IBrush TEXT = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
        private static readonly IBrush WATER = new SolidColorBrush(Color.FromRgb(0x2a, 0x6c, 0xa3));
        private static readonly IBrush PEAK_TEXT = new SolidColorBrush(Color.FromRgb(0x5a, 0x3a, 0x1b));
        private static readonly IBrush REGION = new SolidColorBrush(Color.FromRgb(0x6a, 0x55, 0x7e));
        private static readonly IBrush PEAK = new SolidColorBrush(Color.FromRgb(0x9a, 0x6a, 0x3c));
        private static readonly IPen HALO = new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), 3, lineJoin: PenLineJoin.Round);
        private static readonly IPen PEAK_EDGE = new Pen(Brushes.White, 1.2, lineJoin: PenLineJoin.Round);

        private static readonly HashSet<string> CONTINENTS = ["Africa", "Antarctica", "Asia", "Australia", "Europe", "North America", "South America"];

        private MapBase? map = null;
        private VectorTileSource? source = null;
        private bool redrawWaiting = false;

        public LabelLayer()
        {
            IsHitTestVisible = false;
        }

        /// <summary>
        /// Starts drawing names for a map from a tile source's vector tiles.
        /// </summary>
        internal void Attach(MapBase map, VectorTileSource source)
        {
            this.map = map;
            this.source = source;
            map.ViewportChanged += (s, e) => InvalidateVisual();
            source.LabelsLoaded += () =>
            {
                // many tiles arrive at once, so one redraw for the lot
                if (!redrawWaiting)
                {
                    redrawWaiting = true;
                    Dispatcher.UIThread.Post(() =>
                    {
                        redrawWaiting = false;
                        InvalidateVisual();
                    }, DispatcherPriority.Background);
                }
            };
        }

        /// <summary>
        /// Where a kind of name goes in line (smaller first), the zooms it shows between, and how it's written.
        /// Zoomed right out it's continents below 3, then countries from 3 to 4, then states (no countries) from 4, then cities from 6.
        /// </summary>
        private static (int Order, double FromZoom, double ToZoom, double Size, Typeface Face, IBrush Brush) Style(string kind)
        {
            return kind switch
            {
                "continent" => (0, 0, 3, 14, BOLD, REGION),
                "state" => (0, 4, 9, 12, BOLD, REGION),
                "country" => (1, 3, 4, 14, BOLD, REGION),
                "city" => (2, 6, 99, 14, BOLD, TEXT),
                "town" => (3, 9, 99, 13, BOLD, TEXT),
                "peak" => (4, 12, 99, 11, BOLD, PEAK_TEXT),
                "water" => (4, 0, 99, 12, ITALIC, WATER),
                "village" => (5, 11, 99, 12, BOLD, TEXT),
                "suburb" => (6, 13, 99, 12, REGULAR, TEXT),
                "hamlet" => (7, 14, 99, 11, REGULAR, TEXT),
                "neighbourhood" => (8, 15, 99, 11, REGULAR, TEXT),
                _ => (-1, 99, 0, 0, REGULAR, TEXT),
            };
        }

        /// <summary>
        /// Whether a name is shown at a zoom: its kind is shown there, and zoomed out only the more important ones.
        /// </summary>
        private static bool Shown(PointLabel label, double zoom)
        {
            (int order, double fromZoom, double toZoom, double _, Typeface _, IBrush _) = Style(label.Kind);
            bool output = 0 <= order && zoom >= fromZoom && zoom < toZoom;
            // the data also names groupings like Americas, Eurasia, Afro-Eurasia and Oceania
            if (output && "continent" == label.Kind)
            {
                output = CONTINENTS.Contains(label.Name);
            }
            if (output && "city" == label.Kind && 10 > zoom && 0 < label.Rank)
            {
                // a few of the biggest at 6 and 7, then many more from 8
                output = label.Rank <= (8 > zoom ? Math.Floor(zoom) - 3 : Math.Floor(zoom) + 2);
            }
            if (output && "peak" == label.Kind && 15 > zoom && 0 < label.Rank)
            {
                output = label.Rank <= (Math.Floor(zoom) - 10) * 2;
            }
            return output;
        }

        public override void Render(DrawingContext context)
        {
            if (null == map || null == source || !IsVisible)
            {
                return;
            }
            double zoom = map.ZoomLevel;
            int dataZoom = Math.Clamp((int)Math.Floor(zoom), 0, DATA_MAX_ZOOM);
            Location? topLeft = map.ViewToLocation(new Point(0, 0));
            Location? bottomRight = map.ViewToLocation(new Point(Bounds.Width, Bounds.Height));
            if (null == topLeft || null == bottomRight)
            {
                return;
            }
            // one tile past each edge, so names whose place is just off screen still show their part that's on it
            (int left, int top) = TileOf(topLeft, dataZoom);
            (int right, int bottom) = TileOf(bottomRight, dataZoom);
            left--;
            top--;
            right++;
            bottom++;
            if ((right - left + 1) * (bottom - top + 1) > MAX_TILES)
            {
                return;
            }
            List<PointLabel> shown = [];
            for (int x = left; x <= right; x++)
            {
                for (int y = top; y <= bottom; y++)
                {
                    List<PointLabel>? labels = source.LabelsIn(dataZoom, x, y);
                    if (null != labels)
                    {
                        shown.AddRange(labels.Where(l => Shown(l, zoom)));
                    }
                }
            }
            List<Rect> taken = [];
            foreach (PointLabel label in shown.OrderBy(l => Style(l.Kind).Order * 1000 + l.Rank))
            {
                Point? spot = map.LocationToView(new Location(label.Latitude, label.Longitude));
                if (null == spot)
                {
                    continue;
                }
                if ("peak" == label.Kind)
                {
                    DrawPeak(context, label, spot.Value, taken);
                }
                else
                {
                    (int _, double _, double _, double size, Typeface face, IBrush brush) = Style(label.Kind);
                    DrawLines(context, [(label.Name, face, size)], new Point(spot.Value.X, spot.Value.Y - size * 0.65), brush, taken);
                }
            }
        }

        private static (int X, int Y) TileOf(Location location, int zoom)
        {
            double n = 1 << zoom;
            double latitude = Math.Clamp(location.Latitude, -85, 85) * Math.PI / 180;
            int x = (int)Math.Floor((location.Longitude + 180) / 360 * n);
            int y = (int)Math.Floor((1 - Math.Log(Math.Tan(latitude) + 1 / Math.Cos(latitude)) / Math.PI) / 2 * n);
            return (x, y);
        }

        private static void DrawPeak(DrawingContext context, PointLabel label, Point spot, List<Rect> taken)
        {
            List<(string, Typeface, double)> lines = [(label.Name, BOLD, 11)];
            if (0 < label.Feet)
            {
                lines.Add(($"{label.Feet:#,0} ft", REGULAR, 10));
            }
            if (DrawLines(context, lines, new Point(spot.X, spot.Y + 5), PEAK_TEXT, taken))
            {
                StreamGeometry mark = new();
                using (StreamGeometryContext path = mark.Open())
                {
                    path.BeginFigure(new Point(spot.X, spot.Y - 4.5), true);
                    path.LineTo(new Point(spot.X + 4.5, spot.Y + 3.5));
                    path.LineTo(new Point(spot.X - 4.5, spot.Y + 3.5));
                    path.EndFigure(true);
                }
                context.DrawGeometry(PEAK, PEAK_EDGE, mark);
            }
        }

        /// <summary>
        /// Writes lines of text centred under a spot, with a white halo, unless they'd land on a name already drawn.
        /// </summary>
        /// <returns>Whether it was drawn.</returns>
        private static bool DrawLines(DrawingContext context, List<(string Text, Typeface Face, double Size)> lines, Point top, IBrush brush, List<Rect> taken)
        {
            List<FormattedText> texts = [.. lines.Select(l => new FormattedText(l.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, l.Face, l.Size, brush))];
            double width = texts.Max(t => t.Width);
            double height = texts.Sum(t => t.Height);
            Rect box = new(top.X - width / 2 - 2, top.Y - 1, width + 4, height + 2);
            bool output = !taken.Exists(r => r.Intersects(box));
            if (output)
            {
                taken.Add(box);
                double y = top.Y;
                foreach (FormattedText text in texts)
                {
                    Geometry? shape = text.BuildGeometry(new Point(top.X - text.Width / 2, y));
                    if (null != shape)
                    {
                        context.DrawGeometry(null, HALO, shape);
                        context.DrawGeometry(brush, null, shape);
                    }
                    y += text.Height;
                }
            }
            return output;
        }
    }
}
