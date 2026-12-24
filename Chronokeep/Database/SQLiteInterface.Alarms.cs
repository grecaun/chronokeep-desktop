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
        public List<Alarm> SaveAlarms(int eventId, List<Alarm> alarms)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 138");
            List<Alarm> output = [];
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output.AddRange(Alarms.SaveAlarms(eventId, alarms, connection));
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public int SaveAlarm(int eventId, Alarm alarm)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 139");
            int output = -1;
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Alarms.SaveAlarm(eventId, alarm, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public List<Alarm> GetAlarms(int eventId)
        {
            List<Alarm> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 141");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 141");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Alarms.GetAlarms(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void DeleteAlarms(int eventId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 142");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Alarms.DeleteAlarms(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void DeleteAlarm(Alarm alarm)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 143");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Alarms.DeleteAlarm(alarm, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
