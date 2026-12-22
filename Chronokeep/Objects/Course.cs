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

namespace Chronokeep.Objects
{
    /// <summary>The route drawn on the map for a distance.</summary>
    /// <param name="Gpx">The course as a GPX file, with what the course editor needs to carry on editing it.</param>
    public record Course(int EventId, int DistanceId, string Gpx)
    {
        public int Identifier { get; init; } = -1;
        /// <summary>The event the course was drawn for. Events copied from it use the same course, but can't change it.</summary>
        public int OwnerEventId { get; init; } = -1;
        /// <summary>The distance the course was drawn for.</summary>
        public int OwnerDistanceId { get; init; } = -1;

        /// <summary>Whether this distance only uses the course, and another one owns it.</summary>
        public bool IsShared => -1 != Identifier && OwnerDistanceId != DistanceId;
    }
}
