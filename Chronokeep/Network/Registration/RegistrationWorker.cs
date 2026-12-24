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

using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Objects.Registration;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Participant = Chronokeep.Objects.Registration.Participant;

namespace Chronokeep.Network.Registration
{
    /// <summary>
    /// The server the Chronokeep Registration app connects to for adding and updating participants.
    /// </summary>
    /// <param name="database">The database to read and save participants in.</param>
    /// <param name="mWindow">The main window, told when participants change.</param>
    /// <param name="listenAddress">The address to listen on. Defaults to every address.</param>
    /// <param name="port">The port to listen on. Defaults to the program's TCP port.</param>
    public partial class RegistrationWorker(IdbInterface database, IMainWindow mWindow, IPAddress? listenAddress = null, int? port = null)
    {
        private bool running;
        private bool keepalive;

        private readonly Lock threadLock = new();

        private Socket? server;
        private Event? theEvent;
        private bool updateDistanceDictionary = true;
        private readonly List<Socket> clients = [];
        private readonly List<Socket> readList = [];
        // Each client has its own queue and thread for sending, so one that stops listening doesn't hold up the rest.
        private readonly Dictionary<Socket, BlockingCollection<string>> sendQueues = [];
        private readonly Dictionary<Socket, Thread> senders = [];
        // Clients that couldn't be sent to, closed by the main loop.
        private readonly ConcurrentQueue<Socket> failedClients = [];
        private const int SendTimeout = 5000;
        private readonly Dictionary<Socket, StringBuilder> bufferDictionary = [];
        private readonly Dictionary<Socket, Decoder> decoderDictionary = [];
        private readonly Dictionary<string, Distance> distanceDictionary = [];

        [GeneratedRegex(@"^[^\n]*\n")]
        private static partial Regex Msg();

        public bool IsRunning()
        {
            bool output = false;
            if (!threadLock.TryEnter(3000)) return output;
            try
            {
                // One that's been told to stop is as good as stopped.
                output = running && keepalive;
            }
            finally
            {
                threadLock.Exit();
            }
            return output;
        }

        public void Stop()
        {
            Log.D("Network.Registration.RegistrationWorker", "Instructed to stop registration.");
            if (!threadLock.TryEnter(3000)) return;
            try
            {
                keepalive = false;
            }
            finally
            {
                threadLock.Exit();
            }
        }

        public void UpdateDistances()
        {
            if (!threadLock.TryEnter(3000)) return;
            try
            {
                updateDistanceDictionary = true;
            }
            finally
            {
                threadLock.Exit();
            }
        }

        /// <summary>
        /// Opens the port the apps connect to. This is done before the thread is started, so whoever starts the server knows
        /// whether it could be.
        /// </summary>
        /// <returns>False if there's no event or the port can't be used, such as when another program has it.</returns>
        public bool Open()
        {
            theEvent = database.GetCurrentEvent();
            if (theEvent == null || theEvent.Identifier < 1)
            {
                return false;
            }
            Socket listener = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                // The port isn't shared, or another program on it could get the apps' connections without anyone knowing.
                listener.Bind(new IPEndPoint(listenAddress ?? IPAddress.Any, port ?? NetCore.GetTcpPort()));
                listener.Listen(10);
            }
            catch (Exception e)
            {
                Log.E("Network.Registration.RegistrationWorker", $"Unable to open the registration port. {e.Message}");
                listener.Close();
                return false;
            }
            if (!threadLock.TryEnter(3000))
            {
                listener.Close();
                return false;
            }
            try
            {
                keepalive = true;
                running = true;
            }
            finally
            {
                threadLock.Exit();
            }
            server = listener;
            clients.Add(listener);
            return true;
        }

        /// <summary>Answers the apps until told to stop. Opens the port first if <see cref="Open"/> hasn't been called.</summary>
        public void Run()
        {
            Log.D("Network.Registration.RegistrationWorker", "Starting Registration thread.");
            if ((server == null && !Open()) || theEvent == null)
            {
                return;
            }
            while (running)
            {
                while (failedClients.TryDequeue(out Socket? failed))
                {
                    RemoveClient(failed);
                }
                readList.Clear();
                readList.AddRange(clients);
                try
                {
                    // Half a second, so a request to stop is noticed quickly.
                    Socket.Select(readList, null, null, 500_000);
                }
                catch (Exception e)
                {
                    Log.D("Network.Registration.RegistrationWorker", $"Exception raised while using select. {e.Message}");
                    // Nothing is known to be ready, and waiting on one that isn't would stop everything.
                    readList.Clear();
                    Thread.Sleep(100);
                }
                bool update = false;
                if (threadLock.TryEnter(3000))
                {
                    try
                    {
                        update = updateDistanceDictionary;
                        updateDistanceDictionary = false;
                    }
                    finally
                    {
                        threadLock.Exit();
                    }
                }
                if (update)
                {
                    distanceDictionary.Clear();
                    foreach (Distance d in database.GetDistances(theEvent.Identifier))
                    {
                        distanceDictionary[d.Name] = d;
                    }
                    SendParticipants(theEvent);
                }
                foreach (Socket sock in readList)
                {
                    if (sock == server)
                    {
                        Log.D("Network.Registration.RegistrationWorker", "New incoming connection to registration.");
                        try
                        {
                            AddClient(sock.Accept());
                        }
                        catch (Exception e)
                        {
                            Log.E("Network.Registration.RegistrationWorker", $"Error accepting a connection. {e.Message}");
                        }
                    }
                    else
                    {
                        byte[] recvd = new byte[4096];
                        try
                        {
                            int numRecvd = sock.Receive(recvd);
                            if (numRecvd == 0)
                            {
                                Log.D("Network.Registration.RegistrationWorker", "Client disconnected.");
                                RemoveClient(sock);
                            }
                            else
                            {
                                // A letter can be split between two receives, so the decoder keeps the first part of it.
                                char[] decoded = new char[Encoding.UTF8.GetMaxCharCount(numRecvd)];
                                string msg = new(decoded, 0, decoderDictionary[sock].GetChars(recvd, 0, numRecvd, decoded, 0));
                                StringBuilder buffer = bufferDictionary[sock];
                                buffer.Append(msg);
                                Log.D("Network.Registration.RegistrationWorker", $"Message received: {msg.Trim()}");
                                Match m = Msg().Match(buffer.ToString());
                                while (m.Success)
                                {
                                    buffer.Remove(m.Index, m.Length);
                                    string message = m.Value;
                                    try
                                    {
                                        Request res = JsonSerializer.Deserialize<Request>(message)!;
                                        switch (res.Command)
                                        {
                                            case Request.CONNECT:
                                                Log.D("Network.Registration.RegistrationWorker", "Received connect message.");
                                                AppSetting nameSetting = database.GetAppSetting(Constants.Settings.SERVER_NAME)!;
                                                string nameString = nameSetting.Value;
                                                SendMessage(sock, JsonSerializer.Serialize(new ConnectionSuccessfulResponse
                                                {
                                                    Name = nameString,
                                                    Type = Constants.Network.CHRONOKEEP_REGISTRATION_TYPE,
                                                    Version = Constants.Network.CHRONOKEEP_REGISTRATION_VERS
                                                }));
                                                break;
                                            case Request.GET_PARTICIPANTS:
                                                Log.D("Network.Registration.RegistrationWorker", "Received get participant message.");
                                                SendMessage(sock, JsonSerializer.Serialize(new ParticipantsResponse
                                                {
                                                    Participants = GetParticipants(theEvent),
                                                    Distances = GetDistances(),
                                                }));
                                                break;
                                            case Request.ADD_PARTICIPANT:
                                                Log.D("Network.Registration.RegistrationWorker", "Received add participant message.");
                                                try
                                                {
                                                    ModifyParticipant addReq = JsonSerializer.Deserialize<ModifyParticipant>(message)!;
                                                    Format(addReq.Participant, theEvent);
                                                    if (distanceDictionary.TryGetValue(addReq.Participant.Distance, out Distance? oDist))
                                                    {
                                                        Objects.Participant newPart = new(
                                                            addReq.Participant.FirstName,
                                                            addReq.Participant.LastName,
                                                            "", // street
                                                            "", // city
                                                            "", // state
                                                            "", // zip
                                                            addReq.Participant.Birthdate,
                                                            new EventSpecific(
                                                                theEvent.Identifier,
                                                                oDist.Identifier,
                                                                addReq.Participant.Distance,
                                                                addReq.Participant.Bib,
                                                                addReq.Participant.CheckedIn ? 1 : 0,
                                                                "", // comments
                                                                "", // owes
                                                                "", // other
                                                                false,
                                                                addReq.Participant.SmsEnabled,
                                                                "",
                                                                ""
                                                                ),
                                                            "", // email
                                                            "", // phone
                                                            addReq.Participant.Mobile,
                                                            "", // parent
                                                            "", // country
                                                            "", // street2
                                                            addReq.Participant.Gender,
                                                            "", // emergency name
                                                            ""  // emergency phone
                                                            );
                                                        newPart.Trim();
                                                        newPart.FormatData(theEvent.UseMaleFemale);
                                                        database.AddParticipant(newPart);
                                                        ParticipantsChanged(theEvent, [newPart.Bib]);
                                                    }
                                                    else
                                                    {
                                                        SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                        {
                                                            Error = RegistrationError.DISTANCE_NOT_FOUND
                                                        }));
                                                    }
                                                }
                                                catch (Exception e)
                                                {
                                                    Log.E("Network.Registration.RegistrationWorker", $"Error deserializing json for add participant. {e.Message}");
                                                    SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                    {
                                                        Error = RegistrationError.PARTICIPANT_NOT_FOUND
                                                    }));
                                                }
                                                break;
                                            case Request.UPDATE_PARTICIPANT:
                                                Log.D("Network.Registration.RegistrationWorker", "Received update participant message.");
                                                try
                                                {
                                                    ModifyParticipant addReq = JsonSerializer.Deserialize<ModifyParticipant>(message)!;
                                                    Format(addReq.Participant, theEvent);
                                                    if (!int.TryParse(addReq.Participant.Id, out int eventSpecId))
                                                    {
                                                        eventSpecId = -1;
                                                    }
                                                    Objects.Participant updatedPart = database.GetParticipantEventSpecific(theEvent.Identifier, eventSpecId)!;
                                                    if (!updatedPart.IsSimilar(addReq.Participant))
                                                    {
                                                        SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                        {
                                                            Error = RegistrationError.PARTICIPANT_NOT_FOUND
                                                        }));
                                                    }
                                                    else if (!distanceDictionary.TryGetValue(addReq.Participant.Distance, out Distance? tDist))
                                                    {
                                                        SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                        {
                                                            Error = RegistrationError.DISTANCE_NOT_FOUND
                                                        }));
                                                    }
                                                    else
                                                    {
                                                        HashSet<string> bibs = [updatedPart.Bib, addReq.Participant.Bib.Trim()];
                                                        Change(updatedPart, addReq.Participant, tDist);
                                                        database.UpdateParticipant(updatedPart);
                                                        ParticipantsChanged(theEvent, bibs);
                                                    }
                                                }
                                                catch (Exception e)
                                                {
                                                    Log.E("Network.Registration.RegistrationWorker", $"Error deserializing json for add participant. {e.Message}");
                                                    SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                    {
                                                        Error = RegistrationError.PARTICIPANT_NOT_FOUND
                                                    }));
                                                }
                                                break;
                                            case Request.ADD_UPDATE_PARTICIPANT:
                                                Log.D("Network.Registration.RegistrationWorker", "Received add/update participant message.");
                                                try
                                                {
                                                    ModifyMultipleParticipants addReq = JsonSerializer.Deserialize<ModifyMultipleParticipants>(message)!;
                                                    List<Objects.Participant> newParts = [];
                                                    List<Objects.Participant> updParts = [];
                                                    HashSet<string> bibs = [];
                                                    Dictionary<(string, string, string, string), Objects.Participant> partDictionary = [];
                                                    Dictionary<string, Objects.Participant> partEsDict = [];
                                                    // Anyone removed goes first, so someone still in the race with the same details is the one found.
                                                    foreach (Objects.Participant p in database.GetParticipants(theEvent.Identifier).OrderByDescending(x => x.EventSpecific.IsRemoved))
                                                    {
                                                        partEsDict[p.EventSpecific.Identifier.ToString()] = p;
                                                        partDictionary[(p.FirstName, p.LastName, p.Birthdate, p.Distance)] = p;
                                                    }
                                                    foreach (Participant part in addReq.Participants)
                                                    {
                                                        Format(part, theEvent);
                                                        Log.D("Network.Registration.RegistrationWorker", $"Participant ID: {part.Id}");
                                                        if (!distanceDictionary.TryGetValue(part.Distance, out Distance? distance)) continue;
                                                        if (part.Id.Length < 1)
                                                        {
                                                            Log.D("Network.Registration.RegistrationWorker", $"New Part - Bib: {part.Bib}");
                                                            Objects.Participant newPart = new(
                                                                part.FirstName,
                                                                part.LastName,
                                                                "", // street
                                                                "", // city
                                                                "", // state
                                                                "", // zip
                                                                part.Birthdate,
                                                                new EventSpecific(
                                                                    theEvent.Identifier,
                                                                    distance.Identifier,
                                                                    part.Distance,
                                                                    part.Bib,
                                                                    part.CheckedIn ? 1 : 0,
                                                                    "", // comments
                                                                    "", // owes
                                                                    "", // other
                                                                    false,
                                                                    part.SmsEnabled,
                                                                    "",
                                                                    ""
                                                                ),
                                                                "", // email
                                                                "", // phone
                                                                part.Mobile,
                                                                "", // parent
                                                                "", // country
                                                                "", // street2
                                                                part.Gender,
                                                                "", // emergency name
                                                                ""  // emergency phone
                                                            );
                                                            newPart.Trim();
                                                            newPart.FormatData(theEvent.UseMaleFemale);
                                                            bibs.Add(newPart.Bib);
                                                            newParts.Add(newPart);
                                                        }
                                                        else if (part.Bib.Length > 0)
                                                        {
                                                            if (partEsDict.TryGetValue(part.Id, out Objects.Participant? updatedPart) && updatedPart.IsSimilar(part))
                                                            {
                                                                Log.D("Network.Registration.RegistrationWorker", $"Updated Part - Bib: {part.Bib}");
                                                                bibs.UnionWith([updatedPart.Bib, part.Bib.Trim()]);
                                                                Change(updatedPart, part, distance);
                                                                updParts.Add(updatedPart);
                                                            }
                                                            else if (partDictionary.TryGetValue((part.FirstName, part.LastName, part.Birthdate, part.Distance), out Objects.Participant? oldTwo))
                                                            {
                                                                Log.D("Network.Registration.RegistrationWorker", $"Updated Part2 - Bib: {part.Bib}");
                                                                bibs.UnionWith([oldTwo.Bib, part.Bib.Trim()]);
                                                                Change(oldTwo, part, distance);
                                                                updParts.Add(oldTwo);
                                                            }
                                                        }
                                                        // Without a bib their details are left alone, but they've still checked in.
                                                        else if (part.CheckedIn && partEsDict.TryGetValue(part.Id, out Objects.Participant? arrived)
                                                            && arrived.IsSimilar(part) && !arrived.IsCheckedIn)
                                                        {
                                                            arrived.EventSpecific.CheckIn();
                                                            updParts.Add(arrived);
                                                        }
                                                    }
                                                    database.AddParticipants(newParts);
                                                    database.UpdateParticipants(updParts);
                                                    ParticipantsChanged(theEvent, bibs);
                                                }
                                                catch (Exception e)
                                                {
                                                    Log.E("Network.Registration.RegistrationWorker", $"Error deserializing json for add participant. {e.Message}");
                                                    SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                    {
                                                        Error = RegistrationError.PARTICIPANT_NOT_FOUND
                                                    }));
                                                }
                                                break;
                                            case Request.DISCONNECT:
                                                Log.D("Network.Registration.RegistrationWorker", "Received disconnect message.");
                                                RemoveClient(sock);
                                                break;
                                            default:
                                                Log.D("Network.Registration.RegistrationWorker", "Unknown message received.");
                                                SendMessage(sock, JsonSerializer.Serialize(new ErrorResponse
                                                {
                                                    Error = RegistrationError.UNKNOWN_MESSAGE
                                                }));
                                                break;
                                        }
                                    }
                                    catch (Exception e)
                                    {
                                        Log.E("Network.Registration.RegistrationWorker", $"Error deserializing json. {e.Message}");
                                    }
                                    m = Msg().Match(buffer.ToString());
                                }

                            }
                        }
                        catch (Exception e)
                        {
                            Log.D("Network.Registration.RegistrationWorker", $"Error communicating with socket. {e.Message}");
                            RemoveClient(sock);
                        }
                    }
                }
                if (!threadLock.TryEnter(3000)) continue;
                try
                {
                    if (!keepalive)
                    {
                        running = false;
                        break;
                    }
                }
                finally
                {
                    threadLock.Exit();
                }
            }
            foreach (Socket sock in clients)
            {
                try
                {
                    if (sock != server)
                    {
                        SendMessage(sock, JsonSerializer.Serialize(new DisconnectResponse()));
                        FinishSending(sock);
                    }
                    sock.Close();
                }
                catch
                {
                    Log.D("Network.Registration.RegistrationWorker", "Error closing socket.");
                }
            }
            Log.D("Network.Registration.RegistrationWorker", "Thread exiting.");
        }

        private void SendParticipants(Event theEvent)
        {
            Log.D("Network.Registration.RegistrationWorker", $"Attempting to send participants message. There are {clients.Count} clients connected.");
            string message = JsonSerializer.Serialize(new ParticipantsResponse
            {
                Participants = GetParticipants(theEvent),
                Distances = GetDistances(),
            });
            foreach (Socket sock in clients.Where(sock => sock != server && sock.Connected))
            {
                SendMessage(sock, message);
            }
        }

        private List<Participant> GetParticipants(Event theEvent)
        {
            List<Participant> output = [];
            // People removed in Runsignup aren't in the race, so they can't be checked in.
            List<Objects.Participant> participants = [.. database.GetParticipants(theEvent.Identifier).Where(x => !x.EventSpecific.IsRemoved)];
            output.AddRange(participants.Select(participant => new Participant()
            {
                Id = participant.EventSpecific.Identifier.ToString(),
                Bib = participant.Bib,
                FirstName = participant.FirstName,
                LastName = participant.LastName,
                Gender = participant.Gender,
                Birthdate = Birthdates.ToShared(participant.Birthdate),
                Distance = participant.Distance,
                Mobile = participant.Mobile,
                SmsEnabled = participant.EventSpecific.SmsEnabled,
                Apparel = participant.EventSpecific.Apparel,
                CheckedIn = participant.IsCheckedIn,
            }));
            return output;
        }

        private List<string> GetDistances()
        {
            return [.. distanceDictionary.Keys];
        }

        private void AddClient(Socket sock)
        {
            BlockingCollection<string> queue = [];
            clients.Add(sock);
            bufferDictionary[sock] = new StringBuilder();
            decoderDictionary[sock] = Encoding.UTF8.GetDecoder();
            sendQueues[sock] = queue;
            Thread sender = new(() => SendQueued(sock, queue)) { IsBackground = true, Name = "Registration sender" };
            senders[sock] = sender;
            sender.Start();
        }

        private void RemoveClient(Socket sock)
        {
            clients.Remove(sock);
            bufferDictionary.Remove(sock);
            decoderDictionary.Remove(sock);
            senders.Remove(sock);
            if (sendQueues.Remove(sock, out BlockingCollection<string>? queue))
            {
                queue.CompleteAdding();
            }
            sock.Close();
        }

        // Sends a client its messages in order until it's removed or can't be sent to.
        private void SendQueued(Socket sock, BlockingCollection<string> queue)
        {
            try
            {
                foreach (string msg in queue.GetConsumingEnumerable())
                {
                    byte[] bytes = Encoding.UTF8.GetBytes($"{msg}\n");
                    int sent = 0;
                    while (sent < bytes.Length)
                    {
                        // A blocking send would keep the main loop from checking any of the clients until it's done.
                        Task<int> sending = sock.SendAsync(new ArraySegment<byte>(bytes, sent, Math.Min(bytes.Length - sent, 65536)), SocketFlags.None);
                        if (!sending.Wait(SendTimeout))
                        {
                            throw new TimeoutException("The client isn't listening.");
                        }
                        sent += sending.Result;
                    }
                }
            }
            catch (Exception e)
            {
                Log.D("Network.Registration.RegistrationWorker", $"Unable to send to a client. {e.Message}");
                failedClients.Enqueue(sock);
            }
            finally
            {
                // Nothing left in the queue will be sent.
                while (queue.TryTake(out _)) { }
            }
        }

        private void SendMessage(Socket sock, string msg)
        {
            Log.D("Network.Registration.RegistrationWorker", $"Sending message '{msg[..Math.Min(msg.Length, 200)]}'");
            if (sendQueues.TryGetValue(sock, out BlockingCollection<string>? queue))
            {
                queue.Add(msg);
            }
        }

        // Gives what's queued for a client a moment to go out before its connection is closed.
        private void FinishSending(Socket sock)
        {
            if (!sendQueues.TryGetValue(sock, out BlockingCollection<string>? queue)) return;
            queue.CompleteAdding();
            // An empty queue isn't enough, since the last message is taken out of it before it's sent.
            if (senders.TryGetValue(sock, out Thread? sender))
            {
                sender.Join(500);
            }
        }

        // Writes what an app sent the way it's kept here, so it can be compared with and saved over what's here. The app only
        // has Man and Woman, whichever words the event uses.
        private static void Format(Participant sent, Event theEvent)
        {
            sent.Birthdate = Birthdates.FromShared(sent.Birthdate);
            sent.Gender = Objects.Participant.FormatGender(sent.Gender, theEvent.UseMaleFemale);
        }

        /// <summary>
        /// Gives a person the details sent by a registration app. If that changes any, they're marked as changed here so
        /// downloading participants doesn't put the old ones back.
        /// </summary>
        private static void Change(Objects.Participant person, Participant sent, Distance distance)
        {
            Objects.Participant before = person.Clone();
            person.Update(
                sent.FirstName,
                sent.LastName,
                sent.Gender,
                sent.Birthdate,
                distance,
                sent.Bib,
                sent.SmsEnabled,
                sent.Mobile
            );
            if (!person.Matches(before) || person.Birthdate != before.Birthdate || person.EventSpecific.SmsEnabled != before.EventSpecific.SmsEnabled)
            {
                person.EventSpecific.Version += 1;
            }
            // Checking in isn't a change to their details, and downloads never undo it.
            if (sent.CheckedIn) person.EventSpecific.CheckIn();
        }

        // Results are worked out again if anyone who's been read was added or changed.
        private void ParticipantsChanged(Event theEvent, HashSet<string> bibs)
        {
            bibs.Remove(Constants.Timing.CHIPREAD_DUMMYBIB);
            if (bibs.Count > 0 && database.GetChipReads(theEvent.Identifier).Exists(read => bibs.Contains(read.Bib)))
            {
                database.ResetTimingResultsEvent(theEvent.Identifier);
                mWindow.NetworkClearResults();
            }
            SendParticipants(theEvent);
            mWindow.UpdateParticipantsFromRegistration();
        }
    }
}

