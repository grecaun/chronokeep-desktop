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

namespace Chronokeep.Maps
{
    /// <summary>A box on the map, in degrees.</summary>
    internal record MapArea(double South, double West, double North, double East)
    {
        // Room left around an area when it's padded, at least a few hundred meters.
        private const double PADDING = 0.2;
        private const double MIN_PADDING = 0.003;

        /// <summary>The smallest box with both areas in it.</summary>
        public MapArea Including(MapArea other)
        {
            return new MapArea(Math.Min(South, other.South), Math.Min(West, other.West), Math.Max(North, other.North), Math.Max(East, other.East));
        }

        /// <summary>This area with some room around it.</summary>
        public MapArea Padded()
        {
            double latitude = Math.Max(MIN_PADDING, (North - South) * PADDING);
            double longitude = Math.Max(MIN_PADDING, (East - West) * PADDING);
            return new MapArea(South - latitude, West - longitude, North + latitude, East + longitude);
        }
    }
}
