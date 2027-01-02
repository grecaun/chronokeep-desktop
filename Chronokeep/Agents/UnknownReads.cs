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
using Chronokeep.Helpers;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Chronokeep.Agents
{
    /// <summary>
    /// Works out who reads that don't lead to a person are probably from: bibs nobody has, and chips that aren't assigned to a
    /// bib. A chip without a bib is nearly always a stray one, so only those that look like a runner's stand out.
    /// </summary>
    internal sealed partial class UnknownReads
    {
        private const int ENOUGH_PEOPLE = 10;
        private const int ENOUGH_CHIPS = 20;
        // How much quicker than the first finisher could still be a finish, and how much slower than the last.
        private const double QUICKER = 0.8;
        private const double SLOWER = 1.2;
        // How many chips are described, and how many others are listed.
        private const int DESCRIBED = 10;
        private const int LISTED = 20;
        // How much of a distance's bibs are left off each end to find its usual ones.
        private const double ENDS = 0.1;
        // How close the assigned chips around a missing one are.
        private const int NEARBY = 10;

        /// <summary>What someone's reads after the start look like.</summary>
        /// <param name="Places">The locations out on the course they were read at, which aren't the start or finish.</param>
        /// <param name="Finish">A read at the finish late enough to be one.</param>
        private sealed record Trail(List<int> Places, ChipRead? Finish)
        {
            internal bool LooksLikeARunner => Places.Count > 1 || Finish != null;
        }

        private readonly RaceData race;
        // The usual bibs in each distance, and how long its finishers took. Linked distances count with the one they're linked to.
        private readonly Dictionary<int, (int Low, int High)> bibs = [];
        private readonly Dictionary<int, (double First, double Last)> finishes = [];

        internal UnknownReads(RaceData race)
        {
            this.race = race;
            List<Participant> racing = race.People.FindAll(p => !p.EventSpecific.IsRemoved && p.Bib.Length > 0 && race.DistanceOf(p) != null);
            foreach (IGrouping<int, Participant> distance in racing.GroupBy(p => race.MainOf(race.DistanceOf(p)!).Identifier))
            {
                List<int> numbers = [.. distance.Select(p => Number(p.Bib)).Where(n => n != null).Select(n => n!.Value).Order()];
                if (numbers.Count >= ENOUGH_PEOPLE)
                {
                    int ends = (int)(numbers.Count * ENDS);
                    bibs[distance.Key] = (numbers[ends], numbers[^(ends + 1)]);
                }
                DateTime start = race.StartOf(race.Distances[distance.Key]);
                List<double> times = [.. distance.SelectMany(p => race.ResultsOf[RaceData.Key(p)]).Where(r => r.Finish && !r.IsDnf() && !r.IsDns())
                    .Select(r => (r.SystemTime - start).TotalSeconds)];
                if (times.Count > 0)
                {
                    finishes[distance.Key] = (times.Min(), times.Max());
                }
            }
        }

        private static int? Number(string bib) => int.TryParse(bib, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;

        /// <summary>Bibs that were read but don't belong to anyone, who probably aren't in the event yet.</summary>
        internal List<Problem> Bibs()
        {
            List<Problem> output = [];
            int withoutBib = race.People.Count(p => !p.EventSpecific.IsRemoved && p.Bib.Length < 1);
            foreach (IGrouping<string, ChipRead> bib in race.Reads.Where(r => r.Bib.Length > 0 && race.PersonWith(r.Bib) == null).GroupBy(r => r.Bib))
            {
                bool results = race.ResultsOf[TimeResult.BibToIdentifier(bib.Key)].Any();
                Trail trail = Follow(bib);
                string message = $"Bib {bib.Key} was read {Times(bib.Count())} but nobody has that bib{(results ? ", so its results don't have a name or a distance" : "")}: {race.Places(bib)}.";
                message += (trail.Places.Count > 0, trail.Finish) switch
                {
                    (true, { } finish) => $" It was out on the course and has what looks like a finish at {At(finish)}, so it's probably a runner whose information is missing.",
                    (true, null) => " It was out on the course, so it's probably a runner whose information is missing.",
                    (false, { } finish) => $" The read at {At(finish)} looks like a finish, so it's probably a runner whose information is missing.",
                    _ => " It wasn't read out on the course or at a time that looks like a finish.",
                };
                string distance = LikelyDistance(Number(bib.Key), trail);
                message += distance.Length > 0 ? $" Going by {distance}." : "";
                message += withoutBib > 0 ? $" It may belong to one of the {withoutBib} people without a bib." : "";
                output.Add(new(results || trail.Places.Count > 0 || trail.Finish != null ? Severity.Error : Severity.Warning, "bib_without_person", message, [bib.Key], Ids(bib)));
            }
            return output;
        }

        /// <summary>Every chip that was read without being assigned to a bib, with the ones that were probably missed first.</summary>
        internal Problem? Chips()
        {
            List<IGrouping<string, ChipRead>> chips = [.. race.Reads
                .Where(r => r.Bib.Length < 1 && r.ChipNumber.Length > 0 && !race.IgnoredChips.Contains(r.ChipNumber)).GroupBy(r => r.ChipNumber, ChipMatch.Comparer)];
            if (chips.Count < 1) return null;
            ChipNumbers numbers = new(race);
            List<(IGrouping<string, ChipRead> Chip, string Clue, bool Runner)> likely = [];
            List<IGrouping<string, ChipRead>> rest = [];
            foreach (IGrouping<string, ChipRead> chip in chips)
            {
                Trail trail = Follow(chip);
                string clue = numbers.Clue(chip.Key);
                bool after = race.HasStarted && chip.Any(r => r.Time >= race.StartOf(null));
                if (after && !numbers.IsForeign(chip.Key) && (clue.Length > 0 || trail.LooksLikeARunner))
                {
                    likely.Add((chip, clue, trail.LooksLikeARunner));
                }
                else
                {
                    rest.Add(chip);
                }
            }
            likely = [.. likely.OrderByDescending(c => c.Runner && c.Clue.Length > 0).ThenByDescending(c => c.Runner).ThenBy(c => c.Chip.Key, StringComparer.Ordinal)];
            string message = $"{chips.Count} {(chips.Count == 1 ? "chip that isn't assigned to a bib was" : "chips that aren't assigned to a bib were")} read. They aren't scored, and most are stray.";
            if (likely.Count > 0)
            {
                message += $" {(likely.Count == 1 ? "This one" : $"These {likely.Count}")} may have been missed when chips were assigned: "
                    + string.Join("; ", likely.Take(DESCRIBED).Select(c => $"{c.Chip.Key} ({string.Join(", ", new[] { c.Clue, c.Runner ? "read like a runner" : "", race.Places(c.Chip) }.Where(t => t.Length > 0))})"))
                    + (likely.Count > DESCRIBED ? $"; and {likely.Count - DESCRIBED} more" : "") + ".";
            }
            if (rest.Count > 0)
            {
                message += $" {(likely.Count > 0 ? "The rest don't" : rest.Count == 1 ? "It doesn't" : "None of them")} look like a runner's: {string.Join(", ", rest.Take(LISTED).Select(c => c.Key))}{(rest.Count > LISTED ? $" and {rest.Count - LISTED} more" : "")}.";
            }
            return new(likely.Count > 0 ? Severity.Warning : Severity.Info, "chips_without_bib", message, [], Ids(likely.Count > 0 ? likely.Select(c => c.Chip.First()) : rest.Select(c => c.First())))
            {
                Chips = [.. likely.Select(c => c.Chip.Key), .. rest.Select(c => c.Key)],
            };
        }

        /// <summary>People whose bib is nothing like the others in their distance, who may be in the wrong one.</summary>
        internal List<Problem> OutOfRange()
        {
            List<Problem> output = [];
            foreach ((int id, (int low, int high)) in bibs)
            {
                int room = ((high - low) / 4) + ENOUGH_PEOPLE;
                List<(Participant Person, int Bib)> people = [.. race.People
                    .Where(p => !p.EventSpecific.IsRemoved && race.DistanceOf(p) is { } d && race.MainOf(d).Identifier == id && Number(p.Bib) != null)
                    .Select(p => (p, Number(p.Bib)!.Value))];
                List<(Participant Person, int Bib)> far = people.FindAll(p => p.Bib < low - room || p.Bib > high + room);
                // With this many it's how the bibs were given out.
                if (far.Count < 1 || far.Count > people.Count * ENDS) continue;
                string name = race.Distances[id].Name;
                foreach (IGrouping<string, (Participant Person, int Bib)> others in far.GroupBy(p => string.Join(" or ", bibs.Where(b => b.Key != id && p.Bib >= b.Value.Low && p.Bib <= b.Value.High).Select(b => race.Distances[b.Key].Name))))
                {
                    bool elsewhere = others.Key.Length > 0;
                    output.Add(new(elsewhere ? Severity.Warning : Severity.Info, "bib_out_of_range",
                        $"Most bibs in {name} are from {low} to {high}, but it also has {string.Join(", ", others.Take(LISTED).Select(p => ResultChecks.NameOf(p.Person)))}{(others.Count() > LISTED ? $" and {others.Count() - LISTED} more" : "")}. "
                        + (elsewhere ? $"{(others.Count() == 1 ? "That bib is" : "Those bibs are")} like the ones in {others.Key}, so they may be in the wrong distance." : "The bib may have been typed wrong."),
                        [.. others.Select(p => p.Person.Bib)], []));
                }
            }
            return output;
        }

        private static string Times(int count) => $"{count} {(count == 1 ? "time" : "times")}";

        private static string At(ChipRead read) => read.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        private static List<int> Ids(IEnumerable<ChipRead> reads) => [.. reads.Select(r => r.ReadId).Take(20)];

        private Trail Follow(IEnumerable<ChipRead> reads)
        {
            if (!race.HasStarted) return new([], null);
            DateTime gun = race.StartOf(null);
            List<ChipRead> after = [.. reads.Where(r => r.Time >= gun && !r.IsIgnored())];
            List<int> places = [.. after.Select(r => r.LocationId).Where(l => l is not (Constants.Timing.LOCATION_START or Constants.Timing.LOCATION_FINISH)).Distinct()];
            return new(places, after.Find(r => r.LocationId == Constants.Timing.LOCATION_FINISH && finishes.Keys.Any(d => IsFinish(d, r))));
        }

        private bool IsFinish(int distance, ChipRead read)
        {
            double seconds = (read.Time - race.StartOf(race.Distances[distance])).TotalSeconds;
            return seconds >= finishes[distance].First * QUICKER && seconds <= finishes[distance].Last * SLOWER;
        }

        // Which distance a bib nobody has is probably in, and why, or "" when nothing says.
        private string LikelyDistance(int? bib, Trail trail)
        {
            List<(string Name, List<string> Why)> best = [];
            foreach (Distance distance in race.Distances.Values.Where(d => ReferenceEquals(race.MainOf(d), d)).OrderBy(d => d.Name, StringComparer.Ordinal))
            {
                HashSet<int> course = [.. race.Segments.Where(s => s.DistanceId == distance.Identifier).Select(s => s.LocationId)];
                // Somewhere this distance doesn't go.
                if (trail.Places.Exists(p => !course.Contains(p))) continue;
                List<string> why = [];
                if (bib != null && bibs.TryGetValue(distance.Identifier, out (int Low, int High) usual) && bib >= usual.Low && bib <= usual.High)
                {
                    why.Add("its number");
                }
                if (trail.Finish != null && finishes.ContainsKey(distance.Identifier) && IsFinish(distance.Identifier, trail.Finish))
                {
                    why.Add("when it finished");
                }
                if (trail.Places.Count > 0)
                {
                    why.Add("where it was read");
                }
                if (why.Count < 1 || (best.Count > 0 && why.Count < best[0].Why.Count)) continue;
                if (best.Count > 0 && why.Count > best[0].Why.Count)
                {
                    best.Clear();
                }
                best.Add((distance.Name, why));
            }
            if (best.Count < 1) return "";
            List<string> reasons = [.. best.SelectMany(b => b.Why).Distinct()];
            string listed = reasons.Count > 1 ? $"{string.Join(", ", reasons[..^1])} and {reasons[^1]}" : reasons[0];
            return $"{listed}, it was probably in {string.Join(" or ", best.Select(b => b.Name))}";
        }

        /// <summary>Compares chips with the ones that are assigned, since they're usually numbered in the same order as the bibs.</summary>
        private sealed partial class ChipNumbers
        {
            private readonly RaceData race;
            private readonly HashSet<int> lengths;
            private readonly Dictionary<string, SortedList<long, string>> assigned = new(StringComparer.OrdinalIgnoreCase);

            internal ChipNumbers(RaceData race)
            {
                this.race = race;
                lengths = [.. race.Chips.Select(c => ChipMatch.WithoutLeadingZeros(c.Chip).Length)];
                foreach (BibChipAssociation chip in race.Chips)
                {
                    if (Split(chip.Chip) is not { } parts) continue;
                    if (!assigned.TryGetValue(parts.Prefix, out SortedList<long, string>? numbers))
                    {
                        assigned[parts.Prefix] = numbers = [];
                    }
                    numbers[parts.Number] = chip.Bib;
                }
            }

            /// <summary>Whether a chip is numbered nothing like the race's, such as a tag in clothing or another race's bib.</summary>
            internal bool IsForeign(string chip) => race.Chips.Count >= ENOUGH_CHIPS && !lengths.Contains(ChipMatch.WithoutLeadingZeros(chip).Length);

            /// <summary>What's likely about a chip whose number is missing from the assigned ones, or "" when it isn't between any.</summary>
            internal string Clue(string chip)
            {
                if (Split(chip) is not { } parts || !assigned.TryGetValue(parts.Prefix, out SortedList<long, string>? numbers)) return "";
                int next = numbers.Keys.Count(n => n < parts.Number);
                if (next < 1 || next >= numbers.Count) return "";
                long below = numbers.Keys[next - 1], above = numbers.Keys[next];
                // When the bibs go up with the chips on both sides, they say which bib it's for.
                if (Number(numbers.Values[next - 1]) is { } low && Number(numbers.Values[next]) is { } high && high - low == above - below)
                {
                    string bib = (low + (parts.Number - below)).ToString(CultureInfo.InvariantCulture);
                    return race.PersonWith(bib) is not { } person ? $"probably bib {bib}, which nobody has"
                        : race.ChipsByBib.Contains(bib) ? "" : $"probably {ResultChecks.NameOf(person)}, who has no chip";
                }
                // Chips from different batches can have a big gap between them that says nothing.
                if (above - below > NEARBY) return "";
                return "its number is missing from the assigned chips";
            }

            private static (string Prefix, long Number)? Split(string chip)
            {
                Match match = Ending().Match(ChipMatch.WithoutLeadingZeros(chip));
                return match.Success ? (match.Groups["prefix"].Value, long.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)) : null;
            }

            [GeneratedRegex(@"^(?<prefix>.*?)(?<number>\d{1,18})$")]
            private static partial Regex Ending();
        }
    }
}
