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
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Chronokeep.Timing.Readers
{
    internal partial class IpicoInterface(IdbInterface database, int locationId, string type, IMainWindow window) : ITimingSystemInterface
    {
        private readonly Event theEvent = database.GetCurrentEvent()!;
        private readonly ReadSaver saver = new(database, window);
        private readonly Dictionary<Socket, StringBuilder> bufferDict = [];
        private Socket? controlSocket;
        private Socket? streamSocket;
        private Socket? rewindSocket;
        private string ipadd = "";
        // The reader replays its stored reads on this port after a replay_start command.
        private int rewindPort = 10300;
        // The last time to keep reads from in a rewind. The reader's only told when to start.
        private DateTime? rewindEnd;

        /// <summary>Where to collect rewound reads from, instead of the reader's own address and rewind port.</summary>
        internal void SetRewindAddress(string ipAddress, int port)
        {
            ipadd = ipAddress;
            rewindPort = port;
        }


        // private static readonly Regex voltage/connected/chipread/settinginfo/settingconfirmation/time/status/msg
        [GeneratedRegex(@"aa[0-9a-fA-F]{34,36}")]
        private static partial Regex ChipRead();
        [GeneratedRegex(@"date\.\w{3} \w{3} {1,2}\d{1,2} \d{2}:\d{2}:\d{2} \w{3} \d{4} *")]
        private static partial Regex Time();
        [GeneratedRegex(@"^[^\n]*\n")]
        private static partial Regex Msg();

        public List<Socket>? Connect(string ipAddress, int port)
        {
            this.ipadd = ipAddress;
            List<Socket> output = [];
            streamSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            if (type != Constants.Readers.SYSTEM_IPICO_LITE)
            {
                controlSocket = ConnectControl();
                if (controlSocket != null)
                {
                    output.Add(controlSocket);
                }
            }
            else
            {
                Log.D("Timing.Readers.IpicoInterface", "IPICO Lite Reader found.");
                controlSocket = null;
            }
            try
            {
                Log.D("Timing.Readers.IpicoInterface", $"Attempting to connect to {ipAddress}:{Constants.Readers.IPICO_CONTROL_PORT}");
                IAsyncResult result = streamSocket.BeginConnect(ipAddress, Constants.Readers.IPICO_DEFAULT_PORT, null, null);
                result.AsyncWaitHandle.WaitOne(Constants.Readers.TIMEOUT, true);
                if (streamSocket.Connected)
                {
                    streamSocket.EndConnect(result);
                }
                else
                {
                    streamSocket.Close();
                    throw new ApplicationException("Failed to connect to reader's stream socket.");
                }
                output.Add(streamSocket);
            }
            catch
            {
                Log.D("Timing.Readers.IpicoInterface", "Unable to connect to stream socket...");
                streamSocket = null;
            }
            if ((controlSocket == null && type != Constants.Readers.SYSTEM_IPICO_LITE) || streamSocket == null)
            {
                // Both are needed, so one that did connect isn't left open.
                output.ForEach(x => x.Close());
                return null;
            }
            return output;
        }

        /// <summary>Connects to the port that settings are sent to.</summary>
        /// <returns>The connection, or null if the reader didn't answer.</returns>
        private Socket? ConnectControl()
        {
            Socket output = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                Log.D("Timing.Readers.IpicoInterface", $"Attempting to connect to {ipadd}:{Constants.Readers.IPICO_CONTROL_PORT}");
                IAsyncResult result = output.BeginConnect(ipadd, Constants.Readers.IPICO_CONTROL_PORT, null, null);
                result.AsyncWaitHandle.WaitOne(Constants.Readers.TIMEOUT, true);
                if (!output.Connected)
                {
                    throw new ApplicationException("Failed to connect to reader's control socket.");
                }
                output.EndConnect(result);
            }
            catch
            {
                Log.D("Timing.Readers.IpicoInterface", "Unable to connect to control socket...");
                output.Close();
                return null;
            }
            return output;
        }

        // Reads come in on the other connection, so they don't stop when this one's lost.
        public bool CanReopen(Socket lost) => ReferenceEquals(lost, controlSocket);

        public Socket? Reopen()
        {
            Socket? output = ConnectControl();
            if (output != null)
            {
                controlSocket = output;
            }
            return output;
        }

        public Dictionary<MessageType, List<string>> ParseMessages(string inMessage, Socket? sock)
        {
            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- parsing message.");
            Dictionary<MessageType, List<string>> output = [];
            if (sock == null)
            {
                return output;
            }
            // A rewind is read on its own thread while the reader's own reads keep coming in, so the dictionary is
            // shared. Each socket's buffer is only used by the thread reading that socket.
            StringBuilder? buff;
            lock (bufferDict)
            {
                if (!bufferDict.TryGetValue(sock, out buff))
                {
                    buff = new StringBuilder();
                    bufferDict[sock] = buff;
                }
            }

            buff.Append(inMessage);
            Log.D("Timing.Readers.IpicoInterface", $"IpicoInterface -- new message is '{inMessage}' with a length of {inMessage.Length}");
            Match m = Msg().Match(buff.ToString());
            HashSet<string> ignoredChips = new(ChipMatch.Comparer);
            foreach (BibChipAssociation ignore in database.GetBibChips(-1))
            {
                ignoredChips.Add(ignore.Chip);
            }
            List<ChipRead> chipReads = [];
            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- matching all lines for messages");
            int count = 1;
            while (m.Success)
            {
                Log.D("Timing.Readers.IpicoInterface", $"IpicoInterface -- message {count}");
                count++;
                buff.Remove(m.Index, m.Length);
                string message = m.Value;
                // A line that can't be read doesn't take the ones around it, or the connection, down with it.
                try
                {
                    Log.D("Timing.Readers.IpicoInterface", $"IpicoInterface -- message is : {message}");
                    // a chipread is as follows: (note that milliseconds don't appear to be an actual millisecond but a hundredth of a second)
                    // aa[ReaderId{2}][TagID{12}(Starts with 058)][ICount?{2}][QCount{2}][Date{yyMMdd}][Time{HHmmss}][Milliseconds{2}(Hex)][Checksum{2}][FS|LS]
                    if (ChipRead().IsMatch(message))
                    {
                        // Only add the chip if it isn't in the ignored list.
                        string chip = ChipMatch.WithoutLeadingZeros(message.Substring(4, 12).Trim());
                        if (!ignoredChips.Contains(chip))
                        {
                            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- chipread found");
                            DateTime time = DateTime.ParseExact(message.Substring(20, 12), "yyMMddHHmmss", CultureInfo.InvariantCulture);
                            if (ReferenceEquals(sock, rewindSocket) && time > rewindEnd)
                            {
                                m = Msg().Match(buff.ToString());
                                continue;
                            }
                            int.TryParse(message.AsSpan(32, 2), NumberStyles.HexNumber, null, out int milliseconds);
                            milliseconds *= 10;
                            time = time.AddMilliseconds(milliseconds);
                            ChipRead chipRead = new(
                                theEvent.Identifier,
                                locationId,
                                chip,
                                time,
                                Convert.ToInt32(message.Substring(2, 2), 16),
                                message.TrimEnd().Length == 36 ? 0 : 1
                                );
                            if (window != null && window.InDidNotStartMode())
                            {
                                chipRead.Status = Constants.Timing.CHIPREAD_STATUS_DNS;
                            }
                            chipReads.Add(chipRead);
                            output[MessageType.CHIPREAD] = [];
                        }
                    }
                    // Time is as follows:
                    // date.Wed Nov 12 15:30:30 CST 2008
                    else if (Time().IsMatch(message))
                    {
                        Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- It's a time message.");
                        string month = message.Substring(9, 3);
                        string day = message.Substring(13, 2).Trim();
                        int dayVal = int.Parse(day);
                        string time = message.Substring(16, 8);
                        string year = message.Substring(29, 4);
                        string dateStr = $"{dayVal:D2} {month} {year}  {time}";
                        Log.D("Timing.Readers.IpicoInterface", $"IpicoInterface -- date string is {dateStr}");
                        DateTime readerTime = DateTime.ParseExact(dateStr, "dd MMM yyyy  HH:mm:ss", CultureInfo.InvariantCulture);
                        output[MessageType.TIME] =
                        [
                            RaceClock.ToComputer(readerTime).ToString("dd MMM yyyy  HH:mm:ss", CultureInfo.InvariantCulture)
                        ];
                    }
                }
                catch (Exception e)
                {
                    Log.E("Timing.Readers.IpicoInterface", $"Unable to read the message '{message.Trim()}'. {e.Message}");
                }
                m = Msg().Match(buff.ToString());
            }
            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- messages parsed successfully adding chipreads");
            saver.Save(chipReads, "Ipico", ipadd);
            return output;
        }

        public void StartReading() { }

        public void StopReading() { }

        public void SetTime(DateTime date)
        {
            // setdate.YYMMDDHH:MM:SS
            SendMessage($"setdate.{RaceClock.FromComputer(date).ToString("yyMMddHH:mm:ss", CultureInfo.InvariantCulture)}");
        }

        public void GetTime()
        {
            SendMessage("getdate");
        }

        public void GetStatus() { }

        public void StartSending() { }

        public void StopSending() { }

        /// <summary>Collects the reads the reader was asked to send again.</summary>
        /// <returns>What went wrong, or "" if it sent all of them.</returns>
        public string GetRewind()
        {
            string output = "";
            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- connecting to rewind socket");
            rewindSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                // Don't wait on a reader that can't be reached, and give up on one that goes quiet mid-replay.
                IAsyncResult result = rewindSocket.BeginConnect(ipadd, rewindPort, null, null);
                if (!result.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("No answer from the rewind port.");
                }
                rewindSocket.EndConnect(result);
                rewindSocket.ReceiveTimeout = 30000;
            }
            catch
            {
                rewindSocket.Close();
                Log.D("Timing.Readers.IpicoInterface", "Upable to connect to rewind socket...");
                rewindSocket = null;
                return "Unable to connect to the reader to get its reads. Nothing was rewound.";
            }
            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- looking for messages");
            byte[] recvd = new byte[4112];
            bool gotReads = false;
            try
            {
                rewindSocket.Send(Encoding.ASCII.GetBytes("\n"));
                int numRecvd = rewindSocket.Receive(recvd);
                while (numRecvd > 0)
                {
                    string msg = Encoding.UTF8.GetString(recvd, 0, numRecvd);
                    Log.D("Timing.Readers.IpicoInterface", $"IpicoInterface -- Rewind -- message :{msg}");
                    gotReads |= ParseMessages(msg, rewindSocket).ContainsKey(MessageType.CHIPREAD);
                    numRecvd = rewindSocket.Receive(recvd);
                }
            }
            catch
            {
                Log.E("Timing.Readers.IpicoInterface", "Something went wrong with the rewind.");
                output = "The reader stopped before it said it was done, so some reads may be missing. What it sent was saved.";
            }
            finally
            {
                if (rewindSocket != null)
                {
                    // Each rewind has a new socket, so its buffer isn't needed again.
                    lock (bufferDict)
                    {
                        bufferDict.Remove(rewindSocket);
                    }
                }
                rewindSocket?.Close();
                rewindSocket = null;
                // The reads were saved straight to the database, so tell timing there's something new to score.
                if (gotReads)
                {
                    window.NotifyTimingWorker();
                }
            }
            Log.D("Timing.Readers.IpicoInterface", "IpicoInterface -- finished rewind");
            return output;
        }

        public void Rewind(DateTime start, DateTime end, int reader = 1)
        {
            rewindEnd = end;
            // Always the same calendar, since the reader doesn't know which one this computer uses.
            string from = start.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture);
            if (reader == 1)
            {
                SendRewind($"replay_start file.ttyS0 port.10300 datetime.{from}");
            }
            else
            {
                SendRewind($"replay_start file.ttyS1 port.10300 datetime.{from}");
            }
        }

        public void Rewind(int from, int to, int reader = 1) { }

        public void Rewind(int reader = 1)
        {
            rewindEnd = null;
            SendRewind(reader == 1 ? "replay_start file.ttyS0 port.10300" : "replay_start file.ttyS1 port.10300");
        }

        private void SendRewind(string msg)
        {
            if (controlSocket == null)
            {
                throw new InvalidOperationException("There's no connection to send the rewind on.");
            }
            SendMessage(msg);
        }

        public void SetMainSocket(Socket iSock)
        {
            streamSocket = iSock;
        }

        public void SetSettingsSocket(Socket sock)
        {
            controlSocket = sock;
        }

        public void Disconnect() { }

        private void SendMessage(string msg)
        {
            Log.D("Timing.Readers.IpicoInterface", $"Sending message '{msg}'");
            controlSocket?.Send(Encoding.ASCII.GetBytes($"{msg}\n"));
        }

        public bool SettingsEditable()
        {
            return false;
        }

        public void OpenSettings() { }

        public void CloseSettings() { }

        public bool WasShutdown()
        {
            return false;
        }
    }
}

