using Chronokeep.Network;
using Chronokeep.Network.Registration;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using Chronokeep.Test.Timing;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Chronokeep.Test.Network
{
    /// <summary>
    /// The registration server, with the Chronokeep Registration app played by a TCP client.
    /// Everything listens on 127.0.0.1 only.
    /// </summary>
    public class RegistrationServerTests : DatabaseTestBase
    {
        private readonly Event theEvent;
        private readonly Distance fiveK;
        private FakeMainWindow fakeWindow = null!;
        private RegistrationWorker worker = null!;
        private Thread thread = null!;
        private readonly int port;
        private readonly List<TcpClient> clients = [];

        public RegistrationServerTests()
        {
            theEvent = AddEvent(makeCurrent: true);
            fiveK = AddDistance(theEvent.Identifier, "5K");
            AddDistance(theEvent.Identifier, "10K");
            Constants.Settings.SetupSettings(Db);
            Db.SetAppSetting(Constants.Settings.SERVER_NAME, "Finish Laptop");

            TcpListener free = new(IPAddress.Loopback, 0);
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            StartServer();
        }

        private void StartServer()
        {
            worker = new RegistrationWorker(Db, FakeMainWindow.Create(out fakeWindow), IPAddress.Loopback, port);
            thread = new Thread(worker.Run) { IsBackground = true };
            thread.Start();
            Assert.True(WaitFor(worker.IsRunning));
        }

        private void StopServer()
        {
            worker.Stop();
            thread.Join(8000);
        }

        public override void Dispose()
        {
            StopServer();
            foreach (TcpClient c in clients) c.Dispose();
            base.Dispose();
        }

        private static bool WaitFor(Func<bool> condition, int ms = 5000)
        {
            DateTime until = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < until)
            {
                if (condition()) return true;
                Thread.Sleep(25);
            }
            return condition();
        }

        private sealed class App(TcpClient client)
        {
            private readonly StreamReader reader = new(client.GetStream(), Encoding.UTF8);

            public void Send(string json)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
                client.GetStream().Write(bytes);
            }

            public void SendRaw(string text)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                client.GetStream().Write(bytes);
            }

            /// <summary>Reads messages until one with the given command arrives.</summary>
            public JsonElement Read(string command, int timeoutMs = 5000)
            {
                client.ReceiveTimeout = timeoutMs;
                while (true)
                {
                    string? line = reader.ReadLine();
                    Assert.NotNull(line);
                    JsonElement json = JsonDocument.Parse(line).RootElement;
                    if (command == json.GetProperty("command").GetString()) return json;
                }
            }

            /// <summary>True if nothing arrives in the given time.</summary>
            public bool Quiet(int ms = 1000)
            {
                client.ReceiveTimeout = ms;
                try
                {
                    return null == reader.ReadLine();
                }
                catch (IOException)
                {
                    return true;
                }
                finally
                {
                    client.ReceiveTimeout = 5000;
                }
            }
        }

        private App Connect()
        {
            TcpClient client = new();
            client.Connect(IPAddress.Loopback, port);
            client.ReceiveTimeout = 5000;
            clients.Add(client);
            return new App(client);
        }

        private static string Part(string id, string bib, string first, string last = "Runner", string distance = "5K", string gender = "F", string birthdate = "01/02/1990", string mobile = "", bool sms = false, bool? checkedIn = null)
            => checkedIn is bool c
            ? JsonSerializer.Serialize(new
            {
                id,
                bib,
                first,
                last,
                birthdate,
                gender,
                distance,
                mobile,
                sms,
                apparel = "",
                updatedAt = 0,
                checked_in = c,
            })
            : JsonSerializer.Serialize(new
            {
                id,
                bib,
                first,
                last,
                birthdate,
                gender,
                distance,
                mobile,
                sms,
                apparel = "",
                updatedAt = 0,
                chronokeepInfo = "",
                uploaded = false,
            });

        private int CallCount(string name)
        {
            lock (fakeWindow.Calls)
            {
                return fakeWindow.Calls.Count(c => c == name);
            }
        }

        private static string Person(string id, string bib, string first) =>
            $$"""{"id":"{{id}}","bib":"{{bib}}","first":"{{first}}","last":"Runner","birthdate":"1990/01/02","gender":"Woman","distance":"5K","mobile":"","sms":false,"apparel":""}""";

        [Fact]
        public void Accented_names_are_kept_however_the_message_is_split()
        {
            string people = string.Join(",", Enumerable.Range(1, 200).Select(i => Person("", i.ToString(), $"Éé{i}ñöü{new string('é', i % 7)}")));

            Connect().Send($$"""{"command":"participant_add_update","participants":[{{people}}]}""");

            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier).Count == 200));
            Assert.DoesNotContain(Db.GetParticipants(theEvent.Identifier), p => p.FirstName.Contains('\uFFFD'));
        }

        [Theory]
        [InlineData("participant_update")]
        [InlineData("participant_add_update")]
        public void A_change_from_the_app_counts_as_edited_here(string command)
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/01/02", "Woman");
            string Message(string bib)
            {
                string person = Person(p.EventSpecific.Identifier.ToString(), bib, "Jane");
                return command == "participant_update"
                    ? $$"""{"command":"{{command}}","participant":{{person}}}"""
                    : $$"""{"command":"{{command}}","participants":[{{person}}]}""";
            }
            EventSpecific Saved() => Db.GetParticipants(theEvent.Identifier)[0].EventSpecific;
            App app = Connect();

            app.Send(Message("70"));
            Assert.True(WaitFor(() => Saved().Bib == "70"));
            Assert.True(Saved().UploadedVersion < Saved().Version);

            // Sending the same details again isn't another edit.
            int version = Saved().Version;
            app.Send(Message("70"));
            app.Send(Message("71"));
            Assert.True(WaitFor(() => Saved().Bib == "71"));
            Assert.Equal(version + 1, Saved().Version);
        }

        [Fact]
        public void Birthdates_are_sent_the_way_the_app_reads_them()
        {
            // The app reads M/d/yyyy, and closes when someone with anything else is opened.
            AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/01/02", "Woman");
            App app = Connect();

            app.Send("{\"command\":\"participant_get\"}");

            JsonElement sent = Assert.Single(app.Read("registration_participants").GetProperty("participants").EnumerateArray());
            Assert.Equal("1/2/1990", sent.GetProperty("birthdate").GetString());
        }

        [Theory]
        [InlineData("participant_update")]
        [InlineData("participant_add_update")]
        public void A_change_from_the_app_keeps_the_words_the_event_uses(string command)
        {
            theEvent.UseMaleFemale = true;
            Db.UpdateEvent(theEvent);
            // The event is read when the server starts.
            StopServer();
            StartServer();
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/03/04", "Not Specified");
            string person = $$"""{"id":"{{p.EventSpecific.Identifier}}","bib":"70","first":"Jane","last":"Runner","birthdate":"3/4/1990","gender":"Woman","distance":"5K","mobile":"","sms":false,"apparel":""}""";

            Connect().Send(command == "participant_update"
                ? $$"""{"command":"{{command}}","participant":{{person}}}"""
                : $$"""{"command":"{{command}}","participants":[{{person}}]}""");

            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier)[0].Bib == "70"));
            Participant saved = Db.GetParticipants(theEvent.Identifier)[0];
            Assert.Equal(("Female", "1990/03/04"), (saved.Gender, saved.Birthdate));
        }

        [Fact]
        public void Connect_RepliesWithTheServerName()
        {
            App app = Connect();
            app.Send("{\"command\":\"connect\",\"reads\":false,\"sightings\":false}");
            JsonElement json = app.Read("registration_connection_successful");
            Assert.Equal("Finish Laptop", json.GetProperty("name").GetString());
            Assert.Equal(Constants.Network.CHRONOKEEP_REGISTRATION_TYPE, json.GetProperty("kind").GetString());
            Assert.Equal(Constants.Network.CHRONOKEEP_REGISTRATION_VERS, json.GetProperty("version").GetInt32());
        }

        [Fact]
        public void GetParticipants_SendsParticipantsAndDistances()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            App app = Connect();

            app.Send("{\"command\":\"participant_get\"}");
            JsonElement json = app.Read("registration_participants");

            Assert.Equal(["10K", "5K"], json.GetProperty("distances").EnumerateArray().Select(d => d.GetString()).Order());
            JsonElement sent = Assert.Single(json.GetProperty("participants").EnumerateArray());
            Assert.Equal(p.EventSpecific.Identifier.ToString(), sent.GetProperty("id").GetString());
            Assert.Equal("7", sent.GetProperty("bib").GetString());
            Assert.Equal("Jane", sent.GetProperty("first").GetString());
            Assert.Equal("5K", sent.GetProperty("distance").GetString());
        }

        [Fact]
        public void AddParticipant_SavesItAndSendsEveryAppTheNewList()
        {
            App adder = Connect();
            App other = Connect();
            adder.Send("{\"command\":\"participant_get\"}");
            adder.Read("registration_participants");
            other.Send("{\"command\":\"participant_get\"}");
            other.Read("registration_participants");

            adder.Send($"{{\"command\":\"participant_add\",\"participant\":{Part("abc-123", "9", "Sam", mobile: "5555550100", sms: true)}}}");

            JsonElement json = other.Read("registration_participants");
            JsonElement sam = Assert.Single(json.GetProperty("participants").EnumerateArray(), p => "Sam" == p.GetProperty("first").GetString());
            // The app asked for texts, which nothing sends.
            Assert.False(sam.GetProperty("sms").GetBoolean());
            Assert.Equal(0, Count("eventspecific", "eventspecific_sms_enabled!=0"));
            Participant saved = Assert.Single(Db.GetParticipants(theEvent.Identifier));
            Assert.Equal("Sam", saved.FirstName);
            Assert.Equal("9", saved.Bib);
            Assert.Equal("5K", saved.Distance);
            Assert.True(WaitFor(() => CallCount("UpdateParticipantsFromRegistration") >= 1));
        }

        private Participant Entered(string bib, string street = "") => Assert.IsType<Participant>(Db.AddParticipant(new(
            "Sam", "Runner", street, "", "", "", "1990/01/02",
            new EventSpecific(theEvent.Identifier, fiveK.Identifier, "5K", bib, 0, "Needs a ride", "", "", false, "", ""),
            "sam@example.com", "", "555-0100", "", "", "", "Man", "", "")));

        [Theory]
        [InlineData("", "", "")]
        [InlineData("", "a9", "A9")]
        [InlineData("A9", "", "A9")]
        [InlineData("A9", "a9", "A9")]
        public void AddParticipant_AlreadyEntered_UpdatesTheirEntry(string bib, string sent, string expected)
        {
            Participant first = Entered(bib, "1 Main St");
            App app = Connect();

            app.Send($"{{\"command\":\"participant_add\",\"participant\":{Part("abc", sent, "sam", checkedIn: true, gender: "")}}}");
            app.Read("registration_participants");

            Participant saved = Assert.Single(Db.GetParticipants(theEvent.Identifier));
            Assert.Equal((first.EventSpecific.Identifier, expected, "Needs a ride", "sam@example.com", "555-0100", "Man", true),
                (saved.EventSpecific.Identifier, saved.Bib, saved.Comments, saved.Email, saved.Mobile, saved.Gender, saved.IsCheckedIn));
            Assert.Equal(bib != expected, saved.EventSpecific.UploadedVersion < saved.EventSpecific.Version);
        }

        [Theory]
        [InlineData("10", "5K", "01/02/1990")]
        [InlineData("9", "10K", "01/02/1990")]
        [InlineData("", "5K", "01/02/2015")]
        public void AddParticipant_SomeoneElse_IsAdded(string bib, string distance, string birthdate)
        {
            Participant first = Entered("9");
            App app = Connect();

            app.Send($"{{\"command\":\"participant_add\",\"participant\":{Part("abc", bib, "Sam", distance: distance, birthdate: birthdate)}}}");
            app.Read("registration_participants");

            List<Participant> saved = Db.GetParticipants(theEvent.Identifier);
            Assert.Equal(2, saved.Count);
            Assert.Contains(saved, x => x.EventSpecific.Identifier == first.EventSpecific.Identifier && x.Bib == "9" && x.Comments == "Needs a ride");
        }

        [Fact]
        public void GetParticipants_SaysWhoIsCheckedIn()
        {
            Participant waiting = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            Participant here = AddParticipant(theEvent.Identifier, fiveK, "8", "Sam", "Runner");
            here.EventSpecific.CheckIn();
            Db.UpdateParticipant(here);
            App app = Connect();

            app.Send("{\"command\":\"participant_get\"}");
            JsonElement json = app.Read("registration_participants");

            List<JsonElement> sent = [.. json.GetProperty("participants").EnumerateArray()];
            Assert.False(sent.Single(x => "Jane" == x.GetProperty("first").GetString()).GetProperty("checked_in").GetBoolean());
            Assert.True(sent.Single(x => "Sam" == x.GetProperty("first").GetString()).GetProperty("checked_in").GetBoolean());
        }

        [Fact]
        public void AddParticipant_CheckedIn_ChecksThemIn()
        {
            App app = Connect();
            app.Send($"{{\"command\":\"participant_add\",\"participant\":{Part("abc-123", "9", "Sam", checkedIn: true)}}}");
            app.Read("registration_participants");
            Assert.True(Assert.Single(Db.GetParticipants(theEvent.Identifier)).IsCheckedIn);
        }

        [Fact]
        public void UpdateParticipant_CheckedIn_ChecksThemIn_AndLeavingItOutDoesNotUndoIt()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            string id = p.EventSpecific.Identifier.ToString();
            App app = Connect();

            app.Send($"{{\"command\":\"participant_update\",\"participant\":{Part(id, "7", "Jane", checkedIn: true)}}}");
            app.Read("registration_participants");
            Assert.True(Assert.Single(Db.GetParticipants(theEvent.Identifier)).IsCheckedIn);

            // older apps don't send it, and a false doesn't take it back either
            app.Send($"{{\"command\":\"participant_update\",\"participant\":{Part(id, "70", "Jane")}}}");
            app.Read("registration_participants");
            app.Send($"{{\"command\":\"participant_update\",\"participant\":{Part(id, "71", "Jane", checkedIn: false)}}}");
            app.Read("registration_participants");
            Participant updated = Assert.Single(Db.GetParticipants(theEvent.Identifier));
            Assert.Equal("71", updated.Bib);
            Assert.True(updated.IsCheckedIn);
        }

        [Fact]
        public void AddUpdateParticipants_CheckedIn_ChecksThemIn()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":[" +
                Part(p.EventSpecific.Identifier.ToString(), "7", "Jane", checkedIn: true) + "," +
                Part("", "8", "Max", gender: "M", checkedIn: true) + "," +
                Part("", "9", "Lee", gender: "M") + "]}");

            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier).Count == 3));
            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier).Single(x => "Jane" == x.FirstName).IsCheckedIn));
            List<Participant> saved = Db.GetParticipants(theEvent.Identifier);
            Assert.True(saved.Single(x => "Max" == x.FirstName).IsCheckedIn);
            Assert.False(saved.Single(x => "Lee" == x.FirstName).IsCheckedIn);
        }

        [Fact]
        public void AddParticipant_UnknownDistance_AddsItAndWarns()
        {
            Connect().Send($"{{\"command\":\"participant_add\",\"participant\":{Part("abc-123", "9", "Sam", distance: "Marathon ")}}}");

            Assert.True(WaitFor(() => CallCount("ShowRegistrationWarning") == 1));
            Assert.Equal("Marathon", Assert.Single(Db.GetParticipants(theEvent.Identifier)).Distance);
            Assert.Contains(Db.GetDistances(theEvent.Identifier), x => x.Name == "Marathon");
        }

        [Fact]
        public void AddParticipant_WithoutADistance_IsAnError()
        {
            App app = Connect();
            app.Send($"{{\"command\":\"participant_add\",\"participant\":{Part("abc-123", "9", "Sam", distance: " ")}}}");
            Assert.Equal("DISTANCE_NOT_FOUND", app.Read("registration_error").GetProperty("error").GetString());
            Assert.Empty(Db.GetParticipants(theEvent.Identifier));
        }

        [Fact]
        public void UpdateParticipant_ChangesTheSavedParticipant()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            App app = Connect();

            app.Send($"{{\"command\":\"participant_update\",\"participant\":{Part(p.EventSpecific.Identifier.ToString(), "70", "Jane", distance: "10K")}}}");

            app.Read("registration_participants");
            Participant updated = Assert.Single(Db.GetParticipants(theEvent.Identifier));
            Assert.Equal("70", updated.Bib);
            Assert.Equal("10K", updated.Distance);
        }

        [Theory]
        [InlineData("participant_update", "70")]
        [InlineData("participant_add_update", "70")]
        [InlineData("participant_update", "")]
        [InlineData("participant_add_update", "")]
        public void Someone_with_an_id_that_isnt_from_here_is_added_once(string command, string bib)
        {
            AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            string person = Part("website-999", bib, "Nobody", checkedIn: true);
            string message = command == "participant_update"
                ? $"{{\"command\":\"{command}\",\"participant\":{person}}}"
                : $"{{\"command\":\"{command}\",\"participants\":[{person}]}}";
            App app = Connect();

            app.Send(message);
            app.Read("registration_participants");
            app.Send(message);
            app.Read("registration_participants");

            Assert.Equal(2, Db.GetParticipants(theEvent.Identifier).Count);
            Participant saved = Db.GetParticipants(theEvent.Identifier).Single(x => x.FirstName == "Nobody");
            Assert.Equal((bib, "5K", true), (saved.Bib, saved.Distance, saved.IsCheckedIn));
        }

        [Fact]
        public void Someone_else_with_the_same_id_is_added()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/01/02", "Woman");
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":["
                + Part(p.EventSpecific.Identifier.ToString(), "8", "Max", "Other", gender: "M") + "]}");

            app.Read("registration_participants");
            Assert.Equal([("7", "Jane"), ("8", "Max")], Db.GetParticipants(theEvent.Identifier).Select(x => (x.Bib, x.FirstName)).Order());
        }

        [Fact]
        public void Someone_sent_twice_in_one_upload_is_added_once()
        {
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":["
                + Part("", "8", "Max") + "," + Part("website-1", "8", "Max", checkedIn: true) + "]}");

            app.Read("registration_participants");
            Assert.True(Assert.Single(Db.GetParticipants(theEvent.Identifier)).IsCheckedIn);
        }

        [Theory]
        [InlineData("7", "10K")]     // moved to another distance here
        [InlineData("7", "Five K")]  // the distance was renamed here
        [InlineData("8", "Five K")]
        public void Someone_already_here_isnt_added_again_when_their_id_isnt_from_here(string bib, string distance)
        {
            AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/01/02", "Woman");
            App app = Connect();

            app.Send($$"""{"command":"participant_add_update","participants":[{{Person("website-1", bib, "Jane").Replace("5K", distance)}}]}""");

            app.Read("registration_participants");
            Assert.Equal(bib, Assert.Single(Db.GetParticipants(theEvent.Identifier)).Bib);
            Assert.Equal(2, Db.GetDistances(theEvent.Identifier).Count);
        }

        [Fact]
        public void AddUpdateParticipants_AddsNewAndUpdatesExisting()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":[" +
                Part(p.EventSpecific.Identifier.ToString(), "77", "Jane") + "," +
                Part("", "8", "Max", gender: "M") + "," +
                Part("", "9", "Lost", distance: "") + "]}");

            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier).Count == 2));
            List<Participant> saved = Db.GetParticipants(theEvent.Identifier);
            Assert.Equal("77", saved.Single(x => "Jane" == x.FirstName).Bib);
            Assert.Equal("8", saved.Single(x => "Max" == x.FirstName).Bib);
        }

        [Fact]
        public void AddUpdateParticipants_UnknownDistance_IsAddedOnce()
        {
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":[" +
                Part("", "8", "Max", gender: "M", distance: "5k") + "," +
                Part("", "9", "Lost", distance: "Marathon") + "," +
                Part("", "10", "Found", distance: "marathon ") + "," +
                Part("", "11", "Blank", distance: "") + "]}");

            JsonElement sent = app.Read("registration_participants");
            Assert.Contains("Marathon", sent.GetProperty("distances").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(["5K", "Marathon", "Marathon"], Db.GetParticipants(theEvent.Identifier).OrderBy(x => int.Parse(x.Bib)).Select(x => x.Distance));
            Assert.Equal(3, Db.GetDistances(theEvent.Identifier).Count);
            Assert.True(WaitFor(() => CallCount("ShowRegistrationWarning") == 1));
        }

        [Fact]
        public void AddUpdateParticipants_SomeoneSentWithADistancesOldName_StaysInIt()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":[" + Part(p.EventSpecific.Identifier.ToString(), "77", "Jane", distance: "Five K") + "]}");

            app.Read("registration_participants");
            Participant saved = Assert.Single(Db.GetParticipants(theEvent.Identifier));
            Assert.Equal(("77", "5K"), (saved.Bib, saved.Distance));
            Assert.Equal(2, Db.GetDistances(theEvent.Identifier).Count);
            Assert.True(WaitFor(() => CallCount("ShowRegistrationWarning") == 1));
        }

        [Fact]
        public void The_warning_says_what_happened()
        {
            DistanceWarning warning = new();
            Assert.Equal("", warning.Message());

            warning.Added.AddRange(["10K", "Marathon"]);
            warning.Kept = 1;
            warning.Unknown.Add("5K");
            warning.Missing = 2;

            Assert.Equal("The registration app sent people in distances this event didn't have, so they were added: 10K, Marathon. Check them on the Distances page.\n\n"
                + "1 person already in this event was sent with a distance it doesn't have (5K), and kept the distance they're in here.\n\n"
                + "2 people were sent without a distance and weren't added.", warning.Message());
        }

        [Theory]
        [InlineData("71", "5K", "Woman")]
        [InlineData("7", "10K", "Woman")]
        [InlineData("7", "5K", "Man")]
        public void Sending_someone_with_a_change_recalculates_results(string bib, string distance, string gender)
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/01/02", "Woman");
            Db.AddChipRead(new ChipRead(theEvent.Identifier, Constants.Timing.LOCATION_FINISH, "7", DateTime.Now, Constants.Timing.CHIPREAD_STATUS_NONE));
            string person = Person(p.EventSpecific.Identifier.ToString(), bib, "Jane").Replace("5K", distance).Replace("Woman", gender);
            App app = Connect();

            app.Send($$"""{"command":"participant_add_update","participants":[{{person}}]}""");

            app.Read("registration_participants");
            Assert.Equal(1, CallCount("NetworkClearResults"));
        }

        [Theory]
        [InlineData("participant_update")]
        [InlineData("participant_add_update")]
        public void Sending_someone_who_hasnt_changed_keeps_the_results(string command)
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner", "1990/01/02", "Woman");
            Db.AddChipRead(new ChipRead(theEvent.Identifier, Constants.Timing.LOCATION_FINISH, "7", DateTime.Now, Constants.Timing.CHIPREAD_STATUS_NONE));
            string person = Person(p.EventSpecific.Identifier.ToString(), "7", "Jane");
            App app = Connect();

            app.Send(command == "participant_update"
                ? $$"""{"command":"{{command}}","participant":{{person}}}"""
                : $$"""{"command":"{{command}}","participants":[{{person}}]}""");

            app.Read("registration_participants");
            Assert.Equal(0, CallCount("NetworkClearResults"));
        }

        [Fact]
        public void AddUpdateParticipants_ChecksInSomeoneWithoutABib()
        {
            Participant p = AddParticipant(theEvent.Identifier, fiveK, "", "Jane", "Runner");
            App app = Connect();

            app.Send("{\"command\":\"participant_add_update\",\"participants\":[" +
                Part(p.EventSpecific.Identifier.ToString(), "", "Jane", checkedIn: true) + "]}");

            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier).Single().IsCheckedIn));
        }

        [Fact]
        public void PeopleRemovedFromTheRace_AreNotSent()
        {
            Participant gone = AddParticipant(theEvent.Identifier, fiveK, "7", "Jane", "Runner");
            gone.EventSpecific.Removed = "removed_removed";
            Db.UpdateParticipant(gone);
            AddParticipant(theEvent.Identifier, fiveK, "8", "Max", "Runner");
            App app = Connect();

            app.Send("{\"command\":\"participant_get\"}");

            JsonElement people = app.Read("registration_participants").GetProperty("participants");
            Assert.Equal("Max", Assert.Single(people.EnumerateArray()).GetProperty("first").GetString());
        }

        [Fact]
        public void APortInUse_IsReportedInsteadOfEndingTheProgram()
        {
            RegistrationWorker second = new(Db, FakeMainWindow.Create(out _), IPAddress.Loopback, port);

            Assert.False(second.Open());
            Assert.False(second.IsRunning());
            // Nothing catches an error on the thread it runs on, so this would end the test run.
            Thread run = new(second.Run) { IsBackground = true };
            run.Start();
            Assert.True(run.Join(5000));
            Assert.True(worker.IsRunning());
        }

        [Fact]
        public void TheServer_CanStartAgainOnTheSamePortWithAppsConnected()
        {
            App app = Connect();
            app.Send("{\"command\":\"participant_get\"}");
            app.Read("registration_participants");
            worker.Stop();
            Assert.True(thread.Join(8000));

            RegistrationWorker again = new(Db, FakeMainWindow.Create(out _), IPAddress.Loopback, port);
            Assert.True(again.Open());
            Thread run = new(again.Run) { IsBackground = true };
            run.Start();
            App back = Connect();
            back.Send("{\"command\":\"participant_get\"}");
            back.Read("registration_participants");
            again.Stop();
            Assert.True(run.Join(8000));
        }

        [Fact]
        public void Stopping_CountsAsStoppedRightAway()
        {
            worker.Stop();
            Assert.False(worker.IsRunning());
        }

        [Fact]
        public void AddUpdateParticipants_SendsEveryAppTheNewList()
        {
            App adder = Connect();
            App other = Connect();
            other.Send("{\"command\":\"participant_get\"}");
            other.Read("registration_participants");

            adder.Send("{\"command\":\"participant_add_update\",\"participants\":[" + Part("", "8", "Max", gender: "M") + "]}");

            JsonElement json = other.Read("registration_participants");
            Assert.Contains(json.GetProperty("participants").EnumerateArray(), p => "Max" == p.GetProperty("first").GetString());
        }

        [Theory]
        [InlineData("participant_add", "555-0002", true)]
        [InlineData("participant_add", "555-0100", false)]
        [InlineData("participant_add_update", "555-0002", true)]
        [InlineData("participant_add_update", "555-0100", false)]
        public void Another_entry_from_an_app_is_marked_as_edited_when_it_changes_someones_details(string command, string mobile, bool edited)
        {
            AddDistance(theEvent.Identifier, "10K");
            Entered("9");
            string sent = Part("", "10", "Sam", distance: "10K", gender: "Man", mobile: mobile);

            Connect().Send(command == "participant_add" ? $"{{\"command\":\"{command}\",\"participant\":{sent}}}" : $"{{\"command\":\"{command}\",\"participants\":[{sent}]}}");

            Assert.True(WaitFor(() => Db.GetParticipants(theEvent.Identifier).Count == 2));
            Assert.All(Db.GetParticipants(theEvent.Identifier), p => Assert.Equal((edited, mobile), (p.EventSpecific.WasEdited, p.Mobile)));
        }

        [Fact]
        public void UnknownCommand_IsAnError()
        {
            App app = Connect();
            app.Send("{\"command\":\"make_coffee\"}");
            Assert.Equal("UNKNOWN_MESSAGE", app.Read("registration_error").GetProperty("error").GetString());
        }

        [Fact]
        public void MessageSplitAcrossPackets_IsHandledOnceComplete()
        {
            App app = Connect();
            app.SendRaw("{\"command\":\"conn");
            Assert.True(app.Quiet(300));
            app.SendRaw("ect\"}\n");
            Assert.Equal("Finish Laptop", app.Read("registration_connection_successful").GetProperty("name").GetString());
        }

        [Fact]
        public void Stop_TellsTheAppsAndStops()
        {
            App app = Connect();
            app.Send("{\"command\":\"connect\"}");
            app.Read("registration_connection_successful");

            worker.Stop();

            // The server checks whether to stop every half second.
            app.Read("disconnect", 2000);
            Assert.True(thread.Join(8000));
            Assert.False(worker.IsRunning());
        }

        [Fact]
        public async Task Stopping_WaitsForTheLastMessageToBeSent()
        {
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            using TcpClient app = new();
            app.Connect((IPEndPoint)listener.LocalEndpoint);
            using Socket sock = listener.AcceptSocket();
            // Too big to go out until the app reads some of it.
            string message = new('x', 8_000_000);
            // One that isn't running, so nothing else is using its lists.
            RegistrationWorker idle = new(Db, FakeMainWindow.Create(out _), IPAddress.Loopback, port);
            Private(idle, "AddClient", sock);
            Private(idle, "SendMessage", sock, message);
            // It's been taken out of the queue once some of it arrives.
            Assert.True(WaitFor(() => app.Available > 0));

            Task<string> received = Task.Run(async () =>
            {
                await Task.Delay(50);
                using StreamReader reader = new(app.GetStream(), Encoding.UTF8);
                return await reader.ReadToEndAsync();
            }, TestContext.Current.CancellationToken);
            Private(idle, "FinishSending", sock);
            sock.Close();

            Assert.Equal(message.Length + 1, (await received).Length);
        }

        private static void Private(RegistrationWorker worker, string method, params object[] arguments)
            => typeof(RegistrationWorker).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(worker, arguments);
    }

    /// <summary>Discovery replies, listening on 127.0.0.1 instead of the multicast group.</summary>
    public class DiscoveryTests : IDisposable
    {
        private readonly int port;
        private readonly string directory = Path.Combine(Path.GetTempPath(), "chronokeep-tests", Guid.NewGuid().ToString("N"));
        private ZeroConf? server;
        private Thread? thread;

        public DiscoveryTests()
        {
            // Errors go here instead of whatever log the last test used.
            Directory.CreateDirectory(directory);
            Helpers.Globals.ErrorLogPath = Path.Combine(directory, "error_log.txt");
            using UdpClient free = new(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)free.Client.LocalEndPoint!).Port;
        }

        public void Dispose()
        {
            server?.Stop();
            thread?.Join(5000);
            try { Directory.Delete(directory, true); } catch { }
        }

        private void Start(string? name)
        {
            server = new ZeroConf(name, IPAddress.Loopback, port);
            thread = new Thread(server.Run) { IsBackground = true };
            thread.Start();
            Thread.Sleep(200);
        }

        private static string? Ask(int port, string message)
        {
            using UdpClient client = new(new IPEndPoint(IPAddress.Loopback, 0));
            client.Client.ReceiveTimeout = 2000;
            byte[] bytes = Encoding.UTF8.GetBytes(message);
            client.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Loopback, port));
            IPEndPoint from = new(IPAddress.Any, 0);
            try
            {
                return Encoding.UTF8.GetString(client.Receive(ref from));
            }
            catch (SocketException)
            {
                return null;
            }
        }

        [Fact]
        public void Discover_RepliesWithNameIdAndRegistrationPort()
        {
            Start("Finish Laptop");

            string? reply = Ask(port, Constants.Network.CHRONOKEEP_ZCONF_CONNECT_MSG);

            // The Registration app strips the brackets and splits on '|' (ServerFinder.kt).
            Assert.NotNull(reply);
            Assert.StartsWith("[", reply);
            Assert.EndsWith("]", reply);
            string[] parts = reply.Trim('[', ']').Split('|');
            Assert.Equal(3, parts.Length);
            Assert.Equal("Finish Laptop", parts[0]);
            Assert.Equal(10, parts[1].Length);
            Assert.Equal(NetCore.GetTcpPort().ToString(), parts[2]);
        }

        [Fact]
        public void Discover_WithoutAName_UsesTheDefault()
        {
            Start(null);
            string? reply = Ask(port, Constants.Network.CHRONOKEEP_ZCONF_CONNECT_MSG);
            Assert.StartsWith($"[{Constants.Network.DEFAULT_CHRONOKEEP_SERVER_NAME}|", reply);
        }

        [Fact]
        public void Discover_IgnoresCaseAndSurroundingSpace()
        {
            Start("Finish Laptop");
            Assert.NotNull(Ask(port, $"  {Constants.Network.CHRONOKEEP_ZCONF_CONNECT_MSG.ToLower()}\n"));
        }

        [Fact]
        public void OtherMessages_GetNoReply()
        {
            Start("Finish Laptop");
            Assert.Null(Ask(port, "hello"));
            // Still answers afterwards.
            Assert.NotNull(Ask(port, Constants.Network.CHRONOKEEP_ZCONF_CONNECT_MSG));
        }

        [Fact]
        public void APortThatCantBeUsed_IsReportedInsteadOfEndingTheProgram()
        {
            // This isn't one of this computer's addresses.
            ZeroConf elsewhere = new("Finish Laptop", IPAddress.Parse("192.0.2.1"), port);

            Assert.False(elsewhere.Open());
            Thread run = new(elsewhere.Run) { IsBackground = true };
            run.Start();
            Assert.True(run.Join(5000));
        }

        [Fact]
        public void Stop_EndsTheServer()
        {
            Start("Finish Laptop");
            Assert.True(ZeroConf.IsRunning());
            server!.Stop();
            Assert.True(thread!.Join(5000));
            Assert.False(ZeroConf.IsRunning());
            // A normal stop isn't an error.
            string log = Path.Combine(directory, "error_log.txt");
            Assert.False(File.Exists(log) && File.ReadAllText(log).Contains("ZeroConf"));
        }
    }
}
