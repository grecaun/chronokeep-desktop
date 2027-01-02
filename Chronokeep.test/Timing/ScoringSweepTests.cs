using Chronokeep.Constants;
using Chronokeep.IO.HtmlTemplates.Printables;
using Chronokeep.Objects;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Scoring problems found by going through every algorithm, each with the race that showed it.</summary>
    public class ScoringSweepTests : RoutineTestBase
    {
        private const int DISTANCE = TimingConstants.EVENT_TYPE_DISTANCE;
        private const int TIME = TimingConstants.EVENT_TYPE_TIME;
        private const int BACKYARD = TimingConstants.EVENT_TYPE_BACKYARD_ULTRA;
        private const int FINISH = TimingConstants.SEGMENT_FINISH;

        private void Process()
        {
            if (TIME == TheEvent.EventType) ProcessTime();
            else if (BACKYARD == TheEvent.EventType) ProcessBackyard();
            else ProcessDistance();
        }

        private int Location(string name, int max = 1, int ignore = 60)
        {
            Db.AddTimingLocation(new TimingLocation(-1, TheEvent.Identifier, name, max, ignore));
            return Db.GetTimingLocations(TheEvent.Identifier).Single(l => l.Name == name).Identifier;
        }

        private void AddSegment(int location, int occurrence, double distance, string name, int unit = Distances.MILES) =>
            Db.AddSegments([.. Db.GetDistances(TheEvent.Identifier).Where(d => d.LinkedDistance < 1)
                .Select(d => new Segment(TheEvent.Identifier, d.Identifier, location, occurrence, 0, distance, unit, name, "", ""))]);

        private Distance Day(string name = "Race") => AddRaceDistance(name, d => d.EndSeconds = DISTANCE == TheEvent.EventType ? 0 : 86400);

        private List<TimeResult> For(string bib) => [.. Results().Where(r => r.Bib == bib).OrderBy(r => r.SystemTime).ThenBy(r => r.Occurrence)];

        // Everything that makes up the results, to compare two ways of getting to them.
        private List<string> All() => [.. Results()
            .Select(r => $"{r.EventSpecificId}/{r.UnknownId} {r.LocationId} {r.Occurrence} {r.SegmentId} {r.Time} {r.ChipTime} {r.IsDnf()} {r.IsDns()} {(r.SegmentId is FINISH ? r.Place : 0)}")
            .Order()];

        private void AssertSameWhenRecalculated()
        {
            List<string> scored = All();
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            Process();
            Assert.Equal(All(), scored);
        }

        // ---- Finishing ----

        [Theory]
        [InlineData(2, 1)]
        [InlineData(1, 2)]
        [InlineData(2, 2)]
        public void Linked_distances_finish_on_the_main_distances_occurrence(int main, int linked)
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 2; });
            var m = AddRaceDistance("Half", d => d.FinishOccurrence = main);
            var l = AddRaceDistance("Early", d => { d.LinkedDistance = m.Identifier; d.FinishOccurrence = linked; });
            AddRunner(l, "1");
            foreach (int t in new[] { 5, 2000, 4000 }) ReadAt(Chip("1"), t);

            Process();

            TimeResult finish = Assert.Single(For("1"), r => r.Finish);
            Assert.Equal(main == 1 ? "0:33:20.000" : "1:06:40.000", finish.Time);
            Assert.Equal(TimingConstants.EVENTSPECIFIC_FINISHED, Runner("1").Status);
        }

        [Fact]
        public void Linked_dnf_is_on_the_main_distances_occurrence()
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 2; });
            var m = AddRaceDistance("Half", d => d.FinishOccurrence = 2);
            var l = AddRaceDistance("Early", d => d.LinkedDistance = m.Identifier);
            AddRunner(l, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 2000);
            ManualAt("1", 2500, TimingConstants.CHIPREAD_STATUS_DNF);

            Process();

            Assert.Equal([0, 1, 2], For("1").Select(r => r.Occurrence));
            Assert.True(For("1")[2].IsDnf());
        }

        [Fact]
        public void A_segment_does_not_replace_the_finish()
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 2; });
            var five = AddRaceDistance("5K", d => d.FinishOccurrence = 1);
            var ten = AddRaceDistance("10K", d => d.FinishOccurrence = 2);
            AddSegment(TimingConstants.LOCATION_FINISH, 1, 3.1, "Lap 1");
            AddRunner(five, "1");
            AddRunner(ten, "2", first: "Ten");
            foreach (string bib in new[] { "1", "2" }) { ReadAt(Chip(bib), 5); ReadAt(Chip(bib), 1500); }
            ReadAt(Chip("2"), 3000);

            Process();

            Assert.Equal("0:25:00.000", FinishFor("1").Time);
            Assert.Equal("0:50:00.000", FinishFor("2").Time);
            Assert.Contains(For("2"), r => r.SegmentId > 0 && r.Time == "0:25:00.000");
        }

        [Fact]
        public void A_segment_does_not_replace_laps()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddSegment(TimingConstants.LOCATION_FINISH, 1, 1, "Lap");
            AddRunner(d, "1");
            foreach (int t in new[] { 5, 1800, 3600 }) ReadAt(Chip("1"), t);

            Process();

            Assert.Equal([1, 2], LapsFor("1").Select(r => r.Occurrence));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_bib_given_to_someone_else_scores_the_new_holder(bool removedFirst)
        {
            SetupEvent();
            var d = AddRaceDistance();
            Participant Removed() { Participant p = AddParticipant(TheEvent.Identifier, d, "1", first: "Removed"); p.EventSpecific.Removed = "removed_removed"; Db.UpdateParticipant(p); return p; }
            if (removedFirst) Removed();
            AddRunner(d, "1", first: "Holder");
            if (!removedFirst) Removed();
            ReadAt(Chip("1"), 1500);

            Process();

            TimeResult finish = Assert.Single(Results(), r => r.Finish);
            Assert.Equal(("Holder", 1), (finish.First, finish.Place));
        }

        // ---- Start and laps ----

        [Theory]
        [InlineData(DISTANCE)]
        [InlineData(TIME)]
        [InlineData(BACKYARD)]
        public void A_second_read_just_after_the_start_window_is_not_a_lap(int type)
        {
            SetupEvent(type, e => { e.CommonStartFinish = true; e.StartWindow = 300; e.FinishIgnoreWithin = 600; });
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 295);
            ReadAt(Chip("1"), 305);
            ReadAt(Chip("1"), 1800);

            Process();

            Assert.Equal(["0:30:00.000"], For("1").Where(r => r.Finish).Select(r => r.Time));
        }

        [Theory]
        [InlineData(TIME)]
        [InlineData(BACKYARD)]
        public void A_second_read_just_after_the_start_window_is_not_a_lap_for_unknown_bibs(int type)
        {
            SetupEvent(type, e => { e.CommonStartFinish = true; e.StartWindow = 300; e.FinishIgnoreWithin = 600; });
            Day();
            NobodysChip("X");
            foreach (int t in new[] { 295, 305, 1800 }) ReadAt("X", t);

            Process();

            Assert.Equal(["0:30:00.000"], Results().Where(r => r.Finish).Select(r => r.Time));
        }

        [Theory]
        [InlineData(TIME)]
        [InlineData(BACKYARD)]
        public void A_read_soon_after_the_start_without_a_start_read_is_not_a_lap(int type)
        {
            SetupEvent(type, e => { e.CommonStartFinish = false; e.StartWindow = 60; e.FinishIgnoreWithin = 600; });
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 90);
            ReadAt(Chip("1"), 1800);

            Process();

            Assert.Equal(["0:30:00.000"], For("1").Where(r => r.Finish).Select(r => r.Time));
        }

        [Fact]
        public void Backyard_still_counts_loops_when_the_ignore_time_is_longer_than_a_loop()
        {
            SetupEvent(BACKYARD, e => { e.CommonStartFinish = true; e.FinishIgnoreWithin = 7200; });
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 2400);

            Process();

            Assert.Single(For("1"), r => r.Finish);
        }

        [Fact]
        public void Add_finished_inside_the_start_window_still_ends_the_race_for_them()
        {
            SetupEvent(TIME, e => { e.CommonStartFinish = true; e.StartWindow = 600; });
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ChipRead finished = ManualAt("1", 300, TimingConstants.CHIPREAD_STATUS_DNF);
            ChipRead later = ReadAt(Chip("1"), 1800);

            Process();

            Assert.Equal(TimingConstants.CHIPREAD_STATUS_DNF, ReadById(finished.ReadId).Status);
            Assert.Equal(TimingConstants.CHIPREAD_STATUS_OVERMAX, ReadById(later.ReadId).Status);
            Assert.Empty(LapsFor("1"));
        }

        [Theory]
        [InlineData(-300)]
        [InlineData(100000)]
        public void Add_finished_outside_the_race_keeps_its_status(int at)
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            ChipRead finished = ManualAt("1", at, TimingConstants.CHIPREAD_STATUS_DNF);
            ReadAt(Chip("1"), 5);

            Process();

            Assert.Equal(TimingConstants.CHIPREAD_STATUS_DNF, ReadById(finished.ReadId).Status);
        }

        [Fact]
        public void Time_statuses()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1", first: "Early");
            AddRunner(d, "2", first: "Running");
            AddRunner(d, "3", first: "Finished");
            ReadAt(Chip("1"), -300);
            ReadAt(Chip("2"), 5);
            ReadAt(Chip("3"), 5);
            ReadAt(Chip("3"), 1800);
            ManualAt("3", 2000, TimingConstants.CHIPREAD_STATUS_DNF);
            Process();
            ReadAt(Chip("2"), 2500);
            Process();

            Assert.Equal([TimingConstants.EVENTSPECIFIC_UNKNOWN, TimingConstants.EVENTSPECIFIC_STARTED, TimingConstants.EVENTSPECIFIC_FINISHED],
                new[] { "1", "2", "3" }.Select(b => Runner(b).Status));
            Assert.Single(LapsFor("3"));
        }

        [Theory]
        [InlineData("12", "6")]
        [InlineData("6", "12")]
        public void Unknown_bibs_count_until_the_longest_distance_ends(string one, string two)
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            foreach (string hours in new[] { one, two }) AddRaceDistance(hours, d => d.EndSeconds = int.Parse(hours) * 3600);
            NobodysChip("X");
            ChipRead read = ReadAt("X", 8 * 3600);

            Process();

            Assert.Equal(TimingConstants.CHIPREAD_STATUS_USED, ReadById(read.ReadId).Status);
        }

        // ---- The same results however the reads arrive ----

        [Theory]
        [InlineData(DISTANCE)]
        [InlineData(TIME)]
        public void A_start_read_that_arrives_late_corrects_the_chip_time(int type)
        {
            SetupEvent(type, e => { e.StartWindow = 600; e.CommonStartFinish = false; });
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1800);
            Process();
            ReadAt(Chip("1"), 300, TimingConstants.LOCATION_START);
            Process();

            Assert.Equal("0:25:00.000", FinishFor("1").ChipTime);
            AssertSameWhenRecalculated();
        }

        [Fact]
        public void A_lap_that_arrives_late_is_counted()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 4000);
            Process();
            ReadAt(Chip("1"), 2000);
            Process();

            Assert.Equal(2, LapsFor("1").Count);
            AssertSameWhenRecalculated();
        }

        // 2026 Run the Bay: two readers at the finish, and the one that saw a runner first sent its read after the
        // other's had already been used.
        [Fact]
        public void An_earlier_finish_read_that_arrives_late_is_the_finish()
        {
            SetupEvent(DISTANCE, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 7.7);
            ReadAt(Chip("1"), 7995.444);
            Process();
            ReadAt(Chip("1"), 7995.167);
            Process();

            Assert.Equal("2:13:15.167", FinishFor("1").Time);
            AssertSameWhenRecalculated();
        }

        [Fact]
        public void A_loop_that_arrives_late_takes_away_the_dnf()
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            foreach (int t in new[] { 5, 2400, 3605, 7205, 9600 }) ReadAt(Chip("1"), t);
            Process();
            Assert.Equal(TimingConstants.EVENTSPECIFIC_DNF, Runner("1").Status);
            ReadAt(Chip("1"), 6000);
            Process();

            Assert.Equal([1, 3, 5], For("1").Where(r => r.Finish).Select(r => r.Occurrence));
            Assert.Equal(TimingConstants.EVENTSPECIFIC_STARTED, Runner("1").Status);
            AssertSameWhenRecalculated();
        }

        [Theory]
        [InlineData(DISTANCE)]
        [InlineData(TIME)]
        [InlineData(BACKYARD)]
        public void Dns_for_someone_already_scored_replaces_their_results(int type)
        {
            SetupEvent(type, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            AddRunner(d, "2", first: "Other");
            foreach (int t in new[] { 5, 1800 }) { ReadAt(Chip("1"), t); ReadAt(Chip("2"), t + 1); }
            if (TIME == type) ReadAt(Chip("1"), 3600);
            Process();
            ChipRead dns = ReadAt(Chip("1"), 5000);
            dns.Status = TimingConstants.CHIPREAD_STATUS_DNS;
            Db.SetChipReadStatus(dns);
            Process();

            TimeResult result = Assert.Single(For("1"));
            Assert.True(result.IsDns());
            Assert.Equal("DNS", result.Time);
            Assert.Equal(1, For("2").Last(r => r.Finish).Place);
            Assert.Equal(TimingConstants.EVENTSPECIFIC_DNS, Runner("1").Status);
        }

        [Fact]
        public void A_corrected_crossing_is_remembered_by_the_next_pass()
        {
            SetupEvent();
            int a = Location("A", 3), b = Location("B");
            var d = AddRaceDistance(configure: x => { x.DistanceValue = 20; x.DistanceUnit = Distances.MILES; });
            AddSegment(a, 1, 3, "A1");
            AddSegment(b, 1, 5, "B1");
            AddSegment(a, 2, 8, "A2");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 2000, b);
            ReadAt(Chip("1"), 3000, a);             // the first time past A was missed
            Process();
            ReadAt(Chip("1"), 4500, a);
            Process();

            Assert.Equal([2, 3], For("1").Where(r => r.LocationId == a).Select(r => r.Occurrence));
            AssertSameWhenRecalculated();
        }

        // 2025 and 2026 Millersylvania: the 60k lap's segment was saved in miles, which sorted it after 95k, so the
        // 12th lap was counted as the 13th and every lap after it was off by one.
        [Fact]
        public void A_segment_in_a_different_unit_does_not_skip_a_lap()
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishIgnoreWithin = 600; e.FinishMaxOccurrences = 5; });
            var d = AddRaceDistance("Laps", x => { x.FinishOccurrence = 5; x.DistanceValue = 25; x.DistanceUnit = Distances.KILOMETERS; });
            AddSegment(TimingConstants.LOCATION_FINISH, 1, 5, "5k", Distances.KILOMETERS);
            AddSegment(TimingConstants.LOCATION_FINISH, 2, 10, "10k", Distances.MILES);
            AddSegment(TimingConstants.LOCATION_FINISH, 3, 15, "15k", Distances.KILOMETERS);
            AddSegment(TimingConstants.LOCATION_FINISH, 4, 20, "20k", Distances.KILOMETERS);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            Process();
            foreach (int t in new[] { 1800, 3600, 5400, 7200 })
            {
                ReadAt(Chip("1"), t);
                Process();
            }

            Dictionary<int, string> names = Db.GetSegments(TheEvent.Identifier).ToDictionary(s => s.Identifier, s => s.Name);
            Assert.Equal(["5k", "10k", "15k", "20k"], For("1").Where(r => names.ContainsKey(r.SegmentId)).Select(r => names[r.SegmentId]));
            AssertSameWhenRecalculated();
        }

        [Fact]
        public void Backyard_location_reads_do_not_overwrite_each_other()
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = true);
            int aid = Location("Aid");
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 800, aid);
            ReadAt(Chip("1"), 1600, aid);
            Process();
            ReadAt(Chip("1"), 2200, aid);
            Process();

            Assert.Equal([1, 2, 3], For("1").Where(r => r.LocationId == aid).Select(r => r.Occurrence));
            AssertSameWhenRecalculated();
        }

        [Fact]
        public void Unknown_bibs_keep_their_crossing_number_on_the_next_pass()
        {
            SetupEvent(DISTANCE, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 3; });
            AddRaceDistance();
            NobodysChip("X");
            ReadAt("X", 5);
            Process();
            ReadAt("X", 2000);
            Process();

            Assert.Equal([0, 1], Results().OrderBy(r => r.SystemTime).Select(r => r.Occurrence));
        }

        [Fact]
        public void Backyard_start_mat_reads_outside_the_window_are_not_results()
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = false);
            var d = Day();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5, TimingConstants.LOCATION_START);
            ChipRead stray = ReadAt(Chip("1"), 1000, TimingConstants.LOCATION_START);
            NobodysChip("X");
            ChipRead unknown = ReadAt("X", 1000, TimingConstants.LOCATION_START);
            ReadAt(Chip("1"), 2400);

            Process();

            Assert.Equal([0, 1], For("1").Select(r => r.Occurrence));
            Assert.Equal(TimingConstants.CHIPREAD_STATUS_UNUSEDSTART, ReadById(stray.ReadId).Status);
            Assert.Equal(TimingConstants.CHIPREAD_STATUS_UNUSEDSTART, ReadById(unknown.ReadId).Status);
        }

        // ---- Splits ----

        [Fact]
        public void A_dnf_keeps_the_split_where_they_dropped()
        {
            SetupEvent();
            int a = Location("A");
            var d = AddRaceDistance();
            AddSegment(a, 1, 2, "A1");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1000, a);
            ManualAt("1", 1500, TimingConstants.CHIPREAD_STATUS_DNF, a);

            Process();

            Assert.Equal([false, true], For("1").Select(r => r.IsDnf()));
            Assert.All(For("1"), r => Assert.Equal(a, r.LocationId));
            Assert.Equal("0:16:40.000", For("1")[0].Time);
        }

        [Fact]
        public void Segments_in_different_units_are_ordered_by_how_far_they_are()
        {
            SetupEvent();
            int a = Location("A", 2), b = Location("B");
            var d = AddRaceDistance(configure: x => { x.DistanceValue = 13.1; x.DistanceUnit = Distances.MILES; });
            AddSegment(a, 1, 2, "A1 2mi");
            AddSegment(b, 1, 10, "B 10km", Distances.KILOMETERS);
            AddSegment(a, 2, 8, "A2 8mi");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 3000, b);
            ReadAt(Chip("1"), 4000, a);

            Process();

            Assert.Equal(["B 10km", "A2 8mi"], For("1").Select(r => r.SegmentName.Trim()));
        }

        // ---- Backyard interval ----

        [Theory]
        [InlineData(1800, 0)]
        [InlineData(0, 1800)]
        public void Backyard_uses_the_interval_when_there_is_more_than_one_distance(int one, int two)
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = true);
            var d = AddRaceDistance("A", x => x.StartOffsetSeconds = one);
            AddRaceDistance("B", x => x.StartOffsetSeconds = two);
            AddRunner(d, "1");
            foreach (int t in new[] { 5, 1500, 1805, 3300 }) ReadAt(Chip("1"), t);

            Process();

            Assert.Equal([1, 3], For("1").Where(r => r.Finish).Select(r => r.Occurrence));
        }

        // ---- Age groups ----

        [Theory]
        [InlineData(DISTANCE)]
        [InlineData(TIME)]
        public void Linked_runners_are_in_the_main_distances_age_group(int type)
        {
            SetupEvent(type, e => e.CommonAgeGroups = false);
            var main = Day("Main");
            var linked = AddRaceDistance("Linked", x => x.LinkedDistance = main.Identifier);
            foreach (Distance d in new[] { main, linked }) Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, d.Identifier, 0, 99));
            List<AgeGroup> groups = Db.GetAgeGroups(TheEvent.Identifier);
            foreach ((Distance d, string bib) in new[] { (main, "1"), (linked, "2") })
            {
                // Each with their own distance's age group, as they were saved before.
                Participant p = AddRunner(d, bib, first: $"R{bib}", gender: "Woman");
                p.EventSpecific.AgeGroupId = groups.Single(g => g.DistanceId == d.Identifier).GroupId;
                Db.UpdateParticipant(p);
                ReadAt(Chip(bib), bib == "1" ? 1500 : 1600);
            }

            Process();

            Assert.Equal([1, 2], Results().Where(r => r.Finish).OrderBy(r => r.Bib).Select(r => r.AgePlace));
        }

        // ---- Manual entries ----

        [Fact]
        public void Manual_entries_at_the_same_time_in_different_places_are_all_kept()
        {
            SetupEvent();
            int a = Location("A"), b = Location("B");
            var d = AddRaceDistance();
            AddRunner(d, "1");
            foreach (int location in new[] { TimingConstants.LOCATION_FINISH, a, b, a }) ManualAt("1", 1500, TimingConstants.CHIPREAD_STATUS_NONE, location);

            List<ChipRead> reads = Db.GetChipReads(TheEvent.Identifier);
            Assert.Equal(new[] { TimingConstants.LOCATION_FINISH, a, b }.Order(), reads.Select(r => r.LocationId).Order());
            Assert.Single(reads.Select(r => r.Time).Distinct());
        }

        // ---- Uploads ----

        [Fact]
        public void A_result_is_uploaded_again_when_only_its_other_places_change()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            foreach ((string bib, string gender) in new[] { ("1", "Man"), ("2", "Woman"), ("3", "Woman") })
            {
                AddRunner(d, bib, first: "R" + bib, gender: gender);
                ReadAt(Chip(bib), 5);
            }
            // After one lap: 1 (man), 3 (woman), 2 (woman).
            ReadAt(Chip("1"), 1500);
            ReadAt(Chip("3"), 1550);
            ReadAt(Chip("2"), 1600);
            Process();
            List<TimeResult> all = Results();
            all.ForEach(r => r.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(all);

            // Now 2 (woman), 3 (woman), 1 (man): 3 is still second, but is the second woman instead of the first.
            ReadAt(Chip("2"), 3000);
            ReadAt(Chip("3"), 3100);
            Process();

            List<TimeResult> three = LapsFor("3");
            Assert.All(three, r => Assert.Equal((2, 2), (r.Place, r.GenderPlace)));
            Assert.All(three, r => Assert.False(r.IsUploaded()));
        }

        // ---- Awards and printouts ----

        private static readonly AwardOptions OneWinner = new() { PrintOverall = true, NumOverall = 1, NumAgeGroups = 1, NumCustom = 1 };

        private List<string> Winners() => [.. PrintableResults.Awards(Results(), TheEvent, [], OneWinner, []).Results
            .SelectMany(d => d.Value).Where(g => g.Key == "Women").SelectMany(g => g.Value).Select(r => r.First)];

        private List<string> Printed() => [.. PrintableResults.Overall(Results(), TheEvent, []).Results.Values.SelectMany(v => v).Select(r => r.First)];

        [Theory]
        [InlineData(DISTANCE, true)]
        [InlineData(TIME, true)]
        [InlineData(BACKYARD, true)]
        [InlineData(DISTANCE, false)]
        [InlineData(TIME, false)]
        [InlineData(BACKYARD, false)]
        public void People_without_a_place_win_nothing_and_are_not_printed(int type, bool dns)
        {
            SetupEvent(type, e => e.CommonStartFinish = true);
            var d = Day();
            Participant winner = AddRunner(d, "1", first: "Winner", gender: "Woman");
            Participant other = AddRunner(d, "2", first: "Other", gender: "Woman");
            int ageGroup = Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, d.Identifier, 0, 99));
            foreach (Participant runner in new[] { winner, other })
            {
                runner.EventSpecific.AgeGroupId = ageGroup;
                Db.UpdateParticipant(runner);
            }
            ReadAt(Chip("1"), 1500);
            if (dns)
            {
                ManualAt("2", -60, TimingConstants.CHIPREAD_STATUS_DNS);
            }
            else
            {
                other.EventSpecific.Removed = "removed_removed";
                Db.UpdateParticipant(other);
                ReadAt(Chip("2"), 1400);
            }

            Process();

            Assert.Equal(["Winner"], Winners());
            Assert.Equal(["Winner"], Printed());
            Assert.Equal(["Winner"], PrintableResults.ByGender(Results(), TheEvent, []).Results.Values.SelectMany(g => g.Values).SelectMany(v => v).Select(r => r.First));
            Assert.Equal(["Winner"], PrintableResults.ByAgeGroup(Results(), TheEvent, []).Results.Values.SelectMany(g => g.Values).SelectMany(v => v).Select(r => r.First));
        }

        [Fact]
        public void Backyard_awards_and_printouts_use_the_last_loop_completed()
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1", first: "Winner", gender: "Woman");
            AddRunner(d, "2", first: "Second", gender: "Woman");
            AddRunner(d, "3", first: "NoLoops", gender: "Woman");
            foreach (int hour in new[] { 0, 1, 2 }) { ReadAt(Chip("1"), hour * 3600 + 5); ReadAt(Chip("1"), hour * 3600 + 2400); }
            ReadAt(Chip("2"), 5);
            ReadAt(Chip("2"), 2500);
            ReadAt(Chip("3"), 5);
            ManualAt("2", 3000, TimingConstants.CHIPREAD_STATUS_DNF);
            ManualAt("3", 3000, TimingConstants.CHIPREAD_STATUS_DNF);

            Process();

            Assert.Equal(["Winner"], Winners());
            (Dictionary<string, List<TimeResult>> results, Dictionary<string, List<TimeResult>> dnf) = PrintableResults.Overall(Results(), TheEvent, []);
            Assert.Equal([("Winner", 5), ("Second", 1)], results.Values.SelectMany(v => v).Select(r => (r.First, r.Occurrence)));
            Assert.Equal(["NoLoops"], dnf.Values.SelectMany(v => v).Select(r => r.First));
        }

        // ---- Ties ----

        private void Seed(int type, RankingType ranking, params (string Bib, double Start, double Finish)[] runners)
        {
            SetupEvent(type, e => { e.CommonStartFinish = true; e.StartWindow = 300; e.FinishIgnoreWithin = 60; e.RankedBy = ranking; });
            var d = Day();
            foreach ((string bib, double start, double finish) in runners)
            {
                AddRunner(d, bib, first: "R" + bib, gender: "Woman", division: "Open");
                ReadAt(Chip(bib), start);
                ReadAt(Chip(bib), finish);
            }
            Process();
        }

        private int[] PlacesOf(Func<TimeResult, int> place) => [.. Results().Where(r => r.Finish).OrderBy(r => int.Parse(r.Bib)).Select(place)];

        [Theory]
        [InlineData(DISTANCE, RankingType.Clock)]
        [InlineData(TIME, RankingType.Clock)]
        [InlineData(BACKYARD, RankingType.Clock)]
        [InlineData(DISTANCE, RankingType.Chip)]
        [InlineData(TIME, RankingType.Chip)]
        [InlineData(BACKYARD, RankingType.Chip)]
        public void Identical_times_share_a_place(int type, RankingType ranking)
        {
            Seed(type, ranking, ("1", 5, 1500), ("2", 5, 1500), ("3", 5, 1600), ("4", 5, 1600.0015));

            // A millisecond apart, which isn't a tie.
            Assert.Equal([0, 1], Results().Where(r => r.Finish && r.Bib is "3" or "4" && r.Finish).OrderBy(r => r.Bib).Select(r => r.Milliseconds));
            int[] expected = [1, 1, 3, 4];
            Assert.Equal(expected, PlacesOf(r => r.Place));
            Assert.Equal(expected, PlacesOf(r => r.GenderPlace));
            Assert.Equal(expected, PlacesOf(r => r.DivisionPlace));
        }

        // ---- Gender ----

        [Theory]
        [InlineData(DISTANCE, RankingType.Clock)]
        [InlineData(DISTANCE, RankingType.Chip)]
        [InlineData(DISTANCE, RankingType.Mixed)]
        [InlineData(TIME, RankingType.Clock)]
        [InlineData(TIME, RankingType.Chip)]
        [InlineData(BACKYARD, RankingType.Clock)]
        [InlineData(BACKYARD, RankingType.Chip)]
        public void Not_specified_takes_an_overall_place_but_no_gender_or_age_group_place(int type, RankingType ranking)
        {
            SetupEvent(type, e => { e.CommonStartFinish = true; e.StartWindow = 300; e.FinishIgnoreWithin = 60; e.RankedBy = ranking; });
            var d = Day();
            int ageGroup = Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, d.Identifier, 0, 99));
            string[] genders = ["Not Specified", "Woman", "", "Non-Binary", "ns", "Woman"];
            for (int i = 0; i < genders.Length; i++)
            {
                string bib = $"{i + 1}";
                Participant runner = AddRunner(d, bib, first: "R" + bib, gender: genders[i]);
                runner.EventSpecific.AgeGroupId = ageGroup;
                Db.UpdateParticipant(runner);
                ReadAt(Chip(bib), 5);
                ReadAt(Chip(bib), 1500 + (i * 10));
            }

            Process();

            Assert.Equal([1, 2, 3, 4, 5, 6], PlacesOf(r => r.Place));
            Assert.Equal([-1, 1, -1, 1, -1, 2], PlacesOf(r => r.GenderPlace));
            Assert.Equal([-1, 1, -1, 1, -1, 2], PlacesOf(r => r.AgePlace));
            // Without a gender place there's no gender award, not even one without a name.
            List<string> awarded = [.. PrintableResults.Awards(Results(), TheEvent, [], OneWinner, []).Results
                .SelectMany(d => d.Value).SelectMany(g => g.Value).Select(r => r.First).Distinct().Order()];
            Assert.Equal(["R2", "R4"], awarded.Where(name => name != "R6"));
        }

        [Fact]
        public void Only_the_time_they_are_ranked_by_has_to_be_identical()
        {
            Seed(DISTANCE, RankingType.Clock, ("1", 5, 1500), ("2", 60, 1500), ("3", 100, 1600));
            Assert.Equal([1, 1, 3], PlacesOf(r => r.Place));
        }

        [Fact]
        public void Three_way_ties_skip_two_places()
        {
            Seed(DISTANCE, RankingType.Clock, ("1", 5, 1400), ("2", 5, 1500), ("3", 5, 1500), ("4", 5, 1500), ("5", 5, 1600));
            Assert.Equal([1, 2, 2, 2, 5], PlacesOf(r => r.Place));
        }

        [Fact]
        public void Mixed_ties_for_third_by_clock_are_both_in_the_top_three()
        {
            // 3 and 4 tie by clock. 5 and 6 tie by chip, ahead of 7 who finished before them.
            Seed(DISTANCE, RankingType.Mixed, ("1", 1, 1400), ("2", 1, 1450), ("3", 1, 1500), ("4", 50, 1500),
                ("5", 101, 1701), ("6", 111, 1711), ("7", 1, 1690));
            Assert.Equal([1, 2, 3, 3, 5, 5, 7], PlacesOf(r => r.Place));
        }

        [Fact]
        public void Different_laps_are_never_a_tie()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1", first: "One");
            AddRunner(d, "2", first: "Two");
            ReadAt(Chip("1"), 1800);
            ReadAt(Chip("1"), 3600);
            ReadAt(Chip("2"), 3600);

            Process();

            Assert.Equal((1, 2), (LapsFor("1").Last().Place, LapsFor("2").Last().Place));
        }

        [Fact]
        public void Different_rank_priorities_are_never_a_tie()
        {
            SetupEvent();
            var main = AddRaceDistance("Main");
            var linked = AddRaceDistance("Linked", x => { x.LinkedDistance = main.Identifier; x.Ranking = 1; });
            AddRunner(main, "1", first: "One");
            AddRunner(linked, "2", first: "Two");
            ReadAt(Chip("1"), 1500);
            ReadAt(Chip("2"), 1500);

            Process();

            Assert.Equal((1, 2), (FinishFor("1").Place, FinishFor("2").Place));
        }

        [Fact]
        public void Ties_are_not_uploaded_again_by_every_pass()
        {
            Seed(DISTANCE, RankingType.Clock, ("1", 5, 1500), ("2", 5, 1500));
            List<TimeResult> all = Results();
            all.ForEach(r => r.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(all);
            AddRunner(Db.GetDistances(TheEvent.Identifier)[0], "3", first: "R3");
            ReadAt(Chip("3"), 1700);

            Process();

            Assert.All(Results().Where(r => r.Bib != "3"), r => Assert.True(r.IsUploaded()));
        }

        [Fact]
        public void Everyone_tied_for_the_last_award_wins_it()
        {
            Seed(DISTANCE, RankingType.Clock, ("1", 5, 1500), ("2", 5, 1500), ("3", 5, 1600), ("4", 5, 1600), ("5", 5, 1700));
            Assert.Equal(["R1", "R2"], Winners().Order());

            AwardOptions ages = new() { PrintAgeGroups = true, PrintCustom = true, NumOverall = 0, NumAgeGroups = 3, NumCustom = 3 };
            AgeGroup group = new(TheEvent.Identifier, -1, 0, 99, "Everyone");
            Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, -1, 0, 99));
            int id = Db.GetAgeGroups(TheEvent.Identifier)[0].GroupId;
            foreach (Participant p in Db.GetParticipants(TheEvent.Identifier)) { p.EventSpecific.AgeGroupId = id; p.EventSpecific.AgeGroupName = "All"; Db.UpdateParticipant(p); }
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            Process();
            var winners = PrintableResults.Awards(Results(), TheEvent, [], ages, [group]).Results["Race"];
            Assert.Equal(["R1", "R2", "R3", "R4"], winners["Women All"].Select(r => r.First).Order());
            Assert.Equal(["R1", "R2", "R3", "R4"], winners["Women Everyone"].Select(r => r.First).Order());
        }

        // ---- What has to be scored again ----

        private bool Needed() => Chronokeep.Timing.Rescore.Needed(TheEvent, Db, BuildDictionary());

        [Fact]
        public void Reads_in_order_do_not_score_everything_again()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            AddRunner(d, "2", first: "Other");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 1800);
            Process();

            ReadAt(Chip("2"), 900);                 // before someone else's, not before their own
            Assert.False(Needed());
            ReadAt(Chip("1"), -100);                // before the start
            Assert.False(Needed());
            ReadAt(Chip("1"), 3600);
            Assert.False(Needed());
            ReadAt(Chip("1"), 900);
            Assert.True(Needed());
        }

        [Theory]
        [InlineData(DISTANCE)]
        [InlineData(TIME)]
        [InlineData(BACKYARD)]
        public void Dnf_and_dns_entries_do_not_score_everything_again_forever(int type)
        {
            SetupEvent(type, e => e.CommonStartFinish = true);
            var d = Day();
            foreach (string bib in new[] { "1", "2", "3" }) { AddRunner(d, bib, first: "R" + bib); ReadAt(Chip(bib), 5); ReadAt(Chip(bib), 1800); }
            ManualAt("1", 2000, TimingConstants.CHIPREAD_STATUS_DNF);
            ManualAt("2", 2, TimingConstants.CHIPREAD_STATUS_DNF);      // before their start read
            ManualAt("3", 2000, TimingConstants.CHIPREAD_STATUS_DNS);
            Process();

            Assert.False(Needed());
        }

        [Fact]
        public void Dnf_that_arrives_after_the_finish_was_scored()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1500);
            Process();
            ChipRead dnf = ReadAt(Chip("1"), 2000);
            dnf.Status = TimingConstants.CHIPREAD_STATUS_DNF;
            Db.SetChipReadStatus(dnf);
            Process();

            TimeResult result = Assert.Single(For("1"));
            Assert.Equal(("DNF", -1), (result.Time, result.Place));
        }

        [Theory]
        [InlineData(DISTANCE, TimingConstants.CHIPREAD_STATUS_DNS, TimingConstants.EVENTSPECIFIC_DNS)]
        [InlineData(TIME, TimingConstants.CHIPREAD_STATUS_DNS, TimingConstants.EVENTSPECIFIC_DNS)]
        [InlineData(BACKYARD, TimingConstants.CHIPREAD_STATUS_DNS, TimingConstants.EVENTSPECIFIC_DNS)]
        [InlineData(DISTANCE, TimingConstants.CHIPREAD_STATUS_DNF, TimingConstants.EVENTSPECIFIC_DNF)]
        [InlineData(TIME, TimingConstants.CHIPREAD_STATUS_DNF, TimingConstants.EVENTSPECIFIC_FINISHED)]
        [InlineData(BACKYARD, TimingConstants.CHIPREAD_STATUS_DNF, TimingConstants.EVENTSPECIFIC_DNF)]
        public void Dnf_and_dns_entries_do_not_wait_for_another_read(int type, int entry, int status)
        {
            SetupEvent(type, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            ManualAt("1", 100, entry);

            Process();

            Assert.Equal(status, Runner("1").Status);
            Assert.False(Chronokeep.Timing.Rescore.Unscored(TheEvent, Db, BuildDictionary()));
        }

        [Fact]
        public void Completing_every_loop_is_not_unscored_forever()
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = true);
            var d = AddRaceDistance(configure: x => x.EndSeconds = 3600);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 2400);
            ManualAt("1", 3000, TimingConstants.CHIPREAD_STATUS_DNF);

            Process();

            Assert.False(Chronokeep.Timing.Rescore.Unscored(TheEvent, Db, BuildDictionary()));
        }

        [Fact]
        public void Reads_after_an_automatic_dnf_are_not_results()
        {
            SetupEvent(BACKYARD, e => e.CommonStartFinish = true);
            int aid = Location("Aid");
            var d = Day();
            AddRunner(d, "1");
            foreach (int t in new[] { 5, 2400, 3605, 7205 }) ReadAt(Chip("1"), t);
            ChipRead after = ReadAt(Chip("1"), 9000, aid);

            Process();

            Assert.Equal(TimingConstants.CHIPREAD_STATUS_OVERMAX, ReadById(after.ReadId).Status);
            Assert.DoesNotContain(For("1"), r => r.LocationId == aid);
        }

        [Fact]
        public void Dns_does_not_have_a_lap_time()
        {
            SetupEvent(TIME, e => e.CommonStartFinish = true);
            var d = Day();
            AddRunner(d, "1");
            AddRunner(d, "2", first: "Other");
            ManualAt("1", 5, TimingConstants.CHIPREAD_STATUS_DNS);
            ReadAt(Chip("2"), 1500);

            Process();

            Assert.Equal("", FinishFor("1").LapTime);
        }

        // ---- Upload times ----

        [Fact]
        public void Upload_start_times()
        {
            DateTime start = new(2026, 6, 15, 8, 0, 0, DateTimeKind.Local);
            Distance main = new("Main", 1) { Identifier = 1, StartOffsetSeconds = 300 };
            Distance late = new("Late", 1) { Identifier = 2, LinkedDistance = 1, Type = TimingConstants.DISTANCE_TYPE_LATE, StartOffsetSeconds = 900 };
            Distance early = new("Early", 1) { Identifier = 3, LinkedDistance = 1, Type = TimingConstants.DISTANCE_TYPE_EARLY, StartOffsetSeconds = -3600 };

            var times = Chronokeep.Timing.API.ApiController.GetStartTimes(new Event { EventType = DISTANCE }, [main, late, early], start);
            Assert.Equal((start.AddMinutes(5), start.AddMinutes(5), start.AddHours(-1)), (times["Main"], times["Late"], times["Early"]));

            Distance loop = new("Loop", 1) { Identifier = 4, StartOffsetSeconds = 3600 };
            Assert.Equal(start, Chronokeep.Timing.API.ApiController.GetStartTimes(new Event { EventType = BACKYARD }, [loop], start)["Loop"]);
        }
    }

    public class RaceClockTests
    {
        private static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        // Clocks go back at 2:00 on November 1st and forward at 2:00 on March 8th.
        private static readonly DateTime FallStart = new(2026, 10, 31, 18, 0, 0);
        private static readonly DateTime SpringStart = new(2026, 3, 7, 18, 0, 0);

        private static DateTime Utc(int month, int day, int hour) => new(2026, month, day, hour, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void A_race_through_the_night_the_clocks_go_back_does_not_lose_an_hour()
        {
            DateTime before = Chronokeep.Helpers.RaceClock.ToLocal(Utc(11, 1, 8), FallStart, Pacific);
            DateTime after = Chronokeep.Helpers.RaceClock.ToLocal(Utc(11, 1, 10), FallStart, Pacific);
            Assert.Equal((new DateTime(2026, 11, 1, 1, 0, 0), new DateTime(2026, 11, 1, 3, 0, 0)), (before, after));
        }

        [Fact]
        public void A_race_through_the_night_the_clocks_go_forward_does_not_gain_an_hour()
        {
            DateTime before = Chronokeep.Helpers.RaceClock.ToLocal(Utc(3, 8, 9), SpringStart, Pacific);
            DateTime after = Chronokeep.Helpers.RaceClock.ToLocal(Utc(3, 8, 11), SpringStart, Pacific);
            Assert.Equal((new DateTime(2026, 3, 8, 1, 0, 0), new DateTime(2026, 3, 8, 3, 0, 0)), (before, after));
        }

        [Theory]
        [InlineData(11, 1, 8)]
        [InlineData(11, 1, 9)]
        [InlineData(11, 1, 10)]
        [InlineData(11, 2, 20)]
        public void Goes_back_to_the_same_utc_time(int month, int day, int hour)
        {
            DateTime utc = Utc(month, day, hour);
            DateTime local = Chronokeep.Helpers.RaceClock.ToLocal(utc, FallStart, Pacific);
            Assert.Equal(utc, Chronokeep.Helpers.RaceClock.ToUtc(local, FallStart, Pacific));
        }

        [Fact]
        public void Is_the_computers_time_before_the_race_starts()
        {
            Assert.Equal(new DateTime(2026, 11, 1, 2, 0, 0), Chronokeep.Helpers.RaceClock.ToLocal(Utc(11, 1, 10), null, Pacific));
        }

        [Fact]
        public void Is_the_computers_time_for_a_race_at_another_time_of_year()
        {
            Assert.Equal(new DateTime(2026, 12, 1, 2, 0, 0), Chronokeep.Helpers.RaceClock.ToLocal(Utc(12, 1, 10), new DateTime(2026, 6, 15, 8, 0, 0), Pacific));
        }

        [Fact]
        public void Is_the_computers_time_for_a_race_without_a_clock_change()
        {
            Assert.Equal(new DateTime(2026, 6, 15, 9, 0, 0), Chronokeep.Helpers.RaceClock.ToLocal(Utc(6, 15, 16), new DateTime(2026, 6, 15, 8, 0, 0), Pacific));
        }
    }
}
