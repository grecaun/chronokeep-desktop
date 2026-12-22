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
    /// <summary>
    /// The routes drawn on the map. A distance uses one course, and more than one distance can use the same one. The one it
    /// was drawn for owns it.
    /// </summary>
    internal static class Courses
    {
        /// <summary>
        /// Run after a distance stops using a course. Courses nothing uses are removed, and ones whose owner doesn't use them
        /// anymore go to the oldest distance that does.
        /// </summary>
        internal const string TidyQuery =
            "DELETE FROM courses WHERE course_id NOT IN (SELECT course_id FROM distance_courses);" +
            "UPDATE courses SET (event_id, distance_id) = (" +
            "SELECT u.event_id, u.distance_id FROM distance_courses u WHERE u.course_id=courses.course_id ORDER BY u.distance_id LIMIT 1" +
            ") WHERE NOT EXISTS (" +
            "SELECT 1 FROM distance_courses u WHERE u.course_id=courses.course_id AND u.distance_id=courses.distance_id" +
            ");";

        internal static List<Course> GetCourses(int eventId, SQLiteConnection connection)
        {
            List<Course> output = [];
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT u.event_id AS event_id, u.distance_id AS distance_id, c.course_id AS course_id, " +
                "c.event_id AS owner_event_id, c.distance_id AS owner_distance_id, c.course_gpx AS course_gpx " +
                "FROM distance_courses u JOIN courses c ON u.course_id=c.course_id WHERE u.event_id=@event;";
            command.Parameters.Add(new SQLiteParameter("@event", eventId));
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(new Course(
                    Convert.ToInt32(reader["event_id"]),
                    Convert.ToInt32(reader["distance_id"]),
                    reader["course_gpx"].ToString()!
                    )
                {
                    Identifier = Convert.ToInt32(reader["course_id"]),
                    OwnerEventId = Convert.ToInt32(reader["owner_event_id"]),
                    OwnerDistanceId = Convert.ToInt32(reader["owner_distance_id"]),
                });
            }
            return output;
        }

        /// <summary>Gets the events with a distance that uses a course.</summary>
        internal static List<int> GetCourseEvents(int courseId, SQLiteConnection connection)
        {
            List<int> output = [];
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT DISTINCT event_id FROM distance_courses WHERE course_id=@course ORDER BY event_id;";
            command.Parameters.Add(new SQLiteParameter("@course", courseId));
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(Convert.ToInt32(reader["event_id"]));
            }
            return output;
        }

        /// <summary>
        /// Saves a distance's course. If it owns the one it uses, that one's changed for everything that uses it. Otherwise
        /// it gets a new one of its own.
        /// </summary>
        internal static void SaveCourse(Course course, SQLiteConnection connection)
        {
            using SQLiteTransaction transaction = connection.BeginTransaction();
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE courses SET course_gpx=@gpx WHERE distance_id=@distance " +
                "AND course_id IN (SELECT course_id FROM distance_courses WHERE distance_id=@distance);";
            command.Parameters.AddRange([
                new SQLiteParameter("@event", course.EventId),
                new SQLiteParameter("@distance", course.DistanceId),
                new SQLiteParameter("@gpx", course.Gpx),
            ]);
            if (0 == command.ExecuteNonQuery())
            {
                command.CommandText = "INSERT INTO courses (event_id, distance_id, course_gpx) VALUES (@event, @distance, @gpx);" +
                    "INSERT INTO distance_courses (event_id, distance_id, course_id) VALUES (@event, @distance, last_insert_rowid());";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        /// <summary>Makes a distance use a course that another one owns.</summary>
        internal static void ShareCourse(int courseId, int eventId, int distanceId, SQLiteConnection connection)
        {
            using SQLiteTransaction transaction = connection.BeginTransaction();
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO distance_courses (event_id, distance_id, course_id) VALUES (@event, @distance, @course);" + TidyQuery;
            command.Parameters.AddRange([
                new SQLiteParameter("@event", eventId),
                new SQLiteParameter("@distance", distanceId),
                new SQLiteParameter("@course", courseId),
            ]);
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        internal static void RemoveCourse(int distanceId, SQLiteConnection connection)
        {
            using SQLiteTransaction transaction = connection.BeginTransaction();
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM distance_courses WHERE distance_id=@distance;" + TidyQuery;
            command.Parameters.Add(new SQLiteParameter("@distance", distanceId));
            command.ExecuteNonQuery();
            transaction.Commit();
        }
    }
}
