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
using System;
using System.Data.SQLite;

namespace Chronokeep.Database.SQLite
{
    /// <summary>
    /// The start of a race and the times of its reads are saved in UTC, and are the race's local time in the program. Everything
    /// in an event is converted by the same amount, so the time between them is always the same.
    /// </summary>
    internal static class SavedTimes
    {
        private const int NOT_STARTED = -1;

        /// <summary>The start to save, in seconds after midnight UTC on the event's date. It can be on the day before or after.</summary>
        internal static (long Seconds, int Milliseconds) StartToSave(Event theEvent)
        {
            if (RaceClock.StartOf(theEvent) is not DateTime start)
            {
                return (theEvent.StartSeconds, theEvent.StartMilliseconds);
            }
            long output = theEvent.StartSeconds - Seconds(TimeZones.Find(theEvent.TimeZone).GetUtcOffset(DateTime.SpecifyKind(start, DateTimeKind.Unspecified)));
            // A start one second before midnight would look like the race hasn't started.
            return NOT_STARTED == output ? (output - 1, theEvent.StartMilliseconds + 1000) : (output, theEvent.StartMilliseconds);
        }

        /// <summary>The start in the race's local time, from what was saved.</summary>
        internal static (long Seconds, int Milliseconds) StartFromSaved(string date, long seconds, int milliseconds, string timeZone) =>
            NOT_STARTED == seconds ? (seconds, milliseconds)
                : (seconds + (milliseconds / 1000) + Offset(date, seconds, timeZone), milliseconds % 1000);

        /// <summary>
        /// How many seconds a saved time is behind the race's local time. It's the time zone's offset when the race started, or at noon
        /// on the event's date if it hasn't.
        /// </summary>
        internal static long Offset(string date, long savedStart, string timeZone)
        {
            TimeZoneInfo zone = TimeZones.Find(timeZone);
            if (!EventDates.TryParse(date, out DateTime day))
            {
                // Without a date there's no telling, so these are saved as they are.
                return 0;
            }
            DateTime when = NOT_STARTED == savedStart
                ? DateTime.SpecifyKind(day.Date.AddHours(12), DateTimeKind.Unspecified)
                : DateTime.SpecifyKind(day.Date.AddSeconds(savedStart), DateTimeKind.Utc);
            return Seconds(zone.GetUtcOffset(when));
        }

        /// <summary>How many seconds an event's saved times are behind the race's local time.</summary>
        internal static long Offset(int eventId, SQLiteConnection connection) =>
            ReadZone(eventId, connection) is { } saved ? Offset(saved.Date, saved.Start, saved.TimeZone) : 0;

        /// <summary>What an event's offset comes from, or null if there's no such event.</summary>
        internal static (string Date, long Start, string TimeZone)? ReadZone(int eventId, SQLiteConnection connection)
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT event_date, event_start_time_seconds, event_time_zone FROM events WHERE event_id=@event;";
            command.Parameters.Add(new SQLiteParameter("@event", eventId));
            using SQLiteDataReader reader = command.ExecuteReader();
            return reader.Read() ? (reader.GetString(0), reader.GetInt64(1), reader.GetString(2)) : null;
        }

        /// <summary>Adds an amount to the saved times of an event's reads. Use it in a transaction.</summary>
        internal static void ShiftReads(int eventId, long seconds, SQLiteConnection connection)
        {
            if (0 == seconds) return;
            // A read can't be saved twice, and one that's been moved could be at the time of another that hasn't been yet. So
            // they're all moved far away first.
            const long away = 1_000_000_000_000;
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE chipreads SET read_seconds=read_seconds+@shift+@away, read_time_seconds=read_time_seconds+@shift WHERE event_id=@event;" +
                "UPDATE chipreads SET read_seconds=read_seconds-@away WHERE event_id=@event;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@shift", seconds),
                new SQLiteParameter("@away", away),
                new SQLiteParameter("@event", eventId),
            ]);
            command.ExecuteNonQuery();
        }

        private static long Seconds(TimeSpan offset) => offset.Ticks / TimeSpan.TicksPerSecond;
    }
}
