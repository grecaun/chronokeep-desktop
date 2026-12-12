using Chronokeep.Helpers;
using System.Collections.Generic;

namespace Chronokeep.Test.Logic
{
    public class MacScreenTests
    {
        private static List<string> Run(int offFor)
        {
            List<string> steps = [];
            int checks = 0;
            MacScreen.WaitUntilOn(() => checks++ >= offFor, () => steps.Add("turn on"), () => steps.Add("wait"));
            return steps;
        }

        [Fact]
        public void Starts_straight_away_when_the_screen_is_on() => Assert.Empty(Run(0));

        [Fact]
        public void Turns_the_screen_on_once_then_waits_for_it()
            => Assert.Equal(["turn on", "wait", "wait", "wait"], Run(4));

        [Fact]
        public void Does_not_wait_when_the_screen_comes_straight_on() => Assert.Equal(["turn on"], Run(1));
    }
}
