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
        public void Names_are_read_where_they_belong()
        {
            PointLabel label = Assert.Single(VectorTileSource.ReadLabels(VectorTile.Parse(MapTestData.StreetGrid()), 1, 0, 0));

            Assert.Equal(("city", "Testville", -90.0), (label.Kind, label.Name, label.Longitude));
            Assert.InRange(label.Latitude, 66.5, 66.6);
        }

        [Theory]
        [InlineData("", true, true)]
        [InlineData("https://maps.example.com/{z}/{x}/{y}.png", true, true)]
        [InlineData("https://maps.example.com/planet", true, false)]
        [InlineData("maps.example.com", false, false)]
        [InlineData("file:///etc/{z}/{x}/{y}", false, false)]
        public void Addresses_are_checked(string address, bool data, bool shading)
        {
            Assert.Equal((data, shading), (MapData.IsDataAddress(address), MapData.IsShadingAddress(address)));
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
