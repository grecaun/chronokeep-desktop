using Chronokeep.Maps;

namespace Chronokeep.Test.Maps
{
    /// <summary>What's downloaded for the map, and what's kept.</summary>
    public sealed class MapDataTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "chronokeep-tests", $"map-{Guid.NewGuid():N}");
        private readonly MapTestData service = new();

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Fact]
        public async Task Tiles_already_seen_work_with_no_connection()
        {
            byte[] tile = await service.Data(folder).Tile(14, 5, 6);
            service.Offline = true;

            Assert.Equal(tile, await service.Data(folder).Tile(14, 5, 6));
            await Assert.ThrowsAsync<HttpRequestException>(() => service.Data(folder).Tile(14, 5, 7));
        }

        [Fact]
        public async Task A_tile_is_only_downloaded_once()
        {
            MapData data = service.Data(folder);
            await Task.WhenAll(data.Tile(14, 5, 6), data.Tile(14, 5, 6));
            await service.Data(folder).Tile(14, 5, 6);

            Assert.Single(service.Requests, x => x.EndsWith(".pbf"));
        }

        private Task<byte[]> Get(bool shading) =>
            shading ? service.Data(folder).ShadingTile(12, 5, 6) : service.Data(folder).Tile(14, 5, 6);

        private string Kept(bool shading) =>
            Assert.Single(Directory.GetFiles(folder, shading ? "*.png" : "*.pbf", SearchOption.AllDirectories));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task A_tile_that_isnt_one_isnt_kept(bool shading)
        {
            service.Ground = (_, _) => 10;
            service.Broken = true;
            await Assert.ThrowsAsync<InvalidDataException>(() => Get(shading));
            service.Broken = false;

            byte[] tile = await Get(shading);

            Assert.Equal(tile, File.ReadAllBytes(Kept(shading)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task A_kept_tile_that_cant_be_read_is_downloaded_again(bool shading)
        {
            service.Ground = (_, _) => 10;
            byte[] tile = await Get(shading);
            File.WriteAllText(Kept(shading), "{\"error\": 500}");

            Assert.Equal(tile, await Get(shading));
            Assert.Equal(tile, File.ReadAllBytes(Kept(shading)));
        }

        [Fact]
        public async Task A_zipped_tile_that_cant_be_unzipped_is_downloaded_again()
        {
            byte[] tile = await Get(false);
            File.WriteAllBytes(Kept(false), [0x1f, 0x8b, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);

            Assert.Equal(tile, await Get(false));
        }

        [Fact]
        public void Only_whole_tiles_look_like_tiles()
        {
            byte[] tile = MapTestData.StreetGrid();

            Assert.True(VectorTile.IsTile(tile));
            // The ocean can have nothing in it, and other things can be added to a tile.
            Assert.True(VectorTile.IsTile([]));
            Assert.True(VectorTile.IsTile([.. tile, 0x82, 0x01, 1, 7, .. tile]));
            Assert.False(VectorTile.IsTile(tile[..^1]));
            Assert.False(VectorTile.IsTile([0x1a]));
            Assert.False(VectorTile.IsTile([0x1a, 0xff, 0xff, 0xff, 0xff, 0x0f, 1]));
            Assert.False(VectorTile.IsTile("<html>Sign in</html>"u8.ToArray()));
            Assert.False(VectorTile.IsTile("Not Found"u8.ToArray()));
        }

        [Fact]
        public async Task Old_versions_of_the_data_are_removed_once_theyre_not_used()
        {
            await service.Data(folder).Tile(14, 5, 6);
            string old = Assert.Single(Directory.GetDirectories(Path.Combine(folder, "vector")));
            service.Version = "v2";
            await service.Data(folder).Tile(14, 5, 6);
            Assert.Equal(2, Directory.GetDirectories(Path.Combine(folder, "vector")).Length);

            Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-40));
            await service.Data(folder).Tile(14, 5, 6);

            Assert.False(Directory.Exists(old));
            Assert.Single(Directory.GetDirectories(Path.Combine(folder, "vector")));
        }

        [Fact]
        public void Things_added_to_a_tile_are_skipped()
        {
            byte[] tile = MapTestData.StreetGrid();

            List<VectorTile.Layer> layers = VectorTile.Parse([0x82, 0x01, 3, 0x1a, 0x1a, 0x1a, .. tile]);

            Assert.Equal(["transportation", "place"], layers.Select(x => x.Name));
        }

        [Fact]
        public void Names_are_read_where_they_belong()
        {
            PointLabel label = Assert.Single(VectorTileSource.ReadLabels(VectorTile.Parse(MapTestData.StreetGrid()), 1, 0, 0));

            Assert.Equal(("city", "Testville", -90.0), (label.Kind, label.Name, label.Longitude));
            Assert.InRange(label.Latitude, 66.5, 66.6);
        }

        [Theory]
        [InlineData("47.49570,-121.78680,13.50", true)]
        [InlineData("47.4957,-121.7868", false)]
        [InlineData("95,0,5", false)]
        [InlineData("a,b,c", false)]
        [InlineData(null, false)]
        public void A_saved_view_is_read_back(string? saved, bool good)
        {
            Assert.Equal(good ? saved : null, MapView.Parse(saved)?.ToString());
        }
    }
}
