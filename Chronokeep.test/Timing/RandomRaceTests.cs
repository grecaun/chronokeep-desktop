using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.MemStore;
using System.Text;
using Distances = Chronokeep.Constants.Distances;
using MemStoreType = Chronokeep.MemStore.MemStore;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Scores made up races as their reads arrive, a few at a time, and checks the results are the same as scoring
    /// everything at once. Each race is made from its number, so one that fails can be run again.
    /// Set CHRONOKEEP_RANDOM_RACES to how many more of each kind to try.
    /// </summary>
    public class RandomRaceTests : RoutineTestBase
    {
        private static readonly int Races = int.TryParse(Environment.GetEnvironmentVariable("CHRONOKEEP_RANDOM_RACES"), out int races) ? races : 0;

        public static TheoryData<int, int> Numbers()
        {
            TheoryData<int, int> output = [];
            foreach (int type in new[] { TC.EVENT_TYPE_DISTANCE, TC.EVENT_TYPE_TIME, TC.EVENT_TYPE_BACKYARD_ULTRA, TC.EVENT_TYPE_MIXED })
            {
                for (int i = 0; i < 5 + Races; i++) output.Add(type, i);
            }
            return output;
        }

        private sealed record Entry(string Who, double At, int Location, int Status);

        private void Score()
        {
            switch (TheEvent.EventType)
            {
                case TC.EVENT_TYPE_TIME: ProcessTime(); break;
                case TC.EVENT_TYPE_BACKYARD_ULTRA: ProcessBackyard(); break;
                case TC.EVENT_TYPE_MIXED: ProcessMixed(); break;
                default: ProcessDistance(); break;
            }
        }

        private MemStoreType? store;

        internal override IdbInterface ScoringDb => store != null ? store : Db;

        public override void Dispose()
        {
            MemStoreType.ResetVariables();
            base.Dispose();
        }

        [Theory]
        [InlineData(TC.EVENT_TYPE_DISTANCE)]
        [InlineData(TC.EVENT_TYPE_TIME)]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA)]
        public void Someone_entered_as_a_dnf_twice_is_not_scored_again_every_time(int type)
        {
            // The memory store gives reads back in the order they were entered.
            store = MemStoreTestBase.CreateStore(Db);
            SetupEvent(type, e => e.FinishMaxOccurrences = 10);
            Distance d = AddDistance(TheEvent.Identifier, "Race");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 1200);
            ManualAt("1", 1800, TC.CHIPREAD_STATUS_DNF);
            ManualAt("1", 600, TC.CHIPREAD_STATUS_DNF);

            Score();
            Score();

            Assert.False(Chronokeep.Timing.Rescore.Needed(TheEvent, ScoringDb, BuildDictionary()));
        }

        private List<string> Snapshot(IdbInterface database) =>
        [
            .. database.GetTimingResults(TheEvent.Identifier).Select(r => $"{r.UnknownId} loc {r.LocationId} seg {r.SegmentId} occ {r.Occurrence}: {r.Time} chip {r.ChipTime} lap {r.LapTime} " +
                // Results that are never ranked are only marked as processed when something else is, and a DNF can come from more than one read.
                (r.SegmentId == TC.SEGMENT_NONE || TimeResult.IsNotKnown(r) ? "" : $"places {r.Place}/{r.GenderPlace}/{r.AgePlace}/{r.DivisionPlace} status {r.Status} ") + (r.IsDnf() ? "" : $"read {r.ReadId}")).Order(StringComparer.Ordinal),
            .. database.GetParticipants(TheEvent.Identifier).Select(p => $"person {p.Bib} status {p.Status}").Order(StringComparer.Ordinal),
        ];

        [Theory]
        [MemberData(nameof(Numbers))]
        public void Scoring_reads_as_they_arrive_is_the_same_as_scoring_them_all_at_once(int type, int number)
        {
            Random random = new((type * 100_003) + number);
            bool Chance(double of) => random.NextDouble() < of;
            StringBuilder about = new();
            // The program scores through the memory store, which has to match what's saved.
            if (number % 2 == 1) store = MemStoreTestBase.CreateStore(Db);
            SetupEvent(type, e =>
            {
                e.CommonStartFinish = Chance(0.5);
                e.StartWindow = Chance(0.2) ? 0 : random.Next(20, 300);
                e.FinishIgnoreWithin = Chance(0.2) ? 0 : random.Next(20, 200);
                e.FinishMaxOccurrences = type == TC.EVENT_TYPE_DISTANCE ? random.Next(1, 4) : random.Next(5, 20);
                e.StartMaxOccurrences = random.Next(1, 4);
                e.StartMilliseconds = Chance(0.3) ? random.Next(1000) : 0;
                e.RankedBy = (RankingType)random.Next(3);
                about.AppendLine($"common {e.CommonStartFinish} window {e.StartWindow} ignore {e.FinishIgnoreWithin} max {e.FinishMaxOccurrences} startmax {e.StartMaxOccurrences} ms {e.StartMilliseconds} rank {e.RankedBy}");
            });
            List<int> places = [TC.LOCATION_FINISH, TC.LOCATION_FINISH];
            if (!TheEvent.CommonStartFinish) places.Add(TC.LOCATION_START);
            List<int> aids = [];
            for (int i = random.Next(3); i > 0; i--)
            {
                int max = random.Next(1, 5), ignore = random.Next(0, 120);
                int id = ScoringDb.AddTimingLocation(new TimingLocation(-1, TheEvent.Identifier, $"Aid {i}", max, ignore));
                about.AppendLine($"location {id} max {max} ignore {ignore}");
                aids.Add(id);
                places.Add(id);
            }
            int hour = 600;
            List<Distance> distances = [];
            int mains = type == TC.EVENT_TYPE_BACKYARD_ULTRA ? 1 : type == TC.EVENT_TYPE_MIXED ? 2 : random.Next(1, 3);
            for (int i = 0; i < mains; i++)
            {
                int n = i;
                Distance d = AddRaceDistance($"D{i}", x =>
                {
                    x.DistanceValue = 10;
                    x.DistanceUnit = Distances.MILES;
                    x.FinishOccurrence = random.Next(1, TheEvent.FinishMaxOccurrences + 1);
                    if (type == TC.EVENT_TYPE_BACKYARD_ULTRA) x.StartOffsetSeconds = hour;
                    else if (Chance(0.4)) { x.StartOffsetSeconds = random.Next(0, 600); x.StartOffsetMilliseconds = random.Next(1000); x.Wave = i + 1; }
                    if (type == TC.EVENT_TYPE_TIME || (type == TC.EVENT_TYPE_MIXED && n == 1))
                    {
                        x.ScoringType = TC.EVENT_TYPE_TIME;
                        x.EndSeconds = random.Next(1800, 6000);
                    }
                });
                about.AppendLine($"distance {d.Identifier} {d.Name} finish {d.FinishOccurrence} offset {d.StartOffsetSeconds}.{d.StartOffsetMilliseconds} end {d.EndSeconds}");
                distances.Add(d);
                double at = 0;
                foreach (int aid in aids.Where(_ => Chance(0.7)))
                {
                    at += 2;
                    ScoringDb.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid, 1, 2, at, Distances.MILES, $"At {at}", "", ""));
                    about.AppendLine($"segment distance {d.Identifier} location {aid} at {at}");
                }
                if (Chance(0.3))
                {
                    int where = aids.Count > 0 && Chance(0.5) ? aids[0] : TC.LOCATION_FINISH, times = random.Next(1, 4);
                    Segment loop = new(TheEvent.Identifier, d.Identifier, where, random.Next(1, 3), 2, at, Distances.MILES, "Loop", "", "") { Type = TC.SEGMENT_TYPE_LOOP, LoopCount = times };
                    loop.Identifier = ScoringDb.AddSegment(loop);
                    int inside = aids.Count > 0 ? aids[^1] : TC.LOCATION_FINISH;
                    ScoringDb.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, inside, 1, 1, 1, Distances.MILES, "In the loop", "", "") { ParentId = loop.Identifier });
                    about.AppendLine($"loop {loop.Identifier} distance {d.Identifier} location {where} every {loop.Occurrence} times {times}, with a point at {inside}");
                }
                if (type != TC.EVENT_TYPE_BACKYARD_ULTRA && Chance(0.5))
                {
                    int kind = new[] { TC.DISTANCE_TYPE_EARLY, TC.DISTANCE_TYPE_UNOFFICIAL, TC.DISTANCE_TYPE_LATE, TC.DISTANCE_TYPE_VIRTUAL, TC.DISTANCE_TYPE_NOT_RANKED, TC.DISTANCE_TYPE_DROP }[random.Next(6)];
                    Distance linked = AddRaceDistance($"D{i}L", x => { x.LinkedDistance = d.Identifier; x.Type = kind; x.Ranking = random.Next(3); x.StartOffsetSeconds = d.StartOffsetSeconds + (kind == TC.DISTANCE_TYPE_LATE ? 400 : 0); x.StartOffsetMilliseconds = d.StartOffsetMilliseconds; });
                    about.AppendLine($"linked {linked.Identifier} type {kind} to {d.Identifier}");
                    distances.Add(linked);
                }
            }
            List<string> people = [];
            for (int i = 1; i <= 6; i++)
            {
                Distance d = distances[random.Next(distances.Count)];
                AddRunner(d, $"{i}", gender: i % 2 == 0 ? "F" : "M", birthday: $"01/02/{1950 + (i * 8)}", division: Chance(0.4) ? "A" : "");
                about.AppendLine($"bib {i} in {d.Name}");
                people.Add($"{i}");
            }
            people.Add("unknown");
            // Reads, in the order they happened.
            List<Entry> entries = [];
            bool ties = Chance(0.3);
            foreach (string who in people)
            {
                HashSet<int> used = [];
                double Time(int from, int to)
                {
                    int at;
                    do at = ties ? random.Next(from / 20, to / 20) * 20_000 : random.Next(from * 1000, to * 1000); while (!used.Add(at));
                    return at / 1000.0;
                }
                for (int i = random.Next(1, 14); i > 0; i--)
                {
                    int place = places[random.Next(places.Count)];
                    bool early = Chance(0.3);
                    entries.Add(new(who, early ? Time(-60, 700) : Time(0, 6500), place, TC.CHIPREAD_STATUS_NONE));
                }
                if (who != "unknown" && Chance(0.15)) entries.Add(new(who, Time(100, 6000), TC.LOCATION_FINISH, TC.CHIPREAD_STATUS_DNF));
                else if (who != "unknown" && Chance(0.1)) entries.Add(new(who, Time(-100, 100), TC.LOCATION_FINISH, TC.CHIPREAD_STATUS_DNS));
            }
            entries.Sort((x, y) => x.At.CompareTo(y.At));
            // Some arrive late.
            for (int i = Chance(0.4) ? random.Next(1, 4) : 0; i > 0; i--)
            {
                int from = random.Next(entries.Count);
                Entry moved = entries[from];
                entries.RemoveAt(from);
                entries.Insert(random.Next(from, entries.Count + 1), moved);
            }
            int left = 0;
            foreach (Entry entry in entries)
            {
                ChipRead read = entry.Status == TC.CHIPREAD_STATUS_NONE ? ReadAt(entry.Who == "unknown" ? "U" : Chip(entry.Who), entry.At, entry.Location)
                    : ManualAt(entry.Who, entry.At, entry.Status, entry.Location);
                about.AppendLine($"read {read.ReadId} {entry.Who} at {entry.At} location {entry.Location} status {entry.Status}");
                if (left-- > 0) continue;
                Score();
                about.AppendLine("  scored");
                left = random.Next(5);
            }
            Score();
            List<string> arriving = Snapshot(ScoringDb);

            Assert.Equal(arriving, Snapshot(Db));

            ScoringDb.ResetTimingResultsEvent(TheEvent.Identifier);
            Score();
            List<string> atOnce = Snapshot(ScoringDb);

            Assert.True(arriving.SequenceEqual(atOnce),
                $"Only as they arrived:\n{string.Join("\n", arriving.Except(atOnce))}\nOnly at once:\n{string.Join("\n", atOnce.Except(arriving))}\n{about}\nAs they arrived:\n{string.Join("\n", arriving)}");
        }
    }
}
