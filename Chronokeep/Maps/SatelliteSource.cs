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
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Satellite photo tiles. Closer than the photos go, part of the closest one there is gets drawn larger.
    /// </summary>
    /// <param name="map">What's shown where there isn't a photo.</param>
    internal class SatelliteSource(MapData data, TileSource map) : TileSource
    {
        // How many zoom levels a photo can be stretched over. Each one makes it twice as big.
        private const int MAX_STRETCH = 4;
        private const int PIXELS = 512;

        // Tiles the service said it doesn't have, so they and the ones closer in aren't asked for again.
        private readonly ConcurrentDictionary<(int, int, int), bool> missing = new();

        public override Uri GetUri(int zoomLevel, int column, int row)
        {
            return new Uri($"satellite://{zoomLevel}/{column}/{row}");
        }

        public override Task<IImage> LoadImageAsync(Uri uri)
        {
            string[] parts = uri.AbsolutePath.Trim('/').Split('/');
            return LoadImageAsync(int.Parse(uri.Host), int.Parse(parts[0]), int.Parse(parts[1]));
        }

        public override async Task<IImage> LoadImageAsync(int zoomLevel, int column, int row)
        {
            byte[]? photo = await Photo(zoomLevel, column, row);
            return null == photo ? await map.LoadImageAsync(zoomLevel, column, row) : await Task.Run(() => ToBitmap(photo));
        }

        private static Bitmap ToBitmap(byte[] picture)
        {
            using MemoryStream stream = new(picture);
            return new Bitmap(stream);
        }

        /// <summary>
        /// The picture for a map tile, or null if there isn't a photo of it.
        /// </summary>
        internal async Task<byte[]?> Photo(int zoomLevel, int column, int row)
        {
            byte[]? output = null;
            int furthest = Math.Min(MAX_STRETCH, zoomLevel);
            for (int stretch = FirstStretch(zoomLevel, column, row, furthest); stretch <= furthest && null == output; stretch++)
            {
                (int zoom, int x, int y) = (zoomLevel - stretch, column >> stretch, row >> stretch);
                try
                {
                    byte[] photo = await data.PhotoTile(zoom, x, y);
                    if (IsClear(photo))
                    {
                        // There's no photo of this place, and the ones from further out are blank here too.
                        break;
                    }
                    output = 0 == stretch ? photo : await Task.Run(() => PartOf(photo, stretch, column, row));
                }
                catch (HttpRequestException e) when (HttpStatusCode.NotFound == e.StatusCode)
                {
                    missing[(zoom, x, y)] = true;
                }
                catch (Exception e)
                {
                    // With no connection, a photo from further out could still be on the computer.
                    Log.D("Maps.SatelliteSource", $"Unable to get photo {zoom}/{x}/{y}. {e.Message}");
                }
            }
            return output;
        }

        /// <summary>
        /// Whether a picture has nothing in it, which is what the service sends for some places it doesn't have photos of.
        /// </summary>
        private static bool IsClear(byte[] photo)
        {
            // Photos are nearly always JPEGs, which can't be clear, so only PNGs need to be looked at.
            if (0 == photo.Length || 0x89 != photo[0])
            {
                return false;
            }
            using SKBitmap? picture = SKBitmap.Decode(photo);
            return null != picture && Array.TrueForAll(picture.Pixels, pixel => 0 == pixel.Alpha);
        }

        /// <summary>
        /// How many levels out to start looking, which is past the furthest out tile that's known to be missing.
        /// </summary>
        private int FirstStretch(int zoom, int column, int row, int furthest)
        {
            int output = 0;
            for (int stretch = 0; stretch <= furthest; stretch++)
            {
                if (missing.ContainsKey((zoom - stretch, column >> stretch, row >> stretch)))
                {
                    output = stretch + 1;
                }
            }
            return output;
        }

        /// <summary>
        /// The part of a photo from further out that a map tile covers, drawn larger.
        /// </summary>
        private static byte[] PartOf(byte[] photo, int stretch, int column, int row)
        {
            using SKImage image = SKImage.FromEncodedData(photo) ?? throw new InvalidDataException("It isn't a picture.");
            int parts = 1 << stretch;
            using SKBitmap picture = new(PIXELS, PIXELS);
            using (SKCanvas canvas = new(picture))
            {
                // The whole photo is drawn, mostly off the edges, so the parts blend into each other where they meet.
                canvas.Translate(-(column % parts) * PIXELS, -(row % parts) * PIXELS);
                canvas.DrawImage(image, new SKRect(0, 0, PIXELS * parts, PIXELS * parts), new SKSamplingOptions(SKCubicResampler.Mitchell));
            }
            using SKImage part = SKImage.FromBitmap(picture);
            using SKData jpeg = part.Encode(SKEncodedImageFormat.Jpeg, 90);
            return jpeg.ToArray();
        }
    }
}
