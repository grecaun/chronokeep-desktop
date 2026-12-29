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
using Chronokeep.Interfaces.IO;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Chronokeep.IO
{
    public class CsvImporter : IDataImporter
    {
        public ImportData? Data { get; private set; }
        private readonly string filePath;
        protected readonly StreamReader File;
        /// <summary>What's between the values in a row.</summary>
        protected char Separator = ',';
        // How many lines have been read, to say where a problem is.
        private int lineNumber;

        public CsvImporter(string filePath)
        {
            Log.D("IO.CSVImporter", "Opening file.");
            File = new StreamReader(filePath, FileEncoding(filePath));
            this.filePath = filePath;
        }

        /// <summary>
        /// UTF-8 unless the file isn't valid UTF-8, which means it was saved in the Windows code page
        /// (Excel's plain CSV), so names like José and O’Brien read correctly either way. A byte order mark
        /// still wins.
        /// </summary>
        internal static Encoding FileEncoding(string filePath)
        {
            try
            {
                new UTF8Encoding(false, true).GetString(System.IO.File.ReadAllBytes(filePath));
                return Encoding.UTF8;
            }
            catch (DecoderFallbackException)
            {
                return CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
            }
        }

        public void FetchHeaders()
        {
            Log.D("IO.CSVImporter", "Getting headers from file.");
            try
            {
                ProcessFirstLine(ReadRecord()!);
            }
            catch (InvalidDataException)
            {
                Finish();
                throw;
            }
        }

        protected void ProcessFirstLine(string line)
        {
            Data = new ImportData(ParseLine(line, Separator), filePath, ImportData.FileType.CSV);
        }

        /// <summary>
        /// Reads every row. Throws an InvalidDataException that says where if a quote is never closed, so nobody is left out unnoticed.
        /// </summary>
        public void FetchData()
        {
            Log.D("IO.CSVImporter", "Getting data from file.");
            try
            {
                while (ReadRow() is { } row)
                {
                    // Skip empty rows, which are common at the end of files saved from Excel.
                    if (!ImportData.IsBlank(row))
                    {
                        Data!.AddData(row);
                    }
                }
            }
            finally
            {
                Finish();
            }
        }

        /// <summary>Reads the values in the next row of the file, or null at the end.</summary>
        protected virtual string[]? ReadRow() => ReadRecord() is { } record ? ParseLine(record, Separator) : null;

        /// <summary>
        /// Reads one row of the file. A quoted value can hold line breaks, so a row carries on over as many lines
        /// as it takes to close its quotes; the line breaks inside it are kept as "\n". Returns null at the end.
        /// </summary>
        private string? ReadRecord()
        {
            if (ReadLine() is not { } line) return null;
            int firstLine = lineNumber;
            StringBuilder record = new(line);
            bool open = Parse(line, Separator, out _, out bool textAfterQuotes);
            while (open && ReadLine() is { } next)
            {
                record.Append('\n').Append(next);
                // A line without a quote can't close the value.
                if (next.Contains('"'))
                {
                    open = Parse(record.ToString(), Separator, out _, out textAfterQuotes);
                }
            }
            // A quote that's never closed takes in the rows after it, up to the end of the file or to the start of the
            // next quoted value, which leaves that value's text outside of the quotes.
            if (open || (textAfterQuotes && lineNumber > firstLine))
            {
                throw new InvalidDataException($"Line {firstLine} of the file has a quote (\") that's never closed, so nothing was imported. Remove the quote or add the one that's missing, and try again.");
            }
            return record.ToString();
        }

        private string? ReadLine()
        {
            string? line = File.ReadLine();
            if (line != null) lineNumber++;
            return line;
        }

        /// <summary>
        /// Splits one CSV row into trimmed values, the standard way (RFC 4180): a value starting with a double quote
        /// runs to the matching quote, so it can hold commas and line breaks, and a doubled quote ("") inside it is
        /// a literal quote. A quote anywhere else in a value, like 5'10", is just part of the value.
        /// </summary>
        internal static string[] ParseLine(string line) => ParseLine(line, ',');

        private static string[] ParseLine(string line, char separator)
        {
            Parse(line, separator, out List<string> values);
            return [.. values];
        }

        /// <summary>Splits a row into values, and says whether it ends inside a quoted value that isn't closed yet.</summary>
        protected static bool Parse(string line, char separator, out List<string> values) => Parse(line, separator, out values, out _);

        /// <param name="line">The row.</param>
        /// <param name="separator">What's between the values.</param>
        /// <param name="values">The values in the row.</param>
        /// <param name="textAfterQuotes">Whether a quoted value has more text between its last quote and the separator.</param>
        private static bool Parse(string line, char separator, out List<string> values, out bool textAfterQuotes)
        {
            values = [];
            textAfterQuotes = false;
            bool closed = false;
            StringBuilder current = new();
            bool inQuotes = false;
            // Whether the value so far is only whitespace, so a quote here starts a quoted value.
            bool atValueStart = true;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else if (c == '"')
                    {
                        inQuotes = false;
                        closed = true;
                    }
                    else
                    {
                        current.Append(c);
                    }
                }
                else if (c == '"' && atValueStart)
                {
                    current.Clear();
                    inQuotes = true;
                    atValueStart = false;
                }
                else if (c == separator)
                {
                    values.Add(current.ToString().Trim());
                    current.Clear();
                    atValueStart = true;
                    closed = false;
                }
                else
                {
                    current.Append(c);
                    if (char.IsWhiteSpace(c)) continue;
                    atValueStart = false;
                    if (closed) textAfterQuotes = true;
                }
            }
            values.Add(current.ToString().Trim());
            return inQuotes;
        }

        public void Finish()
        {
            try
            {
                Log.D("IO.CSVImporter", "Closing file.");
                File.Close();
            }
            catch
            {
                Log.D("IO.CSVImporter", "Already closed.");
            }
        }
    }
}
