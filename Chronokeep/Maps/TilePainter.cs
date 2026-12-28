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

using SkiaSharp;
using System;
using System.Collections.Generic;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Draws one map tile: land cover, water, buildings, roads and trails, then road and river names.
    /// </summary>
    internal class TilePainter(SKCanvas canvas, int zoom, int scale, int subX, int subY)
    {
        // How big a tile is drawn. The canvas is scaled up for sharper pictures.
        internal const float SIZE = 256;

        internal static readonly SKColor LAND = new(0xf2, 0xef, 0xe9);
        private static readonly SKColor WATER = new(0xaa, 0xd3, 0xdf);
        private static readonly SKColor WOOD = new(0xad, 0xd1, 0x9e);
        private static readonly SKColor GRASS = new(0xcd, 0xeb, 0xb0);
        private static readonly SKColor PROTECTED = new(0xd4, 0xe6, 0xc3);
        private static readonly SKColor PARK = new(0xc8, 0xfa, 0xcc);
        private static readonly SKColor RESIDENTIAL = new(0xe0, 0xdf, 0xdf);
        private static readonly SKColor BUILDING = new(0xd9, 0xd0, 0xc9);
        private static readonly SKColor BUILDING_EDGE = new(0xc4, 0xb6, 0xab);
        private static readonly SKColor CASING = new(0xb5, 0xae, 0xa6);
        private static readonly SKColor TRAIL = new(0xc8, 0x55, 0x3c);
        private static readonly SKColor TRACK = new(0x99, 0x66, 0x00);
        private static readonly SKColor LABEL = new(0x33, 0x33, 0x33);
        private static readonly SKColor WATER_LABEL = new(0x2a, 0x6c, 0xa3);
        private static readonly SKColor HALO = SKColors.White.WithAlpha(220);
        // Brighter colors for over satellite photos, which are mostly dark, each with a dark edge.
        private static readonly SKColor PHOTO_TRAIL = new(0xff, 0xbe, 0x28);
        private static readonly SKColor PHOTO_TRACK = new(0xff, 0xeb, 0xaa);
        private static readonly SKColor PHOTO_CYCLEWAY = new(0x8c, 0xd2, 0xff);
        private static readonly SKColor PHOTO_EDGE = new(0x1e, 0x14, 0x0a, 0xaa);
        private static readonly SKColor PHOTO_HALO = new(0x14, 0x14, 0x14, 0xdc);
        // How well roads show over photos. The road in the photo should still be seen.
        private const byte PHOTO_ROAD_ALPHA = 150;
        private static readonly SKTypeface REGULAR = SKTypeface.FromFamilyName(null, SKFontStyle.Normal);
        private static readonly SKTypeface BOLD = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
        private static readonly SKTypeface ITALIC = SKTypeface.FromFamilyName(null, SKFontStyle.Italic);

        // labels already drawn, so names don't land on top of each other
        private readonly List<SKRect> taken = [];
        private uint extent = 4096;

        public void Draw(List<VectorTile.Layer> layers)
        {
            canvas.Clear(LAND);
            canvas.ClipRect(new SKRect(0, 0, SIZE, SIZE));
            VectorTile.Layer? Find(string name) => layers.Find(l => l.Name == name);
            FillAreas(Find("landuse"), f => f.Text("class") switch
            {
                "residential" or "suburb" or "neighbourhood" => RESIDENTIAL,
                "commercial" or "retail" => new SKColor(0xf2, 0xda, 0xd9),
                "industrial" => new SKColor(0xeb, 0xdb, 0xe8),
                "cemetery" => new SKColor(0xaa, 0xcb, 0xaf),
                "school" or "college" or "university" or "hospital" => new SKColor(0xff, 0xff, 0xe5),
                "stadium" or "pitch" or "playground" => new SKColor(0xaa, 0xe0, 0xcb),
                _ => null,
            });
            // national forests, wilderness, national parks and reserves: a light tint under the land cover, since
            // zoomed out the tiles keep very little forest, and these are most of the mountains
            FillAreas(Find("park"), f => f.Text("class") is "park" or "game_land" ? null : PROTECTED);
            FillAreas(Find("landcover"), f => f.Text("class") switch
            {
                "wood" => WOOD,
                "grass" => GRASS,
                "farmland" => new SKColor(0xee, 0xf0, 0xd5),
                "wetland" => new SKColor(0xd6, 0xec, 0xe0),
                "sand" => new SKColor(0xf5, 0xe9, 0xc6),
                "rock" => new SKColor(0xee, 0xe5, 0xdc),
                "ice" => new SKColor(0xdd, 0xec, 0xec),
                _ => null,
            });
            // only city parks are filled: reserves, conservation land and national parks are outlined, so the forest inside shows
            FillAreas(Find("park"), f => "park" == f.Text("class") ? PARK.WithAlpha(150) : null);
            FillAreas(Find("water"), f => WATER);
            DrawWaterways(Find("waterway"));
            DrawBorders(Find("boundary"));
            if (14 <= zoom)
            {
                FillAreas(Find("building"), f => BUILDING, BUILDING_EDGE);
            }
            OutlineParks(Find("park"));
            DrawRoads(Find("transportation"));
            // place, peak and water names are drawn over the map by LabelLayer, at the same size at every zoom
            DrawLineNames(Find("waterway"), WATER_LABEL, HALO, ITALIC, 11);
            DrawLineNames(Find("transportation_name"), LABEL, HALO, REGULAR, 11);
        }

        /// <summary>
        /// Draws only what satellite photos don't show well, on a clear background: roads, trails and their names.
        /// </summary>
        public void DrawOverPhoto(List<VectorTile.Layer> layers)
        {
            canvas.Clear(SKColors.Transparent);
            canvas.ClipRect(new SKRect(0, 0, SIZE, SIZE));
            DrawRoadsOverPhoto(layers.Find(l => "transportation" == l.Name));
            DrawLineNames(layers.Find(l => "transportation_name" == l.Name), SKColors.White, PHOTO_HALO, REGULAR, 11);
        }

        private SKPoint Pixel(long x, long y)
        {
            return new SKPoint(
                (float)(((double)x / extent * scale - subX) * SIZE),
                (float)(((double)y / extent * scale - subY) * SIZE));
        }

        /// <summary>
        /// A feature's lines (or rings), in pixels.
        /// </summary>
        private List<List<SKPoint>> Lines(VectorTile.Feature feature)
        {
            List<List<SKPoint>> output = [];
            List<SKPoint>? line = null;
            long x = 0, y = 0;
            int index = 0;
            List<uint> geometry = feature.Geometry;
            while (index < geometry.Count)
            {
                uint command = geometry[index++];
                int id = (int)(command & 7), count = (int)(command >> 3);
                if (7 == id && null != line && 0 < line.Count)
                {
                    line.Add(line[0]);
                    continue;
                }
                for (int c = 0; c < count; c++)
                {
                    x += VectorTile.ZigZag(geometry[index++]);
                    y += VectorTile.ZigZag(geometry[index++]);
                    if (1 == id)
                    {
                        line = [];
                        output.Add(line);
                    }
                    line?.Add(Pixel(x, y));
                }
            }
            return output;
        }

        private SKPath PathOf(VectorTile.Feature feature)
        {
            SKPath output = new() { FillType = SKPathFillType.EvenOdd };
            foreach (List<SKPoint> line in Lines(feature))
            {
                output.AddPoly([.. line], false);
            }
            return output;
        }

        private void FillAreas(VectorTile.Layer? layer, Func<VectorTile.Feature, SKColor?> color, SKColor? edge = null)
        {
            if (null == layer)
            {
                return;
            }
            extent = layer.Extent;
            using SKPaint fill = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
            using SKPaint stroke = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeWidth = 0.5f };
            foreach (VectorTile.Feature feature in layer.Features)
            {
                SKColor? shade = 3 == feature.Type ? color(feature) : null;
                if (null == shade)
                {
                    continue;
                }
                using SKPath path = PathOf(feature);
                fill.Color = shade.Value;
                canvas.DrawPath(path, fill);
                if (null != edge)
                {
                    stroke.Color = edge.Value;
                    canvas.DrawPath(path, stroke);
                }
            }
        }

        private void OutlineParks(VectorTile.Layer? layer)
        {
            // only up close: zoomed out, the outlines of national forests and conservation land turn into heavy boxes
            if (null == layer || 13 > zoom)
            {
                return;
            }
            extent = layer.Extent;
            using SKPaint paint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, Color = new SKColor(0x4c, 0xa0, 0x4c, 0x70), StrokeWidth = 1 };
            foreach (VectorTile.Feature feature in layer.Features)
            {
                if (3 == feature.Type && "park" != feature.Text("class"))
                {
                    using SKPath path = PathOf(feature);
                    canvas.DrawPath(path, paint);
                }
            }
        }

        /// <summary>
        /// Line width for a road class: about right at zoom 14, and growing as the map zooms in.
        /// </summary>
        private float Width(double atFourteen)
        {
            return (float)Math.Clamp(atFourteen * Math.Pow(2, (zoom - 14) * 0.7), 0.4, 28);
        }

        /// <summary>
        /// Country borders solid from zoom 3, state and province borders dashed from 4. None below 3, where only
        /// continent names show. Sea borders are left out.
        /// </summary>
        private void DrawBorders(VectorTile.Layer? layer)
        {
            if (null == layer)
            {
                return;
            }
            extent = layer.Extent;
            using SKPaint country = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, Color = new SKColor(0x8c, 0x74, 0xa0), StrokeWidth = 1.4f, StrokeJoin = SKStrokeJoin.Round };
            using SKPaint state = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, Color = new SKColor(0x7e, 0x68, 0x94), StrokeWidth = 1.3f, StrokeJoin = SKStrokeJoin.Round, PathEffect = SKPathEffect.CreateDash([6, 3], 0) };
            foreach (VectorTile.Feature feature in layer.Features)
            {
                double level = feature.Number("admin_level");
                // no borders below 3, where only continent names show; state lines start with the state names, at 4
                if (2 != feature.Type || 1 == feature.Number("maritime") || (2 != level && 4 != level) || 3 > zoom || (4 == level && 4 > zoom))
                {
                    continue;
                }
                using SKPath path = PathOf(feature);
                canvas.DrawPath(path, 2 == level ? country : state);
            }
        }

        private void DrawWaterways(VectorTile.Layer? layer)
        {
            if (null == layer)
            {
                return;
            }
            extent = layer.Extent;
            using SKPaint paint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, Color = WATER, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            foreach (VectorTile.Feature feature in layer.Features)
            {
                paint.StrokeWidth = Width("river" == feature.Text("class") ? 3 : 1);
                using SKPath path = PathOf(feature);
                canvas.DrawPath(path, paint);
            }
        }

        private static int Rank(string kind)
        {
            return kind switch
            {
                "path" => 0,
                "track" => 1,
                "service" => 2,
                "minor" => 3,
                "tertiary" => 4,
                "secondary" => 5,
                "primary" => 6,
                "trunk" => 7,
                "motorway" => 8,
                _ => -1,
            };
        }

        /// <summary>
        /// Roads, trails and railways. None zoomed out past 7, and at 7 only the main highways.
        /// </summary>
        private void DrawRoads(VectorTile.Layer? layer)
        {
            if (null == layer || 7 > zoom)
            {
                return;
            }
            extent = layer.Extent;
            List<(VectorTile.Feature Feature, string Kind, bool Bridge)> roads = [];
            List<VectorTile.Feature> footways = [];
            using SKPaint rail = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, Color = new SKColor(0x99, 0x99, 0x99), StrokeWidth = Width(1.5) };
            foreach (VectorTile.Feature feature in layer.Features)
            {
                string kind = feature.Text("class");
                if (("rail" == kind || "transit" == kind) && 8 <= zoom)
                {
                    using SKPath path = PathOf(feature);
                    canvas.DrawPath(path, rail);
                }
                else if (IsRoad(feature, kind))
                {
                    // sidewalks, crossings and steps: left out unless close, then thin grey dots
                    if (IsSidewalk(feature, kind))
                    {
                        if (16 <= zoom)
                        {
                            footways.Add(feature);
                        }
                        continue;
                    }
                    roads.Add((feature, kind, "bridge" == feature.Text("brunnel")));
                }
            }
            using (SKPaint dots = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, Color = new SKColor(0x88, 0x88, 0x88), StrokeWidth = 1, PathEffect = SKPathEffect.CreateDash([1.5f, 2], 0) })
            {
                foreach (VectorTile.Feature feature in footways)
                {
                    using SKPath path = PathOf(feature);
                    canvas.DrawPath(path, dots);
                }
            }
            // bridges over everything, then bigger roads over smaller ones
            roads.Sort((a, b) => a.Bridge != b.Bridge ? a.Bridge.CompareTo(b.Bridge) : Rank(a.Kind).CompareTo(Rank(b.Kind)));
            using SKPaint paint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            foreach (bool casing in new[] { true, false })
            {
                foreach ((VectorTile.Feature feature, string kind, bool _) in roads)
                {
                    (double width, SKColor color, bool dashed) = "cycleway" == feature.Text("subclass") ? (1.2, new SKColor(0x30, 0x50, 0xd8), true) : kind switch
                    {
                        "motorway" => (4.0, new SKColor(0xe8, 0x92, 0xa2), false),
                        "trunk" => (3.6, new SKColor(0xf9, 0xb2, 0x9c), false),
                        "primary" => (3.6, new SKColor(0xfc, 0xd6, 0xa4), false),
                        "secondary" => (3.2, new SKColor(0xf7, 0xfa, 0xbf), false),
                        "tertiary" => (2.8, SKColors.White, false),
                        "minor" => (2.2, SKColors.White, false),
                        "service" => (1.3, SKColors.White, false),
                        "track" => (1.1, TRACK, true),
                        _ => (1.0, TRAIL, true),
                    };
                    using SKPath path = PathOf(feature);
                    if (dashed)
                    {
                        if (!casing)
                        {
                            // trails stay thin up close, so they read as trails and not as roads
                            float w = Math.Min(2.5f, Width(width));
                            paint.StrokeWidth = Math.Max(1, w);
                            paint.Color = color;
                            paint.PathEffect = Dashes(w);
                            canvas.DrawPath(path, paint);
                            paint.PathEffect = null;
                        }
                        continue;
                    }
                    float inner = Width(width);
                    paint.StrokeWidth = casing ? inner + Math.Max(1, inner * 0.35f) : inner;
                    paint.Color = casing ? CASING : color;
                    canvas.DrawPath(path, paint);
                }
            }
        }

        /// <summary>
        /// Thin white lines for roads, and bright dashes for trails. Sidewalks and railways are left to the photo.
        /// </summary>
        private void DrawRoadsOverPhoto(VectorTile.Layer? layer)
        {
            if (null == layer || 7 > zoom)
            {
                return;
            }
            extent = layer.Extent;
            List<VectorTile.Feature> trails = [];
            using SKPaint paint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            // Roads are made see-through all together, so they aren't brighter where they cross.
            using SKPaint seeThrough = new() { Color = SKColors.White.WithAlpha(PHOTO_ROAD_ALPHA) };
            canvas.SaveLayer(seeThrough);
            paint.Color = SKColors.White;
            foreach (VectorTile.Feature feature in layer.Features)
            {
                string kind = feature.Text("class");
                if (!IsRoad(feature, kind) || IsSidewalk(feature, kind))
                {
                    continue;
                }
                if (kind is "path" or "track")
                {
                    trails.Add(feature);
                    continue;
                }
                paint.StrokeWidth = Math.Min(5, Width(Rank(kind) >= Rank("primary") ? 1.8 : "service" == kind ? 0.7 : 1.2));
                using SKPath path = PathOf(feature);
                canvas.DrawPath(path, paint);
            }
            canvas.Restore();
            float width = Math.Clamp(Width(1), 1, 2.5f);
            foreach (bool edge in new[] { true, false })
            {
                foreach (VectorTile.Feature feature in trails)
                {
                    using SKPath path = PathOf(feature);
                    paint.StrokeWidth = edge ? width + 2 : width;
                    paint.Color = edge ? PHOTO_EDGE
                        : "cycleway" == feature.Text("subclass") ? PHOTO_CYCLEWAY
                        : "track" == feature.Text("class") ? PHOTO_TRACK : PHOTO_TRAIL;
                    using SKPathEffect? dashes = edge ? null : Dashes(width);
                    paint.PathEffect = dashes;
                    canvas.DrawPath(path, paint);
                    paint.PathEffect = null;
                }
            }
        }

        private static SKPathEffect Dashes(float width)
        {
            return SKPathEffect.CreateDash([Math.Max(2, width * 2.5f), Math.Max(1.5f, width * 1.5f)], 0);
        }

        /// <summary>
        /// Whether something in the roads layer is a road or trail that shows at this zoom.
        /// </summary>
        private bool IsRoad(VectorTile.Feature feature, string kind)
        {
            return 0 <= Rank(kind) && 2 == feature.Type && (8 <= zoom || Rank(kind) >= Rank("primary"));
        }

        private static bool IsSidewalk(VectorTile.Feature feature, string kind)
        {
            return "path" == kind && feature.Text("subclass") is "footway" or "steps" or "pedestrian";
        }

        /// <summary>
        /// Writes names along their lines. A name is only placed where all of it fits inside this tile and the
        /// line doesn't bend much under it, since the tile next door can't finish a name that runs off the edge.
        /// </summary>
        private void DrawLineNames(VectorTile.Layer? layer, SKColor color, SKColor edge, SKTypeface face, float size)
        {
            if (null == layer || 13 > zoom)
            {
                return;
            }
            extent = layer.Extent;
            using SKFont font = new(face, size);
            using SKPaint halo = new() { Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = edge, IsAntialias = true, StrokeJoin = SKStrokeJoin.Round };
            using SKPaint fill = new() { Style = SKPaintStyle.Fill, Color = color, IsAntialias = true };
            foreach (VectorTile.Feature feature in layer.Features)
            {
                string name = feature.EnglishName();
                if ("" == name || 2 != feature.Type)
                {
                    continue;
                }
                float width = font.MeasureText(name);
                foreach (List<SKPoint> line in Lines(feature))
                {
                    if (TryPlace(line, width, out List<SKPoint> stretch))
                    {
                        List<SKRect> boxes = Boxes(stretch, size);
                        if (boxes.Exists(b => taken.Exists(r => r.IntersectsWith(b))))
                        {
                            continue;
                        }
                        taken.AddRange(boxes);
                        using SKPath path = new();
                        path.AddPoly([.. stretch], false);
                        canvas.DrawTextOnPath(name, path, 0, size * 0.35f, SKTextAlign.Left, font, halo);
                        canvas.DrawTextOnPath(name, path, 0, size * 0.35f, SKTextAlign.Left, font, fill);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Finds a piece of the line long enough for the name, inside the tile and fairly straight, trying the
        /// middle first. The piece runs left to right so the name isn't upside down.
        /// </summary>
        private static bool TryPlace(List<SKPoint> line, float width, out List<SKPoint> stretch)
        {
            stretch = [];
            List<float> along = [0];
            for (int i = 1; i < line.Count; i++)
            {
                along.Add(along[^1] + SKPoint.Distance(line[i - 1], line[i]));
            }
            float total = along[^1];
            if (total < width + 10)
            {
                return false;
            }
            float middle = total / 2;
            for (int step = 0; step < 12; step++)
            {
                float centre = middle + (0 == step % 2 ? 1 : -1) * (step + 1) / 2 * 30;
                float start = centre - width / 2, end = centre + width / 2;
                if (0 > start || total < end)
                {
                    continue;
                }
                List<SKPoint> piece = [PointAt(line, along, start)];
                for (int i = 0; i < line.Count; i++)
                {
                    if (along[i] > start && along[i] < end)
                    {
                        piece.Add(line[i]);
                    }
                }
                piece.Add(PointAt(line, along, end));
                const float MARGIN = 3;
                bool inside = piece.TrueForAll(p => MARGIN < p.X && SIZE - MARGIN > p.X && MARGIN < p.Y && SIZE - MARGIN > p.Y);
                if (!inside || Bend(piece) > 0.8)
                {
                    continue;
                }
                if (piece[^1].X < piece[0].X)
                {
                    piece.Reverse();
                }
                stretch = piece;
                return true;
            }
            return false;
        }

        private static SKPoint PointAt(List<SKPoint> line, List<float> along, float distance)
        {
            for (int i = 1; i < line.Count; i++)
            {
                if (along[i] >= distance)
                {
                    float piece = along[i] - along[i - 1];
                    float fraction = 0 < piece ? (distance - along[i - 1]) / piece : 0;
                    return new SKPoint(line[i - 1].X + (line[i].X - line[i - 1].X) * fraction, line[i - 1].Y + (line[i].Y - line[i - 1].Y) * fraction);
                }
            }
            return line[^1];
        }

        /// <summary>
        /// How much a piece of line turns in total, in radians.
        /// </summary>
        private static double Bend(List<SKPoint> piece)
        {
            double output = 0;
            for (int i = 2; i < piece.Count; i++)
            {
                double a = Math.Atan2(piece[i - 1].Y - piece[i - 2].Y, piece[i - 1].X - piece[i - 2].X);
                double b = Math.Atan2(piece[i].Y - piece[i - 1].Y, piece[i].X - piece[i - 1].X);
                double turn = Math.Abs(b - a);
                output += Math.Min(turn, 2 * Math.PI - turn);
            }
            return output;
        }

        private static List<SKRect> Boxes(List<SKPoint> stretch, float size)
        {
            List<SKRect> output = [];
            foreach (SKPoint p in stretch)
            {
                output.Add(new SKRect(p.X - size / 2, p.Y - size / 2, p.X + size / 2, p.Y + size / 2));
            }
            for (int i = 1; i < stretch.Count; i++)
            {
                SKPoint mid = new((stretch[i - 1].X + stretch[i].X) / 2, (stretch[i - 1].Y + stretch[i].Y) / 2);
                output.Add(new SKRect(mid.X - size / 2, mid.Y - size / 2, mid.X + size / 2, mid.Y + size / 2));
            }
            return output;
        }
    }
}
