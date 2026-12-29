using System.Net;
using System.Text;
using Chronokeep.Maps;

namespace Chronokeep.Test.Maps
{
    /// <summary>
    /// A map service that isn't there: every tile has the same small street grid in it, so nothing's downloaded.
    /// Streets run across the tile a quarter, half and three quarters of the way along, both ways.
    /// </summary>
    internal sealed class MapTestData : HttpMessageHandler
    {
        internal const string DATA_URL = "https://map.test/data";
        internal const string SHADING_URL = "https://map.test/shading/{z}/{x}/{y}.png";
        // Photos always come from the same place, so requests for them are the ones that start with this.
        internal static readonly string PHOTOS = MapData.PHOTO_URL.Split('{')[0];

        internal List<string> Requests { get; } = [];
        internal bool Offline { get; set; }
        internal string Version { get; set; } = "v1";
        /// <summary>The height in meters of each spot on the elevation tiles, by how many pixels across and down the world it is. Without it there aren't any tiles.</summary>
        internal Func<int, int, double>? Ground { get; set; }

        /// <summary>The closest zoom there are photos for. Each is red, green, blue and white, from the top left across.</summary>
        internal int PhotoZoom { get; set; } = 16;
        /// <summary>Whether photos closer than that are sent as clear pictures instead of not being found.</summary>
        internal bool ClearPhotos { get; set; }
        /// <summary>Whether a web page is sent instead of each tile and photo.</summary>
        internal bool Broken { get; set; }

        internal MapData Data(string? folder = null) => new(new HttpClient(this), DATA_URL, SHADING_URL, folder);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.OriginalString;
            lock (Requests) Requests.Add(url);
            if (Offline) throw new HttpRequestException("No connection.");
            HttpContent? content = url == DATA_URL
                ? new StringContent("{\"tiles\":[\"https://map.test/" + Version + "/{z}/{x}/{y}.pbf\"]}")
                : Broken ? new StringContent("<html>Sign in</html>")
                : url.EndsWith(".pbf") ? new ByteArrayContent(StreetGrid())
                : url.EndsWith(".png") && null != Ground ? new ByteArrayContent(HeightTile(url))
                : url.StartsWith(PHOTOS) && int.Parse(url.Split('/')[^3]) <= PhotoZoom ? new ByteArrayContent(PhotoTile())
                : url.StartsWith(PHOTOS) && ClearPhotos ? new ByteArrayContent(ClearTile()) : null;
            return Task.FromResult(content == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }

        private static byte[] ClearTile()
        {
            using SkiaSharp.SKBitmap tile = new(256, 256);
            tile.Erase(SkiaSharp.SKColors.Transparent);
            using SkiaSharp.SKData png = tile.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }

        private static byte[] PhotoTile()
        {
            using SkiaSharp.SKBitmap tile = new(256, 256);
            using SkiaSharp.SKCanvas canvas = new(tile);
            SkiaSharp.SKColor[] colors = [SkiaSharp.SKColors.Red, SkiaSharp.SKColors.Lime, SkiaSharp.SKColors.Blue, SkiaSharp.SKColors.White];
            for (int i = 0; i < 4; i++)
            {
                using SkiaSharp.SKPaint paint = new() { Color = colors[i] };
                canvas.DrawRect(i % 2 * 128, i / 2 * 128, 128, 128, paint);
            }
            using SkiaSharp.SKData jpeg = tile.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 100);
            return jpeg.ToArray();
        }

        private byte[] HeightTile(string url)
        {
            string[] parts = url[..^4].Split('/');
            int left = int.Parse(parts[^2]) * 256, top = int.Parse(parts[^1]) * 256;
            using SkiaSharp.SKBitmap tile = new(256, 256, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque);
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    int value = (int)Math.Round((Ground!(left + x, top + y) + 32768) * 256);
                    tile.SetPixel(x, y, new SkiaSharp.SKColor((byte)(value >> 16), (byte)(value >> 8), (byte)value));
                }
            }
            using SkiaSharp.SKData png = tile.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }

        internal static byte[] StreetGrid()
        {
            List<byte> layer = [.. Field(1, "transportation")];
            foreach (int at in new[] { 1024, 2048, 3072 })
            {
                layer.AddRange(Field(2, Line(0, at, 4096, 0)));
                layer.AddRange(Field(2, Line(at, 0, 0, 4096)));
            }
            layer.AddRange(Field(3, "class"));
            layer.AddRange(Field(4, Field(1, "minor")));
            List<byte> place = [.. Field(1, "place")];
            place.AddRange(Field(2, [.. Field(2, [0, 0, 1, 1]), 0x18, 1, .. Field(4, [9, .. Varint(ZigZag(2048)), .. Varint(ZigZag(2048))])]));
            place.AddRange([.. Field(3, "class"), .. Field(3, "name"), .. Field(4, Field(1, "city")), .. Field(4, Field(1, "Testville"))]);
            return [.. Field(3, [.. layer]), .. Field(3, [.. place])];
        }

        // One line: move to a spot, then one step.
        private static byte[] Line(int x, int y, int dx, int dy) =>
            [.. Field(2, [0, 0]), 0x18, 2, .. Field(4, [9, .. Varint(ZigZag(x)), .. Varint(ZigZag(y)), 10, .. Varint(ZigZag(dx)), .. Varint(ZigZag(dy))])];

        private static uint ZigZag(int value) => (uint)((value << 1) ^ (value >> 31));

        private static byte[] Field(int number, string text) => Field(number, Encoding.UTF8.GetBytes(text));

        private static byte[] Field(int number, byte[] contents) => [(byte)(number << 3 | 2), .. Varint((uint)contents.Length), .. contents];

        private static byte[] Varint(uint value)
        {
            List<byte> output = [];
            while (value > 127)
            {
                output.Add((byte)(value & 127 | 128));
                value >>= 7;
            }
            output.Add((byte)value);
            return [.. output];
        }
    }
}
