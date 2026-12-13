using Chronokeep.Agents;
using Chronokeep.Constants;
using Chronokeep.Objects;
using Chronokeep.Test.Timing;
using System.Text.Json;
using Constant = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>Scores races the way the program does, then asks about them the way an AI agent does.</summary>
    public abstract class AgentTestBase : RoutineTestBase
    {
        private AgentDatabase? database;
        private AgentTools? tools;

        internal AgentDatabase Reader => database ??= new AgentDatabase(DbPath);
        internal AgentTools Tools => tools ??= new AgentTools(Reader);

        protected AgentTestBase()
        {
            Db.SetAppSetting(Settings.AI_AGENTS, Settings.SETTING_TRUE);
        }

        public override void Dispose()
        {
            database?.Dispose();
            base.Dispose();
        }

        internal static JsonElement Read(string answer) => JsonDocument.Parse(answer).RootElement;

        internal List<Problem> Problems() => Reader.Race(null).Problems;

        internal List<Problem> Problems(string kind) => Problems().FindAll(p => p.Kind == kind);

        /// <summary>The only problem of a kind.</summary>
        internal Problem Problem(string kind) => Assert.Single(Problems(kind));

        /// <summary>A start 5 seconds after the gun and a finish.</summary>
        internal ChipRead Run(string bib, double finishSeconds)
        {
            ReadAt(Chip(bib), 5, Constant.LOCATION_START);
            return ReadAt(Chip(bib), finishSeconds);
        }

        internal int AddLocation(string name, int crossings = 1, int ignoreWithin = 0) =>
            Db.AddTimingLocation(new TimingLocation(0, TheEvent.Identifier, name, crossings, ignoreWithin));

        internal void AddSegment(Distance distance, int location, string name, double miles, int crossing = 1) =>
            Db.AddSegment(new Segment(TheEvent.Identifier, distance.Identifier, location, crossing, 0, miles, Constants.Distances.MILES, name, "", ""));
    }
}
