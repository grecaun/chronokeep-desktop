using Chronokeep.Helpers;

namespace Chronokeep.Test.Logic
{
    /// <summary>Saving things that can't share a spot when several change at once.</summary>
    public class SaveOrderTests
    {
        // Saves moves the way the database does, which refuses a spot that's taken, and gives where each ended up.
        private static int[] Save(int[] saved, int[] wanted, out int refused)
        {
            int[] output = [.. saved];
            refused = 0;
            int[] items = [.. Enumerable.Range(0, saved.Length)];
            foreach ((int item, bool aside) in SaveOrder.Find(items, x => saved[x], x => wanted[x]))
            {
                int spot = aside ? -1 - item : wanted[item];
                if (output.Where((x, i) => i != item && x == spot).Any())
                {
                    refused++;
                    continue;
                }
                output[item] = spot;
            }
            return output;
        }

        [Theory]
        [InlineData(new[] { 1, 2, 3 }, new[] { 2, 3, 4 })]
        [InlineData(new[] { 2, 3, 4 }, new[] { 1, 2, 3 })]
        [InlineData(new[] { 1, 2 }, new[] { 2, 1 })]
        [InlineData(new[] { 1, 2, 3, 4 }, new[] { 2, 3, 1, 4 })]
        [InlineData(new[] { 1, 2, 3, 4, 5 }, new[] { 2, 1, 4, 3, 6 })]
        public void Moves_that_dont_clash_are_all_saved(int[] saved, int[] wanted)
        {
            Assert.Equal(wanted, Save(saved, wanted, out int refused));
            Assert.Equal(0, refused);
        }

        [Fact]
        public void Any_moves_leave_everything_somewhere_real()
        {
            Random random = new(5);
            for (int i = 0; i < 2000; i++)
            {
                int count = random.Next(1, 8);
                int[] saved = [.. Enumerable.Range(1, 9).OrderBy(_ => random.Next()).Take(count)];
                int[] wanted = [.. saved.Select(x => random.Next(3) == 0 ? x : random.Next(1, 10))];

                int[] ended = Save(saved, wanted, out int refused);

                string about = $"{string.Join(",", saved)} to {string.Join(",", wanted)} ended as {string.Join(",", ended)}";
                Assert.True(ended.Distinct().Count() == count && ended.All(x => x > 0), about);
                Assert.True(ended.Where((x, item) => x != wanted[item] && x != saved[item]).Count() == 0, about);
                Assert.True(refused == 0 || wanted.Distinct().Count() < count, about);
            }
        }
    }
}
