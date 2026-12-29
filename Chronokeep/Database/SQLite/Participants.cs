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

namespace Chronokeep.Database.SQLite
{
    internal static class Participants
    {
        /// <summary>
        /// Adds someone's entry in an event. Two people can't be saved with the same name, address, and birthdate, so someone
        /// already saved, such as for another event, has their other details updated.
        /// </summary>
        internal static Participant AddParticipant(Participant person, SQLiteConnection connection)
        {
            person.Identifier = GetParticipantId(person, connection);
            if (person.Identifier > 0)
            {
                KeepUnlessGiven(person, connection);
                SavePerson(person, connection);
            }
            else
            {
                InsertPerson(person, connection);
            }
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "INSERT INTO eventspecific " +
                "(" +
                "participant_id, " +
                "event_id, " +
                "distance_id, " +
                "eventspecific_bib, " +
                "eventspecific_checkedin, " +
                "eventspecific_comments, " +
                "eventspecific_owes, " +
                "eventspecific_other, " +
                "eventspecific_age_group_name, " +
                "eventspecific_age_group_id, " +
                "eventspecific_anonymous, " +
                "eventspecific_apparel, " +
                "eventspecific_division, " +
                "eventspecific_version, " +
                "eventspecific_uploaded_version, " +
                "eventspecific_registration_date, " +
                "eventspecific_external_id, " +
                "eventspecific_removed" +
                ") " +
                "VALUES " +
                "(" +
                "@participant," +
                "@event," +
                "@distance," +
                "@bib," +
                "@checkedin," +
                "@comments," +
                "@owes," +
                "@other," +
                "@ageGroupName," +
                "@ageGroupId," +
                "@anon," +
                "@apparel," +
                "@division, " +
                "@version, " +
                "@uploaded, " +
                "@registrationDate, " +
                "@externalId, " +
                "@removed" +
                ")";
            command.Parameters.AddRange([
                new SQLiteParameter("@participant", person.Identifier),
                new SQLiteParameter("@event", person.EventSpecific.EventIdentifier),
                new SQLiteParameter("@distance", person.EventSpecific.DistanceIdentifier),
                new SQLiteParameter("@bib", person.EventSpecific.Bib),
                new SQLiteParameter("@checkedin", person.EventSpecific.CheckedIn),
                new SQLiteParameter("@comments", person.EventSpecific.Comments),
                new SQLiteParameter("@owes", person.EventSpecific.Owes),
                new SQLiteParameter("@other", person.EventSpecific.Other),
                new SQLiteParameter("@ageGroupName", person.EventSpecific.AgeGroupName),
                new SQLiteParameter("@ageGroupId", person.EventSpecific.AgeGroupId),
                new SQLiteParameter("@anon", person.EventSpecific.Anonymous ? 1 : 0),
                new SQLiteParameter("@apparel", person.EventSpecific.Apparel),
                new SQLiteParameter("@division", person.EventSpecific.Division),
                new SQLiteParameter("@version", person.EventSpecific.Version),
                new SQLiteParameter("@uploaded", person.EventSpecific.UploadedVersion),
                new SQLiteParameter("@registrationDate", person.EventSpecific.RegistrationDate),
                new SQLiteParameter("@externalId", person.EventSpecific.ExternalId),
                new SQLiteParameter("@removed", person.EventSpecific.Removed)
            ]);
            command.ExecuteNonQuery();
            long outVal = connection.LastInsertRowId;
            person.EventSpecific.Identifier = (int)outVal;
            return person;
        }

        private static void InsertPerson(Participant person, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "INSERT INTO participants " +
                "(" +
                "participant_first, " +
                "participant_last, " +
                "participant_street, " +
                "participant_city, " +
                "participant_state, " +
                "participant_zip, " +
                "participant_birthday, " +
                "participant_email, " +
                "participant_phone, " +
                "participant_mobile, " +
                "participant_parent, " +
                "participant_country, " +
                "participant_street2, " +
                "participant_gender, " +
                "emergencycontact_name, " +
                "emergencycontact_phone" +
                ")" +
                " VALUES " +
                "(" +
                "@first," +
                "@last," +
                "@street," +
                "@city," +
                "@state," +
                "@zip," +
                "@birthdate," +
                "@email," +
                "@phone," +
                "@mobile," +
                "@parent," +
                "@country," +
                "@street2," +
                "@gender," +
                "@ecname," +
                "@ecphone" +
                "); SELECT participant_id FROM participants WHERE participant_first=@first " +
                "AND participant_last=@last AND participant_street=@street AND participant_city=@city AND " +
                "participant_state=@state AND participant_zip=@zip;";
            command.Parameters.AddRange([
                new SQLiteParameter("@first", person.FirstName),
                new SQLiteParameter("@last", person.LastName),
                new SQLiteParameter("@street", person.Street),
                new SQLiteParameter("@city", person.City),
                new SQLiteParameter("@state", person.State),
                new SQLiteParameter("@zip", person.Zip),
                new SQLiteParameter("@birthdate", person.Birthdate),
                new SQLiteParameter("@email", person.Email),
                new SQLiteParameter("@phone", person.Phone),
                new SQLiteParameter("@mobile", person.Mobile),
                new SQLiteParameter("@parent", person.Parent),
                new SQLiteParameter("@country", person.Country),
                new SQLiteParameter("@street2", person.Street2),
                new SQLiteParameter("@ecname", person.EcName),
                new SQLiteParameter("@ecphone", person.EcPhone),
                new SQLiteParameter("@gender", person.Gender) ]);
            command.ExecuteNonQuery();
            person.Identifier = GetParticipantId(person, connection);
        }

        /// <summary>
        /// Marks someone's other entries in the event as edited when their details were changed here. The entries share those
        /// details, so downloading one that isn't marked would put the old ones back. Call this before saving the new details.
        /// </summary>
        private static void MarkOtherEntries(Participant person, SQLiteConnection connection)
        {
            if (!person.EventSpecific.WasEdited) return;
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE eventspecific SET eventspecific_version=eventspecific_version+1 " +
                "WHERE participant_id=@participant AND event_id=@event AND eventspecific_id<>@eventspecific " +
                "AND EXISTS (SELECT 1 FROM participants WHERE participant_id=@participant AND (" +
                "COALESCE(participant_city, '')<>@city OR " +
                "COALESCE(participant_state, '')<>@state OR " +
                "COALESCE(participant_country, '')<>@country OR " +
                "COALESCE(participant_street2, '')<>@street2 OR " +
                "COALESCE(participant_email, '')<>@email OR " +
                "COALESCE(participant_phone, '')<>@phone OR " +
                "COALESCE(participant_mobile, '')<>@mobile OR " +
                "COALESCE(participant_parent, '')<>@parent OR " +
                "COALESCE(participant_gender, '')<>@gender OR " +
                "emergencycontact_name<>@ecname OR " +
                "COALESCE(emergencycontact_phone, '')<>@ecphone));";
            command.Parameters.AddRange([
                new SQLiteParameter("@participant", person.Identifier),
                new SQLiteParameter("@event", person.EventSpecific.EventIdentifier),
                new SQLiteParameter("@eventspecific", person.EventSpecific.Identifier),
                new SQLiteParameter("@city", person.City),
                new SQLiteParameter("@state", person.State),
                new SQLiteParameter("@country", person.Country),
                new SQLiteParameter("@street2", person.Street2),
                new SQLiteParameter("@email", person.Email),
                new SQLiteParameter("@phone", person.Phone),
                new SQLiteParameter("@mobile", person.Mobile),
                new SQLiteParameter("@parent", person.Parent),
                new SQLiteParameter("@gender", person.Gender),
                new SQLiteParameter("@ecname", person.EcName),
                new SQLiteParameter("@ecphone", person.EcPhone) ]);
            command.ExecuteNonQuery();
        }

        /// <summary>Saves everything about a person that isn't about one event. They need to have an id.</summary>
        private static void SavePerson(Participant person, SQLiteConnection connection)
        {
            MarkOtherEntries(person, connection);
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "UPDATE participants SET " +
                "participant_first=@first, " +
                "participant_last=@last, " +
                "participant_street=@street, " +
                "participant_city=@city, " +
                "participant_state=@state, " +
                "participant_zip=@zip, " +
                "participant_birthday=@birthdate, " +
                "emergencycontact_name=@ecname, " +
                "emergencycontact_phone=@ecphone, " +
                "participant_email=@email, " +
                "participant_phone=@phone, " +
                "participant_mobile=@mobile, " +
                "participant_parent=@parent, " +
                "participant_country=@country, " +
                "participant_street2=@street2, " +
                "participant_gender=@gender " +
                "WHERE participant_id=@participantid";
            command.Parameters.AddRange([
                    new SQLiteParameter("@first", person.FirstName),
                    new SQLiteParameter("@last", person.LastName),
                    new SQLiteParameter("@street", person.Street),
                    new SQLiteParameter("@city", person.City),
                    new SQLiteParameter("@state", person.State),
                    new SQLiteParameter("@zip", person.Zip),
                    new SQLiteParameter("@birthdate", person.Birthdate),
                    new SQLiteParameter("@ecname", person.EcName),
                    new SQLiteParameter("@ecphone", person.EcPhone),
                    new SQLiteParameter("@email", person.Email),
                    new SQLiteParameter("@participantid", person.Identifier),
                    new SQLiteParameter("@phone", person.Phone),
                    new SQLiteParameter("@mobile", person.Mobile),
                    new SQLiteParameter("@parent", person.Parent),
                    new SQLiteParameter("@country", person.Country),
                    new SQLiteParameter("@street2", person.Street2),
                    new SQLiteParameter("@gender", person.Gender) ]);
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Gives someone who's already saved the details they had for anything that's blank now, so adding them again, or
        /// changing another entry to match them, doesn't lose any.
        /// </summary>
        private static void KeepUnlessGiven(Participant person, SQLiteConnection connection)
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM participants WHERE participant_id=@participant;";
            command.Parameters.Add(new SQLiteParameter("@participant", person.Identifier));
            using SQLiteDataReader reader = command.ExecuteReader();
            if (!reader.Read()) return;
            person.FillBlanks(new Participant(
                person.Identifier,
                person.FirstName,
                person.LastName,
                person.Street,
                reader["participant_city"].ToString()!,
                reader["participant_state"].ToString()!,
                person.Zip,
                person.Birthdate,
                null,
                reader["participant_email"].ToString()!,
                reader["participant_phone"].ToString()!,
                reader["participant_mobile"].ToString()!,
                reader["participant_parent"].ToString()!,
                reader["participant_country"].ToString()!,
                reader["participant_street2"].ToString()!,
                reader["participant_gender"].ToString()!,
                reader["emergencycontact_name"].ToString()!,
                reader["emergencycontact_phone"].ToString()!
                ));
        }

        internal static void RemoveParticipant(int identifier, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM time_results WHERE eventspecific_id IN (SELECT eventspecific_id FROM eventspecific WHERE participant_id=@0); DELETE FROM eventspecific WHERE participant_id=@0; DELETE FROM participants WHERE participant_id=@0";
            command.Parameters.AddRange([
                    new SQLiteParameter("@0", identifier) ]);
            command.ExecuteNonQuery();
        }

        /// <summary>Deletes one event entry and its results. The person and their entries in other events are kept.</summary>
        internal static void RemoveEventSpecific(int eventSpecificId, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM time_results WHERE eventspecific_id=@0; DELETE FROM eventspecific WHERE eventspecific_id=@0;";
            command.Parameters.AddRange([
                    new SQLiteParameter("@0", eventSpecificId) ]);
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Checks if somebody already has another entry with the same distance and bib (or no bib). There can only be one, so
        /// saving a second would delete it.
        /// </summary>
        private static bool HasSameEntry(int participantId, Participant person, SQLiteConnection connection)
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM eventspecific WHERE participant_id=@participant AND event_id=@event " +
                "AND distance_id=@distance AND eventspecific_bib=@bib COLLATE NOCASE AND eventspecific_id<>@eventspecific;";
            command.Parameters.AddRange([
                new SQLiteParameter("@participant", participantId),
                new SQLiteParameter("@event", person.EventSpecific.EventIdentifier),
                new SQLiteParameter("@distance", person.EventSpecific.DistanceIdentifier),
                new SQLiteParameter("@bib", person.EventSpecific.Bib),
                new SQLiteParameter("@eventspecific", person.EventSpecific.Identifier) ]);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        /// <summary>
        /// Puts back what's saved for everything that makes an entry different from others. The rest is still changed.
        /// </summary>
        private static void KeepSavedDetails(Participant person, SQLiteConnection connection)
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM eventspecific s JOIN participants p ON p.participant_id=s.participant_id " +
                "LEFT JOIN distances d ON d.distance_id=s.distance_id WHERE s.eventspecific_id=@eventspecific;";
            command.Parameters.Add(new SQLiteParameter("@eventspecific", person.EventSpecific.Identifier));
            using SQLiteDataReader reader = command.ExecuteReader();
            if (!reader.Read()) return;
            Log.E("SQLite.Participants", "Somebody already has an entry with the same details, distance, and bib, so those weren't changed.");
            person.Identifier = Convert.ToInt32(reader["participant_id"]);
            person.SetIdentity(
                reader["participant_first"].ToString()!,
                reader["participant_last"].ToString()!,
                reader["participant_street"].ToString()!,
                reader["participant_zip"].ToString()!,
                reader["participant_birthday"].ToString()!);
            person.EventSpecific.DistanceIdentifier = Convert.ToInt32(reader["distance_id"]);
            person.EventSpecific.DistanceName = reader["distance_name"].ToString()!;
            person.EventSpecific.Bib = reader["eventspecific_bib"].ToString()!;
            person.EventSpecific.AgeGroupId = Convert.ToInt32(reader["eventspecific_age_group_id"]);
            person.EventSpecific.AgeGroupName = reader["eventspecific_age_group_name"].ToString()!;
        }

        /// <summary>
        /// Two people can't be saved with the same name, address, and birthdate, so entries with the same ones share a person.
        /// Sets which person an entry belongs to before its details are saved, so that a change to the details is neither
        /// refused because somebody already has them nor made to someone else in the event.
        /// </summary>
        private static void UsePersonWithDetails(Participant person, SQLiteConnection connection)
        {
            int known = GetParticipantId(person, connection);
            if (known > 0 && HasSameEntry(known, person, connection))
            {
                KeepSavedDetails(person, connection);
                return;
            }
            if (known == person.Identifier && known > 0) return;
            // Somebody already has these details, so it's their entry.
            if (known > 0)
            {
                person.Identifier = known;
                KeepUnlessGiven(person, connection);
                return;
            }
            if (person.Identifier > 0)
            {
                using SQLiteCommand shared = connection.CreateCommand();
                shared.CommandText = "SELECT COUNT(*) FROM eventspecific WHERE participant_id=@participant AND event_id=@event AND eventspecific_id<>@eventspecific;";
                shared.Parameters.AddRange([
                    new SQLiteParameter("@participant", person.Identifier),
                    new SQLiteParameter("@event", person.EventSpecific.EventIdentifier),
                    new SQLiteParameter("@eventspecific", person.EventSpecific.Identifier) ]);
                if (Convert.ToInt32(shared.ExecuteScalar()) < 1) return;
            }
            // Only what makes a person different is needed here. The rest is saved with the update.
            using SQLiteCommand add = connection.CreateCommand();
            add.CommandText = "INSERT INTO participants (participant_first, participant_last, participant_street, participant_zip, participant_birthday) " +
                "VALUES (@first, @last, @street, @zip, @birthdate);";
            add.Parameters.AddRange([
                new SQLiteParameter("@first", person.FirstName),
                new SQLiteParameter("@last", person.LastName),
                new SQLiteParameter("@street", person.Street),
                new SQLiteParameter("@zip", person.Zip),
                new SQLiteParameter("@birthdate", person.Birthdate) ]);
            add.ExecuteNonQuery();
            person.Identifier = (int)connection.LastInsertRowId;
        }

        internal static void UpdateParticipant(Participant person, SQLiteConnection connection)
        {
            UsePersonWithDetails(person, connection);
            SavePerson(person, connection);
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "UPDATE eventspecific SET " +
                "participant_id=@participantid, " +
                "distance_id=@distanceId, " +
                "eventspecific_bib=@bib, " +
                "eventspecific_checkedin=@checkedin, " +
                "eventspecific_owes=@owes, " +
                "eventspecific_other=@other, " +
                "eventspecific_comments=@comments, " +
                "eventspecific_status=@status, " +
                "eventspecific_age_group_name=@ageGroupName, " +
                "eventspecific_age_group_id=@ageGroupId, " +
                "eventspecific_anonymous=@anon, " +
                "eventspecific_apparel=@apparel, " +
                "eventspecific_division=@division, " +
                "eventspecific_version=@version, " +
                "eventspecific_uploaded_version=@uploaded, " +
                "eventspecific_registration_date=@registrationDate, " +
                "eventspecific_external_id=@externalId, " +
                "eventspecific_removed=@removed " +
                "WHERE eventspecific_id=@eventspecid";
            command.Parameters.AddRange([
                    new SQLiteParameter("@participantid", person.Identifier),
                    new SQLiteParameter("@distanceId", person.EventSpecific.DistanceIdentifier),
                    new SQLiteParameter("@bib", person.EventSpecific.Bib),
                    new SQLiteParameter("@checkedin", person.EventSpecific.CheckedIn),
                    new SQLiteParameter("@eventspecid", person.EventSpecific.Identifier),
                    new SQLiteParameter("@owes", person.EventSpecific.Owes),
                    new SQLiteParameter("@other", person.EventSpecific.Other),
                    new SQLiteParameter("@comments", person.EventSpecific.Comments),
                    new SQLiteParameter("@status", person.EventSpecific.Status),
                    new SQLiteParameter("@ageGroupName", person.EventSpecific.AgeGroupName),
                    new SQLiteParameter("@ageGroupId", person.EventSpecific.AgeGroupId),
                    new SQLiteParameter("@anon", person.EventSpecific.Anonymous ? 1 : 0),
                    new SQLiteParameter("@apparel", person.EventSpecific.Apparel),
                    new SQLiteParameter("@division", person.EventSpecific.Division),
                    new SQLiteParameter("@version", person.EventSpecific.Version),
                    new SQLiteParameter("@uploaded", person.EventSpecific.UploadedVersion),
                    new SQLiteParameter("@registrationDate", person.EventSpecific.RegistrationDate),
                    new SQLiteParameter("@externalId", person.EventSpecific.ExternalId),
                    new SQLiteParameter("@removed", person.EventSpecific.Removed)
                ]);
            command.ExecuteNonQuery();
        }

        internal static void V44UpdateParticipant(Participant person, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "UPDATE participants SET " +
                "participant_first=@first, " +
                "participant_last=@last, " +
                "participant_street=@street, " +
                "participant_city=@city, " +
                "participant_state=@state, " +
                "participant_zip=@zip, " +
                "participant_birthday=@birthdate, " +
                "emergencycontact_name=@ecname, " +
                "emergencycontact_phone=@ecphone, " +
                "participant_email=@email, " +
                "participant_mobile=@mobile, " +
                "participant_parent=@parent, " +
                "participant_country=@country, " +
                "participant_street2=@street2, " +
                "participant_gender=@gender " +
                "WHERE participant_id=@participantid";
            command.Parameters.AddRange([
                    new SQLiteParameter("@first", person.FirstName),
                    new SQLiteParameter("@last", person.LastName),
                    new SQLiteParameter("@street", person.Street),
                    new SQLiteParameter("@city", person.City),
                    new SQLiteParameter("@state", person.State),
                    new SQLiteParameter("@zip", person.Zip),
                    new SQLiteParameter("@birthdate", person.Birthdate),
                    new SQLiteParameter("@ecname", person.EcName),
                    new SQLiteParameter("@ecphone", person.EcPhone),
                    new SQLiteParameter("@email", person.Email),
                    new SQLiteParameter("@participantid", person.Identifier),
                    new SQLiteParameter("@mobile", person.Mobile),
                    new SQLiteParameter("@parent", person.Parent),
                    new SQLiteParameter("@country", person.Country),
                    new SQLiteParameter("@street2", person.Street2),
                    new SQLiteParameter("@gender", person.Gender) ]);
            command.ExecuteNonQuery();
            command = connection.CreateCommand();
            command.CommandType = System.Data.CommandType.Text;
            command.CommandText = "UPDATE eventspecific SET " +
                "distance_id=@distanceId, " +
                "eventspecific_bib=@bib, " +
                "eventspecific_checkedin=@checkedin, " +
                "eventspecific_owes=@owes, " +
                "eventspecific_other=@other, " +
                "eventspecific_comments=@comments, " +
                "eventspecific_status=@status, " +
                "eventspecific_age_group_name=@ageGroupName, " +
                "eventspecific_age_group_id=@ageGroupId " +
                "WHERE eventspecific_id=@eventspecid";
            command.Parameters.AddRange([
                    new SQLiteParameter("@distanceId", person.EventSpecific.DistanceIdentifier),
                    new SQLiteParameter("@bib", person.EventSpecific.Bib),
                    new SQLiteParameter("@checkedin", person.EventSpecific.CheckedIn),
                    new SQLiteParameter("@eventspecid", person.EventSpecific.Identifier),
                    new SQLiteParameter("@owes", person.EventSpecific.Owes),
                    new SQLiteParameter("@other", person.EventSpecific.Other),
                    new SQLiteParameter("@comments", person.EventSpecific.Comments),
                    new SQLiteParameter("@status", person.EventSpecific.Status),
                    new SQLiteParameter("@ageGroupName", person.EventSpecific.AgeGroupName),
                    new SQLiteParameter("@ageGroupId", person.EventSpecific.AgeGroupId),
                ]);
            command.ExecuteNonQuery();
        }

        internal static List<Participant> GetParticipants(SQLiteConnection connection)
        {
            Log.D("SQLite.Participants", "Getting all participants for all events.");
            return GetParticipantsWorker("SELECT MAX(s.eventspecific_id) AS max_id, * FROM participants p " +
                "JOIN eventspecific s ON p.participant_id = s.participant_id " +
                "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE AND c.event_id=s.event_id " +
                "JOIN distances d ON s.distance_id = d.distance_id " +
                "GROUP BY s.eventspecific_id " +
                "ORDER BY p.participant_last ASC, p.participant_first ASC;",
                -1, -1, connection);
        }

        internal static List<Participant> GetParticipants(int eventId, SQLiteConnection connection)
        {
            Log.D("SQLite.Participants", $"Getting all participants for event with id of {eventId}");
            return GetParticipantsWorker("SELECT MAX(s.eventspecific_id) AS max_id, * FROM participants p " +
                "JOIN eventspecific s ON p.participant_id = s.participant_id " +
                "JOIN distances d ON s.distance_id = d.distance_id " +
                "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE AND c.event_id=s.event_id " +
                "WHERE s.event_id=@event " +
                "GROUP BY s.eventspecific_id " +
                "ORDER BY p.participant_last ASC, p.participant_first ASC;",
                eventId, -1, connection);
        }

        internal static List<Participant> GetParticipants(int eventId, int distanceId, SQLiteConnection connection)
        {
            Log.D("SQLite.Participants", $"Getting all participants for event with id of {eventId}");
            return GetParticipantsWorker("SELECT MAX(s.eventspecific_id) AS max_id, * FROM participants p " +
                "JOIN eventspecific s ON p.participant_id = s.participant_id " +
                "JOIN distances d ON s.distance_id = d.distance_id " +
                "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE AND c.event_id=s.event_id " +
                "WHERE s.event_id=@event AND d.distance_id=@distance " +
                "GROUP BY s.eventspecific_id " +
                "ORDER BY p.participant_last ASC, p.participant_first ASC;",
                eventId, distanceId, connection);
        }

        private static List<Participant> GetParticipantsWorker(string query, int eventId, int distanceId, SQLiteConnection connection)
        {
            List<Participant> output = [];
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = query;
            if (eventId != -1)
            {
                command.Parameters.Add(new SQLiteParameter("@event", eventId));
            }
            if (distanceId != -1)
            {
                command.Parameters.Add(new SQLiteParameter("@distance", distanceId));
            }
            SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(new Participant(
                    Convert.ToInt32(reader["participant_id"]),
                    reader["participant_first"].ToString()!,
                    reader["participant_last"].ToString()!,
                    reader["participant_street"].ToString()!,
                    reader["participant_city"].ToString()!,
                    reader["participant_state"].ToString()!,
                    reader["participant_zip"].ToString()!,
                    reader["participant_birthday"].ToString()!,
                    ReadEventSpecific(reader),
                    reader["participant_email"].ToString()!,
                    reader["participant_phone"].ToString()!,
                    reader["participant_mobile"].ToString()!,
                    reader["participant_parent"].ToString()!,
                    reader["participant_country"].ToString()!,
                    reader["participant_street2"].ToString()!,
                    reader["participant_gender"].ToString()!,
                    reader["emergencycontact_name"].ToString()!,
                    reader["emergencycontact_phone"].ToString()!
                    ));
            }
            reader.Close();
            return output;
        }

        private static EventSpecific ReadEventSpecific(SQLiteDataReader reader) =>
            new(
                Convert.ToInt32(reader["eventspecific_id"]),
                Convert.ToInt32(reader["event_id"]),
                Convert.ToInt32(reader["distance_id"]),
                reader["distance_name"].ToString()!,
                reader["eventspecific_bib"].ToString()!,
                Convert.ToInt32(reader["eventspecific_checkedin"]),
                reader["eventspecific_comments"].ToString()!,
                reader["eventspecific_owes"].ToString()!,
                reader["eventspecific_other"].ToString()!,
                Convert.ToInt32(reader["eventspecific_status"]),
                reader["eventspecific_age_group_name"].ToString()!,
                Convert.ToInt32(reader["eventspecific_age_group_id"]),
                Convert.ToInt16(reader["eventspecific_anonymous"]) != 0,
                reader["eventspecific_apparel"] != DBNull.Value ? reader["eventspecific_apparel"].ToString()! : "",
                reader["eventspecific_division"] != DBNull.Value ? reader["eventspecific_division"].ToString()! : "",
                Convert.ToInt32(reader["eventspecific_version"]),
                Convert.ToInt32(reader["eventspecific_uploaded_version"])
                )
            {
                RegistrationDate = reader["eventspecific_registration_date"].ToString()!,
                ExternalId = reader["eventspecific_external_id"].ToString()!,
                Removed = reader["eventspecific_removed"].ToString()!,
            };

        private static Participant? GetParticipantWorker(SQLiteDataReader reader)
        {
            if (reader.Read())
            {
                return new Participant(
                    Convert.ToInt32(reader["participant_id"]),
                    reader["participant_first"].ToString()!,
                    reader["participant_last"].ToString()!,
                    reader["participant_street"].ToString()!,
                    reader["participant_city"].ToString()!,
                    reader["participant_state"].ToString()!,
                    reader["participant_zip"].ToString()!,
                    reader["participant_birthday"].ToString()!,
                    ReadEventSpecific(reader),
                    reader["participant_email"].ToString()!,
                    reader["participant_phone"].ToString()!,
                    reader["participant_mobile"].ToString()!,
                    reader["participant_parent"].ToString()!,
                    reader["participant_country"].ToString()!,
                    reader["participant_street2"].ToString()!,
                    reader["participant_gender"].ToString()!,
                    reader["emergencycontact_name"].ToString()!,
                    reader["emergencycontact_phone"].ToString()!
                    );
            }
            return null;
        }

        internal static Participant? GetParticipantEventSpecific(int eventIdentifier, int eventSpecificId, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM participants AS p " +
                "JOIN eventspecific AS s ON p.participant_id=s.participant_id " +
                "JOIN distances AS d ON s.distance_id=d.distance_id " +
                "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE " +
                "WHERE s.event_id=@eventid " +
                "AND s.eventspecific_id=@eventSpecId";
            command.Parameters.Add(new SQLiteParameter("@eventid", eventIdentifier));
            command.Parameters.Add(new SQLiteParameter("@eventSpecId", eventSpecificId));
            SQLiteDataReader reader = command.ExecuteReader();
            Participant? output = GetParticipantWorker(reader);
            reader.Close();
            return output;
        }

        internal static Participant? GetParticipantBib(int eventIdentifier, string bib, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM participants AS p " +
                "JOIN eventspecific AS s ON p.participant_id=s.participant_id " +
                "JOIN distances AS d ON s.distance_id=d.distance_id " +
                "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE " +
                "WHERE s.event_id=@eventid " +
                "AND s.eventspecific_bib=@bib COLLATE NOCASE";
            command.Parameters.Add(new SQLiteParameter("@eventid", eventIdentifier));
            command.Parameters.Add(new SQLiteParameter("@bib", bib));
            SQLiteDataReader reader = command.ExecuteReader();
            Participant? output = GetParticipantWorker(reader);
            reader.Close();
            return output;
        }

        internal static Participant? GetParticipantChip(int eventIdentifier, string chip, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM participants AS p, eventspecific AS s, distances AS d, " +
                    "bib_chip_assoc as b WHERE p.participant_id=s.participant_id AND s.event_id=@eventid " +
                    "AND d.distance_id=s.distance_id AND " +
                    "s.eventspecific_bib=b.bib COLLATE NOCASE AND b.chip=@chip AND b.event_id=s.event_id;";
            command.Parameters.AddRange([
                new SQLiteParameter("@eventid", eventIdentifier),
                new SQLiteParameter("@chip", chip)
                ]);
            SQLiteDataReader reader = command.ExecuteReader();
            Participant? output = GetParticipantWorker(reader);
            reader.Close();
            return output;
        }

        internal static Participant? GetParticipant(int eventId, int identifier, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM participants AS p " +
                "JOIN eventspecific AS s ON p.participant_id=s.participant_id " +
                "JOIN distances AS d ON s.distance_id=d.distance_id " +
                "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE " +
                "WHERE s.event_id=@eventid AND p.participant_id=@partId";
            command.Parameters.Add(new SQLiteParameter("@eventid", eventId));
            command.Parameters.Add(new SQLiteParameter("@partId", identifier));
            SQLiteDataReader reader = command.ExecuteReader();
            Participant? output = GetParticipantWorker(reader);
            reader.Close();
            return output;
        }

        internal static Participant? GetParticipant(int eventId, Participant unknown, SQLiteConnection connection)
        {
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM participants AS p " +
                    "JOIN eventspecific AS s ON p.participant_id=s.participant_id " +
                    "JOIN distances AS d ON s.distance_id=d.distance_id " +
                    "LEFT JOIN bib_chip_assoc c ON c.bib = s.eventspecific_bib COLLATE NOCASE " +
                    "WHERE s.event_id=@eventid " +
                    "AND p.participant_first=@first AND p.participant_last=@last AND p.participant_street=@street " +
                    "AND p.participant_city=@city AND p.participant_state=@state AND p.participant_zip=@zip " +
                    "AND p.participant_birthday=@birthday";
            command.Parameters.AddRange([
                    new SQLiteParameter("@eventid", eventId),
                    new SQLiteParameter("@first", unknown.FirstName),
                    new SQLiteParameter("@last", unknown.LastName),
                    new SQLiteParameter("@street", unknown.Street),
                    new SQLiteParameter("@city", unknown.City),
                    new SQLiteParameter("@state", unknown.State),
                    new SQLiteParameter("@zip", unknown.Zip),
                    new SQLiteParameter("@birthday", unknown.Birthdate)
                ]);
            SQLiteDataReader reader = command.ExecuteReader();
            Participant? output = GetParticipantWorker(reader);
            reader.Close();
            return output;
        }

        internal static int GetParticipantId(Participant person, SQLiteConnection connection)
        {
            int output = -1;
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT participant_id FROM participants WHERE participant_first=@first AND " +
                "participant_last=@last AND participant_street=@street AND " +
                "participant_zip=@zip AND participant_birthday=@birthday";
            command.Parameters.AddRange(
            [
                new SQLiteParameter("@first", person.FirstName),
                new SQLiteParameter("@last", person.LastName),
                new SQLiteParameter("@street", person.Street),
                new SQLiteParameter("@zip", person.Zip),
                new SQLiteParameter("@birthday", person.Birthdate)
            ]);
            SQLiteDataReader reader = command.ExecuteReader();
            if (reader.Read())
            {
                try
                {
                    output = Convert.ToInt32(reader["participant_id"]);
                }
                catch
                {
                    output = -1;
                }
            }
            reader.Close();
            return output;
        }

        internal static List<string> GetDivisions(int eventIdentifier, SQLiteConnection connection)
        {
            List<string> output = [];
            SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT eventspecific_division FROM eventspecific AS e WHERE e.event_id=@eventID;";
            command.Parameters.AddRange([
                new SQLiteParameter("@eventID", eventIdentifier)
                ]);
            SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                output.Add(reader["eventspecific_division"].ToString()!);
            }
            reader.Close();
            return output;
        }

    }
}
