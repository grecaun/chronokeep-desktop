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
using Chronokeep.Timing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Chronokeep.Agents
{
    /// <summary>How likely something is to be wrong. Info is worth knowing but is often fine.</summary>
    internal enum Severity { Error, Warning, Info }

    /// <summary>Something that might be wrong with an event's results.</summary>
    /// <param name="Kind">What kind of problem it is, the same for every problem like it.</param>
    /// <param name="Bibs">Who it's about. Empty when it's about the event or a chip nobody has.</param>
    /// <param name="Reads">The chip reads to look at.</param>
    internal sealed record Problem(Severity Severity, string Kind, string Message, IReadOnlyList<string> Bibs, IReadOnlyList<int> Reads, string? Chip = null);

    /// <summary>
    /// Looks through an event for likely problems with its results. These are hints for someone to look into: a runner without a
    /// finish may have dropped out, and only the person timing the race knows.
    /// </summary>
    internal sealed class ResultChecks
    {
        // Faster than any runner, about a 2:20 kilometer. Only used where most people are slow enough to be on foot.
        private const double TOO_FAST = 7;
        private const double ON_FOOT = 5;
        // How far ahead of or behind the next person is odd, and how many people it takes to tell.
        private const double FAR_AHEAD = 0.8;
        private const double FAR_BEHIND = 1.5;
        private const int ENOUGH_PEOPLE = 10;
        // When this many people missed a reader it's the reader, not the people.
        private const double READER_MISSED = 0.25;
        private const int READER_MISSED_PEOPLE = 5;
        private const double LONG_LAP = 1.8;
        private const double SHORT_LAP = 0.5;
        // One person's chips are read within moments of each other.
        private static readonly TimeSpan SamePerson = TimeSpan.FromMinutes(2);

        private readonly RaceData race;
        private readonly List<Problem> problems = [];
        // Everyone in the race with a bib. Only one person for each bib.
        private readonly List<Participant> people;

        private ResultChecks(RaceData race)
        {
            this.race = race;
            people = [.. race.People.Where(p => !p.EventSpecific.IsRemoved && p.Bib.Length > 0 && ReferenceEquals(race.PersonWith(p.Bib), p))];
        }

        /// <summary>Everything that looks wrong, the most likely problems first.</summary>
        internal static List<Problem> Run(RaceData race)
        {
            ResultChecks checks = new(race);
            checks.Setup();
            checks.Entries();
            checks.Chips();
            checks.OutOfDate();
            checks.NotInTheRace();
            checks.MissingResults();
            foreach (IGrouping<int, Participant> distance in checks.people.Where(p => race.DistanceOf(p) != null).GroupBy(p => race.MainOf(race.DistanceOf(p)!).Identifier))
            {
                Distance main = race.Distances[distance.Key];
                switch (race.ScoringOf(main))
                {
                    case Constants.Timing.EVENT_TYPE_DISTANCE:
                        checks.Starts(main, [.. distance]);
                        checks.Splits(main, [.. distance]);
                        checks.Speeds(main, [.. distance]);
                        break;
                    case Constants.Timing.EVENT_TYPE_TIME:
                        checks.Laps([.. distance]);
                        break;
                }
            }
            return [.. checks.problems.OrderBy(p => p.Severity).ThenBy(p => p.Kind, StringComparer.Ordinal)
                .ThenBy(p => p.Bibs.Count > 0 && int.TryParse(p.Bibs[0], out int bib) ? bib : int.MaxValue).ThenBy(p => p.Message, StringComparer.Ordinal)];
        }

        private void Add(Severity severity, string kind, string message, IEnumerable<string>? bibs = null, IEnumerable<ChipRead>? reads = null, string? chip = null) =>
            problems.Add(new(severity, kind, message, [.. bibs ?? []], [.. (reads ?? []).Select(r => r.ReadId).Distinct().Take(20)], chip));

        internal static string NameOf(Participant person)
        {
            string name = $"{person.FirstName} {person.LastName}".Trim();
            return person.Anonymous || name.Length < 1 ? $"Bib {person.Bib}" : $"{name} (bib {person.Bib})";
        }

        private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

        private IEnumerable<TimeResult> ResultsOf(Participant person) => race.ResultsOf[RaceData.Key(person)];

        private IEnumerable<ChipRead> ReadsOf(Participant person) => race.ReadsOf[RaceData.Key(person)];

        private static bool OutOfRace(TimeResult result) => result.IsDnf() || result.IsDns();

        private static string At(ChipRead read) => read.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        // The settings scoring depends on.
        private void Setup()
        {
            if (!race.HasStarted && race.Reads.Count > 0)
            {
                Add(Severity.Error, "no_start_time", "There are chip reads but the race's start time isn't set, so no times can be right.");
            }
            List<ChipRead> waiting = race.Reads.FindAll(r => r.Status == Constants.Timing.CHIPREAD_STATUS_NONE);
            if (waiting.Count > 0)
            {
                Add(Severity.Warning, "reads_not_scored", $"{Count(waiting.Count, "read hasn't", "reads haven't")} been scored yet. They're scored while Chronokeep is open with this event, so results may be about to change.", reads: waiting);
            }
            List<TimeResult> unplaced = race.Results.FindAll(r => r.Finish && r.Status == Constants.Timing.TIMERESULT_STATUS_NONE);
            if (unplaced.Count > 0)
            {
                Add(Severity.Warning, "results_not_placed", $"{Count(unplaced.Count, "finish hasn't", "finishes haven't")} been given a place yet.", unplaced.Select(r => r.Bib).Distinct());
            }
            HashSet<int> read = [.. race.Reads.Select(r => r.LocationId)];
            bool finished = race.Results.Any(r => r.Finish && !OutOfRace(r));
            HashSet<int> silent = [];
            foreach (Distance main in race.Distances.Values.Where(d => ReferenceEquals(race.MainOf(d), d)))
            {
                CourseLayout layout = race.Layout(main);
                foreach (string error in layout.Errors.Distinct())
                {
                    Add(Severity.Error, "course_setup", $"{main.Name}: {error}");
                }
                foreach (string warning in layout.Warnings.Distinct())
                {
                    Add(Severity.Warning, "course_setup", $"{main.Name}: {warning}");
                }
                bool byDistance = Constants.Timing.EVENT_TYPE_DISTANCE == race.ScoringOf(main);
                if (byDistance && main.FinishOccurrence > race.Event.FinishMaxOccurrences)
                {
                    Add(Severity.Error, "course_setup", $"{main.Name} finishes on crossing {main.FinishOccurrence} of the finish, but the finish only allows {race.Event.FinishMaxOccurrences}, so nobody can finish.");
                }
                List<Segment> segments = race.Segments.FindAll(s => s.DistanceId == main.Identifier);
                foreach (Segment segment in segments.Where(s => s is { IsLoop: false, IsSubSegment: false } && byDistance
                    && race.Locations.TryGetValue(s.LocationId, out TimingLocation? location) && s.Occurrence > location.MaxOccurrences))
                {
                    Add(Severity.Error, "course_setup", $"{main.Name}: {segment.Name} is crossing {segment.Occurrence} of {race.LocationName(segment.LocationId)}, which only allows {race.Locations[segment.LocationId].MaxOccurrences}, so nobody can get a time there.");
                }
                foreach (int location in segments.Select(s => s.LocationId).Distinct().Where(l => finished && !read.Contains(l) && silent.Add(l)))
                {
                    Add(Severity.Error, "location_without_reads", $"{race.LocationName(location)} is on the course but has no reads at all, and people have finished. Its reads may not have been downloaded or may be saved under another location.");
                }
            }
        }

        // People entered wrong.
        private void Entries()
        {
            List<Participant> racing = race.People.FindAll(p => !p.EventSpecific.IsRemoved);
            foreach (IGrouping<string, Participant> same in racing.Where(p => p.Bib.Length > 0).GroupBy(p => p.Bib).Where(g => g.Count() > 1))
            {
                Add(Severity.Error, "duplicate_bib", $"Bib {same.Key} is assigned to {string.Join(" and ", same.Select(p => $"{(p.Anonymous ? "someone anonymous" : $"{p.FirstName} {p.LastName}".Trim())} ({p.Distance})"))}. Only one of them can get its results.", [same.Key]);
            }
            foreach (IGrouping<string, Participant> same in racing.Where(p => !p.Anonymous && p.Birthdate.Length > 0)
                .GroupBy(p => $"{p.FirstName.Trim().ToUpperInvariant()}|{p.LastName.Trim().ToUpperInvariant()}|{p.Birthdate}").Where(g => g.Count() > 1))
            {
                Participant person = same.First();
                Add(Severity.Warning, "entered_twice", $"{person.FirstName} {person.LastName} is entered {same.Count()} times: {string.Join(", ", same.Select(p => p.Bib.Length > 0 ? $"bib {p.Bib} in {p.Distance}" : $"no bib in {p.Distance}"))}.", same.Where(p => p.Bib.Length > 0).Select(p => p.Bib));
            }
            int withoutBib = racing.Count(p => p.Bib.Length < 1);
            if (withoutBib > 0)
            {
                Add(Severity.Info, "no_bib", $"{Count(withoutBib, "person doesn't", "people don't")} have a bib, so they can't get a result.");
            }
            List<Participant> unranked = people.FindAll(p => (!p.HasGender || p.GetAge(race.Event.Date) < 0) && ResultsOf(p).Any(r => r.Finish && !OutOfRace(r)));
            if (unranked.Count > 0)
            {
                Add(Severity.Info, "missing_age_or_gender", $"{Count(unranked.Count, "finisher doesn't", "finishers don't")} have a birthdate or gender, so they're left out of age group or gender places.", unranked.Select(p => p.Bib));
            }
            if (race.Chips.Count > 0)
            {
                List<Participant> chipless = people.FindAll(p => !race.ChipsByBib.Contains(p.Bib) && !ReadsOf(p).Any());
                if (chipless.Count > 0)
                {
                    Add(Severity.Info, "no_chip", $"{Count(chipless.Count, "person in the race has", "people in the race have")} no chip for their bib.", chipless.Select(p => p.Bib));
                }
            }
        }

        // Reads that don't lead to a person, and chips that lead to the wrong one.
        private void Chips()
        {
            foreach (IGrouping<string, ChipRead> chip in race.Reads.Where(r => r.Bib.Length < 1 && r.ChipNumber.Length > 0 && !race.IgnoredChips.Contains(r.ChipNumber)).GroupBy(r => r.ChipNumber))
            {
                List<ChipRead> racing = [.. chip.Where(r => race.HasStarted && r.Time >= race.StartOf(null))];
                Add(racing.Count > 0 ? Severity.Warning : Severity.Info, "unknown_chip",
                    $"Chip {chip.Key} isn't assigned to a bib but was read {Count(chip.Count(), "time", "times")}, {(racing.Count == chip.Count() ? "all" : racing.Count)} after the start: {Places(chip)}.", reads: racing.Count > 0 ? racing : chip, chip: chip.Key);
            }
            foreach (IGrouping<string, ChipRead> bib in race.Reads.Where(r => r.Bib.Length > 0 && race.PersonWith(r.Bib) == null).GroupBy(r => r.Bib))
            {
                bool results = race.ResultsOf[TimeResult.BibToIdentifier(bib.Key)].Any();
                Add(results ? Severity.Error : Severity.Warning, "bib_without_person",
                    $"Bib {bib.Key} was read {Count(bib.Count(), "time", "times")} but nobody has that bib{(results ? ", so its results don't have a name or a distance" : "")}: {Places(bib)}.", [bib.Key], bib);
            }
            foreach (BibChipAssociation ignored in race.Chips.Where(c => race.IgnoredChips.Contains(c.Chip)))
            {
                Add(Severity.Error, "ignored_chip", $"Chip {ignored.Chip} is assigned to bib {ignored.Bib} but is also on the list of chips to ignore. RFID Ultra reads of it aren't saved.", [ignored.Bib], chip: ignored.Chip);
            }
            // Two chips for one bib that are never near each other are probably on two people.
            foreach (Participant person in people.Where(p => race.ChipsByBib[p.Bib].Skip(1).Any()))
            {
                foreach (IGrouping<int, ChipRead> location in ReadsOf(person).Where(r => r.ChipNumber.Length > 0 && r.Status != Constants.Timing.CHIPREAD_STATUS_PRESTART).GroupBy(r => r.LocationId))
                {
                    List<IGrouping<string, ChipRead>> chips = [.. location.GroupBy(r => r.ChipNumber)];
                    if (chips.Count < 2 || chips[0].Any(one => chips.Skip(1).Any(other => other.Any(r => (r.Time - one.Time).Duration() < SamePerson)))) continue;
                    Add(Severity.Warning, "chips_apart", $"{NameOf(person)} has chips {string.Join(" and ", chips.Select(c => c.Key))}, but they were never read near each other at {race.LocationName(location.Key)}. They may be on two different people.", [person.Bib], chips.Select(c => c.First()));
                    break;
                }
            }
        }

        private string Places(IEnumerable<ChipRead> reads) =>
            string.Join(", ", reads.GroupBy(r => r.LocationId).Select(l => l.Count() == 1
                ? $"{race.LocationName(l.Key)} at {At(l.First())}"
                : $"{race.LocationName(l.Key)} from {At(l.First())} to {At(l.Last())}"));

        // Results that don't match the reads or settings they came from. Chronokeep scores again when something changes, so these
        // shouldn't happen.
        private void OutOfDate()
        {
            Dictionary<string, List<TimeResult>> wrongTimes = [];
            foreach (TimeResult result in race.Results.Where(r => r.ReadId > 0))
            {
                if (!race.ReadById.TryGetValue(result.ReadId, out ChipRead? read))
                {
                    Add(Severity.Error, "result_without_read", $"{Who(result)} has a result at {race.PointName(result)} from a chip read that doesn't exist anymore.", Bib(result));
                    continue;
                }
                if (RaceData.Key(read) != result.UnknownId)
                {
                    Add(Severity.Error, "read_moved", $"{Who(result)} has a result at {race.PointName(result)} from a read that now belongs to {(read.Bib.Length > 0 ? $"bib {read.Bib}" : $"chip {read.ChipNumber}")}. The chip or bib was probably changed after it was scored.", Bib(result), [read]);
                    continue;
                }
                Distance? distance = race.DistanceOf(race.PersonFor(result.UnknownId));
                if (OutOfRace(result) || !race.HasStarted || Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == race.ScoringOf(distance)) continue;
                TimeSpan time = read.Time - race.ClockStartOf(distance);
                if (Math.Abs((time - new TimeSpan(0, 0, 0, (int)result.Seconds, result.Milliseconds)).TotalMilliseconds) > 1)
                {
                    string name = distance?.Name ?? "no distance";
                    if (!wrongTimes.TryGetValue(name, out List<TimeResult>? wrong))
                    {
                        wrongTimes[name] = wrong = [];
                    }
                    wrong.Add(result);
                }
            }
            foreach ((string distance, List<TimeResult> wrong) in wrongTimes)
            {
                TimeResult first = wrong[0];
                Add(Severity.Error, "time_does_not_match_start", $"{Count(wrong.Count, "result", "results")} in {distance} {(wrong.Count == 1 ? "doesn't" : "don't")} match the start time. {Who(first)} has {first.Time} at {race.PointName(first)}, but it was {RaceData.Length(race.ReadById[first.ReadId].Time - race.ClockStartOf(race.DistanceOf(race.PersonFor(first.UnknownId))))} after the start. The start time was probably changed after they were scored.",
                    wrong.SelectMany(Bib).Distinct(), wrong.Select(r => race.ReadById[r.ReadId]));
            }
        }

        private string Who(TimeResult result) => race.PersonFor(result.UnknownId) is { } person ? NameOf(person) : result.UnknownId.Replace(":", " ");

        private static string[] Bib(TimeResult result) => result.UnknownId.StartsWith("Bib:", StringComparison.Ordinal) ? [result.UnknownId[4..]] : [];

        // People marked as not in the race whose chips say otherwise.
        private void NotInTheRace()
        {
            foreach (IGrouping<string, ChipRead> late in race.Reads.Where(r => r.Status == Constants.Timing.CHIPREAD_STATUS_AFTER_DNS && race.HasStarted
                && r.Time >= race.StartOf(race.DistanceOf(race.PersonFor(RaceData.Key(r))))).GroupBy(RaceData.Key))
            {
                Participant? person = race.PersonFor(late.Key);
                Add(Severity.Warning, "read_after_dns", $"{(person != null ? NameOf(person) : late.Key.Replace(":", " "))} is marked as did not start, but was read after the start: {Places(late)}.", person != null ? [person.Bib] : null, late);
            }
            foreach (Participant person in people)
            {
                if (ResultsOf(person).FirstOrDefault(r => r.IsDnf()) is not { } dnf || !race.ReadById.TryGetValue(dnf.ReadId, out ChipRead? entry)
                    || entry.Status != Constants.Timing.CHIPREAD_STATUS_DNF) continue;
                List<ChipRead> after = [.. ReadsOf(person).Where(r => r.Time > entry.Time && r.LocationId == Constants.Timing.LOCATION_FINISH && !r.IsIgnored())];
                if (after.Count > 0)
                {
                    Add(Severity.Warning, "read_after_dnf", $"{NameOf(person)} is marked as did not finish at {At(entry)}, but was read at {race.LocationName(Constants.Timing.LOCATION_FINISH)} at {At(after[0])}. They may have finished.", [person.Bib], after);
                }
            }
            foreach (Participant person in race.People.Where(p => p.EventSpecific.IsRemoved && p.Bib.Length > 0 && ReferenceEquals(race.PersonWith(p.Bib), p)))
            {
                List<TimeResult> results = [.. ResultsOf(person).Where(r => !OutOfRace(r))];
                if (results.Count > 0)
                {
                    Add(Severity.Warning, "removed_with_results", $"{NameOf(person)} was removed in registration ({person.RemovedReason}) but has results, so they're left out of places and uploads.", [person.Bib], results.Where(r => race.ReadById.ContainsKey(r.ReadId)).Select(r => race.ReadById[r.ReadId]));
                }
            }
        }

        // People with no finish or no results at all.
        private void MissingResults()
        {
            if (race.Reads.Count < 1 || !race.HasStarted) return;
            List<string> unseen = [];
            foreach (Participant person in people)
            {
                Distance? distance = race.DistanceOf(person);
                List<TimeResult> results = [.. ResultsOf(person)];
                List<ChipRead> reads = [.. ReadsOf(person)];
                if (results.Any(OutOfRace)) continue;
                if (reads.Count < 1 && results.Count < 1)
                {
                    unseen.Add(person.Bib);
                    continue;
                }
                DateTime start = race.StartOf(distance);
                List<ChipRead> after = reads.FindAll(r => r.Time >= start);
                if (results.Count < 1)
                {
                    // Marked as did not start, or waiting to be scored, is said elsewhere.
                    if (after.Any(r => r.Status is Constants.Timing.CHIPREAD_STATUS_AFTER_DNS or Constants.Timing.CHIPREAD_STATUS_NONE)) continue;
                    if (after.Count < 1)
                    {
                        Add(Severity.Info, "only_read_before_start", $"{NameOf(person)} was only read before the start, last at {At(reads[^1])}. They may not have started, or their chip stopped working.", [person.Bib], reads.TakeLast(1));
                    }
                    else
                    {
                        Add(Severity.Error, "reads_without_result", $"{NameOf(person)} was read {Count(after.Count, "time", "times")} after the start but has no results: {Reasons(after)}.", [person.Bib], after);
                    }
                    continue;
                }
                if (Constants.Timing.EVENT_TYPE_DISTANCE != race.ScoringOf(distance) || results.Any(r => r.Finish)) continue;
                TimeResult last = results[^1];
                List<ChipRead> atFinish = after.FindAll(r => r.LocationId == Constants.Timing.LOCATION_FINISH && r.Time > last.SystemTime);
                string message = $"{NameOf(person)} has no finish in {person.Distance}. They were last timed at {race.PointName(last)} at {last.SystemTime:HH:mm:ss}";
                message += atFinish.Count > 0
                    ? $", and have reads at {race.LocationName(Constants.Timing.LOCATION_FINISH)} after that which weren't counted: {Reasons(atFinish)}."
                    : race.InProgress ? ". They may still be out on the course." : ". They may have dropped out, or the finish missed their chip.";
                Add(race.InProgress && atFinish.Count < 1 ? Severity.Info : Severity.Error, "no_finish", message, [person.Bib], atFinish.Count > 0 ? atFinish : after.TakeLast(1));
            }
            if (unseen.Count > 0)
            {
                Add(Severity.Info, "never_read", $"{Count(unseen.Count, "person in the race was", "people in the race were")} never read. They may not have started. If one did, check that their bib has the right chip.", unseen);
            }
        }

        private static string Reasons(IEnumerable<ChipRead> reads) =>
            string.Join(", ", reads.GroupBy(r => r.StatusName).Select(g => $"{g.Count()} {g.Key}"));

        private void Starts(Distance main, List<Participant> runners)
        {
            List<Participant> finishers = runners.FindAll(p => ResultsOf(p).Any(r => r.Finish && !OutOfRace(r)));
            List<Participant> without = finishers.FindAll(p => ResultsOf(p).All(r => r.SegmentId != Constants.Timing.SEGMENT_START));
            // Without a reader at the start nobody has one.
            bool startRead = without.Count * 2 < finishers.Count;
            foreach (Participant person in runners)
            {
                Distance distance = race.DistanceOf(person)!;
                bool noStart = ResultsOf(person).Any() && ResultsOf(person).All(r => r.SegmentId != Constants.Timing.SEGMENT_START && !OutOfRace(r));
                if (!noStart) continue;
                ChipRead? early = ReadsOf(person).LastOrDefault(r => race.IsStartLine(r.LocationId) && r.Time < race.StartOf(distance));
                // Crossing the start just after another distance did says they ran with it.
                Distance? other = early == null ? null : race.Distances.Values
                    .Where(d => race.StartOf(d) < race.StartOf(distance) && early.Time >= race.StartOf(d) && (early.Time - race.StartOf(d)).TotalSeconds <= race.Event.StartWindow)
                    .MaxBy(race.StartOf);
                if (other != null)
                {
                    Add(Severity.Warning, "started_early", $"{NameOf(person)} is in {distance.Name}, which started at {race.StartOf(distance):HH:mm:ss}, but crossed the start at {At(early!)}, right after {other.Name} started. They may have run with {other.Name}, so their time would be too short.", [person.Bib], [early!]);
                }
                else if (startRead && finishers.Contains(person))
                {
                    Add(Severity.Info, "no_start", $"{NameOf(person)} finished {main.Name} without a read at the start, so their chip time is the same as their clock time."
                        + (early != null ? $" Their last read there was {RaceData.Length(race.StartOf(distance) - early.Time)} before the start." : ""), [person.Bib], early != null ? [early] : null);
                }
            }
        }

        // Points on the course people were never timed at, and ones they were timed at in the wrong order.
        private void Splits(Distance main, List<Participant> runners)
        {
            List<RaceData.Point> course = race.CourseOf(main);
            bool inOrder = course.All(p => p.Meters != null);
            Dictionary<RaceData.Point, List<Participant>> missed = [];
            Dictionary<RaceData.Point, int> passed = [];
            foreach (Participant person in runners)
            {
                List<TimeResult> results = [.. ResultsOf(person)];
                if (results.Count < 1 || results.Any(OutOfRace)) continue;
                List<(int Index, TimeResult Result)> seen = [.. results
                    .Select(r => (course.FindIndex(p => p.LocationId == r.LocationId && p.Occurrence == r.Occurrence), r)).Where(s => s.Item1 >= 0).OrderBy(s => s.Item1)];
                if (seen.Count < 1) continue;
                // Without distances the finish is the only point known to be after the others.
                int last = inOrder || seen[^1].Index == course.Count - 1 ? seen[^1].Index : 0;
                for (int i = 0; i < last; i++)
                {
                    passed[course[i]] = passed.GetValueOrDefault(course[i]) + 1;
                    if (seen.Any(s => s.Index == i)) continue;
                    if (!missed.TryGetValue(course[i], out List<Participant>? who))
                    {
                        missed[course[i]] = who = [];
                    }
                    who.Add(person);
                }
                if (!inOrder) continue;
                for (int i = 1; i < seen.Count; i++)
                {
                    if (seen[i].Result.SystemTime > seen[i - 1].Result.SystemTime) continue;
                    Add(Severity.Error, "out_of_order", $"{NameOf(person)} was timed at {course[seen[i].Index].Name} at {seen[i].Result.SystemTime:HH:mm:ss}, before {course[seen[i - 1].Index].Name} at {seen[i - 1].Result.SystemTime:HH:mm:ss}, which comes first on the course. A reader's clock may be wrong.", [person.Bib], ReadsFor(seen[i - 1].Result, seen[i].Result));
                }
            }
            foreach ((RaceData.Point point, List<Participant> who) in missed)
            {
                if (who.Count >= READER_MISSED_PEOPLE && who.Count >= passed[point] * READER_MISSED)
                {
                    Add(Severity.Warning, "split_missed_by_many", $"{who.Count} of the {passed[point]} people in {main.Name} who went past {point.Name} (crossing {point.Occurrence} of {race.LocationName(point.LocationId)}) weren't timed there. The reader may have had trouble, or the segment is set up wrong.", who.Select(p => p.Bib));
                    continue;
                }
                foreach (Participant person in who)
                {
                    Add(Severity.Warning, "missed_split", $"{NameOf(person)} has no time at {point.Name} (crossing {point.Occurrence} of {race.LocationName(point.LocationId)}), but was timed after it.", [person.Bib],
                        ReadsOf(person).Where(r => r.LocationId == point.LocationId && r.Status is Constants.Timing.CHIPREAD_STATUS_WITHINIGN or Constants.Timing.CHIPREAD_STATUS_OVERMAX));
                }
            }
        }

        private IEnumerable<ChipRead> ReadsFor(params TimeResult[] results) => results.Where(r => race.ReadById.ContainsKey(r.ReadId)).Select(r => race.ReadById[r.ReadId]);

        private void Speeds(Distance main, List<Participant> runners)
        {
            List<RaceData.Point> course = race.CourseOf(main);
            List<(Participant Person, TimeResult Finish, double Seconds)> finishes = [.. runners
                .Select(p => (Person: p, Finish: ResultsOf(p).FirstOrDefault(r => r.Finish && !OutOfRace(r))))
                .Where(f => f.Finish != null)
                .Select(f => (f.Person, f.Finish!, f.Finish!.ChipSeconds + (f.Finish.ChipMilliseconds / 1000.0)))
                .OrderBy(f => f.Item3)];
            if (finishes.Count < 1) return;
            HashSet<string> flagged = [];
            if (course[^1].Meters is { } length)
            {
                double median = length / Math.Max(1, finishes[finishes.Count / 2].Seconds);
                if (finishes.Count >= READER_MISSED_PEOPLE && median > TOO_FAST)
                {
                    Add(Severity.Warning, "distance_too_fast", $"Half of the finishers in {main.Name} averaged over {median * 3.6:0.#} km/h. Unless they aren't on foot, the distance's length, its start time or which crossing is the finish is wrong.");
                }
                else if (median < ON_FOOT)
                {
                    foreach (Participant person in runners)
                    {
                        TooFast(person, course, flagged);
                    }
                }
            }
            if (finishes.Count < ENOUGH_PEOPLE) return;
            // A gap after the first few people, or before the last few.
            for (int i = 3; i >= 1; i--)
            {
                if (finishes[i - 1].Seconds >= finishes[i].Seconds * FAR_AHEAD) continue;
                foreach ((Participant person, TimeResult finish, double _) in finishes.Take(i).Where(f => !flagged.Contains(f.Person.Bib)))
                {
                    Add(Severity.Warning, "far_ahead", $"{NameOf(person)} finished {main.Name} in {finish.ChipTime}, far ahead of {finishes[i].Finish.ChipTime} for the next person. They may have cut the course, be in the wrong distance, or have crossed the finish before they were done.{LaterFinish(person, finish)}", [person.Bib], ReadsFor(finish));
                }
                break;
            }
            for (int i = 3; i >= 1; i--)
            {
                int first = finishes.Count - i;
                if (finishes[first].Seconds <= finishes[first - 1].Seconds * FAR_BEHIND) continue;
                foreach ((Participant person, TimeResult finish, double _) in finishes.Skip(first))
                {
                    Add(Severity.Info, "far_behind", $"{NameOf(person)} finished {main.Name} in {finish.ChipTime}, long after {finishes[first - 1].Finish.ChipTime} for the person before. Their chip may have missed the finish and been read later.", [person.Bib], ReadsFor(finish));
                }
                break;
            }
        }

        private void TooFast(Participant person, List<RaceData.Point> course, HashSet<string> flagged)
        {
            double meters = 0;
            TimeResult? start = ResultsOf(person).FirstOrDefault(r => r.SegmentId == Constants.Timing.SEGMENT_START);
            DateTime time = start?.SystemTime ?? race.StartOf(race.DistanceOf(person));
            string from = "the start";
            foreach (RaceData.Point point in course.Where(p => p.Meters != null))
            {
                if (ResultsOf(person).FirstOrDefault(r => r.LocationId == point.LocationId && r.Occurrence == point.Occurrence && !OutOfRace(r)) is not { } result) continue;
                double seconds = (result.SystemTime - time).TotalSeconds;
                // Going backwards in time is out of order, which is its own problem.
                if (seconds > 0 && (point.Meters!.Value - meters) / seconds > TOO_FAST)
                {
                    flagged.Add(person.Bib);
                    Add(Severity.Error, "too_fast", $"{NameOf(person)} went from {from} to {point.Name}, {(point.Meters.Value - meters) / 1000:0.##} km, in {RaceData.Length(result.SystemTime - time)}. That's too fast to run, so one of the reads is probably wrong or they cut the course.{(result.Finish ? LaterFinish(person, result) : "")}", [person.Bib], ReadsFor(result));
                }
                (meters, time, from) = (point.Meters!.Value, result.SystemTime, point.Name);
            }
        }

        // Someone who crossed the finish too early usually crosses it again when they're done.
        private string LaterFinish(Participant person, TimeResult finish)
        {
            ChipRead? later = ReadsOf(person).FirstOrDefault(r => r.LocationId == Constants.Timing.LOCATION_FINISH && (r.Time - finish.SystemTime).TotalSeconds > race.Event.FinishIgnoreWithin);
            return later == null ? "" : $" They were read at the finish again at {At(later)}, {RaceData.Length(later.Time - finish.SystemTime)} later (read {later.ReadId}).";
        }

        // A lap about twice as long as the others usually has a missed crossing in it.
        private void Laps(List<Participant> runners)
        {
            foreach (Participant person in runners)
            {
                List<TimeResult> laps = [.. ResultsOf(person).Where(r => r.Finish && !OutOfRace(r)).OrderBy(r => r.Occurrence)];
                if (laps.Count < 3) continue;
                DateTime before = ResultsOf(person).FirstOrDefault(r => r.SegmentId == Constants.Timing.SEGMENT_START)?.SystemTime ?? race.StartOf(race.DistanceOf(person));
                List<(TimeResult Lap, double Seconds)> times = [];
                foreach (TimeResult lap in laps)
                {
                    times.Add((lap, (lap.SystemTime - before).TotalSeconds));
                    before = lap.SystemTime;
                }
                double usual = times.Select(t => t.Seconds).Order().ElementAt(times.Count / 2);
                foreach ((TimeResult lap, double seconds) in times)
                {
                    if (seconds > usual * LONG_LAP)
                    {
                        Add(Severity.Info, "long_lap", $"{NameOf(person)} took {RaceData.Length(TimeSpan.FromSeconds(seconds))} for lap {lap.Lap}, and usually {RaceData.Length(TimeSpan.FromSeconds(usual))}. They may have rested, or a crossing may have been missed.", [person.Bib], ReadsFor(lap));
                    }
                    else if (seconds < usual * SHORT_LAP)
                    {
                        Add(Severity.Warning, "short_lap", $"{NameOf(person)} took {RaceData.Length(TimeSpan.FromSeconds(seconds))} for lap {lap.Lap}, and usually {RaceData.Length(TimeSpan.FromSeconds(usual))}. One of the crossings may be extra.", [person.Bib], ReadsFor(lap));
                    }
                }
            }
        }
    }
}
