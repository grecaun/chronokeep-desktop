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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Makes sure only one copy of Chronokeep runs at a time. The app claims this once at startup,
    /// before any window is made, and holds it until it exits. A debug build and a release build use
    /// different names, so one of each can run side by side.
    /// </summary>
    internal static class SingleInstance
    {
#if DEBUG
        public const string Name = "{48ED48DE-6E1B-4F3B-8C5C-D0BAB5295366}-chronokeep-debug";
#else
        public const string Name = "{48ED48DE-6E1B-4F3B-8C5C-D0BAB5295366}-chronokeep";
#endif

        // Held for the life of the program; letting one be collected would release the claim.
        private static readonly Dictionary<string, Mutex> Held = [];
        private static readonly Lock HeldLock = new();

        /// <summary>
        /// Whether a copy that's running was started by an AI agent to read results (see <see cref="Agents.AgentServer"/>). Those
        /// can run next to the program. Only for macOS and Linux, where other copies are found by their name.
        /// </summary>
        internal static bool IsForAgent(int processId)
        {
            try
            {
                using Process ps = new();
                ps.StartInfo = new ProcessStartInfo("ps", ["-ww", "-o", "args=", "-p", processId.ToString()])
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                };
                ps.Start();
                string output = ps.StandardOutput.ReadToEnd();
                ps.WaitForExit();
                return output.Split(' ', StringSplitOptions.TrimEntries).Contains(Agents.AgentServer.Argument);
            }
            catch (Exception e)
            {
                // Not knowing is the same as it being another copy of the program.
                Log.E("Helpers.SingleInstance", $"Unable to check what process {processId} is for. {e.Message}");
                return false;
            }
        }

        /// <summary>True if this is the only copy running (or already claimed it); false if another copy has it.</summary>
        public static bool Claim() => Claim(Name);

        /// <summary>
        /// True if another process with this program's name is running, other than one an AI agent started. Used where
        /// <see cref="Claim()"/> isn't (off Windows).
        /// </summary>
        public static bool AnotherProcessRunning()
        {
            using Process current = Process.GetCurrentProcess();
            foreach (Process proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        if (proc.ProcessName == current.ProcessName && proc.Id != current.Id && !IsForAgent(proc.Id)) return true;
                    }
                    catch (InvalidOperationException)
                    {
                        // It ended while it was being looked at.
                    }
                }
            }
            return false;
        }

        internal static bool Claim(string name)
        {
            lock (HeldLock)
            {
                if (Held.ContainsKey(name)) return true;
                Mutex mutex = new(true, name, out bool createdNew);
                bool owned = createdNew;
                if (!owned)
                {
                    try
                    {
                        owned = mutex.WaitOne(TimeSpan.Zero);
                    }
                    catch (AbandonedMutexException)
                    {
                        // The copy that held it ended without letting go, so it's ours now.
                        owned = true;
                    }
                }
                if (!owned)
                {
                    mutex.Dispose();
                    return false;
                }
                Held[name] = mutex;
                return true;
            }
        }
    }
}
