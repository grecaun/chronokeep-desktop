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

using System.Collections.Generic;
using Chronokeep.Database.SQLite;
using Chronokeep.Helpers;
using System.Data.SQLite;
using System.Threading;

namespace Chronokeep.Database
{
    internal partial class SqLiteInterface(string info) : IdbInterface
    {
        /**
         * HIGHEST LOCK ID = 181
         * NEXT AVAILABLE   = 182
         */
        internal const int Version = 85;
        public const int MINIMUM_COMPATIBLE_VERSION = 85;
        // Reads give up after a few seconds. Writes wait for the lock however long it takes, since nothing
        // checks whether a write worked and giving up would lose what was being saved.
        private readonly Lock dbLock = new();

        /// <summary>
        /// The database file.
        /// </summary>
        internal string DatabasePath => info;

        public void Initialize(List<UpdateQuestion>? answers = null)
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 0");
            dbLock.Enter();
            try
            {
                Setup.Initialize(Version, info, answers);
            }
            finally
            {
                dbLock.Exit();
            }
        }

        /// <summary>
        /// Gives the space left by deleted data back to the computer. Meant to be run on startup.
        /// </summary>
        public void Vacuum()
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 178");
            dbLock.Enter();
            try
            {
                Setup.Vacuum(info);
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void HardResetDatabase()
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 67");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                DatabaseHelpers.HardResetDatabase(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
            Initialize();
        }

        public void ResetDatabase()
        {
            Log.D("SQLiteInterface", "Attempting to grab Lock: ID 68");
            dbLock.Enter();
            try
            {
                SQLiteConnection connection = new($"Data Source={info};Version=3;Foreign Keys=False");
                connection.Open();
                DatabaseHelpers.ResetDatabase(connection);
                connection.Close();
            }
            finally
            {
                dbLock.Exit();
            }
        }

        public void UpdateStart() { }
    }
}
