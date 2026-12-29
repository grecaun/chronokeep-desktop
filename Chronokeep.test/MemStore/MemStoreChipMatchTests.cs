using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.MemStore
{
    /// <summary>Tests that reads find their bib when a chip was saved with different capitals or zeros at the start.</summary>
    public class MemStoreChipMatchTests : MemStoreTestBase
    {
        private readonly Event ev;

        public MemStoreChipMatchTests() => ev = AddEvent(makeCurrent: true);

        private static BibChipAssociation Chip(int eventId, string bib, string chip) => new() { EventId = eventId, Bib = bib, Chip = chip };

        [Fact]
        public void Reads_have_their_bib_after_opening_the_event_again()
        {
            Db.AddBibChipAssociation(ev.Identifier, [Chip(ev.Identifier, "7", "058AB")]);
            Db.AddChipRead(new ChipRead(ev.Identifier, TC.LOCATION_FINISH, "58ab", DateTime.Now));

            IdbInterface store = CreateStore(Db);

            Assert.Equal("7", Assert.Single(store.GetChipReads(ev.Identifier)).Bib);
        }

        [Fact]
        public void Saving_a_chip_written_another_way_replaces_it()
        {
            IdbInterface store = CreateStore(Db);
            store.AddBibChipAssociation(ev.Identifier, [Chip(ev.Identifier, "7", "058AB")]);

            store.AddBibChipAssociation(ev.Identifier, [Chip(ev.Identifier, "8", "58ab")]);

            Assert.Equal(("8", "58ab"), Assert.Single(store.GetBibChips(ev.Identifier).Select(x => (x.Bib, x.Chip))));
            Assert.Equal(("8", "58ab"), Assert.Single(Db.GetBibChips(ev.Identifier).Select(x => (x.Bib, x.Chip))));
        }

        [Fact]
        public void Saving_an_ignored_chip_written_another_way_replaces_it()
        {
            IdbInterface store = CreateStore(Db);
            store.AddBibChipAssociation(-1, [Chip(-1, "-1", "058AB")]);

            store.AddBibChipAssociation(-1, [Chip(-1, "-1", "58ab")]);

            Assert.Equal("58ab", Assert.Single(store.GetBibChips(-1)).Chip);
            Assert.Equal("58ab", Assert.Single(Db.GetBibChips(-1)).Chip);
        }
    }
}
