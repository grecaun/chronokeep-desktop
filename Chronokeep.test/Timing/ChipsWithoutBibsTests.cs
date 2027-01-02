using Chronokeep.Objects;
using Chronokeep.Timing;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Chips without a bib are almost always stray, so they aren't scored until they're given one.</summary>
    public class ChipsWithoutBibsTests : RoutineTestBase
    {
        private const string STRAY = "STRAY";

        private Distance Race(int type)
        {
            SetupEvent(type, e => { e.CommonStartFinish = true; e.FinishMaxOccurrences = 5; });
            Distance output = AddRaceDistance("Race", d =>
            {
                d.ScoringType = TC.EVENT_TYPE_DISTANCE;
                if (TC.EVENT_TYPE_TIME == type) d.EndSeconds = 6 * 3600;
                if (TC.EVENT_TYPE_BACKYARD_ULTRA == type) d.StartOffsetSeconds = 3600;
            });
            AddRunner(output, "1");
            AddParticipant(TheEvent.Identifier, output, "2", "Bo");
            return output;
        }

        private void Process()
        {
            switch (TheEvent.EventType)
            {
                case TC.EVENT_TYPE_TIME: ProcessTime(); break;
                case TC.EVENT_TYPE_BACKYARD_ULTRA: ProcessBackyard(); break;
                case TC.EVENT_TYPE_MIXED: ProcessMixed(); break;
                default: ProcessDistance(); break;
            }
        }

        private void Mark(ChipRead read, int status)
        {
            read.Status = status;
            Db.SetChipReadStatus(read);
        }

        [Theory]
        [InlineData(TC.EVENT_TYPE_DISTANCE)]
        [InlineData(TC.EVENT_TYPE_TIME)]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA)]
        [InlineData(TC.EVENT_TYPE_MIXED)]
        public void They_arent_scored_until_they_have_a_bib(int type)
        {
            Race(type);
            List<ChipRead> strays = [ReadAt(STRAY, -10), ReadAt(STRAY, 5), ReadAt(STRAY, 1600)];
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 1500);

            Process();

            Assert.NotEmpty(Results());
            Assert.All(Results(), r => Assert.Equal("1", r.Bib));
            Assert.All(strays, r => Assert.Equal("Unknown", ReadById(r.ReadId).StatusName));
            // Nothing is left waiting to be scored.
            Assert.False(Db.UnprocessedReadsExist(TheEvent.Identifier));

            // The program scores the event again when a chip is given a bib.
            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "2", Chip = STRAY }]);
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            Process();

            Assert.Equal(1600, FinishFor("2").Seconds);
            Assert.Equal(2, FinishFor("2").Place);
        }

        [Theory]
        [InlineData(TC.EVENT_TYPE_DISTANCE, TC.CHIPREAD_STATUS_DNF)]
        [InlineData(TC.EVENT_TYPE_DISTANCE, TC.CHIPREAD_STATUS_DNS)]
        [InlineData(TC.EVENT_TYPE_TIME, TC.CHIPREAD_STATUS_DNF)]
        [InlineData(TC.EVENT_TYPE_TIME, TC.CHIPREAD_STATUS_DNS)]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA, TC.CHIPREAD_STATUS_DNF)]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA, TC.CHIPREAD_STATUS_DNS)]
        public void A_dnf_or_dns_is_kept_for_when_they_have_a_bib(int type, int status)
        {
            Race(type);
            ChipRead entry = ReadAt(STRAY, 1000);
            Mark(entry, status);

            Process();

            Assert.Empty(Results());
            Assert.Equal(status, ReadById(entry.ReadId).Status);
            // Otherwise everything would be worked out again every time.
            Assert.False(Rescore.Unscored(TheEvent, Db, BuildDictionary()));

            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "2", Chip = STRAY }]);
            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            Process();

            Assert.Equal(TC.CHIPREAD_STATUS_DNS == status ? TC.EVENTSPECIFIC_DNS : TC.EVENT_TYPE_TIME == type ? TC.EVENTSPECIFIC_FINISHED : TC.EVENTSPECIFIC_DNF, Runner("2").Status);
        }

        [Fact]
        public void A_late_read_of_one_doesnt_score_everyone_again()
        {
            Race(TC.EVENT_TYPE_DISTANCE);
            ReadAt(Chip("1"), 1500);
            ReadAt(STRAY, 1600);
            Process();

            ReadAt(STRAY, 1000);

            Assert.False(Rescore.Needed(TheEvent, Db, BuildDictionary()));
        }

        [Fact]
        public void A_bib_nobody_has_is_still_scored()
        {
            Race(TC.EVENT_TYPE_DISTANCE);
            NobodysChip("99");
            ReadAt("99", 1500);

            Process();

            Assert.Equal("99", Assert.Single(Results()).Bib);
        }
    }
}
