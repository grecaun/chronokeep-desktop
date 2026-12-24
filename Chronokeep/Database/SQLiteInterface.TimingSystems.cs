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
        public int AddTimingSystem(TimingSystem system)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 113");
            int output = Constants.Timing.TIMINGSYSTEM_UNKNOWN;
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = TimingSystems.AddTimingSystem(system, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void UpdateTimingSystem(TimingSystem system)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 114");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                TimingSystems.UpdateTimingSystem(system, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void SetTimingSystems(List<TimingSystem> systems)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 115");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                TimingSystems.SetTimingSystems(systems, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveTimingSystem(TimingSystem system)
        {
            RemoveTimingSystem(system.SystemIdentifier);
        }

        public void RemoveTimingSystem(int systemId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 116");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                TimingSystems.RemoveTimingSystem(systemId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<TimingSystem> GetTimingSystems()
        {
            List<TimingSystem> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 117");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 117");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = TimingSystems.GetTimingSystems(connection);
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
