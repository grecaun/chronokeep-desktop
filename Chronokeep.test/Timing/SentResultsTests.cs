using Chronokeep.Objects;
using Chronokeep.Timing;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Results that go away after they were sent are taken down, even if they were waiting to be sent again.</summary>
    public class SentResultsTests : UploadTestBase
    {
        private void Ignore(ChipRead read)
        {
            ChipRead ignored = ReadById(read.ReadId);
            ignored.Status = TC.CHIPREAD_STATUS_IGNORE;
            ScoringDb.SetChipReadStatuses([ignored]);
            ScoringDb.ResetTimingResultsEvent(TheEvent.Identifier);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task An_ignored_finish_is_taken_down(bool placeChanged)
        {
            SetupLinked(TC.EVENT_TYPE_DISTANCE);
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "1");
            AddRunner(d, "2");
            ChipRead wrong = ReadAt(Chip("1"), 1500);
            Score();
            await Upload();
            Assert.Equal(["1 Finish 5K"], OnWebsite());
            // Their new place marks them to be uploaded again.
            ReadAt(Chip("2"), placeChanged ? 1400 : 1600);
            Score();

            Ignore(wrong);
            Score();
            await Upload();

            Assert.Equal(["2 Finish 5K"], OnWebsite());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task A_split_after_a_dnf_is_taken_down(bool placeChanged)
        {
            SetupLinked(TC.EVENT_TYPE_DISTANCE, e => e.CommonStartFinish = false);
            Distance d = AddRaceDistance("5K");
            int aid = ScoringDb.AddTimingLocation(new TimingLocation(TheEvent.Identifier, "Aid"));
            ScoringDb.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid, 1, 1, 1, 1, "Aid", "", ""));
            AddRunner(d, "1");
            AddRunner(d, "2");
            ReadAt(Chip("1"), 900, aid);
            Score();
            await Upload();
            ReadAt(Chip("2"), placeChanged ? 800 : 1000, aid);
            Score();

            ManualAt("1", 700, TC.CHIPREAD_STATUS_DNF);
            Score();
            await Upload();

            Assert.DoesNotContain("1 Aid 5K", OnWebsite());
            Assert.Contains("2 Aid 5K", OnWebsite());
        }

        [Fact]
        public async Task A_result_under_a_distances_old_name_is_taken_down()
        {
            SetupLinked(TC.EVENT_TYPE_DISTANCE, e => e.UploadSpecific = true);
            Distance d = AddRaceDistance("5K", x => x.Upload = true);
            AddRunner(d, "1");
            AddRunner(d, "2");
            ChipRead wrong = ReadAt(Chip("1"), 1500);
            Score();
            await Upload();
            ReadAt(Chip("2"), 1400);
            Score();

            d.Name = "Five K";
            ScoringDb.UpdateDistance(d);
            Rescore.DistancesRenamed(TheEvent, ScoringDb, [("5K", "Five K")]);
            Ignore(wrong);
            Score();
            await Upload();

            Assert.Equal(["2 Finish Five K"], OnWebsite());
        }

        [Fact]
        public async Task A_backyard_lap_that_stops_counting_is_taken_down()
        {
            SetupLinked(TC.EVENT_TYPE_BACKYARD_ULTRA, e =>
            {
                e.CommonStartFinish = true;
                e.FinishMaxOccurrences = 10;
            });
            Distance d = AddRaceDistance("Yard", x => x.StartOffsetSeconds = 3600);
            foreach (string bib in new[] { "1", "2" })
            {
                AddRunner(d, bib);
                foreach (int at in new[] { 5, 2500, 3605, 6000 }) ReadAt(Chip(bib), at);
            }
            Score();
            await Upload();
            int laps = OnWebsite().Count(x => x.StartsWith("1 "));

            ManualAt("2", 5900, TC.CHIPREAD_STATUS_DNF);
            ScoringDb.ResetTimingResultsEvent(TheEvent.Identifier);
            Score();
            await Upload();

            Assert.Equal(laps, OnWebsite().Count(x => x.StartsWith("1 ")));
            Assert.Equal(laps - 1, OnWebsite().Count(x => x.StartsWith("2 ")));
        }

        [Fact]
        public async Task A_finish_ignored_while_its_being_sent_is_taken_down()
        {
            SetupLinked(TC.EVENT_TYPE_DISTANCE);
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "1");
            AddRunner(d, "2");
            ChipRead wrong = ReadAt(Chip("1"), 1500);
            ReadAt(Chip("2"), 1600);
            Score();
            WhileUploading = () =>
            {
                Ignore(wrong);
                Score();
            };

            await Upload();
            await Upload();

            Assert.Equal(["2 Finish 5K"], OnWebsite());
        }

        [Fact]
        public async Task Results_that_only_change_are_replaced_without_clearing_the_website()
        {
            SetupLinked(TC.EVENT_TYPE_DISTANCE);
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "1");
            AddRunner(d, "2");
            ReadAt(Chip("1"), 1500);
            Score();
            await Upload();

            ReadAt(Chip("2"), 1400);
            // An earlier finish than the one already scored.
            ReadAt(Chip("1"), 1450);
            Score();
            await Upload();

            Assert.Equal(["1 Finish 5K", "2 Finish 5K"], OnWebsite());
            Assert.Equal((1450, 2), Website.Values.Where(x => Text(x, "bib") == "1").Select(x => (x.GetProperty("seconds").GetInt32(), x.GetProperty("ranking").GetInt32())).Single());
            Assert.Equal(0, Clears);
        }

        [Fact]
        public async Task The_website_is_only_cleared_once_for_something_thats_gone()
        {
            SetupLinked(TC.EVENT_TYPE_DISTANCE);
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "1");
            AddRunner(d, "2");
            ChipRead wrong = ReadAt(Chip("1"), 1500);
            ReadAt(Chip("2"), 1600);
            Score();
            await Upload();
            Ignore(wrong);

            for (int i = 0; i < 3; i++)
            {
                Score();
                await Upload();
            }

            Assert.Equal(1, Clears);
        }
    }
}
