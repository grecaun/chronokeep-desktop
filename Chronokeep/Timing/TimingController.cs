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
using Chronokeep.Interfaces.Timing;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Chronokeep.Timing
{
    internal class TimingController(IMainWindow mainWindow, IdbInterface database)
    {
        // Connecting and disconnecting happen on other threads while the loop runs,
        // so the socket list and dictionary are only touched while holding TimingLock.
        private readonly List<Socket> timingSystemSockets = [], readList = [];
        private readonly Dictionary<Socket, TimingSystem> timingSystemDict = [];

        private static readonly Lock TimingLock = new();
        private static readonly Lock ReadsLock = new();
        private static bool running;
        private static bool newReads;

        /// <summary>How long to wait before each try at opening a lost connection again.</summary>
        internal static TimeSpan ReopenEvery { get; set; } = TimeSpan.FromSeconds(5);

        public static bool IsRunning()
        {
            bool output = false;
            Log.D("Timing.TimingController", "Lock Wait 01");
            if (!TimingLock.TryEnter(6000)) return output;
            try
            {
                output = running;
            }
            finally
            {
                TimingLock.Exit();
            }
            return output;
        }

        public static bool NewReadsExist()
        {
            bool output = false;
            Log.D("Timing.TimingController", "Lock Wait 02");
            if (!ReadsLock.TryEnter(3000)) return output;
            try
            {
                output = newReads;
                newReads = false;
            }
            finally
            {
                ReadsLock.Exit();
            }
            return output;
        }

        public List<TimingSystem> GetConnectedSystems()
        {
            lock (TimingLock)
            {
                // A reader with two connections is in there twice.
                return [.. timingSystemDict.Values.Distinct()];
            }
        }

        public void ConnectTimingSystem(TimingSystem system)
        {
            Log.D("Timing.TimingController", "-- UPDATE -- Creating interface for communication with timing system.");
            ForgetSockets(system);
            system.CreateTimingSystemInterface(database, mainWindow);
            // Connecting can take a few seconds, so don't hold the lock for it.
            List<Socket>? sockets = system.Connect();
            if (sockets == null || sockets.Count < 1)
            {
                Log.D("Timing.TimingController", "No sockets returned.");
                system.Status = SYSTEM_STATUS.DISCONNECTED;
                return;
            }
            bool anyConnected = false;
            lock (TimingLock)
            {
                foreach (Socket sock in sockets)
                {
                    if (!sock.Connected) continue;
                    Log.D("Timing.TimingController", $"Connected to {system.IpAddress}");
                    timingSystemDict[sock] = system;
                    timingSystemSockets.Add(sock);
                    anyConnected = true;
                }
            }
            system.Status = anyConnected ? SYSTEM_STATUS.CONNECTED : SYSTEM_STATUS.DISCONNECTED;
        }

        /// <summary>
        /// Starts the loop that reads from the connected timing systems, unless it's already running.
        /// Call this after connecting a timing system.
        /// </summary>
        public void Start()
        {
            lock (TimingLock)
            {
                if (running || timingSystemSockets.Count == 0) return;
                // Marked running before the thread starts so two quick connects can't start two loops.
                running = true;
            }
            // A background thread, so a loop still waiting on a reader after Shutdown() can't keep Chronokeep open.
            new Thread(Loop) { IsBackground = true }.Start();
        }

        public void Shutdown()
        {
            lock (TimingLock)
            {
                foreach (Socket sock in timingSystemSockets)
                {
                    sock.Close();
                }
            }
        }

        public void DisconnectTimingSystem(TimingSystem system)
        {
            // Forget the sockets first so the loop doesn't report this as an unexpected disconnect.
            lock (TimingLock)
            {
                foreach (Socket sock in system.Sockets ?? [])
                {
                    timingSystemSockets.Remove(sock);
                    timingSystemDict.Remove(sock);
                }
            }
            try
            {
                system.Disconnect();
            }
            catch (Exception e)
            {
                // The reader may already be gone, which is still disconnected.
                Log.E("Timing.TimingController", $"Error disconnecting from {system.IpAddress}. {e.Message}");
            }
            system.Status = SYSTEM_STATUS.DISCONNECTED;
        }

        // One decoder per socket, since a character can be split between two receives.
        private readonly Dictionary<Socket, Decoder> decoders = [];

        /// <summary>
        /// Turns what a socket sent into text. Readers send UTF-8, and a character of more than one byte can arrive
        /// in two pieces; its first bytes are kept until the rest arrives instead of becoming two bad characters.
        /// </summary>
        internal string Decode(Socket sock, byte[] bytes, int count)
        {
            Decoder? decoder;
            lock (TimingLock)
            {
                if (!decoders.TryGetValue(sock, out decoder))
                {
                    decoder = Encoding.UTF8.GetDecoder();
                    decoders[sock] = decoder;
                }
            }
            char[] chars = new char[decoder.GetCharCount(bytes, 0, count)];
            int written = decoder.GetChars(bytes, 0, count, chars, 0);
            return new string(chars, 0, written);
        }

        /// <summary>Removes a socket, returning its timing system if it hadn't already been removed.</summary>
        private TimingSystem? RemoveSocket(Socket sock)
        {
            lock (TimingLock)
            {
                decoders.Remove(sock);
                if (!timingSystemDict.Remove(sock, out TimingSystem? system)) return null;
                timingSystemSockets.Remove(sock);
                return system;
            }
        }

        /// <summary>
        /// Lets go of any connections a timing system still has. A reader with two can lose one and keep the other,
        /// which would say the reader disconnected again after it's been reconnected.
        /// </summary>
        private void ForgetSockets(TimingSystem system)
        {
            List<Socket> old = [];
            lock (TimingLock)
            {
                old.AddRange(timingSystemDict.Where(x => ReferenceEquals(x.Value, system)).Select(x => x.Key));
                foreach (Socket sock in old)
                {
                    decoders.Remove(sock);
                    timingSystemDict.Remove(sock);
                    timingSystemSockets.Remove(sock);
                }
            }
            foreach (Socket sock in old)
            {
                try
                {
                    sock.Disconnect(false);
                }
                catch (Exception e)
                {
                    Log.D("Timing.TimingController", $"Error closing an old connection. {e.Message}");
                }
            }
        }

        /// <summary>
        /// Handles a connection that was lost. One that a reader can do without is opened again, and losing any other means the
        /// reader's disconnected, so the rest of its connections are closed too.
        /// </summary>
        private void LostConnection(Socket sock)
        {
            TimingSystem? system;
            bool stillConnected;
            // Checked together, so disconnecting the reader right after isn't taken as losing it.
            lock (TimingLock)
            {
                system = RemoveSocket(sock);
                stillConnected = system != null && StillConnected(system);
            }
            if (system == null)
            {
                Log.D("Timing.TimingController", "Successful disconnect.");
                return;
            }
            sock.Close();
            if (system.SystemInterface!.CanReopen(sock) && stillConnected)
            {
                Log.D("Timing.TimingController", $"Lost a connection to {system.IpAddress} that isn't used for reads.");
                new Thread(() => Reopen(system, sock)) { IsBackground = true }.Start();
                return;
            }
            ForgetSockets(system);
            try
            {
                system.SystemInterface.CloseSettings();
            }
            catch (Exception e)
            {
                Log.E("Timing.TimingController", $"Error attempting to close settings. {e.Message}");
            }
            mainWindow.TimingSystemDisconnected(system);
        }

        /// <summary>Whether a timing system has any connections left.</summary>
        private bool StillConnected(TimingSystem system)
        {
            lock (TimingLock)
            {
                return timingSystemDict.ContainsValue(system);
            }
        }

        /// <summary>Tries to open a lost connection again until it works or the timing system is disconnected.</summary>
        private void Reopen(TimingSystem system, Socket lost)
        {
            ITimingSystemInterface reader = system.SystemInterface!;
            while (true)
            {
                // A reader that closes it right away isn't asked again and again.
                Thread.Sleep(ReopenEvery);
                if (!StillConnected(system) || !ReferenceEquals(reader, system.SystemInterface)) return;
                Socket? opened = reader.Reopen();
                if (opened == null) continue;
                lock (TimingLock)
                {
                    // It could have been disconnected, or connected again, while this was opened.
                    if (timingSystemDict.ContainsValue(system) && ReferenceEquals(reader, system.SystemInterface))
                    {
                        timingSystemDict[opened] = system;
                        timingSystemSockets.Add(opened);
                        system.ReplaceSocket(lost, opened);
                        Log.D("Timing.TimingController", $"Opened the lost connection to {system.IpAddress} again.");
                        return;
                    }
                }
                opened.Close();
                return;
            }
        }

        /// <summary>Runs the read loop on the calling thread, unless it's already running.</summary>
        public void Run()
        {
            Log.D("Timing.TimingController", "Timing Controller is now running.");
            lock (TimingLock)
            {
                if (running)
                {
                    Log.D("Timing.TimingController", "Timing Controller Thread already running.");
                    return;
                }
                running = true;
            }
            Loop();
        }

        /// <summary>Checks if a connection has something to read, or is closed and has to be cleaned up.</summary>
        private static bool NeedsReading(Socket sock)
        {
            try
            {
                return sock.Poll(0, SelectMode.SelectRead);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // Reading from it finds out it's gone.
                return true;
            }
        }

        private void Loop()
        {
            while (true)
            {
                Log.D("Timing.TimingController", "Loop start.");
                lock (TimingLock)
                {
                    // Deciding to stop and marking the loop stopped happen together, so a timing system
                    // connected at the same moment either gets read here or gets a new loop from Start().
                    if (timingSystemSockets.Count == 0)
                    {
                        running = false;
                        return;
                    }
                    readList.Clear();
                    readList.AddRange(timingSystemSockets);
                }
                try
                {
                    Socket.Select(readList, null, null, 3000000);
                }
                catch (Exception e)
                {
                    Log.D("Timing.TimingController", $"Exception raised while using select. {e.Message}");
                    // Waiting on one that isn't ready would hold up the other readers.
                    readList.RemoveAll(x => !NeedsReading(x));
                    Thread.Sleep(100);
                }
                foreach (Socket sock in readList)
                {
                    TimingSystem? system;
                    lock (TimingLock)
                    {
                        timingSystemDict.TryGetValue(sock, out system);
                    }
                    if (system == null)
                    {
                        // Disconnected on purpose since the select.
                        continue;
                    }
                    Log.D("Timing.TimingController", "Reading from socket.");
                    bool chipRead = false;
                    bool updateTiming = false;
                    byte[] received = new byte[4112];
                    try
                    {
                        int numReceived = sock.Receive(received);
                        if (numReceived == 0)
                        {
                            Log.D("Timing.TimingController", "No longer connected to Timing System");
                            LostConnection(sock);
                        }
                        else
                        {
                            string msg = Decode(sock, received, numReceived);
                            Log.D("Timing.TimingController", $"Timing System - Message is :{msg.Trim()}");
                            Dictionary<MessageType, List<string>> messageTypes = system.SystemInterface!.ParseMessages(msg, sock);
                            foreach (MessageType type in messageTypes.Keys)
                            {
                                switch (type)
                                {
                                    case MessageType.CONNECTED:
                                        Log.D("Timing.TimingController", "Timing system successfully connected.");
                                        system.Status = SYSTEM_STATUS.CONNECTED;
                                        updateTiming = true;
                                        break;
                                    case MessageType.CHIPREAD:
                                        Log.D("Timing.TimingController", "ChipReads found");
                                        chipRead = true;
                                        break;
                                    case MessageType.SETTINGCHANGE:
                                        Log.D("Timing.TimingController", "Setting value changed.");
                                        break;
                                    case MessageType.SETTINGVALUE:
                                        Log.D("Timing.TimingController", "Setting value given.");
                                        break;
                                    case MessageType.VOLTAGENORMAL:
                                        Log.D("Timing.TimingController", "System voltage normal.");
                                        break;
                                    case MessageType.VOLTAGELOW:
                                        Log.D("Timing.TimingController", "System voltage low.");
                                        break;
                                    case MessageType.TIME:
                                        Log.D("Timing.TimingController", "Time value received.");
                                        system.SystemTime = messageTypes[MessageType.TIME].First();
                                        updateTiming = true;
                                        break;
                                    case MessageType.STATUS:
                                        Log.D("Timing.TimingController", "Status message received.");
                                        system.SystemStatus = messageTypes[MessageType.STATUS].Last();
                                        updateTiming = true;
                                        break;
                                    case MessageType.ERROR:
                                        Log.D("Timing.TimingController", "Error from timing system.");
                                        break;
                                    case MessageType.UNKNOWN:
                                    case MessageType.NONE:
                                    case MessageType.SUCCESS:
                                    case MessageType.DISCONNECT:
                                    default:
                                        break;
                                }
                            }
                        }
                        if (updateTiming && !sock.Poll(100, SelectMode.SelectRead))
                        {
                            mainWindow.UpdateTimingFromController();
                        }
                        if (chipRead)
                        {
                            Log.D("Timing.TimingController", "Lock Wait 05");
                            if (ReadsLock.TryEnter(3000))
                            {
                                try
                                {
                                    newReads = true;
                                    mainWindow.NotifyTimingWorker();
                                }
                                finally
                                {
                                    ReadsLock.Exit();
                                }
                            }
                        }
                    }
                    catch (Exception e) when (e is not (SocketException or ObjectDisposedException))
                    {
                        // The connection's still good. If it isn't, the next receive says so.
                        Log.E("Timing.TimingController", $"Error handling a message from {system.IpAddress}. {e.Message}");
                    }
                    catch (Exception e)
                    {
                        Log.E("Timing.TimingController", $"Error reading from the timing system. {e.Message}");
                        LostConnection(sock);
                    }
                }
                Log.D("Timing.TimingController", "Loop end.");
            }
        }
    }
}
