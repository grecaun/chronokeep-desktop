using Chronokeep.Agents;
using Chronokeep.Agents.Changes;
using Chronokeep.Constants;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using System.Text.Json;

namespace Chronokeep.Test.Agents
{
    /// <summary>An event that's open in the program, with agents allowed to change it.</summary>
    public abstract class ChangeTestBase : UiTestBase
    {
        private readonly string data;
        internal Event Race { get; }
        internal Distance FiveK { get; }
        internal Distance Early { get; }
        /// <summary>The page that's showing.</summary>
        protected object? Page { get; set; }
        /// <summary>The other windows that are open.</summary>
        protected List<object> Windows { get; } = [];
        internal AgentChanges Changes { get; }

        protected ChangeTestBase()
        {
            data = Path.Combine(Path.GetDirectoryName(DbPath)!, "data");
            Directory.CreateDirectory(data);
            ProgramFolders.DataOverride = data;
            Db.SetAppSetting(Settings.AI_AGENTS, Settings.SETTING_TRUE);
            Db.SetAppSetting(Settings.AI_CHANGES, Settings.SETTING_TRUE);
            AddEvent("Big Race", makeCurrent: true);
            Race = Db.GetCurrentEvent()!;
            Race.StartSeconds = 8 * 3600;
            Race.StartMilliseconds = 0;
            Db.UpdateEvent(Race);
            FiveK = AddDistance(Race.Identifier);
            Early = AddDistance(Race.Identifier, "5K Early");
            Changes = new(MainWindow, Db, () => Page, () => Windows);
        }

        public override void Dispose()
        {
            ProgramFolders.DataOverride = null;
            base.Dispose();
            GC.SuppressFinalize(this);
        }

        internal static ChangeRequest Request(string action, int eventId, object arguments) =>
            new(action, eventId, "Test Agent 1.0", JsonSerializer.SerializeToElement(arguments));

        /// <summary>Makes a change and gives what the agent's told.</summary>
        internal string Make(string action, object arguments)
        {
            ChangeAnswer answer = Changes.Make(Request(action, Race.Identifier, arguments));
            Assert.True(answer.Made);
            return answer.Message;
        }

        /// <summary>Asks for a change that's refused, checks that nothing was logged or scored again, and gives why.</summary>
        internal string Refused(string action, object arguments)
        {
            string log = Log();
            int scored = MainWindow.NotifyTimingWorkerCalls;
            string output = Assert.Throws<AgentException>(() => Changes.Make(Request(action, Race.Identifier, arguments))).Message;
            Assert.Equal(log, Log());
            Assert.Equal(scored, MainWindow.NotifyTimingWorkerCalls);
            return output;
        }

        protected static string Log() => File.Exists(ChangeLog.FilePath) ? File.ReadAllText(ChangeLog.FilePath) : "";

        internal Participant Runner(string bib, string first = "Sam", string last = "Runner") => AddParticipant(Race.Identifier, FiveK, bib, first, last);

        internal Participant Saved(string bib) => Assert.Single(SavedDb.GetParticipants(Race.Identifier), p => p.Bib == bib);

        internal ChipRead Read(string bib, int seconds, int location = Constants.Timing.LOCATION_FINISH, int status = Constants.Timing.CHIPREAD_STATUS_NONE)
        {
            ChipRead read = new(Race.Identifier, location, bib, EventDates.Parse(Race.Date).AddHours(8).AddSeconds(seconds), status);
            read.ReadId = Db.AddChipRead(read);
            return read;
        }

        internal ChipRead SavedRead(int id) => Assert.Single(SavedDb.GetChipReads(Race.Identifier), r => r.ReadId == id);

        internal int AddLocation(string name, int crossings = 1) => Db.AddTimingLocation(new TimingLocation(-1, Race.Identifier, name, crossings, 600));
    }
}
