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

using Chronokeep.Helpers;
using Chronokeep.Objects;
using System.Collections.Generic;

namespace Chronokeep.MemStore
{
    internal partial class MemStore
    {
        /**
         * Courses drawn on the map: read and written straight through, not cached.
         */

        public List<Course> GetCourses(int eventId)
        {
            Log.D("MemStore", "GetCourses");
            return database.GetCourses(eventId);
        }

        public void SaveCourse(Course course)
        {
            Log.D("MemStore", "SaveCourse");
            database.SaveCourse(course);
        }

        public void ShareCourse(int courseId, int eventId, int distanceId)
        {
            Log.D("MemStore", "ShareCourse");
            database.ShareCourse(courseId, eventId, distanceId);
        }

        public List<int> GetCourseEvents(int courseId)
        {
            Log.D("MemStore", "GetCourseEvents");
            return database.GetCourseEvents(courseId);
        }

        public void RemoveCourse(int distanceId)
        {
            Log.D("MemStore", "RemoveCourse");
            database.RemoveCourse(distanceId);
        }
    }
}
