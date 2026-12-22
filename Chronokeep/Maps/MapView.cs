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
using System.Globalization;

namespace Chronokeep.Maps
{
    /// <summary>Where the map is looking, kept so it opens at the same place next time.</summary>
    internal record MapView(Location Center, double Zoom)
    {
        internal const double MAX_ZOOM = 19;
        internal const double COURSE_ZOOM = 15;
        /// <summary>The United States, for when there's nowhere better to start.</summary>
        internal static readonly MapView START = new(new Location(39.8, -98.6), 4);

        /// <summary>
        /// Reads a saved view.
        /// </summary>
        /// <returns>The view, or null if it can't be read.</returns>
        internal static MapView? Parse(string? saved)
        {
            MapView? output = null;
            string[] parts = (saved ?? "").Split(',');
            if (3 == parts.Length
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude)
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double zoom)
                && latitude is >= -85 and <= 85 && longitude is >= -180 and <= 180 && zoom is >= 0 and <= MAX_ZOOM)
            {
                output = new MapView(new Location(latitude, longitude), zoom);
            }
            return output;
        }

        public override string ToString()
        {
            return string.Create(CultureInfo.InvariantCulture, $"{Center.Latitude:0.00000},{Center.Longitude:0.00000},{Zoom:0.00}");
        }
    }
}
