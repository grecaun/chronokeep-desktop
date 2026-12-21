/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System;
using System.Text.Json.Serialization;

namespace Chronokeep.Objects.ChronokeepRemote
{
    /// <summary>
    /// The status a Chronokeep Portal or Chronokeep Relay last sent to Chronokeep Remote. Battery and charging only come
    /// from Portal, and temperature only from devices that can read theirs.
    /// </summary>
    public class RemoteHeartbeat
    {
        /// <summary>The device's name.</summary>
        [JsonPropertyName("dev")]
        public string Device { get; init; } = "";
        [JsonPropertyName("location")]
        public string Location { get; init; } = "";
        /// <summary>The device's clock when it sent the heartbeat, in Unix milliseconds.</summary>
        [JsonPropertyName("now")]
        public long Now { get; init; }
        /// <summary>How long the device has been running, in seconds.</summary>
        [JsonPropertyName("uptime")]
        public long Uptime { get; init; }
        /// <summary>The battery voltage in millivolts, or "0" or "" when the device has no battery monitor.</summary>
        [JsonPropertyName("battery")]
        public string Battery { get; init; } = "";
        [JsonPropertyName("charging")]
        public bool Charging { get; init; }
        /// <summary>The device's software and version, like "Chronokeep Portal v0.2.4".</summary>
        [JsonPropertyName("hash")]
        public string Hash { get; init; } = "";
        [JsonPropertyName("upload_errors")]
        public long UploadErrors { get; init; }
        [JsonPropertyName("readers_connected")]
        public int ReadersConnected { get; init; }
        [JsonPropertyName("readers_total")]
        public int ReadersTotal { get; init; }
        /// <summary>Whether any of the device's readers is reading.</summary>
        [JsonPropertyName("reading")]
        public bool Reading { get; init; }
        [JsonPropertyName("chip_type")]
        public string ChipType { get; init; } = "";
        /// <summary>The device's CPU temperature in degrees Celsius, or null when it couldn't be read.</summary>
        [JsonPropertyName("temperature")]
        public double? Temperature { get; init; }
        /// <summary>The current drawn from the battery in milliamps, or null when the device has no current sensor.</summary>
        [JsonPropertyName("current_ma")]
        public int? CurrentMa { get; init; }
        /// <summary>
        /// The battery percentage the device shows (0 to 100), or null when it didn't send one: while it's charging, or
        /// from Portal versions that only sent the voltage.
        /// </summary>
        [JsonPropertyName("battery_percent")]
        public int? BatteryPercent { get; init; }

        /// <summary>The device's clock when it sent the heartbeat.</summary>
        [JsonIgnore]
        public DateTimeOffset DeviceTime => DateTimeOffset.FromUnixTimeMilliseconds(Now);

        /// <summary>How long the device has been running.</summary>
        [JsonIgnore]
        public TimeSpan UptimeSpan => TimeSpan.FromSeconds(Uptime);
    }

    /// <summary>The latest heartbeat Chronokeep Remote has for one reader (one of the account's keys).</summary>
    public class ReaderHeartbeat
    {
        [JsonPropertyName("reader")]
        public string ReaderName { get; init; } = "";
        [JsonPropertyName("heartbeat")]
        public RemoteHeartbeat Heartbeat { get; init; } = new();
        /// <summary>When Chronokeep Remote received the heartbeat, by its own clock.</summary>
        [JsonPropertyName("received")]
        public DateTimeOffset Received { get; init; }
    }
}
