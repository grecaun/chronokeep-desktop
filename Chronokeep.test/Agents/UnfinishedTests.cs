using Chronokeep.Objects;
using System.Text.Json;
using Constant = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>What agents are told about people without a finish.</summary>
    public class UnfinishedTests : AgentTestBase
    {
        private Distance tenK = null!;
        private int one, two;

        private void Race()
        {
            SetupEvent(configure: e => e.CommonStartFinish = false);
            tenK = AddRaceDistance("10K", d => d.DistanceValue = 6.2);
            one = AddLocation("One");
            two = AddLocation("Two");
            AddSegment(tenK, one, "First", 2);
            AddSegment(tenK, two, "Second", 4);
            foreach ((string bib, double finish) in new[] { ("1", 3000.0), ("2", 3060), ("3", 3120) })
            {
                AddRunner(tenK, bib);
                ReadAt(Chip(bib), 5, Constant.LOCATION_START);
                ReadAt(Chip(bib), finish / 3, one);
                ReadAt(Chip(bib), finish / 3 * 2, two);
                ReadAt(Chip(bib), finish);
            }
        }

        private static JsonElement Row(JsonElement answer, string point) =>
            answer.GetProperty("distances")[0].GetProperty("points").EnumerateArray().Single(p => p.GetProperty("point").GetString() == point);

        [Fact]
        public void A_dnf_says_where_they_got_to_what_was_missed_and_who_was_near()
        {
            Race();
            AddRunner(tenK, "9", "Dana");
            ReadAt(Chip("9"), 6, Constant.LOCATION_START);
            ReadAt(Chip("9"), 2020, two);
            ManualAt("9", 4000, Constant.CHIPREAD_STATUS_DNF);
            ProcessDistance();

            JsonElement answer = Read(Tools.ListUnfinished());
            JsonElement person = Assert.Single(answer.GetProperty("people").EnumerateArray());

            Assert.Equal(("9", "DNF", "Second at 08:33:40", "Two at 08:33:40"),
                (person.GetProperty("bib").GetString(), person.GetProperty("status").GetString(), person.GetProperty("last_timed_at").GetString(), person.GetProperty("last_read").GetString()));
            Assert.Equal("First", Assert.Single(person.GetProperty("missed").EnumerateArray()).GetString());
            Assert.Equal("Runner Bib1 (bib 1), who finished at 08:50:00, was 20s ahead, and Runner Bib2 (bib 2), who finished at 08:51:00, was 20s behind", person.GetProperty("near").GetString());
            Assert.False(person.TryGetProperty("start_hint", out _));
            Assert.Equal((3, 1, 0), (Row(answer, "First").GetProperty("timed").GetInt32(), Row(answer, "First").GetProperty("missed_but_timed_later").GetInt32(), Row(answer, "First").GetProperty("last_timed_here").GetInt32()));
            Assert.Equal((4, 1), (Row(answer, "Second").GetProperty("timed").GetInt32(), Row(answer, "Second").GetProperty("last_timed_here").GetInt32()));
            Assert.Equal(3, Row(answer, "Finish").GetProperty("timed").GetInt32());
        }

        [Fact]
        public void Starting_with_another_distance_is_a_hint()
        {
            Race();
            Distance fiveK = AddRaceDistance(configure: d => { d.StartOffsetSeconds = 900; d.Wave = 2; });
            AddRunner(tenK, "9");
            ReadAt(Chip("9"), 910, Constant.LOCATION_START);
            ProcessDistance();

            JsonElement person = Assert.Single(Read(Tools.ListUnfinished(distance: "10K")).GetProperty("people").EnumerateArray());

            Assert.Equal("no finish", person.GetProperty("status").GetString());
            Assert.Contains($"right after {fiveK.Name} started", person.GetProperty("start_hint").GetString());
            Assert.Empty(Read(Tools.ListUnfinished(distance: "5K")).GetProperty("people").EnumerateArray());
        }

        [Fact]
        public void People_who_never_started_or_finished_are_left_out()
        {
            Race();
            AddRunner(tenK, "8");
            AddRunner(tenK, "9");
            ReadAt(Chip("9"), -60, Constant.LOCATION_START);
            ProcessDistance();

            Assert.Equal(0, Read(Tools.ListUnfinished()).GetProperty("total").GetInt32());
        }

        [Fact]
        public void A_persons_course_says_who_was_near_them()
        {
            Race();
            ProcessDistance();

            JsonElement course = Read(Tools.GetPerson(bib: "1")).GetProperty("course");

            Assert.Equal("Runner Bib2 (bib 2), who finished at 08:51:00, was 20s behind", course[0].GetProperty("near").GetString());
            Assert.Equal("Runner Bib2 (bib 2) was 0:01:00 behind", course[2].GetProperty("near").GetString());
        }
    }
}
