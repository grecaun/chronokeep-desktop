using Chronokeep.Objects.ChronokeepRemote;

namespace Chronokeep.Test.Network
{
    /// <summary>The status line shown under each reader in the Remote Readers window, built from its latest heartbeat.</summary>
    public class HeartbeatStatusTests
    {
        private static readonly DateTimeOffset Now = new(2026, 6, 15, 8, 0, 0, TimeSpan.Zero);

        private static ReaderHeartbeat Beat(
            TimeSpan age = default,
            string device = "Portal 1",
            string battery = "13150",
            bool charging = false,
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
                    Temperature = temperature,
                    ReadersConnected = connected,
                    ReadersTotal = total,
                    Reading = reading,
                    UploadErrors = uploadErrors,
                    Uptime = uptime,
                    Hash = hash,
                },
            };

        private static List<StatusPart> Describe(ReaderHeartbeat? beat) => HeartbeatStatus.Describe("Finish", beat, Now);

        private static StatusPart Part(ReaderHeartbeat beat, string startsWith) =>
            Describe(beat).Single(p => p.Text.StartsWith(startsWith));

        [Fact]
        public void A_healthy_portal_shows_everything_plainly()
        {
            var parts = Describe(Beat(age: TimeSpan.FromSeconds(30), temperature: 52.3));

            Assert.Equal(
                ["Seen 30s ago", "Portal 1", "13.15 V", "52.3 °C", "2/2 readers connected", "Reading", "Up 1h 2m", "Chronokeep Portal v0.2.4"],
                parts.Select(p => p.Text));
            Assert.DoesNotContain(parts, p => p.Level is StatusLevel.Warning or StatusLevel.Danger);
            Assert.Equal(StatusLevel.Muted, parts.Single(p => p.Text.StartsWith("Up")).Level);
        }

        [Fact]
        public void No_heartbeat_says_so()
        {
            Assert.Equal([new StatusPart("No status in the last day", StatusLevel.Muted)], Describe(null));
        }

        [Theory]
        [InlineData(2, "Seen just now", StatusLevel.Normal)]
        [InlineData(45, "Seen 45s ago", StatusLevel.Normal)]
        [InlineData(180, "Seen 3m ago", StatusLevel.Normal)]
        [InlineData(181, "Seen 3m ago", StatusLevel.Warning)]
        [InlineData(615, "Seen 10m ago", StatusLevel.Warning)]
        [InlineData(7500, "Seen 2h 5m ago", StatusLevel.Warning)]
        public void Last_seen_warns_once_a_few_heartbeats_are_missed(int seconds, string text, StatusLevel level)
        {
            Assert.Equal(new StatusPart(text, level), Describe(Beat(age: TimeSpan.FromSeconds(seconds)))[0]);
        }

        [Theory]
        [InlineData(74.9, StatusLevel.Normal)]
        [InlineData(75.0, StatusLevel.Warning)]
        [InlineData(79.9, StatusLevel.Warning)]
        [InlineData(80.0, StatusLevel.Danger)]
        public void Temperature_warns_at_portals_limits(double temperature, StatusLevel level)
        {
            Assert.Equal(level, Part(Beat(temperature: temperature), $"{temperature:0.0}").Level);
        }

        [Fact]
        public void Battery_shows_volts_and_charging()
        {
            Assert.Equal("13.90 V, charging", Part(Beat(battery: "13900", charging: true), "13.90").Text);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("")]
        [InlineData("n/a")]
        public void No_battery_monitor_leaves_battery_out(string battery)
        {
            Assert.DoesNotContain(Describe(Beat(battery: battery)), p => p.Text.EndsWith(" V") || p.Text.Contains("charging"));
        }

        [Fact]
        public void Disconnected_readers_and_upload_errors_warn()
        {
            var beat = Beat(connected: 1, total: 2, reading: false, uploadErrors: 3);

            Assert.Equal(new StatusPart("1/2 readers connected", StatusLevel.Warning), Part(beat, "1/2"));
            Assert.Equal(new StatusPart("Not reading"), Part(beat, "Not reading"));
            Assert.Equal(new StatusPart("3 upload errors", StatusLevel.Warning), Part(beat, "3 upload"));
            Assert.Equal("1 upload error", Part(Beat(uploadErrors: 1), "1 upload").Text);
        }

        [Fact]
        public void A_device_without_readers_or_details_shows_only_what_it_sent()
        {
            var parts = Describe(Beat(device: "Finish", battery: "", connected: 0, total: 0, uptime: 0, hash: ""));

            // The device name matches the reader name, so it isn't repeated.
            Assert.Equal(["Seen just now"], parts.Select(p => p.Text));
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
