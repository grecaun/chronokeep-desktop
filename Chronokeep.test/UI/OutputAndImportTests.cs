using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.IO;
using Chronokeep.IO;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Network;
using Chronokeep.Objects;
using Chronokeep.UI.ChipAssignment;
using Chronokeep.UI.Export;
using Chronokeep.UI.Import;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing.Import;
using Chronokeep.UI.Timing.Windows;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Files read in, and what's exported, emailed, or put on a results page.</summary>
    public class OutputAndImportTests : SavingTestBase
    {
        private static void WriteSheets(string path, params (string Name, string[][] Rows)[] sheets)
        {
            using ClosedXML.Excel.XLWorkbook book = new();
            foreach ((string name, string[][] rows) in sheets)
            {
                ClosedXML.Excel.IXLWorksheet sheet = book.Worksheets.Add(name);
                for (int i = 0; i < rows.Length; i++)
                {
                    for (int j = 0; j < rows[i].Length; j++)
                    {
                        sheet.Cell(i + 1, j + 1).Value = rows[i][j];
                    }
                }
            }
            book.SaveAs(path);
        }

        [AvaloniaFact]
        public async Task A_distance_with_a_space_after_it_is_still_imported()
        {
            Seed();
            string path = FilePath("p.xlsx");
            WriteSheets(path, ("One", [["First", "Last", "Distance"], ["Ann", "A", "5K"], ["Bob", "B", "5K "]]));
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            ImportFileWindow window = Show(ImportFileWindow.NewWindow(MainWindow, importer, Db));
            Click(Find<Button>(window, "Done"));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => SavedDb.GetParticipants(Ev.Identifier).Count == 2, because: "both people");

            Assert.Equal(["5K"], SavedDb.GetDistances(Ev.Identifier).Select(x => x.Name));
        }

        private async Task<List<Participant>> ImportPeople(IDataImporter importer)
        {
            importer.FetchHeaders();
            ImportFileWindow window = Show(ImportFileWindow.NewWindow(MainWindow, importer, Db));
            Click(Find<Button>(window, "Done"));
            if (window.IsVisible)
            {
                Click(Find<Button>(window, "Done"));
            }
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");
            return SavedDb.GetParticipants(Ev.Identifier);
        }

        /// <summary>An Excel file with a bib that's a formula going around in a circle, so it can't be worked out.</summary>
        private string UnreadableSheet(params string[] headers)
        {
            string path = FilePath("unreadable.xlsx");
            using ClosedXML.Excel.XLWorkbook book = new();
            ClosedXML.Excel.IXLWorksheet sheet = book.Worksheets.Add("One");
            for (int row = 1; row <= 4; row++)
            {
                for (int column = 1; column <= headers.Length; column++)
                {
                    sheet.Cell(row, column).Value = row == 1 ? headers[column - 1] : $"{headers[column - 1]}{row}";
                }
            }
            sheet.Cell(3, 1).FormulaA1 = "A3";
            book.SaveAs(path);
            return path;
        }

        [AvaloniaTheory]
        [InlineData("")]
        [InlineData(",,,")]
        [InlineData(" , ,\"\",")]
        public async Task Blank_rows_in_a_csv_arent_imported(string blank)
        {
            Seed();
            File.WriteAllLines(FilePath("p.csv"), ["Bib,First,Last,Distance", "1,Ann,A,5K", blank, "2,Bob,B,5K", blank]);

            Assert.Equal(["Ann", "Bob"], (await ImportPeople(new CsvImporter(FilePath("p.csv")))).Select(x => x.FirstName).Order());
        }

        [AvaloniaFact]
        public async Task Spaces_in_an_excel_file_arent_a_person_or_a_distance()
        {
            Seed();
            string path = FilePath("d.xlsx");
            WriteSheets(path, ("One", [["Bib", "First", "Last", "Distance"], ["1", "Ann", "A", "5K"], ["2", "Bob", "B", " "], [" ", "", " ", ""]]));

            Assert.Equal(["Ann", "Bob"], (await ImportPeople(new ExcelImporter(path))).Select(x => x.FirstName).Order());
            Assert.Equal(["5K"], SavedDb.GetDistances(Ev.Identifier).Select(x => x.Name));
        }

        [AvaloniaFact]
        public async Task Nobody_is_imported_from_an_excel_file_with_a_cell_that_cant_be_read()
        {
            AllowDialogs();
            Seed();

            Assert.Empty(await ImportPeople(new ExcelImporter(UnreadableSheet("Bib", "First", "Last"))));
            Assert.Contains("Cell A3", DialogText(Assert.Single(OpenDialogs())));
        }

        [AvaloniaFact]
        public async Task No_chips_are_imported_from_an_excel_file_with_a_cell_that_cant_be_read()
        {
            AllowDialogs();
            Seed();
            ExcelImporter importer = new(UnreadableSheet("Bib", "Chip"));
            importer.FetchHeaders();
            BibChipAssociationWindow window = Show(BibChipAssociationWindow.NewWindow(MainWindow, importer, Db));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => !window.IsVisible, because: "the window to close");

            Assert.Empty(Db.GetBibChips(Ev.Identifier));
            Assert.False(window.ImportComplete);
            Assert.Contains("Cell A3", DialogText(Assert.Single(OpenDialogs())));
        }

        [AvaloniaFact]
        public async Task People_with_impossible_ages_are_imported_without_one_and_listed()
        {
            AllowDialogs();
            // People more than 120 years older than today lose their birthdate, so the event has to be this year.
            Seed(e => e.Date = EventDates.From(DateTime.Today));
            File.WriteAllLines(FilePath("a.csv"), ["First,Last,Age", "Ann,A,120", "Bob,B,999999", "Cat,C,-5", "Dan,D,1990", "Eve,E,0", "Fay,F,", "Gus,G,99999999999"]);

            List<Participant> people = await ImportPeople(new CsvImporter(FilePath("a.csv")));

            Assert.Equal(7, people.Count);
            Assert.Equal("120", people.Single(x => x.FirstName == "Ann").Age(Ev.Date));
            Assert.All(people.Where(x => x.FirstName != "Ann"), x => Assert.Equal("", x.Birthdate));
            string message = DialogText(Assert.Single(OpenDialogs()));
            Assert.Contains("Bob B - Age 999999\nCat C - Age -5\nDan D - Age 1990\nEve E - Age 0\nGus G - Age 99999999999", message);
            Assert.DoesNotContain("Ann", message);
            Assert.DoesNotContain("Fay", message);
        }

        [AvaloniaFact]
        public async Task Registration_dates_are_imported()
        {
            Seed();
            File.WriteAllLines(FilePath("r.csv"), ["Bib,First,Last,Registration Date", "1,Ann,A,2026-01-15 13:45:00", "2,Bob,B,", "3,Cat,C,At the race"]);

            List<Participant> people = await ImportPeople(new CsvImporter(FilePath("r.csv")));

            Assert.Equal(["2026/01/15", "", "At the race"], people.OrderBy(x => x.Bib).Select(x => x.EventSpecific.RegistrationDate));
        }

        [AvaloniaFact]
        public void Exported_segments_are_numbered_by_how_far_they_are_in_any_unit()
        {
            Seed();
            Participant ann = AddParticipant(Ev.Identifier, Dist, "5");
            Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "A"));
            Db.AddTimingLocation(new TimingLocation(Ev.Identifier, "B"));
            int Location(string name) => Db.GetTimingLocations(Ev.Identifier).Single(x => x.Name == name).Identifier;
            Db.AddSegment(new Segment(Ev.Identifier, Dist.Identifier, Location("A"), 1, 2, 2, Constants.Distances.KILOMETERS, "Near", "", ""));
            Db.AddSegment(new Segment(Ev.Identifier, Dist.Identifier, Location("B"), 1, 1.5, 1.5, Constants.Distances.MILES, "Far", "", ""));
            int Id(string name) => Db.GetSegments(Ev.Identifier).Single(x => x.Name == name).Identifier;
            AddResult(ann, 1, 600, segment: Id("Near"));
            AddResult(ann, 2, 900, segment: Id("Far"));

            Assert.Equal("Near,0:10:00.000,Far,0:15:00.000", Assert.Single(Export("Segment 1 Name", "Segment 1 Clock Time", "Segment 2 Name", "Segment 2 Clock Time")));
        }

        [AvaloniaFact]
        public void The_sheet_chosen_for_a_chip_import_is_the_one_used()
        {
            Seed();
            string path = FilePath("c.xlsx");
            WriteSheets(path, ("One", [["First sheet"]]), ("Two", [["Bib", "Chip"]]));
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            BibChipAssociationWindow window = Show(BibChipAssociationWindow.NewWindow(MainWindow, importer, Db));
            Find<ComboBox>(window, "SheetsBox").SelectedIndex = 1;
            Pump();

            Assert.Equal(["Bib", "Chip"], Items<BibChipHeaderPart>(window, "HeaderListBox").Select(x => Find<TextBlock>(x, "HeaderLabel").Text));
        }

        [AvaloniaFact]
        public async Task A_chip_import_asks_about_a_linked_chip_with_a_space_after_it()
        {
            Seed();
            Db.AddBibChipAssociation(Ev.Identifier, [new BibChipAssociation { EventId = Ev.Identifier, Bib = "9", Chip = "1001" }]);
            string path = FilePath("linked.xlsx");
            WriteSheets(path, ("One", [["Bib", "Chip"], ["1", "1001 "]]));
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            BibChipAssociationWindow window = Show(BibChipAssociationWindow.NewWindow(MainWindow, importer, Db));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Assert.Equal("9", Assert.Single(Db.GetBibChips(Ev.Identifier)).Bib);
        }

        [AvaloniaFact]
        public async Task A_chip_import_adds_a_bibs_other_chips_when_one_is_already_linked()
        {
            Seed();
            Db.AddBibChipAssociation(Ev.Identifier, [new BibChipAssociation { EventId = Ev.Identifier, Bib = "9", Chip = "1001" }]);
            string path = FilePath("two.xlsx");
            WriteSheets(path, ("One", [["Bib", "Chip"], ["1", "1001"], ["1", "1002"]]));
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            BibChipAssociationWindow window = Show(BibChipAssociationWindow.NewWindow(MainWindow, importer, Db));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Assert.Equal([("9", "1001"), ("1", "1002")], Db.GetBibChips(Ev.Identifier).Select(x => (x.Bib, x.Chip)).OrderBy(x => x.Chip));
        }

        [AvaloniaFact]
        public async Task A_chip_import_leaves_out_bibs_with_spaces_or_punctuation_and_says_so()
        {
            AllowDialogs();
            Seed();
            Db.AddBibChipAssociation(Ev.Identifier, [new BibChipAssociation { EventId = Ev.Identifier, Bib = "9", Chip = "1001" }]);
            string path = FilePath("invalid.xlsx");
            WriteSheets(path, ("One", [["Bib", "Chip"], [" A12 ", " 2001 "], ["1 2", "2002"], ["#13", "2003"], ["1", "1001"]]));
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            BibChipAssociationWindow window = Show(BibChipAssociationWindow.NewWindow(MainWindow, importer, Db));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");
            await WaitUntil(() => OpenDialogs().Count > 0, because: "the bibs that weren't imported");

            Assert.Equal([("9", "1001"), ("A12", "2001")], Db.GetBibChips(Ev.Identifier).Select(x => (x.Bib, x.Chip)).OrderBy(x => x.Chip));
            // The linked chip and the invalid bibs are in the same dialog.
            string message = Find<TextBlock>(Assert.Single(OpenDialogs()), "MessageBox").Text!;
            Assert.Contains("already linked", message);
            Assert.Contains("Bib 1 2 - Chip 2002", message);
            Assert.Contains("Bib #13 - Chip 2003", message);
        }

        private async Task ImportLog(string name, LogImporter.Type type, int count, params string[] lines)
        {
            File.WriteAllLines(FilePath(name), lines);
            LogImporter importer = new(FilePath(name));
            importer.FindType();
            ImportLogWindow window = Show(ImportLogWindow.NewWindow(MainWindow, importer, Db));
            window.Import(type, TC.LOCATION_FINISH, 0, 0);
            // It closes when it's done. The reads are saved before that, but results may not be cleared yet.
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");
            Assert.Equal(count, SavedDb.GetChipReads(Ev.Identifier).Count);
        }

        [AvaloniaFact]
        public async Task An_ipico_log_from_a_reader_numbered_with_letters_is_imported()
        {
            Seed();
            await ImportLog("i.txt", LogImporter.Type.IPICO, 2, "aa0a058000000001010126061508000000FS", "aa0a058000000002010126061508010000FS");
            Assert.Equal(2, SavedDb.GetChipReads(Ev.Identifier).Count);
        }

        [AvaloniaFact]
        public async Task An_rfid_server_log_with_tabs_between_values_is_imported()
        {
            Seed();
            await ImportLog("r.txt", LogImporter.Type.RFID, 2, "058001\t2026-06-15 08:00:00.123", "058002\t2026-06-15 08:00:05.500");

            List<ChipRead> reads = [.. SavedDb.GetChipReads(Ev.Identifier).OrderBy(r => r.ChipNumber)];
            Assert.Equal(["058001", "058002"], reads.Select(r => r.ChipNumber));
            Assert.Equal(new DateTime(2026, 6, 15, 8, 0, 0, 123), reads[0].Time);
        }

        [AvaloniaFact]
        public async Task A_logs_dates_are_read_the_same_whatever_calendar_the_computer_uses()
        {
            Seed();
            System.Globalization.CultureInfo before = System.Globalization.CultureInfo.DefaultThreadCurrentCulture!;
            System.Globalization.CultureInfo current = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new("th-TH");
                System.Globalization.CultureInfo.CurrentCulture = new("th-TH");
                await ImportLog("t.txt", LogImporter.Type.RFID, 1, "058001\t2026-06-15 08:00:00.123");
            }
            finally
            {
                System.Globalization.CultureInfo.DefaultThreadCurrentCulture = before;
                System.Globalization.CultureInfo.CurrentCulture = current;
            }
            Assert.Equal(new DateTime(2026, 6, 15, 8, 0, 0, 123), Assert.Single(SavedDb.GetChipReads(Ev.Identifier)).Time);
        }

        [AvaloniaFact]
        public async Task A_saved_logs_entries_keep_what_was_set_by_hand()
        {
            Seed();
            string Line(int status, string chip, int second) => $"{status},{chip},{1465977600 + second},0,{1465977600 + second},0,1,R,B,0,,0,,0,,0";
            await ImportLog("c.csv", LogImporter.Type.CHRONOKEEP, 6,
                "status,chip_number,seconds,milliseconds,time_seconds,time_milliseconds,antenna,reader,box,log_index,rssi,is_rewind,reader_time,start_time,read_bib,type",
                Line(TC.CHIPREAD_STATUS_DNF, "DNF", 0), Line(TC.CHIPREAD_STATUS_DNS, "DNS", 1), Line(TC.CHIPREAD_STATUS_IGNORE, "IGNORE", 2),
                Line(TC.CHIPREAD_STATUS_DNF_IGNORE, "DNFI", 3), Line(TC.CHIPREAD_STATUS_DNS_IGNORE, "DNSI", 4), Line(TC.CHIPREAD_STATUS_USED, "USED", 5));

            Dictionary<string, int> saved = SavedDb.GetChipReads(Ev.Identifier).ToDictionary(x => x.ChipNumber, x => x.Status);
            Assert.Equal(TC.CHIPREAD_STATUS_DNF, saved["DNF"]);
            Assert.Equal(TC.CHIPREAD_STATUS_DNS, saved["DNS"]);
            Assert.Equal(TC.CHIPREAD_STATUS_IGNORE, saved["IGNORE"]);
            Assert.Equal(TC.CHIPREAD_STATUS_DNF_IGNORE, saved["DNFI"]);
            Assert.Equal(TC.CHIPREAD_STATUS_DNS_IGNORE, saved["DNSI"]);
            Assert.Equal(TC.CHIPREAD_STATUS_NONE, saved["USED"]);
        }

        [AvaloniaTheory]
        [InlineData(TC.CHIPREAD_STATUS_DNF, true)]
        [InlineData(TC.CHIPREAD_STATUS_NONE, false)]
        public async Task Importing_a_dnf_scores_everything_again(int status, bool again)
        {
            Seed();
            Participant p = AddParticipant(Ev.Identifier, Dist, "1");
            AddResult(p, 1, 1500);
            await ImportLog("c.csv", LogImporter.Type.CHRONOKEEP, SavedDb.GetChipReads(Ev.Identifier).Count + 1,
                "status,chip_number,seconds,milliseconds,time_seconds,time_milliseconds,antenna,reader,box,log_index,rssi,is_rewind,reader_time,start_time,read_bib,type",
                $"{status},,1465977600,0,1465977600,0,1,R,B,0,,0,,0,{p.Bib},1");

            Assert.Equal(again, SavedDb.GetTimingResults(Ev.Identifier).Count == 0);
        }

        private string[] Export(params string[] columns)
        {
            ExportResults window = Show(new ExportResults(MainWindow, Db));
            window.WriteResults([.. columns], FilePath("out.csv"));
            return [.. File.ReadAllLines(FilePath("out.csv")).Skip(1).Select(x => x.Replace("\"", ""))];
        }

        [AvaloniaFact]
        public void Someone_without_a_bib_isnt_given_an_unknown_chips_time()
        {
            Seed();
            Participant known = AddParticipant(Ev.Identifier, Dist, "5", first: "Known");
            Participant noBib = AddParticipant(Ev.Identifier, Dist, "", first: "NoBib");
            AddResult(known, 1, 1800);
            AddResult(null, 1, 3600, unknown: "Chip:U");

            string[] lines = Export("Bib", "First", "Clock Finish");
            Assert.Contains(lines, x => x.StartsWith("5,Known,0:30:00"));
            Assert.Contains(",NoBib,", lines);

            AddResult(noBib, 1, 2400);
            Assert.Contains(Export("Bib", "First", "Clock Finish"), x => x.StartsWith(",NoBib,0:40:00"));
        }

        [AvaloniaFact]
        public void A_backyard_export_counts_loops_and_leaves_out_dnfs()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_BACKYARD_ULTRA);
            Participant p = AddParticipant(Ev.Identifier, Dist, "5");
            foreach ((int occurrence, int segment) in new[] { (0, TC.SEGMENT_START), (1, TC.SEGMENT_FINISH), (2, TC.SEGMENT_START), (3, TC.SEGMENT_FINISH) })
            {
                AddResult(p, occurrence, occurrence * 1800, segment: segment, place: TC.TIMERESULT_DUMMYPLACE);
            }
            AddResult(p, 5, 9000, TC.TIMERESULT_STATUS_DNF);

            string[] columns = Assert.Single(Export("Bib", "Place", "Laps Completed", "Elapsed Time (Clock)", "Start")).Split(',');
            Assert.Equal(["5", "", "2"], columns[..3]);
            Assert.StartsWith("1:30:00", columns[3]);
            Assert.StartsWith("0:00:00", columns[4]);
            // Each loop's own time, rather than nothing.
            Assert.Equal(["0:30:00.000", "1:00:00.000"], Assert.Single(Export("Lap 1", "Lap 2")).Split(','));
        }

        [AvaloniaTheory]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA, TC.DISTANCE_TYPE_NORMAL, "08:50:00")]
        [InlineData(TC.EVENT_TYPE_DISTANCE, TC.DISTANCE_TYPE_NORMAL, "09:50:00")]
        [InlineData(TC.EVENT_TYPE_DISTANCE, TC.DISTANCE_TYPE_LATE, "09:50:00")]
        [InlineData(TC.EVENT_TYPE_DISTANCE, TC.DISTANCE_TYPE_EARLY, "08:55:00")]
        [InlineData(TC.EVENT_TYPE_TIME, TC.DISTANCE_TYPE_LATE, "08:55:00")]
        public void A_manual_net_time_counts_from_when_the_runner_started(int eventType, int type, string expected)
        {
            Seed(e => e.EventType = eventType);
            Dist.StartOffsetSeconds = 3600;
            Db.UpdateDistance(Dist);
            Distance theirs = Dist;
            if (type != TC.DISTANCE_TYPE_NORMAL)
            {
                theirs = new Distance("Linked", Ev.Identifier) { LinkedDistance = Dist.Identifier, Type = type, StartOffsetSeconds = 300 };
                Db.AddDistance(theirs);
            }
            AddParticipant(Ev.Identifier, theirs, "5");
            ManualEntryWindow window = Show(ManualEntryWindow.NewWindow(MainWindow, Db, [new TimingLocation(TC.LOCATION_FINISH, Ev.Identifier, "Finish", 1, 0)]));
            Find<TextBox>(window, "BibBox").Text = "5";
            Find<MaskedTextBox>(window, "TimeBox").Text = "00:50:00.000";
            Find<RadioButton>(window, "NetTimeButton").IsChecked = true;
            Click(Find<Button>(window, "Add"));

            Assert.Equal(expected, Db.GetChipReads(Ev.Identifier)[0].Time.ToString("HH:mm:ss"));
        }

        [AvaloniaFact]
        public void The_results_page_leaves_out_removed_runners_and_earlier_laps()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_TIME);
            Participant ann = AddParticipant(Ev.Identifier, Dist, "1", first: "Ann");
            Participant gone = AddParticipant(Ev.Identifier, Dist, "2", first: "Gone");
            Participant eve = AddParticipant(Ev.Identifier, Dist, "3", first: "<b>Eve</b>");
            gone.EventSpecific.Removed = "removed_removed";
            Db.UpdateParticipant(gone);
            AddResult(ann, 1, 600);
            AddResult(ann, 2, 1260);
            AddResult(gone, 1, 700);
            AddResult(eve, 1, 800);

            string html = ResultsPage.Html(Db, Ev);

            Assert.DoesNotContain("Gone", html);
            Assert.Equal(1, html.Split("Ann").Length - 1);
            Assert.Contains("0:21:00", html);
            Assert.DoesNotContain("<b>Eve", html);
            Assert.Contains("&lt;b&gt;Eve", html);
        }
    }
}
