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
using System.Linq;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public Participant? AddParticipant(Participant person)
        {
            Participant? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 19");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    output = Participants.AddParticipant(person, connection);
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<Participant> AddParticipants(List<Participant> people)
        {
            List<Participant> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 20");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    output.AddRange(people.Select(person => Participants.AddParticipant(person, connection)));
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveParticipant(int identifier)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 21");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Participants.RemoveParticipant(identifier, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveParticipantEntry(Participant person)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 124");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    Participants.RemoveEventSpecific(person.EventSpecific.Identifier, connection);
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveParticipantEntries(List<Participant> participants)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 22");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (Participant p in participants)
                    {
                        Participants.RemoveEventSpecific(p.EventSpecific.Identifier, connection);
                    }
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void UpdateParticipant(Participant person)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 25");
            dbLock.Enter();
            try
            {
                //person.FormatData();
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    Participants.UpdateParticipant(person, connection);
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void UpdateParticipants(List<Participant> participants)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 26");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (Participant person in participants)
                    {
                        //person.FormatData();
                        Participants.UpdateParticipant(person, connection);
                    }
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<Participant> GetParticipants()
        {
            List<Participant> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 29");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 29");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipants(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<Participant> GetParticipants(int eventId)
        {
            List<Participant> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 131");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 131");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipants(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<Participant> GetParticipants(int eventId, int distanceId)
        {
            List<Participant> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 132");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 132");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipants(eventId, distanceId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Participant? GetParticipantEventSpecific(int eventIdentifier, int eventSpecificId)
        {
            Participant? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 30");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 30");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipantEventSpecific(eventIdentifier, eventSpecificId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Participant? GetParticipantBib(int eventIdentifier, string bib)
        {
            Participant? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 31");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 31");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipantBib(eventIdentifier, bib, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Participant? GetParticipantChip(int eventIdentifier, string chip)
        {
            Participant? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 171");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 171");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipantChip(eventIdentifier, chip, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Participant? GetParticipant(int eventId, int identifier)
        {
            Participant? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 32");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 32");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipant(eventId, identifier, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Participant? GetParticipant(int eventId, Participant unknown)
        {
            Participant? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 33");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 33");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipant(eventId, unknown, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public int GetParticipantId(Participant person)
        {
            int output = -1;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 34");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 34");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetParticipantId(person, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<string> GetDivisions(int eventIdentifier)
        {
            List<string> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 169");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 169");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Participants.GetDivisions(eventIdentifier, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void UpdateDivisionsEnabled() { }
    }
}
