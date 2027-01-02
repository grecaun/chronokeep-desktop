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
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.Agents
{
    /// <summary>
    /// Says why a chip read was or wasn't counted. Scoring only saves a status, so the reason is worked out again from the
    /// settings and the person's other reads.
    /// </summary>
    internal static class ReadReasons
    {
        private const string NO_BIB = "Its chip isn't assigned to a bib, so it isn't scored.";

        private static string Counted(RaceData race, ChipRead read, TimeResult result)
        {
            string crossing = $"{race.LocationName(read.LocationId)} crossing {result.Occurrence}";
            string point = race.PointName(result);
            return point == crossing ? $"Counted as {crossing}." : $"Counted as {point}, {crossing}.";
        }

        internal static string Why(RaceData race, ChipRead read)
        {
            string key = RaceData.Key(read);
            Distance? distance = race.DistanceOf(race.PersonFor(key));
            TimingLocation? location = race.Locations.GetValueOrDefault(read.LocationId);
            switch (read.Status)
            {
                case Constants.Timing.CHIPREAD_STATUS_NONE:
                    return "Not scored yet. Reads are scored while Chronokeep is open with this event.";
                case Constants.Timing.CHIPREAD_STATUS_PRESTART:
                    return race.HasStarted
                        ? $"{RaceData.Length(race.StartOf(distance) - read.Time)} before the {(distance == null ? "race" : distance.Name)} started at {race.StartOf(distance):HH:mm:ss.fff}."
                        : "Before the start.";
                case Constants.Timing.CHIPREAD_STATUS_STARTTIME:
                    return $"Their start. The last read at the start line in the first {race.Event.StartWindow}s counts.";
                case Constants.Timing.CHIPREAD_STATUS_UNUSEDSTART:
                    return race.ReadsOf[key].FirstOrDefault(r => r.Status == Constants.Timing.CHIPREAD_STATUS_STARTTIME && r.Time >= read.Time) is { } start
                        ? $"At the start line, but their read at {start.Time:HH:mm:ss.fff} was later and is used as their start."
                        : $"At the start line after the {race.Event.StartWindow}s start window, so it can't be a start.";
                case Constants.Timing.CHIPREAD_STATUS_USED:
                    TimeResult? result = race.ResultsOf[key].FirstOrDefault(r => r.ReadId == read.ReadId);
                    return read.Bib.Length < 1 ? NO_BIB : result == null ? "Counted, but there's no result saved from it." : Counted(race, read, result);
                case Constants.Timing.CHIPREAD_STATUS_WITHINIGN:
                    return TooSoon(race, read, key, location);
                case Constants.Timing.CHIPREAD_STATUS_OVERMAX:
                    return Extra(race, read, key, distance, location);
                case Constants.Timing.CHIPREAD_STATUS_UNKNOWN:
                    return NO_BIB;
                case Constants.Timing.CHIPREAD_STATUS_IGNORE:
                case Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE:
                case Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE:
                    return "Someone chose to ignore it in Chronokeep.";
                case Constants.Timing.CHIPREAD_STATUS_DNF:
                    return "An entry marking them as did not finish.";
                case Constants.Timing.CHIPREAD_STATUS_AUTO_DNF:
                    return "They didn't finish the loop before this one in time, so they're out.";
                case Constants.Timing.CHIPREAD_STATUS_DNS:
                    return "An entry marking them as did not start.";
                case Constants.Timing.CHIPREAD_STATUS_AFTER_DNS:
                    return "They're marked as did not start, so none of their reads count.";
                case Constants.Timing.CHIPREAD_STATUS_AFTER_FINISH:
                    return Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == race.Event.EventType ? "After the last loop of the race." : "After they finished.";
                default:
                    return "";
            }
        }

        private static string TooSoon(RaceData race, ChipRead read, string key, TimingLocation? location)
        {
            if (Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == race.Event.EventType)
            {
                return $"Too soon after their start or last crossing here, or they'd already finished that loop. {location?.Name} ignores repeats for {location?.IgnoreWithin}s.";
            }
            ChipRead? counted = race.ReadsOf[key].LastOrDefault(r => r.LocationId == read.LocationId && r.Time <= read.Time && r.ReadId != read.ReadId
                && r.Status is Constants.Timing.CHIPREAD_STATUS_USED or Constants.Timing.CHIPREAD_STATUS_STARTTIME);
            if (counted != null)
            {
                return $"{RaceData.Length(read.Time - counted.Time)} after their read here at {counted.Time:HH:mm:ss.fff} that counted. {location?.Name} ignores repeats for {location?.IgnoreWithin}s.";
            }
            return $"Too soon after the start. {location?.Name} ignores reads for {location?.IgnoreWithin}s after someone starts.";
        }

        private static string Extra(RaceData race, ChipRead read, string key, Distance? distance, TimingLocation? location)
        {
            if (race.ReadsOf[key].Any(r => r.Status == Constants.Timing.CHIPREAD_STATUS_DNF && r.Time < read.Time))
            {
                return "After they were marked as did not finish.";
            }
            switch (race.ScoringOf(distance))
            {
                case Constants.Timing.EVENT_TYPE_TIME:
                    return "After the race's time was up.";
                case Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA:
                    return "After they were out of the race.";
            }
            if (Constants.Timing.LOCATION_FINISH == read.LocationId)
            {
                if (race.ResultsOf[key].FirstOrDefault(r => r.Finish && !r.IsDnf() && !r.IsDns()) is { } finish && finish.SystemTime <= read.Time)
                {
                    return $"{RaceData.Length(read.Time - finish.SystemTime)} after they finished at {finish.SystemTime:HH:mm:ss.fff}.";
                }
                int last = distance == null ? race.Event.FinishMaxOccurrences : Math.Min(race.MainOf(distance).FinishOccurrence, race.Event.FinishMaxOccurrences);
                return $"Past crossing {last} of {location?.Name}, the last one that counts.";
            }
            return $"Past crossing {location?.MaxOccurrences} of {location?.Name}, the most it allows.";
        }
    }
}
