using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.MemStore;
using Chronokeep.Test.Network;
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using System.Net;
using System.Text.Json;
using MemStoreType = Chronokeep.MemStore.MemStore;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Scores and uploads the way the program does, to a stand-in for the website that keeps results the way it does: by
    /// person, location and occurrence, with each person's details kept once.
    /// </summary>
    public abstract class UploadTestBase : RoutineTestBase
    {
        private static readonly string[] EVENT_IDS = ["race", "2026"];
        private readonly FakeApiServer server = new();
        private readonly MemStoreType store;
        private readonly Lock websiteLock = new();
        private ApiObject api = null!;

        protected readonly Dictionary<string, JsonElement> WebsitePeople = [];
        protected readonly Dictionary<(string Person, string Location, int Occurrence), JsonElement> Website = [];
        /// <summary>Runs once, after the website has results and before it's answered.</summary>
        protected Action? WhileUploading;
        protected int Clears;

        internal override IdbInterface ScoringDb => store;

        protected UploadTestBase()
        {
            store = MemStoreTestBase.CreateStore(Db);
            server.Responder = Answer;
        }

        public override void Dispose()
        {
            server.Dispose();
            base.Dispose();
        }

        private (HttpStatusCode, string) Answer(FakeApiServer.Request request)
        {
            if (request.Path is not ("results/add" or "results/delete")) return (HttpStatusCode.OK, """{"count":0}""");
            JsonElement body = JsonDocument.Parse(request.Body).RootElement;
            int count = 0;
            lock (websiteLock)
            {
                if (request.Path == "results/delete")
                {
                    Clears++;
                    string distance = body.TryGetProperty("distance", out JsonElement only) ? only.GetString() ?? "" : "";
                    foreach (string id in WebsitePeople.Where(x => distance == "" || Text(x.Value, "distance") == distance).Select(x => x.Key).ToList())
                    {
                        WebsitePeople.Remove(id);
                        foreach ((string, string, int) key in Website.Keys.Where(x => x.Person == id).ToList()) Website.Remove(key);
                    }
                    return (HttpStatusCode.OK, """{"count":0}""");
                }
                foreach (JsonElement result in body.GetProperty("results").EnumerateArray())
                {
                    count++;
                    WebsitePeople[Text(result, "person_id")] = result;
                    Website[(Text(result, "person_id"), Text(result, "location"), result.GetProperty("occurence").GetInt32())] = result;
                }
            }
            Action? during = WhileUploading;
            WhileUploading = null;
            during?.Invoke();
            return (HttpStatusCode.OK, $$"""{"count":{{count}}}""");
        }

        protected static string Text(JsonElement result, string name) => result.GetProperty(name).GetString() ?? "";

        /// <summary>What's on the website, such as "2 Finish 5K", in order.</summary>
        protected List<string> OnWebsite() => [.. Website.Values.Select(x => $"{Text(x, "bib")} {Text(x, "segment")} {Text(x, "distance")}").Order()];

        internal void SetupLinked(int type, Action<Event>? configure = null)
        {
            store.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, "XYZ");
            api = store.GetApi(store.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Test", "token", "")))!;
            SetupEvent(type, e =>
            {
                e.ApiId = api.Identifier;
                e.ApiEventId = string.Join(',', EVENT_IDS);
                configure?.Invoke(e);
            });
            Rescore.WebsiteCleared(TheEvent.Identifier);
        }

        /// <summary>Runs one TimingWorker pass, with what it does about uploaded results.</summary>
        protected void Score()
        {
            Dictionary<(int, int, int, string), string>? uploaded = Rescore.Needed(TheEvent, store, BuildDictionary())
                ? Rescore.GetUploaded(TheEvent, store) : null;
            switch (TheEvent.EventType)
            {
                case TC.EVENT_TYPE_DISTANCE: ProcessDistance(); break;
                case TC.EVENT_TYPE_TIME: ProcessTime(); break;
                case TC.EVENT_TYPE_BACKYARD_ULTRA: ProcessBackyard(); break;
                default: ProcessMixed(); break;
            }
            if (uploaded != null) Rescore.KeepUploaded(TheEvent, store, uploaded);
            Rescore.CheckSent(TheEvent, store);
        }

        protected async Task Upload()
        {
            await Rescore.ClearOutOfDate(TheEvent, api, EVENT_IDS, store);
            List<TimeResult> results = store.GetNonUploadedResults(TheEvent.Identifier);
            results.RemoveAll(x => !ApiController.IsReady(x));
            if (results.Count > 0) await ApiController.UploadResults(results, api, EVENT_IDS, store, null, null, TheEvent);
        }
    }
}
