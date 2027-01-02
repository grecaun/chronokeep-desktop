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
using Chronokeep.Helpers;
using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.Agents.Changes
{
    /// <summary>
    /// Waits for changes from AI agents while the program is open. They're made one at a time, in the order they come.
    /// </summary>
    internal sealed class ChangeListener : IDisposable
    {
        // How long the other copy has to send its request once it connects.
        private static readonly TimeSpan SendWait = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan RetryWait = TimeSpan.FromSeconds(5);

        private readonly CancellationTokenSource stop = new();

        /// <param name="pipe">The pipe's name, see <see cref="ChangePipe"/>.</param>
        /// <param name="make">Makes a change and says what happened.</param>
        internal ChangeListener(string pipe, Func<ChangeRequest, Task<ChangeAnswer>> make)
        {
            CancellationToken cancellation = stop.Token;
            _ = Task.Run(() => Listen(pipe, make, cancellation), cancellation);
        }

        private static async Task Listen(string pipe, Func<ChangeRequest, Task<ChangeAnswer>> make, CancellationToken cancellation)
        {
            // The next one is opened before the last one's closed. Otherwise whoever connected in between would be dropped.
            NamedPipeServerStream? next = null;
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    await using NamedPipeServerStream server = next ?? Open(pipe);
                    next = null;
                    await server.WaitForConnectionAsync(cancellation);
                    next = Open(pipe);
                    using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    reading.CancelAfter(SendWait);
                    string line = await ChangePipe.ReadLine(server, reading.Token);
                    await ChangePipe.WriteLine(server, JsonSerializer.Serialize(await Answer(line, make)), cancellation);
                    if (OperatingSystem.IsWindows())
                    {
                        // Closing a pipe on Windows throws away what hasn't been read yet.
                        server.WaitForPipeDrain();
                    }
                }
                catch (OperationCanceledException)
                {
                    // Either the program is closing, or whoever connected never sent anything.
                }
                catch (Exception e)
                {
                    Log.E("Agents.ChangeListener", $"Error talking to an AI agent. {e.Message}");
                    await Task.Delay(RetryWait, cancellation).ContinueWith(_ => { }, TaskScheduler.Default);
                }
            }
            if (next != null)
            {
                await next.DisposeAsync();
            }
        }

        private static NamedPipeServerStream Open(string pipe) =>
            new(pipe, PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        private static async Task<ChangeAnswer> Answer(string line, Func<ChangeRequest, Task<ChangeAnswer>> make)
        {
            try
            {
                ChangeRequest? request = JsonSerializer.Deserialize<ChangeRequest>(line);
                return request == null ? new(false, "Nothing was asked for.") : await make(request);
            }
            catch (AgentException e)
            {
                return new(false, e.Message);
            }
            catch (JsonException)
            {
                return new(false, "Chronokeep couldn't read what was sent. The agent's copy may be another version, so reconnect it.");
            }
            catch (Exception e)
            {
                Log.E("Agents.ChangeListener", $"Error making a change for an AI agent. {e}");
                return new(false, "Something went wrong in Chronokeep. Check whether the change was made before trying again.");
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }
}
