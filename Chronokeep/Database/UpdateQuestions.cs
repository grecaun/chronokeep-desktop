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
using System;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    /// <summary>
    /// Something the user has to answer before a database can be updated. Each has an answer to start with, which the update
    /// wizard (UI/Util/UpdateWizard) lets the user change. To ask something else, add a class for it here, and a part for it there.
    /// </summary>
    public abstract class UpdateQuestion
    {
        public abstract string Title { get; }
        public abstract string Explanation { get; }
    }

    /// <summary>Which time zone each event is in. Before version 85, times were saved without one.</summary>
    public sealed class TimeZoneQuestion(List<EventTimeZone> events) : UpdateQuestion
    {
        internal const int VERSION = 85;

        public override string Title => "Time Zones";
        public override string Explanation => "Chronokeep now keeps times in UTC and shows them in the event's time zone. Pick the time zone each "
            + "event was timed in. If an event's start time is already in UTC, pick UTC for it. Results don't change.";

        public List<EventTimeZone> Events { get; } = events;
    }

    /// <summary>An event in a database that's being updated.</summary>
    public sealed class EventTimeZone(int eventId, string name, string date, long startSeconds)
    {
        public int EventId { get; } = eventId;
        public string Name { get; } = name;
        public string Date { get; } = EventDates.Display(date);
        /// <summary>The time of day the race started as it was saved, or blank if it hasn't.</summary>
        public string Start { get; } = startSeconds < 0 ? "" : TimeSpan.FromSeconds(startSeconds).ToString(@"hh\:mm\:ss");
        /// <summary>The answer. It starts as this computer's.</summary>
        public string TimeZone { get; set; } = TimeZones.Computer;
    }

    internal static class UpdateQuestions
    {
        /// <summary>What has to be answered to update a database file. There's nothing to ask about one that's new or up to date.</summary>
        internal static List<UpdateQuestion> For(string path)
        {
            List<UpdateQuestion> output = [];
            using SQLiteConnection connection = new($"Data Source={path};Version=3;Read Only=True;FailIfMissing=True");
            connection.Open();
            int version = Setup.SavedVersion(connection);
            if (version is > 0 and < TimeZoneQuestion.VERSION)
            {
                List<EventTimeZone> events = EventsIn(connection);
                if (events.Count > 0)
                {
                    output.Add(new TimeZoneQuestion(events));
                }
            }
            return output;
        }

        // The events table of any version, newest first.
        private static List<EventTimeZone> EventsIn(SQLiteConnection connection)
        {
            List<EventTimeZone> output = [];
            using SQLiteCommand command = new("SELECT * FROM events ORDER BY event_id DESC;", connection);
            using SQLiteDataReader reader = command.ExecuteReader();
            bool hasStart = false;
            for (int i = 0; i < reader.FieldCount; i++)
            {
                hasStart |= "event_start_time_seconds" == reader.GetName(i);
            }
            while (reader.Read())
            {
                output.Add(new EventTimeZone(Convert.ToInt32(reader["event_id"]), reader["event_name"].ToString()!, reader["event_date"].ToString()!,
                    hasStart ? Convert.ToInt64(reader["event_start_time_seconds"]) : -1));
            }
            return output;
        }
    }
}
