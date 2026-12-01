using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Network;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Test.MemStore;
using Chronokeep.Test.Timing;
using Chronokeep.Timing.Announcer;
using Chronokeep.Timing.Remote;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// A remote reader used as the announcer location, from the remote API through the download loop, the MemStore
    /// and the announcer worker to the data the announcer page asks for.
    /// </summary>
    public class RemoteAnnouncerTests : MemStoreTestBase
    {
        private readonly FakeApiServer remote = new();
        private readonly List<(string Reader, string Id, string Type, long Ms)> reads = [];
        private readonly Event theEvent;
        private readonly Distance distance;
        private readonly int api;
        private readonly FakeMainWindow window;
        private readonly HttpServer web;
        private readonly HttpClient client = new();
        private readonly int port;
        private readonly (int, int, int) previous = (Globals.DownloadInterval, Globals.SeenWindow, Globals.AnnouncerWindow);

        public RemoteAnnouncerTests()
        {
            (Globals.DownloadInterval, Globals.SeenWindow, Globals.AnnouncerWindow) = (1, 5, 45);
            theEvent = AddCurrentEvent();
            RaceClock.Set(null);
            distance = AddStoreDistance(theEvent.Identifier);
            for (int i = 1; i <= 2; i++)
            {
                AddStoreParticipant(theEvent.Identifier, distance, $"{i}", $"Runner{i}");
                Store.AddBibChipAssociation(theEvent.Identifier, [new BibChipAssociation { EventId = theEvent.Identifier, Bib = $"{i}", Chip = $"C{i}" }]);
            }
            api = Store.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_REMOTE, remote.Url, "Remote", "token", ""));
            Use("Announcer", TimingConstants.LOCATION_ANNOUNCER);
            remote.Responder = Respond;
            FakeMainWindow.Create(out window);
            TcpListener l = new(IPAddress.Loopback, 0);
            l.Start();
            port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            web = new HttpServer(Store, port, "localhost");
        }

        public override void Dispose()
        {
            StopRemote();
            StopAnnouncer();
            web.Stop();
            client.Dispose();
            remote.Dispose();
            RaceClock.Set(null);
            (Globals.DownloadInterval, Globals.SeenWindow, Globals.AnnouncerWindow) = previous;
            base.Dispose();
        }

        /// <summary>Gives out reads the way the remote API does.</summary>
        private (HttpStatusCode, string) Respond(FakeApiServer.Request request)
        {
            JsonElement body = JsonDocument.Parse(request.Body).RootElement;
            string name = body.GetProperty("reader").GetString()!;
            long start = body.GetProperty("start").GetInt64(), end = body.GetProperty("end").GetInt64();
            if (end < start) end = start + 360;
            lock (reads)
            {
                var found = reads.Where(r => r.Reader == name && r.Ms / 1000 >= start && r.Ms / 1000 <= end).Select(r => new
                {
                    identifier = r.Id, seconds = r.Ms / 1000, milliseconds = r.Ms % 1000, ident_type = r.Type, type = "reader", antenna = 1, reader = "Z", rssi = "-50",
                }).ToList();
                return (HttpStatusCode.OK, JsonSerializer.Serialize(new { count = found.Count, reads = found.Count == 0 ? null : found }));
            }
        }

        private void Use(string name, int location) =>
            Store.AddRemoteReaders(theEvent.Identifier, [new RemoteReader(name, api, location, theEvent.Identifier)]);

        private void Read(string id, int secondsAgo, string type = "chip", string reader = "Announcer")
        {
            lock (reads) reads.Add((reader, id, type, DateTimeOffset.Now.ToUnixTimeMilliseconds() - secondsAgo * 1000L));
        }

        private static bool WaitFor(Func<bool> condition, int seconds = 8)
        {
            DateTime until = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < until)
            {
                if (condition()) return true;
                Thread.Sleep(40);
            }
            return condition();
        }

        private static bool Stopped() => RemoteReadsController.IsRunning() == RemoteReadsController.RemoteStatus.STOPPED;

        private RemoteReadsController StartRemote(IdbInterface? database = null)
        {
            RemoteReadsController controller = new((Chronokeep.Interfaces.UI.IMainWindow)(object)window, database ?? Store);
            new Thread(controller.Run) { IsBackground = true }.Start();
            Assert.True(WaitFor(() => RemoteReadsController.IsRunning() == RemoteReadsController.RemoteStatus.RUNNING));
            return controller;
        }

        private static void StopRemote()
        {
            RemoteReadsController.Shutdown();
            WaitFor(Stopped);
        }

        private void StartAnnouncer() => Assert.True(AnnouncerWorker.Start(Store));

        private static void StopAnnouncer()
        {
            Thread? running = (Thread?)typeof(AnnouncerWorker).GetField("runThread", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);
            AnnouncerWorker.Shutdown();
            AnnouncerWorker.Notify();
            running?.Join(TimeSpan.FromSeconds(10));
        }

        private List<ChipRead> Saved() => Store.GetChipReads(theEvent.Identifier);

        private bool Processed(int count) => WaitFor(() => Saved().Count == count && Saved().All(r => r.Status != TimingConstants.CHIPREAD_STATUS_NONE));

        private List<string> Page()
        {
            string body = client.GetStringAsync($"http://localhost:{port}/announcer/data?unknown=1").Result;
            return [.. JsonDocument.Parse(body).RootElement.GetProperty("runners").EnumerateArray().Select(r => $"{r.GetProperty("bib")} {r.GetProperty("name")}".Trim())];
        }

        private bool PageShows(params string[] rows) => WaitFor(() => Page().SequenceEqual(rows));

        private int Requests() { lock (remote.Requests) return remote.Requests.Count; }

        [Fact]
        public void Reads_are_announced_and_not_scored()
        {
            Use("Finish", TimingConstants.LOCATION_FINISH);
            StartAnnouncer();
            StartRemote();
            Read("C1", 5);
            Read("2", 3, "bib");
            Read("C1", 1, reader: "Finish");

            Assert.True(PageShows("2 Runner2 Runner", "1 Runner1 Runner"));
            Assert.Equal(TimingConstants.LOCATION_FINISH, Assert.Single(Store.GetUsefulChipReads(theEvent.Identifier)).LocationId);
        }

        [Fact]
        public void Late_read_is_shown_for_the_whole_window()
        {
            Globals.AnnouncerWindow = 30;
            StartAnnouncer();
            StartRemote();
            Read("C1", 90);

            Assert.True(PageShows("1 Runner1 Runner"));
            Thread.Sleep(2500);
            Assert.Equal(["1 Runner1 Runner"], Page());
        }

        [Theory]
        [InlineData(5)]
        [InlineData(0)]
        public void Old_read_does_not_hide_the_runner_coming_by(int window)
        {
            Globals.SeenWindow = window;
            Read("C1", 600);
            StartAnnouncer();
            StartRemote();
            Assert.True(Processed(1));
            Assert.Empty(Page());

            Read("C1", 0);

            Assert.True(PageShows("1 Runner1 Runner"));
        }

        [Fact]
        public void Restarting_the_announcer_goes_by_when_they_were_read()
        {
            // Announced earlier, longer ago than the repeat window.
            Store.AddChipReads([new ChipRead(theEvent.Identifier, TimingConstants.LOCATION_ANNOUNCER, "C1", DateTime.Now.AddMinutes(-20))
                { Status = TimingConstants.CHIPREAD_STATUS_ANNOUNCER_USED }]);
            StartAnnouncer();
            StartRemote();
            Read("C1", 0);

            Assert.True(PageShows("1 Runner1 Runner"));
        }

        [Fact]
        public void Announced_reads_are_not_shown_again_by_a_restart()
        {
            Globals.AnnouncerWindow = 30;
            Store.AddChipReads([new ChipRead(theEvent.Identifier, TimingConstants.LOCATION_ANNOUNCER, "C1", DateTime.Now.AddSeconds(-60))
                { Status = TimingConstants.CHIPREAD_STATUS_ANNOUNCER_USED }]);
            StartAnnouncer();
            Thread.Sleep(500);

            Assert.Empty(Page());
        }

        [Fact]
        public void Recalculating_does_not_process_announcer_reads_again()
        {
            StartAnnouncer();
            StartRemote();
            Read("C1", 2);
            Assert.True(Processed(1));
            int status = Saved()[0].Status;

            Store.ResetTimingResultsEvent(theEvent.Identifier);

            Assert.Equal(status, Saved()[0].Status);
            Assert.Equal(status, Db.GetChipReads(theEvent.Identifier)[0].Status);
        }

        [Fact]
        public void Reads_waiting_for_the_announcer_are_not_unprocessed()
        {
            StartRemote();
            Read("C1", 2);
            Assert.True(WaitFor(() => Saved().Count == 1));

            Assert.False(Store.UnprocessedReadsExist(theEvent.Identifier));
            Assert.False(Db.UnprocessedReadsExist(theEvent.Identifier));
        }

        [Fact]
        public void New_holder_of_a_bib_is_announced()
        {
            Participant removed = Store.GetParticipants(theEvent.Identifier).Single(p => p.Bib == "1");
            AddStoreParticipant(theEvent.Identifier, distance, "1", "New");
            removed.EventSpecific.Removed = "removed_removed";
            Store.UpdateParticipant(removed);
            StartAnnouncer();
            StartRemote();
            Read("C1", 1);

            Assert.True(PageShows("1 New Runner"));
        }

        [Fact]
        public void Read_uploaded_late_is_downloaded()
        {
            StartAnnouncer();
            StartRemote();
            Read("C1", 0);
            Assert.True(WaitFor(() => Saved().Count == 1));

            Read("C2", 100);

            Assert.True(PageShows("1 Runner1 Runner", "2 Runner2 Runner"));
        }

        [Fact]
        public void Read_uploaded_very_late_is_downloaded_with_the_whole_day()
        {
            RemoteReadsController controller = StartRemote();
            Read("C1", 0);
            Assert.True(WaitFor(() => Saved().Count == 1));
            Read("C2", 600);
            int count = Requests();
            Assert.True(WaitFor(() => Requests() >= count + 2));
            Assert.Single(Saved());

            // Pretend the whole day was last asked for 11 minutes ago.
            var full = (Dictionary<RemoteReader, DateTime>)typeof(RemoteReadsController)
                .GetField("lastFullDownload", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(controller)!;
            full[full.Keys.Single()] = DateTime.UtcNow.AddMinutes(-11);

            Assert.True(WaitFor(() => Saved().Count == 2));
        }

        [Fact]
        public void Deleted_read_does_not_come_back()
        {
            StartRemote();
            Read("C1", 2);
            Assert.True(WaitFor(() => Saved().Count == 1));

            Store.DeleteChipReads(Saved());
            int count = Requests();
            Assert.True(WaitFor(() => Requests() >= count + 3));

            Assert.Empty(Saved());
        }

        [Fact]
        public void Ignored_chips_are_not_downloaded()
        {
            Store.AddBibChipAssociation(-1, [new BibChipAssociation { EventId = -1, Bib = "1", Chip = "C1" }]);
            StartRemote();
            Read("C1", 3);
            Read("C2", 2);

            Assert.True(WaitFor(() => Saved().Count > 0));
            Assert.Equal(["C2"], Saved().Select(r => r.ChipNumber));
        }

        [Theory]
        [InlineData("")]
        [InlineData("unheard of")]
        public void Read_that_is_not_a_bib_or_chip_does_not_stop_the_others(string type)
        {
            StartRemote();
            Read("C1", 3, type);
            Read("C2", 2);

            Assert.True(WaitFor(() => Saved().Count > 0));
            Assert.Equal(["C2"], Saved().Select(r => r.ChipNumber));
        }

        [Theory]
        [InlineData(nameof(IdbInterface.AddChipReads), false)]
        [InlineData(nameof(IdbInterface.AddChipReads), true)]
        [InlineData(nameof(IdbInterface.GetRemoteReaders), false)]
        public void Failing_once_does_not_stop_the_downloads(string method, bool busy)
        {
            Read("C1", 2);
            RemoteReadsController controller = StartRemote(FailsOnce.Wrap(Store, method, busy));

            Assert.True(WaitFor(() => Saved().Count == 1));
            Assert.True(WaitFor(() => controller.Errors == 0));
            StopRemote();
            Assert.True(Stopped());
        }

        [Fact]
        public void Stopping_twice_is_fine()
        {
            StartRemote();

            RemoteReadsController.Shutdown();
            RemoteReadsController.Shutdown();

            Assert.True(WaitFor(Stopped));
        }

        [Fact]
        public void Next_download_is_right_after_daylight_saving_ends()
        {
            TimeZoneInfo zone = TimeZoneInfo.Local;
            DateTime? change = null;
            for (DateTime utc = DateTime.UtcNow.Date.AddDays(-1); utc > DateTime.UtcNow.AddDays(-400) && change == null; utc = utc.AddHours(-1))
            {
                if (zone.GetUtcOffset(utc) < zone.GetUtcOffset(utc.AddHours(-1))) change = utc;
            }
            // Nothing to check where the clocks don't change.
            if (change is not { } at) return;
            DateTime start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone).AddHours(-12);
            RaceClock.Set(new Event { Date = start.ToShortDateString(), StartSeconds = (int)start.TimeOfDay.TotalSeconds });
            long read = new DateTimeOffset(DateTime.SpecifyKind(at.AddHours(6), DateTimeKind.Utc)).ToUnixTimeSeconds();
            remote.Responder = _ => (HttpStatusCode.OK, $"{{\"reads\":[{{\"identifier\":\"C1\",\"seconds\":{read},\"milliseconds\":0,\"ident_type\":\"chip\",\"type\":\"reader\"}}]}}");
            StartRemote();
            Assert.True(WaitFor(() => Requests() >= 2));

            Assert.Equal(read - 300, JsonDocument.Parse(remote.Requests[1].Body).RootElement.GetProperty("start").GetInt64());
        }

        [Theory]
        [InlineData(TimingConstants.CHIPREAD_STATUS_DNF, TimingConstants.LOCATION_FINISH)]
        [InlineData(TimingConstants.CHIPREAD_STATUS_NONE, TimingConstants.LOCATION_ANNOUNCER)]
        public void Bib_read_downloaded_again_is_not_a_second_read(int status, int location)
        {
            RemoteRead read = new() { Identifier = "1", Seconds = 1781539200, IdentType = IdentType.bib };
            Store.AddChipReads([read.ConvertToChipRead(theEvent.Identifier, TimingConstants.LOCATION_FINISH)]);
            ChipRead saved = Saved().Single();
            saved.Status = status;
            Store.SetChipReadStatus(saved);

            Store.AddChipReads([read.ConvertToChipRead(theEvent.Identifier, location)]);

            Assert.Single(Saved());
            Assert.Single(Db.GetChipReads(theEvent.Identifier));
        }

        /// <summary>Passes everything on to a database, other than the first call to one method.</summary>
        public class FailsOnce : DispatchProxy
        {
            private IdbInterface inner = null!;
            private string method = "";
            private bool busy, failed;

            public static IdbInterface Wrap(IdbInterface database, string method, bool busy)
            {
                IdbInterface output = Create<IdbInterface, FailsOnce>();
                FailsOnce proxy = (FailsOnce)(object)output;
                (proxy.inner, proxy.method, proxy.busy) = (database, method, busy);
                return output;
            }

            protected override object? Invoke(MethodInfo? target, object?[]? args)
            {
                if (target!.Name == method && !failed)
                {
                    failed = true;
                    return busy ? new List<ChipRead>() : throw new InvalidOperationException("database is locked");
                }
                try
                {
                    return target.Invoke(inner, args);
                }
                catch (TargetInvocationException e)
                {
                    throw e.InnerException!;
                }
            }
        }
    }
}
