using Chronokeep.Agents;
using Chronokeep.Objects;
using Constant = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>The problems agents are told about.</summary>
    public class ResultChecksTests : AgentTestBase
    {
        private Distance FiveK(params (string Bib, double Finish)[] runners)
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            foreach ((string bib, double finish) in runners)
            {
                AddRunner(d, bib);
                Run(bib, finish);
            }
            return d;
        }

        [Fact]
        public void A_clean_race_has_no_problems()
        {
            FiveK(("1", 1500), ("2", 1600), ("3", 1700));
            ProcessDistance();

            Assert.Empty(Problems());
        }

        [Fact]
        public void A_start_without_a_finish_is_found()
        {
            Distance d = FiveK(("1", 1500));
            AddRunner(d, "2");
            ReadAt(Chip("2"), 10, Constant.LOCATION_START);
            ProcessDistance();

            Problem problem = Problem("no_finish");

            Assert.Equal(["2"], problem.Bibs);
            Assert.Equal(Severity.Error, problem.Severity);
            Assert.Contains("last timed at Start at 08:00:10", problem.Message);
        }

        [Fact]
        public void People_never_read_are_one_problem_and_not_an_error()
        {
            Distance d = FiveK(("1", 1500));
            AddRunner(d, "2");
            AddRunner(d, "3");
            ProcessDistance();

            Problem problem = Problem("never_read");

            Assert.Equal(["2", "3"], problem.Bibs.Order());
            Assert.Equal(Severity.Info, problem.Severity);
        }

        [Fact]
        public void Someone_with_reads_but_no_result_is_found()
        {
            Distance d = FiveK(("1", 1500));
            AddRunner(d, "2");
            ChipRead read = ReadAt(Chip("2"), 1600);
            ProcessDistance();
            read.Status = Constant.CHIPREAD_STATUS_IGNORE;
            Db.SetChipReadStatus(read);
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            ProcessDistance();

            Problem problem = Problem("reads_without_result");

            Assert.Equal(["2"], problem.Bibs);
            Assert.Equal([read.ReadId], problem.Reads);
        }

        [Fact]
        public void An_unknown_chip_is_found_unless_it_is_on_the_ignore_list()
        {
            FiveK(("1", 1500));
            ReadAt("MYSTERY", 1550);
            ReadAt("IGNORED", 1560);
            Db.AddBibChipAssociation(-1, [new BibChipAssociation { EventId = -1, Bib = "-1", Chip = "IGNORED" }]);
            ProcessDistance();

            Problem problem = Problem("unknown_chip");

            Assert.Equal("MYSTERY", problem.Chip);
            Assert.Equal(Severity.Warning, problem.Severity);
        }

        [Fact]
        public void A_chip_for_a_bib_nobody_has_is_found()
        {
            FiveK(("1", 1500));
            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "77", Chip = "C77" }]);
            ReadAt("C77", 1550);
            ProcessDistance();

            Assert.Equal(["77"], Problem("bib_without_person").Bibs);
        }

        [Fact]
        public void Two_people_with_one_bib_are_found()
        {
            Distance d = FiveK(("1", 1500));
            AddParticipant(TheEvent.Identifier, d, "1", "Someone", "Else");
            ProcessDistance();

            Problem problem = Problem("duplicate_bib");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Contains("Someone Else", problem.Message);
        }

        [Fact]
        public void Someone_entered_twice_is_found_without_saying_their_birthdate()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            Distance other = AddRaceDistance("10K");
            Participant first = NewParticipant(TheEvent.Identifier, d, "1", "Pat", "Twice", "03/04/1985");
            Db.AddParticipant(first);
            Participant second = new("Pat", "Twice", "9 Other St", "Elsewhere", "OR", "97000", "03/04/1985",
                new EventSpecific(TheEvent.Identifier, other.Identifier, other.Name, "2", 0, "", "", "", false, false, "M", ""),
                "", "", "", "", "USA", "", "F", "", "");
            Db.AddParticipant(second);

            Problem problem = Problem("entered_twice");

            Assert.Equal(["1", "2"], problem.Bibs.Order());
            Assert.DoesNotContain("1985", problem.Message);
        }

        [Fact]
        public void A_missed_split_is_found_for_one_person()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            int mile = AddLocation("Mile 1");
            AddSegment(d, mile, "Mile 1", 1);
            foreach (string bib in new[] { "1", "2", "3" })
            {
                AddRunner(d, bib);
                Run(bib, 1500);
                if (bib != "2") ReadAt(Chip(bib), 500, mile);
            }
            ProcessDistance();

            Problem problem = Problem("missed_split");

            Assert.Equal(["2"], problem.Bibs);
            Assert.Contains("Mile 1", problem.Message);
        }

        [Fact]
        public void A_split_many_people_missed_is_one_problem_about_the_reader()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            int mile = AddLocation("Mile 1");
            AddSegment(d, mile, "Mile 1", 1);
            for (int bib = 1; bib <= 10; bib++)
            {
                AddRunner(d, bib.ToString());
                Run(bib.ToString(), 1500 + bib);
                if (bib <= 4) ReadAt(Chip(bib.ToString()), 500, mile);
            }
            ProcessDistance();

            Assert.Equal(6, Problem("split_missed_by_many").Bibs.Count);
            Assert.Empty(Problems("missed_split"));
        }

        [Fact]
        public void Splits_out_of_order_are_found()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            int one = AddLocation("Mile 1"), two = AddLocation("Mile 2");
            AddSegment(d, one, "Mile 1", 1);
            AddSegment(d, two, "Mile 2", 2);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1000, one);
            ReadAt(Chip("1"), 600, two);
            Run("1", 1500);
            ProcessDistance();

            Problem problem = Problem("out_of_order");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Equal(2, problem.Reads.Count);
        }

        [Fact]
        public void An_impossible_time_is_found_with_the_later_read_that_may_be_the_real_finish()
        {
            FiveK(("1", 300), ("2", 1600), ("3", 1700));
            ChipRead real = ReadAt(Chip("1"), 1650);
            ProcessDistance();

            Problem problem = Problem("too_fast");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Contains($"read {real.ReadId}", problem.Message);
        }

        [Fact]
        public void Reads_of_someone_marked_as_not_starting_are_found()
        {
            Distance d = FiveK(("1", 1500));
            AddRunner(d, "2");
            ManualAt("2", -60, Constant.CHIPREAD_STATUS_DNS);
            ReadAt(Chip("2"), 1550);
            ProcessDistance();

            Assert.Equal(["2"], Problem("read_after_dns").Bibs);
        }

        [Fact]
        public void A_finish_after_a_DNF_is_found()
        {
            Distance d = FiveK(("1", 1500));
            AddRunner(d, "2");
            ReadAt(Chip("2"), 5, Constant.LOCATION_START);
            ManualAt("2", 1000, Constant.CHIPREAD_STATUS_DNF);
            ReadAt(Chip("2"), 1550);
            ProcessDistance();

            Assert.Equal(["2"], Problem("read_after_dnf").Bibs);
            Assert.Empty(Problems("no_finish"));
        }

        [Fact]
        public void A_start_time_changed_without_scoring_again_is_found()
        {
            FiveK(("1", 1500), ("2", 1600));
            ProcessDistance();
            TheEvent.StartSeconds -= 60;
            Db.UpdateEvent(TheEvent);

            Assert.Equal(["1", "2"], Problem("time_does_not_match_start").Bibs.Order());
        }

        [Fact]
        public void Reads_waiting_to_be_scored_and_no_start_time_are_found()
        {
            SetupEvent(configure: e => e.StartSeconds = -1);
            AddRunner(AddRaceDistance(), "1");
            ReadAt(Chip("1"), 1500);

            Assert.Single(Problem("reads_not_scored").Reads);
            Problem("no_start_time");
        }

        [Fact]
        public void A_finish_nobody_can_reach_is_found()
        {
            SetupEvent();
            AddRaceDistance(configure: d => d.FinishOccurrence = 3);

            Assert.Contains("only allows 1", Problem("course_setup").Message);
        }

        [Fact]
        public void Laps_with_a_missed_or_extra_crossing_are_found()
        {
            SetupEvent(Constant.EVENT_TYPE_TIME, e => { e.FinishMaxOccurrences = 20; e.FinishIgnoreWithin = 60; });
            Distance d = AddRaceDistance("6 Hour", distance => distance.EndSeconds = 6 * 3600);
            AddRunner(d, "1");
            foreach (double seconds in new double[] { 600, 1200, 2400, 3000, 3100, 3700 })
            {
                ReadAt(Chip("1"), seconds);
            }
            ProcessTime();

            Assert.Contains("lap 3", Problem("long_lap").Message);
            Assert.Contains("lap 5", Problem("short_lap").Message);
        }

        [Fact]
        public void The_most_serious_problems_come_first()
        {
            Distance d = FiveK(("1", 1500));
            AddRunner(d, "2");
            AddRunner(d, "3");
            ReadAt(Chip("3"), 10, Constant.LOCATION_START);
            ReadAt("MYSTERY", 1550);
            ProcessDistance();

            Assert.Equal([Severity.Error, Severity.Warning, Severity.Info], Problems().Select(p => p.Severity).Distinct());
        }
    }
}
