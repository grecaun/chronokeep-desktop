using Chronokeep.Network;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// Starts the local results web server on a free localhost port against a temp database and requests pages from it.
    /// </summary>
    public class HttpServerTests : DatabaseTestBase
    {
        private readonly HttpServer server;
        private readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };
        private readonly int port;
        private readonly Event theEvent;

        public HttpServerTests()
        {
            theEvent = AddEvent(makeCurrent: true);
            var d = AddDistance(theEvent.Identifier);
            AddRunner(d, "12", "Jane", "F");
            AddRunner(d, "13", "Ann", "F");
            AddRunner(d, "14", "Bob", "M");
            port = FreePort();
            server = new HttpServer(Db, port, "localhost");
        }

        public override void Dispose()
        {
            server.Stop();
            client.Dispose();
            base.Dispose();
        }

        private void AddRunner(Distance d, string bib, string first, string gender, int chipSeconds = 1500)
        {
            var p = Db.GetParticipantBib(theEvent.Identifier, bib)
                ?? AddParticipant(theEvent.Identifier, d, bib, first: first, gender: gender);
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier,
                TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, chipSeconds + int.Parse(bib), 0, TimeResult.BibToIdentifier(bib),
                chipSeconds, 0, DateTime.Now, bib, TimingConstants.TIMERESULT_STATUS_PROCESSED, ""));
        }

        private static int FreePort()
        {
            TcpListener l = new(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private async Task<(HttpStatusCode Status, string Body, string? Type)> Get(string path)
        {
            using var response = await client.GetAsync($"http://localhost:{port}/{path}", TestContext.Current.CancellationToken);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response.Content.Headers.ContentType?.MediaType);
        }

        [Theory]
        [InlineData("E 12")]
        [InlineData("É/7%")]
        public async Task Pages_FindBibsWithSpacesAndOtherCharacters(string bib)
        {
            Distance d = Db.GetDistances(theEvent.Identifier)[0];
            var p = AddParticipant(theEvent.Identifier, d, bib, "Zelda");
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier,
                TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, 1700, 0, TimeResult.BibToIdentifier(bib),
                1700, 0, DateTime.Now, bib, TimingConstants.TIMERESULT_STATUS_PROCESSED, ""));
            server.UpdateInformation();

            foreach (string page in new[] { "part", "print", "email" })
            {
                Assert.Contains("Zelda", (await Get($"{page}/{Uri.EscapeDataString(bib)}")).Body);
            }
        }

        [Fact]
        public async Task Pages_ShowNothingOnceTheEventIsDeleted()
        {
            Db.RemoveEvent(theEvent.Identifier);
            server.UpdateInformation();

            JsonElement data = await ResultsData();
            Assert.Equal(JsonValueKind.Null, data.GetProperty("event").ValueKind);
            Assert.Empty(data.GetProperty("results").EnumerateObject());
            Assert.Equal(HttpStatusCode.NotFound, (await Get("part/1")).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await Get("print/1")).Status);
            Assert.Equal(HttpStatusCode.OK, (await Get("announcer/data")).Status);
        }

        [Fact]
        public async Task ResultsPage_IsThePageThatFetchesTheResults()
        {
            foreach (string path in new[] { "", "results.htm", "results.html" })
            {
                var (status, body, type) = await Get(path);
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.Equal("text/html", type);
                Assert.Contains("js/results.js", body);
                Assert.Contains("css/results.css", body);
            }
        }

        private async Task<JsonElement> ResultsData()
        {
            var (status, body, type) = await Get("results/data");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("application/json", type);
            return JsonDocument.Parse(body).RootElement;
        }

        private static List<JsonElement> Results(JsonElement data, string distance) =>
            [.. data.GetProperty("results").GetProperty(distance).EnumerateArray()];

        [Fact]
        public async Task ResultsData_HasTheEventAndEachFinisherTheWayTheResultsApiSendsThem()
        {
            JsonElement data = await ResultsData();

            JsonElement ev = data.GetProperty("event");
            Assert.Equal(theEvent.Name, ev.GetProperty("name").GetString());
            Assert.Equal(theEvent.LongDate, ev.GetProperty("date").GetString());
            Assert.Equal("distance", ev.GetProperty("type").GetString());
            Assert.Equal("gun", ev.GetProperty("ranking").GetString());
            JsonElement jane = Results(data, "5K").Single(r => r.GetProperty("bib").GetString() == "12");
            Assert.Equal("Jane", jane.GetProperty("first").GetString());
            Assert.Equal(1512, jane.GetProperty("seconds").GetInt32());
            Assert.Equal(1500, jane.GetProperty("chip_seconds").GetInt32());
            Assert.True(jane.GetProperty("finish").GetBoolean());
            Assert.Equal(["12", "13", "14"], Results(data, "5K").Select(r => r.GetProperty("bib").GetString()).Order());
            foreach (string field in new[] { "person_id", "last", "age", "gender", "age_group", "distance", "milliseconds", "chip_milliseconds",
                "segment", "location", "occurence", "ranking", "age_ranking", "gender_ranking", "type", "anonymous", "local_time" })
            {
                Assert.True(jane.TryGetProperty(field, out _), $"{field} is missing");
            }
        }

        [Fact]
        public async Task ResultsData_LeavesOutUnknownAndRemovedRunners()
        {
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, TimingConstants.TIMERESULT_DUMMYPERSON,
                TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, 1700, 0, "chip-9", 1700, 0, DateTime.Now, "", TimingConstants.TIMERESULT_STATUS_PROCESSED, ""));
            Participant bob = Db.GetParticipantBib(theEvent.Identifier, "14")!;
            bob.EventSpecific.Removed = $"{Chronokeep.Constants.Registration.REMOVED_PREFIX}Refunded";
            Db.UpdateParticipant(bob);
            server.UpdateInformation();

            JsonElement data = await ResultsData();

            Assert.Equal(["12", "13"], Results(data, "5K").Select(r => r.GetProperty("bib").GetString()).Order());
        }

        [Fact]
        public async Task ResultsData_HasCourseCertifications()
        {
            Distance fiveK = Db.GetDistances(theEvent.Identifier).Single();
            fiveK.Certification = "OR-26-001";
            Db.UpdateDistance(fiveK);
            server.UpdateInformation();

            JsonElement data = await ResultsData();

            Assert.Equal("OR-26-001", data.GetProperty("certifications").GetProperty("5K").GetString());
        }

        [Fact]
        public async Task ResultsData_SendsBackyardUltraDnfsSoThePageKnowsWhoDroppedOut()
        {
            theEvent.EventType = TimingConstants.EVENT_TYPE_BACKYARD_ULTRA;
            Db.UpdateEvent(theEvent);
            Participant ann = Db.GetParticipantBib(theEvent.Identifier, "13")!;
            Db.AddTimingResult(new TimeResult(theEvent.Identifier, TimingConstants.TIMERESULT_DUMMYREAD, ann.EventSpecific.Identifier,
                TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 3, 0, 0, "", 0, 0, DateTime.Now, "13", TimingConstants.TIMERESULT_STATUS_DNF, ""));
            server.UpdateInformation();

            JsonElement data = await ResultsData();

            Assert.Equal("backyardultra", data.GetProperty("event").GetProperty("type").GetString());
            Assert.Contains(Results(data, "5K"), r => r.GetProperty("type").GetInt32() == TimingConstants.API_TYPE_DNF);
        }

        /// <summary>Reads the next event's name from a results stream.</summary>
        private static async Task<string> NextEvent(StreamReader stream)
        {
            string? line;
            while ((line = await stream.ReadLineAsync()) != null)
            {
                if (line.StartsWith("event: ", StringComparison.Ordinal))
                {
                    return line["event: ".Length..];
                }
            }
            return "";
        }

        [Fact]
        public async Task ResultsStream_SaysWhenTheResultsChange()
        {
            using HttpResponseMessage response = await client.GetAsync($"http://localhost:{port}/results/stream", HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            using StreamReader stream = new(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
            Assert.Equal("ready", await NextEvent(stream));

            server.UpdateInformation();

            Assert.Equal("results", await NextEvent(stream).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task ResultsStream_PingsWhenNothingChanges()
        {
            TimeSpan previous = HttpServer.StreamPingInterval;
            HttpServer.StreamPingInterval = TimeSpan.FromMilliseconds(200);
            try
            {
                using HttpResponseMessage response = await client.GetAsync($"http://localhost:{port}/results/stream", HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);
                using StreamReader stream = new(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
                Assert.Equal("ready", await NextEvent(stream));

                Assert.Equal("ping", await NextEvent(stream).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            }
            finally
            {
                HttpServer.StreamPingInterval = previous;
            }
        }

        [Fact]
        public async Task ResultsStream_DoesntHoldUpOtherPages()
        {
            using HttpResponseMessage response = await client.GetAsync($"http://localhost:{port}/results/stream", HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

            var (status, _, _) = await Get("results/data");

            Assert.Equal(HttpStatusCode.OK, status);
        }

        [Fact]
        public async Task PageThatStopsReading_IsClosedWithoutHoldingUpOthers()
        {
            TimeSpan previous = HttpServer.WriteTimeout;
            HttpServer.WriteTimeout = TimeSpan.FromMilliseconds(500);
            try
            {
                // Keeps asking for a big file and never reads it, so the server can't finish sending it. Asking once isn't
                // enough on a Mac, which holds on to about half a megabyte for a page that isn't reading: the whole file.
                // They're asked for one at a time, since off Windows only the first of several sent together is answered.
                const int requests = 10;
                // Connects to localhost the way a browser does: off Windows the server only listens on IPv6 (::1) for it.
                using Socket stalled = new(SocketType.Stream, ProtocolType.Tcp) { ReceiveBufferSize = 1024 };
                await stalled.ConnectAsync("localhost", port, TestContext.Current.CancellationToken);
                for (int i = 0; i < requests; i++)
                {
                    await stalled.SendAsync(System.Text.Encoding.ASCII.GetBytes($"GET /js/bootstrap.bundle.js.map HTTP/1.1\r\nHost: localhost:{port}\r\n\r\n"));
                    await Task.Delay(20, TestContext.Current.CancellationToken);
                }

                var (status, _, _) = await Get("results/data");
                Assert.Equal(HttpStatusCode.OK, status);

                // Once it's given up on, the connection ends: reading what was sent gets to the end of it.
                byte[] buffer = new byte[64 * 1024];
                long total = 0;
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
                await Task.Delay(1000, TestContext.Current.CancellationToken);
                while (true)
                {
                    int read;
                    try
                    {
                        read = await stalled.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
                    }
                    catch (SocketException)
                    {
                        // Closed abruptly, which is fine too.
                        break;
                    }
                    if (read == 0)
                    {
                        break;
                    }
                    total += read;
                }
                Assert.True(total < requests * 432306, $"Expected the transfer to be cut off, read {total} bytes.");
            }
            finally
            {
                HttpServer.WriteTimeout = previous;
            }
        }

        [Fact]
        public async Task ParticipantPage_ShowsThatRunner()
        {
            var (status, body, _) = await Get("part/14");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("Bob", body);
            Assert.DoesNotContain("Jane", body);
        }

        [Fact]
        public async Task PrintablePage_ShowsCertificate()
        {
            var (status, body, type) = await Get("print/12");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("text/html", type);
            Assert.Contains("Jane", body);
        }

        [Fact]
        public async Task CertificateSearch_IsAtPrint()
        {
            var (status, body, type) = await Get("print/");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("text/html", type);
            Assert.Contains("js/certificates.js", body);
            Assert.DoesNotContain("js/results.js", body);
        }

        [Fact]
        public async Task CertificateSearch_WithoutTheSlash_GoesToPrintSlash()
        {
            using HttpResponseMessage response = await client.GetAsync($"http://localhost:{port}/print", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("/print/", response.RequestMessage!.RequestUri!.AbsolutePath);
            Assert.Contains("js/certificates.js", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task CertificateSearch_CanReachWhatItLinksTo()
        {
            foreach ((string path, string type) in new[] { ("print/css/results.css", "text/css"), ("print/js/certificates.js", "text/javascript"),
                ("print/images/logo.png", "image/png"), ("print/results/data", "application/json") })
            {
                using HttpResponseMessage file = await client.GetAsync($"http://localhost:{port}/{path}", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, file.StatusCode);
                Assert.Equal(type, file.Content.Headers.ContentType?.MediaType);
            }
            using HttpResponseMessage stream = await client.GetAsync($"http://localhost:{port}/print/results/stream", HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);
            Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
        }

        [Fact]
        public async Task PrintablePage_StillWorksAfterViewingParticipantPage()
        {
            await Get("part/12");
            var (_, body, _) = await Get("print/12");
            Assert.Contains("Jane", body);
        }

        [Fact]
        public async Task PrintablePage_DoesNotReplaceParticipantPage()
        {
            var (_, printable, _) = await Get("print/12");
            var (_, participant, _) = await Get("part/12");
            Assert.NotEqual(printable, participant);
        }

        private int Saved(string field) =>
            ((System.Collections.IDictionary)typeof(HttpServer).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(server)!).Count;

        [Fact]
        public async Task Pages_for_bibs_nobody_has_arent_made_or_kept()
        {
            await Get("part/12");
            await Get("print/12");
            int participants = Saved("participantCache"), printables = Saved("printableCache"), results = Saved("participantResults");

            foreach (string bib in new[] { "999", "nobody", "12x" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await Get($"part/{bib}")).Status);
                Assert.Equal(HttpStatusCode.NotFound, (await Get($"print/{bib}")).Status);
                Assert.Equal(HttpStatusCode.NotFound, (await Get($"email/{bib}")).Status);
            }

            Assert.Equal(participants, Saved("participantCache"));
            Assert.Equal(printables, Saved("printableCache"));
            Assert.Equal(results, Saved("participantResults"));
        }

        [Fact]
        public async Task Someone_signed_up_without_results_still_has_a_page()
        {
            AddParticipant(theEvent.Identifier, Db.GetDistances(theEvent.Identifier)[0], "20", first: "Waiting");
            server.UpdateInformation();

            Assert.Equal(HttpStatusCode.OK, (await Get("part/20")).Status);
            Assert.Equal(HttpStatusCode.OK, (await Get("print/20")).Status);
        }

        [Fact]
        public async Task Someone_removed_from_the_event_has_no_page()
        {
            Participant p = AddParticipant(theEvent.Identifier, Db.GetDistances(theEvent.Identifier)[0], "21", first: "Gone");
            p.EventSpecific.Removed = Chronokeep.Constants.Registration.Removed(Chronokeep.Constants.Registration.BIB_CHANGED);
            Db.UpdateParticipant(p);
            server.UpdateInformation();

            Assert.Equal(HttpStatusCode.NotFound, (await Get("part/21")).Status);
        }

        [Theory]
        [InlineData("127.0.0.1", true)]
        [InlineData("::1", true)]
        [InlineData("::ffff:127.0.0.1", true)]
        [InlineData("192.168.1.20", false)]
        [InlineData("::ffff:192.168.1.20", false)]
        [InlineData("fe80::1", false)]
        public void EmailPage_IsOnlyForThisComputer(string address, bool allowed)
        {
            Assert.Equal(allowed, HttpServer.IsThisComputer(new IPEndPoint(IPAddress.Parse(address), 50000)));
            Assert.False(HttpServer.IsThisComputer(null));
        }

        [Fact]
        public async Task EmailPage_RefreshesWhenResultsChange()
        {
            var p = Db.GetParticipantBib(theEvent.Identifier, "12")!;
            var (status, before, _) = await Get("email/12");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("0:25:00", before);

            AddRunner(Db.GetDistance(p.EventSpecific.DistanceIdentifier)!, "12", "Jane", "F", chipSeconds: 1600);
            server.UpdateInformation();

            var (_, after, _) = await Get("email/12");
            Assert.Contains("0:26:40", after);
        }

        [Fact]
        public async Task StaticFiles_AreServedWithContentTypes()
        {
            var (cssStatus, _, cssType) = await Get("css/bootstrap.min.css");
            Assert.Equal(HttpStatusCode.OK, cssStatus);
            Assert.Equal("text/css", cssType);
            var (jsStatus, _, jsType) = await Get("js/bootstrap.bundle.min.js");
            Assert.Equal(HttpStatusCode.OK, jsStatus);
            Assert.Equal("text/javascript", jsType);
            foreach ((string path, string type) in new[] { ("css/results.css", "text/css"), ("js/results.js", "text/javascript"),
                ("images/logo.png", "image/png"), ("fonts/Roboto_Condensed-Regular.ttf", "font/ttf") })
            {
                using HttpResponseMessage file = await client.GetAsync($"http://localhost:{port}/{path}", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, file.StatusCode);
                Assert.Equal(type, file.Content.Headers.ContentType?.MediaType);
            }
        }

        [Fact]
        public async Task UnknownPath_IsNotFound()
        {
            var (status, body, _) = await Get("nothing-here");
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Equal("", body);
        }

        [Fact]
        public async Task MissingStaticFile_IsNotFound()
        {
            var (status, _, _) = await Get("css/missing.css");
            Assert.Equal(HttpStatusCode.NotFound, status);
        }

        [Fact]
        public void UpdateInformation_DoesNotDoubleParticipantCounts()
        {
            server.UpdateInformation();
            server.UpdateInformation();

            var counts = (Dictionary<string, int>)typeof(HttpServer)
                .GetField("NumberOverallParticipants", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(server)!;
            Assert.Equal(3, counts["5K"]);
        }

        [Fact]
        public async Task UpdateInformation_RefreshesResults()
        {
            var (_, before, _) = await Get("results/data");
            Assert.DoesNotContain("Zed", before);

            AddRunner(Db.GetDistances(theEvent.Identifier).Single(), "15", "Zed", "M");
            server.UpdateInformation();

            var (_, after, _) = await Get("results/data");
            Assert.Contains("Zed", after);
        }
    }

    /// <summary>The command that lets the web server listen on Windows and opens the firewall for it.</summary>
    public class HttpServerSetupCommandTests
    {
        [Fact]
        public void Reserves_the_prefix_the_server_listens_on_and_opens_that_port()
        {
            string command = HttpServer.SetupCommandFor(8123);

            Assert.Contains($"netsh http add urlacl url={HttpServer.Prefix("*", 8123)} user=everyone", command);
            Assert.Contains("url=http://*:8123/ ", command);
            Assert.Contains("netsh advfirewall firewall add rule", command);
            Assert.Contains("localport=8123", command);
        }

        [Fact]
        public void Is_only_offered_on_windows_for_the_apps_port()
        {
            Assert.Equal(OperatingSystem.IsWindows() ? HttpServer.SetupCommandFor(HttpServer.DefaultPort) : null, HttpServer.SetupCommand);
            Assert.Equal(6933, HttpServer.DefaultPort);
        }
    }
}
