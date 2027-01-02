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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Chronokeep.Agents.Changes
{
    /// <summary>Changes to reads and entries, saved the way the Timing page saves them.</summary>
    internal sealed partial class ReadChanges(Event theEvent, IdbInterface database)
    {
        internal const string FROM_GUN = "gun";
        internal const string FROM_OWN_START = "own_start";
        internal const string TIME_OF_DAY = "time_of_day";
        internal const int MOST_READS = 1000;
        // More reads than this are listed without their details.
        private const int MOST_DESCRIBED = 20;
        private static readonly string[] DateFormats = ["yyyy-MM-dd H:mm:ss", "yyyy-MM-dd H:mm:ss.f", "yyyy-MM-dd H:mm:ss.ff", "yyyy-MM-dd H:mm:ss.fff"];

        private readonly List<ChipRead> reads = database.GetChipReads(theEvent.Identifier);

        [GeneratedRegex(@"^(\d{1,3}):([0-5]\d):([0-5]\d)(?:\.(\d{1,3}))?$")]
        private static partial Regex LengthPattern();

        internal Change AddTime(AddTimeArguments wanted)
        {
            string bib = KnownBib(wanted.Bib);
            TimingLocation location = AgentChanges.FindLocation(AgentChanges.Locations(theEvent, database), wanted.Location);
            DateTime time = When(bib, wanted.Time, wanted.CountedFrom);
            if (reads.Exists(r => r.Bib == bib && r.LocationId == location.Identifier && r.Time == time && !IsIgnored(r)))
            {
                throw new AgentException($"Nothing was changed, because bib {bib} already has a read at {location.Name} at {RaceData.TimeOfDay(time)}.");
            }
            return Entry($"Added a time for bib {bib} at {location.Name}: {RaceData.TimeOfDay(time)}.", new(theEvent.Identifier, location.Identifier, bib, time, Constants.Timing.CHIPREAD_STATUS_NONE), []);
        }

        internal Change MarkDnf(MarkDnfArguments wanted)
        {
            string bib = KnownBib(wanted.Bib);
            TimingLocation location = AgentChanges.FindLocation(AgentChanges.Locations(theEvent, database), wanted.Location ?? "Finish");
            DateTime time = wanted.Time == null ? RaceClock.Now : When(bib, wanted.Time, wanted.CountedFrom ?? TIME_OF_DAY);
            string marked = Constants.Timing.EVENT_TYPE_TIME == ScoringOf(bib) ? "finished" : "DNF";
            List<ChipRead> earlier = reads.FindAll(r => r.Bib == bib && Constants.Timing.CHIPREAD_STATUS_DNF == r.Status);
            if (earlier.Count > 0 && !wanted.Replace)
            {
                throw new AgentException($"Nothing was changed, because bib {bib} was already marked {marked} at {string.Join(", ", earlier.Select(r => RaceData.TimeOfDay(r.Time)))}. Set replace to true to use the new one instead.");
            }
            string replaced = earlier.Count < 1 ? "" : $", replacing {string.Join(", ", earlier.Select(r => $"the one at {RaceData.TimeOfDay(r.Time)}"))}";
            return Entry($"Marked bib {bib} {marked} at {location.Name} at {RaceData.TimeOfDay(time)}{replaced}.", new(theEvent.Identifier, location.Identifier, bib, time, Constants.Timing.CHIPREAD_STATUS_DNF), earlier);
        }

        internal Change MarkDns(MarkDnsArguments wanted)
        {
            string bib = KnownBib(wanted.Bib);
            if (reads.Exists(r => r.Bib == bib && Constants.Timing.CHIPREAD_STATUS_DNS == r.Status))
            {
                throw new AgentException($"Nothing was changed, because bib {bib} is already marked DNS.");
            }
            int counted = reads.Count(r => r.Bib == bib && !IsIgnored(r) && !IsAnnouncer(r));
            string note = counted > 0 ? $" Their {counted} {(counted == 1 ? "read doesn't" : "reads don't")} count anymore." : "";
            return Entry($"Marked bib {bib} DNS.{note}", new(theEvent.Identifier, Constants.Timing.LOCATION_FINISH, bib, RaceClock.Now, Constants.Timing.CHIPREAD_STATUS_DNS), []);
        }

        internal Change Ignore(IgnoreReadsArguments wanted)
        {
            List<(ChipRead Read, int Status)> changes = [.. Find(wanted.ReadIds).Select(r => (r, Status(r.Status, wanted.Ignore))).Where(x => x.Item1.Status != x.Item2)];
            if (changes.Count < 1)
            {
                throw new AgentException($"Nothing was changed, because {(wanted.Ignore ? "those reads are already ignored" : "none of those reads are ignored by hand")}.");
            }
            List<ChipRead> changed = changes.ConvertAll(x => x.Read);
            return new($"{(wanted.Ignore ? "Ignored" : "Stopped ignoring")} {Count(changed)}: {Describe(changed, r => $"{RaceData.TimeOfDay(r.Time)}, was {r.StatusName}")}.", () =>
            {
                foreach ((ChipRead read, int status) in changes)
                {
                    read.Status = status;
                }
                database.SetChipReadStatuses(changed);
                return "";
            })
            { Touches = Touching(changed) };
        }

        internal Change Shift(ShiftReadsArguments wanted)
        {
            long milliseconds = (long)Math.Round(wanted.Seconds * 1000);
            if (milliseconds == 0 || Math.Abs(wanted.Seconds) > 366 * 86400)
            {
                throw new AgentException("Nothing was changed. Say how many seconds to move the reads by: more than 0 is later, and less than 0 is earlier.");
            }
            List<ChipRead> moving = Find(wanted.ReadIds);
            string length = RaceData.Length(TimeSpan.FromMilliseconds(milliseconds));
            return new($"Moved {Count(moving)} {length} {(milliseconds > 0 ? "later" : "earlier")}: {Describe(moving, r => $"{RaceData.TimeOfDay(r.Time)} to {RaceData.TimeOfDay(r.Time.AddMilliseconds(milliseconds))}")}.", () =>
            {
                foreach (ChipRead read in moving)
                {
                    long total = (read.TimeSeconds * 1000) + read.TimeMilliseconds + milliseconds;
                    read.TimeSeconds = total / 1000;
                    read.TimeMilliseconds = (int)(total % 1000);
                }
                database.UpdateChipReads(moving);
                return "";
            })
            { Touches = Touching(moving) };
        }

        private Change Entry(string summary, ChipRead entry, List<ChipRead> replaced) => new(summary, () =>
        {
            if (replaced.Count > 0)
            {
                foreach (ChipRead read in replaced)
                {
                    read.Status = Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE;
                }
                database.SetChipReadStatuses(replaced);
            }
            database.AddChipRead(entry);
            return "";
        })
        { Touches = Touching(replaced) };

        private static List<(HeldEdit, int)> Touching(List<ChipRead> changed) => changed.ConvertAll(r => (HeldEdit.Read, r.ReadId));

        // DNF and DNS entries have ignored statuses of their own, so they're the same again when they're brought back.
        private static int Status(int status, bool ignore) => (ignore, status) switch
        {
            (true, Constants.Timing.CHIPREAD_STATUS_DNF) => Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE,
            (true, Constants.Timing.CHIPREAD_STATUS_DNS) => Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE,
            (true, Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE or Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE) => status,
            (true, _) => Constants.Timing.CHIPREAD_STATUS_IGNORE,
            (false, Constants.Timing.CHIPREAD_STATUS_IGNORE) => Constants.Timing.CHIPREAD_STATUS_NONE,
            (false, Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE) => Constants.Timing.CHIPREAD_STATUS_DNF,
            (false, Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE) => Constants.Timing.CHIPREAD_STATUS_DNS,
            _ => status,
        };

        private static bool IsIgnored(ChipRead read) =>
            read.Status is Constants.Timing.CHIPREAD_STATUS_IGNORE or Constants.Timing.CHIPREAD_STATUS_DNF_IGNORE or Constants.Timing.CHIPREAD_STATUS_DNS_IGNORE;

        private static bool IsAnnouncer(ChipRead read) => Constants.Timing.LOCATION_ANNOUNCER == read.LocationId
            || read.Status is Constants.Timing.CHIPREAD_STATUS_ANNOUNCER_SEEN or Constants.Timing.CHIPREAD_STATUS_ANNOUNCER_USED;

        private List<ChipRead> Find(int[] ids)
        {
            HashSet<int> wanted = [.. ids];
            if (wanted.Count is < 1 or > MOST_READS)
            {
                throw new AgentException($"Nothing was changed. Give from 1 to {MOST_READS} read ids from list_reads.");
            }
            List<ChipRead> output = [.. reads.Where(r => wanted.Contains(r.ReadId) && !IsAnnouncer(r)).OrderBy(r => r.Time)];
            if (output.Count < wanted.Count)
            {
                throw new AgentException($"Nothing was changed, because {theEvent.Name} doesn't have these reads: {string.Join(", ", wanted.Except(output.Select(r => r.ReadId)).Order().Take(MOST_DESCRIBED))}.");
            }
            return output;
        }

        private static string Count(List<ChipRead> changed) => $"{changed.Count} {(changed.Count == 1 ? "read" : "reads")}";

        private static string Describe(List<ChipRead> changed, Func<ChipRead, string> detail) => changed.Count > MOST_DESCRIBED
            ? string.Join(", ", changed.Select(r => r.ReadId))
            : string.Join("; ", changed.Select(r => $"read {r.ReadId} ({(r.Bib.Length > 0 ? $"bib {r.Bib}" : $"chip {r.ChipNumber}")}, {detail(r)})"));

        private Participant? PersonWith(string bib) => database.GetParticipantBib(theEvent.Identifier, bib);

        private string KnownBib(string typed)
        {
            string output = Bibs.Normalize(typed.Trim());
            if (output.Length < 1 || PersonWith(output) == null)
            {
                throw new AgentException($"Nothing was changed, because nobody in {theEvent.Name} has bib {output}.");
            }
            return output;
        }

        private int ScoringOf(string bib)
        {
            List<Distance> distances = database.GetDistances(theEvent.Identifier);
            return theEvent.ScoringType(distances.Find(d => d.Identifier == PersonWith(bib)?.EventSpecific.DistanceIdentifier), id => distances.Find(d => d.Identifier == id));
        }

        // When someone's distance starts after the gun. The offset of a backyard ultra is its interval.
        private TimeSpan OffsetOf(string bib)
        {
            List<Distance> distances = database.GetDistances(theEvent.Identifier);
            Distance? distance = distances.Find(d => d.Identifier == PersonWith(bib)?.EventSpecific.DistanceIdentifier);
            if (distance == null || Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType) return TimeSpan.Zero;
            distance = theEvent.ClockDistance(distance, id => distances.Find(d => d.Identifier == id));
            return TimeSpan.FromSeconds(distance.StartOffsetSeconds) + TimeSpan.FromMilliseconds(distance.StartOffsetMilliseconds);
        }

        private DateTime When(string bib, string typed, string countedFrom)
        {
            DateTime date = EventDates.Parse(theEvent.Date);
            bool ofDay = TIME_OF_DAY == countedFrom;
            if (ofDay && DateTime.TryParseExact(typed.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime full))
            {
                return full;
            }
            TimeSpan length = ParseLength(typed);
            if (ofDay)
            {
                return length.TotalDays < 1 ? date + length : throw new AgentException("Nothing was changed. A time of day after the first day needs its date, such as 2026-05-02 01:30:00.");
            }
            if (countedFrom is not (FROM_GUN or FROM_OWN_START))
            {
                throw new AgentException($"Nothing was changed. counted_from has to be {TIME_OF_DAY}, {FROM_GUN}, or {FROM_OWN_START}.");
            }
            if (theEvent.StartSeconds < 0)
            {
                throw new AgentException("Nothing was changed, because the race doesn't have a start time to count from yet.");
            }
            DateTime gun = date.AddSeconds(theEvent.StartSeconds).AddMilliseconds(theEvent.StartMilliseconds);
            return gun + length + (FROM_OWN_START == countedFrom ? OffsetOf(bib) : TimeSpan.Zero);
        }

        /// <summary>Reads a length of time or a time of day, such as 1:02:03.5.</summary>
        internal static TimeSpan ParseLength(string typed)
        {
            Match match = LengthPattern().Match(typed.Trim());
            if (!match.Success)
            {
                throw new AgentException($"Nothing was changed, because {typed} isn't a time. Write it as hours:minutes:seconds, such as 1:02:03 or 1:02:03.456.");
            }
            int Part(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            int milliseconds = match.Groups[4].Success ? int.Parse(match.Groups[4].Value.PadRight(3, '0'), CultureInfo.InvariantCulture) : 0;
            return new TimeSpan(0, Part(1), Part(2), Part(3), milliseconds);
        }
    }
}
