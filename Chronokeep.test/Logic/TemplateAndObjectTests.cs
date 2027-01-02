using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Objects;
using System.Reflection;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Logic
{
    public class ResultsTemplateTests
    {
        [Theory]
        [InlineData(RankingType.Clock, "*Results are ranked based upon the Time and not the Chip Time.")]
        [InlineData(RankingType.Chip, "*Results are ranked based upon the Chip Time and not the Time.")]
        [InlineData(RankingType.Mixed, "*Top 3 results are ranked by Time, all other results ranked by Chip Time.")]
        public void SaysWhatTheResultsAreRankedBy(RankingType rankedBy, string expected)
        {
            var e = new Event { Name = "Spring Run", Date = "2026/06/15", RankedBy = rankedBy };
            var r = new TimeResult(1, -1, 7, TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, 1500, 0,
                TimeResult.BibToIdentifier("7"), 1500, 0, DateTime.Now, "7", TimingConstants.TIMERESULT_STATUS_PROCESSED, "");

            Assert.Contains(expected, new HtmlResultsTemplate(e, [r]).TransformText());
        }

        [Fact]
        public void GroupsResultsByDistance_AndLinksParticipants()
        {
            var e = new Event { Name = "Spring Run", Date = new DateTime(2026, 6, 15).ToShortDateString() };
            List<TimeResult> results = [];
            foreach (var (bib, first, distance) in new[] { ("7", "Jane", "5K"), ("8", "Bob", "10K") })
            {
                var r = new TimeResult(1, -1, int.Parse(bib), TimingConstants.LOCATION_FINISH, TimingConstants.SEGMENT_FINISH, 1, 1500, 0,
                    TimeResult.BibToIdentifier(bib), 1500, 0, DateTime.Now, bib, TimingConstants.TIMERESULT_STATUS_PROCESSED, "");
                r.SetParticipant(new Participant(first, "Runner", "", "", "", "", "",
                    new EventSpecific(1, 1, distance, bib, 0, "", "", "", false, "", ""), "", "", "", "", "", "", "F", "", ""));
                r.Place = 1;
                results.Add(r);
            }

            string html = new HtmlResultsTemplate(e, results, linkPart: true).TransformText();

            Assert.Contains("Jane", html);
            Assert.Contains("Bob", html);
            Assert.Contains("5K", html);
            Assert.Contains("10K", html);
            Assert.Contains("part/7", html);
        }
    }

    public class SmallObjectBehaviorTests
    {
        [Theory]
        [InlineData(1, 10, true)]
        [InlineData(10, 10, true)]
        [InlineData(11, 10, false)]
        public void Range_IsValid(int start, int end, bool expected)
        {
            Assert.Equal(expected, new Objects.Range { StartBib = start, EndBib = end }.IsValid());
        }

        [Theory]
        [InlineData(1, 10, 100, 109, 5, 15, 200, 210, true)]    // bibs overlap
        [InlineData(1, 10, 100, 109, 11, 20, 105, 114, true)]   // chips overlap
        [InlineData(1, 10, 100, 109, 11, 20, 110, 119, false)]  // neither
        [InlineData(5, 6, 100, 101, 1, 10, 200, 209, true)]     // one bib range inside the other
        public void Range_Violates(int s1, int e1, int c1, int d1, int s2, int e2, int c2, int d2, bool expected)
        {
            var a = new Objects.Range { StartBib = s1, EndBib = e1, StartChip = c1, EndChip = d1 };
            var b = new Objects.Range { StartBib = s2, EndBib = e2, StartChip = c2, EndChip = d2 };
            Assert.Equal(expected, a.Violates(b));
            Assert.Equal(expected, b.Violates(a));
        }

        [Fact]
        public void AnnouncerParticipant_ShowsTimeNameAndAge()
        {
            var p = new Participant("Jane", "Runner", "", "Eugene", "OR", "", new DateTime(1990, 6, 16).ToShortDateString(),
                new EventSpecific(1, 1, "5K", "7", 0, "Go Jane!", "", "", false, "", ""), "", "", "", "", "", "", "F", "", "");
            long seconds = TimingConstants.RfidDateToEpoch(new DateTime(2026, 6, 15, 8, 25, 3));
            AnnouncerParticipant.TheEvent = new Event { Date = new DateTime(2026, 6, 15).ToShortDateString() };
            try
            {
                var a = new AnnouncerParticipant(p, seconds);
                Assert.Equal(new DateTime(2026, 6, 15, 8, 25, 3), a.When.ToLocalTime());
                Assert.Equal("Jane Runner", a.ParticipantName);
                Assert.Equal("Eugene OR", a.CityState);
                Assert.Equal("35 F", a.AgeGender);
                Assert.Equal("Go Jane!", a.Comments);
                Assert.True(a.CompareTo(new AnnouncerParticipant(p, seconds + 1)) < 0);
            }
            finally
            {
                AnnouncerParticipant.TheEvent = null;
            }
        }

        [Fact]
        public void DistanceStat_TotalAddsEveryStatus()
        {
            Assert.Equal(10, new DistanceStat { Active = 1, Finished = 2, Dnf = 3, Dns = 4 }.Total);
        }
    }
}
