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
        public int AddTimingLocation(TimingLocation tl)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 35");
            int output = -1;
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = TimingLocations.AddTimingLocation(tl, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        
        public List<TimingLocation> AddTimingLocations(List<TimingLocation> locations)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 118");
            List<TimingLocation> output = [];
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                foreach (TimingLocation tl in locations)
                {
                    tl.Identifier = TimingLocations.AddTimingLocation(tl, connection);
                    output.Add(tl);
                }
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveTimingLocation(TimingLocation tl)
        {
            RemoveTimingLocation(tl.Identifier);
        }

        public void RemoveTimingLocation(int identifier)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 36");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                TimingLocations.RemoveTimingLocation(identifier, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void UpdateTimingLocation(TimingLocation tl)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 37");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                TimingLocations.UpdateTimingLocation(tl, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<TimingLocation> GetTimingLocations(int eventId)
        {
            List<TimingLocation> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 38");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 38");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = TimingLocations.GetTimingLocations(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public int GetTimingLocationId(TimingLocation tl)
        {
            int output = -1;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 39");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 39");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = TimingLocations.GetTimingLocationId(tl, connection);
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
