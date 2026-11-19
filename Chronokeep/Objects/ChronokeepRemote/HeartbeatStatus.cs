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
using System.Collections.Generic;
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

    /// <summary>One piece of a reader's status line, such as its battery or temperature.</summary>
    public record StatusPart(string Text, StatusLevel Level = StatusLevel.Normal);

    /// <summary>Turns a reader's latest heartbeat into the short status shown under it in the Remote Readers window.</summary>
    public static class HeartbeatStatus
    {
        /// <summary>Portal sends a heartbeat every minute, so one older than three has missed a few.</summary>
        public static readonly TimeSpan STALE_AFTER = TimeSpan.FromMinutes(3);
        /// <summary>The temperature (°C) where Portal sends its HIGH_TEMP warning.</summary>
        public const double HIGH_TEMP = 75.0;
        /// <summary>The temperature (°C) where Portal sends its MAX_TEMP warning.</summary>
        public const double MAX_TEMP = 80.0;

        public static List<StatusPart> Describe(string readerName, ReaderHeartbeat? beat, DateTimeOffset now)
        {
            if (beat == null)
            {
                return [new StatusPart("No status in the last day", StatusLevel.Muted)];
            }
            RemoteHeartbeat hb = beat.Heartbeat;
            List<StatusPart> output = [];
            TimeSpan age = now - beat.Received;
            output.Add(new StatusPart($"Seen {Ago(age)}", age > STALE_AFTER ? StatusLevel.Warning : StatusLevel.Normal));
            if (hb.Device.Length > 0 && hb.Device != readerName)
            {
                output.Add(new StatusPart(hb.Device));
            }
            // Portal sends the battery in millivolts, and "0" when it has no battery monitor.
            if (long.TryParse(hb.Battery.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long mv) && mv > 0)
            {
                string volts = (mv / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
                output.Add(new StatusPart(hb.Charging ? $"{volts} V, charging" : $"{volts} V"));
            }
            if (hb.Temperature is double temp)
            {
                StatusLevel level = temp >= MAX_TEMP ? StatusLevel.Danger : temp >= HIGH_TEMP ? StatusLevel.Warning : StatusLevel.Normal;
                output.Add(new StatusPart($"{temp.ToString("0.0", CultureInfo.InvariantCulture)} °C", level));
            }
            if (hb.ReadersTotal > 0)
            {
                output.Add(new StatusPart(
                    $"{hb.ReadersConnected}/{hb.ReadersTotal} readers connected",
                    hb.ReadersConnected < hb.ReadersTotal ? StatusLevel.Warning : StatusLevel.Normal
                    ));
                output.Add(new StatusPart(hb.Reading ? "Reading" : "Not reading"));
            }
            if (hb.UploadErrors > 0)
            {
                output.Add(new StatusPart(hb.UploadErrors == 1 ? "1 upload error" : $"{hb.UploadErrors} upload errors", StatusLevel.Warning));
            }
            if (hb.Uptime > 0)
            {
                output.Add(new StatusPart($"Up {Duration(hb.UptimeSpan)}", StatusLevel.Muted));
            }
            if (hb.Hash.Length > 0)
            {
                output.Add(new StatusPart(hb.Hash, StatusLevel.Muted));
            }
            return output;
        }

        /// <summary>
        /// How long ago something happened, like "just now", "45s ago" or "3h 5m ago". Past a minute the seconds are
        /// left off, since the status is only refreshed every minute.
        /// </summary>
        public static string Ago(TimeSpan age)
        {
            if (age < TimeSpan.FromSeconds(5))
            {
                return "just now";
            }
            if (age >= TimeSpan.FromMinutes(1))
            {
                age = TimeSpan.FromMinutes(Math.Floor(age.TotalMinutes));
            }
            return $"{Duration(age)} ago";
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
