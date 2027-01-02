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
        public void Results_an_older_version_gave_a_chip_without_a_bib_are_left_out()
        {
            FiveK(("1", 1500));
            ProcessDistance();
            ChipRead read = ReadAt("MYSTERY", 1550);
            read.Status = Constant.CHIPREAD_STATUS_USED;
            Db.SetChipReadStatus(read);
            Db.AddTimingResult(new TimeResult(TheEvent.Identifier, read.ReadId, Constant.TIMERESULT_DUMMYPERSON, Constant.LOCATION_FINISH, Constant.SEGMENT_FINISH, 1,
                1, 0, TimeResult.ChipToIdentifier("MYSTERY"), 1, 0, read.Time, "", Constant.TIMERESULT_STATUS_NONE, ""));

            // The time is wrong and it has no place, which would be problems for anyone else.
            Assert.Equal(["unknown_chip"], Problems().Select(p => p.Kind));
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
                new EventSpecific(TheEvent.Identifier, other.Identifier, other.Name, "2", 0, "", "", "", false, "M", ""),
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
        public void An_impossible_time_is_found_with_the_later_read_that_is_probably_the_real_finish()
        {
            FiveK(("1", 300), ("2", 1600), ("3", 1700));
            ChipRead real = ReadAt(Chip("1"), 1650);
            ProcessDistance();

            Problem problem = Problem("finished_too_soon");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Contains($"read {real.ReadId}", problem.Message);
            Assert.Contains("0:27:25, 8:", problem.Message);
        }

        [Fact]
        public void An_impossible_time_without_a_later_read_is_found()
        {
            FiveK(("1", 700), ("2", 1600), ("3", 1700));
            ProcessDistance();

            Problem problem = Problem("too_fast");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Contains("faster than anyone has ever run", problem.Message);
        }

        /// <summary>People in a 5k with one reader for the start and finish, where 1 and 2 set off after the start window.</summary>
        private Distance LateStarters(string name, double miles, bool seenAgain = true)
        {
            SetupEvent(configure: e => { e.CommonStartFinish = true; e.StartWindow = 600; e.FinishIgnoreWithin = 600; });
            Distance d = AddRaceDistance(name, distance => distance.DistanceValue = miles);
            for (int bib = 1; bib <= 14; bib++)
            {
                AddRunner(d, bib.ToString());
                if (bib <= 2)
                {
                    ReadAt(Chip(bib.ToString()), 715 + bib);
                    if (seenAgain) ReadAt(Chip(bib.ToString()), 3460 + bib);
                    continue;
                }
                ReadAt(Chip(bib.ToString()), bib);
                ReadAt(Chip(bib.ToString()), 1200 + (bib * 60));
            }
            ProcessDistance();
            return d;
        }

        [Theory]
        [InlineData("5K", 3.1)]
        [InlineData("Santa Run 5k", 0)]
        [InlineData("Fun Run", 0)]
        public void A_late_start_counted_as_a_finish_is_found_whether_or_not_the_length_is_known(string name, double miles)
        {
            LateStarters(name, miles);

            List<Problem> problems = Problems("late_start");

            Assert.Equal(["1", "2"], problems.Select(p => p.Bibs[0]));
            Assert.All(problems, p => Assert.Equal(Severity.Error, p.Severity));
            Assert.Contains("read at the finish again", problems[0].Message);
            Assert.Contains("0:45:45 after they set off", problems[0].Message);
            Assert.Equal(name != "Fun Run", problems[0].Message.Contains("/mile"));
            Assert.Equal(2, problems[0].Reads.Count);
            Assert.Empty(Problems("far_ahead"));
            Assert.Empty(Problems("too_fast"));
            Assert.Empty(Problems("no_start"));
            Problem window = Problem("start_window_too_short");
            Assert.Contains("at least 717s", window.Message);
            Assert.Contains("set off together", window.Message);
        }

        [Fact]
        public void A_late_start_never_seen_again_says_the_finish_is_missing()
        {
            LateStarters("5K", 3.1, seenAgain: false);

            Assert.All(Problems("late_start"), p => Assert.Contains("weren't read at the finish after that", p.Message));
        }

        [Fact]
        public void The_start_window_the_check_suggests_fixes_late_starts()
        {
            LateStarters("5K", 3.1);
            TheEvent.StartWindow = 717;
            Db.UpdateEvent(TheEvent);
            Db.ResetTimingResultsEvent(TheEvent.Identifier);

            ProcessDistance();

            Assert.Equal("0:45:45.000", FinishFor("1").ChipTime);
            Assert.Empty(Problems("late_start"));
        }

        [Fact]
        public void A_start_after_the_window_at_its_own_reader_is_found()
        {
            SetupEvent(configure: e => e.CommonStartFinish = false);
            Distance d = AddRaceDistance();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 90, Constant.LOCATION_START);
            ReadAt(Chip("1"), 1800);
            ProcessDistance();

            Assert.Contains("counted from the gun", Problem("late_start").Message);
        }

        [Fact]
        public void A_time_too_fast_for_someone_their_age_is_found()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            AddRunner(d, "1", birthday: "01/02/1950");
            AddRunner(d, "2", birthday: "01/02/1995", gender: "M");
            Run("1", 900);
            Run("2", 890);
            foreach (string bib in new[] { "3", "4", "5" })
            {
                AddRunner(d, bib);
                Run(bib, 1800);
            }
            ProcessDistance();

            Problem problem = Problem("too_fast_for_them");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Contains("age 76", problem.Message);
        }

        [Fact]
        public void A_leg_far_quicker_than_the_rest_of_someones_race_is_found()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            int one = AddLocation("Mile 1"), two = AddLocation("Mile 2");
            AddSegment(d, one, "Mile 1", 1);
            AddSegment(d, two, "Mile 2", 2);
            for (int i = 1; i <= 12; i++)
            {
                string bib = i.ToString();
                AddRunner(d, bib);
                ReadAt(Chip(bib), 605, one);
                ReadAt(Chip(bib), i == 1 ? 855 : 1205, two);
                Run(bib, i == 1 ? 1515 : 1865);
            }
            ProcessDistance();

            Problem problem = Problem("quick_leg");

            Assert.Equal(["1"], problem.Bibs);
            Assert.Contains("from Mile 1 to Mile 2", problem.Message);
        }

        [Fact]
        public void Someone_timed_in_a_distance_without_chips_probably_ran_another()
        {
            FiveK(("1", 1500), ("2", 2600));
            Distance dash = AddRaceDistance("Kids Dash", d => d.DistanceValue = 0);
            for (int bib = 100; bib < 110; bib++)
            {
                AddParticipant(TheEvent.Identifier, dash, bib.ToString(), "Kid", $"Number{bib}");
            }
            AddRunner(dash, "50");
            Run("50", 2000);
            ProcessDistance();

            Problem problem = Problem("wrong_distance");

            Assert.Equal(["50"], problem.Bibs);
            Assert.Contains("probably ran 5K", problem.Message);
            Problem("untimed_distance");
            Assert.Empty(Problems("never_read"));
            Assert.Empty(Problems("no_chip"));
        }

        [Fact]
        public void Family_who_started_together_are_mentioned_when_one_has_no_finish()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            foreach (string bib in new[] { "1", "2" })
            {
                AddParticipant(TheEvent.Identifier, d, bib, $"First{bib}", "Family");
                Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = bib, Chip = Chip(bib) }]);
                ReadAt(Chip(bib), 5, Constant.LOCATION_START);
            }
            ReadAt(Chip("1"), 1500);
            ProcessDistance();

            Assert.Contains("First1 Family (bib 1) started with them and finished at 08:25:00", Problem("no_finish").Message);
        }

        [Fact]
        public void A_length_that_does_not_match_its_name_is_found()
        {
            SetupEvent();
            AddRaceDistance("10K", d => d.DistanceValue = 10);

            Assert.Contains("16.09 km but its name says 10 km", Problem("length_does_not_match_name").Message);
        }

        [Theory]
        [InlineData("Santa Run 5k", 5000.0)]
        [InlineData("10 Mile", 16093.44)]
        [InlineData("3.1 miler", 4988.97)]
        [InlineData("Half Marathon", 21097.5)]
        [InlineData("Marathon", 42195.0)]
        [InlineData("Marathon Relay", null)]
        [InlineData("Kids Dash", null)]
        [InlineData("6 Hour", null)]
        public void Lengths_are_read_from_names(string name, double? meters)
        {
            if (meters == null) Assert.Null(Pace.MetersFromName(name));
            else Assert.Equal(meters.Value, Pace.MetersFromName(name)!.Value, 1);
        }

        [Fact]
        public void Paces_are_said_both_ways_and_the_record_grows_with_distance()
        {
            Assert.Equal("3:52/mile (2:24/km)", Pace.Text(5000, 721));
            Assert.Null(Pace.Text(null, 721));
            Assert.Equal(755.4, Pace.RecordSeconds(5000), 1);
            Assert.InRange(Pace.RecordSeconds(3000), 430, 450);
            Assert.True(Pace.RecordSeconds(200000) > Pace.RecordSeconds(160934.4));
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
