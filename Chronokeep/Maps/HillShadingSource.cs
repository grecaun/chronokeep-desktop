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
using Chronokeep.Helpers;
using MapControl;
using SkiaSharp;
using System;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// See-through tiles laid over the map: dark where a slope faces away from light in the northwest, light where it
    /// faces it, and nothing on flat ground. Zoomed out, slopes are exaggerated so mountain ranges still show.
    /// </summary>
    internal class HillShadingSource(MapData data) : TileSource
    {
        internal const int MAX_ZOOM = 15;
        private const int PIXELS = 256;
        private const double EARTH_CIRCUMFERENCE_METERS = 40075016.686;

        public override Uri GetUri(int zoomLevel, int column, int row)
        {
            return new Uri($"hillshading://{zoomLevel}/{column}/{row}");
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
                byte[] tile = await Task.Run(() => data.ShadingTile(zoomLevel, column, row));
                output = await Task.Run(() => Shade(tile, zoomLevel, row));
            }
            catch (Exception e)
            {
                // The map is still fine without it.
                Log.D("Maps.HillShadingSource", $"Unable to shade tile {zoomLevel}/{column}/{row}. {e.Message}");
            }
            return output!;
        }

        private static IImage? Shade(byte[] tile, int zoom, int row)
        {
            using SKBitmap? source = SKBitmap.Decode(tile);
            if (null == source || PIXELS != source.Width || PIXELS != source.Height)
            {
                return null;
            }
            float[] heights = new float[PIXELS * PIXELS];
            for (int y = 0; y < PIXELS; y++)
            {
                for (int x = 0; x < PIXELS; x++)
                {
                    SKColor c = source.GetPixel(x, y);
                    heights[y * PIXELS + x] = c.Red * 256f + c.Green + c.Blue / 256f - 32768f;
                }
            }
            double latitude = Math.Atan(Math.Sinh(Math.PI - 2 * Math.PI * (row + 0.5) / (1 << zoom)));
            double cell = EARTH_CIRCUMFERENCE_METERS * Math.Cos(latitude) / ((double)PIXELS * (1 << zoom));
            double exaggerate = 12 > zoom ? 1 + (12 - zoom) * 0.6 : 1;
            // Light from the northwest, 45 degrees up.
            double lightX = -0.5, lightY = 0.5, lightZ = Math.Sqrt(0.5);
            using SKBitmap shade = new(PIXELS, PIXELS, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            for (int y = 0; y < PIXELS; y++)
            {
                for (int x = 0; x < PIXELS; x++)
                {
                    double east = (Height(x + 1, y) - Height(x - 1, y)) / (2 * cell) * exaggerate;
                    double north = (Height(x, y - 1) - Height(x, y + 1)) / (2 * cell) * exaggerate;
                    double lit = (-east * lightX - north * lightY + lightZ) / Math.Sqrt(east * east + north * north + 1);
                    SKColor color = lit < lightZ
                        ? new SKColor(0x30, 0x30, 0x40, (byte)Math.Min(60, (lightZ - lit) / lightZ * 70))
                        : new SKColor(0xff, 0xff, 0xf0, (byte)Math.Min(35, (lit - lightZ) / (1 - lightZ) * 45));
                    shade.SetPixel(x, y, color);
                }
            }
            return VectorTileSource.ToBitmap(shade);

            float Height(int x, int y) => heights[Math.Clamp(y, 0, PIXELS - 1) * PIXELS + Math.Clamp(x, 0, PIXELS - 1)];
        }
    }
}
