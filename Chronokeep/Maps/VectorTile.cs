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

using System;
using System.Collections.Generic;
using System.Text;

namespace Chronokeep.Maps
{
    /// <summary>
    /// Reads Mapbox vector tiles: roads, water, places and so on, as shapes with tags.
    /// </summary>
    internal static class VectorTile
    {
        // Tiles can have other things added to them, in fields from this one on.
        private const int FIRST_EXTENSION = 16;

        internal class Layer
        {
            public string Name { get; set; } = "";
            public uint Extent { get; set; } = 4096;
            public List<Feature> Features { get; } = [];
        }

        internal class Feature
        {
            // 1 point, 2 line, 3 polygon
            public int Type { get; set; }
            public Dictionary<string, object> Tags { get; } = [];
            public List<uint> Geometry { get; } = [];

            /// <summary>
            /// The English name if there is one. name_en is the tiles' own pick (name:en, else the name written in
            /// Latin letters), and is more reliable than name:en, which is sometimes wrong.
            /// </summary>
            public string EnglishName()
            {
                string output = Text("name_en");
                if ("" == output)
                {
                    output = Text("name:en");
                }
                if ("" == output)
                {
                    output = Text("name");
                }
                return output;
            }

            public string Text(string key)
            {
                return Tags.TryGetValue(key, out object? value) ? value.ToString() ?? "" : "";
            }

            public double Number(string key)
            {
                return Tags.TryGetValue(key, out object? value) && value is IConvertible number ? Convert.ToDouble(number) : 0;
            }
        }

        /// <summary>
        /// Whether something looks like a tile, without reading all of it. One with nothing in it is a tile too.
        /// </summary>
        internal static bool IsTile(byte[] tile)
        {
            Proto reader = new(tile, 0, tile.Length);
            bool output = true;
            try
            {
                while (output && reader.Next(out int field))
                {
                    // Only layers and extensions can be in one, and each has to end inside of it.
                    int start = reader.Position;
                    output = (3 == field && reader.IsMessage) || FIRST_EXTENSION <= field;
                    reader.Skip();
                    output = output && start < reader.Position && reader.Position <= tile.Length;
                }
            }
            catch (IndexOutOfRangeException)
            {
                // It stops partway through a number.
                output = false;
            }
            return output;
        }

        internal static List<Layer> Parse(byte[] tile)
        {
            List<Layer> output = [];
            Proto reader = new(tile, 0, tile.Length);
            while (reader.Next(out int field))
            {
                if (3 != field)
                {
                    reader.Skip();
                    continue;
                }
                Proto layerReader = reader.Message();
                Layer layer = new();
                List<string> keys = [];
                List<object> values = [];
                List<(Feature Feature, List<uint> Tags)> features = [];
                while (layerReader.Next(out int layerField))
                {
                    switch (layerField)
                    {
                        case 1:
                            layer.Name = layerReader.String();
                            break;
                        case 2:
                            Feature feature = new();
                            List<uint> tags = [];
                            Proto featureReader = layerReader.Message();
                            while (featureReader.Next(out int featureField))
                            {
                                switch (featureField)
                                {
                                    case 2:
                                        tags.AddRange(featureReader.Packed());
                                        break;
                                    case 3:
                                        feature.Type = (int)featureReader.Varint();
                                        break;
                                    case 4:
                                        feature.Geometry.AddRange(featureReader.Packed());
                                        break;
                                    default:
                                        featureReader.Skip();
                                        break;
                                }
                            }
                            features.Add((feature, tags));
                            break;
                        case 3:
                            keys.Add(layerReader.String());
                            break;
                        case 4:
                            values.Add(ValueOf(layerReader.Message()));
                            break;
                        case 5:
                            layer.Extent = (uint)layerReader.Varint();
                            break;
                        default:
                            layerReader.Skip();
                            break;
                    }
                }
                foreach ((Feature feature, List<uint> tags) in features)
                {
                    for (int i = 0; i + 1 < tags.Count; i += 2)
                    {
                        feature.Tags[keys[(int)tags[i]]] = values[(int)tags[i + 1]];
                    }
                    layer.Features.Add(feature);
                }
                output.Add(layer);
            }
            return output;
        }

        /// <summary>
        /// Turns a number from a shape's geometry back into a signed step.
        /// </summary>
        internal static int ZigZag(uint value)
        {
            return (int)(value >> 1) ^ -(int)(value & 1);
        }

        private static object ValueOf(Proto reader)
        {
            object output = "";
            while (reader.Next(out int field))
            {
                switch (field)
                {
                    case 1:
                        output = reader.String();
                        break;
                    case 2:
                        output = BitConverter.Int32BitsToSingle((int)reader.Fixed32());
                        break;
                    case 3:
                        output = BitConverter.Int64BitsToDouble((long)reader.Fixed64());
                        break;
                    case 4:
                        output = (long)reader.Varint();
                        break;
                    case 5:
                        output = reader.Varint();
                        break;
                    case 6:
                        ulong zigzag = reader.Varint();
                        output = (long)(zigzag >> 1) ^ -(long)(zigzag & 1);
                        break;
                    case 7:
                        output = 0 != reader.Varint();
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }
            return output;
        }

        /// <summary>
        /// Just enough of a protobuf reader for vector tiles.
        /// </summary>
        private class Proto(byte[] data, int start, int end)
        {
            private int position = start;
            private int wireType = 0;

            public int Position => position;
            public bool IsMessage => 2 == wireType;

            public bool Next(out int field)
            {
                bool output = position < end;
                field = 0;
                if (output)
                {
                    ulong key = Varint();
                    field = (int)(key >> 3);
                    wireType = (int)(key & 7);
                }
                return output;
            }

            public ulong Varint()
            {
                ulong output = 0;
                int shift = 0;
                byte b;
                do
                {
                    b = data[position++];
                    output |= (ulong)(b & 0x7f) << shift;
                    shift += 7;
                } while (0 != (b & 0x80));
                return output;
            }

            public uint Fixed32()
            {
                uint output = BitConverter.ToUInt32(data, position);
                position += 4;
                return output;
            }

            public ulong Fixed64()
            {
                ulong output = BitConverter.ToUInt64(data, position);
                position += 8;
                return output;
            }

            public Proto Message()
            {
                int length = (int)Varint();
                Proto output = new(data, position, position + length);
                position += length;
                return output;
            }

            public string String()
            {
                int length = (int)Varint();
                string output = Encoding.UTF8.GetString(data, position, length);
                position += length;
                return output;
            }

            public List<uint> Packed()
            {
                List<uint> output = [];
                int length = (int)Varint();
                int stop = position + length;
                while (position < stop)
                {
                    output.Add((uint)Varint());
                }
                return output;
            }

            public void Skip()
            {
                switch (wireType)
                {
                    case 0:
                        Varint();
                        break;
                    case 1:
                        position += 8;
                        break;
                    case 2:
                        // Read first, since reading the length moves too.
                        int length = (int)Varint();
                        position += length;
                        break;
                    case 5:
                        position += 4;
                        break;
                }
            }
        }
    }
}
