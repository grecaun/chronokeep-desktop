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

using Chronokeep.Database;
using System.Data.SQLite;
using System.IO;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Opens the program's database at startup: makes the data folder and file if needed, upgrades
    /// the database, loads it into memory and fills in default settings. This is the slow part of
    /// starting, and it touches no windows, so it can run off the UI thread.
    /// </summary>
    internal static class ProgramDatabase
    {
        /// <summary>The opened database, or why it couldn't be opened.</summary>
        internal sealed record Opened(MemStore.MemStore? Database, string? Error);

        internal static Opened Open()
        {
            string dirPath = ProgramFolders.Data;
            string path = Path.Combine(dirPath, UI.MainWindow.DATABASE_FILE_NAME);
            Log.D("Helpers.ProgramDatabase", "Looking for database file.");
            if (!ProgramFolders.CreateFolder(dirPath) || !ProgramFolders.CanWrite(dirPath))
            {
                return new Opened(null, ProgramFolders.FolderProblemMessage(dirPath));
            }
            if (!File.Exists(path))
            {
                Log.D("Helpers.ProgramDatabase", "Creating database file.");
                SQLiteConnection.CreateFile(path);
                ProgramFolders.ShareFile(path);
            }
            MemStore.MemStore database = MemStore.MemStore.GetMemStore(new SqLiteInterface(path));
            try
            {
                database.Initialize();
            }
            catch (InvalidDatabaseVersion db)
            {
                return new Opened(null, $"Database version greater than the max known by this client. Please update the client. Database version {db.FoundVersion}. Max version for this client {db.MaxVersion}");
            }
            // Gives back the space left by deleted data.
            database.Vacuum();
            Constants.Settings.SetupSettings(database);
            Log.D("Helpers.ProgramDatabase", "Database loaded.");
            return new Opened(database, null);
        }
    }
}
