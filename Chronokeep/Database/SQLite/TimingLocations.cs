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
    internal static class TimingLocations
    {
        internal static int AddTimingLocation(TimingLocation tl, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "INSERT INTO timing_locations (event_id, location_name, location_max_occurances, location_ignore_within) " +
                "VALUES (@event,@name,@max,@ignore)";
            command.Parameters.AddRange([
                new SQLiteParameter("@event", tl.EventIdentifier),
                new SQLiteParameter("@name", tl.Name),
                new SQLiteParameter("@max", tl.MaxOccurrences),
                new SQLiteParameter("@ignore", tl.IgnoreWithin) ]);
            command.ExecuteNonQuery();
            // A name that's already used isn't added, so look the location up by its name to get the one saved.
            command.CommandText = "SELECT location_id FROM timing_locations WHERE event_id=@event AND location_name=@name;";
            SQLiteDataReader reader = command.ExecuteReader();
            int output = -1;
            if (reader.Read())
            {
                output = Convert.ToInt32(reader["location_id"]);
            }
            reader.Close();
            return output;
        }

        internal static void RemoveTimingLocation(int identifier, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            // Segments at the location go with it.
            command.CommandText = "DELETE FROM segments WHERE location_id=@id; DELETE FROM timing_locations WHERE location_id=@id";
            command.Parameters.AddRange([
                    new SQLiteParameter("@id", identifier) ]);
            command.ExecuteNonQuery();
        }

        internal static void UpdateTimingLocation(TimingLocation tl, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "UPDATE timing_locations SET event_id=@event, location_name=@name, location_max_occurances=@max, " +
                "location_ignore_within=@ignore WHERE location_id=@id";
            command.Parameters.AddRange([
                new SQLiteParameter("@event", tl.EventIdentifier),
                new SQLiteParameter("@name", tl.Name),
                new SQLiteParameter("@max", tl.MaxOccurrences),
                new SQLiteParameter("@ignore", tl.IgnoreWithin),
                new SQLiteParameter("@id", tl.Identifier) ]);
            command.ExecuteNonQuery();
        }

        internal static List<TimingLocation> GetTimingLocations(int eventId, SQLiteConnection connection)
        {
            List<TimingLocation> output = [];
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM timing_locations WHERE event_id=@event;";
            command.Parameters.Add(new SQLiteParameter("@event", eventId));
            SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(new TimingLocation(
                    Convert.ToInt32(reader["location_id"]),
                    Convert.ToInt32(reader["event_id"]),
                    reader["location_name"].ToString()!,
                    Convert.ToInt32(reader["location_max_occurances"]),
                    Convert.ToInt32(reader["location_ignore_within"])
                    ));
            }
            reader.Close();
            return output;
        }

        internal static int GetTimingLocationId(TimingLocation tl, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT location_id FROM timing_locations WHERE event_id=@eventid AND location_name=@name";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@name", tl.Name),
                new SQLiteParameter("@eventid", tl.EventIdentifier)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            int output = -1;
            if (reader.Read())
            {
                output = Convert.ToInt32(reader["location_id"]);
            }
            reader.Close();
            return output;
        }
    }
}
