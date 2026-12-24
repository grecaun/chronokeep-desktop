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
using Chronokeep.Objects.ChronokeepRemote;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public void AddRemoteReaders(int eventId, List<RemoteReader> readers)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 144");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                RemoteReaders.AddRemoteReaders(eventId, readers, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void DeleteRemoteReaders(int eventId, List<RemoteReader> readers)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 145");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                RemoteReaders.DeleteRemoteReaders(eventId, readers, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void DeleteRemoteReader(int eventId, RemoteReader reader)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 146");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                RemoteReaders.DeleteRemoteReader(eventId, reader, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<RemoteReader> GetRemoteReaders(int eventId)
        {
            List<RemoteReader> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 147");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 147");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = RemoteReaders.GetRemoteReaders(eventId, connection);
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
