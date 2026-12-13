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
        // Meters a second. Paces are only checked where most people are slow enough to be on foot.
        private const double TOO_FAST = 7;
        private const double ON_FOOT = 5;
        private const double TOO_SLOW = 0.6;
        // Someone can be a bit quicker than a record for part of a race.
        private const double PART_OF_A_RACE = 0.95;
        // How much of their race a leg takes someone, compared to everyone else.
        private const double QUICK_LEG = 0.6;
        private const double SLOW_LEG = 2;
        // How different a distance's length can be from what its name says.
        private const double SAME_LENGTH = 0.1;
        // Last read this many seconds before the gun is standing on the start line.
        private const double ON_THE_LINE = 2;
        // How far ahead of or behind the next person is odd, and how many people it takes to tell.
        private const double FAR_AHEAD = 0.8;
        private const double FAR_BEHIND = 1.5;
        private const int ENOUGH_PEOPLE = 10;
        private const int ENOUGH_CHIPS = 20;
        // How much of a distance has no chips when it isn't being timed, and how many people it takes to tell.
        private const double UNTIMED = 0.8;
        private const int UNTIMED_PEOPLE = 5;
        // When this many people missed a reader it's the reader, not the people.
        private const double READER_MISSED = 0.25;
        private const int READER_MISSED_PEOPLE = 5;
        private const double LONG_LAP = 1.8;
        private const double SHORT_LAP = 0.5;
        // One person's chips are read within moments of each other.
        private static readonly TimeSpan SamePerson = TimeSpan.FromMinutes(2);
        // People with the same last name who start this close together are running together.
        private static readonly TimeSpan Together = TimeSpan.FromSeconds(30);

        private readonly RaceData race;
        private readonly List<Problem> problems = [];
        // Everyone in the race with a bib. Only one person for each bib.
        private readonly List<Participant> people;
        // People whose start was counted as a later crossing.
        private readonly HashSet<string> startedLate = [];
        // Distances that aren't timed, like a kids' dash: nearly everyone in them has a bib without a chip.
        private readonly HashSet<int> untimed;

        private ResultChecks(RaceData race)
        {
            this.race = race;
            people = [.. race.People.Where(p => !p.EventSpecific.IsRemoved && p.Bib.Length > 0 && ReferenceEquals(race.PersonWith(p.Bib), p))];
            untimed = race.Chips.Count < 1 ? [] : [.. people.GroupBy(p => p.EventSpecific.DistanceIdentifier)
                .Where(d => d.Count() >= UNTIMED_PEOPLE && d.Count(HasNoChip) >= d.Count() * UNTIMED).Select(d => d.Key)];
        }

        private bool HasNoChip(Participant person) => !race.ChipsByBib.Contains(person.Bib) && !ReadsOf(person).Any();

        private bool IsTimed(Participant person) => !untimed.Contains(person.EventSpecific.DistanceIdentifier);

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
            checks.Untimed();
            foreach (IGrouping<int, Participant> distance in checks.people.Where(p => race.DistanceOf(p) != null).GroupBy(p => race.MainOf(race.DistanceOf(p)!).Identifier))
            {
                Distance main = race.Distances[distance.Key];
                switch (race.ScoringOf(main))
                {
                    case Constants.Timing.EVENT_TYPE_DISTANCE:
                        checks.Speeds(main, [.. distance]);
                        checks.Starts(main, [.. distance]);
                        checks.Splits(main, [.. distance]);
                        checks.Legs(main, [.. distance]);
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
                if (byDistance && Pace.MetersFromName(main.Name) is { } named)
                {
                    if (RaceData.SetLengthOf(main) is not { } set)
                    {
                        Add(Severity.Info, "length_not_set", $"{main.Name} doesn't have its length set. Paces were checked as {named / 1000:0.##} km because of its name.");
                    }
                    else if (Math.Abs(set - named) > named * SAME_LENGTH)
                    {
                        Add(Severity.Warning, "length_does_not_match_name", $"{main.Name} is set to {set / 1000:0.##} km but its name says {named / 1000:0.##} km. The length or its unit may be wrong.");
                    }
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
                List<Participant> chipless = people.FindAll(p => HasNoChip(p) && IsTimed(p));
                if (chipless.Count > 0)
                {
                    Add(Severity.Info, "no_chip", $"{Count(chipless.Count, "person in the race has", "people in the race have")} no chip for their bib.", chipless.Select(p => p.Bib));
                }
            }
        }

        // Reads that don't lead to a person, and chips that lead to the wrong one.
        private void Chips()
        {
            int withoutBib = race.People.Count(p => !p.EventSpecific.IsRemoved && p.Bib.Length < 1);
            foreach (IGrouping<string, ChipRead> chip in race.Reads.Where(r => r.Bib.Length < 1 && r.ChipNumber.Length > 0 && !race.IgnoredChips.Contains(r.ChipNumber)).GroupBy(r => r.ChipNumber))
            {
                List<ChipRead> racing = [.. chip.Where(r => race.HasStarted && r.Time >= race.StartOf(null))];
                (bool foreign, string clue) = Origin(chip.Key);
                Add(racing.Count > 0 && !foreign ? Severity.Warning : Severity.Info, "unknown_chip",
                    $"Chip {chip.Key} isn't assigned to a bib but was read {Count(chip.Count(), "time", "times")}, {(racing.Count == chip.Count() ? "all" : racing.Count)} after the start: {Places(chip)}.{clue}", reads: racing.Count > 0 ? racing : chip, chip: chip.Key);
            }
            foreach (IGrouping<string, ChipRead> bib in race.Reads.Where(r => r.Bib.Length > 0 && race.PersonWith(r.Bib) == null).GroupBy(r => r.Bib))
            {
                bool results = race.ResultsOf[TimeResult.BibToIdentifier(bib.Key)].Any();
                Add(results ? Severity.Error : Severity.Warning, "bib_without_person",
                    $"Bib {bib.Key} was read {Count(bib.Count(), "time", "times")} but nobody has that bib{(results ? ", so its results don't have a name or a distance" : "")}: {Places(bib)}.{(withoutBib > 0 ? $" It may belong to one of the {withoutBib} people without a bib." : "")}", [bib.Key], bib);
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

        // Whether an unknown chip is one of the race's, going by its number. Chips are usually numbered in order.
        private (bool Foreign, string Clue) Origin(string chip)
        {
            if (race.Chips.Count < ENOUGH_CHIPS || race.Chips.Any(c => c.Chip.Length < 4 || !c.Chip.All(char.IsAsciiDigit))) return (false, "");
            if (race.Chips.All(c => c.Chip.Length != chip.Length))
            {
                return (true, " Its number isn't like this race's chips, so it's probably from something else, such as another race's bib or a tag in clothing.");
            }
            return chip.All(char.IsAsciiDigit) && (string.CompareOrdinal(chip, race.Chips.Min(c => c.Chip)) < 0 || string.CompareOrdinal(chip, race.Chips.Max(c => c.Chip)) > 0)
                ? (false, " It's numbered like this race's chips but outside the ones assigned, so it may be left over from another event or missing from the chips.")
                : (false, " It's numbered like this race's chips, so whoever wore it is probably missing a chip or a result.");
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
            List<Participant> unseen = [];
            foreach (Participant person in people)
            {
                Distance? distance = race.DistanceOf(person);
                List<TimeResult> results = [.. ResultsOf(person)];
                List<ChipRead> reads = [.. ReadsOf(person)];
                if (results.Any(OutOfRace)) continue;
                if (reads.Count < 1 && results.Count < 1)
                {
                    if (IsTimed(person)) unseen.Add(person);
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
                message += With(person);
                Add(race.InProgress && atFinish.Count < 1 ? Severity.Info : Severity.Error, "no_finish", message, [person.Bib], atFinish.Count > 0 ? atFinish : after.TakeLast(1));
            }
            if (unseen.Count > 0)
            {
                Add(Severity.Info, "never_read", $"{Count(unseen.Count, "person in the race was", "people in the race were")} never read: {string.Join(", ", unseen.GroupBy(p => p.Distance).Select(d => $"{d.Count()} of {people.Count(p => p.Distance == d.Key)} in {d.Key}"))}. They may not have started. If one did, check that their bib has the right chip.", unseen.Select(p => p.Bib).OrderBy(b => int.TryParse(b, out int bib) ? bib : int.MaxValue));
            }
        }

        // Someone with a time in a distance without chips was given a bib for one that has them, so that's probably what they ran.
        private void Untimed()
        {
            foreach (int id in untimed)
            {
                string name = race.Distances.TryGetValue(id, out Distance? distance) ? distance.Name : "a distance";
                List<Participant> entered = people.FindAll(p => p.EventSpecific.DistanceIdentifier == id);
                Add(Severity.Info, "untimed_distance", $"{name} doesn't look like it's timed: {entered.Count(HasNoChip)} of the {entered.Count} people in it have no chip. They aren't counted as missing.");
                foreach (Participant person in entered.Where(p => ResultsOf(p).Any(r => !OutOfRace(r))))
                {
                    TimeResult last = ResultsOf(person).Last(r => !OutOfRace(r));
                    // Which timed distances have finishers around the same time.
                    List<string> fits = !last.Finish ? [] : [.. people.Where(IsTimed).GroupBy(p => p.Distance).Where(d =>
                    {
                        List<DateTime> finishes = [.. d.SelectMany(ResultsOf).Where(r => r.Finish && !OutOfRace(r)).Select(r => r.SystemTime)];
                        return finishes.Count > 0 && finishes.Min() <= last.SystemTime && finishes.Max() >= last.SystemTime;
                    }).Select(d => d.Key)];
                    Add(Severity.Error, "wrong_distance", $"{NameOf(person)} is in {name}, which doesn't look like it's timed, but has a chip and was timed at {race.PointName(last)} in {(last.SegmentId == Constants.Timing.SEGMENT_START ? last.Time : last.ChipTime)}. They probably ran {(fits.Count > 0 ? string.Join(" or ", fits) : "another distance")} and need to be moved to it to be placed there.", [person.Bib],
                        ResultsOf(person).Where(r => race.ReadById.ContainsKey(r.ReadId)).Select(r => race.ReadById[r.ReadId]));
                }
            }
        }

        // What happened to the family someone started with.
        private string With(Participant person)
        {
            if (person.Anonymous || person.LastName.Trim().Length < 1 || StartOf(person) is not { } start) return "";
            List<string> others = [];
            foreach (Participant other in people.Where(p => !ReferenceEquals(p, person) && !p.Anonymous && p.LastName.Trim().Equals(person.LastName.Trim(), StringComparison.OrdinalIgnoreCase)
                && p.EventSpecific.DistanceIdentifier == person.EventSpecific.DistanceIdentifier))
            {
                if (StartOf(other) is not { } theirs || (theirs.SystemTime - start.SystemTime).Duration() > Together) continue;
                TimeResult? finish = ResultsOf(other).FirstOrDefault(r => r.Finish && !OutOfRace(r));
                others.Add($"{NameOf(other)} started with them and {(finish != null ? $"finished at {finish.SystemTime:HH:mm:ss}" : "doesn't have a finish either")}.");
            }
            return string.Concat(others.Take(3).Select(o => $" {o}"));
        }

        private TimeResult? StartOf(Participant person) => ResultsOf(person).FirstOrDefault(r => r.SegmentId == Constants.Timing.SEGMENT_START && !OutOfRace(r));

        private static string Reasons(IEnumerable<ChipRead> reads) =>
            string.Join(", ", reads.GroupBy(r => r.StatusName).Select(g => $"{g.Count()} {g.Key}"));

        private void Starts(Distance main, List<Participant> runners)
        {
            List<Participant> finishers = runners.FindAll(p => ResultsOf(p).Any(r => r.Finish && !OutOfRace(r)));
            List<Participant> without = finishers.FindAll(p => ResultsOf(p).All(r => r.SegmentId != Constants.Timing.SEGMENT_START));
            // Without a reader at the start nobody has one.
            bool startRead = without.Count * 2 < finishers.Count;
            List<(Participant Person, ChipRead Read)> onTheLine = [];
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
                else if (!race.Event.CommonStartFinish && ReadsOf(person).FirstOrDefault(r => r.LocationId == Constants.Timing.LOCATION_START
                    && (r.Time - race.StartOf(distance)).TotalSeconds > race.Event.StartWindow) is { } late)
                {
                    Add(Severity.Warning, "late_start", $"{NameOf(person)} crossed the start at {At(late)}, {RaceData.Length(late.Time - race.StartOf(distance))} after {distance.Name} started and after the {RaceData.Length(TimeSpan.FromSeconds(race.Event.StartWindow))} start window closed, so their chip time is counted from the gun.", [person.Bib], [late]);
                }
                else if (early != null && (race.StartOf(distance) - early.Time).TotalSeconds <= ON_THE_LINE && finishers.Contains(person))
                {
                    onTheLine.Add((person, early));
                }
                else if (startRead && finishers.Contains(person) && !startedLate.Contains(person.Bib))
                {
                    Add(Severity.Info, "no_start", $"{NameOf(person)} finished {main.Name} without a read at the start, so their chip time is the same as their clock time."
                        + (early != null ? $" Their last read there was {RaceData.Length(race.StartOf(distance) - early.Time)} before the start." : " The finish is the only place they were read, so the start may have missed them, or they may have joined late."), [person.Bib], early != null ? [early] : null);
                }
            }
            if (onTheLine.Count > 0)
            {
                double earliest = onTheLine.Max(p => (race.StartOf(race.DistanceOf(p.Person)) - p.Read.Time).TotalSeconds);
                Add(Severity.Info, "on_the_line", $"{Count(onTheLine.Count, "person", "people")} in {main.Name} {(onTheLine.Count == 1 ? "was" : "were")} last read at the start in the {Math.Ceiling(earliest):0}s before it and not after, so they were on the line and their chip time is their clock time."
                    + (onTheLine.Count >= READER_MISSED_PEOPLE ? " With this many the start time may be set slightly late." : ""), onTheLine.Select(p => p.Person.Bib), onTheLine.Select(p => p.Read));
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

        // Times nobody could run, or that are nothing like everyone else's, and what most likely happened.
        private void Speeds(Distance main, List<Participant> runners)
        {
            List<RaceData.Point> course = race.CourseOf(main);
            List<Finisher> finishes = [.. runners
                .Select(p => (Person: p, Finish: ResultsOf(p).FirstOrDefault(r => r.Finish && !OutOfRace(r))))
                .Where(f => f.Finish != null)
                .Select(f => new Finisher(f.Person, f.Finish!, RaceData.SecondsOf(f.Finish!)))
                .OrderBy(f => f.Seconds)];
            if (finishes.Count < 1) return;
            double? length = course[^1].Meters;
            double median = (length ?? 0) / Math.Max(1, finishes[finishes.Count / 2].Seconds);
            bool onFoot = length != null && median < ON_FOOT;
            if (finishes.Count >= READER_MISSED_PEOPLE && median > TOO_FAST)
            {
                Add(Severity.Warning, "distance_too_fast", $"Half of the finishers in {main.Name} averaged better than {Pace.Text(length, finishes[finishes.Count / 2].Seconds)}. Unless they aren't on foot, the distance's length, its start time or which crossing is the finish is wrong.");
            }
            // Who can't be right because of their pace, and who because they're far ahead of the next person.
            List<Finisher> wrong = onFoot ? finishes.FindAll(f => f.Seconds < Pace.RecordSeconds(length!.Value)) : [];
            if (finishes.Count >= ENOUGH_PEOPLE)
            {
                for (int i = Math.Min(wrong.Count + 3, finishes.Count / 2); i > wrong.Count; i--)
                {
                    if (finishes[i - 1].Seconds >= finishes[i].Seconds * FAR_AHEAD) continue;
                    wrong = finishes[..i];
                    break;
                }
            }
            List<Finisher> right = finishes[wrong.Count..];
            // The quickest someone could have done it, going by the length and by everyone else.
            double possible = Math.Max(onFoot ? Pace.RecordSeconds(length!.Value) : 0, right.Count >= READER_MISSED_PEOPLE ? right[0].Seconds * FAR_AHEAD : 0);
            List<(Finisher Finisher, ChipRead First)> late = [];
            foreach (Finisher finisher in wrong)
            {
                if (Explain(main, finisher, length, onFoot, possible, right.Count > 0 ? right[0] : null) is { } first)
                {
                    late.Add((finisher, first));
                }
            }
            StartWindow(main, late, right);
            if (onFoot)
            {
                foreach (Finisher finisher in right)
                {
                    ForThem(main, finisher, length!.Value);
                }
                foreach (Participant person in runners)
                {
                    QuickParts(person, course);
                }
            }
            if (finishes.Count < ENOUGH_PEOPLE) return;
            for (int i = 3; i >= 1; i--)
            {
                int first = finishes.Count - i;
                if (finishes[first].Seconds <= finishes[first - 1].Seconds * FAR_BEHIND) continue;
                foreach (Finisher finisher in finishes.Skip(first))
                {
                    Add(Severity.Info, "far_behind", $"{NameOf(finisher.Person)} finished {main.Name} in {finisher.Result.ChipTime}{At(length, finisher.Seconds)}, long after {finishes[first - 1].Result.ChipTime} for the person before. Their chip may have missed the finish and been read later.", [finisher.Person.Bib], ReadsFor(finisher.Result));
                }
                break;
            }
        }

        private sealed record Finisher(Participant Person, TimeResult Result, double Seconds);

        private static string At(double? meters, double seconds) => Pace.Text(meters, seconds) is { } pace ? $", {pace}" : "";

        /// <summary>
        /// Says what most likely happened to someone whose finish can't be right. Being read at the finish again after long
        /// enough to have run it says when they really finished.
        /// </summary>
        /// <returns>The read that was really their start, when they started late.</returns>
        private ChipRead? Explain(Distance main, Finisher finisher, double? length, bool onFoot, double possible, Finisher? next)
        {
            (Participant person, TimeResult finish, double seconds) = finisher;
            DateTime gun = race.StartOf(race.DistanceOf(person));
            TimeResult? start = StartOf(person);
            List<ChipRead> reads = [.. ReadsOf(person).Where(r => r.Time >= gun && !r.IsIgnored())];
            ChipRead? first = reads.FirstOrDefault(r => race.IsStartLine(r.LocationId));
            // Without a start the first time they crossed the line may be when they set off.
            DateTime from = start?.SystemTime ?? first?.Time ?? gun;
            ChipRead? real = possible > 0
                ? reads.Find(r => r.LocationId == Constants.Timing.LOCATION_FINISH && r.Time > finish.SystemTime && (r.Time - from).TotalSeconds >= possible)
                : null;
            bool record = onFoot && seconds < Pace.RecordSeconds(length!.Value);
            string why = $"{NameOf(person)} has {finish.ChipTime} for {main.Name}{At(length, seconds)}, "
                + (record ? "faster than anyone has ever run" : $"far ahead of {next?.Result.ChipTime} for the next person");
            Severity severity = record || real != null ? Severity.Error : Severity.Warning;
            if (start == null && first != null && first.Time <= finish.SystemTime && race.Event.CommonStartFinish && (first.Time - gun).TotalSeconds > race.Event.StartWindow)
            {
                startedLate.Add(person.Bib);
                string counted = first.ReadId == finish.ReadId ? "was counted as their finish" : "was counted as a lap";
                Add(severity, "late_start", $"{why}. They probably started late: the first time they were read after the start was at {At(first)}, {RaceData.Length(first.Time - gun)} after it, when the {RaceData.Length(TimeSpan.FromSeconds(race.Event.StartWindow))} start window had closed, so it {counted}. "
                    + (real != null
                        ? $"They were read at the finish again at {At(real)} (read {real.ReadId}), which is probably their real finish: {RaceData.Length(real.Time - first.Time)} after they set off{At(length, (real.Time - first.Time).TotalSeconds)}, or {RaceData.Length(real.Time - gun)} from the gun."
                        : "They weren't read at the finish after that, so if they finished it missed their chip."),
                    [person.Bib], real != null ? [first, real] : [first]);
                return first;
            }
            if (real != null)
            {
                Add(severity, "finished_too_soon", $"{why}. They were read at the finish again at {At(real)} (read {real.ReadId}), which is probably their real finish: {RaceData.Length(real.Time - from)}{At(length, (real.Time - from).TotalSeconds)}. The first time may have been them passing near the finish or turning back.", [person.Bib], [.. ReadsFor(finish), real]);
                return null;
            }
            Add(severity, record ? "too_fast" : "far_ahead", $"{why}. They weren't read at the finish later, so they may have cut the course, be in the wrong distance, or not have been on foot{(start == null ? ", or they may have started late and this is their start" : "")}.", [person.Bib], ReadsFor(finish));
            return null;
        }

        // A longer start window fixes late starts, as long as nobody finished before it closes.
        private void StartWindow(Distance main, List<(Finisher Finisher, ChipRead First)> late, List<Finisher> right)
        {
            if (late.Count < 1) return;
            double Since(ChipRead read) => (read.Time - race.StartOf(race.DistanceOf(race.PersonFor(RaceData.Key(read))))).TotalSeconds;
            double needed = late.Max(l => Since(l.First));
            string together = late.Count > 1 && (late.Max(l => l.First.Time) - late.Min(l => l.First.Time)) <= Together ? " They set off together, which makes it more likely." : "";
            if (right.Count > 0 && right.Min(f => (f.Result.SystemTime - race.StartOf(race.DistanceOf(f.Person))).TotalSeconds) <= needed) return;
            HashSet<string> bibs = [.. late.Select(l => l.Finisher.Person.Bib)];
            // Anyone else read at the start in that time would have their start moved to then.
            int others = people.Count(p => !bibs.Contains(p.Bib) && ReadsOf(p).Any(r => race.IsStartLine(r.LocationId) && !r.IsIgnored() && Since(r) > race.Event.StartWindow && Since(r) <= needed));
            Add(Severity.Warning, "start_window_too_short", $"{Count(late.Count, "person", "people")} in {main.Name} probably started after the start window closed.{together} A start window of at least {Math.Ceiling(needed):0}s, instead of {race.Event.StartWindow}s, would count those crossings as their starts. "
                + (others == 0 ? "Nobody else was read at the start in that time, so it shouldn't change anyone else's times." : $"{Count(others, "other person was", "other people were")} also read at the start in that time, so check how it changes their times."), bibs, late.Select(l => l.First));
        }

        // A time that's possible, but not for someone their age or gender, usually means someone else had their chip.
        private void ForThem(Distance main, Finisher finisher, double length)
        {
            Participant person = finisher.Person;
            int age = person.GetAge(race.Event.Date);
            double best = Pace.RecordSeconds(length) * Pace.Allowance(age, person.HasGender ? person.Gender : "");
            if (finisher.Seconds < best)
            {
                string who = string.Join(", ", new[] { age >= 0 ? $"age {age}" : "", person.HasGender ? person.Gender : "" }.Where(t => t.Length > 0));
                Add(Severity.Warning, "too_fast_for_them", $"{NameOf(person)} ({who}) finished {main.Name} in {finisher.Result.ChipTime}{At(length, finisher.Seconds)}, faster than about the best anyone like them has run. Someone else may have worn their bib, or their age, gender or distance may be wrong.", [person.Bib], ReadsFor(finisher.Result));
            }
            else if (length / finisher.Seconds < TOO_SLOW)
            {
                Add(Severity.Info, "too_slow", $"{NameOf(person)} finished {main.Name} in {finisher.Result.ChipTime}{At(length, finisher.Seconds)}, slower than a slow walk. The finish may have missed them and read their chip later, or they may have started later than their start says.", [person.Bib], ReadsFor(finisher.Result));
            }
        }

        // Going from one point to the next faster than anyone could. A whole race that's too fast is explained above.
        private void QuickParts(Participant person, List<RaceData.Point> course)
        {
            double meters = 0;
            DateTime time = StartOf(person)?.SystemTime ?? race.StartOf(race.DistanceOf(person));
            string from = "the start";
            foreach (RaceData.Point point in course.Where(p => p.Meters != null))
            {
                if (ResultsOf(person).FirstOrDefault(r => r.LocationId == point.LocationId && r.Occurrence == point.Occurrence && !OutOfRace(r)) is not { } result) continue;
                double seconds = (result.SystemTime - time).TotalSeconds, part = point.Meters!.Value - meters;
                // Going backwards in time is out of order, which is its own problem.
                if (seconds > 0 && part > 0 && !(meters == 0 && result.Finish) && seconds < Pace.RecordSeconds(part) * PART_OF_A_RACE)
                {
                    Add(Severity.Error, "too_fast", $"{NameOf(person)} went from {from} to {point.Name}, {part / 1000:0.##} km, in {RaceData.Length(result.SystemTime - time)}{At(part, seconds)}. That's too fast to run, so one of the reads is probably wrong, a reader's clock is off, or they cut the course.", [person.Bib], ReadsFor(result));
                }
                (meters, time, from) = (point.Meters.Value, result.SystemTime, point.Name);
            }
        }

        // A leg that took someone much less of their race than it took everyone else. This works without knowing how long it is.
        private void Legs(Distance main, List<Participant> runners)
        {
            List<RaceData.Point> course = race.CourseOf(main);
            if (course.Count < 3 || course.Any(p => p.Meters == null)) return;
            List<(Participant Person, List<TimeResult> Results, double[] Shares)> all = [];
            foreach (Participant person in runners)
            {
                List<TimeResult?> results = [.. course.Select(p => ResultsOf(person).FirstOrDefault(r => r.LocationId == p.LocationId && r.Occurrence == p.Occurrence && !OutOfRace(r)))];
                if (results.Contains(null)) continue;
                DateTime before = StartOf(person)?.SystemTime ?? race.StartOf(race.DistanceOf(person));
                double total = (results[^1]!.SystemTime - before).TotalSeconds;
                double[] shares = new double[course.Count];
                for (int i = 0; i < shares.Length; i++)
                {
                    shares[i] = (results[i]!.SystemTime - before).TotalSeconds / total;
                    before = results[i]!.SystemTime;
                }
                // Out of order is its own problem.
                if (total > 0 && shares.All(s => s > 0)) all.Add((person, [.. results.Select(r => r!)], shares));
            }
            if (all.Count < ENOUGH_PEOPLE) return;
            double[] usual = [.. course.Select((_, i) => all.Select(p => p.Shares[i]).Order().ElementAt(all.Count / 2))];
            foreach ((Participant person, List<TimeResult> results, double[] shares) in all)
            {
                double[] compared = [.. shares.Select((s, i) => s / usual[i])];
                int quick = Array.IndexOf(compared, compared.Min()), slow = Array.IndexOf(compared, compared.Max());
                string Leg(int i) => $"from {(i == 0 ? "the start" : course[i - 1].Name)} to {course[i].Name}";
                string Took(int i) => $"{shares[i]:P0} of their time, and {usual[i]:P0} for most people";
                if (compared[quick] < QUICK_LEG)
                {
                    Add(Severity.Warning, "quick_leg", $"{NameOf(person)} was much quicker {Leg(quick)} than in the rest of {main.Name}: it took {Took(quick)}. They may have cut the course there, or have been read late at the point before it.", [person.Bib], ReadsFor([.. results.Skip(Math.Max(0, quick - 1)).Take(quick == 0 ? 1 : 2)]));
                }
                else if (compared[slow] > SLOW_LEG)
                {
                    Add(Severity.Info, "slow_leg", $"{NameOf(person)} was much slower {Leg(slow)} than in the rest of {main.Name}: it took {Took(slow)}. They may have stopped, gone the wrong way, or been missed and read later.", [person.Bib], ReadsFor([.. results.Skip(Math.Max(0, slow - 1)).Take(slow == 0 ? 1 : 2)]));
                }
            }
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
