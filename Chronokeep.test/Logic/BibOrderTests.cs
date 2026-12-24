using Chronokeep.Objects;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Logic
{
    public class BibOrderTests
    {
        private static readonly string[] Expected = ["", "2", "9", "10", "100", "1A", "9B", "E1"];

        /// <summary>Every way round of a few bibs has to come out the same, which it can't if the order goes in a circle.</summary>
        private static IEnumerable<List<string>> Shuffles()
        {
            Random random = new(7);
            for (int i = 0; i < 200; i++)
            {
                yield return [.. Expected.OrderBy(_ => random.Next())];
            }
        }

        private static Participant Person(string bib) => new("A", "B", "", "", "", "", "",
            new EventSpecific(1, 1, "5K", bib, 0, "", "", "", false, false, "", ""), "", "", "", "", "", "", "", "", "");

        [Fact]
        public void Participants_with_numbers_and_letters_in_their_bibs_sort_the_same_every_time()
        {
            foreach (List<string> bibs in Shuffles())
            {
                List<Participant> people = [.. bibs.Select(Person)];
                people.Sort(Participant.CompareByBib);
                Assert.Equal(Expected, people.Select(p => p.Bib));
            }
        }

        [Fact]
        public void Chips_with_numbers_and_letters_in_their_bibs_sort_the_same_every_time()
        {
            foreach (List<string> bibs in Shuffles())
            {
                List<BibChipAssociation> chips = [.. bibs.Select(b => new BibChipAssociation { EventId = 1, Bib = b, Chip = "c" })];
                chips.Sort();
                Assert.Equal(Expected, chips.Select(c => c.Bib));
            }
        }

        [Fact]
        public void Reads_with_numbers_and_letters_in_their_bibs_sort_the_same_every_time()
        {
            foreach (List<string> bibs in Shuffles())
            {
                List<ChipRead> reads = [.. bibs.Select(b => new ChipRead(1, TC.LOCATION_FINISH, b, new DateTime(2026, 6, 15, 8, 0, 0), TC.CHIPREAD_STATUS_NONE))];
                Assert.Equal(Expected, reads.Order(Comparer<ChipRead>.Create(ChipRead.CompareByBib)).Select(r => r.Bib));
            }
        }

        [Theory]
        [InlineData("7", "007", 0)]
        [InlineData("10", "9", 1)]
        [InlineData("9", "1A", -1)]
        [InlineData("1a", "1B", 1)]
        [InlineData("", "1", -1)]
        [InlineData(null, "", 0)]
        public void Compares_two_bibs(string? one, string? two, int expected)
        {
            Assert.Equal(expected, Math.Sign(Chronokeep.Helpers.Bibs.Compare(one, two)));
            Assert.Equal(-expected, Math.Sign(Chronokeep.Helpers.Bibs.Compare(two, one)));
        }
    }
}
