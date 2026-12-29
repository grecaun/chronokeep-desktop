using Chronokeep.IO;
using ClosedXML.Excel;

namespace Chronokeep.Test.IO
{
    /// <summary>Gives each test its own temp folder for sample files.</summary>
    public abstract class FileTestBase : IDisposable
    {
        protected readonly string Dir = Path.Combine(Path.GetTempPath(), "chronokeep-tests", Guid.NewGuid().ToString("N"));

        protected FileTestBase()
        {
            Directory.CreateDirectory(Dir);
            // Log.E appends to the error log, which the app sets up at startup.
            Helpers.Globals.ErrorLogPath = Path.Combine(Dir, "error_log.txt");
        }

        protected string WriteFile(string name, string contents)
        {
            string path = Path.Combine(Dir, name);
            File.WriteAllText(path, contents);
            return path;
        }

        public void Dispose()
        {
            try { Directory.Delete(Dir, true); } catch (IOException) { }
            GC.SuppressFinalize(this);
        }
    }

    public class CsvImporterTests : FileTestBase
    {
        private ImportData Import(string contents)
        {
            CsvImporter importer = new(WriteFile("people.csv", contents));
            importer.FetchHeaders();
            importer.FetchData();
            return importer.Data!;
        }

        [Fact]
        public void Headers_GetABlankFirstColumn()
        {
            var data = Import("First,Last,Bib\nJane,Runner,1\n");
            Assert.Equal(["", "First", "Last", "Bib"], data.Headers);
            Assert.Equal(4, data.GetNumHeaders());
            Assert.Equal(ImportData.FileType.CSV, data.Type);
        }

        [Fact]
        public void Rows_AreSplitIntoColumns()
        {
            var data = Import("First,Last,Bib\nJane,Runner,1\nJohn,Walker,2\n");
            Assert.Equal(2, data.Data.Count);
            Assert.Equal(["", "Jane", "Runner", "1"], data.Data[0]);
            Assert.Equal(["", "John", "Walker", "2"], data.Data[1]);
        }

        [Fact]
        public void EmptyFields_AreKept()
        {
            var data = Import("First,Middle,Last\nJane,,Runner\n");
            Assert.Equal(["", "Jane", "", "Runner"], data.Data[0]);
        }

        [Fact]
        public void QuotedFieldWithComma_StaysOneColumn()
        {
            var data = Import("Last,First,Bib\n\"Runner, Jr\",Jane,1\n");
            Assert.Equal(["", "Runner, Jr", "Jane", "1"], data.Data[0]);
        }

        [Fact]
        public void QuotedFieldWithCommaAtEndOfLine_StaysOneColumn()
        {
            var data = Import("Bib,First,Address\n1,Jane,\"1 Main St, Apt 4\"\n");
            Assert.Equal(["", "1", "Jane", "1 Main St, Apt 4"], data.Data[0]);
        }

        [Fact]
        public void DoubledQuotesInsideQuotedValue_BecomeAQuote()
        {
            var data = Import("Bib,Nickname\n1,\"Jane \"\"Speedy\"\" Runner\"\n");
            Assert.Equal(["", "1", "Jane \"Speedy\" Runner"], data.Data[0]);
        }

        [Fact]
        public void WindowsLineEndings_AreHandled()
        {
            var data = Import("First,Last\r\nJane,Runner\r\n");
            Assert.Equal(["", "First", "Last"], data.Headers);
            Assert.Equal(["", "Jane", "Runner"], data.Data[0]);
        }

        [Fact]
        public void SurroundingWhitespace_IsTrimmed()
        {
            var data = Import(" First , Last \n Jane , Runner \n");
            Assert.Equal(["", "First", "Last"], data.Headers);
            Assert.Equal(["", "Jane", "Runner"], data.Data[0]);
        }

        [Fact]
        public void QuotedValues_CanHoldLineBreaks()
        {
            var data = Import("Bib,Comments,Distance\n1,\"Says hi,\nthen leaves\",5K\n2,Quiet,10K\n");
            Assert.Equal(2, data.Data.Count);
            Assert.Equal(["", "1", "Says hi,\nthen leaves", "5K"], data.Data[0]);
            Assert.Equal(["", "2", "Quiet", "10K"], data.Data[1]);
        }

        [Fact]
        public void QuotedValues_CanHoldWindowsLineBreaksAndSeveralLines()
        {
            var data = Import("Bib,Comments\r\n1,\"one\r\ntwo\r\n\r\nfour\"\r\n2,next\r\n");
            Assert.Equal(2, data.Data.Count);
            Assert.Equal(["", "1", "one\ntwo\n\nfour"], data.Data[0]);
            Assert.Equal(["", "2", "next"], data.Data[1]);
        }

        [Fact]
        public void QuoteInsideAnUnquotedValue_IsJustPartOfIt()
        {
            // A stray quote mid-value (inches here) doesn't start a quoted value, so it can't swallow later rows.
            var data = Import("Bib,Height,Name\n1,5'10\",Jane\n2,6',John\n");
            Assert.Equal(2, data.Data.Count);
            Assert.Equal(["", "1", "5'10\"", "Jane"], data.Data[0]);
            Assert.Equal(["", "2", "6'", "John"], data.Data[1]);
        }

        [Theory]
        [InlineData("Bib,Name\n1,Ann\n2,\"Jane\n3,John\n", 3)]
        [InlineData("Bib,\"Name\n1,Ann\n", 1)]
        // The next quoted value closes it.
        [InlineData("Bib,Name,City\n1,\"Jane,Town\n2,John,\"Town, ST\"\n3,Ann,Town\n", 2)]
        // Lines are counted the way a text editor does.
        [InlineData("Bib,Name\n1,\"Two\nLines\"\n\n2,\"Jane\n", 5)]
        public void UnclosedQuote_ImportsNothingAndSaysWhere(string contents, int line)
        {
            InvalidDataException error = Assert.Throws<InvalidDataException>(() => Import(contents));
            Assert.StartsWith($"Line {line} of the file has a quote", error.Message);
            // The file isn't left open.
            using FileStream file = new(Path.Combine(Dir, "people.csv"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        [Fact]
        public void TextAfterQuotesOnOneLine_IsStillRead()
        {
            var data = Import("Bib,Name\n1,\"Bob\" Smith\n2,John\n");
            Assert.Equal(["", "1", "Bob Smith"], data.Data[0]);
            Assert.Equal(["", "2", "John"], data.Data[1]);
        }

        [Fact]
        public void ByteOrderMark_IsNotPartOfTheFirstHeader()
        {
            string path = Path.Combine(Dir, "bom.csv");
            File.WriteAllText(path, "Bib,Name\n1,José\n", new System.Text.UTF8Encoding(true));
            CsvImporter importer = new(path);
            importer.FetchHeaders();
            importer.FetchData();
            Assert.Equal(["", "Bib", "Name"], importer.Data!.Headers);
            Assert.Equal(["", "1", "José"], importer.Data.Data[0]);
        }

        [Fact]
        public void GetDistanceNames_ReturnsDistinctTrimmedValues()
        {
            var data = Import("Bib,Distance\n1,5K\n2, 5K\n3,10K\n4,\n");
            Assert.Equal(["10K", "5K"], data.GetDistanceNames(2).Order());
        }
    }

    public class LogImporterTests : FileTestBase
    {
        private LogImporter.Type Detect(string firstLine)
        {
            LogImporter importer = new(WriteFile("log.txt", firstLine + "\n"));
            importer.FindType();
            importer.Finish();
            return importer.Kind;
        }

        [Theory]
        [InlineData("1,058001,1,\"2026-06-15 08:00:00.123\"", LogImporter.Type.RFID)]
        [InlineData("1,058001,1,\"8:00:00.123\"", LogImporter.Type.RFID)]
        [InlineData("058001\t2026-06-15 08:00:00.123", LogImporter.Type.RFID)]
        [InlineData("aa010580001234560000260615080000 0aff", LogImporter.Type.CUSTOM)]
        [InlineData("aa01058000123456000026061508000000aff", LogImporter.Type.IPICO)]
        [InlineData("status,chip_number,seconds,milliseconds,time_seconds,time_milliseconds,antenna,reader,box,log_index,rssi,is_rewind,reader_time,start_time,read_bib,type", LogImporter.Type.CHRONOKEEP)]
        [InlineData("Bib,Time", LogImporter.Type.CUSTOM)]
        public void FindType_RecognizesLogFormats(string firstLine, LogImporter.Type expected)
        {
            Assert.Equal(expected, Detect(firstLine));
        }

        [Fact]
        public void FindType_KeepsFirstLineAsHeaders()
        {
            LogImporter importer = new(WriteFile("log.csv", "Bib,Time\n1,8:00:00\n"));
            importer.FindType();
            importer.FetchData();
            Assert.Equal(["", "Bib", "Time"], importer.Data!.Headers);
            Assert.Single(importer.Data.Data);
        }
    }

    public class ExcelImporterTests : FileTestBase
    {
        private string Workbook(Action<IXLWorksheet> fill, string sheet = "People", Action<XLWorkbook>? more = null)
        {
            string path = Path.Combine(Dir, "people.xlsx");
            using XLWorkbook wb = new();
            fill(wb.Worksheets.Add(sheet));
            more?.Invoke(wb);
            wb.SaveAs(path);
            return path;
        }

        private static ImportData Import(string path, int sheet = 1)
        {
            ExcelImporter importer = new(path);
            importer.ChangeSheet(sheet);
            importer.FetchHeaders();
            importer.FetchData();
            return importer.Data!;
        }

        private static void Row(IXLWorksheet ws, int row, params object?[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] != null)
                {
                    ws.Cell(row, i + 1).Value = XLCellValue.FromObject(values[i]);
                }
            }
        }

        [Fact]
        public void ReadsHeadersAndRows()
        {
            var data = Import(Workbook(ws =>
            {
                Row(ws, 1, "First", "Last", "Bib");
                Row(ws, 2, "Jane", "Runner", 101);
                Row(ws, 3, "John", "Walker", 102);
            }));

            Assert.Equal(["", "First", "Last", "Bib"], data.Headers);
            Assert.Equal(ImportData.FileType.EXCEL, data.Type);
            Assert.Equal(2, data.Data.Count);
            Assert.Equal(["", "Jane", "Runner", "101"], data.Data[0]);
        }

        [Fact]
        public void BlankCellsInsideARow_StayBlank()
        {
            var data = Import(Workbook(ws =>
            {
                Row(ws, 1, "First", "Middle", "Last");
                Row(ws, 2, "Jane", null, "Runner");
                Row(ws, 3, "John", "Q", "Walker");
            }));
            Assert.Equal(["", "Jane", "", "Runner"], data.Data[0]);
        }

        [Fact]
        public void BlankRowInTheMiddle_DoesNotDropLaterRows()
        {
            var data = Import(Workbook(ws =>
            {
                Row(ws, 1, "First", "Bib");
                Row(ws, 2, "Jane", 1);
                Row(ws, 4, "John", 2);
            }));
            Assert.Contains(data.Data, r => r[1] == "John");
            Assert.Equal(2, data.Data.Count);   // the blank row itself isn't imported
        }

        [Fact]
        public void EmptyColumn_DoesNotDropColumnsAfterIt()
        {
            var data = Import(Workbook(ws =>
            {
                Row(ws, 1, "First", "Last", null, "Bib");
                Row(ws, 2, "Jane", "Runner", null, 1);
            }));
            Assert.Equal(5, data.GetNumHeaders());
            Assert.Equal("1", data.Data[0][4]);
        }

        [Fact]
        public void SheetNames_AndChangeSheet()
        {
            string path = Workbook(ws => Row(ws, 1, "Ignore"), "Cover", wb =>
            {
                var people = wb.Worksheets.Add("People");
                Row(people, 1, "First", "Bib");
                Row(people, 2, "Jane", 1);
            });

            ExcelImporter importer = new(path);
            Assert.Equal(["Cover", "People"], importer.SheetNames);
            importer.Finish();

            var data = Import(path, sheet: 2);
            Assert.Equal(["", "First", "Bib"], data.Headers);
            Assert.Equal("Jane", data.Data[0][1]);
        }
    }

    public class ExporterTests : FileTestBase
    {
        [Fact]
        public void CsvExporter_QuotesOnlyValuesThatNeedIt()
        {
            string path = Path.Combine(Dir, "out.csv");
            CsvExporter exporter = new();
            exporter.SetData(["Bib", "Name", "Time", "Note"],
                [[1, "Runner, Jane", "0:25:00", "Said \"hi\""], [2, "John Walker", "0:26:00", null!]]);

            exporter.ExportData(path);

            Assert.Equal(
                "Bib,Name,Time,Note\r\n" +
                "1,\"Runner, Jane\",0:25:00,\"Said \"\"hi\"\"\"\r\n" +
                "2,John Walker,0:26:00,\r\n",
                File.ReadAllText(path));
            Assert.Equal(Helpers.Utils.FileType.CSV, exporter.FileType());
        }

        [Theory]
        [InlineData("plain", "plain")]
        [InlineData("", "")]
        [InlineData(null, "")]
        [InlineData("a,b", "\"a,b\"")]
        [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
        [InlineData("two\nlines", "\"two\nlines\"")]
        [InlineData("back\rslash", "\"back\rslash\"")]
        [InlineData(" padded", "\" padded\"")]
        [InlineData("padded ", "\"padded \"")]
        [InlineData("O'Brien", "O'Brien")]
        public void CsvExporter_Field_QuotesAndDoublesQuotesOnlyWhenNeeded(string? value, string expected)
        {
            Assert.Equal(expected, CsvExporter.Field(value));
        }

        [Fact]
        public void CsvExporter_OutputImportsBackUnchanged()
        {
            string path = Path.Combine(Dir, "round.csv");
            CsvExporter exporter = new();
            string[] row = ["7", "Runner, Jane", "Said \"hi\",\nthen left", "O'Brien", "José"];
            exporter.SetData(["Bib", "Name", "Note", "Last", "Accent"], [[.. row], ["8", "Next", "", "", ""]]);
            exporter.ExportData(path);

            CsvImporter importer = new(path);
            importer.FetchHeaders();
            importer.FetchData();
            Assert.Equal(["", "Bib", "Name", "Note", "Last", "Accent"], importer.Data!.Headers);
            Assert.Equal(2, importer.Data.Data.Count);
            Assert.Equal(["", .. row], importer.Data.Data[0]);
            Assert.Equal("Next", importer.Data.Data[1][2]);
        }

        [Fact]
        public void CsvExporter_WritesUtf8WithAByteOrderMark()
        {
            string path = Path.Combine(Dir, "bom.csv");
            CsvExporter exporter = new();
            exporter.SetData(["Name"], [["José"]]);
            exporter.ExportData(path);

            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            Assert.Equal("Name\r\nJosé\r\n", new System.Text.UTF8Encoding(false).GetString(bytes[3..]));
        }

        [Fact]
        public void ExcelExporter_WritesTextCellsThatImportBack()
        {
            string path = Path.Combine(Dir, "out.xlsx");
            ExcelExporter exporter = new();
            exporter.SetData(["Bib", "Name", "Time"], [[1, "Jane Runner", "0:25:00"], [2, null!, "0:26:00"]]);

            exporter.ExportData(path);

            using (XLWorkbook wb = new(path))
            {
                var cell = wb.Worksheet(1).Cell(2, 1);
                Assert.True(cell.Value.IsText);
                Assert.Equal("1", cell.GetString());
            }
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            importer.FetchData();
            Assert.Equal(["", "Bib", "Name", "Time"], importer.Data!.Headers);
            Assert.Equal(["", "2", "", "0:26:00"], importer.Data.Data[1]);
            Assert.Equal(Helpers.Utils.FileType.EXCEL, exporter.FileType());
        }
    }
}

namespace Chronokeep.Test.IO
{
    /// <summary>Files as they really arrive: odd encodings, Excel dates, ragged rows, repeated headers and big files.</summary>
    public class ImportEdgeCaseTests : FileTestBase
    {
        private string WriteBytes(string name, byte[] bytes)
        {
            string path = Path.Combine(Dir, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static ImportData ImportCsv(string path)
        {
            CsvImporter importer = new(path);
            importer.FetchHeaders();
            importer.FetchData();
            return importer.Data!;
        }

        private static ImportData ImportExcel(string path)
        {
            ExcelImporter importer = new(path);
            importer.FetchHeaders();
            importer.FetchData();
            return importer.Data!;
        }

        [Fact]
        public void A_utf8_file_with_a_byte_order_mark_reads_its_first_header_cleanly()
        {
            string path = WriteBytes("bom.csv", [.. new byte[] { 0xEF, 0xBB, 0xBF }, .. System.Text.Encoding.UTF8.GetBytes("Bib,First\n1,José\n")]);

            ImportData data = ImportCsv(path);

            Assert.Equal(["", "Bib", "First"], data.Headers);
            Assert.Equal("José", data.Data.Single()[2]);
        }

        [Fact]
        public void A_file_saved_in_the_windows_encoding_keeps_its_accents()
        {
            // Excel's plain "CSV" saves in the Windows code page, not UTF-8.
            string path = WriteBytes("ansi.csv", System.Text.Encoding.Latin1.GetBytes("Bib,First,Last\n1,José,Muñoz\n"));

            ImportData data = ImportCsv(path);

            Assert.Equal(["José", "Muñoz"], data.Data.Single()[2..]);
        }

        [Fact]
        public void A_file_saved_in_the_windows_encoding_keeps_its_curly_apostrophes()
        {
            // 0x92 is a curly apostrophe in the Windows code page.
            string path = WriteBytes("quotes.csv", [.. "Bib,Last\n1,O"u8, 0x92, .. "Brien\n"u8]);

            Assert.Equal("O\u2019Brien", ImportCsv(path).Data.Single()[2]);
        }

        [Fact]
        public void A_short_row_is_padded_to_the_headers()
        {
            string path = WriteFile("short.csv", "Bib,First,Last,Phone\n1,Ann,Alpha\n2,Ben,Bravo,555-0100\n");

            ImportData data = ImportCsv(path);

            Assert.All(data.Data, row => Assert.Equal(data.Headers.Length, row.Length));
            Assert.Equal("", data.Data[0][4]);
        }

        [Fact]
        public void Repeated_header_names_keep_every_column()
        {
            string path = WriteFile("dupes.csv", "Bib,Phone,Phone\n1,555-0100,555-0101\n");

            ImportData data = ImportCsv(path);

            Assert.Equal(["", "Bib", "Phone", "Phone"], data.Headers);
            Assert.Equal(["555-0100", "555-0101"], data.Data.Single()[2..]);
        }

        [Fact]
        public void A_large_file_imports_every_row()
        {
            System.Text.StringBuilder csv = new("Bib,First,Last\n");
            for (int i = 1; i <= 20000; i++)
            {
                csv.Append(i).Append(",First").Append(i).Append(",Last").Append(i).Append('\n');
            }
            string path = WriteFile("large.csv", csv.ToString());

            ImportData data = ImportCsv(path);

            Assert.Equal(20000, data.Data.Count);
            Assert.Equal(["20000", "First20000", "Last20000"], data.Data[^1][1..]);
        }

        [Theory]
        [InlineData("en-US")]
        [InlineData("de-DE")]
        [InlineData("fi-FI")]
        public void Excel_date_cells_import_as_year_month_day(string culture)
        {
            string path = Path.Combine(Dir, "dates.xlsx");
            using (XLWorkbook wb = new())
            {
                IXLWorksheet ws = wb.Worksheets.Add("People");
                ws.Cell(1, 1).Value = "Bib";
                ws.Cell(1, 2).Value = "Birthday";
                ws.Cell(1, 3).Value = "Distance";
                ws.Cell(2, 1).Value = 42;
                ws.Cell(2, 2).Value = new DateTime(1990, 1, 2);
                ws.Cell(2, 3).Value = 3.1;
                wb.SaveAs(path);
            }

            ImportData data = Chronokeep.Test.Timing.CultureScope.In(culture, () => ImportExcel(path));

            Assert.Equal(["42", "1990/01/02", "3.1"], data.Data.Single()[1..]);
        }
    }
}
