using Chronokeep.Objects;
using Chronokeep.Timing;

namespace Chronokeep.Test.Logic
{
    public class WaveClockTests
    {
        private static readonly DateTime Start = new(2026, 6, 15, 8, 0, 0);

        private static Distance Wave(string name, int wave, int seconds, int milliseconds = 0) =>
            new(name, 1) { Identifier = wave, Wave = wave, StartOffsetSeconds = seconds, StartOffsetMilliseconds = milliseconds };

        [Fact]
        public void Counts_from_the_race_or_the_wave_that_was_picked()
        {
            WaveClock clock = new();
            clock.Update([Wave("10K", 1, 0), Wave("5K", 2, 600, 500)]);

            Assert.Equal(1000, clock.Elapsed(Start.AddSeconds(1000), Start, -1));
            Assert.Equal(1000, clock.Elapsed(Start.AddSeconds(1000), Start, 1));
            Assert.Equal(399, clock.Elapsed(Start.AddSeconds(1000), Start, 2));
            // A distance that isn't there anymore counts from the race's start.
            Assert.Equal(1000, clock.Elapsed(Start.AddSeconds(1000), Start, 7));
        }

        [Fact]
        public void Distances_sharing_a_wave_each_use_their_own_start()
        {
            WaveClock clock = new();
            clock.Update([
                new Distance("5K", 1) { Identifier = 4, Wave = 1 },
                new Distance("Early", 1) { Identifier = 5, Wave = 1, StartOffsetSeconds = 1800 },
            ]);

            Assert.True(clock.HasWaves);
            Assert.Equal(5000, clock.Elapsed(Start.AddSeconds(5000), Start, clock.Choices[1].DistanceId));
            Assert.Equal(3200, clock.Elapsed(Start.AddSeconds(5000), Start, clock.Choices[2].DistanceId));
        }

        [Fact]
        public void Counts_down_to_a_start_that_hasnt_happened()
        {
            WaveClock clock = new();
            clock.Update([Wave("10K", 1, 0), Wave("5K", 2, 600)]);

            Assert.Equal(30, clock.Elapsed(Start.AddSeconds(-30), Start, -1));
            Assert.Equal(500, clock.Elapsed(Start.AddSeconds(100), Start, 2));
        }

        [Fact]
        public void Only_says_the_choices_changed_when_they_did()
        {
            WaveClock clock = new();
            Assert.True(clock.Update([Wave("10K", 1, 0)]));
            Assert.False(clock.HasWaves);
            Assert.False(clock.Update([Wave("10K", 1, 0)]));

            Assert.True(clock.Update([Wave("10K", 1, 0), Wave("5K", 2, 600)]));
            Assert.True(clock.HasWaves);
            Assert.Equal(["Start Time", "10K (Wave 1)", "5K (Wave 2)"], clock.Choices.Select(x => x.Name));

            // A new time is used, but the choices look the same.
            Assert.False(clock.Update([Wave("10K", 1, 0), Wave("5K", 2, 900)]));
            Assert.Equal(100, clock.Elapsed(Start.AddSeconds(1000), Start, 2));
        }
    }
}
