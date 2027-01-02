using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.UhfRfidReader;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Fixes from the fourth look through the program.</summary>
    public class FourthSweepScoringTests : RoutineTestBase
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_repeat_read_at_an_aid_station_isnt_another_crossing(bool knownBib)
        {
            SetupEvent(TC.EVENT_TYPE_BACKYARD_ULTRA, e => { e.FinishMaxOccurrences = 100; e.CommonStartFinish = true; });
            Distance d = AddRaceDistance("Backyard", x => x.StartOffsetSeconds = 3600);
            Db.AddTimingLocation(new TimingLocation(TheEvent.Identifier, "Aid") { IgnoreWithin = 60, MaxOccurrences = 10 });
            int aid = Db.GetTimingLocations(TheEvent.Identifier).Single(l => l.Name == "Aid").Identifier;
            Db.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid, 1, 1, 1, 1, "Out", "", ""));
            Db.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid, 2, 3, 3, 1, "Back", "", ""));
            if (knownBib) AddRunner(d, "1");
            else NobodysChip(Chip("1"));
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 900, aid);
            ChipRead extra = ReadAt(Chip("1"), 910, aid);
            ProcessBackyard();

            ReadAt(Chip("1"), 1800, aid);
            ProcessBackyard();

            Assert.Equal(TC.CHIPREAD_STATUS_WITHINIGN, ReadById(extra.ReadId).Status);
            Assert.Equal(["Out 1 0:15:00.000", "Back 1 0:30:00.000"],
                Results().Where(r => r.LocationId == aid).OrderBy(r => r.SystemTime).Select(r => $"{r.SegmentName} {r.Time}"));
        }

        [Fact]
        public void Giving_someone_a_chip_that_has_reads_counts_as_changing_them()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            AddParticipant(TheEvent.Identifier, d, "1");
            AddParticipant(TheEvent.Identifier, d, "2", "Bo");
            ReadAt("C1", 1500);
            ProcessDistance();
            var before = Rescore.GetPeople(TheEvent, Db);

            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "2", Chip = "C2" }]);
            Assert.False(Rescore.PeopleChanged(TheEvent, Db, before));

            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "1", Chip = "C1" }]);
            Assert.True(Rescore.PeopleChanged(TheEvent, Db, before));
        }

        [Theory]
        [InlineData(6)]
        [InlineData(1)]
        [InlineData(4)]
        public void A_chip_reader_reply_can_arrive_in_pieces(int size)
        {
            byte[] reply = [0xE4, 0x04, 0x50, 0x00, 0x00, 0xC8];
            int sent = 0;
            byte[] buffer = new byte[56];

            int received = RfidSerial.ReadReply((into, offset, count) =>
            {
                int length = Math.Min(Math.Min(size, count), reply.Length - sent);
                if (length < 1) throw new TimeoutException();
                Array.Copy(reply, sent, into, offset, length);
                sent += length;
                return length;
            }, buffer);

            Assert.Equal(6, received);
            Assert.Equal(reply, buffer[..6]);
        }
    }
}
