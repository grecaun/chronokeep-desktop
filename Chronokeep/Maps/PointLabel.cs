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

namespace Chronokeep.Maps
{
    /// <summary>A name to write over the map: a place, peak or body of water.</summary>
    /// <param name="Kind">The place class (city, town...), peak or water.</param>
    /// <param name="Rank">Smaller is more important. 0 when the data doesn't say.</param>
    /// <param name="Feet">A peak's height, 0 when not known.</param>
    internal record PointLabel(string Kind, string Name, double Rank, double Feet, double Latitude, double Longitude);
}
