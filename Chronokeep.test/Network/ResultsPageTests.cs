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
