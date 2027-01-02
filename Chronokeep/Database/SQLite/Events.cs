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
    internal static class Events
    {
        internal static int AddEvent(Event anEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            var rankingType = anEvent.RankedBy switch
            {
                RankingType.Chip => 0,
                RankingType.Mixed => 2,
                _ => 1,
            };
            (long Seconds, int Milliseconds) start = SavedTimes.StartToSave(anEvent);
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "INSERT INTO events(event_name, event_date, event_yearcode, event_rank_by_gun, " +
                "event_common_age_groups, event_common_start_finish, event_distance_specific_segments, " +
                "event_start_time_seconds, event_start_time_milliseconds, event_finish_max_occurances, event_finish_ignore_within, " +
                "event_start_window, event_type, event_display_placements, event_age_groups_as_divisions, event_days_allowed, event_upload_specific_distance_results, " +
                "event_start_max_occurrences, event_use_male_female, " +
                "event_overall_winner_alarms, event_age_group_winner_alarms, event_winner_alarms_double_dip, event_time_zone)" +
                " VALUES(@name,@date,@yearcode,@gun,@age,@start,1,@startsec,@startmill,@occ,@ign,@window," +
                "@type,@display,@agDiv,@daysAllowed,@uploadSpecific,@startOcc,@useMaleFemale,@overallAlarms,@ageAlarms,@doubleDip,@zone)";
            command.Parameters.AddRange([
                new SQLiteParameter("@name", anEvent.Name),
                new SQLiteParameter("@date", anEvent.Date),
                new SQLiteParameter("@yearcode", anEvent.YearCode),
                new SQLiteParameter("@gun", rankingType),
                new SQLiteParameter("@age", anEvent.CommonAgeGroups),
                new SQLiteParameter("@start", anEvent.CommonStartFinish),
                new SQLiteParameter("@startsec", start.Seconds),
                new SQLiteParameter("@startmill", start.Milliseconds),
                new SQLiteParameter("@occ", anEvent.FinishMaxOccurrences),
                new SQLiteParameter("@ign", anEvent.FinishIgnoreWithin),
                new SQLiteParameter("@window", anEvent.StartWindow),
                new SQLiteParameter("@type", anEvent.EventType),
                new SQLiteParameter("@display", anEvent.DisplayPlacements),
                new SQLiteParameter("@agDiv", anEvent.DivisionsEnabled),
                new SQLiteParameter("@daysAllowed", anEvent.DaysAllowed),
                new SQLiteParameter("@uploadSpecific", anEvent.UploadSpecific ? 1 : 0),
                new SQLiteParameter("@startOcc", anEvent.StartMaxOccurrences),
                new SQLiteParameter("@useMaleFemale", anEvent.UseMaleFemale ? 1 : 0),
                new SQLiteParameter("@overallAlarms", anEvent.OverallWinnerAlarms),
                new SQLiteParameter("@ageAlarms", anEvent.AgeGroupWinnerAlarms),
                new SQLiteParameter("@doubleDip", anEvent.WinnerAlarmsDoubleDip ? 1 : 0),
                new SQLiteParameter("@zone", anEvent.TimeZone),
            ]);
            command.ExecuteNonQuery();
            long outVal = connection.LastInsertRowId;
            return (int)outVal;
        }

        internal static void RemoveEvent(int identifier, SQLiteConnection connection)
        {
            using SQLiteTransaction? transaction = connection.BeginTransaction();
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "DELETE FROM sms_subscriptions WHERE event_id=@event;" +
                "DELETE FROM email_alert WHERE event_id=@event;" +
                "DELETE FROM sms_alert WHERE event_id=@event;" +
                "DELETE FROM remote_readers WHERE event_id=@event;" +
                "DELETE FROM alarms WHERE event_id=@event;" +
                "DELETE FROM time_results WHERE event_id=@event;" +
                "DELETE FROM bib_chip_assoc WHERE event_id=@event;" +
                "DELETE FROM segments WHERE event_id=@event;" +
                "DELETE FROM chipreads WHERE event_id=@event;" +
                "DELETE FROM age_groups WHERE event_id=@event;" +
                "DELETE FROM distances WHERE event_id=@event;" +
                "DELETE FROM timing_locations WHERE event_id=@event;" +
                "DELETE FROM eventspecific WHERE event_id=@event;" +
                "DELETE FROM registration_distances WHERE event_id=@event;" +
                "DELETE FROM distance_courses WHERE event_id=@event;" +
                Courses.TidyQuery +
                "DELETE FROM events WHERE event_id=@event;";
            command.Parameters.AddRange([
                new SQLiteParameter("@event", identifier) ]);
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        internal static void UpdateEvent(Event anEvent, SQLiteConnection connection)
        {
            using SQLiteTransaction transaction = connection.BeginTransaction();
            (string Date, long Start, string TimeZone)? before = SavedTimes.ReadZone(anEvent.Identifier, connection);
            SQLiteCommand command = connection.CreateCommand();
            var rankingType = anEvent.RankedBy switch
            {
                RankingType.Chip => 0,
                RankingType.Mixed => 2,
                _ => 1,
            };
            (long Seconds, int Milliseconds) start = SavedTimes.StartToSave(anEvent);
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "UPDATE events SET " +
                "event_name=@name," +
                "event_date=@date," +
                "event_yearcode=@yearcode," +
                "event_common_age_groups=@age," +
                "event_common_start_finish=@start," +
                "event_rank_by_gun=@gun," +
                "event_start_time_seconds=@startsec," +
                "event_start_time_milliseconds=@startmill," +
                "event_type=@type," +
                "event_finish_max_occurances=@maxocc," +
                "event_finish_ignore_within=@ignore," +
                "event_start_window=@startWindow," +
                "api_id=@apiid," +
                "api_event_id=@apieventid," +
                "registration_api_id=@regapiid," +
                "registration_race_id=@regraceid," +
                "registration_comment_fields=@regcomments," +
                "event_display_placements=@display," +
                "event_age_groups_as_divisions=@agDiv," +
                "event_days_allowed=@daysAllowed," +
                "event_upload_specific_distance_results=@uploadSpecific," +
                "event_start_max_occurrences=@startOcc," +
                "event_use_male_female=@useMaleFemale," +
                "event_overall_winner_alarms=@overallAlarms," +
                "event_age_group_winner_alarms=@ageAlarms," +
                "event_winner_alarms_double_dip=@doubleDip," +
                "event_time_zone=@zone" +
                " WHERE event_id=@id";
            command.Parameters.AddRange([
                new SQLiteParameter("@id", anEvent.Identifier),
                new SQLiteParameter("@name", anEvent.Name),
                new SQLiteParameter("@date", anEvent.Date),
                new SQLiteParameter("@yearcode", anEvent.YearCode),
                new SQLiteParameter("@age", anEvent.CommonAgeGroups),
                new SQLiteParameter("@start", anEvent.CommonStartFinish),
                new SQLiteParameter("@gun", rankingType),
                new SQLiteParameter("@startsec", start.Seconds),
                new SQLiteParameter("@startmill", start.Milliseconds),
                new SQLiteParameter("@type", anEvent.EventType),
                new SQLiteParameter("@maxocc", anEvent.FinishMaxOccurrences),
                new SQLiteParameter("@ignore", anEvent.FinishIgnoreWithin),
                new SQLiteParameter("@startWindow", anEvent.StartWindow),
                new SQLiteParameter("@apiid", anEvent.ApiId),
                new SQLiteParameter("@apieventid", anEvent.ApiEventId),
                new SQLiteParameter("@regapiid", anEvent.RegistrationApiId),
                new SQLiteParameter("@regraceid", anEvent.RegistrationRaceId),
                new SQLiteParameter("@regcomments", anEvent.RegistrationCommentFields),
                new SQLiteParameter("@display", anEvent.DisplayPlacements),
                new SQLiteParameter("@agDiv", anEvent.DivisionsEnabled),
                new SQLiteParameter("@daysAllowed", anEvent.DaysAllowed),
                new SQLiteParameter("@uploadSpecific", anEvent.UploadSpecific ? 1 : 0),
                new SQLiteParameter("@startOcc", anEvent.StartMaxOccurrences),
                new SQLiteParameter("@useMaleFemale", anEvent.UseMaleFemale ? 1 : 0),
                new SQLiteParameter("@overallAlarms", anEvent.OverallWinnerAlarms),
                new SQLiteParameter("@ageAlarms", anEvent.AgeGroupWinnerAlarms),
                new SQLiteParameter("@doubleDip", anEvent.WinnerAlarmsDoubleDip ? 1 : 0),
                new SQLiteParameter("@zone", anEvent.TimeZone),
            ]);
            command.ExecuteNonQuery();
            if (before != null)
            {
                KeepReadTimes(anEvent.Identifier, before.Value, connection);
            }
            transaction.Commit();
        }

        /// <summary>
        /// Keeps reads at the same local time when a new start or date is on the other side of a clock change. A new time zone doesn't
        /// change when they were.
        /// </summary>
        private static void KeepReadTimes(int eventId, (string Date, long Start, string TimeZone) before, SQLiteConnection connection)
        {
            if (SavedTimes.ReadZone(eventId, connection) is not { } after) return;
            SavedTimes.ShiftReads(eventId, SavedTimes.Offset(before.Date, before.Start, after.TimeZone)
                - SavedTimes.Offset(after.Date, after.Start, after.TimeZone), connection);
        }

        internal static List<Event> GetEvents(SQLiteConnection connection)
        {

            List<Event> output = [];
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM events";
            SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(ReadEvent(reader));
            }
            reader.Close();
            return output;
        }

        private static Event ReadEvent(SQLiteDataReader reader)
        {
            string timeZone = reader["event_time_zone"].ToString()!;
            (long startSeconds, int startMilliseconds) = SavedTimes.StartFromSaved(reader["event_date"].ToString()!,
                Convert.ToInt64(reader["event_start_time_seconds"]), Convert.ToInt32(reader["event_start_time_milliseconds"]), timeZone);
            return new(Convert.ToInt32(reader["event_id"]),
                reader["event_name"].ToString()!,
                reader["event_date"].ToString()!,
                Convert.ToInt32(reader["event_common_age_groups"]),
                Convert.ToInt32(reader["event_common_start_finish"]),
                Convert.ToInt32(reader["event_rank_by_gun"]),
                reader["event_yearcode"].ToString()!,
                Convert.ToInt32(reader["event_finish_max_occurances"]),
                Convert.ToInt32(reader["event_finish_ignore_within"]),
                Convert.ToInt32(reader["event_start_window"]),
                startSeconds,
                startMilliseconds,
                Convert.ToInt32(reader["event_type"]),
                Convert.ToInt32(reader["api_id"]),
                reader["api_event_id"].ToString()!,
                Convert.ToInt32(reader["event_display_placements"]),
                Convert.ToInt32(reader["event_age_groups_as_divisions"]),
                Convert.ToInt32(reader["event_days_allowed"]),
                Convert.ToInt32(reader["event_upload_specific_distance_results"]),
                Convert.ToInt32(reader["event_start_max_occurrences"]),
                Convert.ToInt32(reader["event_use_male_female"]) != 0
                )
            {
                RegistrationApiId = Convert.ToInt32(reader["registration_api_id"]),
                RegistrationRaceId = reader["registration_race_id"].ToString()!,
                RegistrationCommentFields = reader["registration_comment_fields"].ToString()!,
                OverallWinnerAlarms = Convert.ToInt32(reader["event_overall_winner_alarms"]),
                AgeGroupWinnerAlarms = Convert.ToInt32(reader["event_age_group_winner_alarms"]),
                WinnerAlarmsDoubleDip = Convert.ToInt32(reader["event_winner_alarms_double_dip"]) != 0,
                TimeZone = timeZone,
            };
        }

        internal static int GetEventId(Event anEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT event_id FROM events WHERE event_name=@name AND event_date=@date";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@name", anEvent.Name),
                new SQLiteParameter("@date", anEvent.Date)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            int output = -1;
            if (reader.Read())
            {
                output = Convert.ToInt32(reader["event_id"]);
            }
            reader.Close();
            return output;
        }

        internal static Event? GetEvent(int id, SQLiteConnection connection)
        {
            if (id < 0)
            {
                return null;
            }
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM events WHERE event_id=@id";
            command.Parameters.Add(new SQLiteParameter("@id", id));
            SQLiteDataReader reader = command.ExecuteReader();
            Event? output = null;
            if (reader.Read())
            {
                output = ReadEvent(reader);
            }
            reader.Close();
            return output;
        }

        internal static void SetStartOptions(Event anEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE events SET event_start_window=@window, event_start_max_occurrences=@startOcc WHERE event_id=@event;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@window", anEvent.StartWindow),
                new SQLiteParameter("@event", anEvent.Identifier),
                new SQLiteParameter("@startOcc", anEvent.StartMaxOccurrences),
            ]);
            command.ExecuteNonQuery();
        }

        internal static void SetFinishOptions(Event anEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE events SET event_finish_max_occurances=@occ, event_finish_ignore_within=@ignore WHERE event_id=@event;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@occ", anEvent.FinishMaxOccurrences),
                new SQLiteParameter("@ignore", anEvent.FinishIgnoreWithin),
                new SQLiteParameter("@event", anEvent.Identifier)
            ]);
            command.ExecuteNonQuery();
        }

        internal static void SetStartFinishOptions(Event anEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE events SET event_start_window=@window, event_start_max_occurrences=@startOcc, event_finish_max_occurances=@occ, event_finish_ignore_within=@ignore WHERE event_id=@event;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@window", anEvent.StartWindow),
                new SQLiteParameter("@startOcc", anEvent.StartMaxOccurrences),
                new SQLiteParameter("@occ", anEvent.FinishMaxOccurrences),
                new SQLiteParameter("@ignore", anEvent.FinishIgnoreWithin),
                new SQLiteParameter("@event", anEvent.Identifier)
            ]);
            command.ExecuteNonQuery();
        }
    }
}

