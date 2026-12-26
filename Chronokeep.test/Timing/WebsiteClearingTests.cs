using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.MemStore;
using Chronokeep.Test.Network;
using Chronokeep.Timing;
using System.Net;
using System.Reflection;
using MemStoreType = Chronokeep.MemStore.MemStore;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Clearing results from the website when something else happens at the same time.</summary>
    public class WebsiteClearingTests : RoutineTestBase
    {
        private readonly FakeApiServer server = new() { ResponseBody = """{"count":0}""" };
        private readonly MemStoreType store;
        private Thread? thread;

        internal override IdbInterface ScoringDb => store;

        public WebsiteClearingTests()
        {
            store = MemStoreTestBase.CreateStore(Db);
            ResetWorker();
        }

        private static void Set(string name, object? value) => typeof(TimingWorker).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, value);

        private static void ResetWorker()
        {
            Set("worker", null);
            Set("quittingTime", false);
            Set("resetDictionariesBool", true);
            Set("newResults", false);
            Semaphore semaphore = (Semaphore)typeof(TimingWorker).GetField("Semaphore", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            while (semaphore.WaitOne(0)) { }
        }

        public override void Dispose()
        {
            if (thread != null)
            {
                TimingWorker.Shutdown();
                TimingWorker.Notify();
                thread.Join(TimeSpan.FromSeconds(5));
            }
            ResetWorker();
            server.Dispose();
            base.Dispose();
        }

        private static bool WaitFor(Func<bool> condition, int ms = 8000) => SpinWait.SpinUntil(() => { Thread.Sleep(20); return condition(); }, ms);

        private void Link(Event e, string slug)
        {
            e.ApiId = ScoringDb.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, slug, "token", ""));
            e.ApiEventId = $"{slug},2026";
            ScoringDb.UpdateEvent(e);
        }

        private int Deletes(string slug)
        {
            lock (server.Requests)
            {
                return server.Requests.Count(x => x.Path == "results/delete" && x.Body.Contains(slug));
            }
        }

        [Fact]
        public void Clearing_a_second_event_while_the_first_is_still_going_clears_both()
        {
            Event one = AddEvent("One"), two = AddEvent("Two");
            Link(one, "one");
            Link(two, "two");
            using ManualResetEventSlim go = new();
            server.Responder = _ => { go.Wait(5000); return (HttpStatusCode.OK, """{"count":0}"""); };

            Rescore.ClearWebsite(one, ScoringDb);
            Assert.True(WaitFor(() => Deletes("one") == 1));
            Rescore.ClearWebsite(two, ScoringDb);
            go.Set();

            WaitFor(() => Deletes("two") > 0, 3000);
            Assert.Equal((1, 1), (Deletes("one"), Deletes("two")));
        }

        [Fact]
        public void Clearing_an_event_again_while_its_still_going_clears_it_again()
        {
            Event one = AddEvent("One");
            Link(one, "one");
            using ManualResetEventSlim go = new();
            server.Responder = _ => { go.Wait(5000); return (HttpStatusCode.OK, """{"count":0}"""); };

            Rescore.ClearWebsite(one, ScoringDb);
            Assert.True(WaitFor(() => Deletes("one") == 1));
            Rescore.ClearWebsite(one, ScoringDb);
            Rescore.ClearWebsite(one, ScoringDb);
            go.Set();

            Assert.True(WaitFor(() => Deletes("one") == 2, 3000));
            Thread.Sleep(300);
            Assert.Equal(2, Deletes("one"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task An_uploaded_split_thats_gone_after_scoring_again_is_taken_down(bool passFails)
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            int aid = ScoringDb.AddTimingLocation(new TimingLocation(TheEvent.Identifier, "Aid"));
            ScoringDb.AddSegment(new Segment(TheEvent.Identifier, d.Identifier, aid, 1, 1, 1, 1, "Aid", "", ""));
            Link(TheEvent, "race");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1200, aid);
            ProcessDistance();
            List<TimeResult> all = Results();
            Assert.Single(all);
            all.ForEach(x => x.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            ScoringDb.SetUploadedTimingResults(all);
            // They dropped out before the split, so it isn't a result any more.
            ManualAt("1", 1000, TimingConstants.CHIPREAD_STATUS_DNF);
            TimingWorker worker = TimingWorker.NewWorker(Window, passFails ? FailOnceDatabase.Wrap(ScoringDb, nameof(IdbInterface.UnprocessedReadsExist)) : ScoringDb);
            thread = new Thread(worker.Run) { IsBackground = true };
            thread.Start();

            TimingWorker.Notify();
            Thread.Sleep(500);
            TimingWorker.Notify();
            Assert.True(WaitFor(() => Results() is [{ } only] && only.IsDnf()), "The split is still there.");
            WaitFor(() => Deletes("race") > 0, 1500);
            await Rescore.ClearOutOfDate(TheEvent, ScoringDb.GetApi(TheEvent.ApiId)!, ["race", "2026"], ScoringDb);

            Assert.Equal(1, Deletes("race"));
        }
    }
}
