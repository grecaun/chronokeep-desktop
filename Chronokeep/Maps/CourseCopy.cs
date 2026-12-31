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

namespace Chronokeep.Maps
{
    /// <summary>
    /// Gives a distance its own copy of another one's course, so changing either doesn't change the other.
    /// </summary>
    internal static class CourseCopy
    {
        /// <summary>
        /// Makes a copy of a course for another distance. It isn't saved.
        /// </summary>
        public static Course Make(Course from, Distance into)
        {
            string gpx = from.Gpx;
            try
            {
                CourseFile file = CourseFile.FromGpx(gpx);
                file.Name = into.Name;
                gpx = file.ToGpx();
            }
            catch (FormatException e)
            {
                // The map says when a course can't be read.
                Log.E("Maps.CourseCopy", $"Unable to rename a copied course. {e.Message}");
            }
            return new Course(into.EventIdentifier, into.Identifier, gpx);
        }

        /// <summary>
        /// Saves a course in place of the one its distance uses. Other events using the old one keep it as it was.
        /// </summary>
        public static void Replace(IdbInterface database, Course course)
        {
            database.RemoveCourse(course.DistanceId);
            database.SaveCourse(course);
        }
    }
}
