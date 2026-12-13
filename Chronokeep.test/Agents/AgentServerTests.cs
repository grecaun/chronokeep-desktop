using Chronokeep.Agents;
using Chronokeep.Helpers;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Diagnostics;
using System.IO.Pipelines;

namespace Chronokeep.Test.Agents
{
    /// <summary>An agent connecting and asking, the way Claude Code does.</summary>
    public class AgentServerTests : AgentTestBase
    {
        private static readonly string[] Expected = ["find_problems", "get_event", "get_person", "list_events", "list_people", "list_reads", "list_results"];

        private async Task Connected(Func<McpClient, Task> ask)
        {
            CancellationToken cancel = TestContext.Current.CancellationToken;
            Pipe toServer = new(), toClient = new();
            using AgentDatabase database = new(DbPath);
            await using StreamServerTransport serverSide = new(toServer.Reader.AsStream(), toClient.Writer.AsStream());
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            Task serving = AgentServer.Serve(serverSide, database, stop.Token);
            await using (McpClient client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: cancel))
            {
                await ask(client);
            }
            await stop.CancelAsync();
            await serving.ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10), cancel);
        }

        private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

        [Fact]
        public async Task An_agent_can_find_and_explain_a_problem()
        {
            SetupEvent();
            AddRunner(AddRaceDistance(), "7", "Sam");
            ReadAt(Chip("7"), 5, Constants.Timing.LOCATION_START);
            ProcessDistance();

            await Connected(async client =>
            {
                CancellationToken cancel = TestContext.Current.CancellationToken;
                IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: cancel);
                Assert.Equal(Expected, tools.Select(t => t.Name).Order());
                Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
                Assert.All(tools, t => Assert.False(string.IsNullOrEmpty(t.Description)));

                string problems = Text(await client.CallToolAsync("find_problems", new Dictionary<string, object?> { ["eventId"] = TheEvent.Identifier }, cancellationToken: cancel));
                Assert.Contains("Sam Bib7 (bib 7) has no finish", problems);

                string person = Text(await client.CallToolAsync("get_person", new Dictionary<string, object?> { ["bib"] = "7" }, cancellationToken: cancel));
                Assert.Contains("not timed", person);
            });
        }

        [Fact]
        public async Task An_agent_is_told_when_it_is_turned_off()
        {
            Db.SetAppSetting(Constants.Settings.AI_AGENTS, Constants.Settings.SETTING_FALSE);

            await Connected(async client =>
            {
                CallToolResult result = await client.CallToolAsync("list_events", cancellationToken: TestContext.Current.CancellationToken);

                Assert.True(result.IsError);
                Assert.Contains("Let AI agents check results", Text(result));
            });
        }

        [Fact]
        public void The_database_is_the_programs_unless_another_is_given()
        {
            Assert.True(AgentServer.IsRequested(["--mcp"]));
            Assert.False(AgentServer.IsRequested(["safe"]));
            Assert.Equal(Path.Combine(ProgramFolders.Data, Chronokeep.UI.MainWindow.DATABASE_FILE_NAME), AgentServer.DatabasePath(["--mcp"]));
            Assert.Equal(DbPath, AgentServer.DatabasePath(["--mcp", "--database", DbPath]));
        }

        [Fact]
        public void The_setup_command_starts_this_program_for_an_agent()
        {
            Assert.Equal($"claude mcp add --scope user chronokeep -- \"{Environment.ProcessPath}\" --mcp", AgentServer.SetupCommand());
        }

        [Fact]
        public void A_copy_an_agent_started_does_not_count_as_the_program_already_running()
        {
            if (OperatingSystem.IsWindows()) return;
            using Process forAgent = Process.Start("/bin/sh", ["-c", "sleep 30; true", "chronokeep", "--mcp"]);
            using Process normal = Process.Start("/bin/sh", ["-c", "sleep 30; true", "chronokeep"]);
            try
            {
                Assert.True(SingleInstance.IsForAgent(forAgent.Id));
                Assert.False(SingleInstance.IsForAgent(normal.Id));
            }
            finally
            {
                forAgent.Kill(true);
                normal.Kill(true);
            }
        }
    }
}
