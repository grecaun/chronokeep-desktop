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
        public void AddBibChipAssociation(int eventId, List<BibChipAssociation> assoc)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 77");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                BibChips.AddBibChipAssociation(eventId, assoc, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<BibChipAssociation> GetBibChips()
        {
            List<BibChipAssociation> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 78");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 78");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = BibChips.GetBibChips(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<BibChipAssociation> GetBibChips(int eventId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 79");
            List<BibChipAssociation> output = [];
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 79");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = BibChips.GetBibChips(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveBibChipAssociation(int eventId, string chip)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 80");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                BibChips.RemoveBibChipAssociation(eventId, chip, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        private static void RemoveBibChipAssociationInternal(BibChipAssociation assoc, SQLiteConnection connection)
        {
            BibChips.RemoveBibChipAssociation(assoc.EventId, assoc.Chip, connection);
        }

        public void RemoveBibChipAssociation(BibChipAssociation assoc)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 81");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                BibChips.RemoveBibChipAssociation(assoc.EventId, assoc.Chip, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveBibChipAssociations(List<BibChipAssociation> assocs)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 82");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (BibChipAssociation b in assocs)
                    {
                        RemoveBibChipAssociationInternal(b, connection);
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
    }
}
