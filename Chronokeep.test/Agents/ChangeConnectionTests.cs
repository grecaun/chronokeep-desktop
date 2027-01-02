using Chronokeep.Agents;
using Chronokeep.Agents.Changes;
using Chronokeep.Constants;
using Chronokeep.Helpers;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.IO.Pipelines;
using System.IO.Pipes;
using PipeOptions = System.IO.Pipes.PipeOptions;

namespace Chronokeep.Test.Agents
{
    /// <summary>An agent's copy of the program sending changes to the one that's open.</summary>
    public class ChangeConnectionTests : AgentTestBase
    {
        private string PipeName => ChangePipe.NameFor(DbPath);

        public ChangeConnectionTests()
        {
            Db.SetAppSetting(Settings.AI_CHANGES, Settings.SETTING_TRUE);
            ChangeSender.ConnectWait = TimeSpan.FromSeconds(1);
        }

        public override void Dispose()
        {
            ChangeSender.ConnectWait = TimeSpan.FromSeconds(5);
            ChangeSender.AnswerWait = TimeSpan.FromSeconds(60);
            base.Dispose();
            GC.SuppressFinalize(this);
        }

        private Task<string> Send(string bib = "1") => new ChangeSender(Reader, PipeName).Send("mark_dns", 7, "Agent", new MarkDnsArguments(bib), TestContext.Current.CancellationToken);

        [Fact]
        public async Task A_change_gets_there_and_the_answer_comes_back()
        {
            List<ChangeRequest> got = [];
            using ChangeListener listener = new(PipeName, request =>
            {
                got.Add(request);
                return Task.FromResult(new ChangeAnswer(true, "Changed “it”.\nAll of it."));
            });

            Assert.Equal("Changed “it”.\nAll of it.", await Send());
            await Send("2");

            Assert.Equal(("mark_dns", 7, "Agent"), (got[0].Action, got[0].EventId, got[0].Agent));
            Assert.Equal("2", got[1].Arguments.GetProperty("Bib").GetString());
        }

        [Fact]
        public async Task Changes_sent_together_are_made_one_at_a_time()
        {
            int making = 0, most = 0;
            using ChangeListener listener = new(PipeName, async _ =>
            {
                most = Math.Max(most, Interlocked.Increment(ref making));
                await Task.Delay(20);
                Interlocked.Decrement(ref making);
                return new(true, "Done.");
            });
            ChangeSender.ConnectWait = TimeSpan.FromSeconds(10);

            Assert.All(await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Send(i.ToString()))), x => Assert.Equal("Done.", x));

            Assert.Equal(1, most);
        }

        [Fact]
        public async Task A_refusal_or_an_error_is_passed_on_and_the_next_change_still_works()
        {
            Queue<Func<ChangeAnswer>> answers = new([() => throw new AgentException("Close the page."), () => throw new InvalidOperationException("secret detail"), () => new(true, "Done.")]);
            using ChangeListener listener = new(PipeName, _ => Task.FromResult(answers.Dequeue()()));

            Assert.Equal("Close the page.", (await Assert.ThrowsAsync<AgentException>(() => Send())).Message);
            string error = (await Assert.ThrowsAsync<AgentException>(() => Send())).Message;
            Assert.Contains("Something went wrong", error);
            Assert.DoesNotContain("secret", error);
            Assert.Equal("Done.", await Send());
        }

        [Fact]
        public async Task Something_that_is_not_a_request_does_not_stop_it()
        {
            using ChangeListener listener = new(PipeName, _ => Task.FromResult(new ChangeAnswer(true, "Done.")));
            CancellationToken cancel = TestContext.Current.CancellationToken;
            await using (NamedPipeClientStream other = new(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await other.ConnectAsync(5000, cancel);
                await ChangePipe.WriteLine(other, "hello", cancel);
                Assert.Contains("may be another version", await ChangePipe.ReadLine(other, cancel));
            }

            ChangeSender.ConnectWait = TimeSpan.FromSeconds(10);
            Assert.Equal("Done.", await Send());
        }

        [Fact]
        public async Task An_agent_is_told_when_the_program_is_closed()
        {
            Assert.Contains("isn't open", (await Assert.ThrowsAsync<AgentException>(() => Send())).Message);

            ChangeListener listener = new(PipeName, _ => Task.FromResult(new ChangeAnswer(true, "Done.")));
            Assert.Equal("Done.", await Send());
            listener.Dispose();
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.Contains("isn't open", (await Assert.ThrowsAsync<AgentException>(() => Send())).Message);
        }

        [Fact]
        public async Task An_agent_is_told_when_there_is_no_answer()
        {
            ChangeSender.AnswerWait = TimeSpan.FromMilliseconds(300);
            using ChangeListener listener = new(PipeName, async _ =>
            {
                await Task.Delay(1000);
                return new(true, "Done.");
            });

            Assert.Contains("may or may not", (await Assert.ThrowsAsync<AgentException>(() => Send())).Message);
        }

        [Fact]
        public async Task With_only_viewing_on_a_change_is_never_sent()
        {
            bool sent = false;
            using ChangeListener listener = new(PipeName, _ =>
            {
                sent = true;
                return Task.FromResult(new ChangeAnswer(true, "Done."));
            });
            Db.SetAppSetting(Settings.AI_CHANGES, Settings.SETTING_FALSE);

            Assert.Contains("Let AI Agents Make Changes", (await Assert.ThrowsAsync<AgentException>(() => Send())).Message);
            Assert.False(sent);
        }

        [Fact]
        public void A_backup_has_a_different_pipe_than_the_programs_database()
        {
            string program = Path.Combine(ProgramFolders.Data, Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);

            Assert.Equal(ChangePipe.ForProgram, ChangePipe.NameFor(program));
            Assert.NotEqual(ChangePipe.ForProgram, ChangePipe.NameFor(Path.Combine(ProgramFolders.Data, "2026-06-15-backup-Chronokeep.sqlite")));
            Assert.True(OperatingSystem.IsWindows() || ChangePipe.NameFor($"/{new string('a', 200)}/Chronokeep.sqlite").Length < 100);
        }

        [Fact]
        public async Task Claude_can_make_a_change_with_a_tool()
        {
            SetupEvent();
            ChangeRequest? got = null;
            using ChangeListener listener = new(PipeName, request =>
            {
                got = request;
                return Task.FromResult(new ChangeAnswer(true, "Moved 2."));
            });
            CancellationToken cancel = TestContext.Current.CancellationToken;
            Pipe toServer = new(), toClient = new();
            await using StreamServerTransport serverSide = new(toServer.Reader.AsStream(), toClient.Writer.AsStream());
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            Task serving = AgentServer.Serve(serverSide, Reader, PipeName, stop.Token);
            McpClientOptions options = new() { ClientInfo = new() { Name = "claude-code", Version = "3.0" } };
            await using (McpClient client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), options, cancellationToken: cancel))
            {
                CallToolResult result = await client.CallToolAsync("change_distance", new Dictionary<string, object?> { ["eventId"] = TheEvent.Identifier, ["bibs"] = new[] { "1", "2" }, ["distance"] = "Early" }, cancellationToken: cancel);

                Assert.Equal("Moved 2.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
            }
            await stop.CancelAsync();
            await serving.ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10), cancel);

            Assert.Equal(("change_distance", TheEvent.Identifier, "claude-code 3.0"), (got!.Action, got.EventId, got.Agent));
            Assert.Equal(2, got.Arguments.GetProperty("Bibs").GetArrayLength());
        }
    }
}
