using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

        private async Task ImportLog(string name, LogImporter.Type type, int count, params string[] lines)
        {
            File.WriteAllLines(FilePath(name), lines);
            LogImporter importer = new(FilePath(name));
            importer.FindType();
            ImportLogWindow window = Show(ImportLogWindow.NewWindow(MainWindow, importer, Db));
            window.Import(type, TC.LOCATION_FINISH, 0, 0);
            await WaitUntil(() => SavedDb.GetChipReads(Ev.Identifier).Count == count, because: $"{count} reads");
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

        [AvaloniaFact]
        public void Emails_go_once_to_each_person_who_finished()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_TIME);
            Participant ann = AddParticipant(Ev.Identifier, Dist, "1", first: "Ann");
            Participant dnf = AddParticipant(Ev.Identifier, Dist, "2", first: "Dnf");
            Participant dns = AddParticipant(Ev.Identifier, Dist, "3", first: "Dns");
            Participant gone = AddParticipant(Ev.Identifier, Dist, "4", first: "Gone");
            gone.EventSpecific.Removed = "removed_removed";
            Db.UpdateParticipant(gone);
            AddResult(ann, 1, 600);
            AddResult(ann, 2, 1260);
            AddResult(dnf, 1, 700, TC.TIMERESULT_STATUS_DNF);
            AddResult(dns, 1, 700, TC.TIMERESULT_STATUS_DNS);
            AddResult(gone, 1, 700);
            AddResult(null, 1, 700, unknown: "Chip:U");

            TimeResult only = Assert.Single(ResultEmails.GetResults(Db.GetFinishTimes(Ev.Identifier)));

            Assert.Equal(("1", 2), (only.Bib, only.Occurrence));
        }

        [AvaloniaTheory]
        [InlineData(0, 0, "no new emails")]
        [InlineData(2, 0, "Emails sent.")]
        [InlineData(2, 1, "2 sent, 1 unable")]
        public void The_message_after_emailing_says_what_happened(int sent, int failed, string expected) =>
            Assert.Contains(expected, ResultEmails.Message(sent, failed));

        [AvaloniaTheory]
        [InlineData(false, "Emails not sent. Check the Mailgun settings")]
        [InlineData(true, "Emails not sent. Unable to get the list")]
        public async Task Emails_arent_sent_without_credentials_or_the_unsubscribed_list(bool credentials, string expected)
        {
            Seed();
            AllowDialogs();
            if (credentials)
            {
                Db.SetAppSetting(Constants.Settings.MAILGUN_FROM_NAME, "Race");
                Db.SetAppSetting(Constants.Settings.MAILGUN_FROM_EMAIL, "race@example.com");
                Db.SetAppSetting(Constants.Settings.MAILGUN_API_KEY, "key");
                Db.SetAppSetting(Constants.Settings.MAILGUN_API_URL, "example.invalid");
            }
            Func<ApiObject?, Task<bool>> real = ResultEmails.UpdateBannedEmails;
            ResultEmails.UpdateBannedEmails = _ => Task.FromResult(false);
            try
            {
                TimingPage page = new(MainWindow, Db);
                Host(page);
                Click(Find<Button>(page, "SendEmailsButton"));
                await WaitForDialog(expected);
                await WaitUntil(() => ContentText(Find<Button>(page, "SendEmailsButton")) == "Send Emails");
            }
            finally
            {
                ResultEmails.UpdateBannedEmails = real;
            }
        }
    }
}
