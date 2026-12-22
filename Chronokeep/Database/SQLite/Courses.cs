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

using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database.SQLite
{
    /// <summary>The routes drawn on the map, one for each distance that has one.</summary>
    internal static class Courses
    {
        internal static List<Course> GetCourses(int eventId, SQLiteConnection connection)
        {
            List<Course> output = [];
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM courses WHERE event_id=@event;";
            command.Parameters.Add(new SQLiteParameter("@event", eventId));
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(new Course(
                    Convert.ToInt32(reader["event_id"]),
                    Convert.ToInt32(reader["distance_id"]),
                    reader["course_gpx"].ToString()!
                    ));
            }
            return output;
        }

        /// <summary>Saves a distance's course in place of the one it had.</summary>
        internal static void SaveCourse(Course course, SQLiteConnection connection)
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO courses (event_id, distance_id, course_gpx) VALUES (@event, @distance, @gpx);";
            command.Parameters.AddRange([
                new SQLiteParameter("@event", course.EventId),
                new SQLiteParameter("@distance", course.DistanceId),
                new SQLiteParameter("@gpx", course.Gpx),
            ]);
            command.ExecuteNonQuery();
        }

        internal static void RemoveCourse(int distanceId, SQLiteConnection connection)
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM courses WHERE distance_id=@distance;";
            command.Parameters.Add(new SQLiteParameter("@distance", distanceId));
            command.ExecuteNonQuery();
        }
    }
}
