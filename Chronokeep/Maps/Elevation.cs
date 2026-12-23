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
using SkiaSharp;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Finds how high the ground is from elevation tiles, the same ones hill shading is made from.
    /// </summary>
    internal class Elevation(MapData data)
    {
        internal const int PIXELS = 256;
        // About as detailed as the heights are. Zooming in more downloads four times as much for the same heights.
        private const int ZOOM = 13;
        // How far apart heights along a course are. Long courses have them farther apart, so there aren't too many.
        private const double SPACING_METERS = 25;
        private const int MAX_HEIGHTS = 2000;

        private readonly ConcurrentDictionary<(int, int), Task<float[]>> tiles = new();

        /// <summary>
        /// Finds the heights along a line. A tile that can't be downloaded stops it.
        /// </summary>
        /// <param name="line">The line. It needs at least two points that aren't in the same place.</param>
        internal async Task<ElevationProfile> Along(IReadOnlyList<Location> line)
        {
            double length = 0;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                length += RoadNetwork.Haversine(line[i], line[i + 1]);
            }
            int count = Math.Clamp((int)Math.Ceiling(length / SPACING_METERS) + 1, 2, MAX_HEIGHTS);
            double spacing = length / (count - 1);
            List<Location> spots = [];
            double along = 0;
            for (int i = 0; i + 1 < line.Count && spots.Count < count; i++)
            {
                double part = RoadNetwork.Haversine(line[i], line[i + 1]);
                while (0 < part && spots.Count < count && spots.Count * spacing <= along + part)
                {
                    double fraction = (spots.Count * spacing - along) / part;
                    spots.Add(new Location(
                        line[i].Latitude + (line[i + 1].Latitude - line[i].Latitude) * fraction,
                        line[i].Longitude + (line[i + 1].Longitude - line[i].Longitude) * fraction
                        ));
                }
                along += part;
            }
            // Adding up the length can come out a hair short of the last one.
            while (spots.Count < count)
            {
                spots.Add(line[^1]);
            }
            Task<double>[] heights = [.. spots.ConvertAll(At)];
            return new ElevationProfile(await Task.WhenAll(heights), spacing);
        }

        /// <summary>
        /// How many meters above sea level a place is, between the four closest heights.
        /// </summary>
        private async Task<double> At(Location place)
        {
            double size = PIXELS * (double)(1 << ZOOM);
            double latitude = place.Latitude * Math.PI / 180;
            double x = (place.Longitude + 180) / 360 * size - 0.5;
            double y = (1 - Math.Asinh(Math.Tan(latitude)) / Math.PI) / 2 * size - 0.5;
            double left = Math.Floor(x), top = Math.Floor(y);
            double across = x - left, down = y - top;
            double upper = await Pixel(left, top) * (1 - across) + await Pixel(left + 1, top) * across;
            double lower = await Pixel(left, top + 1) * (1 - across) + await Pixel(left + 1, top + 1) * across;
            return upper * (1 - down) + lower * down;
        }

        private async Task<float> Pixel(double x, double y)
        {
            int size = PIXELS << ZOOM;
            // The map goes all the way around, but not over the poles.
            int column = ((int)x % size + size) % size, row = Math.Clamp((int)y, 0, size - 1);
            float[] tile = await Tile((column / PIXELS, row / PIXELS));
            return tile[row % PIXELS * PIXELS + column % PIXELS];
        }

        private Task<float[]> Tile((int X, int Y) key)
        {
            Task<float[]> output = tiles.GetOrAdd(key, _ => Load(key.X, key.Y));
            if (output.IsFaulted)
            {
                // The connection could be back the next time it's needed.
                tiles.TryRemove(key, out Task<float[]>? _);
            }
            return output;
        }

        private async Task<float[]> Load(int x, int y)
        {
            byte[] tile = await data.ShadingTile(ZOOM, x, y).ConfigureAwait(false);
            return Heights(tile) ?? throw new InvalidDataException("An elevation tile couldn't be read.");
        }

        /// <summary>
        /// Every height in an elevation tile, in meters, or null if it isn't one.
        /// </summary>
        internal static float[]? Heights(byte[] tile)
        {
            using SKBitmap? source = SKBitmap.Decode(tile);
            if (null == source || PIXELS != source.Width || PIXELS != source.Height)
            {
                return null;
            }
            float[] output = new float[PIXELS * PIXELS];
            for (int y = 0; y < PIXELS; y++)
            {
                for (int x = 0; x < PIXELS; x++)
                {
                    SKColor c = source.GetPixel(x, y);
                    output[y * PIXELS + x] = c.Red * 256f + c.Green + c.Blue / 256f - 32768f;
                }
            }
            return output;
        }
    }
}
