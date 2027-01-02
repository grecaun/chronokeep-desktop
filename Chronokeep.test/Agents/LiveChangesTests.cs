using Avalonia.Headless.XUnit;
using Chronokeep.Agents;
using Chronokeep.Agents.Changes;
using Chronokeep.Constants;
using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System.Collections.Concurrent;
using System.Reflection;

namespace Chronokeep.Test.Agents
{
    /// <summary>Changes made while the rest of the program is working.</summary>
    public class LiveChangesTests : ChangeTestBase
    {
        private Thread? scoring;

        public LiveChangesTests() => ResetWorker();

        public override void Dispose()
        {
            TimingWorker.Shutdown();
            TimingWorker.Notify();
            scoring?.Join(TimeSpan.FromSeconds(5));
            ResetWorker();
            base.Dispose();
            GC.SuppressFinalize(this);
        }

        // The worker keeps its state in statics.
        private static void ResetWorker()
        {
            void Set(string name, object? value) => typeof(TimingWorker).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, value);
            Set("worker", null);
            Set("quittingTime", false);
            Set("resetDictionariesBool", true);
            Set("newResults", false);
            ((ConcurrentQueue<int>)typeof(TimingWorker).GetField("ScoreAgain", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Clear();
            Semaphore semaphore = (Semaphore)typeof(TimingWorker).GetField("Semaphore", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            while (semaphore.WaitOne(0)) { }
        }

        private Dictionary<string, string> Finishes() => SavedDb.GetTimingResults(Race.Identifier)
            .Where(r => r.Finish && !r.IsDnf()).GroupBy(r => r.Bib).ToDictionary(g => g.Key, g => g.Single().Time);

        [AvaloniaFact]
        public async Task Changes_made_while_reads_are_coming_in_and_being_scored_all_count()
        {
            const int PEOPLE = 40;
            for (int i = 1; i <= PEOPLE; i++)
            {
                Runner(i.ToString(), $"Person{(char)('a' + (i % 26))}{i}");
            }
            scoring = new Thread(TimingWorker.NewWorker(MainWindow, Db).Run) { IsBackground = true };
            scoring.Start();
            void Notify()
            {
                TimingWorker.ResetDictionaries();
                TimingWorker.Notify();
            }
            Task reading = Task.Run(() =>
            {
                for (int i = 1; i <= PEOPLE; i++)
                {
                    Read(i.ToString(), 1800 + i);
                    TimingWorker.Notify();
                    Thread.Sleep(10);
                }
            }, TestContext.Current.CancellationToken);

            for (int i = 1; i <= 20; i++)
            {
                Make("change_distance", new ChangeDistanceArguments([i.ToString()], "5K Early"));
                Notify();
                await Task.Delay(15, TestContext.Current.CancellationToken);
            }
            await reading;
            Make("set_start_time", new SetStartArguments("08:05:00"));
            Notify();
            Make("ignore_reads", new IgnoreReadsArguments([.. Db.GetChipReads(Race.Identifier).Where(r => r.Bib == "40").Select(r => r.ReadId)], true));
            Notify();

            bool AllRight() => Finishes() is { Count: PEOPLE - 1 } all
                && Enumerable.Range(1, PEOPLE - 1).All(i => all.TryGetValue(i.ToString(), out string? time) && time.StartsWith($"0:25:{i:D2}", StringComparison.Ordinal));
            await WaitUntil(AllRight, 15000, "everyone but bib 40 to have a finish from the new start time");
            // It stays that way once scoring has caught up with every change.
            await Settle(700);
            await WaitUntil(AllRight, 5000, "the finishes to stay right");
            Assert.Equal(20, SavedDb.GetParticipants(Race.Identifier).Count(p => p.EventSpecific.DistanceIdentifier == Early.Identifier));
        }

        [AvaloniaFact]
        public async Task A_result_saved_by_scoring_that_had_already_started_is_cleared()
        {
            Runner("1");
            Runner("2", "Alex");
            int read = Read("1", 1800).ReadId;
            Read("2", 1900);
            IdbInterface database = BeforeDatabase.Wrap(Db, nameof(IdbInterface.AddTimingResults), () =>
            {
                Make("ignore_reads", new IgnoreReadsArguments([read], true));
                TimingWorker.Notify();
            });
            scoring = new Thread(TimingWorker.NewWorker(MainWindow, database).Run) { IsBackground = true };
            scoring.Start();

            TimingWorker.Notify();

            await WaitUntil(() => Finishes().Keys.SequenceEqual(["2"]), because: "the ignored read's finish to go away");
        }

        /// <summary>Scores one runner, and does something right before scoring saves who started or finished.</summary>
        private void ScoreWith(Action before)
        {
            IdbInterface database = BeforeDatabase.Wrap(Db, nameof(IdbInterface.SetChipReadStatuses), before);
            scoring = new Thread(TimingWorker.NewWorker(MainWindow, database).Run) { IsBackground = true };
            scoring.Start();
            TimingWorker.Notify();
        }

        [AvaloniaFact]
        public async Task Scoring_that_had_already_started_doesnt_undo_a_change_to_someone()
        {
            Runner("1");
            Read("1", 1800);
            bool changed = false;
            ScoreWith(() =>
            {
                // The participant window saves a new copy too.
                Participant person = Saved("1").Clone();
                person.EventSpecific.DistanceIdentifier = Early.Identifier;
                Db.UpdateParticipant(person);
                changed = true;
            });

            await WaitUntil(() => MainWindow.UpdateTimingCalls > 0, because: "scoring to finish");
            Assert.True(changed);

            Assert.Equal(Early.Identifier, Saved("1").EventSpecific.DistanceIdentifier);
            Assert.Equal(Early.Identifier, Db.GetParticipants(Race.Identifier).Single().EventSpecific.DistanceIdentifier);
        }

        [AvaloniaFact]
        public async Task The_program_takes_changes_while_it_is_open_and_stops_when_it_closes()
        {
            Runner("1");
            // Nothing here can use the internet.
            Db.SetAppSetting(Settings.CHECK_UPDATES, Settings.SETTING_FALSE);
            Db.SetAppSetting(Settings.EXIT_NO_PROMPT, Settings.SETTING_TRUE);
            using AgentDatabase database = new(DbPath);
            ChangeSender sender = new(database, ChangePipe.ForProgram);
            Chronokeep.UI.MainWindow program = Show(new Chronokeep.UI.MainWindow(Db));
            Task<string> Send(string distance) => Task.Run(() => sender.Send("change_distance", Race.Identifier, "Agent", new ChangeDistanceArguments(["1"], distance), TestContext.Current.CancellationToken));
            try
            {
                Task<string> sent = Send("5K Early");
                await WaitUntil(() => sent.IsCompleted, 10000, "the change to be made");
                Assert.StartsWith("Moved 1 to 5K Early", await sent);
                Assert.Equal(Early.Identifier, Saved("1").EventSpecific.DistanceIdentifier);

                // Turning it off stops an agent that's already connected.
                Db.SetAppSetting(Settings.AI_CHANGES, Settings.SETTING_FALSE);
                sent = Send("5K");
                await WaitUntil(() => sent.IsCompleted, 10000, "the change to be refused");
                Assert.Contains("Let AI Agents Make Changes", (await Assert.ThrowsAsync<AgentException>(() => sent)).Message);
                Db.SetAppSetting(Settings.AI_CHANGES, Settings.SETTING_TRUE);
            }
            finally
            {
                program.Close();
                Pump();
            }
            Task<string> late = Send("5K");
            await WaitUntil(() => late.IsCompleted, 15000, "the program to be closed");
            Assert.Contains("isn't open", (await Assert.ThrowsAsync<AgentException>(() => late)).Message);
            Assert.Equal(Early.Identifier, Saved("1").EventSpecific.DistanceIdentifier);
        }
    }

    /// <summary>A database that does something right before the first time one method is called.</summary>
    public class BeforeDatabase : DispatchProxy
    {
        private IdbInterface inner = null!;
        private string method = "";
        private Action? before;

        internal static IdbInterface Wrap(IdbInterface inner, string method, Action before)
        {
            IdbInterface output = Create<IdbInterface, BeforeDatabase>();
            BeforeDatabase self = (BeforeDatabase)(object)output;
            (self.inner, self.method, self.before) = (inner, method, before);
            return output;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == method && Interlocked.Exchange(ref before, null) is { } first)
            {
                first();
            }
            return targetMethod.Invoke(inner, args);
        }
    }
}
