using Chronokeep.Helpers;

namespace Chronokeep.Test.Logic
{
    /// <summary>Tests which chip numbers are the same chip.</summary>
    public class ChipMatchTests
    {
        [Theory]
        [InlineData("058003700123", "58003700123")]
        [InlineData("000000001234", "1234")]
        [InlineData("1000", "1000")]
        [InlineData("0a00B0", "a00B0")]
        [InlineData("0000", "0")]
        [InlineData("", "")]
        public void Only_zeros_at_the_start_are_dropped(string chip, string expected)
        {
            Assert.Equal(expected, ChipMatch.WithoutLeadingZeros(chip));
        }

        [Theory]
        [InlineData("058003700123", "58003700123", true)]
        [InlineData("0ab1", "AB1", true)]
        [InlineData("000", "0", true)]
        [InlineData("58003700123", "583700123", false)]
        [InlineData("1230", "123", false)]
        [InlineData("0", "", false)]
        public void Chips_match_whatever_their_capitals_and_leading_zeros(string one, string two, bool same)
        {
            Assert.Equal(same, ChipMatch.Comparer.Equals(one, two));
            Assert.Equal(same, new HashSet<string>(ChipMatch.Comparer) { one }.Contains(two));
        }
    }
}
