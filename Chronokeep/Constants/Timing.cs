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

namespace Chronokeep.Constants
{
    public static class Timing
    {
        public const int LOCATION_START = -1;
        public const int LOCATION_FINISH = -2;
        public const int LOCATION_ANNOUNCER = -3;
        // How many seconds late an announcer read can be and still be new, since remote reads have to be uploaded and downloaded first.
        public const int ANNOUNCER_MAX_DELAY = 120;
        public const int LOCATION_DUMMY = -12;

        public const int SEGMENT_FINISH = -1;
        public const int SEGMENT_START = -2;
        public const int SEGMENT_NONE = -3;

        // A normal segment is one point on the course. A loop segment is a part of the course that's run more than once,
        // with sub-segments (normal segments whose parent is the loop) for the points inside it.
        public const int SEGMENT_TYPE_NORMAL = 0;
        public const int SEGMENT_TYPE_LOOP = 1;
        public const int SEGMENT_NO_PARENT = -1;

        public const int CHIPREAD_STATUS_NONE = 0; // If this value changes, SQLiteInterface version must be updated to reflect said change.
        public const int CHIPREAD_STATUS_UNUSEDSTART = 1;
        public const int CHIPREAD_STATUS_IGNORE = 2;
        public const int CHIPREAD_STATUS_PRESTART = 3;
        public const int CHIPREAD_STATUS_USED = 4;
        public const int CHIPREAD_STATUS_WITHINIGN = 5;  // Within the ignore period
        public const int CHIPREAD_STATUS_OVERMAX = 6; // over max occurrences
        public const int CHIPREAD_STATUS_UNKNOWN = 7; // Unknown chip read
        public const int CHIPREAD_STATUS_STARTTIME = 8;
        public const int CHIPREAD_STATUS_DNF = 9;
        public const int CHIPREAD_STATUS_ANNOUNCER_SEEN = 10;
        public const int CHIPREAD_STATUS_ANNOUNCER_USED = 11;
        public const int CHIPREAD_STATUS_DNS = 12;
        public const int CHIPREAD_STATUS_AFTER_DNS = 13;
        public const int CHIPREAD_STATUS_DNF_IGNORE = 14;
        public const int CHIPREAD_STATUS_DNS_IGNORE = 15;
        public const int CHIPREAD_STATUS_AFTER_FINISH = 16;
        public const int CHIPREAD_STATUS_AUTO_DNF = 17;

        public const int TIMERESULT_STATUS_NONE = 0;
        public const int TIMERESULT_STATUS_DNF = 1;
        public const int TIMERESULT_STATUS_DNS = 2;
        public const int TIMERESULT_STATUS_PROCESSED = 3;

        public const int TIMERESULT_UPLOADED_FALSE = 0;
        public const int TIMERESULT_UPLOADED_TRUE = 1;

        public const int CHIPREAD_TYPE_MANUAL = 1;
        public const int CHIPREAD_TYPE_CHIP = 0;  // If this value changes, SQLiteInterface version must be updated to reflect said change.

        public const string CHIPREAD_DUMMYCHIP = "";
        public const string CHIPREAD_DUMMYBIB = "";  // If this value changes, SQLiteInterface version must be updated to reflect said change.

        public const int TIMERESULT_DUMMYPERSON = -1;
        public const int TIMERESULT_DUMMYPLACE = -1;
        public const int TIMERESULT_GENDER_MALE = 1;
        public const int TIMERESULT_GENDER_FEMALE = 2;
        public const int TIMERESULT_GENDER_UNKNOWN = 3;
        public const int TIMERESULT_GENDER_NON_BINARY = 4;
        public const int TIMERESULT_DUMMYAGEGROUP = -1;
        public const int TIMERESULT_DUMMYREAD = -1;

        public const int EVENTSPECIFIC_UNKNOWN = 0;
        public const int EVENTSPECIFIC_STARTED = 1;
        public const int EVENTSPECIFIC_FINISHED = 2;
        public const int EVENTSPECIFIC_DNF = 3;
        public const int EVENTSPECIFIC_DNS = 4;

        public const int EVENTSPECIFIC_DEFAULT_VERSION = 0;

        // Seconds a new timing location ignores repeat reads of the same bib for (10 minutes).
        public const int DEFAULT_LOCATION_IGNORE_WITHIN = 600;

        public const int COMMON_AGEGROUPS_DISTANCEID = -1;

        public const int AGEGROUPS_CUSTOM_DISTANCEID = -8;
        public const int AGEGROUPS_LASTGROUP_TRUE = 1;
        public const int AGEGROUPS_LASTGROUP_FALSE = 0;

        public const int EVENT_TYPE_DISTANCE = 0;
        public const int EVENT_TYPE_TIME = 1;
        public const int EVENT_TYPE_BACKYARD_ULTRA = 2;
        // Each distance is scored as distance based or time based, picked on the distance.
        public const int EVENT_TYPE_MIXED = 3;

        public const int TIMINGSYSTEM_UNKNOWN = -1;

        public const int PARTICIPANT_DUMMYIDENTIFIER = -1;
        public const int DISTANCE_DUMMYIDENTIFIER = -1;
        public const int DISTANCE_NO_LINKED_ID = -1;

        // These values are what are sent in the API Result and indicate the type of the result.
        public const int DISTANCE_TYPE_NORMAL = 0;
        public const int DISTANCE_TYPE_DROP = 10;
        public const int DISTANCE_TYPE_EARLY = 11;
        public const int DISTANCE_TYPE_UNOFFICIAL = 12;
        public const int DISTANCE_TYPE_VIRTUAL = 13;
        public const int DISTANCE_TYPE_LATE = 14;
        public const int DISTANCE_TYPE_NOT_RANKED = 15;
        // Not ranked linked distances sort after every ranked distance.
        public const int DISTANCE_NOT_RANKED_RANKING = int.MaxValue;
        public const int API_TYPE_DNF = 30;
        public const int API_TYPE_DNS = 31;

        // API Upload Count
        internal const int API_LOOP_COUNT = 20;

        // Announcer variables
        internal const int ANNOUNCER_LOOP_TIMER = 1;

        private static readonly DateTime UnixDateTime = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime rfidDateTime = new(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long RfidDateToEpoch(DateTime date)
        {
            long ticks = date.Ticks - rfidDateTime.Ticks;
            return ticks / TimeSpan.TicksPerSecond;
        }

        public static DateTime RfidEpochToDate(long date)
        {
            return rfidDateTime.AddTicks(date * TimeSpan.TicksPerSecond);
        }

        public static long UnixDateToEpoch(DateTime date)
        {
            long ticks = date.Ticks - UnixDateTime.Ticks;
            return ticks / TimeSpan.TicksPerSecond;
        }

        private static DateTime UnixEpochToDate(long date)
        {
            return UnixDateTime.AddTicks(date * TimeSpan.TicksPerSecond);
        }

        public static DateTime UtcToLocalDate(long seconds, int milliseconds)
        {
            return Helpers.RaceClock.ToLocal(UnixEpochToDate(seconds)).AddMilliseconds(milliseconds);
        }

        public static long UtcSecondsToRfidSeconds(long seconds)
        {
            return RfidDateToEpoch(Helpers.RaceClock.ToLocal(UnixEpochToDate(seconds)));
        }

        public static readonly Dictionary<int, string> EVENTSPECIFIC_STATUS_NAMES = new()
        {
            { EVENTSPECIFIC_UNKNOWN, "Unknown" },
            { EVENTSPECIFIC_STARTED, "Started" },
            { EVENTSPECIFIC_FINISHED, "Finished" },
            { EVENTSPECIFIC_DNF, "DNF" },
            { EVENTSPECIFIC_DNS, "DNS" },
        };

        public static string SecondsToMinuteTime(long seconds)
        {
            return $"{(seconds % 3600) / 60:D2}:{seconds % 60:D2}";
        }

        /// <summary>
        /// How long someone took for each mile or kilometer, such as 8:20 / mi.
        /// </summary>
        /// <param name="seconds">How long they took.</param>
        /// <param name="meters">How far they went.</param>
        /// <param name="unit">The unit to show it in.</param>
        /// <returns>The pace, or blank if it can't be worked out.</returns>
        public static string Pace(double seconds, double meters, int unit)
        {
            string output = "";
            if (seconds > 0 && meters > 0 && Distances.Meters(unit) > 0)
            {
                // Converting units can leave a whole number of seconds a hair short.
                long pace = (long)((seconds / (meters / Distances.Meters(unit))) + 0.0001);
                // Minutes keep going past an hour, since a lap can have a long rest in it.
                output = $"{pace / 60}:{pace % 60:D2} / {Distances.Abbreviation(unit)}";
            }
            return output;
        }

        public static string SecondsToTime(long seconds)
        {
            return $"{seconds / 3600}:{(seconds % 3600) / 60:D2}:{seconds % 60:D2}";
        }

        public static string ToTime(long seconds, int milliseconds)
        {
            return $"{seconds / 3600:D}:{seconds % 3600 / 60:D2}:{seconds % 60:D2}.{milliseconds:D3}";
        }

        public static string ToTimeOfDay(long seconds, int milliseconds)
        {
            return $"{seconds / 3600:D2}:{seconds % 3600 / 60:D2}:{seconds % 60:D2}.{milliseconds:D3}";
        }
    }
}

