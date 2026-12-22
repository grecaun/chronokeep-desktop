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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Chronokeep.Maps
{
    /// <summary>
    /// The roads and trails around a course, read from the transportation layer of OpenMapTiles vector tiles (such as
    /// OpenFreeMap), and the shortest path along them between two points.
    /// </summary>
    internal class RoadNetwork(MapData data)
    {
        private const double EARTH_RADIUS_METERS = 6371008.8;
        // Vector tiles stop at zoom 14 and hold every road and trail there.
        private const int ZOOM = 14;
        private const int MAX_TILES = 100;
        // Lines a race could never use.
        private static readonly HashSet<string> SKIPPED_CLASSES = ["motorway", "rail", "transit", "ferry", "raceway", "bus_guideway", "aerialway"];

        private readonly Dictionary<long, Location> nodes = [];
        private readonly Dictionary<long, List<(long To, double Meters)>> edges = [];
        private readonly HashSet<(int X, int Y)> loaded = [];
        // bridge and tunnel pieces, smaller id first, which cross other roads without meeting them
        private readonly HashSet<(long, long)> raised = [];
        private long nextTemporaryId = -1;
        // Ids for crossing joins, above any grid spot's id.
        private long nextJoinId = 1L << 60;

        /// <summary>
        /// True if roads for this point have been loaded already.
        /// </summary>
        public bool Covers(Location point)
        {
            return loaded.Contains(TileOf(point));
        }

        /// <summary>
        /// Loads the roads and trails around two points, and in the part of the map being shown when that isn't too much.
        /// Nothing else can use the network until it's done.
        /// </summary>
        /// <exception cref="InvalidOperationException">The points are too far apart.</exception>
        public async Task LoadAround(Location a, Location b, MapArea? view)
        {
            MapArea points = new(Math.Min(a.Latitude, b.Latitude), Math.Min(a.Longitude, b.Longitude), Math.Max(a.Latitude, b.Latitude), Math.Max(a.Longitude, b.Longitude));
            List<(int X, int Y)> wanted = null == view ? [] : Missing(points.Including(view).Padded());
            if (0 == wanted.Count || MAX_TILES < wanted.Count)
            {
                wanted = Missing(points.Padded());
            }
            if (MAX_TILES < wanted.Count)
            {
                throw new InvalidOperationException("Those points are too far apart to follow roads and trails between them. Add points closer together.");
            }
            byte[][] tiles = await Task.WhenAll(wanted.Select(tile => data.Tile(ZOOM, tile.X, tile.Y)));
            await Task.Run(() =>
            {
                for (int i = 0; i < wanted.Count; i++)
                {
                    AddTile(wanted[i].X, wanted[i].Y, tiles[i]);
                    loaded.Add(wanted[i]);
                }
                JoinGaps();
            });
        }

        /// <summary>
        /// The tiles in an area that haven't been loaded yet.
        /// </summary>
        private List<(int X, int Y)> Missing(MapArea area)
        {
            List<(int X, int Y)> output = [];
            (int minX, int minY) = TileOf(new Location(area.North, area.West));
            (int maxX, int maxY) = TileOf(new Location(area.South, area.East));
            // Zoomed out, the area has far too many tiles to list.
            if (MAX_TILES * 10L < (maxX - minX + 1L) * (maxY - minY + 1L))
            {
                maxX = Math.Min(maxX, minX + MAX_TILES);
                maxY = minY;
            }
            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    if (!loaded.Contains((x, y)))
                    {
                        output.Add((x, y));
                    }
                }
            }
            return output;
        }

        /// <summary>
        /// Tiles simplify each road's shape, which can drop the point where another road meets it. This joins every
        /// dead end that stops right beside a road onto it, and every two pieces that cross, unless one is a bridge
        /// or tunnel.
        /// </summary>
        private void JoinGaps()
        {
            // about 2 m at a course's latitude
            const double REACH = 5;
            const long CELL = 32;
            Dictionary<(long, long), List<(long A, long B)>> grid = [];
            foreach ((long a, List<(long To, double Meters)> list) in edges)
            {
                foreach ((long b, double _) in list)
                {
                    if (a < b && 0 < a)
                    {
                        (long ax, long ay) = GridOf(a);
                        (long bx, long by) = GridOf(b);
                        for (long cx = (Math.Min(ax, bx) - (long)REACH) / CELL; cx <= (Math.Max(ax, bx) + (long)REACH) / CELL; cx++)
                        {
                            for (long cy = (Math.Min(ay, by) - (long)REACH) / CELL; cy <= (Math.Max(ay, by) + (long)REACH) / CELL; cy++)
                            {
                                if (!grid.TryGetValue((cx, cy), out List<(long A, long B)>? cell))
                                {
                                    cell = [];
                                    grid[(cx, cy)] = cell;
                                }
                                cell.Add((a, b));
                            }
                        }
                    }
                }
            }
            // where each piece gets split, so a piece with several joins is split at all of them
            Dictionary<(long A, long B), List<(double Fraction, long Node)>> splits = [];
            void Split((long A, long B) piece, double fraction, long node)
            {
                if (!splits.TryGetValue(piece, out List<(double Fraction, long Node)>? spots))
                {
                    spots = [];
                    splits[piece] = spots;
                }
                spots.Add((fraction, node));
            }

            foreach ((long end, List<(long To, double Meters)> list) in edges)
            {
                if (0 > end || 1 != list.Count)
                {
                    continue;
                }
                (long px, long py) = GridOf(end);
                double bestDistance = REACH;
                (long A, long B) bestPiece = (0, 0);
                double bestFraction = 0;
                foreach ((long a, long b) in grid.GetValueOrDefault((px / CELL, py / CELL), []))
                {
                    if (a == end || b == end || a == list[0].To || b == list[0].To || raised.Contains((a, b)))
                    {
                        continue;
                    }
                    (long ax, long ay) = GridOf(a);
                    (long bx, long by) = GridOf(b);
                    double dx = bx - ax, dy = by - ay;
                    double lengthSquared = dx * dx + dy * dy;
                    double fraction = 0 < lengthSquared ? Math.Clamp(((px - ax) * dx + (py - ay) * dy) / lengthSquared, 0, 1) : 0;
                    double distance = Math.Sqrt(Math.Pow(px - ax - fraction * dx, 2) + Math.Pow(py - ay - fraction * dy, 2));
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestPiece = (a, b);
                        bestFraction = fraction;
                    }
                }
                if (0 != bestPiece.A)
                {
                    // land on the dead end's own point, so it joins without a new node
                    (long ax, long ay) = GridOf(bestPiece.A);
                    (long bx, long by) = GridOf(bestPiece.B);
                    MoveNode(end, ax + (bx - ax) * bestFraction, ay + (by - ay) * bestFraction);
                    Split(bestPiece, bestFraction, end);
                }
            }

            HashSet<((long, long), (long, long))> checkedPairs = [];
            foreach (List<(long A, long B)> cell in grid.Values)
            {
                for (int i = 0; i < cell.Count; i++)
                {
                    for (int j = i + 1; j < cell.Count; j++)
                    {
                        // same pair in the same order whichever cell finds it
                        (long a, long b) = cell[i].CompareTo(cell[j]) < 0 ? cell[i] : cell[j];
                        (long c, long d) = cell[i].CompareTo(cell[j]) < 0 ? cell[j] : cell[i];
                        if (a == c || a == d || b == c || b == d || raised.Contains((a, b)) || raised.Contains((c, d)) || !checkedPairs.Add(((a, b), (c, d))))
                        {
                            continue;
                        }
                        (long ax, long ay) = GridOf(a);
                        (long bx, long by) = GridOf(b);
                        (long cx, long cy) = GridOf(c);
                        (long dx, long dy) = GridOf(d);
                        double rx = bx - ax, ry = by - ay, sx = dx - cx, sy = dy - cy;
                        double denominator = rx * sy - ry * sx;
                        if (0 == denominator)
                        {
                            continue;
                        }
                        double t = ((cx - ax) * sy - (cy - ay) * sx) / denominator;
                        double u = ((cx - ax) * ry - (cy - ay) * rx) / denominator;
                        // crossing in the middle of both; touching at an end is a dead end, handled above
                        if (0 < t && 1 > t && 0 < u && 1 > u)
                        {
                            long node = nextJoinId++;
                            nodes[node] = PointOnGrid(ax + rx * t, ay + ry * t);
                            Split((a, b), t, node);
                            Split((c, d), u, node);
                        }
                    }
                }
            }

            foreach (((long a, long b), List<(double Fraction, long Node)> spots) in splits)
            {
                spots.Sort((x, y) => x.Fraction.CompareTo(y.Fraction));
                edges[a].RemoveAll(e => e.To == b);
                edges[b].RemoveAll(e => e.To == a);
                long previous = a;
                foreach ((double _, long node) in spots)
                {
                    if (previous != node)
                    {
                        Connect(previous, node);
                    }
                    previous = node;
                }
                Connect(previous, b);
            }
        }

        /// <summary>
        /// Moves a node to a spot on the world grid and fixes the lengths of the pieces that meet it.
        /// </summary>
        private void MoveNode(long id, double gx, double gy)
        {
            nodes[id] = PointOnGrid(gx, gy);
            foreach ((long other, double _) in new List<(long To, double Meters)>(edges[id]))
            {
                edges[id].RemoveAll(e => e.To == other);
                edges[other].RemoveAll(e => e.To == id);
                Connect(id, other);
            }
        }

        private static Location PointOnGrid(double gx, double gy)
        {
            double worldSize = 4096.0 * (1 << ZOOM);
            return new Location(
                Math.Atan(Math.Sinh(Math.PI * (1 - 2 * gy / worldSize))) * 180 / Math.PI,
                gx / worldSize * 360 - 180
                );
        }

        private (long X, long Y) GridOf(long id)
        {
            (long X, long Y) output = (id >> 32, id & 0xffffffff);
            if (1L << 60 <= id)
            {
                // a crossing join; work its spot out from where it is
                double worldSize = 4096.0 * (1 << ZOOM);
                Location point = nodes[id];
                double latRad = point.Latitude * Math.PI / 180;
                output = ((long)Math.Round((point.Longitude + 180) / 360 * worldSize), (long)Math.Round((1 - Math.Asinh(Math.Tan(latRad)) / Math.PI) / 2 * worldSize));
            }
            return output;
        }

        /// <summary>
        /// Adds the road and trail lines in one tile. Lines are cut at the tile's edge, and the cut points are joined
        /// to the ones the next tile makes on the same edge, so a road carries on across tiles.
        /// </summary>
        private void AddTile(int tileX, int tileY, byte[] tile)
        {
            foreach (VectorTile.Layer layer in VectorTile.Parse(tile))
            {
                if ("transportation" != layer.Name)
                {
                    continue;
                }
                foreach (VectorTile.Feature feature in layer.Features)
                {
                    // 2 is a line
                    if (2 == feature.Type && !SKIPPED_CLASSES.Contains(feature.Text("class")))
                    {
                        AddFeature(tileX, tileY, layer.Extent, feature);
                    }
                }
            }
        }

        private void AddFeature(int tileX, int tileY, uint extent, VectorTile.Feature feature)
        {
            bool bridge = "" != feature.Text("brunnel");
            // Positions are in a grid of extent units per tile, so turn them into 4096 per tile everywhere.
            double scale = 4096.0 / extent;
            List<uint> geometry = feature.Geometry;
            int cursorX = 0, cursorY = 0, index = 0;
            List<(double X, double Y)> line = [];
            while (index < geometry.Count)
            {
                uint command = geometry[index++];
                int id = (int)(command & 7), count = (int)(command >> 3);
                if (1 == id)
                {
                    AddLine(tileX, tileY, line, bridge);
                    line = [];
                }
                for (int c = 0; c < count && (1 == id || 2 == id); c++)
                {
                    cursorX += VectorTile.ZigZag(geometry[index++]);
                    cursorY += VectorTile.ZigZag(geometry[index++]);
                    line.Add((cursorX * scale, cursorY * scale));
                }
            }
            AddLine(tileX, tileY, line, bridge);
        }

        /// <summary>
        /// Adds a line given in tile units, keeping only the parts inside the tile.
        /// </summary>
        private void AddLine(int tileX, int tileY, List<(double X, double Y)> line, bool bridge)
        {
            for (int i = 0; i + 1 < line.Count; i++)
            {
                if (!Clip(line[i], line[i + 1], out (double X, double Y) a, out (double X, double Y) b))
                {
                    continue;
                }
                long from = NodeAt(tileX * 4096.0 + a.X, tileY * 4096.0 + a.Y);
                long to = NodeAt(tileX * 4096.0 + b.X, tileY * 4096.0 + b.Y);
                if (from != to && !(edges.TryGetValue(from, out List<(long To, double Meters)>? list) && list.Exists(e => e.To == to)))
                {
                    Connect(from, to);
                    if (bridge)
                    {
                        raised.Add((Math.Min(from, to), Math.Max(from, to)));
                    }
                }
            }
        }

        /// <summary>
        /// Cuts a piece of line to the tile's square.
        /// </summary>
        /// <returns>False if none of it is in the tile.</returns>
        private static bool Clip((double X, double Y) p, (double X, double Y) q, out (double X, double Y) a, out (double X, double Y) b)
        {
            double t0 = 0, t1 = 1;
            double dx = q.X - p.X, dy = q.Y - p.Y;
            double[] edgeP = [-dx, dx, -dy, dy];
            double[] edgeQ = [p.X, 4096 - p.X, p.Y, 4096 - p.Y];
            bool output = true;
            for (int i = 0; i < 4 && output; i++)
            {
                if (0 == edgeP[i])
                {
                    output = 0 <= edgeQ[i];
                }
                else
                {
                    double t = edgeQ[i] / edgeP[i];
                    if (0 > edgeP[i])
                    {
                        t0 = Math.Max(t0, t);
                    }
                    else
                    {
                        t1 = Math.Min(t1, t);
                    }
                }
            }
            output = output && t0 < t1;
            a = (p.X + t0 * dx, p.Y + t0 * dy);
            b = (p.X + t1 * dx, p.Y + t1 * dy);
            return output;
        }

        /// <summary>
        /// The node at a spot on the world grid, made if there isn't one. A spot on a tile's edge also takes a node
        /// a couple of units along that edge, since both tiles cut the same line in nearly the same place.
        /// </summary>
        private long NodeAt(double gx, double gy)
        {
            long x = (long)Math.Round(gx), y = (long)Math.Round(gy);
            long output = (x << 32) | y;
            if (!nodes.ContainsKey(output))
            {
                bool onVertical = 0 == x % 4096, onHorizontal = 0 == y % 4096;
                for (long shift = -2; shift <= 2 && (onVertical || onHorizontal); shift++)
                {
                    long near = onVertical ? (x << 32) | (y + shift) : ((x + shift) << 32) | y;
                    if (nodes.ContainsKey(near))
                    {
                        return near;
                    }
                }
                nodes[output] = PointOnGrid(gx, gy);
            }
            return output;
        }

        private static (int X, int Y) TileOf(Location point)
        {
            int n = 1 << ZOOM;
            double latRad = point.Latitude * Math.PI / 180;
            return (
                (int)Math.Floor((point.Longitude + 180) / 360 * n),
                (int)Math.Floor((1 - Math.Asinh(Math.Tan(latRad)) / Math.PI) / 2 * n)
                );
        }

        /// <summary>
        /// The path along roads and trails between two points, starting and ending at the spots on the network
        /// nearest each point.
        /// </summary>
        /// <returns>The path's points, or null if the two points aren't connected.</returns>
        public List<Location>? Route(Location from, Location to)
        {
            List<Location>? output = null;
            long start = AddTemporaryNode(from);
            long end = AddTemporaryNode(to);
            if (0 == start || 0 == end)
            {
                RemoveTemporaryNodes();
                return output;
            }
            Dictionary<long, double> best = new() { [start] = 0 };
            Dictionary<long, long> cameFrom = [];
            PriorityQueue<long, double> queue = new();
            queue.Enqueue(start, 0);
            while (queue.TryDequeue(out long current, out double _))
            {
                if (current == end)
                {
                    break;
                }
                foreach ((long next, double meters) in edges.GetValueOrDefault(current, []))
                {
                    double distance = best[current] + meters;
                    if (distance < best.GetValueOrDefault(next, double.MaxValue))
                    {
                        best[next] = distance;
                        cameFrom[next] = current;
                        // A* with straight-line distance to the end, so it heads toward it first.
                        queue.Enqueue(next, distance + Haversine(nodes[next], nodes[end]));
                    }
                }
            }
            if (best.ContainsKey(end))
            {
                output = [];
                long step = end;
                output.Add(nodes[step]);
                while (cameFrom.TryGetValue(step, out long previous))
                {
                    step = previous;
                    output.Add(nodes[step]);
                }
                output.Reverse();
            }
            RemoveTemporaryNodes();
            return output;
        }

        /// <summary>
        /// Adds a node at the spot on the network nearest a point, joined to both ends of the way piece it's on.
        /// </summary>
        /// <returns>The new node's id, or 0 if no roads are loaded.</returns>
        private long AddTemporaryNode(Location point)
        {
            long output = 0;
            double bestDistance = double.MaxValue;
            long bestA = 0, bestB = 0;
            double bestFraction = 0;
            // Flat meters around the point are close enough to compare distances this small.
            double metersPerLon = Math.Cos(point.Latitude * Math.PI / 180) * EARTH_RADIUS_METERS * Math.PI / 180;
            double metersPerLat = EARTH_RADIUS_METERS * Math.PI / 180;
            foreach ((long a, List<(long To, double Meters)> list) in edges)
            {
                if (0 > a)
                {
                    continue;
                }
                foreach ((long b, double _) in list)
                {
                    // each piece is in the list twice, once from each end
                    if (b < a || 0 > b)
                    {
                        continue;
                    }
                    double ax = (nodes[a].Longitude - point.Longitude) * metersPerLon, ay = (nodes[a].Latitude - point.Latitude) * metersPerLat;
                    double bx = (nodes[b].Longitude - point.Longitude) * metersPerLon, by = (nodes[b].Latitude - point.Latitude) * metersPerLat;
                    double dx = bx - ax, dy = by - ay;
                    double lengthSquared = dx * dx + dy * dy;
                    double fraction = 0 < lengthSquared ? Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1) : 0;
                    double px = ax + fraction * dx, py = ay + fraction * dy;
                    double distance = px * px + py * py;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        bestA = a;
                        bestB = b;
                        bestFraction = fraction;
                    }
                }
            }
            if (0 != bestA)
            {
                output = nextTemporaryId--;
                nodes[output] = new Location(
                    nodes[bestA].Latitude + (nodes[bestB].Latitude - nodes[bestA].Latitude) * bestFraction,
                    nodes[bestA].Longitude + (nodes[bestB].Longitude - nodes[bestA].Longitude) * bestFraction
                    );
                Connect(output, bestA);
                Connect(output, bestB);
                // two points on the same piece of road can go straight to each other
                foreach ((long other, double _) in edges[bestA])
                {
                    if (0 > other && other != output && edges[other].Exists(e => e.To == bestB))
                    {
                        Connect(output, other);
                    }
                }
            }
            return output;
        }

        private void RemoveTemporaryNodes()
        {
            foreach (long id in new List<long>(nodes.Keys))
            {
                if (0 > id)
                {
                    foreach ((long to, double _) in edges[id])
                    {
                        edges[to].RemoveAll(e => e.To == id);
                    }
                    edges.Remove(id);
                    nodes.Remove(id);
                }
            }
            nextTemporaryId = -1;
        }

        private void Connect(long a, long b)
        {
            double meters = Haversine(nodes[a], nodes[b]);
            if (!edges.TryGetValue(a, out List<(long To, double Meters)>? fromA))
            {
                fromA = [];
                edges[a] = fromA;
            }
            if (!edges.TryGetValue(b, out List<(long To, double Meters)>? fromB))
            {
                fromB = [];
                edges[b] = fromB;
            }
            fromA.Add((b, meters));
            fromB.Add((a, meters));
        }

        /// <summary>
        /// Flat distance in meters between two points.
        /// </summary>
        public static double Haversine(Location a, Location b)
        {
            double lat1 = a.Latitude * Math.PI / 180, lat2 = b.Latitude * Math.PI / 180;
            double dLat = lat2 - lat1;
            double dLon = (b.Longitude - a.Longitude) * Math.PI / 180;
            double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * EARTH_RADIUS_METERS * Math.Asin(Math.Sqrt(h));
        }
    }
}
