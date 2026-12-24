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
using System;
using System.Collections.Generic;
using System.Data.SQLite;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface
    {
        public int AddEvent(Event anEvent)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 9");
            int output = -1;
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Events.AddEvent(anEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void RemoveEvent(Event anEvent)
        {
            RemoveEvent(anEvent.Identifier);
        }

        public void RemoveEvent(int identifier)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 10");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Events.RemoveEvent(identifier, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void UpdateEvent(Event anEvent)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 11");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Events.UpdateEvent(anEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public List<Event> GetEvents()
        {
            List<Event> output = [];
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 12");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 12");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Events.GetEvents(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public int GetEventId(Event anEvent)
        {
            int output = -1;
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 13");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 13");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Events.GetEventId(anEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public Event? GetCurrentEvent()
        {
            AppSetting? curEvent = GetAppSetting(Constants.Settings.CURRENT_EVENT);
            return curEvent == null ? null : GetEvent(Convert.ToInt32(curEvent.Value));
        }

        public void SetCurrentEvent(int eventId)
        {
            SetAppSetting(new AppSetting
            {
                Name = Constants.Settings.CURRENT_EVENT,
                Value = eventId.ToString(),
            });
        }

        public Event? GetEvent(int id)
        {
            Event? output = null;
            if (id < 0)
            {
                return output;
            }
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 14");
            if (!dbLock.TryEnter(3000))
            {
                Log.D("SQLiteInterface", "Failed to grab Lock: ID 14");
                return output;
            }
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                output = Events.GetEvent(id, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            return output;
        }

        public void SetStartOptions(Event anEvent)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 17");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Events.SetStartOptions(anEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void SetFinishOptions(Event anEvent)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 18");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Events.SetFinishOptions(anEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void SetStartFinishOptions(Event anEvent)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 170");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                Events.SetStartFinishOptions(anEvent, connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }
    }
}
