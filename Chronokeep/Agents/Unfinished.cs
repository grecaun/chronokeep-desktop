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
    /// What's known about the people who started a distance based race and don't have a finish, for working out who dropped out,
    /// who a reader missed, and who's in the wrong distance.
    /// </summary>
    internal sealed class Unfinished
    {
        private readonly RaceData race;
        // Everyone timed at each crossing in order, no matter their distance.
        private readonly ILookup<(int Location, int Occurrence), TimeResult> timedAt;

        internal Unfinished(RaceData race)
        {
            this.race = race;
            timedAt = race.Results.Where(r => !r.IsDnf() && !r.IsDns()).ToLookup(r => (r.LocationId, r.Occurrence));
        }

        /// <summary>Someone without a finish.</summary>
        /// <param name="Dnf">The entry that says they dropped out, or null when nobody said so.</param>
        /// <param name="Timed">The points on the course they were timed at, in order.</param>
        /// <param name="Missed">The ones before the last of those that they weren't.</param>
        internal sealed record Runner(Participant Person, Distance Main, TimeResult? Dnf, List<(RaceData.Point Point, TimeResult Result)> Timed, List<RaceData.Point> Missed);

        internal List<Runner> Runners(HashSet<int>? distances)
        {
            List<Runner> output = [];
            foreach (Participant person in race.People.Where(p => !p.EventSpecific.IsRemoved && p.Bib.Length > 0 && ReferenceEquals(race.PersonWith(p.Bib), p)))
            {
                if (race.DistanceOf(person) is not { } distance || Constants.Timing.EVENT_TYPE_DISTANCE != race.ScoringOf(distance)
                    || (distances != null && !distances.Contains(distance.Identifier))) continue;
                List<TimeResult> results = [.. race.ResultsOf[RaceData.Key(person)]];
                TimeResult? dnf = results.Find(r => r.IsDnf());
                if (results.Exists(r => r.IsDns()) || results.Exists(r => r.Finish && !r.IsDnf())) continue;
                bool started = race.HasStarted && race.ReadsOf[RaceData.Key(person)].Any(r => r.Time >= race.StartOf(distance) && !r.IsIgnored());
                if (dnf == null && results.Count < 1 && !started) continue;
                List<RaceData.Point> course = race.CourseOf(distance);
                List<(RaceData.Point Point, TimeResult Result)> timed = [.. course
                    .Select(p => (p, results.Find(r => !r.IsDnf() && r.LocationId == p.LocationId && r.Occurrence == p.Occurrence && r.SegmentId != Constants.Timing.SEGMENT_START)))
                    .Where(p => p.Item2 != null).Select(p => (p.p, p.Item2!))];
                int last = timed.Count < 1 ? 0 : course.IndexOf(timed[^1].Point);
                output.Add(new(person, race.MainOf(distance), dnf, timed, [.. course.Take(last).Where(p => !timed.Exists(t => t.Point == p))]));
            }
            return output;
        }

        internal object Describe(Runner runner)
        {
            (Participant person, _, TimeResult? dnf, List<(RaceData.Point Point, TimeResult Result)> timed, List<RaceData.Point> missed) = runner;
            List<ChipRead> reads = [.. race.ReadsOf[RaceData.Key(person)]];
            ChipRead? read = reads.FindLast(r => !r.IsIgnored() && r.Status is not (Constants.Timing.CHIPREAD_STATUS_DNF or Constants.Timing.CHIPREAD_STATUS_AUTO_DNF));
            return new
            {
                person.Bib,
                Name = person.Anonymous ? "(anonymous)" : $"{person.FirstName} {person.LastName}".Trim(),
                person.Distance,
                Status = dnf != null ? "DNF" : "no finish",
                DnfAt = dnf != null ? RaceData.TimeOfDay(dnf.SystemTime) : null,
                LastTimedAt = timed.Count > 0 ? $"{timed[^1].Point.Name} at {timed[^1].Result.SystemTime:HH:mm:ss}" : "never timed after the start",
                LastRead = read == null ? null : $"{race.LocationName(read.LocationId)} at {read.Time:HH:mm:ss}",
                Missed = missed.Count > 0 ? missed.Select(p => p.Name).ToList() : null,
                Near = timed.Count > 0 ? Near(timed[^1].Result) : null,
                StartHint = StartHint(person, reads),
            };
        }

        /// <summary>Who was timed just before and after someone at the same crossing, and what happened to them.</summary>
        internal string? Near(TimeResult result)
        {
            List<TimeResult> all = [.. timedAt[(result.LocationId, result.Occurrence)]];
            int index = all.FindIndex(r => r.UnknownId == result.UnknownId);
            if (index < 0) return null;
            List<string> output = [];
            if (index > 0)
            {
                output.Add($"{Say(all[index - 1])} was {RaceData.Length(result.SystemTime - all[index - 1].SystemTime)} ahead");
            }
            if (index < all.Count - 1)
            {
                output.Add($"{Say(all[index + 1])} was {RaceData.Length(all[index + 1].SystemTime - result.SystemTime)} behind");
            }
            return output.Count > 0 ? string.Join(", and ", output) : null;
        }

        private string Say(TimeResult other)
        {
            string name = race.PersonFor(other.UnknownId) is { } person ? ResultChecks.NameOf(person) : $"bib {other.Bib}";
            if (other.Finish) return name;
            TimeResult? finish = race.ResultsOf[other.UnknownId].FirstOrDefault(r => r.Finish && !r.IsDnf() && !r.IsDns());
            return $"{name}, who {(finish != null ? $"finished at {finish.SystemTime:HH:mm:ss}" : "has no finish")},";
        }

        /// <summary>Crossing the start right after another distance did, and not their own, says they may have run that one.</summary>
        private string? StartHint(Participant person, List<ChipRead> reads)
        {
            if (!race.HasStarted || race.DistanceOf(person) is not { } distance) return null;
            DateTime own = race.StartOf(distance);
            bool After(ChipRead read, DateTime start) => read.Time >= start && (read.Time - start).TotalSeconds <= race.Event.StartWindow;
            List<ChipRead> atStart = reads.FindAll(r => race.IsStartLine(r.LocationId) && !r.IsIgnored() && r.Time >= race.StartOf(null));
            if (atStart.Exists(r => After(r, own))) return null;
            foreach (ChipRead read in atStart)
            {
                List<Distance> others = [.. race.Distances.Values.Where(d => race.StartOf(d) != own && After(read, race.StartOf(d)))];
                if (others.Count < 1) continue;
                return $"Crossed the start at {read.Time:HH:mm:ss}, right after {string.Join(" and ", others.Select(d => d.Name).Order(StringComparer.Ordinal))} started. {distance.Name} started at {own:HH:mm:ss}, so they may be in the wrong distance.";
            }
            return null;
        }

        /// <summary>How many people were timed at each point, which shows a reader that missed people or where they dropped out.</summary>
        internal object Table(Distance main, List<Runner> runners)
        {
            List<RaceData.Point> course = race.CourseOf(main);
            List<Participant> entered = race.People.FindAll(p => !p.EventSpecific.IsRemoved && race.DistanceOf(p) is { } d && race.MainOf(d).Identifier == main.Identifier);
            HashSet<string> keys = [.. entered.Where(p => p.Bib.Length > 0).Select(RaceData.Key)];
            // How far each person got, and which points they have.
            List<HashSet<int>> seen = [.. keys.Select(k => race.ResultsOf[k].Where(r => !r.IsDnf() && !r.IsDns())
                .Select(r => course.FindIndex(p => p.LocationId == r.LocationId && p.Occurrence == r.Occurrence && r.SegmentId != Constants.Timing.SEGMENT_START)).Where(i => i >= 0).ToHashSet())];
            List<Runner> own = runners.FindAll(r => r.Main.Identifier == main.Identifier);
            return new
            {
                Distance = main.Name,
                People = entered.Count,
                Unfinished = own.Count,
                NeverTimedAfterStart = own.Count(r => r.Timed.Count < 1),
                Points = course.Select((point, i) => new
                {
                    Point = point.Name,
                    Timed = seen.Count(s => s.Contains(i)),
                    // Only the finish is known to come after the others when the segments don't say how far in they are.
                    MissedButTimedLater = seen.Count(s => !s.Contains(i) && s.Count > 0 && s.Max() > i),
                    LastTimedHere = own.Count(r => r.Timed.Count > 0 && r.Timed[^1].Point == point),
                }).ToList(),
            };
        }
    }
}
