using Chronokeep.Database;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing.Readers;
using System.Reflection;

namespace Chronokeep.Test.Timing
{
    /// <summary>Reads that can't be saved for a while.</summary>
    public class ReadSaverTests : ReaderTestBase
    {
        /// <summary>A database that can't save any reads until it's fixed, or can never save a certain chip's.</summary>
        public class FullDatabase : DispatchProxy
        {
            internal IdbInterface Inner { get; set; } = null!;
            internal volatile bool Full = true;
            internal string BadChip { get; set; } = "";
            internal int Tries;

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod!.Name == nameof(IdbInterface.AddChipReads))
                {
                    Interlocked.Increment(ref Tries);
                    if (Full || ((List<ChipRead>)args![0]!).Exists(x => x.ChipNumber == BadChip)) throw new IOException("The disk is full.");
                }
                return targetMethod.Invoke(Inner, args);
            }
        }

        private readonly FullDatabase database;
        private readonly ReadSaver saver;

        public ReadSaverTests()
        {
            IdbInterface proxy = DispatchProxy.Create<IdbInterface, FullDatabase>();
            database = (FullDatabase)(object)proxy;
            database.Inner = Db;
            saver = new(proxy, Window);
        }

        public override void Dispose()
        {
            // Lets the saver finish.
            database.BadChip = "";
            database.Full = false;
            Assert.True(WaitFor(() => !saver.IsRetrying));
            base.Dispose();
        }

        private void Save(string chip) => saver.Save([NewRead(TheEvent.Identifier, chip)], "RFID Ultra", "10.0.0.5");

        private static bool WaitFor(Func<bool> condition) => SpinWait.SpinUntil(() => { Thread.Sleep(20); return condition(); }, 15000);

        private int Calls(string name)
        {
            lock (FakeWindow.Calls)
            {
                return FakeWindow.Calls.Count(x => x == name);
            }
        }

        [Fact]
        public void Reads_are_kept_until_they_can_be_saved_and_someone_is_told()
        {
            Save("1");
            Save("2");
            Assert.True(WaitFor(() => Calls(nameof(IMainWindow.ShowNotificationDialog)) == 1), "Nobody was told.");
            Assert.Empty(SavedReads());

            database.Full = false;

            Assert.True(WaitFor(() => Calls(nameof(IMainWindow.ShowNotificationDialog)) == 2), "Nobody was told they were saved.");
            Assert.Equal(["1", "2"], SavedReads().Select(x => x.ChipNumber).Order());
            Assert.Equal(1, Calls(nameof(IMainWindow.NotifyTimingWorker)));
        }

        [Fact]
        public void A_problem_that_goes_away_isnt_mentioned()
        {
            Save("1");
            database.Full = false;

            Assert.True(WaitFor(() => Calls(nameof(IMainWindow.NotifyTimingWorker)) == 1));
            Assert.Single(SavedReads());
            Assert.Equal(0, Calls(nameof(IMainWindow.ShowNotificationDialog)));
        }

        [Fact]
        public void A_read_that_can_never_be_saved_doesnt_hold_up_the_others()
        {
            database.BadChip = "bad";
            Save("bad");
            Save("1");
            database.Full = false;

            Assert.True(WaitFor(() => SavedReads().Count == 1));
            Save("2");
            Assert.Equal(["1", "2"], SavedReads().Select(x => x.ChipNumber).Order());
        }

        [Fact]
        public void Trying_again_after_they_were_saved_doesnt_add_them_twice()
        {
            database.Full = false;
            Save("1");
            Save("1");

            Assert.Single(SavedReads());
        }
    }
}
