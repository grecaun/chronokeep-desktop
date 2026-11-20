using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepRemote;
using Chronokeep.Test.Network;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.Timing.Remote;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using System.Globalization;
using System.Net;
using System.Text.Json;
using static Chronokeep.Constants.ApiConstants;
using static Chronokeep.Timing.Remote.RemoteReadsController;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// The Timing page's Remote Status expander: the latest heartbeat of each remote reader set up to download, shown
    /// (and fetched) only while remote reads are being downloaded automatically.
    /// </summary>
    public class RemoteStatusExpanderTests : UiTestBase
    {
        private readonly FakeApiServer server = new();
        private readonly Event theEvent;
        private double? temperature = 50.0;
        private string battery = "13150";
        private string heartbeatReaders = "Finish A,Elsewhere";

        public RemoteStatusExpanderTests()
        {
            theEvent = AddEvent(makeCurrent: true);
            server.Responder = request => request.Path switch
            {
                "heartbeats" => (HttpStatusCode.OK, Heartbeats()),
                _ => (HttpStatusCode.OK, "{}"),
            };
        }

        public override void Dispose()
        {
            base.Dispose();
            server.Dispose();
        }

        private string Heartbeats() => JsonSerializer.Serialize(new
        {
            heartbeats = heartbeatReaders.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(reader => new
            {
                reader,
                received = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                heartbeat = new
                {
                    dev = "Portal 1", location = "Finish Line", now = 0, uptime = 120, battery, charging = false,
                    hash = "Chronokeep Portal v0.2.4", upload_errors = 0, readers_connected = 1, readers_total = 2,
                    reading = true, chip_type = "DEC", temperature,
                },
            }),
        });

        private int AddRemoteApi(FakeApiServer api, string name = "Remote") =>
            Db.AddApi(new ApiObject(0, CHRONOKEEP_REMOTE_SELF, api.Url, name, "tok", ""));

        private void SetUpReaders(int apiId, params string[] names) =>
            Db.AddRemoteReaders(theEvent.Identifier,
                [.. names.Select(n => new RemoteReader(n, apiId, TimingConstants.LOCATION_FINISH, theEvent.Identifier))]);

        private async Task<TimingPage> OpenPage()
        {
            TimingPage page = new(MainWindow, Db);
            Host(page);
            await Settle();
            return page;
        }

        private int HeartbeatRequests() => ServerRequests.Of(server).Count(r => r.Path == "heartbeats");

        private static Expander Expander(TimingPage page) => Find<Expander>(page, "RemoteStatusExpander");

        private static List<RemoteReaderStatus> Rows(TimingPage page) =>
            [.. Find<StackPanel>(page, "RemoteStatusList").Children.Cast<RemoteReaderStatus>()];

        private static async Task<List<RemoteReaderStatus>> LoadedRows(TimingPage page)
        {
            await WaitUntil(() => Rows(page).Count > 0, because: "the remote status to load");
            return Rows(page);
        }

        [AvaloniaFact]
        public async Task Hidden_and_not_fetched_while_remote_downloads_are_off()
        {
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.STOPPED;

            TimingPage page = await OpenPage();
            page.UpdateView();
            await Settle();

            Assert.False(Expander(page).IsVisible);
            Assert.Equal(0, HeartbeatRequests());
        }

        [AvaloniaFact]
        public async Task Hidden_and_not_fetched_without_readers_set_up()
        {
            AddRemoteApi(server);
            MainWindow.RemoteState = RemoteStatus.RUNNING;

            TimingPage page = await OpenPage();
            page.UpdateView();
            await Settle();

            Assert.False(Expander(page).IsVisible);
            Assert.Equal(0, HeartbeatRequests());
        }

        [AvaloniaFact]
        public async Task Shows_only_the_readers_set_up_to_download()
        {
            SetUpReaders(AddRemoteApi(server), "Finish B", "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            temperature = 81.0;

            TimingPage page = await OpenPage();
            List<RemoteReaderStatus> rows = await LoadedRows(page);

            Assert.True(Expander(page).IsVisible);
            // "Elsewhere" sent a heartbeat but isn't set up here, so it isn't shown.
            Assert.Equal(["Finish A", "Finish B"], rows.Select(r => r.ReaderName));
            RemoteReaderStatus a = rows[0];
            Assert.Equal("(Portal 1)", a.DeviceText.Text);
            Assert.Equal(
                ["81.0 °C · 13.15 V · 1/2 · Reading", "Seen recently · Up 2m · 0 upload errors"],
                a.LineTexts);
            Assert.Equal("Chronokeep Portal v0.2.4", a.VersionText.Text);
            Assert.Equal(StatusLevel.Danger, a.TemperatureText.Tag);
            Assert.Equal(StatusLevel.Warning, a.ReadersText.Tag);
            Assert.False(a.MessageText.IsVisible);
            Assert.Equal("No status in the last day", rows[1].MessageText.Text);
            Assert.True(rows[1].MessageText.IsVisible);
            Assert.False(rows[1].BatteryText.IsEffectivelyVisible);
            FakeApiServer.Request request = ServerRequests.Of(server).Single(r => r.Path == "heartbeats");
            Assert.Equal(("GET", "Bearer tok"), (request.Method, request.Authorization));
        }

        [AvaloniaFact]
        public async Task Updating_the_page_does_not_fetch_again_until_the_refresh()
        {
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            TimingPage page = await OpenPage();
            await LoadedRows(page);
            Assert.Equal(1, HeartbeatRequests());

            page.UpdateView();
            page.UpdateView();
            await Settle();
            Assert.Equal(1, HeartbeatRequests());

            temperature = 76.5;
            await page.UpdateRemoteStatus(refresh: true);

            Assert.Equal(2, HeartbeatRequests());
            Assert.Equal("76.5 °C", Rows(page)[0].TemperatureText.Text);
            Assert.Equal(StatusLevel.Warning, Rows(page)[0].TemperatureText.Tag);
        }

        [AvaloniaFact]
        public async Task Stopping_remote_downloads_hides_it()
        {
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            TimingPage page = await OpenPage();
            await LoadedRows(page);

            MainWindow.RemoteState = RemoteStatus.STOPPED;
            page.UpdateView();
            await Settle();

            Assert.False(Expander(page).IsVisible);
            Assert.Empty(Rows(page));
            int requests = HeartbeatRequests();
            await page.UpdateRemoteStatus(refresh: true);
            Assert.Equal(requests, HeartbeatRequests());
        }

        [AvaloniaFact]
        public async Task Readers_set_up_while_downloading_show_up()
        {
            int apiId = AddRemoteApi(server);
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            TimingPage page = await OpenPage();
            Assert.False(Expander(page).IsVisible);

            SetUpReaders(apiId, "Finish A");
            RemoteReadersNotifier.GetRemoteReadersNotifier().Notify();

            Assert.Equal(["Finish A"], (await LoadedRows(page)).Select(r => r.ReaderName));
            Assert.True(Expander(page).IsVisible);
        }

        [AvaloniaFact]
        public async Task An_unreachable_api_says_so_for_its_readers()
        {
            using FakeApiServer broken = new() { Responder = _ => (HttpStatusCode.InternalServerError, """{"message":"down"}""") };
            SetUpReaders(AddRemoteApi(broken, "Broken"), "Start");
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;

            TimingPage page = await OpenPage();
            List<RemoteReaderStatus> rows = await LoadedRows(page);

            Assert.Equal(["Finish A", "Start"], rows.Select(r => r.ReaderName));
            Assert.Equal("Seen recently", rows[0].SeenText.Text);
            Assert.Equal("Unable to reach Broken", rows[1].MessageText.Text);
            Assert.Equal(StatusLevel.Warning, rows[1].MessageText.Tag);
        }

        [AvaloniaFact]
        public async Task Last_seen_keeps_counting_between_fetches()
        {
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            TimingPage page = await OpenPage();
            RemoteReaderStatus row = (await LoadedRows(page)).Single();
            DateTimeOffset received = row.Status.Received!.Value;

            page.UpdateRemoteSeen(received.AddSeconds(42));
            Assert.Equal("Seen recently", row.SeenText.Text);

            page.UpdateRemoteSeen(received.AddMinutes(4).AddSeconds(30));
            Assert.Equal("Seen 4m ago", row.SeenText.Text);
            Assert.Equal(StatusLevel.Warning, row.SeenText.Tag);
            Assert.Equal(1, HeartbeatRequests());
        }

        [AvaloniaFact]
        public async Task A_reader_without_a_temperature_or_battery_leaves_them_out()
        {
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            temperature = null;
            battery = "0";
            TimingPage page = await OpenPage();
            RemoteReaderStatus row = (await LoadedRows(page)).Single();
            await Settle();

            Assert.False(row.TemperatureText.IsVisible);
            Assert.False(row.BatteryText.IsVisible);
            // No gap or stray dot where they'd be.
            Assert.Equal(["1/2 · Reading", "Seen recently · Up 2m · 0 upload errors"], row.LineTexts);
        }

        [AvaloniaFact]
        public async Task A_battery_without_a_temperature_leads_its_line()
        {
            SetUpReaders(AddRemoteApi(server), "Finish A");
            MainWindow.RemoteState = RemoteStatus.RUNNING;
            temperature = null;
            TimingPage page = await OpenPage();
            RemoteReaderStatus row = (await LoadedRows(page)).Single();
            await Settle();

            Assert.Equal("13.15 V · 1/2 · Reading", row.LineTexts.First());
        }
    }
}
