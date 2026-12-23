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
using MapControl;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// The part of the map a picture of a course shows. Places are how far across and down the whole map they are, from 0 to 1.
    /// </summary>
    /// <param name="Width">How wide it's meant to be shown, in pixels. The picture itself is bigger, so it's sharp.</param>
    /// <param name="Height">How tall it's meant to be shown, in pixels.</param>
    /// <param name="Zoom">The zoom level it's drawn from.</param>
    internal record PictureArea(int Width, int Height, int Zoom, double Left, double Top, double Right, double Bottom)
    {
        // Room for the names over the segments, and the map's credits along the bottom.
        private const double PADDING = 45;
        private const double BOTTOM_PADDING = 60;
        private const double MOST_ZOOM = 16;

        /// <summary>
        /// Finds the area that has all of a course in it.
        /// </summary>
        internal static PictureArea Around(IReadOnlyList<Location> line, int width, int height)
        {
            List<(double X, double Y)> spots = [.. line.Select(x => Spot(x.Latitude, x.Longitude))];
            double left = spots.Min(x => x.X), right = spots.Max(x => x.X), top = spots.Min(x => x.Y), bottom = spots.Max(x => x.Y);
            // How many pixels wide the whole map would be.
            double world = TilePainter.SIZE * Math.Pow(2, MOST_ZOOM);
            if (right > left)
            {
                world = Math.Min(world, (width - PADDING * 2) / (right - left));
            }
            if (bottom > top)
            {
                world = Math.Min(world, (height - PADDING - BOTTOM_PADDING) / (bottom - top));
            }
            // Names on the map are drawn for one zoom level, so it's the one closest to their usual size.
            int zoom = Math.Max(0, (int)Math.Floor(Math.Log2(world / TilePainter.SIZE) + 0.3));
            double middle = (top + bottom) / 2 + (BOTTOM_PADDING - PADDING) / 2 / world;
            double x = (left + right) / 2 - width / 2.0 / world, y = middle - height / 2.0 / world;
            return new PictureArea(width, height, zoom, x, y, x + width / world, y + height / world);
        }

        internal static (double X, double Y) Spot(double latitude, double longitude)
        {
            double radians = Math.Clamp(latitude, -85, 85) * Math.PI / 180;
            return ((longitude + 180) / 360, (1 - Math.Log(Math.Tan(radians) + 1 / Math.Cos(radians)) / Math.PI) / 2);
        }
    }

    /// <summary>
    /// Draws the map under a course as one picture, for pages that can't use the map tiles themselves. The tiles are kept on
    /// this computer, so once a course's picture has been drawn it can be drawn again without a connection.
    /// </summary>
    internal class CoursePictures(MapData data)
    {
        /// <summary>The sizes a course is drawn in: one for computers and tablets, and one for phones.</summary>
        internal static readonly (int Width, int Height)[] SIZES = [(950, 420), (420, 420)];

        // How many times bigger than it's shown the picture is drawn.
        private const int SHARPNESS = 2;
        private const int QUALITY = 85;
        // The most pictures kept in memory.
        private const int MOST_KEPT = 40;
        // How long before a picture that's missing part of the map is drawn again.
        private static readonly TimeSpan RETRY_AFTER = TimeSpan.FromSeconds(30);

        // The names on the map, most important first, with the zoom level they show from and how big they are.
        private static readonly Dictionary<string, (int Order, int FromZoom, float Size)> NAMES = new()
        {
            { "city", (0, 6, 14) },
            { "town", (1, 9, 13) },
            { "peak", (2, 12, 11) },
            { "water", (2, 0, 12) },
            { "village", (3, 11, 12) },
            { "suburb", (4, 13, 12) },
            { "hamlet", (5, 14, 11) },
            { "neighbourhood", (6, 15, 11) },
        };
        private static readonly SKColor TEXT = new(0x33, 0x33, 0x33);
        private static readonly SKColor WATER = new(0x2a, 0x6c, 0xa3);
        private static readonly SKColor PEAK = new(0x5a, 0x3a, 0x1b);

        private readonly Dictionary<PictureArea, Task<Picture>> pictures = [];

        /// <summary>A drawn picture.</summary>
        /// <param name="Contents">The picture as a WebP file, or null if none of the map could be found.</param>
        /// <param name="Complete">Whether all of the map is on it.</param>
        internal record Picture(byte[]? Contents, bool Complete);

        /// <summary>
        /// Gets the picture of an area. It's only drawn the first time it's asked for.
        /// </summary>
        internal Task<Picture> Get(PictureArea area)
        {
            lock (pictures)
            {
                if (!pictures.TryGetValue(area, out Task<Picture>? output))
                {
                    if (MOST_KEPT <= pictures.Count)
                    {
                        pictures.Clear();
                    }
                    output = Task.Run(() => Draw(area));
                    pictures[area] = output;
                    _ = ForgetIncomplete(area, output);
                }
                return output;
            }
        }

        /// <summary>
        /// Draws every size of a course's picture, so its part of the map is on this computer before it's needed.
        /// </summary>
        internal void Prepare(IReadOnlyList<Location> line)
        {
            foreach ((int width, int height) in SIZES)
            {
                _ = Get(PictureArea.Around(line, width, height));
            }
        }

        private async Task ForgetIncomplete(PictureArea area, Task<Picture> picture)
        {
            if (!(await picture).Complete)
            {
                await Task.Delay(RETRY_AFTER);
                lock (pictures)
                {
                    pictures.Remove(area);
                }
            }
        }

        private async Task<Picture> Draw(PictureArea area)
        {
            Picture output = new(null, false);
            try
            {
                int count = 1 << area.Zoom;
                int scale = 1 << Math.Max(0, area.Zoom - VectorTileSource.DATA_MAX_ZOOM);
                Dictionary<(int X, int Y), Task<List<VectorTile.Layer>?>> tiles = [];
                for (int x = (int)Math.Floor(area.Left * count); x <= (int)Math.Floor(area.Right * count); x++)
                {
                    for (int y = Math.Max(0, (int)Math.Floor(area.Top * count)); y <= Math.Min(count - 1, (int)Math.Floor(area.Bottom * count)); y++)
                    {
                        (int, int) tile = (((x % count) + count) % count / scale, y / scale);
                        if (!tiles.ContainsKey(tile))
                        {
                            tiles[tile] = Load(area.Zoom, tile.Item1, tile.Item2);
                        }
                    }
                }
                await Task.WhenAll(tiles.Values);
                bool complete = tiles.Values.All(x => null != x.Result);
                if (tiles.Values.Any(x => null != x.Result))
                {
                    output = new Picture(Paint(area, scale, tiles.ToDictionary(x => x.Key, x => x.Value.Result)), complete);
                }
            }
            catch (Exception e)
            {
                Log.E("Maps.CoursePictures", $"Unable to draw a course's picture. {e.Message}");
            }
            return output;
        }

        // The contents of a map tile, or null if it can't be downloaded.
        private async Task<List<VectorTile.Layer>?> Load(int zoom, int x, int y)
        {
            List<VectorTile.Layer>? output = null;
            try
            {
                output = VectorTile.Parse(await data.Tile(Math.Min(zoom, VectorTileSource.DATA_MAX_ZOOM), x, y));
            }
            catch (Exception e)
            {
                Log.D("Maps.CoursePictures", $"Unable to get map tile {zoom}/{x}/{y}. {e.Message}");
            }
            return output;
        }

        private static byte[] Paint(PictureArea area, int scale, Dictionary<(int X, int Y), List<VectorTile.Layer>?> tiles)
        {
            int count = 1 << area.Zoom;
            double world = TilePainter.SIZE * count;
            float width = (float)((area.Right - area.Left) * world), height = (float)((area.Bottom - area.Top) * world);
            using SKBitmap bitmap = new((int)Math.Round(width * SHARPNESS), (int)Math.Round(height * SHARPNESS));
            using SKCanvas canvas = new(bitmap);
            canvas.Clear(TilePainter.LAND);
            canvas.Scale(SHARPNESS);
            // Tiles start on whole pixels, so there aren't lines between them.
            double left = Math.Round(area.Left * world * SHARPNESS) / SHARPNESS, top = Math.Round(area.Top * world * SHARPNESS) / SHARPNESS;
            for (int x = (int)Math.Floor(area.Left * count); x <= (int)Math.Floor(area.Right * count); x++)
            {
                for (int y = (int)Math.Floor(area.Top * count); y <= (int)Math.Floor(area.Bottom * count); y++)
                {
                    int column = ((x % count) + count) % count;
                    if (tiles.GetValueOrDefault((column / scale, y / scale)) is not List<VectorTile.Layer> layers || 0 > y)
                    {
                        continue;
                    }
                    canvas.Save();
                    canvas.Translate((float)(x * (double)TilePainter.SIZE - left), (float)(y * (double)TilePainter.SIZE - top));
                    canvas.ClipRect(new SKRect(0, 0, TilePainter.SIZE, TilePainter.SIZE));
                    new TilePainter(canvas, area.Zoom, scale, column % scale, y % scale).Draw(layers);
                    canvas.Restore();
                }
            }
            List<PointLabel> names = [];
            foreach (((int x, int y), List<VectorTile.Layer>? layers) in tiles)
            {
                names.AddRange(VectorTileSource.ReadLabels(layers ?? [], Math.Min(area.Zoom, VectorTileSource.DATA_MAX_ZOOM), x, y));
            }
            DrawNames(canvas, names, area.Zoom, label =>
            {
                (double x, double y) = PictureArea.Spot(label.Latitude, label.Longitude);
                return new SKPoint((float)(x * world - left), (float)(y * world - top));
            });
            using SKImage image = SKImage.FromBitmap(bitmap);
            using SKData picture = image.Encode(SKEncodedImageFormat.Webp, QUALITY);
            return picture.ToArray();
        }

        // Writes the names of places, leaving out ones that would land on another.
        private static void DrawNames(SKCanvas canvas, List<PointLabel> names, int zoom, Func<PointLabel, SKPoint> find)
        {
            using SKTypeface bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
            using SKTypeface italic = SKTypeface.FromFamilyName(null, SKFontStyle.Italic);
            using SKPaint halo = new() { Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = SKColors.White.WithAlpha(220), IsAntialias = true, StrokeJoin = SKStrokeJoin.Round };
            using SKPaint fill = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
            List<SKRect> taken = [];
            foreach (PointLabel label in names.Where(x => NAMES.TryGetValue(x.Kind, out var name) && zoom >= name.FromZoom).OrderBy(x => NAMES[x.Kind].Order).ThenBy(x => x.Rank))
            {
                float size = NAMES[label.Kind].Size;
                using SKFont font = new("water" == label.Kind ? italic : bold, size);
                SKPoint spot = find(label);
                float width = font.MeasureText(label.Name);
                SKRect box = new(spot.X - width / 2 - 2, spot.Y - size * 0.7f, spot.X + width / 2 + 2, spot.Y + size * 0.7f);
                if (taken.Exists(x => x.IntersectsWith(box)))
                {
                    continue;
                }
                taken.Add(box);
                fill.Color = "water" == label.Kind ? WATER : "peak" == label.Kind ? PEAK : TEXT;
                canvas.DrawText(label.Name, spot.X, spot.Y + size * 0.35f, SKTextAlign.Center, font, halo);
                canvas.DrawText(label.Name, spot.X, spot.Y + size * 0.35f, SKTextAlign.Center, font, fill);
            }
        }
    }
}
