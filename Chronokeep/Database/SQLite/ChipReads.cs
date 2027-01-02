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
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;

namespace Chronokeep.Database.SQLite
{
    internal static class ChipReads
    {
        /// <summary>
        /// Reads are told apart by their chip, bib and time, which isn't enough for manual entries. Someone can be
        /// entered at two places, or entered and marked as DNF, at the same time. The time they're told apart by isn't
        /// the one they're scored with, so change that until it's different.
        /// </summary>
        private static void SeparateManualEntry(ChipRead read, long offset, SQLiteConnection connection)
        {
            while (true)
            {
                SQLiteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT location_id, read_status FROM chipreads WHERE event_id=@event AND read_chipnumber=@chip " +
                    "AND read_bib=@bib COLLATE NOCASE AND read_seconds=@sec AND read_milliseconds=@milli;";
                command.Parameters.AddRange(
                [
                    new SQLiteParameter("@event", read.EventId),
                    new SQLiteParameter("@chip", read.ChipNumber),
                    new SQLiteParameter("@bib", read.ReadBib),
                    new SQLiteParameter("@sec", read.Seconds - offset),
                    new SQLiteParameter("@milli", read.Milliseconds)
                ]);
                bool different = false;
                using (SQLiteDataReader reader = command.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        different = Convert.ToInt32(reader["location_id"]) != read.LocationId
                            || Kind(Convert.ToInt32(reader["read_status"])) != Kind(read.Status);
                    }
                }
                if (!different) return;
                read.Milliseconds += 1000;
            }
        }

        private static int Kind(int status)
        {
            return status is Constants.Timing.CHIPREAD_STATUS_DNF or Constants.Timing.CHIPREAD_STATUS_DNS ? status : Constants.Timing.CHIPREAD_STATUS_NONE;
        }

        /// <summary>
        /// The bib the way it's saved if the same read was saved with it in other capitals, so it isn't added twice.
        /// </summary>
        private static string SavedBib(ChipRead read, long offset, SQLiteConnection connection)
        {
            if (!Bibs.HasLetters(read.ReadBib)) return read.ReadBib;
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT read_bib FROM chipreads WHERE event_id=@event AND read_chipnumber=@chip " +
                "AND read_bib=@bib COLLATE NOCASE AND read_seconds=@sec AND read_milliseconds=@milli;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", read.EventId),
                new SQLiteParameter("@chip", read.ChipNumber),
                new SQLiteParameter("@bib", read.ReadBib),
                new SQLiteParameter("@sec", read.Seconds - offset),
                new SQLiteParameter("@milli", read.Milliseconds)
            ]);
            return command.ExecuteScalar()?.ToString() ?? read.ReadBib;
        }

        internal static int AddChipRead(ChipRead read, SQLiteConnection connection)
        {
            long offset = SavedTimes.Offset(read.EventId, connection);
            if (read.IsEntered)
            {
                SeparateManualEntry(read, offset, connection);
            }
            string bib = SavedBib(read, offset, connection);
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO chipreads (event_id, read_status, location_id, read_chipnumber, read_seconds, " +
                "read_milliseconds, read_antenna, read_reader, read_box, read_logindex, read_rssi, read_isrewind, read_readertime, " +
                "read_starttime, read_time_seconds, read_time_milliseconds, read_bib, read_type)" +
                " VALUES (@event, @status, @loc, @chip, @sec, @milli, @ant, @reader, @box, @logix, @rssi, @rewind, @readertime, " +
                "@starttime, @timesec, @timemill, @bib, @type);";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", read.EventId),
                new SQLiteParameter("@status", read.Status),
                new SQLiteParameter("@loc", read.LocationId),
                new SQLiteParameter("@chip", read.ChipNumber),
                new SQLiteParameter("@sec", read.Seconds - offset),
                new SQLiteParameter("@milli", read.Milliseconds),
                new SQLiteParameter("@ant", read.Antenna),
                new SQLiteParameter("@reader", read.Reader),
                new SQLiteParameter("@box", read.Box),
                new SQLiteParameter("@logix", read.LogId),
                new SQLiteParameter("@rssi", read.Rssi),
                new SQLiteParameter("@rewind", read.IsRewind),
                new SQLiteParameter("@readertime", read.ReaderTime),
                new SQLiteParameter("@starttime", read.StartTime),
                new SQLiteParameter("@timesec", read.TimeSeconds - offset),
                new SQLiteParameter("@timemill", read.TimeMilliseconds),
                new SQLiteParameter("@bib", bib),
                new SQLiteParameter("@type", read.Type)
            ]);
            command.ExecuteNonQuery();
            command.CommandText = "SELECT read_id FROM chipreads " +
                "WHERE event_id=@event " +
                "AND read_chipnumber=@chip " +
                "AND read_bib=@bib " +
                "AND read_seconds=@sec " +
                "AND read_milliseconds=@milli;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", read.EventId),
                new SQLiteParameter("@chip", read.ChipNumber),
                new SQLiteParameter("@sec", read.Seconds - offset),
                new SQLiteParameter("@milli", read.Milliseconds),
                new SQLiteParameter("@bib", bib)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            int outVal = -1;
            if (reader.Read())
            {
                outVal = Convert.ToInt32(reader["read_id"]);
            }
            reader.Close();
            return outVal;
        }

        internal static void UpdateChipRead(ChipRead read, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE chipreads SET read_status=@status, read_time_seconds=@time, read_time_milliseconds=@mill WHERE read_id=@id;";
            command.Parameters.AddRange(
            [
                    new SQLiteParameter("@status", read.Status),
                    new SQLiteParameter("@id", read.ReadId),
                    new SQLiteParameter("@time", read.TimeSeconds - SavedTimes.Offset(read.EventId, connection)),
                    new SQLiteParameter("@mill", read.TimeMilliseconds)
            ]);
            command.ExecuteNonQuery();
        }

        internal static void SetChipReadStatus(ChipRead read, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE chipreads SET read_status=@status WHERE read_id=@id;";
            command.Parameters.AddRange(
            [
                    new SQLiteParameter("@status", read.Status),
                    new SQLiteParameter("@id", read.ReadId)
            ]);
            command.ExecuteNonQuery();
        }

        internal static void DeleteChipReads(List<ChipRead> reads, SQLiteConnection connection)
        {
            if (reads.Count < 1) return;
            using SQLiteTransaction transaction = connection.BeginTransaction();
            foreach (ChipRead read in reads)
            {
                SQLiteCommand command = connection.CreateCommand();
                command.CommandText = "DELETE FROM chipreads WHERE read_id=@read;";
                command.Parameters.Add(new SQLiteParameter("@read", read.ReadId));
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        internal static List<ChipRead> GetChipReadsSafemode(int eventId, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads WHERE event_id=@event;";
            command.Parameters.Add(new SQLiteParameter("@event", eventId));
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = [];
            long offset = SavedTimes.Offset(eventId, connection);
            while (reader.Read())
            {
                output.Add(new ChipRead(
                    Convert.ToInt32(reader["read_id"]),
                    Convert.ToInt32(reader["event_id"]),
                    Convert.ToInt32(reader["read_status"]),
                    Convert.ToInt32(reader["location_id"]),
                    reader["read_chipnumber"] != DBNull.Value ? reader["read_chipnumber"].ToString()! : Constants.Timing.CHIPREAD_DUMMYCHIP,
                    Convert.ToInt64(reader["read_seconds"]) + offset,
                    Convert.ToInt32(reader["read_milliseconds"]),
                    Convert.ToInt32(reader["read_antenna"]),
                    reader["read_rssi"].ToString()!,
                    Convert.ToInt32(reader["read_isrewind"]),
                    reader["read_reader"].ToString()!,
                    reader["read_box"].ToString()!,
                    reader["read_readertime"].ToString()!,
                    Convert.ToInt32(reader["read_starttime"]),
                    Convert.ToInt32(reader["read_logindex"]),
                    Convert.ToInt64(reader["read_time_seconds"]) + offset,
                    Convert.ToInt32(reader["read_time_milliseconds"]),
                    reader["read_bib"] != DBNull.Value ? reader["read_bib"].ToString()! : Constants.Timing.CHIPREAD_DUMMYBIB,
                    Convert.ToInt32(reader["read_type"]),
                    Constants.Timing.CHIPREAD_DUMMYBIB,
                    "",
                    "",
                    DateTime.MinValue,
                    ""
                    ));
            }
            reader.Close();
            return output;
        }

        internal static List<ChipRead> GetChipReads(Event theEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads c LEFT JOIN bib_chip_assoc b ON (c.read_chipnumber=b.chip AND c.event_id=b.event_id) ";
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = GetChipReadsWorker(reader, theEvent, connection);
            return output;
        }

        internal static List<ChipRead> GetChipReads(int eventId, Event theEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads c LEFT JOIN bib_chip_assoc b ON (c.read_chipnumber=b.chip AND c.event_id=b.event_id) " +
                "WHERE c.event_id=@event;";
            command.Parameters.Add(new SQLiteParameter("@event", eventId));
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = GetChipReadsWorker(reader, theEvent, connection);
            return output;
        }

        internal static List<ChipRead> GetUsefulChipReads(int eventId, Event theEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads c LEFT JOIN bib_chip_assoc b on (c.read_chipnumber=b.chip AND c.event_id=b.event_id) " +
                "WHERE c.event_id=@event AND " +
                "(read_status=@status OR read_status=@used OR read_status=@start OR read_status=@dnf OR read_status=@dns OR read_status=@autoDNF) " +
                "AND c.location_id!=@announcer;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", eventId),
                new SQLiteParameter("@status") { Value = Constants.Timing.CHIPREAD_STATUS_NONE },
                new SQLiteParameter("@used", Constants.Timing.CHIPREAD_STATUS_USED),
                new SQLiteParameter("@start", Constants.Timing.CHIPREAD_STATUS_STARTTIME),
                new SQLiteParameter("@dnf", Constants.Timing.CHIPREAD_STATUS_DNF),
                new SQLiteParameter("@dns", Constants.Timing.CHIPREAD_STATUS_DNS),
                new SQLiteParameter("@announcer", Constants.Timing.LOCATION_ANNOUNCER),
                new SQLiteParameter("@autoDNF", Constants.Timing.CHIPREAD_STATUS_AUTO_DNF)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = GetChipReadsWorker(reader, theEvent, connection);
            return output;
        }

        internal static List<ChipRead> GetAnnouncerChipReads(int eventId, Event theEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads c LEFT JOIN bib_chip_assoc b on (c.read_chipnumber=b.chip AND c.event_id=b.event_id) " +
                "WHERE c.event_id=@event AND " +
                "c.location_id=@announcer AND read_status=@none;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", eventId),
                new SQLiteParameter("@none") { Value = Constants.Timing.CHIPREAD_STATUS_NONE },
                new SQLiteParameter("@announcer", Constants.Timing.LOCATION_ANNOUNCER)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = GetChipReadsWorker(reader, theEvent, connection);
            return output;
        }

        internal static List<ChipRead> GetAnnouncerUsedChipReads(int eventId, Event theEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads c LEFT JOIN bib_chip_assoc b on (c.read_chipnumber=b.chip AND c.event_id=b.event_id) " +
                "WHERE c.event_id=@event AND " +
                "c.location_id=@announcer AND read_status=@used;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", eventId),
                new SQLiteParameter("@announcer", Constants.Timing.LOCATION_ANNOUNCER),
                new SQLiteParameter("@used", Constants.Timing.CHIPREAD_STATUS_ANNOUNCER_USED)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = GetChipReadsWorker(reader, theEvent, connection);
            return output;
        }

        internal static List<ChipRead> GetDnsChipReads(int eventId, Event theEvent, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM chipreads c LEFT JOIN bib_chip_assoc b on (c.read_chipnumber=b.chip AND c.event_id=b.event_id) " +
                "WHERE c.event_id=@event AND " +
                " read_status=@dns;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", eventId),
                new SQLiteParameter("@dns", Constants.Timing.CHIPREAD_STATUS_DNS)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            List<ChipRead> output = GetChipReadsWorker(reader, theEvent, connection);
            return output;
        }

        private static List<ChipRead> GetChipReadsWorker(SQLiteDataReader reader, Event theEvent, SQLiteConnection connection)
        {
            DateTime start = EventDates.Parse(theEvent.Date).AddSeconds(theEvent.StartSeconds).AddMilliseconds(theEvent.StartMilliseconds);
            List<TimingLocation> locations = [];
            locations.AddRange(TimingLocations.GetTimingLocations(theEvent.Identifier, connection));
            if (!theEvent.CommonStartFinish)
            {
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_ANNOUNCER, theEvent.Identifier, "Announcer", 0, 0));
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_START, theEvent.Identifier, "Start", 0, theEvent.StartWindow));
            }
            else
            {
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_ANNOUNCER, theEvent.Identifier, "Announcer", 0, 0));
                locations.Insert(0, new TimingLocation(Constants.Timing.LOCATION_FINISH, theEvent.Identifier, "Start/Finish", theEvent.FinishMaxOccurrences, theEvent.FinishIgnoreWithin));
            }

            Dictionary<int, string> locDict = [];
            foreach (TimingLocation loc in locations)
            {
                locDict[loc.Identifier] = loc.Name;
            }
            List<ChipRead> output = [];
            Dictionary<string, Participant> partDictionary = [];
            // The person in the race is put in last so they win a bib someone removed still holds.
            foreach (Participant p in Participants.GetParticipants(theEvent.Identifier, connection).Where(p => p.Bib.Length > 0).OrderByDescending(p => p.EventSpecific.IsRemoved))
            {
                partDictionary[p.Bib] = p;
            }
            // Reads from every event can be asked for.
            Dictionary<int, long> offsets = [];
            while (reader.Read())
            {
                int locationId = Convert.ToInt32(reader["location_id"]);
                string locationName = locDict.GetValueOrDefault(locationId, "");
                string readBib = reader["read_bib"] != DBNull.Value ? reader["read_bib"].ToString()! : Constants.Timing.CHIPREAD_DUMMYBIB;
                string bib = reader["bib"] != DBNull.Value ? reader["bib"].ToString()! : Constants.Timing.CHIPREAD_DUMMYBIB;
                Participant? part = null;
                if (bib.Length > 0 && bib != Constants.Timing.CHIPREAD_DUMMYBIB && partDictionary.TryGetValue(bib, out Participant? bibPart))
                {
                    part = bibPart;
                }
                else if (readBib.Length > 0 && readBib != Constants.Timing.CHIPREAD_DUMMYBIB && partDictionary.TryGetValue(readBib, out Participant? readBibPart))
                {
                    part = readBibPart;
                }
                int readId = Convert.ToInt32(reader["read_id"]);
                int eventId = Convert.ToInt32(reader["event_id"]);
                if (!offsets.TryGetValue(eventId, out long offset))
                {
                    offset = SavedTimes.Offset(eventId, connection);
                    offsets[eventId] = offset;
                }
                int readStatus = Convert.ToInt32(reader["read_status"]);
                long readSeconds = Convert.ToInt64(reader["read_seconds"]) + offset;
                int readMilliseconds = Convert.ToInt32(reader["read_milliseconds"]);
                int readAntenna = Convert.ToInt32(reader["read_antenna"]);
                int readIsrewind = Convert.ToInt32(reader["read_isrewind"]);
                int readStarttime = Convert.ToInt32(reader["read_starttime"]);
                int readLogindex = Convert.ToInt32(reader["read_logindex"]);
                long readTimeSeconds = Convert.ToInt64(reader["read_time_seconds"]) + offset;
                int readTimeMilliseconds = Convert.ToInt32(reader["read_time_milliseconds"]);
                int readType = Convert.ToInt32(reader["read_type"]);
                output.Add(new ChipRead(
                    readId,
                    eventId,
                    readStatus,
                    locationId,
                    reader["read_chipnumber"] != DBNull.Value ? reader["read_chipnumber"].ToString()! : Constants.Timing.CHIPREAD_DUMMYCHIP,
                    readSeconds,
                    readMilliseconds,
                    readAntenna,
                    reader["read_rssi"].ToString()!,
                    readIsrewind,
                    reader["read_reader"].ToString()!,
                    reader["read_box"].ToString()!,
                    reader["read_readertime"].ToString()!,
                    readStarttime,
                    readLogindex,
                    readTimeSeconds,
                    readTimeMilliseconds,
                    readBib,
                    readType,
                    bib,
                    part == null ? "" : part.FirstName,
                    part == null ? "" : part.LastName,
                    start,
                    locationName
                    ));
            }
            reader.Close();
            return output;
        }

        internal static long UnprocessedReadsExist(int eventId, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(1) FROM chipreads WHERE event_id=@event AND read_status=@status AND location_id!=@announcer;";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@event", eventId),
                new SQLiteParameter("@status") { Value = Constants.Timing.CHIPREAD_STATUS_NONE },
                new SQLiteParameter("@announcer", Constants.Timing.LOCATION_ANNOUNCER)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            reader.Read();
            long output = reader.GetInt64(0);
            reader.Close();
            return output;
        }
    }
}
