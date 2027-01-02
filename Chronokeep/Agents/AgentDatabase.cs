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

using Chronokeep.Constants;
using Chronokeep.Database;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;

namespace Chronokeep.Agents
{
    /// <summary>Something to tell the agent, such as a setting being off or an event that doesn't exist.</summary>
    /// <remarks>The message is sent to the agent. Any other error only says that something went wrong.</remarks>
    internal class AgentException(string message) : ModelContextProtocol.McpException(message) { }

    /// <summary>
    /// Reads the database for AI agents without being able to change it or slow down timing.
    ///
    /// The file is opened read only and copied into memory in one go, so it's held for a moment no matter how much an agent asks
    /// for, and everything an agent sees is from the same point in time. The copy is used until the file changes. Passwords,
    /// API keys and contact details are cleared from the copy before anything reads it.
    /// </summary>
    internal sealed class AgentDatabase(string path) : IDisposable
    {
        // How long to wait for something the program is saving.
        internal static TimeSpan BusyWait { get; set; } = TimeSpan.FromSeconds(5);

        // The settings an agent's copy keeps. Anything added to the settings later is left out unless it's added here.
        private static readonly string[] KeptSettings = [Settings.DATABASE_VERSION, Settings.CURRENT_EVENT, Settings.AI_AGENTS, Settings.AI_CHANGES];

        /// <summary>Takes the place of an event's website link.</summary>
        internal const string LINKED = "linked";

        private SQLiteConnection? copy;
        private (long Length, DateTime Written, uint Changes) copied;
        private readonly Dictionary<int, RaceData> races = [];

        /// <summary>When the copy being used was made.</summary>
        internal DateTime CopiedAt { get; private set; }

        /// <summary>
        /// A copy of the database as it is now. It's only made again when the file has changed.
        /// </summary>
        internal SQLiteConnection Current()
        {
            if (!File.Exists(path))
            {
                throw new AgentException($"There's no Chronokeep database at {path}. Open Chronokeep once to make it.");
            }
            try
            {
                // Looked at before copying, so a change made during the copy is picked up next time.
                (long, DateTime, uint) now = Stamp();
                if (copy != null && copied == now)
                {
                    return copy;
                }
                using SQLiteConnection file = new(new SQLiteConnectionStringBuilder
                {
                    DataSource = path,
                    ReadOnly = true,
                    FailIfMissing = true,
                    ForeignKeys = false,
                    BusyTimeout = (int)BusyWait.TotalMilliseconds,
                    DefaultTimeout = Math.Max(1, (int)BusyWait.TotalSeconds),
                }.ConnectionString);
                file.Open();
                CheckVersion(file);
                CheckAllowed(file);
                SQLiteConnection made = new("Data Source=:memory:;Version=3;Foreign Keys=False");
                try
                {
                    made.Open();
                    Fill(file, made);
                    Clean(made);
                }
                catch
                {
                    made.Dispose();
                    throw;
                }
                copy?.Dispose();
                races.Clear();
                copy = made;
                copied = now;
                CopiedAt = DateTime.Now;
                return made;
            }
            catch (Exception e) when (e is SQLiteException or IOException or UnauthorizedAccessException)
            {
                throw new AgentException($"The database couldn't be read ({e.Message.ReplaceLineEndings(" ").Trim()}). If Chronokeep is saving something, try again in a moment. If it was closed unexpectedly, open it once and try again.");
            }
        }

        /// <summary>The identifier of the event that's open in Chronokeep, or -1.</summary>
        internal int CurrentEvent() =>
            int.TryParse(Database.SQLite.Settings.GetAppSetting(Settings.CURRENT_EVENT, Current())?.Value, out int id) ? id : -1;

        internal List<Event> Events() => Database.SQLite.Events.GetEvents(Current());

        /// <summary>How many rows an event has in a table.</summary>
        internal int Count(string table, int eventId)
        {
            using SQLiteCommand command = new($"SELECT COUNT(*) FROM {table} WHERE event_id=@event;", Current());
            command.Parameters.AddWithValue("@event", eventId);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        /// <summary>Everything about one event.</summary>
        /// <param name="eventId">The event, or null for the one that's open in Chronokeep.</param>
        internal RaceData Race(int? eventId)
        {
            SQLiteConnection connection = Current();
            int id = eventId ?? CurrentEvent();
            if (races.TryGetValue(id, out RaceData? race))
            {
                return race;
            }
            Event? theEvent = id < 0 ? null : Database.SQLite.Events.GetEvent(id, connection);
            if (theEvent == null)
            {
                throw new AgentException(eventId == null
                    ? "No event is open in Chronokeep, so say which one with eventId. list_events has them."
                    : $"There's no event {eventId}. list_events has them.");
            }
            race = new RaceData(theEvent, connection, CopiedAt);
            races[id] = race;
            return race;
        }

        // The size and time alone can miss a change made right after another, so SQLite's own count of changes is used too.
        private (long, DateTime, uint) Stamp()
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] header = new byte[28];
            uint changes = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
                ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(24))
                : 0;
            return (file.Length, File.GetLastWriteTimeUtc(path), changes);
        }

        // A reader can't upgrade a database, and reading another version's tables would give wrong answers.
        private static void CheckVersion(SQLiteConnection file)
        {
            using SQLiteCommand command = new("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='settings';", file);
            int version = Convert.ToInt32(command.ExecuteScalar()) > 0
                && int.TryParse(Database.SQLite.Settings.GetAppSetting(Settings.DATABASE_VERSION, file)?.Value, out int found) ? found : 0;
            if (version < SqLiteInterface.Version)
            {
                throw new AgentException("The database is from an older version of Chronokeep. Open it in this version once to update it.");
            }
            if (version > SqLiteInterface.Version)
            {
                throw new AgentException("The database is from a newer version of Chronokeep than this one.");
            }
        }

        private static void CheckAllowed(SQLiteConnection file)
        {
            if (Database.SQLite.Settings.GetAppSetting(Settings.AI_AGENTS, file)?.Value != Settings.SETTING_TRUE)
            {
                throw new AgentException("Chronokeep isn't letting AI agents read its data. The user can turn on \"Let AI Agents View Events\" on the Settings page in Chronokeep. Don't change it for them.");
            }
        }

        /// <summary>What an agent's told when it isn't allowed to change anything.</summary>
        internal const string CHANGES_OFF = "Nothing was changed, because Chronokeep isn't letting AI agents make changes. The user can turn on \"Let AI Agents Make Changes\" on the Settings page in Chronokeep. Don't change it for them.";

        /// <summary>Checks that the user lets agents make changes. The program that's open checks this too.</summary>
        internal void CheckCanChange()
        {
            if (Database.SQLite.Settings.GetAppSetting(Settings.AI_CHANGES, Current())?.Value != Settings.SETTING_TRUE)
            {
                throw new AgentException(CHANGES_OFF);
            }
        }

        private static void Fill(SQLiteConnection file, SQLiteConnection made)
        {
            DateTime giveUp = DateTime.Now + BusyWait;
            bool finished = true;
            file.BackupDatabase(made, "main", "main", -1, (_, _, _, _, _, remaining, _, retry) =>
            {
                finished = !retry || DateTime.Now < giveUp;
                return finished;
            }, 20);
            if (!finished)
            {
                throw new AgentException("Chronokeep is saving something. Try again in a moment.");
            }
        }

        // Clears everything that isn't needed to check results.
        private static void Clean(SQLiteConnection made)
        {
            using SQLiteTransaction transaction = made.BeginTransaction();
            using SQLiteCommand command = made.CreateCommand();
            // Two people with the same name are only different by their address or birthdate, and one that isn't different
            // from another isn't saved, so their identifier takes the place of their street.
            command.CommandText =
                $"DELETE FROM settings WHERE setting NOT IN ({string.Join(",", KeptSettings.Select(s => $"'{s}'"))});" +
                "DELETE FROM results_api; DELETE FROM sms_subscriptions; DELETE FROM sms_ban_list; DELETE FROM email_ban_list;" +
                "DELETE FROM timing_systems; DELETE FROM remote_readers; DELETE FROM chronoclocks; DELETE FROM alarms;" +
                "UPDATE participants SET participant_street=participant_id, participant_street2='', participant_city='', participant_state=''," +
                " participant_zip='', participant_email='', participant_phone='', participant_mobile='', participant_parent=''," +
                " participant_country='', emergencycontact_name='', emergencycontact_phone='';" +
                "UPDATE eventspecific SET eventspecific_comments='', eventspecific_owes='', eventspecific_other='', eventspecific_apparel=''," +
                " eventspecific_external_id='', eventspecific_registration_date='';" +
                // Only whether it's linked to a website is kept.
                $"UPDATE events SET api_event_id=CASE WHEN api_event_id='' THEN '' ELSE '{LINKED}' END, registration_race_id='', registration_comment_fields='';" +
                // Someone who asked to be anonymous isn't named in results, so an agent doesn't see their name either.
                "UPDATE participants SET participant_first='', participant_last='' WHERE participant_id IN" +
                " (SELECT participant_id FROM eventspecific WHERE eventspecific_anonymous!=0);";
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        public void Dispose()
        {
            copy?.Dispose();
            copy = null;
            races.Clear();
        }
    }
}
