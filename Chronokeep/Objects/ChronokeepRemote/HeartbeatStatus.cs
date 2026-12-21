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
using System.Globalization;

namespace Chronokeep.Objects.ChronokeepRemote
{
    public enum StatusLevel
    {
        Normal,
        Muted,
        Warning,
        Danger,
    }

    /// <summary>One piece of a reader's status, such as its battery or temperature.</summary>
    public record StatusPart(string Text, StatusLevel Level = StatusLevel.Normal);

    /// <summary>
    /// A reader's latest status, split into the fixed fields the Remote Status expander lays out in the same place
    /// for every reader. Temperature and battery are null when the device didn't send them (it has no sensor or
    /// battery monitor), and left blank; other fields the device didn't send show a muted placeholder. When there's
    /// no heartbeat to show, only <see cref="Message"/> is set.
    /// </summary>
    public sealed record ReaderStatus
    {
        /// <summary>The device's own name, when it differs from the reader's.</summary>
        public string? Device { get; init; }
        /// <summary>When Chronokeep Remote received the heartbeat; the "last seen" field counts up from this.</summary>
        public DateTimeOffset? Received { get; init; }
        /// <summary>Null when the device can't read its temperature.</summary>
        public StatusPart? Temperature { get; init; }
        /// <summary>Null when the device has no battery monitor.</summary>
        public StatusPart? Battery { get; init; }
        public StatusPart? Readers { get; init; }
        public StatusPart? Reading { get; init; }
        public StatusPart? Uptime { get; init; }
        public StatusPart? UploadErrors { get; init; }
        public StatusPart? Version { get; init; }
        /// <summary>Shown in place of the fields when there's no heartbeat, such as when the API can't be reached.</summary>
        public StatusPart? Message { get; init; }
    }

    /// <summary>Turns a reader's latest heartbeat into the status shown for it in the Timing page's Remote Status expander.</summary>
    public static class HeartbeatStatus
    {
        /// <summary>Portal sends a heartbeat every minute, so one older than three has missed a few.</summary>
        public static readonly TimeSpan STALE_AFTER = TimeSpan.FromMinutes(3);
        /// <summary>The temperature (°C) where Portal sends its HIGH_TEMP warning.</summary>
        public const double HIGH_TEMP = 75.0;
        /// <summary>The temperature (°C) where Portal sends its MAX_TEMP warning.</summary>
        public const double MAX_TEMP = 80.0;
        /// <summary>Shown for a field the device didn't send.</summary>
        public const string MISSING = "--";
        /// <summary>The battery percentage where Portal sends its BATTERY_LOW warning.</summary>
        public const int BATTERY_LOW_PERCENT = 30;
        /// <summary>The battery percentage where Portal sends its BATTERY_CRITICAL warning.</summary>
        public const int BATTERY_CRITICAL_PERCENT = 15;

        public static ReaderStatus Describe(string readerName, ReaderHeartbeat? beat)
        {
            if (beat == null)
            {
                return new ReaderStatus { Message = new StatusPart("No status in the last day", StatusLevel.Muted) };
            }
            RemoteHeartbeat hb = beat.Heartbeat;
            return new ReaderStatus
            {
                Device = hb.Device.Length > 0 && hb.Device != readerName ? hb.Device : null,
                Received = beat.Received,
                Temperature = Temperature(hb.Temperature),
                Battery = Battery(hb.Battery, hb.Charging, hb.BatteryPercent),
                Readers = hb.ReadersTotal > 0
                    ? new StatusPart($"{hb.ReadersConnected}/{hb.ReadersTotal}", hb.ReadersConnected < hb.ReadersTotal ? StatusLevel.Warning : StatusLevel.Normal)
                    : new StatusPart("0/0", StatusLevel.Muted),
                Reading = hb.ReadersTotal > 0
                    ? new StatusPart(hb.Reading ? "Reading" : "Not reading")
                    : new StatusPart("Not reading", StatusLevel.Muted),
                Uptime = hb.Uptime > 0
                    ? new StatusPart($"Up {Duration(hb.UptimeSpan)}", StatusLevel.Muted)
                    : new StatusPart($"Up {MISSING}", StatusLevel.Muted),
                UploadErrors = hb.UploadErrors switch
                {
                    0 => new StatusPart("0 upload errors", StatusLevel.Muted),
                    1 => new StatusPart("1 upload error", StatusLevel.Warning),
                    _ => new StatusPart($"{hb.UploadErrors} upload errors", StatusLevel.Warning),
                },
                Version = new StatusPart(hb.Hash.Length > 0 ? hb.Hash : MISSING, StatusLevel.Muted),
            };
        }

        /// <summary>The status for each reader on an API that couldn't be reached.</summary>
        public static ReaderStatus Unreachable(string apiName) =>
            new() { Message = new StatusPart($"Unable to reach {apiName}", StatusLevel.Warning) };

        /// <summary>The "last seen" field, which warns once a few heartbeats have been missed.</summary>
        public static StatusPart Seen(DateTimeOffset received, DateTimeOffset now)
        {
            TimeSpan age = now - received;
            return new StatusPart($"Seen {Ago(age)}", age > STALE_AFTER ? StatusLevel.Warning : StatusLevel.Normal);
        }

        private static StatusPart? Temperature(double? temperature)
        {
            if (temperature is not double temp)
            {
                return null;
            }
            StatusLevel level = temp >= MAX_TEMP ? StatusLevel.Danger : temp >= HIGH_TEMP ? StatusLevel.Warning : StatusLevel.Normal;
            return new StatusPart($"{temp.ToString("0.0", CultureInfo.InvariantCulture)} °C", level);
        }

        /// <summary>
        /// The battery level as Portal shows it, coloured at the levels where Portal warns. Portal sends "0" or nothing
        /// for the voltage when it has no battery monitor (null then), and no percentage while charging. Portal versions
        /// that don't send a percentage show their voltage instead, which they send in millivolts ("13150") or, on
        /// older versions, volts ("13.15").
        /// </summary>
        private static StatusPart? Battery(string battery, bool charging, int? percent)
        {
            if (!double.TryParse(battery.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value <= 0)
            {
                return null;
            }
            if (charging)
            {
                return new StatusPart("Charging ↑");
            }
            if (percent is int pct)
            {
                StatusLevel level = StatusLevel.Normal;
                if (BATTERY_CRITICAL_PERCENT >= pct)
                {
                    level = StatusLevel.Danger;
                }
                else if (BATTERY_LOW_PERCENT >= pct)
                {
                    level = StatusLevel.Warning;
                }
                return new StatusPart($"{pct}%", level);
            }
            // No battery Portal runs on is anywhere near 100 V, so anything bigger is millivolts.
            double volts = value >= 100 ? value / 1000.0 : value;
            return new StatusPart($"{volts.ToString("0.00", CultureInfo.InvariantCulture)} V");
        }

        /// <summary>
        /// How long ago something happened, to its largest unit only: "recently" under a minute, then like "5m ago",
        /// "3h ago" or "2d ago". The status isn't refreshed often enough for anything finer to be worth showing.
        /// </summary>
        public static string Ago(TimeSpan age)
        {
            if (age < TimeSpan.FromMinutes(1))
            {
                return "recently";
            }
            if (age < TimeSpan.FromHours(1))
            {
                return $"{(int)age.TotalMinutes}m ago";
            }
            if (age < TimeSpan.FromDays(1))
            {
                return $"{(int)age.TotalHours}h ago";
            }
            return $"{(int)age.TotalDays}d ago";
        }

        /// <summary>A length of time to the two largest units, like "45s", "3m 20s", "2h 5m" or "4d 3h".</summary>
        public static string Duration(TimeSpan span)
        {
            if (span < TimeSpan.Zero)
            {
                span = TimeSpan.Zero;
            }
            if (span.TotalDays >= 1)
            {
                return span.Hours > 0 ? $"{(int)span.TotalDays}d {span.Hours}h" : $"{(int)span.TotalDays}d";
            }
            if (span.TotalHours >= 1)
            {
                return span.Minutes > 0 ? $"{span.Hours}h {span.Minutes}m" : $"{span.Hours}h";
            }
            if (span.TotalMinutes >= 1)
            {
                return span.Seconds > 0 ? $"{span.Minutes}m {span.Seconds}s" : $"{span.Minutes}m";
            }
            return $"{span.Seconds}s";
        }
    }
}
