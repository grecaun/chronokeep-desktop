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
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Agents.Changes
{
    /// <summary>A change an AI agent wants made, sent from its copy of the program to the one that's open.</summary>
    /// <param name="Action">The name of the tool it used.</param>
    /// <param name="EventId">The event it was looking at, which has to be the one that's open.</param>
    /// <param name="Agent">What the agent calls itself, for the log.</param>
    internal sealed record ChangeRequest(string Action, int EventId, string Agent, JsonElement Arguments);

    /// <param name="Made">Whether the change was made.</param>
    /// <param name="Message">What changed, or why it didn't.</param>
    internal sealed record ChangeAnswer(bool Made, string Message);

    /// <summary>
    /// Where the two copies of the program meet: a private pipe only the same user can use. Each database has its own, so an agent
    /// that's looking at a backup can't change the event that's open.
    /// </summary>
    internal static class ChangePipe
    {
        // The most a request or answer can be. They're a few hundred characters.
        internal const int LONGEST = 1 << 20;
        // Pipes are files everywhere but Windows, and macOS allows their paths the fewest characters.
        private const int LONGEST_PATH = 100;

        internal static string NameFor(string databasePath)
        {
            string path = Path.GetFullPath(databasePath);
            string name = $"chronokeep-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12].ToLowerInvariant()}";
            if (OperatingSystem.IsWindows()) return name;
            // Agents can start programs without the setting that says where temporary files go, so the usual place isn't used.
            string beside = Path.Combine(Path.GetDirectoryName(path) ?? "/", $".{name}");
            return Encoding.UTF8.GetByteCount(beside) <= LONGEST_PATH ? beside : $"/tmp/{name}";
        }

        internal static string ForProgram => NameFor(Path.Combine(ProgramFolders.Data, UI.MainWindow.DATABASE_FILE_NAME));

        /// <summary>Reads one line, which is how each request and answer is sent.</summary>
        internal static async Task<string> ReadLine(Stream stream, CancellationToken cancellation)
        {
            using MemoryStream line = new();
            byte[] buffer = new byte[4096];
            while (line.Length < LONGEST)
            {
                int count = await stream.ReadAsync(buffer, cancellation);
                if (count < 1) break;
                int end = Array.IndexOf(buffer, (byte)'\n', 0, count);
                line.Write(buffer, 0, end < 0 ? count : end);
                if (end >= 0) return Encoding.UTF8.GetString(line.ToArray());
            }
            throw new IOException("The message wasn't finished.");
        }

        internal static async Task WriteLine(Stream stream, string line, CancellationToken cancellation)
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes($"{line}\n"), cancellation);
            await stream.FlushAsync(cancellation);
        }
    }
}
