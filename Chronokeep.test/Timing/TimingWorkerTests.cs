using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System.Collections.Concurrent;
using System.Reflection;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// The timing worker's loop: woken by Notify, it scores new reads with the routine for the race
    /// type, places the results, tells the window, and keeps going until Shutdown.
    /// </summary>
    public class TimingWorkerTests : RoutineTestBase
    {
        private Thread? thread;

        public TimingWorkerTests() => ResetStatics();

        public override void Dispose()
        {
            TimingWorker.Shutdown();
            TimingWorker.Notify();
            thread?.Join(TimeSpan.FromSeconds(5));
            ResetStatics();
            base.Dispose();
        }

        /// <summary>The worker keeps its state in statics; start each test from a fresh, idle worker.</summary>
        private static void ResetStatics()
        {
            Type type = typeof(TimingWorker);
            type.GetField("worker", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
            type.GetField("quittingTime", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, false);
            type.GetField("resetDictionariesBool", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
            type.GetField("newResults", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, false);
            ((ConcurrentQueue<int>)type.GetField("ScoreAgain", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Clear();
            Semaphore semaphore = (Semaphore)type.GetField("Semaphore", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            while (semaphore.WaitOne(0)) { }
        }

        private void StartWorker(IdbInterface? database = null)
        {
            TimingWorker worker = TimingWorker.NewWorker(Window, database ?? Db);
            thread = new Thread(worker.Run) { IsBackground = true };
            thread.Start();
        }

        private static bool WaitFor(Func<bool> condition, int timeoutMs = 8000)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                if (condition()) return true;
                Thread.Sleep(25);
            }
            return condition();
        }

        private int CallCount(string name) => FakeWindow.Calls.Count(c => c == name);

        [Fact]
        public void Distance_reads_are_scored_and_placed_when_woken()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            AddRunner(d, "2");
            ReadAt(Chip("1"), 1500);
            ReadAt(Chip("2"), 1400);
            StartWorker();

            TimingWorker.Notify();

            Assert.True(WaitFor(() => Results().Count(r => r.Place > 0) == 2), "The reads were never scored and placed.");
            Assert.Equal(1, FinishFor("2").Place);
            Assert.True(WaitFor(() => CallCount("UpdateTiming") > 0 && CallCount("NetworkUpdateResults") > 0));
            Assert.True(TimingWorker.NewResultsExist());
            Assert.False(TimingWorker.NewResultsExist());
        }

        [Fact]
        public void The_web_pages_are_told_about_starts_that_need_no_place()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5, TimingConstants.LOCATION_START);
            StartWorker();

            TimingWorker.Notify();

            Assert.True(WaitFor(() => Results().Count == 1), "The start was never scored.");
            Assert.True(WaitFor(() => CallCount("NetworkUpdateResults") > 0), "The web pages weren't told about the start.");
        }

        [Fact]
        public void An_alarm_sounds_for_a_winner()
        {
            DateTime start = DateTime.Now.AddMinutes(-20);
            SetupEvent(configure: e => (e.Date, e.StartSeconds, e.OverallWinnerAlarms) = (start.ToShortDateString(), (long)start.TimeOfDay.TotalSeconds, 1));
            AddRunner(AddRaceDistance(), "1");
            Db.AddChipRead(new ChipRead(TheEvent.Identifier, TimingConstants.LOCATION_FINISH, Chip("1"), DateTime.Now.AddSeconds(-5)));
            StartWorker();

            TimingWorker.Notify();

            Assert.True(WaitFor(() => CallCount("NotifyWinnerAlarm") == 1), "No alarm sounded for the winner.");
        }

        [Fact]
        public void Time_based_reads_become_laps()
        {
            SetupEvent(TimingConstants.EVENT_TYPE_TIME, e => e.FinishMaxOccurrences = 10);
            var d = AddRaceDistance(configure: x => x.EndSeconds = 3600);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 600);
            ReadAt(Chip("1"), 1200);
            StartWorker();

            TimingWorker.Notify();

            Assert.True(WaitFor(() => LapsFor("1").Count == 2 && LapsFor("1").All(l => l.Place > 0)), "The laps were never scored.");
        }

        [Fact]
        public void Results_saved_by_a_pass_that_was_running_when_something_changed_are_worked_out_again()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            AddRunner(d, "2");
            ChipRead wrong = ReadAt(Chip("1"), 1500);
            ReadAt(Chip("2"), 1600);
            var store = Chronokeep.Test.MemStore.MemStoreTestBase.CreateStore(Db);
            StartWorker(Chronokeep.Test.Agents.BeforeDatabase.Wrap(store, nameof(IdbInterface.AddTimingResults), () =>
            {
                wrong.Status = TimingConstants.CHIPREAD_STATUS_IGNORE;
                store.SetChipReadStatuses([wrong]);
                TimingWorker.Recalculate(store, TheEvent.Identifier);
                TimingWorker.Notify();
            }));

            TimingWorker.Notify();

            Assert.True(WaitFor(() => Results() is [{ Bib: "2", Place: 1 }]), "The ignored read's finish was still there.");
        }

        [Fact]
        public void Recalculating_an_event_that_isnt_open_leaves_the_open_one_alone()
        {
            SetupEvent();
            AddRunner(AddRaceDistance(), "1");
            ReadAt(Chip("1"), 1500);
            StartWorker();
            TimingWorker.Notify();
            Assert.True(WaitFor(() => Results() is [{ Place: 1 }] && CallCount("NetworkUpdateResults") > 0), "The read was never scored.");
            List<TimeResult> all = Results();
            all.ForEach(r => r.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(all);

            TimingWorker.Recalculate(Db, TheEvent.Identifier + 1);
            TimingWorker.Notify();

            Assert.True(WaitFor(() => CallCount("UpdateTiming") > 1), "The next pass never finished.");
            Assert.True(Assert.Single(Results()).IsUploaded());
        }

        [Fact]
        public void Nothing_happens_without_a_current_event()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1500);
            int eventId = TheEvent.Identifier;
            Db.SetCurrentEvent(-1);
            StartWorker();

            TimingWorker.Notify();
            Thread.Sleep(300);
            Assert.Empty(Db.GetTimingResults(eventId));

            Db.SetCurrentEvent(eventId);
            TimingWorker.Notify();
            Assert.True(WaitFor(() => Db.GetTimingResults(eventId).Count == 1), "Scoring didn't start once there was an event.");
        }

        [Fact]
        public void Runners_added_later_are_known_after_the_dictionaries_reset()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1500);
            StartWorker();
            TimingWorker.Notify();
            Assert.True(WaitFor(() => Results().Count == 1));

            AddRunner(d, "2");
            ReadAt(Chip("2"), 1600);
            TimingWorker.ResetDictionaries();
            TimingWorker.Notify();

            Assert.True(WaitFor(() => Results().Any(r => r.Bib == "2" && r.Place == 2)), "The new runner wasn't scored as a known runner.");
        }

        [Fact]
        public async Task Ignoring_an_uploaded_finishers_read_takes_it_off_the_website_at_the_next_upload()
        {
            using Chronokeep.Test.Network.FakeApiServer server = new();
            var (store, reads, api) = SetupStore(server);
            string[] eventIds = ["race", "2026"];
            Event ev = store.GetCurrentEvent()!;

            // Nothing that was uploaded is gone, so the website is left alone.
            store.ResetTimingResultsEvent(ev.Identifier);
            TimingWorker.Notify();
            Assert.True(WaitFor(() => store.GetTimingResults(ev.Identifier).Count(r => r.Place > 0) == 2));
            Thread.Sleep(300);
            await Rescore.ClearOutOfDate(ev, api, eventIds, store);
            Assert.Empty(server.Requests);

            List<TimeResult> all = store.GetTimingResults(ev.Identifier);
            all.ForEach(r => r.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            store.SetUploadedTimingResults(all);
            ChipRead read = store.GetChipReads(ev.Identifier).Single(r => r.ReadId == reads[0]);
            read.Status = TimingConstants.CHIPREAD_STATUS_IGNORE;
            store.SetChipReadStatuses([read]);
            store.ResetTimingResultsEvent(ev.Identifier);
            // Waiting to be scored twice doesn't lose track of what was uploaded.
            store.ResetTimingResultsEvent(ev.Identifier);
            TimingWorker.Notify();
            Assert.True(WaitFor(() => store.GetTimingResults(ev.Identifier).Count(r => r.Place > 0) == 1));
            Thread.Sleep(300);
            // It isn't cleared until something is about to be uploaded.
            Assert.Empty(server.Requests);

            server.Responder = _ => (System.Net.HttpStatusCode.InternalServerError, """{"message":"down"}""");
            await Assert.ThrowsAnyAsync<Exception>(() => Rescore.ClearOutOfDate(ev, api, eventIds, store));
            server.Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":0}""");
            await Rescore.ClearOutOfDate(ev, api, eventIds, store);
            await Rescore.ClearOutOfDate(ev, api, eventIds, store);

            Assert.Equal(["results/delete", "results/delete"], server.Requests.Select(r => r.Path));
            Assert.Equal("2", Assert.Single(store.GetNonUploadedResults(ev.Identifier)).Bib);
        }

        private (Chronokeep.MemStore.MemStore Store, int[] Reads, ApiObject Api) SetupStore(Chronokeep.Test.Network.FakeApiServer server)
        {
            server.Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":0}""");
            SetupEvent();
            TheEvent.ApiId = Db.AddApi(new ApiObject(0, Chronokeep.Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Test", "token", ""));
            TheEvent.ApiEventId = "race,2026";
            Db.UpdateEvent(TheEvent);
            var d = AddRaceDistance();
            AddRunner(d, "1");
            AddRunner(d, "2");
            int[] reads = [ReadAt(Chip("1"), 1500).ReadId, ReadAt(Chip("2"), 1600).ReadId];
            var store = Chronokeep.Test.MemStore.MemStoreTestBase.CreateStore(Db);
            Rescore.WebsiteCleared(TheEvent.Identifier);
            StartWorker(store);
            TimingWorker.Notify();
            Assert.True(WaitFor(() => store.GetTimingResults(TheEvent.Identifier).Count(r => r.Place > 0) == 2), "The reads were never scored.");
            List<TimeResult> all = store.GetTimingResults(TheEvent.Identifier);
            all.ForEach(r => r.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            store.SetUploadedTimingResults(all);
            return (store, reads, store.GetApi(TheEvent.ApiId)!);
        }

        [Fact]
        public async Task Removing_an_uploaded_finisher_takes_them_off_the_website_at_the_next_upload()
        {
            using Chronokeep.Test.Network.FakeApiServer server = new();
            var (store, _, api) = SetupStore(server);
            Event ev = store.GetCurrentEvent()!;

            store.RemoveParticipantEntries([store.GetParticipants(ev.Identifier).Single(p => p.Bib == "1")]);
            store.ResetTimingResultsEvent(ev.Identifier);
            TimingWorker.ResetDictionaries();
            TimingWorker.Notify();
            Assert.True(WaitFor(() => store.GetTimingResults(ev.Identifier).Any(r => r.Bib == "2" && r.Place == 1)));
            Thread.Sleep(300);
            await Rescore.ClearOutOfDate(ev, api, ["race", "2026"], store);

            Assert.Equal("results/delete", Assert.Single(server.Requests).Path);
        }

        [Fact]
        public void Shutdown_ends_the_loop()
        {
            SetupEvent();
            StartWorker();

            TimingWorker.Shutdown();
            TimingWorker.Notify();

            Assert.True(thread!.Join(TimeSpan.FromSeconds(5)), "The worker didn't stop.");
        }

        [Fact]
        public void A_pass_that_fails_doesnt_stop_scoring()
        {
            SetupEvent();
            var d = AddRaceDistance();
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1500);
            IdbInterface failingOnce = FailOnceDatabase.Wrap(Db, nameof(IdbInterface.UnprocessedReadsExist));
            StartWorker(failingOnce);

            TimingWorker.Notify();
            Thread.Sleep(300);
            TimingWorker.Notify();

            Assert.True(WaitFor(() => Results().Count == 1), "Scoring stopped for good after one failed pass.");
            Assert.True(thread!.IsAlive);
        }

        private void SetupUploaded(Chronokeep.Test.Network.FakeApiServer server)
        {
            server.Responder = _ => (System.Net.HttpStatusCode.OK, """{"count":0}""");
            SetupEvent(TimingConstants.EVENT_TYPE_TIME, e => e.CommonStartFinish = true);
            // What was sent is kept between tests, and every test's event has the same id.
            Rescore.WebsiteCleared(TheEvent.Identifier);
            int api = Db.AddApi(new ApiObject(0, Chronokeep.Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Test", "token", ""));
            TheEvent.ApiId = api;
            TheEvent.ApiEventId = "race,2026";
            Db.UpdateEvent(TheEvent);
            var d = AddRaceDistance(configure: x => x.EndSeconds = 86400);
            AddRunner(d, "1");
            ReadAt(Chip("1"), 5);
            ReadAt(Chip("1"), 4000);
            StartWorker();
            TimingWorker.Notify();
            Assert.True(WaitFor(() => LapsFor("1").Count == 1 && LapsFor("1")[0].Place == 1), "The first lap wasn't scored.");
            // Results with new places are marked to be uploaded after they're saved, which would undo marking them below.
            Assert.True(WaitFor(() => CallCount("NetworkUpdateResults") > 0), "The first pass never finished.");
            List<TimeResult> all = Results();
            all.ForEach(r => r.Uploaded = TimingConstants.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(all);
        }

        [Fact]
        public void A_late_read_scores_everything_again_and_uploads_what_changed()
        {
            using Chronokeep.Test.Network.FakeApiServer server = new();
            SetupUploaded(server);

            ReadAt(Chip("1"), 2000);
            TimingWorker.ResetDictionaries();
            TimingWorker.Notify();

            Assert.True(WaitFor(() => LapsFor("1").Count == 2), "The late lap wasn't scored.");
            Assert.True(WaitFor(() => LapsFor("1").All(r => !r.IsUploaded())), "Laps weren't marked to be uploaded again.");
            Thread.Sleep(400);
            // Their start is the same, so it isn't uploaded again.
            Assert.True(Assert.Single(Results(), r => r.SegmentId != TimingConstants.SEGMENT_FINISH).IsUploaded());
            // The first lap is replaced and the second is new, so nothing has to be taken down.
            Assert.DoesNotContain(server.Requests, r => r.Path == "results/delete");
            Assert.False(Rescore.HasGone(TheEvent, Db));
        }

        [Fact]
        public void A_late_read_that_changes_nothing_leaves_the_website_alone()
        {
            using Chronokeep.Test.Network.FakeApiServer server = new();
            SetupUploaded(server);

            ChipRead late = ReadAt(Chip("1"), 30);      // inside the ignore period after their start
            late = Db.GetChipReads(TheEvent.Identifier).Single(r => r.ReadId == late.ReadId);
            TheEvent.StartWindow = 10;
            Db.UpdateEvent(TheEvent);
            Db.SetStartOptions(TheEvent);
            TimingWorker.ResetDictionaries();
            TimingWorker.Notify();

            Assert.True(WaitFor(() => ReadById(late.ReadId).Status == TimingConstants.CHIPREAD_STATUS_WITHINIGN), "The late read wasn't scored.");
            Thread.Sleep(400);
            Assert.DoesNotContain(server.Requests, r => r.Path == "results/delete");
            Assert.All(Results(), r => Assert.True(r.IsUploaded()));
        }
    }

    /// <summary>A database that throws the first time one method is called, then works normally.</summary>
    public class FailOnceDatabase : DispatchProxy
    {
        private IdbInterface inner = null!;
        private string failing = "";
        private bool failed;

        internal static IdbInterface Wrap(IdbInterface inner, string method)
        {
            IdbInterface proxy = Create<IdbInterface, FailOnceDatabase>();
            FailOnceDatabase self = (FailOnceDatabase)(object)proxy;
            self.inner = inner;
            self.failing = method;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (!failed && targetMethod!.Name == failing)
            {
                failed = true;
                throw new InvalidOperationException("Database is busy.");
            }
            try
            {
                return targetMethod!.Invoke(inner, args);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                throw e.InnerException;
            }
        }
    }
}
