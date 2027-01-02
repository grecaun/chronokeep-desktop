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

using Avalonia.Styling;
using Chronokeep.Database;
using Chronokeep.Database.SQLite;
using System;
using System.Collections.Generic;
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
        // How many backups there can be before the user is told about them.
        private const int MANY_BACKUPS = 5;

        /// <summary>The opened database, or why it couldn't be opened.</summary>
        internal sealed record Opened(MemStore.MemStore? Database, string? Error);

        /// <summary>
        /// The theme picked on the Settings page, read on its own before the database is opened so anything
        /// shown while starting can use it. Light, the same as the setting starts out, when there's no database yet or it can't be read.
        /// </summary>
        internal static ThemeVariant ChosenTheme()
        {
            string theme = Constants.Settings.THEME_LIGHT;
            try
            {
                string path = Path.Combine(ProgramFolders.Data, UI.MainWindow.DATABASE_FILE_NAME);
                if (File.Exists(path))
                {
                    // Nothing is on screen yet, so don't wait long if something else is using it.
                    using SQLiteConnection connection = new($"Data Source={path};Version=3;Read Only=True;FailIfMissing=True;Default Timeout=1;BusyTimeout=250");
                    connection.Open();
                    theme = Settings.GetAppSetting(Constants.Settings.CURRENT_THEME, connection)?.Value ?? theme;
                }
            }
            catch (Exception e)
            {
                Log.D("Helpers.ProgramDatabase", $"Unable to read the theme. {e.Message}");
            }
            return Utils.Theme(theme);
        }

        /// <summary>What the user has to answer before the program's database can be opened, which is nothing unless it's from an older version.</summary>
        internal static List<UpdateQuestion> Questions()
        {
            string path = Path.Combine(ProgramFolders.Data, UI.MainWindow.DATABASE_FILE_NAME);
            // An empty file is made by starting to make a new database.
            return File.Exists(path) && new FileInfo(path).Length > 0 ? UpdateQuestions.For(path) : [];
        }

        /// <summary>Backs up the database before it's updated with the user's answers, then opens it.</summary>
        internal static Opened UpdateAndOpen(List<UpdateQuestion> answers)
        {
            try
            {
                BackUp(ProgramFolders.Data);
            }
            catch (Exception e)
            {
                Log.E("Helpers.ProgramDatabase", $"Unable to back up the database before updating it. {e}");
                return new Opened(null, $"The database couldn't be backed up, so it wasn't updated. {e.Message}");
            }
            return Open(answers);
        }

        internal static Opened Open() => Open(null);

        private static Opened Open(List<UpdateQuestion>? answers)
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
                database.Initialize(answers);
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

        /// <summary>
        /// Backs up the database in a folder to a new file in the same folder. Timing can keep saving reads while it runs.
        /// </summary>
        /// <param name="dirPath">The folder the database is in.</param>
        /// <returns>The backup's path, or null if there's no database to back up.</returns>
        internal static string? BackUp(string dirPath)
        {
            string path = Path.Combine(dirPath, UI.MainWindow.DATABASE_FILE_NAME);
            if (!File.Exists(path)) return null;
            string output = BackupPath(dirPath, DateTime.Now);
            bool taken = File.Exists(output);
            try
            {
                // Timing may be saving reads, so SQLite makes the copy and waits for any save to finish.
                DatabaseHelpers.Backup(path, output);
            }
            catch
            {
                // Half a backup looks like a good one, so it isn't kept.
                if (!taken) DeleteBackup(output);
                throw;
            }
            ProgramFolders.ShareFile(output);
            return output;
        }

        /// <summary>The file a backup is saved to. The time is in its name so a day can have more than one.</summary>
        internal static string BackupPath(string dirPath, DateTime now)
        {
            return Path.Combine(dirPath, $"{now:yyyy-MM-dd-HHmmss}-backup-{UI.MainWindow.DATABASE_FILE_NAME}");
        }

        /// <summary>What to tell the user after a backup when a folder has a lot of them.</summary>
        /// <returns>The message, or null when there aren't many.</returns>
        internal static string? ManyBackupsMessage(string dirPath)
        {
            // Versions before 2.0 named them like Chronokeep-2025-06-15-backup.sqlite.
            int count = Directory.GetFiles(dirPath, $"*-backup-{UI.MainWindow.DATABASE_FILE_NAME}").Length
                + Directory.GetFiles(dirPath, "Chronokeep-*-backup.sqlite").Length;
            return count < MANY_BACKUPS ? null : $"There are {count} database backups in the Data folder. Delete any you don't need.";
        }

        private static void DeleteBackup(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e)
            {
                Log.E("Helpers.ProgramDatabase", $"Unable to delete an unfinished backup. {e.Message}");
            }
        }
    }
}
