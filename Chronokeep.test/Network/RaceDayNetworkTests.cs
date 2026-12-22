using Chronokeep.Network;
using Chronokeep.Network.Registration;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronoKeepAPI;
using Chronokeep.Test.MemStore;
using Chronokeep.Test.Timing;
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using Chronokeep.Timing.Interfaces;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>Readers, tablets, the web server, texts, and uploads, on the memory store like in the app.</summary>
    public class RaceDayNetworkTests : MemStoreTestBase
    {
        private readonly Event ev;
        private readonly Distance distance;
        private readonly Chronokeep.Interfaces.UI.IMainWindow window;
        private readonly FakeMainWindow fake;

        public RaceDayNetworkTests()
        {
            ev = AddCurrentEvent();
            distance = AddStoreDistance(ev.Identifier);
            ev = Store.GetCurrentEvent()!;
            ev.StartSeconds = 8 * 3600;
            Store.UpdateEvent(ev);
            Constants.Settings.SetupSettings(Store);
            window = FakeMainWindow.Create(out fake);
        }

        private Participant Person(string bib, string first = "Jane", Distance? theirs = null) => AddStoreParticipant(ev.Identifier, theirs ?? distance, bib, first);

        private void AddResult(Participant p, int occurrence, int seconds, int status = TC.TIMERESULT_STATUS_PROCESSED)
        {
            Store.AddChipReads([new ChipRead(ev.Identifier, TC.LOCATION_FINISH, $"X{p.Bib}-{occurrence}", new DateTime(2026, 6, 15, 8, 0, 0).AddSeconds(seconds))]);
            int read = Store.GetChipReads(ev.Identifier).Max(x => x.ReadId);
            Store.AddTimingResult(new TimeResult(ev.Identifier, read, p.EventSpecific.Identifier, TC.LOCATION_FINISH, TC.SEGMENT_FINISH, occurrence, seconds, 0, "", seconds, 0, DateTime.Now.AddSeconds(seconds), p.Bib, status, "") { Place = 1 });
        }

        private static int FreePort()
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int output = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return output;
        }

        private static bool Wait(Func<bool> condition, int seconds = 5)
        {
            DateTime until = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < until && !condition()) Thread.Sleep(20);
            return condition();
        }

        // Readers

        [Fact]
        public void A_garbled_ultra_line_doesnt_lose_the_reads_around_it()
        {
            RfidUltraInterface reader = new(Store, TC.LOCATION_FINISH, window);

            reader.ParseMessages("0,111,1000,0,1,-50,0,1,1,2026,0,1\n0,222,xx,0,1,-50,0,1,1,2026,0,1\n0,333\n0,444,1000,0,1,-50,0,1,1,2026,0,1\n", null!);

            Assert.Equal(["111", "444"], Store.GetChipReads(ev.Identifier).Select(x => x.ChipNumber).Order());
        }

        [Fact]
        public void An_empty_or_garbled_ipico_line_doesnt_stop_the_reader()
        {
            IpicoInterface reader = new(Store, TC.LOCATION_FINISH, Constants.Readers.SYSTEM_IPICO, window);
            using Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            reader.ParseMessages("\naa0005800000000101999999999999" + "000000\n", socket);
            reader.ParseMessages("aa0005800000000201012606150800000000\r\n", socket);

            Assert.Equal("058000000002", Assert.Single(Store.GetChipReads(ev.Identifier)).ChipNumber);
        }

        // Texts

        [Theory]
        [InlineData(TC.TIMERESULT_STATUS_PROCESSED, "", 1)]
        [InlineData(TC.TIMERESULT_STATUS_DNF, "", 0)]
        [InlineData(TC.TIMERESULT_STATUS_DNS, "", 0)]
        [InlineData(TC.TIMERESULT_STATUS_PROCESSED, "removed_removed", 0)]
        public void Texts_only_go_out_for_people_who_crossed(int status, string removed, int expected)
        {
            distance.SmsEnabled = true;
            Participant p = Person("1");
            p.EventSpecific.Removed = removed;
            TimeResult result = new(ev.Identifier, 1, p.EventSpecific.Identifier, TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 0, 0, "", 0, 0, DateTime.Now, "1", status, "");
            result.SetParticipant(p);

            Assert.Equal(expected, TimingWorker.GetSmsResults([result], new() { [distance.Name] = distance }, [], DateTime.Now.AddMinutes(-15)).Count);
        }

        // Uploads

        [Theory]
        [InlineData(true, TC.TIMERESULT_STATUS_PROCESSED, 1)]
        [InlineData(false, TC.TIMERESULT_STATUS_PROCESSED, 0)]
        [InlineData(true, TC.TIMERESULT_STATUS_DNF, 0)]
        public async Task A_backyard_only_uploads_the_distances_chosen(bool chosen, int status, int expected)
        {
            ev.EventType = TC.EVENT_TYPE_BACKYARD_ULTRA;
            ev.UploadSpecific = true;
            Store.UpdateEvent(ev);
            distance.Upload = chosen;
            Store.UpdateDistance(distance);
            Store.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, "X");
            AddResult(Person("1"), 1, 600, status);
            using FakeApiServer server = new() { ResponseBody = "{\"count\":1}" };

            // A full batch is sent by different code than what's left over.
            List<TimeResult> one = Store.GetTimingResults(ev.Identifier);
            ApiObject api = new(1, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "", "t", "");
            await ApiController.UploadResults(one, api, ["a", "b"], Store, null, null, ev);
            Assert.Equal(expected, server.Requests.Count(r => r.Path == "results/add"));
            await ApiController.UploadResults([.. Enumerable.Repeat(one[0], TC.API_LOOP_COUNT)], api, ["a", "b"], Store, null, null, ev);
            Assert.Equal(expected * 2, server.Requests.Count(r => r.Path == "results/add"));
        }

        [Fact]
        public void Stopping_uploads_twice_is_fine()
        {
            ApiController.Shutdown();
            ApiController.Shutdown();

            // Take back the signal so it isn't there for the next thing that waits on it.
            Semaphore waiter = (Semaphore)typeof(ApiController).GetField("Waiter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            Assert.True(waiter.WaitOne(0));
        }

        // Web server

        private async Task Serve(Func<HttpClient, HttpServer, Task> check)
        {
            int port = FreePort();
            HttpServer server = new(Store, port, "localhost");
            using HttpClient client = new() { BaseAddress = new Uri($"http://localhost:{port}/") };
            try
            {
                await check(client, server);
            }
            finally
            {
                server.Stop();
            }
        }

        [Theory]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA, "08:00")]
        [InlineData(TC.EVENT_TYPE_DISTANCE, "09:00")]
        public async Task The_announcers_clock_counts_from_the_start(int eventType, string expected)
        {
            ev.EventType = eventType;
            Store.UpdateEvent(ev);
            distance.StartOffsetSeconds = 3600;
            Store.UpdateDistance(distance);

            await Serve(async (client, _) =>
            {
                JsonElement data = JsonDocument.Parse(await client.GetStringAsync("announcer/data", TestContext.Current.CancellationToken)).RootElement;
                long start = data.GetProperty("clocks")[0].GetProperty("start").GetInt64();
                Assert.Equal(expected, DateTimeOffset.FromUnixTimeMilliseconds(start).ToLocalTime().ToString("HH:mm"));
            });
        }

        [Fact]
        public async Task The_results_page_leaves_out_removed_runners_and_shows_names_as_typed()
        {
            AddResult(Person("1", "<b>Eve</b>"), 1, 600);
            Participant gone = Person("2", "Gone");
            AddResult(gone, 1, 700);
            gone.EventSpecific.Removed = "removed_removed";
            Store.UpdateParticipant(gone);
            Store.GetTimingResults(ev.Identifier).Single(x => x.Bib == "2").SetParticipant(gone);

            await Serve(async (client, _) =>
            {
                // The page fetches its results and writes names as text, so they're shown as typed.
                using System.Text.Json.JsonDocument data = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("results/data", TestContext.Current.CancellationToken));
                List<System.Text.Json.JsonElement> results = [.. data.RootElement.GetProperty("results").EnumerateObject().SelectMany(d => d.Value.EnumerateArray())];
                Assert.DoesNotContain(results, r => r.GetProperty("bib").GetString() == "2");
                Assert.Equal("<b>Eve</b>", results.Single(r => r.GetProperty("bib").GetString() == "1").GetProperty("first").GetString());
                using HttpResponseMessage page = await client.GetAsync("part/2", TestContext.Current.CancellationToken);
                Assert.Equal(System.Net.HttpStatusCode.NotFound, page.StatusCode);
                Assert.DoesNotContain("Gone", await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            });
        }

        [Theory]
        [InlineData(TC.EVENT_TYPE_TIME, 2, ">6.2<")]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA, 3, ">6.2<")]
        public async Task A_printed_result_is_the_last_lap_completed(int eventType, int lastOccurrence, string covered)
        {
            ev.EventType = eventType;
            Store.UpdateEvent(ev);
            Distance linked = AddStoreDistance(ev.Identifier, "Early", distance.Identifier);
            Participant p = Person("1", "Ann");
            Person("2", "Ben", linked);
            Participant gone = Person("3", "Gone");
            gone.EventSpecific.Removed = "removed_removed";
            Store.UpdateParticipant(gone);
            AddResult(p, 1, 600);
            AddResult(p, lastOccurrence, 1260);
            AddResult(p, lastOccurrence + 2, 2000, TC.TIMERESULT_STATUS_DNF);

            await Serve(async (client, _) =>
            {
                string print = await client.GetStringAsync("print/1", TestContext.Current.CancellationToken);
                Assert.Contains("0:21:00", print);
                Assert.Contains(covered, print);
                Assert.Contains("3:23", print);
                // Ann and Ben. Gone was removed, and Ben's distance is linked to Ann's.
                Assert.Contains(">2<", print);
                Assert.DoesNotContain(">3<", print);
            });
        }

        // Registration

        private static string Ask(TcpClient client, string message, int timeout = 4000)
        {
            client.ReceiveTimeout = timeout;
            client.GetStream().Write(Encoding.UTF8.GetBytes(message + "\n"));
            byte[] buffer = new byte[4096];
            return Encoding.UTF8.GetString(buffer, 0, client.GetStream().Read(buffer));
        }

        private async Task Register(Func<RegistrationWorker, int, Task> check)
        {
            int port = FreePort();
            RegistrationWorker worker = new(Store, window, IPAddress.Loopback, port);
            Thread thread = new(worker.Run) { IsBackground = true };
            thread.Start();
            Assert.True(Wait(worker.IsRunning));
            try
            {
                await check(worker, port);
            }
            finally
            {
                worker.Stop();
                Assert.True(thread.Join(20000), "registration to stop");
            }
        }

        [Fact]
        public async Task A_tablet_that_stops_listening_doesnt_hold_up_the_others()
        {
            Store.AddParticipants([.. Enumerable.Range(1, 4000).Select(i => NewParticipant(ev.Identifier, distance, i.ToString(), $"First{i}", $"Last{i}"))]);
            await Register(async (_, port) =>
            {
                using TcpClient asleep = new() { ReceiveBufferSize = 4096 };
                await asleep.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
                for (int i = 0; i < 6; i++)
                {
                    asleep.GetStream().Write(Encoding.UTF8.GetBytes("{\"command\":\"participant_get\"}\n"));
                }
                await Task.Delay(800, TestContext.Current.CancellationToken);
                using TcpClient awake = new();
                await awake.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);

                Assert.Contains("registration", Ask(awake, "{\"command\":\"connect\"}"));

                asleep.LingerState = new LingerOption(true, 0);
                asleep.Close();
                await Task.Delay(500, TestContext.Current.CancellationToken);
                Assert.Contains("registration", Ask(awake, "{\"command\":\"connect\"}"));
            });
        }

        [Fact]
        public async Task Someone_added_after_theyve_been_read_is_scored_again()
        {
            Store.AddBibChipAssociation(ev.Identifier, [new BibChipAssociation { Bib = "5", Chip = "C5" }]);
            Store.AddChipReads([new ChipRead(ev.Identifier, TC.LOCATION_FINISH, "C5", new DateTime(2026, 6, 15, 9, 0, 0))]);
            void Score()
            {
                ChipRead read = Store.GetChipReads(ev.Identifier)[0];
                read.Status = TC.CHIPREAD_STATUS_USED;
                Store.UpdateChipRead(read);
            }
            bool Again() => Store.GetChipReads(ev.Identifier)[0].Status == TC.CHIPREAD_STATUS_NONE;
            string Person(string bib, string first, string id = "") =>
                $"{{\"id\":\"{id}\",\"bib\":\"{bib}\",\"first\":\"{first}\",\"last\":\"L\",\"birthdate\":\"1990/01/02\",\"gender\":\"Woman\",\"distance\":\"5K\",\"mobile\":\"\",\"sms\":false,\"apparel\":\"\"}}";
            await Register(async (_, port) =>
            {
                using TcpClient tablet = new();
                await tablet.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
                void Send(string message) => tablet.GetStream().Write(Encoding.UTF8.GetBytes(message + "\n"));

                Score();
                Send($"{{\"command\":\"participant_add\",\"participant\":{Person("6", "Ben")}}}");
                Assert.True(Wait(() => Store.GetParticipants(ev.Identifier).Count == 1));
                Assert.True(Wait(() => fake.Calls.Contains("UpdateParticipantsFromRegistration")));
                Assert.False(Again());

                Send($"{{\"command\":\"participant_add\",\"participant\":{Person("5", "Ann")}}}");
                Assert.True(Wait(Again), "someone with a read added");
                Assert.True(Wait(() => fake.Calls.Contains("NetworkClearResults")));

                Score();
                string id = Store.GetParticipants(ev.Identifier).Single(x => x.Bib == "5").EventSpecific.Identifier.ToString();
                Send($"{{\"command\":\"participant_update\",\"participant\":{Person("7", "Ann", id)}}}");
                Assert.True(Wait(Again), "someone with a read changed");

                Score();
                Send($"{{\"command\":\"participant_add_update\",\"participants\":[{Person("5", "Ann", id)}]}}");
                Assert.True(Wait(Again), "someone given a bib with a read");

                Score();
                Send($"{{\"command\":\"participant_add_update\",\"participants\":[{Person("5", "Cat")}]}}");
                Assert.True(Wait(Again), "several added");
            });
        }

        [Fact]
        public async Task A_distance_thats_renamed_isnt_offered_under_its_old_name()
        {
            await Register(async (worker, port) =>
            {
                using TcpClient tablet = new();
                await tablet.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
                Assert.Contains("\"5K\"", Ask(tablet, "{\"command\":\"participant_get\"}"));
                distance.Name = "10K";
                Store.UpdateDistance(distance);
                worker.UpdateDistances();
                await Task.Delay(1200, TestContext.Current.CancellationToken);
                using TcpClient other = new();
                await other.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);

                string answer = Ask(other, "{\"command\":\"participant_get\"}");

                Assert.Contains("\"10K\"", answer);
                Assert.DoesNotContain("\"5K\"", answer);
            });
        }

        // Objects

        [Fact]
        public void A_read_before_the_start_has_a_negative_net_time()
        {
            ChipRead read = new(ev.Identifier, TC.LOCATION_FINISH, "C", new DateTime(2026, 6, 15, 8, 0, 0)) { Start = new DateTime(2026, 6, 15, 8, 30, 0) };
            Assert.Equal("-0:30:00.000", read.NetTime);
            read.Start = new DateTime(2026, 6, 15, 7, 30, 0);
            Assert.Equal("0:30:00.000", read.NetTime);
        }

        [Fact]
        public void Louisiana_is_shortened()
        {
            Participant p = NewParticipant(ev.Identifier, distance, "1");
            typeof(Participant).GetProperty("State")!.SetValue(p, "Louisiana");
            p.FormatData(false);

            Assert.Equal("LA", p.State);
        }
    }
}
