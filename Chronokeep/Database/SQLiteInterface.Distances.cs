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
        public int AddDistance(Distance d)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 1");
            int output = -1;
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Distances.AddDistance(d, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<Distance> AddDistances(List<Distance> distances)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 117");
            List<Distance> output = [];
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                foreach (Distance dis in distances)
                {
                    dis.Identifier = Distances.AddDistance(dis, connection);
                    output.Add(dis);
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveDistance(int identifier)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 2");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Distances.RemoveDistance(identifier, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveDistance(Distance d)
        {
            RemoveDistance(d.Identifier);
        }

        public void UpdateDistance(Distance d)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 3");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Distances.UpdateDistance(d, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<Distance> GetDistances()
        {
            List<Distance> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 4");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 4");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Distances.GetDistances(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<Distance> GetDistances(int eventId)
        {
            List<Distance> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 5");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 5");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Distances.GetDistances(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public int GetDistanceId(Distance d)
        {
            int output = -1;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 6");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 6");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Distances.GetDistanceId(d, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Distance? GetDistance(int distanceId)
        {
            Distance? output = null;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 7");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 7");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Distances.GetDistance(distanceId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void SetWaveTimes(int eventId, int wave, long seconds, int milliseconds)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 8");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Distances.SetWaveTimes(eventId, wave, seconds, milliseconds, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
