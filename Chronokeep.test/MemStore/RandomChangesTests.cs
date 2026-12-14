using Chronokeep.Database;
using Chronokeep.Objects;
using System.Text;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.MemStore
{
    /// <summary>
    /// Makes changes to an event in a random order and checks the memory store holds what was saved after each one.
    /// Each set of changes is made from its number, so one that fails can be run again.
    /// Set CHRONOKEEP_RANDOM_CHANGES to how many more to try.
    /// </summary>
    public class RandomChangesTests : MemStoreTestBase
    {
        private static readonly int More = int.TryParse(Environment.GetEnvironmentVariable("CHRONOKEEP_RANDOM_CHANGES"), out int more) ? more : 0;

        public static TheoryData<int> Numbers() => [.. Enumerable.Range(0, 10 + More)];

        private Event ev = null!;

        private static string Person(Participant p) =>
            $"person {p.Identifier}/{p.EventSpecific.Identifier} {p.FirstName} {p.LastName} {p.Gender} {p.Birthdate} bib {p.Bib} distance {p.EventSpecific.DistanceIdentifier} {p.Distance} " +
            $"status {p.Status} removed {p.EventSpecific.Removed} group {p.EventSpecific.AgeGroupId} {p.EventSpecific.AgeGroupName} division {p.Division}";

        private static string Read(ChipRead r) =>
            $"read {r.ReadId} chip {r.ChipNumber} bib {r.Bib}/{r.ChipBib}/{r.ReadBib} name {r.Name} location {r.LocationId} {r.LocationName} status {r.Status} at {r.Time:O}";

        private static string Result(TimeResult r) =>
            $"result {r.EventSpecificId}/{r.UnknownId} location {r.LocationId} {r.LocationName} segment {r.SegmentId} {r.SegmentName} occurrence {r.Occurrence} {r.Time} {r.ChipTime} " +
            $"bib {r.Bib} name {r.First} {r.Last} distance {r.DistanceName}/{r.RealDistanceName}/{r.LinkedDistanceName} type {r.Type} gender {r.Gender} group {r.AgeGroupId} {r.AgeGroupName} division {r.Division} chip {r.Chip} " +
            $"place {r.Place} status {r.Status} uploaded {r.Uploaded} removed {r.Removed} at {r.SystemTime:O}";

        private Dictionary<string, List<string>> Everything(IdbInterface db)
        {
            static List<string> Sorted(IEnumerable<string> values) => [.. values.Order(StringComparer.Ordinal)];
            int id = ev.Identifier;
            return new()
            {
                ["distances"] = Sorted(db.GetDistances(id).Select(d => $"{d.Identifier} {d.Name} linked {d.LinkedDistance} type {d.Type} wave {d.Wave} offset {d.StartOffsetSeconds}")),
                ["locations"] = Sorted(db.GetTimingLocations(id).Select(l => $"{l.Identifier} {l.Name} {l.MaxOccurrences} {l.IgnoreWithin}")),
                ["segments"] = Sorted(db.GetSegments(id).Select(s => $"{s.Identifier} {s.Name} distance {s.DistanceId} location {s.LocationId} occurrence {s.Occurrence}")),
                ["age groups"] = Sorted(db.GetAgeGroups(id).Select(g => $"{g.GroupId} distance {g.DistanceId} {g.StartAge}-{g.EndAge} {g.CustomName} {g.LastGroup}")),
                ["people"] = Sorted(db.GetParticipants(id).Select(Person)),
                ["chips"] = Sorted(db.GetBibChips(id).Select(c => $"{c.Chip} = {c.Bib}")),
                ["reads"] = Sorted(db.GetChipReads(id).Select(Read)),
                ["useful reads"] = Sorted(db.GetUsefulChipReads(id).Select(Read)),
                ["dns reads"] = Sorted(db.GetDnsChipReads(id).Select(Read)),
                ["results"] = Sorted(db.GetTimingResults(id).Select(Result)),
                ["starts"] = Sorted(db.GetStartTimes(id).Select(Result)),
                ["finishes"] = Sorted(db.GetFinishTimes(id).Select(Result)),
                ["not uploaded"] = Sorted(db.GetNonUploadedResults(id).Select(Result)),
                ["stats"] = Sorted(db.GetDistanceStats(id).Select(s => $"{s.DistanceName} {s.Active} {s.Dnf} {s.Dns} {s.Finished}")),
                ["divisions"] = Sorted(db.GetDivisions(id).Distinct()),
                ["unprocessed"] = [$"{db.UnprocessedReadsExist(id)} {db.UnprocessedResultsExist(id)} {db.GetMaxSegments(id)}"],
            };
        }

        [Theory]
        [MemberData(nameof(Numbers))]
        public void The_memory_store_holds_what_was_saved_after_any_change(int number)
        {
            Random random = new(number);
            T Any<T>(IReadOnlyList<T> list) => list[random.Next(list.Count)];
            ev = AddCurrentEvent();
            int id = ev.Identifier, names = 0;
            AddStoreDistance(id, "First");
            StringBuilder about = new();
            // Nobody shares a bib, since which of them it belongs to isn't settled until someone picks.
            string Bib()
            {
                string bib = $"{random.Next(1, 8)}";
                return Store.GetParticipants(id).Exists(p => p.Bib == bib) ? "" : bib;
            }
            string Chip() => $"C{random.Next(1, 8)}";
            DateTime gun = new(2026, 6, 15, 8, 0, 0);
            for (int step = 0; step < 60; step++)
            {
                List<Distance> distances = Store.GetDistances(id);
                List<Participant> people = Store.GetParticipants(id);
                List<TimingLocation> locations = Store.GetTimingLocations(id);
                List<Segment> segments = Store.GetSegments(id);
                List<AgeGroup> groups = Store.GetAgeGroups(id);
                List<ChipRead> reads = Store.GetChipReads(id);
                List<TimeResult> results = Store.GetTimingResults(id);
                int Location() => locations.Count > 0 && random.Next(2) == 0 ? Any(locations).Identifier : TC.LOCATION_FINISH;
                int choice = random.Next(27);
                about.Append($"\n{step}: {choice}");
                switch (choice)
                {
                    case 0:
                        Store.AddDistance(new Distance($"D{names++}", id) { LinkedDistance = random.Next(2) == 0 ? Any(distances).Identifier : TC.DISTANCE_NO_LINKED_ID, Type = random.Next(2) == 0 ? TC.DISTANCE_TYPE_EARLY : 0 });
                        break;
                    case 1:
                        Distance changed = Any(distances);
                        changed.Name = $"D{names++}";
                        changed.Wave = random.Next(3);
                        Store.UpdateDistance(changed);
                        break;
                    case 2 when distances.Count > 1:
                        Distance gone = Any(distances);
                        if (distances.Exists(d => d.LinkedDistance == gone.Identifier)) continue;
                        Store.RemoveDistance(gone);
                        break;
                    case 3:
                        Store.SetWaveTimes(id, random.Next(3), random.Next(100), 0);
                        break;
                    case 4:
                        Store.AddTimingLocation(new TimingLocation(-1, id, $"L{names++}", random.Next(1, 4), random.Next(60)));
                        break;
                    case 5 when locations.Count > 0:
                        TimingLocation moved = Any(locations);
                        moved.Name = $"L{names++}";
                        Store.UpdateTimingLocation(moved);
                        break;
                    case 6 when locations.Count > 0:
                        Store.RemoveTimingLocation(Any(locations));
                        break;
                    case 7:
                        Store.AddSegment(new Segment(id, Any(distances).Identifier, Location(), random.Next(1, 3), 1, 1, 1, $"S{names++}", "", ""));
                        break;
                    case 8 when segments.Count > 0:
                        Segment renamed = Any(segments);
                        renamed.Name = $"S{names++}";
                        Store.UpdateSegment(renamed);
                        break;
                    case 9 when segments.Count > 0:
                        Store.RemoveSegment(Any(segments));
                        break;
                    case 10:
                        Store.AddAgeGroup(new AgeGroup(id, Any(distances).Identifier, random.Next(5) * 10, 60, random.Next(2) == 0 ? "" : $"G{names++}"));
                        break;
                    case 11 when groups.Count > 0:
                        AgeGroup older = Any(groups);
                        older.EndAge = random.Next(61, 99);
                        Store.UpdateAgeGroup(older);
                        break;
                    case 12 when groups.Count > 0:
                        Store.RemoveAgeGroup(Any(groups));
                        break;
                    case 13:
                    case 14:
                        Store.AddParticipant(NewParticipant(id, Any(distances), Bib(), $"P{names++}", division: random.Next(3) == 0 ? "A" : ""));
                        break;
                    case 15:
                        Store.AddParticipants([NewParticipant(id, Any(distances), Bib(), $"P{names++}"), NewParticipant(id, Any(distances), "", $"P{names++}")]);
                        break;
                    case 16 when people.Count > 0:
                        Participant edited = Any(people);
                        edited.EventSpecific.Bib = Bib();
                        edited.Status = random.Next(4);
                        Store.UpdateParticipant(edited);
                        break;
                    case 17 when people.Count > 0:
                        Participant left = Any(people);
                        left.EventSpecific.Removed = random.Next(2) == 0 ? "removed_removed" : "";
                        Distance to = Any(distances);
                        left.EventSpecific.DistanceIdentifier = to.Identifier;
                        left.EventSpecific.DistanceName = to.Name;
                        Store.UpdateParticipants([left]);
                        break;
                    case 18 when people.Count > 0:
                        Store.RemoveParticipantEntries([Any(people)]);
                        break;
                    case 19:
                        Store.AddBibChipAssociation(id, [new BibChipAssociation { EventId = id, Bib = $"{random.Next(1, 8)}", Chip = Chip() }]);
                        break;
                    case 20:
                        Store.RemoveBibChipAssociation(id, Chip());
                        break;
                    case 21:
                    case 22:
                        Store.AddChipReads([new ChipRead(id, Location(), Chip(), gun.AddSeconds(random.Next(9000))), new ChipRead(id, Location(), $"{random.Next(1, 8)}", gun.AddSeconds(random.Next(9000)), Any([TC.CHIPREAD_STATUS_NONE, TC.CHIPREAD_STATUS_DNF, TC.CHIPREAD_STATUS_DNS]))]);
                        break;
                    case 23 when reads.Count > 0:
                        ChipRead read = Any(reads);
                        if (random.Next(2) == 0)
                        {
                            read.Status = Any([TC.CHIPREAD_STATUS_IGNORE, TC.CHIPREAD_STATUS_USED, TC.CHIPREAD_STATUS_NONE, TC.CHIPREAD_STATUS_DNS]);
                            Store.SetChipReadStatuses([read]);
                        }
                        else
                        {
                            Store.DeleteChipReads([read]);
                            Store.ResetTimingResultsEvent(id);
                        }
                        break;
                    case 24 when reads.Count > 0 && people.Count > 0:
                        Participant runner = Any(people);
                        List<int> where = [TC.SEGMENT_START, TC.SEGMENT_FINISH, TC.SEGMENT_NONE, .. segments.Select(s => s.Identifier)];
                        Store.AddTimingResults([new TimeResult(id, Any(reads).ReadId, runner.EventSpecific.Identifier, Location(), Any(where), random.Next(4), random.Next(5000), 0,
                            TimeResult.BibToIdentifier(runner.Bib), 100, 0, gun, runner.Bib, random.Next(2) == 0 ? TC.TIMERESULT_STATUS_NONE : TC.TIMERESULT_STATUS_PROCESSED, "")]);
                        break;
                    case 25 when results.Count > 0:
                        if (random.Next(5) == 0) Store.ResetTimingResultsEvent(id);
                        else if (random.Next(3) == 0) Store.ResetTimingResultsPlacements(id);
                        else Store.RemoveTimingResult(Any(results));
                        break;
                    case 26:
                        Event changedEvent = Store.GetCurrentEvent()!;
                        changedEvent.CommonStartFinish = !changedEvent.CommonStartFinish;
                        Store.UpdateEvent(changedEvent);
                        break;
                    default:
                        continue;
                }
                Dictionary<string, List<string>> memory = Everything(Store), saved = Everything(Db);
                foreach (string what in saved.Keys)
                {
                    Assert.True(memory[what].SequenceEqual(saved[what]),
                        $"After change {choice}, {what} differ.\nOnly in memory:\n{string.Join("\n", memory[what].Except(saved[what]))}\nOnly saved:\n{string.Join("\n", saved[what].Except(memory[what]))}\n{about}");
                }
            }
        }
    }
}
