using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.MemStore;
using Chronokeep.UI.MainPages;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Saves a scored race to an event file and imports it, and checks that everything in it is still there.
    /// </summary>
    public class EventFileTests : RoutineTestBase
    {
        private IdbInterface? imports;

        internal override IdbInterface ScoringDb => imports ?? Db;

        private static List<string> Everything(IdbInterface from, int id)
        {
            Dictionary<int, string> distances = from.GetDistances(id).ToDictionary(x => x.Identifier, x => x.Name);
            Dictionary<int, string> locations = from.GetTimingLocations(id).ToDictionary(x => x.Identifier, x => x.Name);
            Dictionary<int, string> segments = from.GetSegments(id).ToDictionary(x => x.Identifier, x => x.Name);
            Dictionary<int, ChipRead> reads = from.GetChipReads(id).ToDictionary(x => x.ReadId);
            string Distance(int x) => distances.GetValueOrDefault(x, $"{x}");
            string Location(int x) => locations.GetValueOrDefault(x, $"{x}");
            string SegmentName(int x) => segments.GetValueOrDefault(x, $"{x}");
            string Read(ChipRead x) => $"{x.ChipNumber}/{x.ReadBib} at {x.TimeString} {Location(x.LocationId)}";
            return
            [
                .. from.GetDistances(id).Select(x => $"distance {x.Name} linked {Distance(x.LinkedDistance)} type {x.Type}"),
                .. from.GetSegments(id).Select(x => $"segment {x.Name} {Distance(x.DistanceId)} {Location(x.LocationId)} {x.Occurrence} in {SegmentName(x.ParentId)} loop {x.LoopCount}"),
                .. from.GetAgeGroups(id).Select(x => $"age group {Distance(x.DistanceId)} {x.StartAge}-{x.EndAge} {x.CustomName}"),
                .. from.GetParticipants(id).Select(x => $"person {x.Bib} {x.FirstName} {x.Distance} {x.Status} {x.EventSpecific.AgeGroupName} {x.EventSpecific.Removed}"),
                .. from.GetBibChips(id).Select(x => $"chip {x.Chip} {x.Bib}"),
                .. from.GetChipReads(id).Select(x => $"read {Read(x)} {x.Status} {x.Bib} {x.Name}"),
                .. from.GetTimingResults(id).Select(x => $"result {x.UnknownId} {x.First} {Location(x.LocationId)} {SegmentName(x.SegmentId)} {x.Occurrence} {x.Time} {x.ChipTime} {x.Place}/{x.AgePlace}/{x.GenderPlace} {x.Status} " +
                    (reads.TryGetValue(x.ReadId, out ChipRead? read) ? Read(read) : $"{x.ReadId}")),
                .. from.GetAlarms(id).Select(x => $"alarm {x.Bib} {x.Chip} {x.Enabled} {x.AlarmSound}"),
            ];
        }

        private void AssertSame(List<string> expected, List<string> actual)
        {
            Assert.True(expected.Order().SequenceEqual(actual.Order()), $"Missing:\n{string.Join("\n", expected.Except(actual))}\nAdded:\n{string.Join("\n", actual.Except(expected))}\nCounts {expected.Count} and {actual.Count}");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Everything_in_an_event_is_saved_to_its_file_and_imported(bool twice)
        {
            SetupEvent(TC.EVENT_TYPE_DISTANCE, e => { e.CommonStartFinish = false; e.FinishMaxOccurrences = 3; });
            TimingLocation aid = new(-1, TheEvent.Identifier, "Aid", 5, 0);
            aid.Identifier = Db.AddTimingLocation(aid);
            Distance d = AddRaceDistance("10K"), late = AddRaceDistance("10K Late", x => { x.LinkedDistance = d.Identifier; x.Type = TC.DISTANCE_TYPE_LATE; });
            Segment loop = new(TheEvent.Identifier, d.Identifier, aid.Identifier, 1, 2, 2, Chronokeep.Constants.Distances.MILES, "Loop", "", "") { Type = TC.SEGMENT_TYPE_LOOP, LoopCount = 2 };
            loop.Identifier = Db.AddSegment(loop);
            Db.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid.Identifier, 1, 1, 1, Chronokeep.Constants.Distances.MILES, "Inside", "", "") { ParentId = loop.Identifier });
            Db.AddAgeGroups([new(TheEvent.Identifier, TC.COMMON_AGEGROUPS_DISTANCEID, 0, 39), new(TheEvent.Identifier, TC.COMMON_AGEGROUPS_DISTANCEID, 40, 99)]);
            for (int i = 1; i <= 5; i++)
            {
                AddRunner(i == 5 ? late : d, $"{i}", $"Runner{i}", i % 2 == 0 ? "F" : "M");
                ReadAt(Chip($"{i}"), i, TC.LOCATION_START);
                ReadAt(Chip($"{i}"), 400 + (i * 10), aid.Identifier);
                if (i < 4) ReadAt(Chip($"{i}"), 1500 - (i * 20));
            }
            ReadAt("U9", 1200);
            ManualAt("4", 900, TC.CHIPREAD_STATUS_DNF);
            Db.SaveAlarm(TheEvent.Identifier, new Alarm(-1, "3", "", true, 2));
            Db.SaveAlarm(TheEvent.Identifier, new Alarm(-1, "", "C2", false, 1));
            // The program gives people their age group when they're added.
            AgeGroup under40 = Db.GetAgeGroups(TheEvent.Identifier).Single(x => x.StartAge == 0);
            List<Participant> people = Db.GetParticipants(TheEvent.Identifier);
            people.ForEach(x => { x.EventSpecific.AgeGroupId = under40.GroupId; x.EventSpecific.AgeGroupName = under40.PrettyName(); });
            Db.UpdateParticipants(people);
            ProcessDistance();
            List<string> before = Everything(Db, TheEvent.Identifier);
            Assert.Contains(before, x => x.StartsWith("result bib:1", StringComparison.OrdinalIgnoreCase) || x.Contains("Runner1"));

            SqLiteInterface file = new(Path.Combine(Path.GetDirectoryName(DbPath)!, "file.sqlite"));
            file.Initialize();
            int saved = DashboardPage.Save_Event(TheEvent, Db, file);
            AssertSame(before, Everything(file, saved));

            SqLiteInterface other = new(Path.Combine(Path.GetDirectoryName(DbPath)!, "other.sqlite"));
            other.Initialize();
            // So nothing has the same identifier as it does in the file.
            Event first = new() { Name = "Another", Date = DateString(), YearCode = "2025" };
            first.Identifier = other.AddEvent(first);
            Distance another = new("Another", first.Identifier);
            another.Identifier = other.AddDistance(another);
            other.AddParticipant(NewParticipant(first.Identifier, another, "77", "Someone"));
            other.AddChipRead(new ChipRead(first.Identifier, TC.LOCATION_FINISH, "77", Gun));
            IdbInterface into = MemStoreTestBase.CreateStore(other);
            int imported = 0;
            for (int i = 0; i < (twice ? 2 : 1); i++)
            {
                imported = DashboardPage.Save_Event(file.GetEvent(saved)!, file, into);
            }

            into.SetCurrentEvent(imported);
            if (twice)
            {
                // Scored again, since what was there and what was added go together.
                Assert.Empty(other.GetTimingResults(imported));
                Assert.True(into.UnprocessedReadsExist(imported));
                imports = into;
                TheEvent = into.GetCurrentEvent()!;
                ProcessDistance();
            }

            AssertSame(before, Everything(other, imported));
            AssertSame(before, Everything(into, imported));
        }
    }
}
