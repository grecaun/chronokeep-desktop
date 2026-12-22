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
using System.Diagnostics;
using System.IO;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// Opens web pages, including the help pages that come with the program, in the computer's browser.
    /// </summary>
    internal static class HelpPages
    {
        /// <summary>The page listing what changed in each version.</summary>
        internal const string Changelog = "changelog.html";

        /// <summary>The page on connecting AI agents and what they can see.</summary>
        internal const string Agents = "agents.html";

        /// <summary>The page on segments and drawing courses.</summary>
        internal const string Segments = "segments.html";

        /// <summary>Opens a page. Tests replace it so nothing opens.</summary>
        internal static Action<Uri> Open { get; set; } = OpenInBrowser;

        /// <summary>
        /// Gets the address of one of the help pages that come with the program.
        /// </summary>
        /// <param name="page">The page's file name, such as changelog.html.</param>
        /// <returns>The page's address.</returns>
        internal static Uri Page(string page)
        {
            Uri output = new(Path.Combine(AppContext.BaseDirectory, Constants.Settings.HELP_DIR, page));
            return output;
        }

        /// <summary>
        /// Opens one of the help pages that come with the program.
        /// </summary>
        /// <param name="page">The page's file name, such as changelog.html.</param>
        internal static void OpenPage(string page)
        {
            Open(Page(page));
        }

        private static void OpenInBrowser(Uri uri)
        {
            try
            {
                // The shell picks the default browser: open on macOS, xdg-open on Linux.
                using Process browser = new();
                browser.StartInfo = new ProcessStartInfo(uri.AbsoluteUri)
                {
                    UseShellExecute = true
                };
                browser.Start();
            }
            catch (Exception e)
            {
                Log.E("Helpers.HelpPages", $"Unable to open {uri}. {e.Message}");
            }
        }
    }
}
