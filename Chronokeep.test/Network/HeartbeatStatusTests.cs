using Chronokeep.Objects.ChronokeepRemote;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// The fields shown for each reader in the Timing page's Remote Status expander, built from its latest heartbeat.
    /// Temperature and battery are left out when the device didn't send them; other fields are always there, with a
    /// muted "--" for anything missing.
    /// </summary>
    public class HeartbeatStatusTests
    {
        private static readonly DateTimeOffset Now = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

        private static ReaderHeartbeat Beat(
            TimeSpan age = default,
            string device = "Portal 1",
            string battery = "13150",
            bool charging = false,
            int? percent = null,
            double? temperature = null,
            int connected = 2,
            int total = 2,
            bool reading = true,
            long uploadErrors = 0,
            long uptime = 3725,
            string hash = "Chronokeep Portal v0.2.4"
            ) => new()
            {
                ReaderName = "Finish",
                Received = Now - age,
                Heartbeat = new RemoteHeartbeat
                {
                    Device = device,
                    Battery = battery,
                    Charging = charging,
                    BatteryPercent = percent,
                    Temperature = temperature,
                    ReadersConnected = connected,
                    ReadersTotal = total,
                    Reading = reading,
                    UploadErrors = uploadErrors,
                    Uptime = uptime,
                    Hash = hash,
                },
            };

        private static ReaderStatus Describe(ReaderHeartbeat? beat) => HeartbeatStatus.Describe("Finish", beat);

        [Fact]
        public void A_healthy_portal_fills_in_every_field_plainly()
        {
            ReaderStatus status = Describe(Beat(temperature: 52.3));

            Assert.Equal("Portal 1", status.Device);
            Assert.Equal(Now, status.Received);
            Assert.Equal(new StatusPart("52.3 °C"), status.Temperature);
            Assert.Equal(new StatusPart("13.15 V"), status.Battery);
            Assert.Equal(new StatusPart("2/2"), status.Readers);
            Assert.Equal(new StatusPart("Reading"), status.Reading);
            Assert.Equal(new StatusPart("Up 1h 2m", StatusLevel.Muted), status.Uptime);
            Assert.Equal(new StatusPart("0 upload errors", StatusLevel.Muted), status.UploadErrors);
            Assert.Equal(new StatusPart("Chronokeep Portal v0.2.4", StatusLevel.Muted), status.Version);
            Assert.Null(status.Message);
        }

        [Fact]
        public void No_heartbeat_shows_only_a_message()
        {
            ReaderStatus status = Describe(null);

            Assert.Equal(new StatusPart("No status in the last day", StatusLevel.Muted), status.Message);
            Assert.Null(status.Received);
            Assert.Null(status.Battery);
        }

        [Fact]
        public void An_unreachable_api_shows_only_a_warning()
        {
            Assert.Equal(new StatusPart("Unable to reach Remote", StatusLevel.Warning), HeartbeatStatus.Unreachable("Remote").Message);
        }

        [Theory]
        [InlineData(-3, "Seen recently", StatusLevel.Normal)]
        [InlineData(2, "Seen recently", StatusLevel.Normal)]
        [InlineData(59, "Seen recently", StatusLevel.Normal)]
        [InlineData(60, "Seen 1m ago", StatusLevel.Normal)]
        [InlineData(180, "Seen 3m ago", StatusLevel.Normal)]
        [InlineData(181, "Seen 3m ago", StatusLevel.Warning)]
        [InlineData(3599, "Seen 59m ago", StatusLevel.Warning)]
        [InlineData(7500, "Seen 2h ago", StatusLevel.Warning)]
        [InlineData(90000, "Seen 1d ago", StatusLevel.Warning)]
        public void Last_seen_shows_only_its_largest_unit_and_warns_once_a_few_heartbeats_are_missed(int seconds, string text, StatusLevel level)
        {
            Assert.Equal(new StatusPart(text, level), HeartbeatStatus.Seen(Now, Now.AddSeconds(seconds)));
        }

        [Theory]
        [InlineData(74.9, StatusLevel.Normal)]
        [InlineData(75.0, StatusLevel.Warning)]
        [InlineData(79.9, StatusLevel.Warning)]
        [InlineData(80.0, StatusLevel.Danger)]
        public void Temperature_warns_at_portals_limits(double temperature, StatusLevel level)
        {
            Assert.Equal(new StatusPart($"{temperature:0.0} °C", level), Describe(Beat(temperature: temperature)).Temperature);
        }

        [Fact]
        public void No_temperature_leaves_it_out()
        {
            Assert.Null(Describe(Beat(temperature: null)).Temperature);
        }

        [Theory]
        [InlineData("13150", "13.15 V")]
        [InlineData("13.15", "13.15 V")]
        [InlineData(" 12990 ", "12.99 V")]
        [InlineData("13.9", "13.90 V")]
        public void Battery_shows_volts_from_portals_that_send_no_percentage(string battery, string text)
        {
            Assert.Equal(new StatusPart(text), Describe(Beat(battery: battery)).Battery);
        }

        [Theory]
        [InlineData(100, StatusLevel.Normal)]
        [InlineData(31, StatusLevel.Normal)]
        [InlineData(30, StatusLevel.Warning)]
        [InlineData(16, StatusLevel.Warning)]
        [InlineData(15, StatusLevel.Danger)]
        [InlineData(0, StatusLevel.Danger)]
        public void Battery_shows_portals_percentage_and_warns_at_its_levels(int percent, StatusLevel level)
        {
            Assert.Equal(new StatusPart($"{percent}%", level), Describe(Beat(battery: "12870", percent: percent)).Battery);
        }

        [Fact]
        public void Charging_is_marked_with_an_arrow()
        {
            Assert.Equal(new StatusPart("Charging ↑"), Describe(Beat(battery: "13900", charging: true)).Battery);
            // older portals send no percentage either way
            Assert.Equal(new StatusPart("Charging ↑"), Describe(Beat(battery: "13.9", charging: true, percent: 80)).Battery);
        }

        [Fact]
        public void A_percentage_without_a_battery_monitor_is_left_out()
        {
            Assert.Null(Describe(Beat(battery: "0", percent: 50)).Battery);
        }

        [Fact]
        public void New_heartbeat_fields_are_read_from_json()
        {
            RemoteHeartbeat? hb = System.Text.Json.JsonSerializer.Deserialize<RemoteHeartbeat>(
                "{\"battery\":\"12870\",\"current_ma\":3820,\"battery_percent\":60}");
            Assert.NotNull(hb);
            Assert.Equal(3820, hb!.CurrentMa);
            Assert.Equal(60, hb.BatteryPercent);
            RemoteHeartbeat? old = System.Text.Json.JsonSerializer.Deserialize<RemoteHeartbeat>("{\"battery\":\"12870\"}");
            Assert.Null(old!.CurrentMa);
            Assert.Null(old.BatteryPercent);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("")]
        [InlineData("n/a")]
        public void No_battery_monitor_leaves_it_out(string battery)
        {
            Assert.Null(Describe(Beat(battery: battery)).Battery);
        }

        [Fact]
        public void Disconnected_readers_and_upload_errors_warn()
        {
            ReaderStatus status = Describe(Beat(connected: 1, total: 2, reading: false, uploadErrors: 3));

            Assert.Equal(new StatusPart("1/2", StatusLevel.Warning), status.Readers);
            Assert.Equal(new StatusPart("Not reading"), status.Reading);
            Assert.Equal(new StatusPart("3 upload errors", StatusLevel.Warning), status.UploadErrors);
            Assert.Equal(new StatusPart("1 upload error", StatusLevel.Warning), Describe(Beat(uploadErrors: 1)).UploadErrors);
        }

        [Fact]
        public void A_device_that_sent_little_still_has_every_field()
        {
            ReaderStatus status = Describe(Beat(device: "Finish", battery: "", connected: 0, total: 0, uptime: 0, hash: ""));

            // The device name matches the reader name, so it isn't repeated.
            Assert.Null(status.Device);
            Assert.Null(status.Temperature);
            Assert.Null(status.Battery);
            Assert.Equal(new StatusPart("0/0", StatusLevel.Muted), status.Readers);
            Assert.Equal(new StatusPart("Not reading", StatusLevel.Muted), status.Reading);
            Assert.Equal(new StatusPart("Up --", StatusLevel.Muted), status.Uptime);
            Assert.Equal(new StatusPart("--", StatusLevel.Muted), status.Version);
        }

        [Theory]
        [InlineData(0, "0s")]
        [InlineData(59, "59s")]
        [InlineData(60, "1m")]
        [InlineData(200, "3m 20s")]
        [InlineData(3600, "1h")]
        [InlineData(90000, "1d 1h")]
        [InlineData(172800, "2d")]
        public void Durations_use_the_two_largest_units(int seconds, string text)
        {
            Assert.Equal(text, HeartbeatStatus.Duration(TimeSpan.FromSeconds(seconds)));
        }
    }
}
