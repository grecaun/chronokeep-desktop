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

using Avalonia.Platform.Storage;
using Avalonia.Styling;
using System.Linq;

namespace Chronokeep.Helpers
{
    public static class Utils
    {
        public static string UppercaseFirst(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            char[] charArray = s.ToCharArray();
            charArray[0] = char.ToUpper(charArray[0]);
            return new string(charArray);
        }

        /// <summary>
        /// Replaces the characters that can't be in a file name with underscores. They're the ones Windows doesn't allow, on
        /// every computer, since files are often moved to another one.
        /// </summary>
        public static string SafeFileName(string name) =>
            string.Concat(name.Select(x => char.IsControl(x) || "/\\:*?\"<>|".Contains(x) ? '_' : x));

        /// <summary>The look for a theme setting. System follows the computer, also when it changes while the program's open.</summary>
        public static ThemeVariant Theme(string setting) => setting switch
        {
            Constants.Settings.THEME_SYSTEM => ThemeVariant.Default,
            Constants.Settings.THEME_DARK => ThemeVariant.Dark,
            _ => ThemeVariant.Light,
        };

        public enum FileType { CSV, EXCEL }

        public static FilePickerFileType ExcelType { get; } = new("Excel Files")
        {
            Patterns = ["*.xlsx", "*.xls", "*.csv"],
        };

        /// <summary>Excel, for saving exports. CSV is offered first; ExcelType is for picking files to import.</summary>
        public static FilePickerFileType ExcelSaveType { get; } = new("Excel Files")
        {
            Patterns = ["*.xlsx"],
        };

        public static FilePickerFileType GpxType { get; } = new("GPX Files")
        {
            Patterns = ["*.gpx"],
        };

        public static FilePickerFileType LogType { get; } = new("Log Files")
        {
            Patterns = ["*.csv", "*.txt", "*.log"],
        };

        public static FilePickerFileType CsvType { get; } = new("CSV Files")
        {
            Patterns = ["*.csv"],
        };

        public static FilePickerFileType HtmlType { get; } = new("HTML Files")
        {
            Patterns = ["*.htm", "*.html"],
        };

        public static FilePickerFileType PdfType { get; } = new("PDF Files")
        {
            Patterns = ["*.pdf"],
        };

        public static FilePickerFileType SettingsType { get; } = new("Chronokeep Settings Files")
        {
            Patterns = ["*.json"],
        };

        public static FilePickerFileType SqLiteType { get; } = new("SQLite Database Files")
        {
            Patterns = ["*.sqlite"],
        };
    }
}

