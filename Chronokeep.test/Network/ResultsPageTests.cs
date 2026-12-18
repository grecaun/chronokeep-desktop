using Chronokeep.Network;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using Jint;
using System.Net;
using System.Net.Sockets;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// Runs the results page's own script on what the web server sends it, and checks the rows it shows.
    /// </summary>
    public class ResultsPageTests : DatabaseTestBase
    {
        /// <summary>The parts of a browser the script uses, without drawing anything.</summary>
        private const string Browser = """
            class Element {
                constructor(tag) {
                    this.tag = tag; this.children = []; this.dataset = {}; this.style = {}; this.className = ''; this.text = ''; this.value = ''; this.selectedIndex = -1;
                    this.classList = { add() {}, remove() {}, toggle() {}, contains() { return false; } };
                }
                get textContent() { return this.text + this.children.map(child => child.textContent).join(''); }
                set textContent(text) { this.text = text; this.children = []; }
                get options() { return this.children; }
                appendChild(child) { this.children.push(child); return child; }
                replaceChildren(...children) { this.children = children; }
                setAttribute() {}
                addEventListener() {}
                querySelectorAll() { return []; }
                getBoundingClientRect() { return { top: 0, bottom: 0 }; }
                all(tag) { return this.children.flatMap(child => [...(child.tag === tag ? [child] : []), ...child.all(tag)]); }
            }
            const found = {};
            const document = {
                title: '',
                createElement: tag => new Element(tag),
                createElementNS: (_, tag) => new Element(tag),
                createTextNode: text => { const node = new Element('#text'); node.text = text; return node; },
                getElementById: id => found[id] ??= new Element(id),
                querySelectorAll: () => [],
            };
            const window = { addEventListener() {}, scrollBy() {} };
            const setTimeout = () => 0, setInterval = () => 0, clearTimeout = () => {}, clearInterval = () => {};
            const fetch = async () => ({ ok: true, json: async () => JSON.parse(sent) });
            const rows = () => document.getElementById('results-parent').all('tr').map(row => row.all('td').map(cell => cell.textContent)).filter(row => row.length > 0);
            """;

        private readonly Event theEvent;
        private readonly Distance distance;
        private readonly int aid;
        private readonly int halfWay;

        public ResultsPageTests()
        {
            theEvent = AddEvent(makeCurrent: true);
            distance = AddDistance(theEvent.Identifier);
            aid = Db.AddTimingLocation(new TimingLocation(-1, theEvent.Identifier, "Aid", 5, 0));
            halfWay = Db.AddSegment(new Segment(theEvent.Identifier, distance.Identifier, aid, 1, 1, 1, Constants.Distances.MILES, "Half Way", "", ""));
        }

        private void AddResults(string bib, params string[] reads)
        {
            Participant person = AddParticipant(theEvent.Identifier, distance, bib);
            foreach (string read in reads)
            {
                (int location, int segment, int occurrence, int seconds, int status) = read switch
                {
                    "start" => (TC.LOCATION_START, TC.SEGMENT_START, 0, 6, TC.TIMERESULT_STATUS_PROCESSED),
                    "aid" => (aid, halfWay, 1, 700, TC.TIMERESULT_STATUS_PROCESSED),
                    "finish" => (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1500, TC.TIMERESULT_STATUS_PROCESSED),
                    "after" => (aid, TC.SEGMENT_NONE, 2, 1600, TC.TIMERESULT_STATUS_PROCESSED),
                    "dnf" => (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, TC.TIMERESULT_STATUS_DNF),
                    "dns" => (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, TC.TIMERESULT_STATUS_DNS),
                    _ => throw new ArgumentException(read),
                };
                Db.AddTimingResult(new TimeResult(theEvent.Identifier, TC.TIMERESULT_DUMMYREAD, person.EventSpecific.Identifier, location, segment, occurrence,
                    seconds, 0, TimeResult.BibToIdentifier(bib), seconds, 0, DateTime.Now, bib, status, ""));
            }
        }

        /// <summary>Loads the page from the web server, the way a browser does.</summary>
        private async Task<Engine> LoadPage()
        {
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            HttpServer server = new(Db, port, "localhost");
            try
            {
                using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };
                Engine engine = new();
                engine.SetValue("sent", await client.GetStringAsync($"http://localhost:{port}/results/data", TestContext.Current.CancellationToken));
                engine.Execute(Browser);
                engine.Execute(await client.GetStringAsync($"http://localhost:{port}/js/results.js", TestContext.Current.CancellationToken));
                engine.Advanced.ProcessTasks();
                return engine;
            }
            finally
            {
                server.Stop();
            }
        }

        private static string[][] Rows(Engine engine) =>
            System.Text.Json.JsonSerializer.Deserialize<string[][]>(engine.Evaluate("JSON.stringify(rows())").AsString())!;

        [Theory]
        [InlineData("DNF", "start", "aid", "dnf")]
        [InlineData("DNF", "start", "dnf")]
        [InlineData("DNS", "start", "dns")]
        [InlineData("25:00.0", "start", "finish", "after")]
        [InlineData("25:00.0", "start", "aid", "finish")]
        [InlineData("Half Way", "start", "aid")]
        public async Task Each_person_is_shown_by_their_finish_or_else_their_latest_read(string shown, params string[] reads)
        {
            // Results come in any order.
            AddResults("1", reads);
            AddResults("2", [.. reads.Reverse()]);

            string[][] rows = Rows(await LoadPage());

            Assert.Equal(["1", "2"], rows.Select(x => x[0]).Order());
            Assert.All(rows, x => Assert.Equal(shown, x[^1]));
        }

        /// <summary>Changes the event, which the page reads when it loads.</summary>
        private void ChangeEvent(Action<Event> change)
        {
            change(theEvent);
            Db.UpdateEvent(theEvent);
        }

        /// <summary>Saves one result with the places scoring would have given it.</summary>
        private void Result(string bib, int location, int segment, int occurrence, int seconds, int status = TC.TIMERESULT_STATUS_PROCESSED,
            int place = 0, int genderPlace = 0, int agePlace = 0, int chipSeconds = -1)
        {
            Participant person = Db.GetParticipantBib(theEvent.Identifier, bib) ?? AddParticipant(theEvent.Identifier, distance, bib);
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TC.TIMERESULT_DUMMYREAD, person.EventSpecific.Identifier, location, segment, occurrence,
                seconds, 0, TimeResult.BibToIdentifier(bib), chipSeconds < 0 ? seconds : chipSeconds, 0, DateTime.Now, bib, status, "")
            {
                Place = place,
                GenderPlace = genderPlace,
                AgePlace = agePlace,
            });
        }

        private static string[] RowFor(string[][] rows, string bib) => Assert.Single(rows, x => x[0] == bib);

        [Fact]
        public async Task Time_events_show_each_persons_latest_read_with_their_lap_places_and_leave_out_who_didnt_start()
        {
            ChangeEvent(e => e.EventType = TC.EVENT_TYPE_TIME);
            // Bib 1 finished a lap and was read at the aid station after it, which has no place of its own.
            Result("1", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1500, place: 2, genderPlace: 2, agePlace: 2);
            Result("1", aid, halfWay, 2, 2200);
            Result("1", aid, halfWay, 1, 700);
            Result("2", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1400, place: 1, genderPlace: 1, agePlace: 1);
            Result("2", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 2, 2800, place: 1, genderPlace: 1, agePlace: 1);
            // Bib 3 is still on their first lap, so they have no place yet.
            Result("3", aid, halfWay, 1, 800);
            Result("4", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 0, 0, TC.TIMERESULT_STATUS_DNS);

            string[][] rows = Rows(await LoadPage());

            Assert.Equal(["2", "1", "3"], rows.Select(x => x[0]));
            Assert.Equal("1", RowFor(rows, "2")[1]);
            string[] one = RowFor(rows, "1");
            Assert.Equal(["2", "2", "2"], [one[1], one[4], one[6]]);
            Assert.Contains("Half Way", one[^1]);
            Assert.Equal("", RowFor(rows, "3")[1]);
            Assert.Contains("Half Way", RowFor(rows, "3")[^1]);
        }

        [Fact]
        public async Task Backyard_ultras_show_runners_still_going_where_they_are_and_dropouts_by_their_last_hour()
        {
            ChangeEvent(e => e.EventType = TC.EVENT_TYPE_BACKYARD_ULTRA);
            // Bib 1 finished hour 1, started hour 2 and is on the course, past a reader they've crossed before.
            Result("1", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 3000, place: 2, genderPlace: 2, agePlace: 2);
            Result("1", aid, halfWay, 1, 1000);
            Result("1", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 2, 3600);
            Result("1", aid, halfWay, 2, 4500);
            // Bib 2 finished two hours.
            Result("2", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 2900, place: 1, genderPlace: 1, agePlace: 1);
            Result("2", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 2, 3600);
            Result("2", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 3, 6500, place: 1, genderPlace: 1, agePlace: 1);
            // Bib 3 finished hour 1 and dropped out in hour 2.
            Result("3", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 3100, place: 3, genderPlace: 3, agePlace: 3);
            Result("3", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 2, 3600);
            Result("3", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 3, 0, TC.TIMERESULT_STATUS_DNF, place: 3, genderPlace: 3, agePlace: 3);
            // Bib 4 dropped out before finishing an hour, and bib 5 didn't start.
            Result("4", aid, halfWay, 1, 1500);
            Result("4", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, TC.TIMERESULT_STATUS_DNF);
            Result("5", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 0, 0, TC.TIMERESULT_STATUS_DNS);
            // Bib 6 crossed the aid station reader three times in the first hour, which must not change anyone else.
            Result("6", aid, halfWay, 1, 500);
            Result("6", aid, halfWay, 2, 1000);
            Result("6", aid, halfWay, 3, 1500);

            string[][] rows = Rows(await LoadPage());

            Assert.Equal(["1", "2", "3", "6"], rows.Select(x => x[0]).Order());
            Assert.Equal(["2", "1", "3", "6"], rows.Select(x => x[0]));
            string[] one = RowFor(rows, "1");
            Assert.Equal("2", one[1]);
            Assert.Contains("Half Way", one[^1]);
            Assert.EndsWith("Hour 2", RowFor(rows, "2")[^1]);
            string[] three = RowFor(rows, "3");
            Assert.Equal("3", three[1]);
            Assert.EndsWith("Hour 1", three[^1]);
            Assert.All(rows, x => Assert.DoesNotContain("DNF", x));
            Assert.Equal("", RowFor(rows, "6")[1]);
            Assert.Contains("Half Way", RowFor(rows, "6")[^1]);
        }

        [Theory]
        [InlineData(RankingType.Clock)]
        [InlineData(RankingType.Chip)]
        public async Task A_DNF_is_shown_once_in_the_last_column(RankingType ranking)
        {
            ChangeEvent(e => e.RankedBy = ranking);
            Result("1", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1500, place: 1, chipSeconds: 1490);
            Result("2", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, TC.TIMERESULT_STATUS_DNF);

            string[] dnf = RowFor(Rows(await LoadPage()), "2");

            Assert.Equal("DNF", dnf[^1]);
            Assert.Equal(1, dnf.Count(x => x == "DNF"));
        }

        [Fact]
        public async Task No_places_are_shown_when_places_arent_displayed()
        {
            ChangeEvent(e => e.DisplayPlacements = false);
            Result("1", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1500, place: 1, genderPlace: 1, agePlace: 1);

            string[] row = RowFor(Rows(await LoadPage()), "1");

            Assert.Equal(["", "", ""], [row[1], row[4], row[6]]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Certificates_only_show_places_when_places_are_displayed(bool display)
        {
            ChangeEvent(e => e.DisplayPlacements = display);
            Result("1", TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 1500, place: 1, genderPlace: 1, agePlace: 1);
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            HttpServer server = new(Db, port, "localhost");
            try
            {
                using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };
                string certificate = await client.GetStringAsync($"http://localhost:{port}/print/1", TestContext.Current.CancellationToken);

                Assert.Equal(display, certificate.Contains("Overall"));
            }
            finally
            {
                server.Stop();
            }
        }

        [Fact]
        public async Task There_is_no_blank_age_group_to_pick()
        {
            AddResults("1", "finish");

            string options = (await LoadPage()).Evaluate("document.getElementById('sort').options.map(x => x.textContent).join('|')").AsString();

            Assert.StartsWith("Sort by Ranking|Sort by Gender|Sort by Age Group", options);
            Assert.DoesNotContain("Show Only: |", options + "|");
        }
    }
}
