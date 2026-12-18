using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Network;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.ChipAssignment;
using Chronokeep.UI.ChipAssignment.Parts;
using Chronokeep.UI.Export;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Fixes from the sixth look through the program: exports, certificates and the local web pages.</summary>
    public class SixthSweepFixTests : UiTestBase
    {
        private string FilePath(string name) => Path.Combine(Path.GetDirectoryName(DbPath)!, name);

        private static TimeResult Result(Event e, Participant p, long seconds, int place, int status = TC.TIMERESULT_STATUS_PROCESSED,
            int segment = TC.SEGMENT_FINISH, int occurrence = 1, long? chipSeconds = null, int location = TC.LOCATION_FINISH) =>
            new(e.Identifier, TC.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier, location, segment, occurrence, seconds, 0,
                TimeResult.BibToIdentifier(p.Bib), chipSeconds ?? seconds, 0, DateTime.Now.AddSeconds(seconds), p.Bib, status, "") { Place = place };

        private async Task<string> Page(string path)
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            HttpServer server = new(Db, port, "localhost");
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };
            try
            {
                // A page with nothing to show may answer "not found", and its body is still empty.
                using HttpResponseMessage response = await client.GetAsync($"http://localhost:{port}/{path}");
                return await response.Content.ReadAsStringAsync();
            }
            finally
            {
                server.Stop();
            }
        }

        private Event KeptAndRemoved()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier, "5K");
            AddDistance(e.Identifier, "10K");
            Participant kept = AddParticipant(e.Identifier, d, "1", first: "Kept");
            Participant gone = AddParticipant(e.Identifier, d, "2", first: "Gone");
            Db.AddTimingResults([Result(e, kept, 1500, 1), Result(e, gone, 1400, TC.TIMERESULT_DUMMYPLACE)]);
            gone.EventSpecific.Removed = "removed_removed";
            Db.UpdateParticipant(gone);
            return e;
        }

        [AvaloniaTheory]
        [InlineData(OutputType.RunSignup)]
        [InlineData(OutputType.UltraSignup)]
        [InlineData(OutputType.Boston)]
        [InlineData(OutputType.Abbott)]
        public void Distance_exports_leave_out_people_removed_from_registration(OutputType type)
        {
            KeptAndRemoved();
            string path = FilePath("export.csv");
            ExportDistanceResults window = Show(new ExportDistanceResults(MainWindow, Db, type));

            switch (type)
            {
                case OutputType.RunSignup: window.SaveRunSignupInternal("5K", path); break;
                case OutputType.UltraSignup: window.SaveUltraSignupInternal("5K", path); break;
                case OutputType.Boston: window.SaveBostonInternal("5K", path, ".csv"); break;
                default: window.SaveAbbotInternal("5K", path, ".csv"); break;
            }

            string file = File.ReadAllText(path);
            Assert.Contains("Kept", file);
            Assert.DoesNotContain("Gone", file);
        }

        [AvaloniaFact]
        public void Export_results_leaves_out_people_removed_from_registration()
        {
            KeptAndRemoved();
            string path = FilePath("results.csv");

            Show(new ExportResults(MainWindow, Db)).WriteResults(["Bib", "First", "Chip Finish"], path);

            Assert.Equal(["Bib,First,Chip Finish", "1,Kept,0:25:00.000"], File.ReadAllLines(path).Where(x => x.Length > 0));
        }

        [AvaloniaFact]
        public void Export_results_puts_an_unknown_bibs_time_under_its_segment()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier, "5K");
            int one = Db.AddTimingLocation(new TimingLocation(e.Identifier, "Mile 1"));
            int two = Db.AddTimingLocation(new TimingLocation(e.Identifier, "Mile 2"));
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, one, 1, 0, 1, 1, "Mile 1", "", ""));
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, two, 1, 0, 2, 1, "Mile 2", "", ""));
            int segment = Db.GetSegments(e.Identifier).Single(x => x.Name == "Mile 2").Identifier;
            Db.AddChipReads([new ChipRead(e.Identifier, two, "99", DateTime.Now, TC.CHIPREAD_STATUS_NONE)]);
            int read = Db.GetChipReads(e.Identifier).Single().ReadId;
            Db.AddTimingResult(new TimeResult(e.Identifier, read, TC.TIMERESULT_DUMMYPERSON, two, segment, 1, 1300, 0, "Bib:99", 1300, 0,
                DateTime.Now, "99", TC.TIMERESULT_STATUS_PROCESSED, ""));
            string path = FilePath("segments.csv");

            Show(new ExportResults(MainWindow, Db)).WriteResults(["Bib", "Segment 1 Name", "Segment 2 Name", "Segment 2 Clock Time"], path);

            Assert.Equal("99,,Mile 2,0:21:40.000", File.ReadAllLines(path)[1]);
        }

        [AvaloniaFact]
        public async Task Submitting_an_export_without_a_distance_asks_for_one()
        {
            AllowDialogs();
            KeptAndRemoved();
            ExportDistanceResults window = Show(new ExportDistanceResults(MainWindow, Db, OutputType.RunSignup));

            typeof(ExportDistanceResults).GetMethod("Done_Click", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(window, [null, null]);

            await WaitForDialog("Please pick a distance");
            Assert.True(window.IsVisible);
        }

        [AvaloniaTheory]
        [InlineData("StartBib")]
        [InlineData("StartChip")]
        public async Task The_chip_tool_doesnt_count_a_blank_box_as_0(string box)
        {
            AllowDialogs();
            Event e = AddEvent(makeCurrent: true);
            ChipTool tool = Show(ChipTool.NewWindow(MainWindow, Db));
            TagRangePart range = Find<ListBox>(tool, "CorrelationBox").Items.OfType<TagRangePart>().Single();
            Find<TextBox>(range, "EndBib").Text = "3";
            Find<TextBox>(range, box).Text = "";
            Pump();

            Click(Find<Button>(tool, "SaveButton"));

            await WaitForDialog("is blank");
            Assert.Empty(Db.GetBibChips(e.Identifier));
            Assert.True(tool.IsVisible);
        }

        [AvaloniaFact]
        public async Task A_not_ranked_finishers_certificate_has_no_place()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier, "5K");
            Distance fun = AddDistance(e.Identifier, "5K Fun");
            fun.LinkedDistance = d.Identifier;
            fun.Type = TC.DISTANCE_TYPE_NOT_RANKED;
            Db.UpdateDistance(fun);
            Participant ann = AddParticipant(e.Identifier, d, "1", first: "Ann");
            Participant nora = AddParticipant(e.Identifier, fun, "2", first: "Nora");
            Db.AddTimingResults([Result(e, ann, 1400, 1), Result(e, nora, 1500, TC.TIMERESULT_DUMMYPLACE)]);

            string page = await Page("print/2");

            Assert.Contains("Nora", page);
            Assert.Contains("0:25:00.0", page);
            Assert.DoesNotContain(">-1<", page);
            Assert.DoesNotContain(">Overall<", page);
            Assert.Contains(">Overall<", await Page("print/1"));
        }

        [AvaloniaFact]
        public async Task Only_finishers_have_a_certificate_or_an_email()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier, "5K");
            Participant finisher = AddParticipant(e.Identifier, d, "1", first: "Finley");
            Participant dnf = AddParticipant(e.Identifier, d, "2", first: "Quinn");
            Participant started = AddParticipant(e.Identifier, d, "3", first: "Sam");
            Db.AddTimingResults([
                Result(e, finisher, 1500, 1),
                Result(e, dnf, 1000, TC.TIMERESULT_DUMMYPLACE, TC.TIMERESULT_STATUS_DNF),
                Result(e, started, 5, TC.TIMERESULT_DUMMYPLACE, segment: TC.SEGMENT_START, occurrence: 0)]);

            foreach (string page in new[] { "print", "email" })
            {
                Assert.Contains("Finley", await Page($"{page}/1"));
                Assert.Equal("", await Page($"{page}/2"));
                Assert.Equal("", await Page($"{page}/3"));
            }
        }

        [AvaloniaFact]
        public async Task A_runners_partial_times_are_under_their_headings()
        {
            Event e = AddEvent(makeCurrent: true);
            Distance d = AddDistance(e.Identifier, "5K");
            int mile = Db.AddTimingLocation(new TimingLocation(e.Identifier, "Mile 1"));
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, mile, 1, 0, 1, 1, "Mile <1>", "", ""));
            int segment = Db.GetSegments(e.Identifier)[0].Identifier;
            Participant ann = AddParticipant(e.Identifier, d, "1", first: "Ann");
            // The chip time is a digit shorter than the clock time.
            Db.AddTimingResults([Result(e, ann, 36000, 7, segment: segment, chipSeconds: 35990, location: mile), Result(e, ann, 40000, 1)]);

            string page = await Page("part/1");

            string body = page[page.IndexOf("Partial Times", StringComparison.Ordinal)..];
            body = body[body.IndexOf("<tbody>", StringComparison.Ordinal)..body.IndexOf("</tbody>", StringComparison.Ordinal)];
            Assert.Equal(["Mile &lt;1&gt;", "7", "", "", "9:59:50.0"], Regex.Matches(body, "<td[^>]*>(.*?)</td>").Select(x => x.Groups[1].Value));
        }
    }
}
