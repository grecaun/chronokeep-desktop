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

using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Downloads what the map is drawn from and keeps it on the computer, so the parts already looked at show up
    /// quickly and without a connection.
    /// </summary>
    /// <param name="dataUrl">The TileJSON address of vector tiles that use the OpenMapTiles layout.</param>
    /// <param name="shadingUrl">The address of elevation tiles, with {z}, {x} and {y} in it.</param>
    /// <param name="cacheDirectory">The folder downloads are kept in, or null to not keep them.</param>
    internal class MapData(HttpClient client, string dataUrl, string shadingUrl, string? cacheDirectory)
    {
        /// <summary>OpenFreeMap: free to use, with no key and no limit on how much is looked at.</summary>
        internal const string DEFAULT_DATA_URL = "https://tiles.openfreemap.org/planet";
        /// <summary>Terrain Tiles, from the Registry of Open Data on AWS.</summary>
        internal const string DEFAULT_SHADING_URL = "https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{z}/{x}/{y}.png";
        /// <summary>Satellite photos. The National Map from the U.S. Geological Survey: public domain, with no key, and only sharp in the United States.</summary>
        internal const string PHOTO_URL = "https://basemap.nationalmap.gov/arcgis/rest/services/USGSImageryOnly/MapServer/tile/{z}/{y}/{x}";

        private const string CACHE_DIR = "mapcache";
        private const string VECTOR_DIR = "vector";
        private const string SHADING_DIR = "shading";
        private const string PHOTO_DIR = "photos";
        private const string ADDRESS_FILE = "address.txt";
        // How many tiles are kept in memory.
        private const int MAX_IN_MEMORY = 300;
        // Map data from an older version is removed once it hasn't been used for this long.
        private static readonly TimeSpan KEEP_OLD_DATA = TimeSpan.FromDays(30);
        // Photos are taken again every year or two, so ones older than this are replaced when there's a connection.
        private static readonly TimeSpan KEEP_PHOTOS = TimeSpan.FromDays(180);
        // How long before a tile that couldn't be downloaded can be asked for again.
        private static readonly TimeSpan RETRY_AFTER = TimeSpan.FromSeconds(5);

        // One client for all of the map's requests, since a map is made of a lot of small ones to the same server.
        private static readonly Lazy<HttpClient> SHARED_CLIENT = new(() =>
        {
            HttpClient output = new(new SocketsHttpHandler
            {
                MaxConnectionsPerServer = 12,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            })
            {
                Timeout = TimeSpan.FromSeconds(60)
            };
            // Map services ask programs to say what they are.
            output.DefaultRequestHeaders.UserAgent.ParseAdd("Chronokeep");
            return output;
        });

        private readonly ConcurrentDictionary<(int, int, int), Task<byte[]>> tiles = new();
        private readonly ConcurrentQueue<(int, int, int)> inMemory = new();
        // Photos being read or downloaded right now, by where they're kept.
        private readonly Dictionary<string, Task<byte[]>> loadingPhotos = [];
        private readonly object addressLock = new();
        private Task<string>? address = null;

        /// <summary>
        /// The map data with the addresses from the settings, kept in the program's data folder.
        /// </summary>
        internal static MapData FromSettings(IdbInterface database)
        {
            return new MapData(
                SHARED_CLIENT.Value,
                AddressOr(database.GetAppSetting(Constants.Settings.MAP_DATA_URL), DEFAULT_DATA_URL),
                AddressOr(database.GetAppSetting(Constants.Settings.MAP_SHADING_URL), DEFAULT_SHADING_URL),
                Path.Combine(ProgramFolders.Data, CACHE_DIR)
                );
        }

        /// <summary>
        /// Whether the map data setting can be used. Blank is the usual service.
        /// </summary>
        internal static bool IsDataAddress(string address)
        {
            return 0 == address.Length || (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https");
        }

        /// <summary>
        /// Whether the hill shading setting can be used. Blank is the usual service.
        /// </summary>
        internal static bool IsShadingAddress(string address)
        {
            return 0 == address.Length || (IsDataAddress(address) && address.Contains("{z}") && address.Contains("{x}") && address.Contains("{y}"));
        }

        private static string AddressOr(AppSetting? setting, string standard)
        {
            string output = setting?.Value.Trim() ?? "";
            if (0 == output.Length)
            {
                output = standard;
            }
            return output;
        }

        /// <summary>
        /// One vector tile, unzipped.
        /// </summary>
        internal Task<byte[]> Tile(int zoom, int x, int y)
        {
            (int, int, int) key = (zoom, x, y);
            return tiles.GetOrAdd(key, _ =>
            {
                inMemory.Enqueue(key);
                while (MAX_IN_MEMORY < inMemory.Count && inMemory.TryDequeue(out (int, int, int) oldest))
                {
                    tiles.TryRemove(oldest, out Task<byte[]>? _);
                }
                return Task.Run(() => LoadTile(zoom, x, y));
            });
        }

        private async Task<byte[]> LoadTile(int zoom, int x, int y)
        {
            try
            {
                string tileUrl = await Address();
                // The address has the data's version in it, so a new version gets a new folder and nothing goes stale.
                string path = Path.Combine(VECTOR_DIR, FolderFor(tileUrl), zoom.ToString(), x.ToString(), $"{y}.pbf");
                return Unzip(await Cached(path, Fill(tileUrl, zoom, x, y)));
            }
            catch (Exception e)
            {
                Log.D("Maps.MapData", $"Unable to get map tile {zoom}/{x}/{y}. {e.Message}");
                _ = Task.Delay(RETRY_AFTER).ContinueWith(_ => tiles.TryRemove((zoom, x, y), out Task<byte[]>? _));
                throw;
            }
        }

        /// <summary>
        /// One elevation tile, a PNG with heights for colors.
        /// </summary>
        internal Task<byte[]> ShadingTile(int zoom, int x, int y)
        {
            // Heights don't change, so these are kept for good.
            string path = Path.Combine(SHADING_DIR, FolderFor(shadingUrl), zoom.ToString(), x.ToString(), $"{y}.png");
            return Cached(path, Fill(shadingUrl, zoom, x, y));
        }

        /// <summary>
        /// One satellite photo tile. Several map tiles can be parts of the same photo, so it's only downloaded once.
        /// </summary>
        internal Task<byte[]> PhotoTile(int zoom, int x, int y)
        {
            string path = Path.Combine(PHOTO_DIR, FolderFor(PHOTO_URL), zoom.ToString(), x.ToString(), $"{y}.jpg");
            lock (loadingPhotos)
            {
                if (!loadingPhotos.TryGetValue(path, out Task<byte[]>? output))
                {
                    output = Task.Run(() => LoadPhoto(path, Fill(PHOTO_URL, zoom, x, y)));
                    loadingPhotos[path] = output;
                }
                return output;
            }
        }

        private async Task<byte[]> LoadPhoto(string path, string url)
        {
            try
            {
                return await Cached(path, url, KEEP_PHOTOS);
            }
            finally
            {
                lock (loadingPhotos)
                {
                    loadingPhotos.Remove(path);
                }
            }
        }

        private static string Fill(string url, int zoom, int x, int y)
        {
            return url.Replace("{z}", zoom.ToString()).Replace("{x}", x.ToString()).Replace("{y}", y.ToString());
        }

        private static string FolderFor(string url)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16].ToLowerInvariant();
        }

        private Task<string> Address()
        {
            lock (addressLock)
            {
                // Asked for again if it failed, since the connection could be back.
                if (null == address || address.IsFaulted || address.IsCanceled)
                {
                    address = FindAddress();
                }
                return address;
            }
        }

        /// <summary>
        /// The tiles' address, from the TileJSON. With no connection the last one seen is used, so saved tiles still show.
        /// </summary>
        private async Task<string> FindAddress()
        {
            string? saved = null == cacheDirectory ? null : Path.Combine(cacheDirectory, VECTOR_DIR, FolderFor(dataUrl) + "-" + ADDRESS_FILE);
            string output;
            try
            {
                using JsonDocument tileJson = JsonDocument.Parse(await client.GetStringAsync(dataUrl));
                output = tileJson.RootElement.GetProperty("tiles")[0].GetString()!;
                if (null != saved)
                {
                    Keep(saved, Encoding.UTF8.GetBytes(output));
                    RemoveOldData(FolderFor(output));
                }
            }
            catch (Exception e) when (null != saved && File.Exists(saved))
            {
                Log.D("Maps.MapData", $"Unable to reach the map service, using the last address. {e.Message}");
                output = await File.ReadAllTextAsync(saved);
            }
            return output;
        }

        private void RemoveOldData(string current)
        {
            try
            {
                string vector = Path.Combine(cacheDirectory!, VECTOR_DIR);
                string inUse = Path.Combine(vector, current);
                if (ProgramFolders.CreateFolder(inUse))
                {
                    Directory.SetLastWriteTimeUtc(inUse, DateTime.UtcNow);
                }
                foreach (string folder in Directory.GetDirectories(vector))
                {
                    if (current != Path.GetFileName(folder) && Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow - KEEP_OLD_DATA)
                    {
                        Directory.Delete(folder, true);
                    }
                }
            }
            catch (Exception e)
            {
                // It can be another user's folder. Old data only takes up space.
                Log.D("Maps.MapData", $"Unable to remove old map data. {e.Message}");
            }
        }

        /// <summary>
        /// A file from the cache folder, or downloaded and kept there.
        /// </summary>
        /// <param name="relativePath">Where it's kept, inside the cache folder.</param>
        /// <param name="keepFor">How old it can get before it's downloaded again, or null to keep it for good.</param>
        private async Task<byte[]> Cached(string relativePath, string url, TimeSpan? keepFor = null)
        {
            string? path = null == cacheDirectory ? null : Path.Combine(cacheDirectory, relativePath);
            byte[] output;
            bool kept = null != path && File.Exists(path);
            if (kept && (null == keepFor || File.GetLastWriteTimeUtc(path!) > DateTime.UtcNow - keepFor))
            {
                output = await File.ReadAllBytesAsync(path!);
            }
            else
            {
                try
                {
                    output = await client.GetByteArrayAsync(url);
                    if (null != path)
                    {
                        Keep(path, output);
                    }
                }
                catch (Exception e) when (kept)
                {
                    Log.D("Maps.MapData", $"Unable to replace {path}, using the old one. {e.Message}");
                    output = await File.ReadAllBytesAsync(path!);
                }
            }
            return output;
        }

        private static void Keep(string path, byte[] contents)
        {
            try
            {
                if (ProgramFolders.CreateFolder(Path.GetDirectoryName(path)!))
                {
                    // Written under another name first, so a half written file is never read back.
                    string partial = $"{path}.{Guid.NewGuid():N}.part";
                    File.WriteAllBytes(partial, contents);
                    File.Move(partial, path, true);
                }
            }
            catch (Exception e)
            {
                // The map works without it, it's only slower.
                Log.D("Maps.MapData", $"Unable to keep {path}. {e.Message}");
            }
        }

        private static byte[] Unzip(byte[] data)
        {
            byte[] output = data;
            if (2 < data.Length && 0x1f == data[0] && 0x8b == data[1])
            {
                using GZipStream zip = new(new MemoryStream(data), CompressionMode.Decompress);
                using MemoryStream unzipped = new();
                zip.CopyTo(unzipped);
                output = unzipped.ToArray();
            }
            return output;
        }
    }
}
