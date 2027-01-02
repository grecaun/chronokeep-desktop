/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Agents.Changes
{
    /// <summary>Sends an agent's changes to the copy of the program that's open, since only that one changes anything.</summary>
    /// <param name="database">Checked first, so an agent that isn't allowed to change anything is told why.</param>
    internal sealed class ChangeSender(AgentDatabase database, string pipe)
    {
        internal static TimeSpan ConnectWait { get; set; } = TimeSpan.FromSeconds(5);
        // Chronokeep can be busy for a while after a big change.
        internal static TimeSpan AnswerWait { get; set; } = TimeSpan.FromSeconds(60);

        // Agents can ask for several changes at once. They're sent one at a time, so none of them gives up waiting for the others.
        private readonly SemaphoreSlim sending = new(1);

        internal async Task<string> Send(string action, int eventId, string agent, object arguments, CancellationToken cancellation)
        {
            await sending.WaitAsync(cancellation);
            try
            {
                return await SendNow(action, eventId, agent, arguments, cancellation);
            }
            finally
            {
                sending.Release();
            }
        }

        private async Task<string> SendNow(string action, int eventId, string agent, object arguments, CancellationToken cancellation)
        {
            database.CheckCanChange();
            await using NamedPipeClientStream client = new(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await client.ConnectAsync((int)ConnectWait.TotalMilliseconds, cancellation);
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                throw new AgentException("Nothing was changed, because Chronokeep isn't open with this database. Ask the user to open Chronokeep and the event, then try again. Backups can't be changed.");
            }
            ChangeAnswer? answer;
            try
            {
                using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                waiting.CancelAfter(AnswerWait);
                await ChangePipe.WriteLine(client, JsonSerializer.Serialize(new ChangeRequest(action, eventId, agent, JsonSerializer.SerializeToElement(arguments))), waiting.Token);
                answer = JsonSerializer.Deserialize<ChangeAnswer>(await ChangePipe.ReadLine(client, waiting.Token));
            }
            catch (Exception e) when (e is IOException or JsonException || (e is OperationCanceledException && !cancellation.IsCancellationRequested))
            {
                throw new AgentException("Chronokeep didn't answer, so the change may or may not have been made. Look at the event before trying again.");
            }
            return answer is { Made: true } ? answer.Message : throw new AgentException(answer?.Message ?? "Nothing was changed.");
        }
    }
}
