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

using Chronokeep.Objects;
using System;

namespace Chronokeep.Helpers
{
    /// <summary>
    /// The race's local time, in the event's time zone. It doesn't jump when daylight saving starts or ends during a race. Times
    /// are saved in UTC and are the race's local time everywhere else, so a race that was running when the clocks changed would
    /// otherwise gain or lose an hour.
    /// </summary>
    internal static class RaceClock
    {
        // Races don't last this long, so further from the start it's the time zone's own time that's wanted.
        private const int MAX_DAYS = 14;

        // When the race started in its local time, or null if it hasn't, and the time zone it's in.
        private sealed record Race(DateTime? Start, TimeZoneInfo Zone);

        private static Race race = new(null, TimeZoneInfo.Local);

        public static DateTime Now => ToLocal(DateTime.UtcNow);

        /// <summary>
        /// Sets the race the clock is for.
        /// </summary>
        public static void Set(Event? theEvent)
        {
            race = theEvent == null ? new(null, TimeZoneInfo.Local) : RaceOf(theEvent);
        }

        private static Race RaceOf(Event theEvent) => new(StartOf(theEvent), TimeZones.Find(theEvent.TimeZone));

        /// <summary>When an event started in its local time, or null if it hasn't.</summary>
        public static DateTime? StartOf(Event theEvent)
        {
            // -1 is a race that hasn't started, 0 is one that started at midnight.
            if (theEvent.StartSeconds < 0 || !EventDates.TryParse(theEvent.Date, out DateTime date))
            {
                return null;
            }
            return date.Date.AddSeconds(theEvent.StartSeconds).AddMilliseconds(theEvent.StartMilliseconds);
        }

        /// <summary>
        /// Converts a UTC time to the race's local time.
        /// </summary>
        public static DateTime ToLocal(DateTime utc) => ToLocal(utc, race.Start, race.Zone);

        /// <summary>
        /// Converts one of the race's local times to UTC.
        /// </summary>
        public static DateTime ToUtc(DateTime local) => ToUtc(local, race.Start, race.Zone);

        /// <summary>Converts a UTC time to an event's local time.</summary>
        public static DateTime ToLocal(DateTime utc, Event theEvent) => ToLocal(utc, StartOf(theEvent), TimeZones.Find(theEvent.TimeZone));

        /// <summary>Converts one of an event's local times to UTC.</summary>
        public static DateTime ToUtc(DateTime local, Event theEvent) => ToUtc(local, StartOf(theEvent), TimeZones.Find(theEvent.TimeZone));

        /// <summary>
        /// Converts this computer's time to the race's local time. Readers that don't know their time zone are set to it, since
        /// their reads are taken as the race's local time.
        /// </summary>
        public static DateTime FromComputer(DateTime here) => ToLocal(here.ToUniversalTime());

        /// <summary>Converts one of the race's local times to this computer's time.</summary>
        public static DateTime ToComputer(DateTime local) => ToUtc(local).ToLocalTime();

        internal static DateTime ToLocal(DateTime utc, DateTime? raceStart, TimeZoneInfo zone)
        {
            DateTime output = DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);
            TimeSpan offset = zone.GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
            if (raceStart is { } started)
            {
                TimeSpan startOffset = zone.GetUtcOffset(DateTime.SpecifyKind(started, DateTimeKind.Unspecified));
                // A few days either side of the start is the race, anything else is being looked at some other time.
                if (Math.Abs((output + startOffset - started).TotalDays) <= MAX_DAYS)
                {
                    offset = startOffset;
                }
            }
            return output + offset;
        }

        internal static DateTime ToUtc(DateTime local, DateTime? raceStart, TimeZoneInfo zone)
        {
            DateTime output = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            TimeSpan offset = zone.GetUtcOffset(output);
            if (raceStart is { } started && Math.Abs((output - started).TotalDays) <= MAX_DAYS)
            {
                offset = zone.GetUtcOffset(DateTime.SpecifyKind(started, DateTimeKind.Unspecified));
            }
            return DateTime.SpecifyKind(output - offset, DateTimeKind.Utc);
        }
    }
}
