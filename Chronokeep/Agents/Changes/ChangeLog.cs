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
using Chronokeep.Helpers;
using System;
using System.Globalization;
using System.IO;

namespace Chronokeep.Agents.Changes
{
    /// <summary>
    /// The record of everything AI agents changed, kept in the data folder. It has names and bibs in it and stays on this
    /// computer. Each line is the computer's time, the event, the agent and what changed.
    /// </summary>
    internal static class ChangeLog
    {
        internal const string FILE_NAME = "ai-changes.log";
        private const int LONGEST_NAME = 60;

        internal static string FilePath => Path.Combine(ProgramFolders.Data, FILE_NAME);

        /// <summary>Adds a line. This is done before a change is made, so there's never a change without one.</summary>
        internal static void Write(string eventName, string agent, string what)
        {
            try
            {
                bool started = !File.Exists(FilePath);
                string name = OneLine(agent);
                File.AppendAllText(FilePath, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} | {OneLine(eventName)} | {(name.Length > LONGEST_NAME ? name[..LONGEST_NAME] : name)} | {OneLine(what)}\n");
                if (started)
                {
                    ProgramFolders.ShareFile(FilePath);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.E("Agents.ChangeLog", $"Unable to write to the log of changes by AI agents. {e.Message}");
                throw new AgentException($"Nothing was changed, because Chronokeep couldn't write to its log of changes by AI agents, {FilePath}.");
            }
        }

        // Typed text can't make it look like there's another entry.
        private static string OneLine(string text) => text.ReplaceLineEndings(" ").Replace('|', '/').Trim();
    }
}
