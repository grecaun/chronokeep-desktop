using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.ChipAssignment;
using Chronokeep.UI.ChipAssignment.Parts;
using Chronokeep.UI.Import;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Timing;
using Chronokeep.UI.Timing.Import;
using Chronokeep.UI.Timing.Notifications;
using Chronokeep.UI.Util;
using ClosedXML.Excel;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// Excel participant imports, Chronokeep and IPICO timing logs, and the Chip Tool.
    /// </summary>
    public class MoreImportsAndToolsTests : UiTestBase
    {
        private string TempFile(string name) => Path.Combine(Path.GetDirectoryName(DbPath)!, name);

        private string WriteWorkbook()
        {
            string path = TempFile("people.xlsx");
            using XLWorkbook book = new();
            IXLWorksheet info = book.AddWorksheet("Info");
            info.Cell(1, 1).Value = "Race notes";
            IXLWorksheet runners = book.AddWorksheet("Runners");
            string[] headers = ["First", "Last", "Birthday", "Bib", "Distance"];
            for (int i = 0; i < headers.Length; i++)
            {
                runners.Cell(1, i + 1).Value = headers[i];
            }
            runners.Cell(2, 1).Value = "Ann";
            runners.Cell(2, 2).Value = "Alpha";
            runners.Cell(2, 3).Value = new DateTime(1990, 1, 2);
            runners.Cell(2, 4).Value = 1;
            runners.Cell(2, 5).Value = "5K";
            // Row 3 is left blank on purpose.
            runners.Cell(4, 1).Value = "Ben";
            runners.Cell(4, 2).Value = "Bravo";
            runners.Cell(4, 4).Value = 2;
            runners.Cell(4, 5).Value = "5K";
            book.SaveAs(path);
            return path;
        }

        [AvaloniaFact]
        public async Task Excel_imports_read_the_chosen_sheet_skip_blank_rows_and_store_dates()
        {
            Event e = AddEvent(makeCurrent: true);
            AddDistance(e.Identifier, "5K");
            ExcelImporter importer = new(WriteWorkbook());
            importer.FetchHeaders();
            ImportFileWindow window = Show(ImportFileWindow.NewWindow(MainWindow, importer, Db));
            ComboBox sheets = Find<ComboBox>(window, "SheetsBox");
            Assert.True(sheets.IsVisible);
            Assert.Equal(["Info", "Runners"], sheets.ItemsSource!.Cast<string>());

            sheets.SelectedIndex = 1;
            Pump();
            Control page = (Control)Find<ContentControl>(window, "Frame").Content!;
            List<HeaderPart> headers = [.. Find<ListBox>(page, "HeaderListBox").Items.OfType<HeaderPart>()];
            Assert.Equal("First", Find<TextBlock>(headers[0], "HeaderLabel").Text);

            Click(Find<Button>(window, "Done"));
            Click(Find<Button>(window, "Done"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Dictionary<string, Participant> people = Db.GetParticipants(e.Identifier).ToDictionary(p => p.FirstName);
            Assert.Equal(["Ann", "Ben"], people.Keys.Order());
            Assert.Equal(("1", "1990/01/02"), (people["Ann"].Bib, people["Ann"].Birthdate));
        }

        private ImportLogWindow OpenLog(string path)
        {
            LogImporter importer = new(path);
            importer.FindType();
            return Show(ImportLogWindow.NewWindow(MainWindow, importer, Db));
        }

        private static Control LogPage(ImportLogWindow window) => (Control)Find<UserControl>(window, "Frame").Content!;

        [AvaloniaFact]
        public async Task Ipico_logs_are_recognized_and_read()
        {
            Event e = AddEvent(makeCurrent: true);
            // aa, reader 01, chip 000000001234, 4 filler, yyMMddHHmmss, hundredths in hex (0x32 = 50 = 500 ms), check.
            string line = "aa" + "01" + "000000001234" + "0000" + "260615080001" + "32" + "00";
            string path = TempFile("ipico.log");
            File.WriteAllLines(path, [line]);
            ImportLogWindow window = OpenLog(path);
            Assert.Equal("IPICO", ((ComboBoxItem)Find<ComboBox>(LogPage(window), "TypeHolder").SelectedItem!).Content);

            Click(Find<Button>(LogPage(window), "NextButton"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            ChipRead read = Assert.Single(Db.GetChipReads(e.Identifier));
            Assert.Equal("1234", read.ChipNumber);
            Assert.Equal(new DateTime(2026, 6, 15, 8, 0, 1, 500), read.Time);
        }

        [AvaloniaFact]
        public async Task Chronokeep_logs_are_recognized_and_read()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipRead original = NewRead(e.Identifier, "1001", 75);
            string path = TempFile("chronokeep.csv");
            File.WriteAllLines(path, [
                "status,chip_number,seconds,milliseconds,time_seconds,time_milliseconds,antenna,reader,box,log_index,rssi,is_rewind,reader_time,start_time,read_bib,type",
                $"0,1001,{original.Seconds},{original.Milliseconds},{original.TimeSeconds},{original.TimeMilliseconds},1,1,Box A,7,-50,0,,0,,0",
            ]);
            ImportLogWindow window = OpenLog(path);
            Assert.Equal("CHRONOKEEP", ((ComboBoxItem)Find<ComboBox>(LogPage(window), "TypeHolder").SelectedItem!).Content);

            Click(Find<Button>(LogPage(window), "NextButton"));
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            ChipRead read = Assert.Single(Db.GetChipReads(e.Identifier));
            Assert.Equal(("1001", "Box A"), (read.ChipNumber, read.Box));
            Assert.Equal(original.Time, read.Time);
        }

        private static string RfidLine(int chip, string time) => $"1,{chip},1,\"2026-06-15 {time}";

        [AvaloniaFact]
        public async Task Clicking_import_twice_reads_the_log_once()
        {
            Event e = AddEvent(makeCurrent: true);
            const int count = 5000;
            DateTime start = new(2026, 6, 15, 8, 0, 0);
            string path = TempFile("rfid.csv");
            File.WriteAllLines(path, Enumerable.Range(0, count).Select(i => RfidLine(1000 + i, $"{start.AddSeconds(i):HH:mm:ss}.000\"")));
            ImportLogWindow window = OpenLog(path);
            Button import = Find<Button>(LogPage(window), "NextButton");

            Click(import);
            Click(import);
            await WaitUntil(() => !window.IsVisible, because: "the import to finish");

            Assert.False(import.IsEffectivelyEnabled);
            Assert.Equal(Enumerable.Range(0, count).Select(i => ($"{1000 + i}", start.AddSeconds(i))),
                Db.GetChipReads(e.Identifier).Select(r => (r.ChipNumber, r.Time)).Order());
        }

        [AvaloniaTheory]
        [InlineData("1,1002,1,\"2026-06-15 08:0")]
        [InlineData("1,1002")]
        public async Task A_line_cut_off_in_a_log_is_the_only_one_skipped(string cut)
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            string path = TempFile("rfid.csv");
            File.WriteAllLines(path, [RfidLine(1001, "08:00:01.000\""), cut, RfidLine(1003, "08:00:03.000\""), RfidLine(1004, "08:00:04.000\"")]);
            ImportLogWindow window = OpenLog(path);

            Click(Find<Button>(LogPage(window), "NextButton"));

            await WaitForDialog("1 line in the log");
            Assert.Equal(["1001", "1003", "1004"], Db.GetChipReads(e.Identifier).Select(r => r.ChipNumber).Order());
        }

        private ChipTool OpenChipTool() => Show(ChipTool.NewWindow(MainWindow, Db));

        private static List<TagRangePart> Ranges(ChipTool tool) =>
            [.. Find<ListBox>(tool, "CorrelationBox").Items.OfType<TagRangePart>()];

        private static void SetRange(TagRangePart range, int startBib, int endBib, int startChip)
        {
            Find<TextBox>(range, "StartBib").Text = startBib.ToString();
            Find<TextBox>(range, "EndBib").Text = endBib.ToString();
            Find<TextBox>(range, "StartChip").Text = startChip.ToString();
            Pump();
        }

        private List<(string Bib, string Chip)> Chips(Event e) =>
            [.. Db.GetBibChips(e.Identifier).Select(b => (b.Bib, b.Chip)).OrderBy(b => int.Parse(b.Bib))];

        [AvaloniaFact]
        public void Chip_tool_links_a_range_of_bibs_to_consecutive_chips()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipTool tool = OpenChipTool();
            TagRangePart range = Assert.Single(Ranges(tool));

            SetRange(range, 1, 3, 1001);
            Assert.Equal("1003", Find<TextBlock>(range, "EndChip").Text);
            Click(Find<Button>(tool, "SaveButton"));

            Assert.Equal([("1", "1001"), ("2", "1002"), ("3", "1003")], Chips(e));
            Assert.True(tool.ImportComplete);
            Assert.False(tool.IsVisible);
        }

        [AvaloniaTheory]
        [InlineData("SaveButton", 1)]
        [InlineData("CancelButton", 0)]
        public async Task Using_the_chip_tool_recalculates_results_only_when_saved(string button, int recalculations)
        {
            Event e = AddEvent(makeCurrent: true);
            ShowMainWindow();
            ChipAssignmentPage page = new(MainWindow, Db);
            Host(page);
            await Settle();

            Click(Find<Button>(page, "UseTool"));
            ChipTool tool = AddedWindow<ChipTool>();
            SetRange(Assert.Single(Ranges(tool)), 1, 3, 1001);
            Click(Find<Button>(tool, button));
            await Settle();
            page.Closing();

            Assert.Equal(recalculations, MainWindow.NotifyTimingWorkerCalls);
            Assert.Equal(recalculations * 3, Chips(e).Count);
        }

        [AvaloniaFact]
        public void Log_files_for_each_location_stay_in_the_chosen_folder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "logs");

            Assert.Equal(Path.Combine(folder, "startfinish-2026 Race Log.csv"),
                LogExporter.LocationPath(Path.Combine(folder, "2026 Race Log.csv"), "Start/Finish", []));
        }

        [AvaloniaFact]
        public void Chip_tool_new_ranges_continue_after_the_last_one()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipTool tool = OpenChipTool();
            SetRange(Ranges(tool)[0], 1, 3, 1001);

            Click(Find<Button>(tool, "AddRangeButton"));
            TagRangePart next = Ranges(tool)[1];
            Assert.Equal(("4", "1004"), (Find<TextBox>(next, "StartBib").Text, Find<TextBox>(next, "StartChip").Text));
            Find<TextBox>(next, "EndBib").Text = "5";
            Pump();
            Click(Find<Button>(tool, "SaveButton"));

            Assert.Equal(5, Chips(e).Count);
            Assert.Equal(("5", "1005"), Chips(e)[^1]);
        }

        [AvaloniaFact]
        public void Chip_tool_refuses_overlapping_or_backwards_ranges()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipTool tool = OpenChipTool();
            SetRange(Ranges(tool)[0], 1, 10, 1001);
            Click(Find<Button>(tool, "AddRangeButton"));
            SetRange(Ranges(tool)[1], 5, 15, 2001);

            Click(Find<Button>(tool, "SaveButton"));
            Assert.Empty(Chips(e));
            Assert.True(tool.IsVisible);

            Click(Find<Button>(Ranges(tool)[1], "Remove"));
            SetRange(Ranges(tool)[0], 10, 1, 1001);
            Click(Find<Button>(tool, "SaveButton"));
            Assert.Empty(Chips(e));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Chip_tool_asks_before_replacing_chips(bool replace)
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            // Capitals and zeros at the start don't matter, and one that already has the same bib isn't replaced.
            Db.AddBibChipAssociation(e.Identifier, [new() { Bib = "50", Chip = "01001" }, new() { Bib = "2", Chip = "1002" }]);
            ChipTool tool = OpenChipTool();
            SetRange(Ranges(tool)[0], 1, 3, 1001);

            Click(Find<Button>(tool, "SaveButton"));
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.EndsWith("Replace it?\nChip 1001 - Bib 50 to Bib 1", DialogText(box));
            Assert.Equal(2, Chips(e).Count);
            Answer(box, replace);
            Pump();

            Assert.Equal(replace ? ["1", "2", "3"] : ["2", "50"], Chips(e).Select(x => x.Bib));
            Assert.Equal(replace, tool.ImportComplete);
            Assert.Equal(!replace, tool.IsVisible);
        }

        [AvaloniaFact]
        public void Chip_tool_lists_only_some_of_the_chips_it_would_replace()
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            Db.AddBibChipAssociation(e.Identifier, [.. Enumerable.Range(1, 12).Select(x => new BibChipAssociation { Bib = $"{x + 100}", Chip = $"{x}" })]);
            ChipTool tool = OpenChipTool();
            SetRange(Ranges(tool)[0], 1, 12, 1);

            Click(Find<Button>(tool, "SaveButton"));

            string text = DialogText(Assert.Single(OpenDialogs()));
            Assert.Contains("Chip 10 - Bib 110 to Bib 10\nand 2 more", text);
            Assert.DoesNotContain("Chip 11", text);
        }

        [AvaloniaFact]
        public void Chip_tool_cancel_saves_nothing()
        {
            Event e = AddEvent(makeCurrent: true);
            ChipTool tool = OpenChipTool();
            SetRange(Ranges(tool)[0], 1, 3, 1001);

            Click(Find<Button>(tool, "CancelButton"));

            Assert.Empty(Chips(e));
            Assert.False(tool.ImportComplete);
        }
    }
}
