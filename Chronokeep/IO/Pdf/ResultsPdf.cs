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

using Chronokeep.Objects;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Chronokeep.IO.Pdf
{
    /// <summary>
    /// Lays out the results and awards printouts. Each one is a title, then a table for each distance or group.
    /// A table's title and column names are repeated at the top of each page it runs onto.
    /// </summary>
    internal static class ResultsPdf
    {
        private static readonly Color BorderColor = new(0xE7, 0xE7, 0xE7);
        private static readonly Color HeaderShading = new(0xF4, 0xF4, 0xF4);
        private static readonly Unit PageMargin = Unit.FromMillimeter(10);

        // Column widths in millimetres. The name column gets what's left of the page.
        private const double PlaceWidth = 11;
        private const double BibWidth = 15;
        private const double GenderWidth = 18;
        private const double AgeGroupWidth = 24;
        private const double OverallWidth = 16;
        private const double AgeWidth = 12;
        private const double TimeWidth = 26;

        /// <summary>
        /// The overall results, a table for each distance.
        /// </summary>
        internal static Document Overall(Event theEvent, Dictionary<string, List<TimeResult>> distanceResults, Dictionary<string, List<TimeResult>> dnfResults)
        {
            (Document document, Section section) = NewDocument(theEvent, "Overall Results");
            double nameWidth = NameWidth(section, PlaceWidth + BibWidth + PlaceWidth + GenderWidth + PlaceWidth + AgeGroupWidth + TimeWidth + TimeWidth);
            foreach (string distance in distanceResults.Keys.Order())
            {
                Table table = NewTable(section, [PlaceWidth, BibWidth, nameWidth, PlaceWidth, GenderWidth, PlaceWidth, AgeGroupWidth, TimeWidth, TimeWidth]);
                AddTitleRow(table, distance);
                int scoringType = ScoringType(theEvent, distanceResults[distance]);
                Row labels = AddLabelRow(table, ["Pl", "Bib", "Name", "Gender", "", "AG Pl", "", ClockLabel(scoringType), ChipLabel(scoringType)]);
                labels.Cells[3].MergeRight = 1;
                labels.Cells[5].MergeRight = 1;
                foreach (TimeResult r in distanceResults[distance])
                {
                    bool hasGender = "Not Specified" != r.Gender;
                    AddRow(table, [
                        r.PrettyPlaceStr,
                        r.Bib,
                        r.PrettyParticipantName,
                        hasGender ? r.GenderPlaceStr : "",
                        hasGender ? r.PrettyGender : "",
                        hasGender ? r.AgePlaceStr : "",
                        r.AgeGroupName,
                        ClockValue(scoringType, r),
                        ChipValue(scoringType, r),
                        ]);
                }
                if (dnfResults.TryGetValue(distance, out List<TimeResult>? dnfs))
                {
                    foreach (TimeResult r in dnfs)
                    {
                        AddRow(table, ["", r.Bib, r.PrettyParticipantName, "", "Not Specified" != r.Gender ? r.PrettyGender : "", "", r.AgeGroupName, "DNF", "DNF"]);
                    }
                }
                AddGap(section);
            }
            return document;
        }

        /// <summary>
        /// The results by gender, a table for each gender in each distance.
        /// </summary>
        internal static Document ByGender(
            Event theEvent,
            Dictionary<string, Dictionary<string, List<TimeResult>>> distanceResults,
            Dictionary<string, Dictionary<string, List<TimeResult>>> dnfResults)
        {
            (Document document, Section section) = NewDocument(theEvent, "Gender Results");
            double nameWidth = NameWidth(section, PlaceWidth + BibWidth + AgeGroupWidth + OverallWidth + TimeWidth + TimeWidth);
            foreach (string distance in distanceResults.Keys.Order())
            {
                AddDistanceHeading(section, distance);
                foreach (string gender in distanceResults[distance].Keys.Order())
                {
                    Table table = NewTable(section, [PlaceWidth, BibWidth, nameWidth, AgeGroupWidth, OverallWidth, TimeWidth, TimeWidth]);
                    AddTitleRow(table, GenderTitle(gender));
                    int scoringType = ScoringType(theEvent, distanceResults[distance][gender]);
                    AddLabelRow(table, ["Pl", "Bib", "Name", "AG", "Overall", ClockLabel(scoringType), ChipLabel(scoringType)]);
                    foreach (TimeResult r in distanceResults[distance][gender])
                    {
                        AddRow(table, [r.GenderPlaceStr, r.Bib, r.PrettyParticipantName, r.AgeGroupName, r.PrettyPlaceStr, ClockValue(scoringType, r), ChipValue(scoringType, r)]);
                    }
                    if (dnfResults.TryGetValue(distance, out Dictionary<string, List<TimeResult>>? dnfGenders)
                        && dnfGenders.TryGetValue(gender, out List<TimeResult>? dnfs))
                    {
                        foreach (TimeResult r in dnfs)
                        {
                            AddRow(table, ["", r.Bib, r.PrettyParticipantName, r.AgeGroupName, "", "DNF", "DNF"]);
                        }
                    }
                    AddGap(section);
                }
            }
            return document;
        }

        /// <summary>
        /// The results by age group, a table for each gender and age group in each distance.
        /// </summary>
        internal static Document ByAgeGroup(
            Event theEvent,
            Dictionary<string, Dictionary<(int, string), List<TimeResult>>> distanceResults,
            Dictionary<string, Dictionary<(int, string), List<TimeResult>>> dnfResults,
            Dictionary<int, AgeGroup> ageGroups)
        {
            (Document document, Section section) = NewDocument(theEvent, "Age Group Results");
            double nameWidth = NameWidth(section, PlaceWidth + BibWidth + OverallWidth + TimeWidth + TimeWidth);
            foreach (string distance in distanceResults.Keys.Order())
            {
                AddDistanceHeading(section, distance);
                foreach ((int ageGroupId, string gender) in distanceResults[distance].Keys.OrderBy(c => c.Item2).ThenBy(c => ageGroups[c.Item1].StartAge))
                {
                    AgeGroup group = ageGroups[ageGroupId];
                    Table table = NewTable(section, [PlaceWidth, BibWidth, nameWidth, OverallWidth, TimeWidth, TimeWidth]);
                    AddTitleRow(table, $"{GenderTitle(gender)} {group.StartAge} - {group.EndAge}");
                    int scoringType = ScoringType(theEvent, distanceResults[distance][(ageGroupId, gender)]);
                    AddLabelRow(table, ["Pl", "Bib", "Name", "Overall", ClockLabel(scoringType), ChipLabel(scoringType)]);
                    foreach (TimeResult r in distanceResults[distance][(ageGroupId, gender)])
                    {
                        AddRow(table, [r.AgePlaceStr, r.Bib, r.PrettyParticipantName, r.PlaceStr, ClockValue(scoringType, r), ChipValue(scoringType, r)]);
                    }
                    if (dnfResults.TryGetValue(distance, out Dictionary<(int, string), List<TimeResult>>? dnfGroups)
                        && dnfGroups.TryGetValue((ageGroupId, gender), out List<TimeResult>? dnfs))
                    {
                        foreach (TimeResult r in dnfs)
                        {
                            AddRow(table, ["", r.Bib, r.PrettyParticipantName, "", "DNF", "DNF"]);
                        }
                    }
                    AddGap(section);
                }
            }
            return document;
        }

        /// <summary>
        /// The awards, a table for each award group in each distance, numbered from 1.
        /// </summary>
        internal static Document Awards(
            Event theEvent,
            Dictionary<string, List<string>> distanceGroups,
            Dictionary<string, Dictionary<string, List<TimeResult>>> distanceResults)
        {
            (Document document, Section section) = NewDocument(theEvent, "Awards");
            double nameWidth = NameWidth(section, PlaceWidth + BibWidth + AgeWidth + TimeWidth + TimeWidth);
            foreach (string distance in distanceResults.Keys.Order())
            {
                AddDistanceHeading(section, distance);
                foreach (string group in distanceGroups[distance])
                {
                    Table table = NewTable(section, [PlaceWidth, BibWidth, nameWidth, AgeWidth, TimeWidth, TimeWidth]);
                    AddTitleRow(table, group);
                    int scoringType = ScoringType(theEvent, distanceResults[distance][group]);
                    AddLabelRow(table, ["Pl", "Bib", "Name", "Age", ClockLabel(scoringType), ChipLabel(scoringType)]);
                    // People tied with the one before them won the same award, so they share its number.
                    int place = 0;
                    TimeResult? before = null;
                    List<TimeResult> winners = distanceResults[distance][group];
                    for (int i = 0; i < winners.Count; i++)
                    {
                        TimeResult r = winners[i];
                        if (before == null || r.Place < 1 || r.Place != before.Place)
                        {
                            place = i + 1;
                        }
                        before = r;
                        // -1 is someone with no birthdate.
                        int age = r.Age(theEvent.Date);
                        AddRow(table, [place.ToString(CultureInfo.InvariantCulture), r.Bib, r.ParticipantName, age < 0 ? "" : age.ToString(CultureInfo.InvariantCulture), ClockValue(scoringType, r), ChipValue(scoringType, r)]);
                    }
                    AddGap(section);
                }
            }
            return document;
        }

        /// <summary>
        /// Lays out a document and writes it as a PDF.
        /// </summary>
        /// <returns>The PDF.</returns>
        internal static byte[] Render(Document document)
        {
            PdfFonts.Register();
            PdfDocumentRenderer renderer = new()
            {
                Document = document
            };
            renderer.RenderDocument();
            using MemoryStream output = new();
            renderer.PdfDocument.Save(output, false);
            return output.ToArray();
        }

        /// <summary>
        /// The page size to use. Letter in countries that don't use metric (the United States and a few others), A4 everywhere else.
        /// </summary>
        internal static PageFormat LocalPageFormat()
        {
            PageFormat output = PageFormat.A4;
            try
            {
                if (!RegionInfo.CurrentRegion.IsMetric)
                {
                    output = PageFormat.Letter;
                }
            }
            catch (ArgumentException)
            {
                // No region information, A4 is the most common.
            }
            return output;
        }

        /// <summary>
        /// A document with the event's name, the kind of printout, and the event's date at the top.
        /// </summary>
        private static (Document, Section) NewDocument(Event theEvent, string kind)
        {
            Document document = new();
            document.Info.Title = $"{theEvent.YearCode} {theEvent.Name} {kind}".Trim();
            document.Info.Author = "Chronokeep";
            Style normal = document.Styles[StyleNames.Normal]!;
            normal.Font.Name = PdfFonts.Family;
            normal.Font.Size = 9;
            Section section = document.AddSection();
            section.PageSetup = document.DefaultPageSetup.Clone();
            section.PageSetup.PageFormat = LocalPageFormat();
            section.PageSetup.TopMargin = PageMargin;
            section.PageSetup.BottomMargin = PageMargin;
            section.PageSetup.LeftMargin = PageMargin;
            section.PageSetup.RightMargin = PageMargin;
            AddTitle(section, $"{theEvent.YearCode} {theEvent.Name}".Trim(), 18, 2);
            AddTitle(section, kind, 15, 3);
            AddTitle(section, theEvent.LongDate, 12, 6);
            return (document, section);
        }

        private static void AddTitle(Section section, string text, double size, double spaceAfter)
        {
            Paragraph title = section.AddParagraph();
            PdfFonts.Write(title, text);
            title.Format.Alignment = ParagraphAlignment.Center;
            title.Format.Font.Size = size;
            title.Format.Font.Bold = true;
            title.Format.SpaceAfter = Unit.FromMillimeter(spaceAfter);
        }

        /// <summary>
        /// The width left for the name column once the other columns are taken out.
        /// </summary>
        private static double NameWidth(Section section, double otherColumns)
        {
            (Unit pageWidth, _) = PageSize(section.PageSetup.PageFormat);
            double usable = pageWidth.Millimeter - section.PageSetup.LeftMargin.Millimeter - section.PageSetup.RightMargin.Millimeter;
            return Math.Max(30, usable - otherColumns);
        }

        private static (Unit Width, Unit Height) PageSize(PageFormat format)
        {
            return PageFormat.Letter == format
                ? (Unit.FromInch(8.5), Unit.FromInch(11))
                : (Unit.FromMillimeter(210), Unit.FromMillimeter(297));
        }

        private static void AddDistanceHeading(Section section, string distance)
        {
            Paragraph heading = section.AddParagraph();
            PdfFonts.Write(heading, distance);
            heading.Format.Alignment = ParagraphAlignment.Center;
            heading.Format.Font.Size = 15;
            heading.Format.Font.Bold = true;
            heading.Format.SpaceBefore = Unit.FromMillimeter(2);
            heading.Format.SpaceAfter = Unit.FromMillimeter(2);
            heading.Format.KeepWithNext = true;
        }

        private static Table NewTable(Section section, double[] widths)
        {
            Table table = section.AddTable();
            table.Borders.Color = BorderColor;
            table.Borders.Width = 0.5;
            table.Rows.LeftIndent = 0;
            table.Format.Alignment = ParagraphAlignment.Center;
            foreach (double width in widths)
            {
                table.AddColumn(Unit.FromMillimeter(width));
            }
            return table;
        }

        /// <summary>
        /// The table's title across every column, repeated on each page the table runs onto.
        /// </summary>
        private static void AddTitleRow(Table table, string title)
        {
            Row row = table.AddRow();
            row.HeadingFormat = true;
            row.KeepWith = 1;
            row.Shading.Color = HeaderShading;
            row.Format.Font.Bold = true;
            row.Format.Font.Size = 12;
            row.TopPadding = Unit.FromMillimeter(1);
            row.BottomPadding = Unit.FromMillimeter(1);
            row.Cells[0].MergeRight = table.Columns.Count - 1;
            PdfFonts.Write(row.Cells[0].AddParagraph(), title);
        }

        /// <summary>
        /// The column names, repeated on each page the table runs onto.
        /// </summary>
        private static Row AddLabelRow(Table table, string[] labels)
        {
            Row row = table.AddRow();
            row.HeadingFormat = true;
            row.Format.Font.Bold = true;
            row.Format.Font.Size = 9.5;
            row.TopPadding = Unit.FromMillimeter(0.8);
            row.BottomPadding = Unit.FromMillimeter(0.8);
            for (int i = 0; i < labels.Length; i++)
            {
                if (labels[i].Length > 0)
                {
                    PdfFonts.Write(row.Cells[i].AddParagraph(), labels[i]);
                }
            }
            return row;
        }

        private static void AddRow(Table table, string[] values)
        {
            Row row = table.AddRow();
            row.TopPadding = Unit.FromMillimeter(0.8);
            row.BottomPadding = Unit.FromMillimeter(0.8);
            for (int i = 0; i < values.Length; i++)
            {
                PdfFonts.Write(row.Cells[i].AddParagraph(), values[i]);
            }
        }

        private static void AddGap(Section section)
        {
            Paragraph gap = section.AddParagraph();
            gap.Format.SpaceAfter = Unit.FromMillimeter(4);
        }

        private static string GenderTitle(string gender)
        {
            string output = gender;
            if (gender.Equals("Man", StringComparison.OrdinalIgnoreCase))
            {
                output = "Men";
            }
            else if (gender.Equals("Woman", StringComparison.OrdinalIgnoreCase))
            {
                output = "Women";
            }
            return output;
        }

        /// <summary>How the people in a table are scored. Everyone in a distance is scored the same way.</summary>
        private static int ScoringType(Event theEvent, List<TimeResult> results) =>
            results.Count > 0 ? theEvent.ResultScoringType(results[0]) : theEvent.ScoringType(null);

        private static string ClockLabel(int scoringType) =>
            Constants.Timing.EVENT_TYPE_TIME == scoringType ? "Laps" : "Finish (Clock)";

        private static string ChipLabel(int scoringType) =>
            Constants.Timing.EVENT_TYPE_TIME == scoringType ? "Time" : "Finish (Chip)";

        private static string ClockValue(int scoringType, TimeResult result) =>
            Constants.Timing.EVENT_TYPE_TIME == scoringType ? result.Lap.ToString(CultureInfo.InvariantCulture) : TrimTime(result.Time);

        private static string ChipValue(int scoringType, TimeResult result) =>
            TrimTime(Constants.Timing.EVENT_TYPE_TIME == scoringType ? result.Time : result.ChipTime);

        /// <summary>
        /// Shows a time to the tenth of a second, 1:02:03.456 becomes 1:02:03.4.
        /// </summary>
        internal static string TrimTime(string time)
        {
            return time.Length > 3 ? time[..^2] : time;
        }
    }
}
