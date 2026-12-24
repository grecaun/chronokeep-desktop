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

using Chronokeep.Database.SQLite;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public List<Course> GetCourses(int eventId)
        {
            List<Course> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 179");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 179");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Courses.GetCourses(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void SaveCourse(Course course)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 180");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Courses.SaveCourse(course, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void ShareCourse(int courseId, int eventId, int distanceId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 182");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Courses.ShareCourse(courseId, eventId, distanceId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<int> GetCourseEvents(int courseId)
        {
            List<int> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 183");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 183");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Courses.GetCourseEvents(courseId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveCourse(int distanceId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 181");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Courses.RemoveCourse(distanceId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
