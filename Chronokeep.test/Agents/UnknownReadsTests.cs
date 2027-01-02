using Chronokeep.Agents;
using Chronokeep.Objects;
using Constant = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>Who reads that don't lead to anyone are probably from.</summary>
    public class UnknownReadsTests : AgentTestBase
    {
        private Distance fiveK = null!, tenK = null!;
        private int mile, far;

        /// <summary>A 5K with bibs 101 to 112 and a 10K with bibs 201 to 212. Only the 10K goes past Far.</summary>
        private void Race()
        {
            SetupEvent();
            fiveK = AddRaceDistance();
            tenK = AddRaceDistance("10K", d => d.DistanceValue = 6.2);
            mile = AddLocation("Mile");
            far = AddLocation("Far");
            AddSegment(fiveK, mile, "Mile", 1);
            AddSegment(tenK, mile, "Mile", 1);
            AddSegment(tenK, far, "Far", 4);
            for (int i = 1; i <= 12; i++)
            {
                AddRunner(fiveK, $"{100 + i}");
                AddRunner(tenK, $"{200 + i}");
                Cross($"{100 + i}", 1500 + (i * 20), mile);
                Cross($"{200 + i}", 3000 + (i * 40), mile, far);
            }
        }

        private void Cross(string bib, double finish, params int[] places)
        {
            ReadAt(Chip(bib), 5, Constant.LOCATION_START);
            for (int i = 0; i < places.Length; i++)
            {
                ReadAt(Chip(bib), 500 + (i * 1400) + (finish / 20), places[i]);
            }
            ReadAt(Chip(bib), finish);
        }

        private void Assign(string bib, string chip) =>
            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = bib, Chip = chip }]);

        [Fact]
        public void A_bib_nobody_has_on_the_course_with_a_finish_is_probably_a_missing_runner()
        {
            Race();
            Assign("210A", "C210A");
            Cross("210A", 3200, mile, far);
            ProcessDistance();

            Problem problem = Problem("bib_without_person");

            Assert.Equal((Severity.Error, "210A"), (problem.Severity, Assert.Single(problem.Bibs)));
            Assert.Contains("out on the course and has what looks like a finish at 08:53:20", problem.Message);
            Assert.EndsWith("Going by when it finished and where it was read, it was probably in 10K.", problem.Message);
        }

        [Fact]
        public void A_bib_nobody_has_is_told_apart_by_what_it_was_read_doing()
        {
            Race();
            foreach (string bib in new[] { "108B", "109B", "113" })
            {
                Assign(bib, Chip(bib));
            }
            ReadAt(Chip("108B"), 600, mile);
            ReadAt(Chip("109B"), 1550);
            ReadAt(Chip("113"), -300, Constant.LOCATION_START);
            ProcessDistance();

            Dictionary<string, Problem> problems = Problems("bib_without_person").ToDictionary(p => p.Bibs[0]);

            Assert.Contains("It was out on the course, so", problems["108B"].Message);
            Assert.Contains("The read at 08:25:50 looks like a finish", problems["109B"].Message);
            Assert.EndsWith("it was probably in 5K.", problems["109B"].Message);
            Assert.Contains("wasn't read out on the course", problems["113"].Message);
            Assert.Equal(Severity.Warning, problems["113"].Severity);
        }

        [Fact]
        public void A_bib_numbered_like_a_distance_is_probably_in_it()
        {
            Race();
            Db.RemoveParticipantEntry(Runner("206"));
            ProcessDistance();

            Assert.Contains("Going by its number, when it finished and where it was read, it was probably in 10K.", Problem("bib_without_person").Message);
        }

        [Fact]
        public void Chips_without_a_bib_are_one_problem_with_the_likely_ones_first()
        {
            Race();
            // Bib 113 is registered without a chip, and its chip comes between two that are assigned.
            AddParticipant(TheEvent.Identifier, fiveK, "113", "Nora", "Nochip");
            Assign("114", Chip("114"));
            ReadAt("C113", 1600);
            ReadAt("E28011606000020", 1700, mile);
            ReadAt("E28011606000099", 1710, mile);
            ProcessDistance();

            Problem problem = Problem("chips_without_bib");

            Assert.Equal(Severity.Warning, problem.Severity);
            Assert.Equal(["C113", "E28011606000020", "E28011606000099"], problem.Chips);
            Assert.StartsWith("3 chips that aren't assigned to a bib were read.", problem.Message);
            Assert.Contains("C113 (probably Nora Nochip (bib 113), who has no chip, read like a runner, Start/Finish at 08:26:40)".Replace("Start/Finish", Reader.Race(null).LocationName(Constant.LOCATION_FINISH)), problem.Message);
            Assert.Contains("The rest don't look like a runner's: E28011606000020, E28011606000099.", problem.Message);
        }

        [Fact]
        public void A_chip_missing_from_the_assigned_ones_only_counts_once_the_race_started()
        {
            Race();
            Assign("114", Chip("114"));
            ReadAt("C113", -600, Constant.LOCATION_START);
            ProcessDistance();

            Problem problem = Problem("chips_without_bib");

            Assert.Equal(Severity.Info, problem.Severity);
            Assert.Contains("It doesn't look like a runner's: C113.", problem.Message);
        }

        [Fact]
        public void A_chip_that_went_around_the_course_counts_whatever_its_number()
        {
            Race();
            ReadAt("AAAA", 700, mile);
            ReadAt("AAAA", 2000, far);
            ProcessDistance();

            // With enough chips to tell, one of another length isn't the race's.
            Assert.Equal(Severity.Warning, Problem("chips_without_bib").Severity);
        }

        [Fact]
        public void A_chip_of_another_length_is_stray_even_when_it_goes_around()
        {
            Race();
            ReadAt("E28011606000020", 700, mile);
            ReadAt("E28011606000020", 2000, far);
            ProcessDistance();

            Assert.Equal(Severity.Info, Problem("chips_without_bib").Severity);
        }

        [Fact]
        public void A_bib_like_another_distances_is_found()
        {
            Race();
            AddRunner(fiveK, "206X");
            ProcessDistance();
            Assert.Empty(Problems("bib_out_of_range"));

            Db.RemoveParticipantEntry(Runner("206"));
            AddRunner(fiveK, "206", "Wendy");

            Problem problem = Problem("bib_out_of_range");
            Assert.Equal((Severity.Warning, "206"), (problem.Severity, Assert.Single(problem.Bibs)));
            Assert.Contains("like the ones in 10K", problem.Message);
        }

        [Fact]
        public void A_bib_nowhere_near_any_others_may_be_a_typo()
        {
            Race();
            AddRunner(fiveK, "1120");
            ProcessDistance();

            Problem problem = Problem("bib_out_of_range");
            Assert.Equal(Severity.Info, problem.Severity);
            Assert.Contains("typed wrong", problem.Message);
        }
    }
}
