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
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Chronokeep.Network
{
    internal class ZeroConf
    {
        // How long each wait for a message lasts before checking whether to stop.
        private const int RECEIVE_TIMEOUT_MS = 500;

        private volatile bool keepAlive = true;
        private UdpClient? udpClient;
        private readonly string servername;
        private static string? serverid;

        // How many servers are running. A stopped server can take up to RECEIVE_TIMEOUT_MS to finish, so one
        // started right after it is counted separately.
        private static int running;
        private readonly IPAddress? listenAddress;
        private readonly int port;

        /// <summary>
        /// Answers discovery requests from the Chronokeep apps with this computer's name and registration port.
        /// </summary>
        /// <param name="name">The server name to give the apps.</param>
        /// <param name="listenAddress">The address to listen on. Defaults to every address, which also joins the discovery multicast group.</param>
        /// <param name="port">The port to listen on. Defaults to the discovery port.</param>
        public ZeroConf(string? name, IPAddress? listenAddress = null, int port = Constants.Network.CHRONOKEEP_ZCONF_PORT)
        {
            this.listenAddress = listenAddress;
            this.port = port;
            char[] chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789".ToCharArray();
            char[] serveridChars = new char[10];
            Random rng = new();
            for (int i = 0; i < serveridChars.Length; i++)
            {
                serveridChars[i] = chars[rng.Next(0, chars.Length)];
            }
            servername = name ?? Constants.Network.DEFAULT_CHRONOKEEP_SERVER_NAME;
            serverid = new string(serveridChars);
            Log.D("Network.ZeroConf", $"Server name is {servername} and has an id of {serverid}.");
        }

        /// <summary>
        /// Opens the discovery port. This is done before the thread is started, so whoever starts the server knows whether it
        /// could be.
        /// </summary>
        /// <returns>False if the port can't be used.</returns>
        public bool Open()
        {
            UdpClient client = new();
            try
            {
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                // Only join the multicast group when listening everywhere, a single address (like 127.0.0.1) can't receive it.
                if (null == listenAddress)
                {
                    try
                    {
                        client.JoinMulticastGroup(IPAddress.Parse(Constants.Network.CHRONOKEEP_ZCONF_MULTICAST_IP));
                    }
                    catch (SocketException e)
                    {
                        // This computer isn't on a network yet. Requests sent straight to it or to everyone still get here.
                        Log.E("Network.ZeroConf", $"Unable to join the discovery group. {e.Message}");
                    }
                }
                client.Client.Bind(new IPEndPoint(listenAddress ?? IPAddress.Any, port));
                // On macOS closing a socket doesn't wake a thread waiting on it, it waits for that thread instead. So the
                // wait ends every so often to check whether to stop, and this thread closes the socket itself.
                client.Client.ReceiveTimeout = RECEIVE_TIMEOUT_MS;
            }
            catch (Exception e)
            {
                Log.E("Network.ZeroConf", $"Unable to open the discovery port. {e.Message}");
                client.Close();
                return false;
            }
            udpClient = client;
            Interlocked.Increment(ref running);
            return true;
        }

        /// <summary>Answers requests until told to stop. Opens the port first if <see cref="Open"/> hasn't been called.</summary>
        public void Run()
        {
            if ((udpClient == null && !Open()) || udpClient == null)
            {
                return;
            }
            IPEndPoint endPoint = new(IPAddress.Any, port);
            int counter = 0;
            while (keepAlive)
            {
                try
                {
                    byte[] receiveByteArray = udpClient.Receive(ref endPoint);
                    Log.D("Network.ZeroConf", $"{counter} clients have contacted me.");
                    counter++;
                    string receivedData = Encoding.UTF8.GetString(receiveByteArray, 0, receiveByteArray.Length).Trim();
                    Log.D("Network.ZeroConf", $"Received broadcast from '{endPoint}' with data '{receivedData}'");
                    if (receivedData.Equals(Constants.Network.CHRONOKEEP_ZCONF_CONNECT_MSG, StringComparison.OrdinalIgnoreCase))
                    {
                        string outString = $"[{servername}|{serverid}|{NetCore.GetTcpPort()}]";
                        byte[] outData = Encoding.UTF8.GetBytes(outString);
                        Log.D("Network.ZeroConf", $"Sending '{outString}'");
                        udpClient.Send(outData, outData.Length, endPoint);
                    }
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut)
                {
                    // No message this time, go round and check whether to stop.
                }
                catch (Exception e)
                {
                    if (keepAlive)
                    {
                        Log.E("Network.ZeroConf", $"Error receiving a discovery request. {e.Message}");
                    }
                }
            }
            udpClient.Close();
            Interlocked.Decrement(ref running);
        }

        /// <summary>
        /// Tells the server to stop. It stops within half a second, once its current wait for a message ends.
        /// </summary>
        public void Stop()
        {
            Log.D("Network.ZeroConf", "Zero Conf is instructed to stop.");
            keepAlive = false;
        }

        public static bool IsRunning() => Volatile.Read(ref running) > 0;
    }
}
