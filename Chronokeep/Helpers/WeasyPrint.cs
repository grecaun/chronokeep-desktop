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
using System.IO;
using System.Runtime.InteropServices;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Finds WeasyPrint, the program that turns printouts into PDFs.
    /// </summary>
    internal static class WeasyPrint
    {
        // Programs opened from the macOS Finder don't get the terminal's PATH, so Homebrew, MacPorts
        // and Python.org installs have to be looked for by name.
        private static readonly string[] MAC_FOLDERS = ["/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin"];

        /// <summary>
        /// Finds WeasyPrint on this computer.
        /// </summary>
        /// <returns>The path to WeasyPrint, or null if it isn't installed.</returns>
        internal static string? Find()
        {
            OSPlatform platform = OSPlatform.Linux;
            if (OperatingSystem.IsWindows())
            {
                platform = OSPlatform.Windows;
            }
            else if (OperatingSystem.IsMacOS())
            {
                platform = OSPlatform.OSX;
            }
            return Find(platform, Environment.GetEnvironmentVariable("PATH") ?? "", File.Exists);
        }

        /// <summary>
        /// Finds WeasyPrint for an operating system.
        /// </summary>
        /// <param name="platform">The operating system to look on.</param>
        /// <param name="searchPath">The PATH environment variable.</param>
        /// <param name="exists">Checks if there's a file at a path.</param>
        /// <returns>The path to WeasyPrint, or null if it isn't installed.</returns>
        internal static string? Find(OSPlatform platform, string searchPath, Func<string, bool> exists)
        {
            string? output = null;
            if (OSPlatform.Windows == platform)
            {
                // weasyprint.exe ships in the program's folder, which isn't always the current folder.
                output = Path.Combine(AppContext.BaseDirectory, "weasyprint.exe");
            }
            else
            {
                string[] folders = searchPath.Split(':', StringSplitOptions.RemoveEmptyEntries);
                if (OSPlatform.OSX == platform)
                {
                    folders = [.. folders, .. MAC_FOLDERS];
                }
                foreach (string folder in folders)
                {
                    string path = $"{folder.TrimEnd('/')}/weasyprint";
                    if (exists(path))
                    {
                        output = path;
                        break;
                    }
                }
            }
            return output;
        }
    }
}
