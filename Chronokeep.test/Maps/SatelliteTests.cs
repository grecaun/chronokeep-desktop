using Chronokeep.Maps;
using SkiaSharp;

namespace Chronokeep.Test.Maps
{
    /// <summary>Satellite photos, and the roads and trails drawn over them.</summary>
    public sealed class SatelliteTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "chronokeep-tests", $"photos-{Guid.NewGuid():N}");
        private readonly MapTestData service = new();

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private SatelliteSource Source(string? folder = null)
        {
            MapData data = service.Data(folder);
            return new(data, new VectorTileSource(data));
        }

        private static SKColor Middle(byte[]? picture)
        {
            using SKBitmap bitmap = SKBitmap.Decode(picture);
            return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        }

        private static void AssertClose(SKColor expected, SKColor actual)
        {
            Assert.True(Math.Abs(expected.Red - actual.Red) + Math.Abs(expected.Green - actual.Green) + Math.Abs(expected.Blue - actual.Blue) < 40, $"Expected {expected}, but it's {actual}.");
        }

        [Fact]
        public async Task Closer_than_the_photos_go_the_right_part_of_one_is_stretched()
        {
            SatelliteSource source = Source();

            AssertClose(SKColors.Red, Middle(await source.Photo(17, 200, 100)));
            AssertClose(SKColors.Lime, Middle(await source.Photo(17, 201, 100)));
            AssertClose(SKColors.Blue, Middle(await source.Photo(17, 200, 101)));
            AssertClose(SKColors.White, Middle(await source.Photo(17, 201, 101)));
            AssertClose(SKColors.White, Middle(await source.Photo(19, 807, 407)));
        }

        [Fact]
        public async Task Photos_that_arent_there_are_only_asked_for_once()
        {
            SatelliteSource source = Source(folder);
            await source.Photo(17, 200, 100);
            await source.Photo(17, 200, 100);
            // These are inside the one that's missing.
            await source.Photo(18, 401, 201);
            await source.Photo(19, 803, 403);

            Assert.Equal([MapTestData.PHOTOS + "17/100/200", MapTestData.PHOTOS + "16/50/100"], service.Requests);
        }

        [Fact]
        public async Task A_clear_picture_means_theres_no_photo_of_that_place()
        {
            service.ClearPhotos = true;

            Assert.NotNull(await Source().Photo(16, 201, 100));
            Assert.Null(await Source().Photo(17, 201, 100));
        }

        [Fact]
        public async Task Map_tiles_from_the_same_photo_download_it_once()
        {
            MapData data = service.Data(folder);
            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => data.PhotoTile(16, 100, 50)));

            Assert.Single(service.Requests);
        }

        [Fact]
        public async Task Photos_already_seen_work_with_no_connection()
        {
            await Source(folder).Photo(16, 100, 50);
            service.Offline = true;
            SatelliteSource source = Source(folder);

            AssertClose(SKColors.Lime, Middle(await source.Photo(17, 201, 100)));
            Assert.Null(await source.Photo(17, 2, 2));

            // Not reaching the service doesn't mean the photo isn't there.
            service.Offline = false;
            Assert.NotNull(await source.Photo(17, 2, 2));
        }

        [Fact]
        public async Task Old_photos_are_downloaded_again_when_they_can_be()
        {
            await service.Data(folder).PhotoTile(16, 100, 50);
            string kept = Assert.Single(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
            File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddDays(-200));

            service.Offline = true;
            Assert.NotEmpty(await service.Data(folder).PhotoTile(16, 100, 50));
            service.Offline = false;
            service.Requests.Clear();
            await service.Data(folder).PhotoTile(16, 100, 50);
            await service.Data(folder).PhotoTile(16, 100, 50);

            Assert.Single(service.Requests);
        }

        [Fact]
        public async Task Something_that_isnt_a_picture_isnt_shown_or_kept()
        {
            service.Broken = true;

            // Without a photo, the map shows there instead.
            Assert.Null(await Source(folder).Photo(16, 100, 50));
            Assert.False(Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any());
            service.Broken = false;
            Assert.NotNull(await Source(folder).Photo(16, 100, 50));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not a picture")]
        public async Task A_kept_photo_that_cant_be_read_is_downloaded_again(string contents)
        {
            await Source(folder).Photo(16, 100, 50);
            string kept = Assert.Single(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
            File.WriteAllText(kept, contents);
            service.Offline = true;
            Assert.Null(await Source(folder).Photo(16, 100, 50));
            service.Offline = false;

            AssertClose(SKColors.Lime, Middle(await Source(folder).Photo(17, 201, 100)));
            Assert.NotEqual(contents.Length, new FileInfo(kept).Length);
        }

        [Fact]
        public async Task An_old_photo_is_used_when_its_replacement_isnt_a_picture()
        {
            await Source(folder).Photo(16, 100, 50);
            string kept = Assert.Single(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
            File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddDays(-200));
            service.Broken = true;

            Assert.NotNull(await Source(folder).Photo(16, 100, 50));
        }

        [Fact]
        public void Only_roads_are_drawn_over_photos()
        {
            using SKBitmap tile = new(256, 256);
            using (SKCanvas canvas = new(tile))
            {
                new TilePainter(canvas, 14, 1, 0, 0).DrawOverPhoto(VectorTile.Parse(MapTestData.StreetGrid()));
            }

            // Streets are a quarter, half and three quarters of the way along, and the photo shows between them.
            Assert.Equal(0, tile.GetPixel(96, 96).Alpha);
            SKColor street = tile.GetPixel(64, 96), crossing = tile.GetPixel(64, 64);
            Assert.InRange(street.Alpha, 60, 200);
            Assert.InRange(crossing.Alpha, 60, 200);
        }
    }
}
