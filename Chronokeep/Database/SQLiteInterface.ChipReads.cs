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

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public bool UnprocessedReadsExist(int eventId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 58");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 58");
                return false;
            }
            long output;
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.UnprocessedReadsExist(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output != 0;
        }

        public int AddChipRead(ChipRead read)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 83");
            int output = -1;
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    output = ChipReads.AddChipRead(read, connection);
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

        public List<ChipRead> AddChipReads(List<ChipRead> reads)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 84");
            List<ChipRead> output = [];
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (ChipRead read in reads)
                    {
                        read.ReadId = ChipReads.AddChipRead(read, connection);
                        output.Add(read);
                    }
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

        public void UpdateChipRead(ChipRead read)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 85");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    ChipReads.UpdateChipRead(read, connection);
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void UpdateChipReads(List<ChipRead> reads)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 86");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (ChipRead read in reads)
                    {
                        ChipReads.UpdateChipRead(read, connection);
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

        public void SetChipReadStatus(ChipRead read)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 87");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    ChipReads.SetChipReadStatus(read, connection);
                    transaction.Commit();
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void SetChipReadStatuses(List<ChipRead> reads)
        {
            if (reads.Count < 1)
            {
                return;
            }
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 88");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (ChipRead read in reads)
                    {
                        ChipReads.SetChipReadStatus(read, connection);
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

        public void DeleteChipReads(List<ChipRead> reads)
        {
            if (reads.Count < 1) return;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 89");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                ChipReads.DeleteChipReads(reads, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<ChipRead> GetChipReadsSafemode(int eventId)
        {
            List<ChipRead> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 158");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 158");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetChipReadsSafemode(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<ChipRead> GetChipReads()
        {
            Event theEvent = GetCurrentEvent()!;
            List<ChipRead> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 90");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 90");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetChipReads(theEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<ChipRead> GetChipReads(int eventId)
        {
            List<ChipRead> output = [];
            // Use the event asked for, not whichever event is open; saving or importing reads another event.
            if (GetEvent(eventId) is not Event theEvent) return output;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 91");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 91");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetChipReads(eventId, theEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<ChipRead> GetUsefulChipReads(int eventId)
        {
            List<ChipRead> output = [];
            // Use the event asked for, not whichever event is open; saving or importing reads another event.
            if (GetEvent(eventId) is not Event theEvent) return output;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 92");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 92");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetUsefulChipReads(eventId, theEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<ChipRead> GetAnnouncerChipReads(int eventId)
        {
            List<ChipRead> output = [];
            // Use the event asked for, not whichever event is open; saving or importing reads another event.
            if (GetEvent(eventId) is not Event theEvent) return output;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 133");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 133");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetAnnouncerChipReads(eventId, theEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<ChipRead> GetAnnouncerUsedChipReads(int eventId)
        {
            List<ChipRead> output = [];
            // Use the event asked for, not whichever event is open; saving or importing reads another event.
            if (GetEvent(eventId) is not Event theEvent) return output;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 134");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 134");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetAnnouncerUsedChipReads(eventId, theEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<ChipRead> GetDnsChipReads(int eventId)
        {
            List<ChipRead> output = [];
            // Use the event asked for, not whichever event is open; saving or importing reads another event.
            if (GetEvent(eventId) is not Event theEvent) return output;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 136");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 136");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = ChipReads.GetDnsChipReads(eventId, theEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }
    }
}
