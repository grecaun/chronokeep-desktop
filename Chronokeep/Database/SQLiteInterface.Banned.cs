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
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public List<string> GetBannedPhones()
        {
            List<string> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 150");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 150");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Banned.GetBannedPhones(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void AddBannedPhone(string phone)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 151");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.AddBannedPhone(phone, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void AddBannedPhones(List<string> phones)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 152");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.AddBannedPhones(phones, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveBannedPhones(List<string> phones)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 162");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.RemoveBannedPhones(phones, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<string> GetBannedEmails()
        {
            List<string> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 153");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 153");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Banned.GetBannedEmails(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void AddBannedEmail(string email)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 154");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.AddBannedEmail(email, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void AddBannedEmails(List<string> emails)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 155");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.AddBannedEmails(emails, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveBannedEmails(List<string> emails)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 163");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.RemoveBannedEmails(emails, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveBannedEmail(string email)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 165");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.RemoveBannedEmail(email, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void RemoveBannedPhone(string phone)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 165");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.RemoveBannedPhone(phone, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void ClearBannedEmails()
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 167");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.ClearBannedEmails(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void ClearBannedPhones()
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 168");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Banned.ClearBannedPhones(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
