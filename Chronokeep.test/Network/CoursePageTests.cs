using Chronokeep.Maps;
using Chronokeep.Network;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using Chronokeep.Test.Maps;
using Jint;
using MapControl;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// The course on a runner's page on the web server. The page's own script is run on what the server sends it.
    /// </summary>
    public class CoursePageTests : DatabaseTestBase
    {
        /// <summary>The parts of a browser the script uses, without drawing anything.</summary>
        private const string Browser = """
            class Element {
                constructor(tag) {
                    this.tag = tag; this.children = []; this.dataset = {}; this.style = {}; this.className = ''; this.text = ''; this.attributes = {}; this.listeners = {};
                }
                get textContent() { return this.text + this.children.map(child => child.textContent).join(''); }
                set textContent(text) { this.text = text; this.children = []; }
                appendChild(child) { child.parent = this; this.children.push(child); return child; }
                replaceChildren(...children) { this.children = children; children.forEach(child => { child.parent = this; }); }
                remove() { this.parent.children = this.parent.children.filter(child => child !== this); }
                setAttribute(name, value) { this.attributes[name] = `${value}`; if (name === 'class') { this.className = value; } }
                addEventListener(name, listener) { this.listeners[name] = listener; }
                getBoundingClientRect() { return { top: 0, bottom: 420, left: 0, right: 900, width: 900, height: 420 }; }
                all(name) { return this.children.flatMap(child => [...(` ${child.className} `.includes(` ${name} `) ? [child] : []), ...child.all(name)]); }
            }
            const found = { course: new Element('div') };
            found.course.dataset.bib = '12';
            const document = {
                activeElement: null,
                createElement: tag => new Element(tag),
                createElementNS: (_, tag) => new Element(tag),
                getElementById: id => found[id],
                addEventListener() {},
            };
            const window = { addEventListener() {}, location: { href: '' } };
            const console = { warn: (_, error) => { throw error; } };
            const setTimeout = () => 0, setInterval = () => 0, clearTimeout = () => {}, clearInterval = () => {};
            const fetch = async () => ({ ok: true, json: async () => JSON.parse(sent) });
            const all = name => found.course.all(name);
            const texts = name => JSON.stringify(all(name).map(x => x.textContent));
            """;

        private readonly Event theEvent;
        private readonly Distance distance;
        private readonly int aid;
        private readonly int intro;
        private readonly int loop;
        private readonly MapTestData map = new();
        private readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(10) };
        private HttpServer? server;
        private int port;

        public CoursePageTests()
        {
            theEvent = AddEvent(makeCurrent: true);
            distance = AddDistance(theEvent.Identifier);
            distance.DistanceValue = 5;
            distance.DistanceUnit = Constants.Distances.KILOMETERS;
            Db.UpdateDistance(distance);
            aid = Db.AddTimingLocation(new TimingLocation(theEvent.Identifier, "Aid"));
            intro = Db.AddSegment(new Segment(theEvent.Identifier, distance.Identifier, aid, 1, 0, 1, Constants.Distances.KILOMETERS, "Intro", "", ""));
            loop = Db.AddSegment(new Segment(theEvent.Identifier, distance.Identifier, aid, 1, 1, 1, Constants.Distances.KILOMETERS, "Loop", "", "") { Type = TC.SEGMENT_TYPE_LOOP, LoopCount = 3 });
        }

        public override void Dispose()
        {
            server?.Stop();
            client.Dispose();
            base.Dispose();
        }

        /// <summary>A course that's 3 km drawn: 1 km out, a 1 km loop that's run 3 times, and 1 km to the finish.</summary>
        private void AddCourse(params PointOfInterest[] places)
        {
            CourseFile file = new() { Name = "Course", Profile = new ElevationProfile([10, 20, 60, 20, 10], 750) };
            for (int i = 0; i <= 3; i++)
            {
                file.Track.Add(new Location(0, i * 1000 / 111195.08));
            }
            file.Pins.Add(new CourseFile.SavedPin("Intro", aid, 1, file.Track[1], 1000, 1000, false));
            file.Pins.Add(new CourseFile.SavedPin("Loop", aid, 1, file.Track[2], 2000, 1000, false) { Loop = 1, Start = 1000, Times = 3 });
            file.Places.AddRange(places);
            Db.SaveCourse(new Course(theEvent.Identifier, distance.Identifier, file.ToGpx()));
        }

        /// <summary>Adds someone who started some seconds ago, with when they were read after that.</summary>
        private void AddRunner(string bib, int ago, params (int Location, int Segment, int Occurrence, int Loop, int Seconds)[] reads)
        {
            DateTime start = DateTime.Now.AddSeconds(-ago);
            theEvent.Date = start.ToString("MM/dd/yyyy");
            theEvent.StartSeconds = (int)start.TimeOfDay.TotalSeconds;
            Db.UpdateEvent(theEvent);
            Participant person = AddParticipant(theEvent.Identifier, distance, bib, first: "Jane");
            foreach ((int location, int segment, int occurrence, int time, int seconds) in reads)
            {
                Db.AddTimingResult(new TimeResult(theEvent.Identifier, TC.TIMERESULT_DUMMYREAD, person.EventSpecific.Identifier, location, segment, occurrence,
                    seconds, 0, TimeResult.BibToIdentifier(bib), seconds, 0, DateTime.Now, bib, TC.TIMERESULT_STATUS_PROCESSED, "") { Loop = time });
            }
        }

        private async Task<HttpResponseMessage> Get(string path)
        {
            if (server == null)
            {
                using TcpListener listener = new(IPAddress.Loopback, 0);
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                server = new HttpServer(Db, port, "localhost", map.Data());
            }
            return await client.GetAsync($"http://localhost:{port}/{path}", TestContext.Current.CancellationToken);
        }

        private async Task<string> Text(string path) => await (await Get(path)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        private async Task<Engine> LoadPage()
        {
            Engine engine = new();
            engine.SetValue("sent", await Text("course/data/12"));
            engine.Execute(Browser);
            engine.Execute(await Text("js/course.js"));
            engine.Advanced.ProcessTasks();
            return engine;
        }

        private static string[] Texts(Engine engine, string name) => JsonSerializer.Deserialize<string[]>(engine.Evaluate($"texts('{name}')").AsString())!;

        [Fact]
        public async Task Page_lists_every_lap_with_how_long_it_took()
        {
            theEvent.EventType = TC.EVENT_TYPE_TIME;
            distance.ScoringType = TC.EVENT_TYPE_TIME;
            Db.UpdateDistance(distance);
            AddRunner("12", 3000, (TC.LOCATION_FINISH, TC.SEGMENT_START, 0, 0, 5), (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, 605), (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 2, 0, 1265));
            List<TimeResult> laps = Db.GetSegmentTimes(theEvent.Identifier, TC.SEGMENT_FINISH);
            laps.ForEach(x => x.LapTime = x.Occurrence == 1 ? "0:10:00.000" : "0:11:00.000");
            Db.AddTimingResults(laps);

            string page = await Text("part/12");

            string table = page[page.IndexOf("Lap Times", StringComparison.Ordinal)..];
            Assert.Matches(@"(?s)0:10:00\.0<.*0:10:05\.0<.*0:11:00\.0<.*0:21:05\.0<", table);
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(table, "<tr key="));
            // Laps are 5 km.
            Assert.Matches(@"(?s)<th>Pace</th>.*<td class=""text-nowrap"">2:01 / km</td>.*<td class=""text-nowrap"">2:12 / km</td>", table);
            Assert.Matches(@"(?s)Overall Pace</div>.*>2:06 / km</div>.*>3:23 / mi</div>", page);
            distance.DistanceValue = 0;
            Db.UpdateDistance(distance);
            server!.UpdateInformation();
            Assert.DoesNotContain("Pace", await Text("part/12"));
        }

        [Fact]
        public async Task Page_names_someone_who_hasnt_been_read()
        {
            AddRunner("12", 100);

            string page = await Text("part/12");

            Assert.Contains("Jane Runner", page);
            Assert.DoesNotContain("Unknown", page);
        }

        [Fact]
        public async Task Page_shows_where_a_runner_might_be()
        {
            AddCourse();
            // 5 minutes a kilometer, and 2.5 minutes into the second time through the loop.
            AddRunner("12", 750, (TC.LOCATION_START, TC.SEGMENT_START, 0, 0, 0), (aid, intro, 1, 0, 300), (aid, loop, 2, 1, 600));
            Engine engine = await LoadPage();
            Assert.Equal(["Start", "Intro, Loop", "Finish"], Texts(engine, "course-label").Select(x => x.StartsWith("Intro") ? "Intro, Loop" : x).Where(x => !x.StartsWith("Loop")));
            Assert.Matches(@"^Jane is about 2\.5\d km\*Estimate based on Loop 1 at .+ in, on loop 2 of 3$", Assert.Single(Texts(engine, "h5"), x => x.StartsWith("Jane")));
            Assert.Single(Texts(engine, "course-runner"));
            Assert.Single(Texts(engine, "course-chart-runner"));
            // The chart is drawn once for what they've done, and once for the rest.
            Assert.Equal(6, Texts(engine, "course-chart-loop").Length);
            Assert.DoesNotContain("next timing point", engine.Evaluate("found.course.textContent").AsString());
            // The chart shows they've done 2.5 of the 5 km.
            Assert.Matches(@"^inset\(0 (49|50|51)\.?\d*% 0 0\)$", engine.Evaluate("all('course-chart-done')[0].style.clipPath").AsString());
            // Halfway through the loop, which is halfway along the line.
            Assert.InRange(double.Parse(engine.Evaluate("all('course-runner')[0].style.left").AsString().TrimEnd('%')), 49, 51.5);
        }

        [Fact]
        public async Task Page_shows_someone_on_the_second_time_through_a_loop_that_isnt_marked()
        {
            // The half marathon's course, out 1 km and back, which the marathon runs twice.
            Db.RemoveSegments([.. Db.GetSegments(theEvent.Identifier)]);
            distance.DistanceValue = 4;
            Db.UpdateDistance(distance);
            int Add(string name, int occurrence, double at) => Db.AddSegment(new Segment(theEvent.Identifier, distance.Identifier, aid, occurrence, 0, at, Constants.Distances.KILOMETERS, name, "", ""));
            int turn = Add("Turn 1", 1, 1), half = Add("Half", 2, 2);
            Add("Turn 2", 3, 3);
            CourseFile file = new() { Name = "Course" };
            file.Track.AddRange([new Location(0, 0), new Location(0, 1000 / 111195.08), new Location(0, 0)]);
            Db.SaveCourse(new Course(theEvent.Identifier, distance.Identifier, file.ToGpx()));
            AddRunner("12", 750, (TC.LOCATION_START, TC.SEGMENT_START, 0, 0, 0), (aid, turn, 1, 0, 300), (aid, half, 2, 0, 600));

            Engine engine = await LoadPage();

            Assert.Matches(@"^Jane is about 2\.5\d km\*Estimate based on Half at .+ in, on loop 2 of 2$", Assert.Single(Texts(engine, "h5"), x => x.StartsWith("Jane")));
            Assert.Single(Texts(engine, "course-runner"));
            // Only what they've done of this loop is colored, which is the 500 m they're into it.
            Assert.Single(Texts(engine, "course-line-done"));
            double Length(string line) => engine.Evaluate($"(points => points.slice(1).reduce((sum, p, i) => sum + Math.hypot(p[0] - points[i][0], p[1] - points[i][1]), 0))(all('{line}')[0].attributes.points.split(' ').map(p => p.split(',').map(Number)))").AsNumber();
            Assert.Empty(Texts(engine, "course-pin-passed"));
            Assert.InRange(Length("course-line-done") / Length("course-line"), 0.24, 0.28);
        }

        [Fact]
        public async Task Page_leaves_out_points_of_interest()
        {
            AddCourse(new PointOfInterest("Lot", PlaceTypes.Parking, new Location(0, 0.01)));
            AddRunner("12", 100);
            Engine engine = await LoadPage();
            Assert.Equal(4, Texts(engine, "course-label").Length);
            Assert.Equal(4, Texts(engine, "course-pin").Length);
            Assert.DoesNotContain("Lot", engine.Evaluate("found.course.textContent").AsString());
            // Nobody's been anywhere on it yet.
            Assert.Empty(Texts(engine, "course-line-done"));

            void Click(int index) => engine.Execute($"all('course-pin')[{index}].listeners.click({{ stopPropagation() {{}} }})");
            Click(0);
            Assert.Single(Texts(engine, "course-popup"));
            Click(0);
            Assert.Empty(Texts(engine, "course-popup"));
        }

        [Fact]
        public async Task Page_says_when_a_runner_should_be_at_the_next_timing_point()
        {
            AddCourse();
            AddRunner("12", 1000, (TC.LOCATION_START, TC.SEGMENT_START, 0, 0, 0), (aid, intro, 1, 0, 300), (aid, loop, 2, 1, 600));
            Assert.Contains("They should be at the next timing point any time now.", (await LoadPage()).Evaluate("found.course.textContent").AsString());
        }

        [Fact]
        public async Task Page_shows_a_finishers_pace()
        {
            AddRunner("12", 1600, (aid, intro, 1, 0, 300), (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, 1500));
            string page = await Text("part/12");
            Assert.Matches(@"(?s)>Pace</div>.*>5:00 / km</div>.*>8:02 / mi</div>", page);
            Assert.DoesNotContain("Overall Pace", page);
        }

        [Fact]
        public async Task Page_shows_current_and_overall_pace_until_they_finish()
        {
            AddRunner("12", 750, (TC.LOCATION_START, TC.SEGMENT_START, 0, 0, 0), (aid, intro, 1, 0, 300), (aid, loop, 2, 1, 660));
            string page = await Text("part/12");
            Assert.Matches(@"(?s)Current Pace</div>.*>6:00 / km</div>.*Overall Pace</div>.*>5:30 / km</div>", page);
        }

        [Fact]
        public async Task Page_doesnt_guess_where_someone_marked_finished_is()
        {
            theEvent.EventType = TC.EVENT_TYPE_TIME;
            distance.ScoringType = TC.EVENT_TYPE_TIME;
            Db.UpdateDistance(distance);
            AddCourse();
            AddRunner("12", 2000, (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, 1500));
            Assert.Single(Texts(await LoadPage(), "course-runner"));

            Participant person = Db.GetParticipants(theEvent.Identifier).Single();
            person.Status = TC.EVENTSPECIFIC_FINISHED;
            Db.UpdateParticipants([person]);
            server!.UpdateInformation();

            Engine engine = await LoadPage();
            Assert.Empty(Texts(engine, "course-runner"));
            Assert.DoesNotContain("is about", engine.Evaluate("found.course.textContent").AsString());
        }

        [Fact]
        public async Task Page_doesnt_guess_where_a_finisher_is()
        {
            AddCourse();
            AddRunner("12", 1600, (aid, intro, 1, 0, 300), (TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, 1500));
            Engine engine = await LoadPage();
            Assert.Empty(Texts(engine, "course-runner"));
            Assert.DoesNotContain("is about", engine.Evaluate("found.course.textContent").AsString());
            Assert.Contains("Elevation", engine.Evaluate("found.course.textContent").AsString());
        }

        [Fact]
        public async Task Map_is_a_picture_of_each_size()
        {
            AddCourse();
            AddRunner("12", 100);
            using JsonDocument data = JsonDocument.Parse(await Text("course/data/12"));
            Assert.Equal(CoursePictures.SIZES.Length, data.RootElement.GetProperty("maps").GetArrayLength());
            foreach (JsonElement size in data.RootElement.GetProperty("maps").EnumerateArray())
            {
                using HttpResponseMessage response = await Get(size.GetProperty("url").GetString()![1..]);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
                Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
            }
        }

        [Fact]
        public async Task Course_shows_without_a_connection()
        {
            map.Offline = true;
            AddCourse();
            AddRunner("12", 100);
            Assert.Equal(HttpStatusCode.OK, (await Get("course/data/12")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Get("course/map/0/12")).StatusCode);
        }

        [Fact]
        public async Task Only_people_with_a_course_get_one()
        {
            AddRunner("12", 100, (aid, intro, 1, 0, 50));
            Assert.DoesNotContain("course.js", await Text("part/12"));
            Assert.Equal(HttpStatusCode.NotFound, (await Get("course/data/12")).StatusCode);
            AddCourse();
            server!.UpdateInformation();
            Assert.Contains("data-bib=\"12\"", await Text("part/12"));
            Assert.Contains("course.js", await Text("part/12"));
            foreach (string path in new[] { "course/data/99", "course/map/0/99", "course/map/7/12", "course/map/x" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await Get(path)).StatusCode);
            }
        }

        [Fact]
        public async Task Changed_course_replaces_the_old_one_and_its_map()
        {
            AddCourse();
            AddRunner("12", 100, (aid, intro, 1, 0, 50));
            string before = await Text("course/data/12");
            CourseFile file = CourseFile.FromGpx(Db.GetCourses(theEvent.Identifier).Single().Gpx);
            file.Track.Add(new Location(0.02, 0.03));
            Db.SaveCourse(new Course(theEvent.Identifier, distance.Identifier, file.ToGpx()));
            server!.UpdateInformation();
            using JsonDocument old = JsonDocument.Parse(before), changed = JsonDocument.Parse(await Text("course/data/12"));
            Assert.Equal(old.RootElement.GetProperty("line").GetArrayLength() + 1, changed.RootElement.GetProperty("line").GetArrayLength());
            Assert.NotEqual(old.RootElement.GetProperty("maps")[0].GetProperty("url").GetString(), changed.RootElement.GetProperty("maps")[0].GetProperty("url").GetString());
            Db.RemoveCourse(distance.Identifier);
            server.UpdateInformation();
            Assert.Equal(HttpStatusCode.NotFound, (await Get("course/data/12")).StatusCode);
        }

        [Fact]
        public async Task Someone_who_hasnt_finished_is_named()
        {
            AddRunner("12", 100, (aid, intro, 1, 0, 50));
            string page = await Text("part/12");
            Assert.Contains("Jane", page);
            Assert.DoesNotContain("Unknown", page);
        }
    }
}
