using Chronokeep.Database;
using Chronokeep.Interfaces.Timing;
using Chronokeep.Objects;
using Chronokeep.Timing;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// A stand-in RFID Ultra on 127.0.0.1 (loopback only, so there's no firewall prompt).
    /// </summary>
    internal sealed class FakeUltra : IDisposable
    {
        private readonly TcpListener listener;
        private readonly Task<TcpClient> accept;
        private TcpClient? client;

        public FakeUltra(int port = 0)
        {
            listener = new(IPAddress.Loopback, port);
            // Tests running at the same time in another copy of the program use the same port when it has to be a certain one.
            DateTime giveUp = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                try
                {
                    listener.Start();
                    break;
                }
                catch (SocketException e) when (port != 0 && e.SocketErrorCode == SocketError.AddressAlreadyInUse && DateTime.UtcNow < giveUp)
                {
                    Thread.Sleep(50);
                }
            }
            accept = listener.AcceptTcpClientAsync();
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        private TcpClient Client
        {
            get
            {
                if (client == null)
                {
                    Assert.True(accept.Wait(5000), "The controller never connected to the fake reader.");
                    client = accept.Result;
                    client.NoDelay = true;
                }
                return client;
            }
        }

        public void Send(string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            Client.GetStream().Write(bytes, 0, bytes.Length);
            Client.GetStream().Flush();
        }

        /// <summary>Reads whatever the controller has sent so far (waits up to a second, or the given time, for something).</summary>
        public string Received(int timeoutMs = 1000)
        {
            var stream = Client.GetStream();
            stream.ReadTimeout = timeoutMs;
            byte[] buf = new byte[1024];
            try
            {
                int n = stream.Read(buf, 0, buf.Length);
                return Encoding.ASCII.GetString(buf, 0, n);
            }
            catch (IOException)
            {
                return "";
            }
        }

        /// <summary>Lets another reader use the port, keeping the connection open.</summary>
        public void StopListening() => listener.Stop();

        /// <summary>The reader drops the connection.</summary>
        public void Close() => Client.Close();

        public void Dispose()
        {
            try { client?.Close(); } catch { }
            try { listener.Stop(); } catch { }
        }
    }

    /// <summary>Passes everything on to a real reader, but does something first when asked if a connection can be opened again.</summary>
    public class WhenAskedToReopen : DispatchProxy
    {
        private ITimingSystemInterface reader = null!;
        private Action first = null!;

        internal static ITimingSystemInterface Wrap(ITimingSystemInterface reader, Action first)
        {
            ITimingSystemInterface output = Create<ITimingSystemInterface, WhenAskedToReopen>();
            ((WhenAskedToReopen)output).reader = reader;
            ((WhenAskedToReopen)output).first = first;
            return output;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (nameof(ITimingSystemInterface.CanReopen) == method!.Name) first();
            return method.Invoke(reader, args);
        }
    }

    public class TimingControllerTests : ReaderTestBase
    {
        private readonly TimingController controller;
        private readonly List<FakeUltra> readers = [];

        [Fact]
        public void A_character_split_between_two_receives_is_read_whole()
        {
            using Socket sock = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            byte[] bytes = Encoding.UTF8.GetBytes("Zoë\n");
            int split = Array.IndexOf(bytes, (byte)0xC3) + 1;

            string text = controller.Decode(sock, bytes[..split], split) + controller.Decode(sock, bytes[split..], bytes.Length - split);

            Assert.Equal("Zoë\n", text);
        }

        public TimingControllerTests()
        {
            controller = new TimingController(Window, Db);
            // Clear the static new-reads flag left by anything before this test.
            TimingController.NewReadsExist();
        }

        private FakeUltra NewReader()
        {
            var r = new FakeUltra();
            readers.Add(r);
            return r;
        }

        private static TimingSystem System(int port)
            => new(0, "127.0.0.1", port, Location, Constants.Readers.SYSTEM_RFID);

        private TimingSystem Connect(FakeUltra reader)
        {
            var sys = System(reader.Port);
            controller.ConnectTimingSystem(sys);
            return sys;
        }

        private void StartRun()
        {
            controller.Start();
            Assert.True(TimingController.IsRunning(), "The controller loop never started.");
        }

        /// <summary>Waits for the loop to finish.</summary>
        private static bool StopRun(int ms = 8000) => WaitFor(() => !TimingController.IsRunning(), ms);

        private static bool WaitFor(Func<bool> condition, int ms = 5000)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < until)
            {
                if (condition()) return true;
                Thread.Sleep(25);
            }
            return condition();
        }

        private int CallCount(string name)
        {
            lock (FakeWindow.Calls)
            {
                return FakeWindow.Calls.Count(c => c == name);
            }
        }

        private static string ChipLine(string chip = "1000", long seconds = 1_000_000) => $"0,{chip},{seconds},250,1,-45,0,1,BOX1,0000000000000,0,{seconds}\n";

        public override void Dispose()
        {
            controller.Shutdown();
            StopRun();
            foreach (var r in readers) r.Dispose();
            base.Dispose();
        }

        [Fact]
        public void Connect_MarksTheSystemConnectedAndAsksForStatus()
        {
            var reader = NewReader();
            var sys = Connect(reader);

            Assert.Equal(SYSTEM_STATUS.CONNECTED, sys.Status);
            Assert.Same(sys, Assert.Single(controller.GetConnectedSystems()));
            // The status is asked for a couple of seconds after connecting, once the reader has said hello.
            Assert.Equal("", reader.Received(timeoutMs: 1000));
            Assert.Equal("?\n", reader.Received(timeoutMs: 3000));
        }

        [Fact]
        public void A_closed_connection_does_not_hold_up_other_readers()
        {
            FakeUltra quiet = NewReader(), busy = NewReader();
            Connect(quiet);
            Connect(busy);
            // What the loop sees when a connection is closed just before it waits on them all.
            Socket gone = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            gone.Close();
            const global::System.Reflection.BindingFlags HIDDEN = global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Instance;
            List<Socket> sockets = (List<Socket>)typeof(TimingController).GetField("timingSystemSockets", HIDDEN)!.GetValue(controller)!;
            object socketLock = typeof(TimingController).GetField("TimingLock", HIDDEN | global::System.Reflection.BindingFlags.Static)!.GetValue(controller)!;
            void Change(Action change)
            {
                using (((Lock)socketLock).EnterScope()) change();
            }
            Change(() => sockets.Add(gone));

            try
            {
                controller.Start();
                Thread.Sleep(500);
                busy.Send(ChipLine());

                Assert.True(WaitFor(() => Db.GetChipReads(TheEvent.Identifier).Count > 0, 6000), "The read never arrived.");
            }
            finally
            {
                Change(() => sockets.Remove(gone));
            }
        }

        [Fact]
        public void Connect_NothingListening_IsDisconnected()
        {
            int port;
            using (var r = new FakeUltra()) port = r.Port;   // a port that was just free and now isn't listening

            var sys = System(port);
            controller.ConnectTimingSystem(sys);

            Assert.Equal(SYSTEM_STATUS.DISCONNECTED, sys.Status);
            Assert.Empty(controller.GetConnectedSystems());
        }

        [Fact]
        public void Run_ChipRead_IsSavedAndTheWorkerIsNotified()
        {
            var reader = NewReader();
            Connect(reader);
            StartRun();

            reader.Send(ChipLine("1000"));

            Assert.True(WaitFor(() => SavedReads().Count == 1), "The chip read was never saved.");
            Assert.Equal("1000", SavedReads()[0].ChipNumber);
            Assert.True(WaitFor(() => CallCount("NotifyTimingWorker") >= 1));
            Assert.True(TimingController.NewReadsExist());
            Assert.False(TimingController.NewReadsExist());   // reading the flag clears it
        }

        [Fact]
        public void Run_ReadSplitAcrossPackets_IsSavedOnce()
        {
            var reader = NewReader();
            Connect(reader);
            StartRun();

            string line = ChipLine("2000");
            reader.Send(line[..10]);
            Thread.Sleep(200);
            reader.Send(line[10..] + ChipLine("2001"));

            Assert.True(WaitFor(() => SavedReads().Count == 2));
            Assert.Equal(["2000", "2001"], SavedReads().Select(r => r.ChipNumber).OrderBy(c => c));
        }

        [Fact]
        public void Run_IgnoredChip_IsNotSaved()
        {
            IgnoreChip("3000");
            var reader = NewReader();
            Connect(reader);
            StartRun();

            reader.Send(ChipLine("3000") + ChipLine("3001"));

            Assert.True(WaitFor(() => SavedReads().Count == 1));
            Thread.Sleep(200);
            Assert.Equal("3001", Assert.Single(SavedReads()).ChipNumber);
        }

        [Fact]
        public void Run_StatusAndTime_UpdateTheSystem()
        {
            var reader = NewReader();
            var sys = Connect(reader);
            StartRun();

            reader.Send("S=10\n8:5:3 15-6-2026 (1)\n");

            Assert.True(WaitFor(() => sys.SystemStatus == TimingSystem.READING_STATUS_READING && sys.SystemTime != ""));
            Assert.Equal("15 Jun 2026 08:05:03", sys.SystemTime);
            Assert.True(WaitFor(() => CallCount("UpdateTimingFromController") >= 1));
        }

        [Fact]
        public void Run_ReaderDropsTheConnection_ReportsItAndStops()
        {
            var reader = NewReader();
            var sys = Connect(reader);
            StartRun();

            reader.Close();

            Assert.True(StopRun(), "The controller loop didn't stop after its only reader went away.");
            Assert.False(TimingController.IsRunning());
            Assert.Equal(1, CallCount("TimingSystemDisconnected"));
            Assert.Empty(controller.GetConnectedSystems());
        }

        [Fact]
        public void Run_OneReaderDrops_OtherKeepsWorking()
        {
            var a = NewReader();
            var b = NewReader();
            Connect(a);
            Connect(b);
            StartRun();

            a.Close();
            Assert.True(WaitFor(() => CallCount("TimingSystemDisconnected") == 1));

            b.Send(ChipLine("4000"));
            Assert.True(WaitFor(() => SavedReads().Count == 1));
            Assert.True(TimingController.IsRunning());
            Assert.Single(controller.GetConnectedSystems());
        }

        // An Ipico has two connections, always on the same ports.
        private (FakeUltra Control, FakeUltra Stream) NewIpico()
        {
            FakeUltra control = new(Constants.Readers.IPICO_CONTROL_PORT);
            readers.Add(control);
            FakeUltra stream = new(Constants.Readers.IPICO_DEFAULT_PORT);
            readers.Add(stream);
            return (control, stream);
        }

        private TimingSystem ConnectIpico()
        {
            var sys = new TimingSystem(0, "127.0.0.1", Constants.Readers.IPICO_DEFAULT_PORT, Location, Constants.Readers.SYSTEM_IPICO);
            controller.ConnectTimingSystem(sys);
            Assert.Equal(SYSTEM_STATUS.CONNECTED, sys.Status);
            return sys;
        }

        [Fact]
        public void A_reader_with_two_connections_is_listed_once()
        {
            NewIpico();
            var sys = ConnectIpico();

            Assert.Same(sys, Assert.Single(controller.GetConnectedSystems()));
        }

        [Fact]
        public void The_connection_left_from_before_a_reconnect_doesnt_report_a_disconnect()
        {
            var (control, stream) = NewIpico();
            var sys = ConnectIpico();
            StartRun();

            stream.Close();
            Assert.True(WaitFor(() => CallCount("TimingSystemDisconnected") == 1));
            _ = control.Received(100);
            readers.Remove(stream);
            stream.Dispose();
            control.StopListening();
            NewIpico();
            controller.ConnectTimingSystem(sys);
            Assert.Equal(SYSTEM_STATUS.CONNECTED, sys.Status);
            controller.Start();

            control.Close();

            Assert.False(WaitFor(() => CallCount("TimingSystemDisconnected") > 1, 4000));
            Assert.Same(sys, Assert.Single(controller.GetConnectedSystems()));
        }

        [Fact]
        public void Losing_the_connection_for_reads_closes_the_one_for_settings()
        {
            (FakeUltra control, FakeUltra stream) = NewIpico();
            TimingSystem sys = ConnectIpico();
            StartRun();

            stream.Close();

            Assert.True(StopRun(), "The settings connection was left open.");
            Assert.Equal(1, CallCount("TimingSystemDisconnected"));
            Assert.All(sys.Sockets!, x => Assert.False(x.Connected));
            Assert.Empty(controller.GetConnectedSystems());
        }

        [Fact]
        public void Losing_the_connection_for_settings_keeps_reading_and_opens_it_again()
        {
            TimeSpan before = TimingController.ReopenEvery;
            TimingController.ReopenEvery = TimeSpan.FromMilliseconds(200);
            try
            {
                (FakeUltra control, FakeUltra stream) = NewIpico();
                TimingSystem sys = ConnectIpico();
                StartRun();

                control.Close();
                control.StopListening();
                readers.Remove(control);
                stream.Send("aa010580001234560000260615080000" + "0aff\n");
                Assert.True(WaitFor(() => SavedReads().Count == 1), "The read wasn't saved.");
                Assert.Equal(SYSTEM_STATUS.CONNECTED, sys.Status);

                FakeUltra again = new(Constants.Readers.IPICO_CONTROL_PORT);
                readers.Add(again);
                Assert.True(WaitFor(() => sys.Sockets!.All(x => x.Connected)), "The settings connection wasn't opened again.");
                sys.SystemInterface!.GetTime();
                Assert.Equal("getdate\n", again.Received());
                again.Send("date.Mon Jun 15 08:00:00 UTC 2026\n");
                Assert.True(WaitFor(() => sys.SystemTime.Length > 0), "The reader's answer wasn't read.");
                Assert.Equal(0, CallCount("TimingSystemDisconnected"));
            }
            finally
            {
                TimingController.ReopenEvery = before;
            }
        }

        [Fact]
        public void A_settings_connection_isnt_opened_again_after_disconnecting()
        {
            TimeSpan before = TimingController.ReopenEvery;
            TimingController.ReopenEvery = TimeSpan.FromMilliseconds(500);
            try
            {
                (FakeUltra control, _) = NewIpico();
                TimingSystem sys = ConnectIpico();
                StartRun();
                control.Close();
                Assert.True(WaitFor(() => sys.Sockets!.Exists(x => !x.Connected)));

                controller.DisconnectTimingSystem(sys);

                Assert.True(StopRun());
                Thread.Sleep(1000);
                Assert.All(sys.Sockets!, x => Assert.False(x.Connected));
                Assert.Equal(0, CallCount("TimingSystemDisconnected"));
            }
            finally
            {
                TimingController.ReopenEvery = before;
            }
        }

        [Fact]
        public void Disconnecting_while_the_settings_connection_is_being_lost_isnt_losing_the_reader()
        {
            (FakeUltra control, _) = NewIpico();
            TimingSystem sys = ConnectIpico();
            bool disconnected = false;
            sys.SystemInterface = WhenAskedToReopen.Wrap(sys.SystemInterface!, () =>
            {
                controller.DisconnectTimingSystem(sys);
                disconnected = true;
            });
            StartRun();

            control.Close();

            Assert.True(StopRun());
            Assert.True(disconnected);
            Assert.Equal(0, CallCount("TimingSystemDisconnected"));
        }

        [Fact]
        public void Disconnecting_a_reader_thats_already_gone_leaves_it_disconnected()
        {
            var reader = NewReader();
            var sys = Connect(reader);
            foreach (Socket sock in sys.Sockets!) sock.Close();

            controller.DisconnectTimingSystem(sys);

            Assert.Equal(SYSTEM_STATUS.DISCONNECTED, sys.Status);
            Assert.Empty(controller.GetConnectedSystems());
        }

        [Fact]
        public void Run_ReturnsWhileTheLoopIsRunning()
        {
            var reader = NewReader();
            Connect(reader);
            StartRun();

            var second = new Thread(controller.Run) { IsBackground = true };
            second.Start();
            Assert.True(second.Join(5000), "Run() should return right away while the loop is running.");
            Assert.True(TimingController.IsRunning());
        }

        [Fact]
        public void Run_ReadsOnTheCallingThread()
        {
            var reader = NewReader();
            Connect(reader);
            var thread = new Thread(controller.Run) { IsBackground = true };
            thread.Start();
            Assert.True(WaitFor(TimingController.IsRunning));

            reader.Send(ChipLine("1500"));
            Assert.True(WaitFor(() => SavedReads().Count == 1));

            controller.Shutdown();
            Assert.True(thread.Join(8000));
            Assert.False(TimingController.IsRunning());
        }

        [Fact]
        public void Start_WithoutATimingSystem_DoesNothing()
        {
            controller.Start();
            Assert.False(TimingController.IsRunning());
        }

        [Fact]
        public void Start_AfterTheLoopStopped_StartsANewOne()
        {
            var a = NewReader();
            Connect(a);
            StartRun();
            a.Close();
            Assert.True(StopRun(), "The loop didn't stop after its only reader went away.");

            var b = NewReader();
            Connect(b);
            controller.Start();
            b.Send(ChipLine("7000"));

            Assert.True(WaitFor(() => SavedReads().Count == 1), "The reader connected after the loop stopped was never read.");
        }

        [Fact]
        public void ConnectingAndDisconnectingWhileRunning_KeepsTheLoopWorking()
        {
            var steady = NewReader();
            Connect(steady);
            StartRun();

            for (int i = 0; i < 15; i++)
            {
                var r = NewReader();
                var sys = Connect(r);
                controller.Start();
                r.Send("S=10\n");
                controller.DisconnectTimingSystem(sys);
            }

            steady.Send(ChipLine("8000"));
            Assert.True(WaitFor(() => SavedReads().Count == 1));
            Assert.True(TimingController.IsRunning());
            Assert.Single(controller.GetConnectedSystems());
            Assert.Equal(0, CallCount("TimingSystemDisconnected"));
        }

        [Fact]
        public void Shutdown_StopsTheLoop()
        {
            var reader = NewReader();
            Connect(reader);
            StartRun();

            controller.Shutdown();

            Assert.True(StopRun(), "The controller loop didn't stop after Shutdown().");
            Assert.False(TimingController.IsRunning());
        }

        [Fact]
        public void DisconnectTimingSystem_IsNotReportedAsAnUnexpectedDisconnect()
        {
            var a = NewReader();
            var b = NewReader();
            var sysA = Connect(a);
            Connect(b);
            StartRun();

            controller.DisconnectTimingSystem(sysA);
            Thread.Sleep(500);

            Assert.Equal(SYSTEM_STATUS.DISCONNECTED, sysA.Status);
            Assert.Equal(0, CallCount("TimingSystemDisconnected"));
            b.Send(ChipLine("5000"));
            Assert.True(WaitFor(() => SavedReads().Count == 1));
        }

        [Fact]
        public void ConnectWhileRunning_NewReaderIsRead()
        {
            var a = NewReader();
            Connect(a);
            StartRun();

            var b = NewReader();
            Connect(b);
            controller.Start();
            b.Send(ChipLine("6000"));

            Assert.True(WaitFor(() => SavedReads().Count == 1, 8000), "A reader connected while the loop was running was never read.");
        }
    }

    /// <summary>Several readers connected when something goes wrong with one, or with saving.</summary>
    public class ReaderLoopTests : ReaderTestBase
    {
        private readonly List<FakeUltra> readers = [];
        private TimingController? controller;

        private (FakeUltra Reader, TimingSystem System) Connect()
        {
            FakeUltra reader = new();
            readers.Add(reader);
            TimingSystem system = new(0, "127.0.0.1", reader.Port, Location, Constants.Readers.SYSTEM_RFID);
            controller!.ConnectTimingSystem(system);
            return (reader, system);
        }

        private static string Line(string chip) => $"0,{chip},1000000,250,1,-45,0,1,BOX1,0000000000000,0,1000000\n";

        private static bool WaitFor(Func<bool> condition, int ms = 5000) => SpinWait.SpinUntil(() => { Thread.Sleep(20); return condition(); }, ms);

        public override void Dispose()
        {
            controller?.Shutdown();
            WaitFor(() => !TimingController.IsRunning(), 8000);
            readers.ForEach(x => x.Dispose());
            base.Dispose();
        }

        [Fact]
        public void Reads_that_couldnt_be_saved_the_first_time_arent_lost()
        {
            controller = new TimingController(Window, FailOnceDatabase.Wrap(Db, nameof(IdbInterface.AddChipReads)));
            FakeUltra reader = Connect().Reader;
            controller.Start();

            reader.Send(Line("1000"));
            Thread.Sleep(500);
            try { reader.Send(Line("1001")); } catch (IOException) { }

            WaitFor(() => SavedReads().Count == 2, 3000);
            Assert.Equal("saved: 1000,1001; disconnects: 0",
                $"saved: {string.Join(',', SavedReads().Select(x => x.ChipNumber).Order())}; disconnects: {FakeWindow.Calls.Count(x => x == "TimingSystemDisconnected")}");
        }

        [Fact]
        public void A_message_that_cant_be_handled_doesnt_disconnect_the_reader()
        {
            controller = new TimingController(Window, FailOnceDatabase.Wrap(Db, nameof(IdbInterface.GetBibChips)));
            FakeUltra reader = Connect().Reader;
            controller.Start();

            reader.Send(Line("1000"));
            Thread.Sleep(500);
            reader.Send(Line("1001"));

            Assert.True(WaitFor(() => SavedReads().Count == 2, 3000));
            Assert.DoesNotContain("TimingSystemDisconnected", FakeWindow.Calls);
        }

        [Fact]
        public void Disconnecting_one_reader_doesnt_make_another_wait_on_a_quiet_one()
        {
            controller = new TimingController(Window, Db);
            Connect();      // Quiet for the whole test.
            FakeUltra busy = Connect().Reader;
            controller.Start();
            for (int i = 0; i < 15; i++)
            {
                TimingSystem leaving = Connect().System;
                controller.Start();
                Thread.Sleep(i * 10);
                controller.DisconnectTimingSystem(leaving);
            }

            busy.Send(Line("2000"));

            Assert.True(WaitFor(() => SavedReads().Count == 1, 8000), "The busy reader's read was never saved.");
        }
    }
}
