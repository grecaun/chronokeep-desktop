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

using Avalonia.Media;
using Avalonia.Media.Imaging;
using Chronokeep.Helpers;
using MapControl;
using SkiaSharp;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Map tiles drawn here from vector tiles, since the map control only shows pictures. Vector tiles stop at zoom 14;
    /// closer than that, part of the zoom 14 tile is drawn larger.
    /// </summary>
    /// <param name="overPhotos">Whether to only draw what goes over satellite photos: roads, trails and their names.</param>
    internal class VectorTileSource(MapData data, bool overPhotos = false) : TileSource
    {
        internal const int DATA_MAX_ZOOM = 14;
        // Drawn at twice the size, so tiles are sharp on high resolution screens.
        private const int PIXELS = 512;

        private readonly ConcurrentDictionary<(int, int, int), List<PointLabel>> labels = new();
        private readonly ConcurrentDictionary<(int, int, int), Task> loadingLabels = new();

        /// <summary>Raised, on any thread, when a tile's names are ready.</summary>
        internal event Action? LabelsLoaded;

        /// <summary>
        /// The names in one vector tile, or null if it hasn't been downloaded. Asking starts the download.
        /// </summary>
        internal List<PointLabel>? LabelsIn(int zoom, int x, int y)
        {
            int count = 1 << zoom;
            if (0 > y || count <= y)
            {
                return [];
            }
            x = ((x % count) + count) % count;
            (int, int, int) key = (zoom, x, y);
            if (!labels.TryGetValue(key, out List<PointLabel>? output))
            {
                loadingLabels.GetOrAdd(key, _ => LoadLabels(zoom, x, y));
            }
            return output;
        }

        private async Task LoadLabels(int zoom, int x, int y)
        {
            try
            {
                byte[] tile = await data.Tile(zoom, x, y);
                labels[(zoom, x, y)] = await Task.Run(() => ReadLabels(VectorTile.Parse(tile), zoom, x, y));
                LabelsLoaded?.Invoke();
            }
            catch (Exception e)
            {
                Log.D("Maps.VectorTileSource", $"Unable to read the names in tile {zoom}/{x}/{y}. {e.Message}");
            }
            loadingLabels.TryRemove((zoom, x, y), out Task? _);
        }

        internal static List<PointLabel> ReadLabels(List<VectorTile.Layer> layers, int zoom, int x, int y)
        {
            List<PointLabel> output = [];
            foreach (VectorTile.Layer layer in layers)
            {
                if (layer.Name is not ("place" or "mountain_peak" or "water_name"))
                {
                    continue;
                }
                foreach (VectorTile.Feature feature in layer.Features)
                {
                    string name = feature.EnglishName();
                    if (1 != feature.Type || "" == name || 3 > feature.Geometry.Count)
                    {
                        continue;
                    }
                    string kind = layer.Name switch
                    {
                        "place" => feature.Text("class"),
                        "water_name" => "water",
                        _ => feature.Text("class") is "peak" or "volcano" ? "peak" : "",
                    };
                    if ("" == kind)
                    {
                        continue;
                    }
                    // A point is one move-to: command, then x and y.
                    double px = x + (double)VectorTile.ZigZag(feature.Geometry[1]) / layer.Extent;
                    double py = y + (double)VectorTile.ZigZag(feature.Geometry[2]) / layer.Extent;
                    double n = 1 << zoom;
                    double longitude = px / n * 360 - 180;
                    double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * py / n))) * 180 / Math.PI;
                    output.Add(new PointLabel(kind, name, feature.Number("rank"), feature.Number("ele_ft"), latitude, longitude));
                }
            }
            return output;
        }

        public override Uri GetUri(int zoomLevel, int column, int row)
        {
            return new Uri($"vectortile://{zoomLevel}/{column}/{row}");
        }

        public override Task<IImage> LoadImageAsync(Uri uri)
        {
            string[] parts = uri.AbsolutePath.Trim('/').Split('/');
            return LoadImageAsync(int.Parse(uri.Host), int.Parse(parts[0]), int.Parse(parts[1]));
        }

        public override async Task<IImage> LoadImageAsync(int zoomLevel, int column, int row)
        {
            IImage? output = null;
            try
            {
                int scale = 1 << Math.Max(0, zoomLevel - DATA_MAX_ZOOM);
                byte[] tile = await data.Tile(Math.Min(zoomLevel, DATA_MAX_ZOOM), column / scale, row / scale);
                output = await Task.Run(() => Draw(tile, zoomLevel, scale, column % scale, row % scale));
            }
            catch (Exception e)
            {
                Log.D("Maps.VectorTileSource", $"Unable to draw tile {zoomLevel}/{column}/{row}. {e.Message}");
            }
            // The map leaves a tile without a picture blank.
            return output!;
        }

        private Bitmap Draw(byte[] tile, int zoom, int scale, int subX, int subY)
        {
            using SKBitmap bitmap = new(PIXELS, PIXELS);
            using (SKCanvas canvas = new(bitmap))
            {
                canvas.Scale(PIXELS / TilePainter.SIZE);
                TilePainter painter = new(canvas, zoom, scale, subX, subY);
                if (overPhotos)
                {
                    painter.DrawOverPhoto(VectorTile.Parse(tile));
                }
                else
                {
                    painter.Draw(VectorTile.Parse(tile));
                }
            }
            return ToBitmap(bitmap);
        }

        internal static Bitmap ToBitmap(SKBitmap picture)
        {
            using SKImage image = SKImage.FromBitmap(picture);
            using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
            using MemoryStream stream = new(png.ToArray());
            return new Bitmap(stream);
        }
    }
}
