using Chronokeep.Agents;
using Chronokeep.Constants;
using Chronokeep.Objects;
using System.Data.SQLite;
using System.Text.Json;
using Constant = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Agents
{
    /// <summary>What agents can ask for, and what they can never get or do.</summary>
    public class AgentToolsTests : AgentTestBase
    {
        private Distance fiveK = null!;

        private void Race()
        {
            SetupEvent(configure: e => e.CommonStartFinish = false);
            fiveK = AddRaceDistance();
            AddRunner(fiveK, "1", "Ann");
            AddRunner(fiveK, "2", "Bob", "M");
            Run("1", 1500);
            ReadAt(Chip("1"), 1510);
            Run("2", 1600);
            ProcessDistance();
        }

        private static List<string?> Values(JsonElement items, string field) => [.. items.EnumerateArray().Select(i => i.TryGetProperty(field, out JsonElement v) ? v.ToString() : null)];

        /// <summary>Everything every tool says about the current event.</summary>
        private string Everything() => string.Concat(
            Tools.ListEvents(), Tools.GetEvent(), Tools.FindProblems(), Tools.ListPeople(), Tools.ListResults(point: "All"), Tools.ListReads(),
            Tools.GetPerson(bib: "1"), Tools.GetPerson(bib: "2"), Tools.GetPerson(name: "a"));

        [Fact]
        public void A_bib_is_found_however_its_written()
        {
            SetupEvent(configure: e => e.CommonStartFinish = false);
            fiveK = AddRaceDistance();
            AddRunner(fiveK, "A1", "Ann");
            ReadAt(Chip("A1"), 1500);
            ProcessDistance();

            Assert.Equal(1, Read(Tools.ListReads(bib: "a1")).GetProperty("total").GetInt32());
            Assert.Equal(["A1"], Values(Read(Tools.ListPeople(search: "a1")).GetProperty("people"), "bib"));
            Assert.Equal(1, Read(Tools.GetPerson(bib: "a1")).GetProperty("results").GetArrayLength());
        }

        [Fact]
        public void A_chip_is_found_however_its_written()
        {
            Race();
            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "2", Chip = "00AB7" }]);
            ReadAt("ab7", 1700);

            Assert.Equal(["2"], Values(Read(Tools.ListReads(chip: "0Ab7")).GetProperty("reads"), "bib"));
            Assert.Empty(Problems("chips_without_bib"));
        }

        [Fact]
        public void Events_are_listed_with_the_open_one_marked()
        {
            Race();
            AddEvent("Another Race", DateString(2025));

            JsonElement events = Read(Tools.ListEvents()).GetProperty("events");

            Assert.Equal(["Routine Race", "Another Race"], Values(events, "name"));
            Assert.Equal(["True", "False"], Values(events, "open_in_chronokeep"));
            Assert.Equal(["2", "0"], Values(events, "people"));
            Assert.Equal(["5", "0"], Values(events, "reads"));
        }

        [Fact]
        public void An_event_has_its_start_distances_locations_and_course()
        {
            SetupEvent();
            Distance d = AddRaceDistance();
            int mile = AddLocation("Mile 1", 2, 30);
            AddSegment(d, mile, "First Mile", 1);

            JsonElement answer = Read(Tools.GetEvent());

            Assert.Equal("2026-06-15 08:00:00.000", answer.GetProperty("start_time").GetString());
            Assert.Contains("Mile 1", Values(answer.GetProperty("locations"), "name"));
            JsonElement distance = Assert.Single(answer.GetProperty("distances").EnumerateArray());
            Assert.Equal("First Mile", Assert.Single(distance.GetProperty("segments").EnumerateArray()).GetProperty("name").GetString());
            string[] course = [.. distance.GetProperty("course").EnumerateArray().Select(p => p.GetString()!)];
            Assert.Equal(2, course.Length);
            Assert.StartsWith("First Mile: crossing 1 of Mile 1", course[0]);
            Assert.StartsWith("Finish", course[1]);
        }

        [Fact]
        public void A_person_is_explained_by_their_bib_chip_or_name()
        {
            Race();

            string byBib = Tools.GetPerson(bib: "1");

            JsonElement answer = Read(byBib);
            Assert.Equal("Ann Bib1", answer.GetProperty("person").GetProperty("name").GetString());
            Assert.Equal(["Start", "Finish"], Values(answer.GetProperty("results"), "point"));
            Assert.Equal("0:25:00.000", answer.GetProperty("results")[1].GetProperty("clock_time").GetString());
            Assert.Equal(["Start", "Used", "Extra"], Values(answer.GetProperty("reads"), "status"));
            Assert.Contains("after they finished", answer.GetProperty("reads")[2].GetProperty("why").GetString());
            Assert.Equal(byBib, Tools.GetPerson(chip: Chip("1")));
            Assert.Equal(byBib, Tools.GetPerson(name: "ann"));
        }

        [Fact]
        public void A_name_several_people_have_lists_them()
        {
            Race();

            JsonElement answer = Read(Tools.GetPerson(name: "bib"));

            Assert.Equal(2, answer.GetProperty("total").GetInt32());
            Assert.Equal(["1", "2"], Values(answer.GetProperty("people"), "bib").Order());
        }

        [Fact]
        public void A_chip_nobody_has_is_explained()
        {
            Race();
            ReadAt("MYSTERY", 1700);
            ProcessDistance();

            JsonElement answer = Read(Tools.GetPerson(chip: "MYSTERY"));

            Assert.False(answer.TryGetProperty("person", out _));
            Assert.Contains("isn't assigned to a bib", Assert.Single(answer.GetProperty("reads").EnumerateArray()).GetProperty("why").GetString());
            Assert.Empty(answer.GetProperty("results").EnumerateArray());
            Assert.Equal(["chips_without_bib"], Values(answer.GetProperty("problems"), "kind"));
        }

        [Fact]
        public void Many_reads_that_say_the_same_thing_are_shortened_for_a_person()
        {
            Race();
            for (int i = 0; i < 50; i++)
            {
                ReadAt(Chip("2"), 1601 + i);
            }
            ProcessDistance();

            JsonElement reads = Read(Tools.GetPerson(bib: "2")).GetProperty("reads");

            Assert.Equal(5, reads.GetArrayLength());
            Assert.Equal(48, reads[3].GetProperty("more").GetInt32());
            Assert.Equal(52, Read(Tools.ListReads(bib: "2")).GetProperty("total").GetInt32());
        }

        [Fact]
        public void Reads_can_be_narrowed_down_and_read_in_pages()
        {
            Race();

            Assert.Equal(["Extra"], Values(Read(Tools.ListReads(status: "extra")).GetProperty("reads"), "status"));
            Assert.Equal(2, Read(Tools.ListReads(location: "start")).GetProperty("total").GetInt32());
            Assert.Equal(2, Read(Tools.ListReads(from: "08:25:00", to: "08:25:10")).GetProperty("total").GetInt32());
            JsonElement page = Read(Tools.ListReads(limit: 2, offset: 4));
            Assert.Equal(5, page.GetProperty("total").GetInt32());
            Assert.Equal(1, page.GetProperty("reads").GetArrayLength());
        }

        [Fact]
        public void Results_are_finishes_in_order_unless_asked_for_more()
        {
            Race();

            JsonElement answer = Read(Tools.ListResults());

            Assert.Equal(["1", "2"], Values(answer.GetProperty("results"), "bib"));
            Assert.Equal(["1", "2"], Values(answer.GetProperty("results"), "place"));
            Assert.Equal(4, Read(Tools.ListResults(point: "all")).GetProperty("total").GetInt32());
            Assert.Equal(2, Read(Tools.ListResults(point: "Start", distance: "5k")).GetProperty("total").GetInt32());
        }

        [Fact]
        public void People_and_problems_can_be_narrowed_down()
        {
            Race();
            AddRunner(fiveK, "3", "Cat");
            ReadAt(Chip("3"), 5, Constant.LOCATION_START);
            ProcessDistance();

            Assert.Equal(["3"], Values(Read(Tools.ListPeople(status: "started")).GetProperty("people"), "bib"));
            Assert.Equal(3, Read(Tools.ListPeople(distance: "5K")).GetProperty("total").GetInt32());
            Assert.Equal(["no_finish"], Values(Read(Tools.FindProblems(bib: "3")).GetProperty("problems"), "kind"));
            Assert.Equal(0, Read(Tools.FindProblems(kind: "too_fast")).GetProperty("total").GetInt32());
        }

        [Fact]
        public void Mistakes_are_explained_to_the_agent()
        {
            Race();

            Assert.Contains("no event 99", Assert.Throws<AgentException>(() => Tools.GetEvent(99)).Message);
            Assert.Contains("Give a bib", Assert.Throws<AgentException>(() => Tools.GetPerson()).Message);
            Assert.Contains("no bib 99", Assert.Throws<AgentException>(() => Tools.GetPerson(bib: "99")).Message);
            Assert.Contains("5K", Assert.Throws<AgentException>(() => Tools.ListResults(distance: "Marathon")).Message);
            Assert.Contains("HH:mm:ss", Assert.Throws<AgentException>(() => Tools.ListReads(from: "noon")).Message);
        }

        [Fact]
        public void Changes_are_seen_the_next_time_an_agent_asks()
        {
            Race();
            Assert.Equal(2, Read(Tools.ListPeople()).GetProperty("total").GetInt32());

            AddRunner(fiveK, "3");

            Assert.Equal(3, Read(Tools.ListPeople()).GetProperty("total").GetInt32());
        }

        [Fact]
        public void It_is_off_until_turned_on_and_stops_once_turned_off()
        {
            Race();
            Assert.NotEmpty(Tools.ListEvents());

            Db.SetAppSetting(Settings.AI_AGENTS, Settings.SETTING_FALSE);

            Assert.Contains("Settings page", Assert.Throws<AgentException>(() => Tools.ListEvents()).Message);
            Assert.Contains("Settings page", Assert.Throws<AgentException>(() => Tools.ListReads()).Message);
        }

        [Fact]
        public void New_databases_start_with_it_off()
        {
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "new.sqlite");
            SqLiteInterfaceAt(path);

            using AgentDatabase fresh = new(path);

            Assert.Contains("Settings page", Assert.Throws<AgentException>(() => new AgentTools(fresh).ListEvents()).Message);
        }

        private static void SqLiteInterfaceAt(string path)
        {
            Chronokeep.Database.SqLiteInterface made = new(path);
            made.Initialize();
            Settings.SetupSettings(made);
            Assert.Equal(Settings.SETTING_FALSE, made.GetAppSetting(Settings.AI_AGENTS)!.Value);
        }

        // SQLite can still have the file open, and Windows only allows reading it then if writing is shared.
        private byte[] DatabaseBytes()
        {
            using FileStream file = new(DbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using MemoryStream output = new();
            file.CopyTo(output);
            return output.ToArray();
        }

        [Fact]
        public void Asking_never_changes_the_database()
        {
            Race();
            byte[] before = DatabaseBytes();
            DateTime written = File.GetLastWriteTimeUtc(DbPath);

            Everything();

            Assert.Equal(before, DatabaseBytes());
            Assert.Equal(written, File.GetLastWriteTimeUtc(DbPath));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(DbPath)!, "test.sqlite-*"));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(100000)]
        public void A_database_from_another_version_is_refused_and_left_alone(int version)
        {
            Race();
            Db.SetAppSetting(Settings.DATABASE_VERSION, version.ToString());
            byte[] before = DatabaseBytes();

            Assert.Contains("version", Assert.Throws<AgentException>(() => Tools.ListEvents()).Message);

            Assert.Equal(before, DatabaseBytes());
        }

        [Fact]
        public void A_missing_database_is_not_made()
        {
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "missing.sqlite");
            using AgentDatabase missing = new(path);

            Assert.Throws<AgentException>(() => new AgentTools(missing).ListEvents());

            Assert.False(File.Exists(path));
        }

        [Fact]
        public void Saving_in_the_program_is_waited_for_and_then_given_up_on()
        {
            Race();
            TimeSpan wait = AgentDatabase.BusyWait;
            try
            {
                AgentDatabase.BusyWait = TimeSpan.FromMilliseconds(300);
                using SQLiteConnection saving = new($"Data Source={DbPath};Version=3");
                saving.Open();
                using (SQLiteCommand begin = new("BEGIN EXCLUSIVE;", saving)) begin.ExecuteNonQuery();

                Assert.Contains("try again", Assert.Throws<AgentException>(() => Tools.ListEvents()).Message, StringComparison.OrdinalIgnoreCase);

                using (SQLiteCommand end = new("ROLLBACK;", saving)) end.ExecuteNonQuery();
                Assert.NotEmpty(Tools.ListEvents());
            }
            finally
            {
                AgentDatabase.BusyWait = wait;
            }
        }

        private static readonly string[] Secrets =
        [
            "api-token", "contact@timing.example",
        ];

        // What AddRunner fills in that isn't needed to check results.
        private static readonly string[] Contacts =
        [
            "123 Main St", "Springfield", "97477", "Apt 1", "jane@example.com", "555-0100", "555-0101", "555-0199", "EC Name", "Parent",
            "01/02/1990", "1/2/1990", "1990-01-02", "comment", "owes",
        ];

        private void AddSecrets()
        {
            Db.SetAppSetting(Settings.CONTACT_EMAIL, "contact@timing.example");
            Db.AddApi(new ApiObject { Type = ApiConstants.CHRONOKEEP_RESULTS_SELF, Url = "https://results.example", AuthToken = "api-token", Nickname = "Results" });
        }

        [Fact]
        public void Answers_have_no_secrets_contact_details_or_birthdates()
        {
            Race();
            AddSecrets();

            string everything = Everything();

            Assert.Contains("Ann", everything);
            Assert.All([.. Secrets, .. Contacts], secret => Assert.DoesNotContain(secret, everything, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void The_copy_agents_read_has_no_secrets_or_contact_details()
        {
            Race();
            AddSecrets();
            Participant registered = Db.GetParticipants(TheEvent.Identifier)[0];
            registered.EventSpecific.RegistrationDate = "2026/01/15";
            Db.UpdateParticipant(registered);
            // Birthdates stay in the copy, since ages and people entered twice are worked out from them.
            string[] never = [.. Secrets, .. Contacts.Where(c => !c.Contains("19")), "2026/01/15"];

            SQLiteConnection copy = Reader.Current();

            List<string> tables = [];
            using (SQLiteCommand command = new("SELECT name FROM sqlite_master WHERE type='table';", copy))
            using (SQLiteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read()) tables.Add(reader.GetString(0));
            }
            Assert.Contains("participants", tables);
            foreach (string table in tables)
            {
                using SQLiteCommand command = new($"SELECT * FROM \"{table}\";", copy);
                using SQLiteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        Assert.DoesNotContain(Convert.ToString(reader.GetValue(i)), never);
                    }
                }
            }
        }

        [Fact]
        public void Anonymous_people_are_not_named()
        {
            SetupEvent();
            fiveK = AddRaceDistance();
            Participant person = NewParticipant(TheEvent.Identifier, fiveK, "1", "Secretive");
            Db.AddParticipant(new Participant(person.FirstName, person.LastName, "", "", "", "", person.Birthdate,
                new EventSpecific(TheEvent.Identifier, fiveK.Identifier, fiveK.Name, "1", 0, "", "", "", true, "", ""),
                "", "", "", "", "", "", "F", "", ""));
            Db.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "1", Chip = Chip("1") }]);
            AddRunner(fiveK, "2", "Anna");
            Run("1", 1500);
            ReadAt(Chip("2"), 5, Constant.LOCATION_START);
            ProcessDistance();

            string everything = Everything();

            Assert.DoesNotContain("Secretive", everything);
            Assert.Contains("(anonymous)", everything);
        }
    }
}
