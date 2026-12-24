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
using Chronokeep.Objects.ChronokeepAPI;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public void AddSmsAlert(int eventId, int eventspecificId, int segmentId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 148");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                SmsAlerts.AddSmsAlert(eventId, eventspecificId, segmentId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<(int, int)> GetSmsAlerts(int eventId)
        {
            List<(int, int)> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 149");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 149");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = SmsAlerts.GetSmsAlerts(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void AddEmailAlert(int eventId, int eventspecificId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 156");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                EmailAlerts.AddEmailAlert(eventId, eventspecificId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<int> GetEmailAlerts(int eventId)
        {
            List<int> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 157");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 157");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = EmailAlerts.GetEmailAlerts(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveEmailAlert(int eventId, int eventspecificId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 164");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                EmailAlerts.RemoveEmailAlert(eventId, eventspecificId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<ApiSmsSubscription> GetSmsSubscriptions(int eventId)
        {
            List<ApiSmsSubscription> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 159");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 159");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = SmsSubscriptions.GetSmsSubscriptions(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void AddSmsSubscriptions(int eventId, List<ApiSmsSubscription> subscriptions)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 160");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                using (SQLiteTransaction? transaction = connection.BeginTransaction())
                {
                    foreach (ApiSmsSubscription sub in subscriptions)
                    {
                        SmsSubscriptions.AddSmsSubscription(eventId, sub, connection);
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

        public void DeleteSmsSubscriptions(int eventId)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 161");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                SmsSubscriptions.DeleteSmsSubscriptions(eventId, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
