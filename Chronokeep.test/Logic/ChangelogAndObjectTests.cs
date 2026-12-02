using Chronokeep.Objects;

using Chronokeep.Objects.Notifications;
using Chronokeep.Objects.Registration;
using Chronokeep.Test.Database;
using System.Text.Json;
using System.Text.RegularExpressions;
using TimingConstants = Chronokeep.Constants.Timing;
using RegistrationParticipant = Chronokeep.Objects.Registration.Participant;

namespace Chronokeep.Test.Logic
{
    /// <summary>The changelog, a help page that comes with the program.</summary>
    public class ChangelogPageTests
    {
        private static string Page() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "help", "changelog.html"));

        private static List<string> Versions() => [.. Regex.Matches(Page(), "<h3 class=\"text-center\" id=\"(v[^\"]+)\">").Select(m => m.Groups[1].Value)];

        [Fact]
        public void It_comes_with_the_program_and_lists_every_version_newest_first()
        {
            List<string> versions = Versions();
            List<Updates.Version> parsed = [.. versions.Select(v => Updates.Version.TryParse(v, out Updates.Version version) ? version : throw new FormatException(v))];

            Assert.Equal("v2.0.0", versions[0]);
            Assert.Equal("v1.7.0", versions[^1]);
            Assert.Equal(versions.Count, versions.Distinct().Count());
            for (int i = 1; i < parsed.Count; i++)
            {
                Assert.True(parsed[i - 1].Newer(parsed[i]), $"{versions[i - 1]} should be above {versions[i]}");
            }
        }

        [Fact]
        public void Every_version_lists_something()
        {
            string[] sections = Page().Split("<h3 class=\"text-center\" id=\"v")[1..];

            Assert.All(sections, s => Assert.Contains("<li>", s.Split("<hr>")[0]));
        }

        [Fact]
        public void Every_help_page_links_to_it()
        {
            string help = Path.Combine(AppContext.BaseDirectory, "help");

            Assert.All(Directory.GetFiles(help, "*.html"), p => Assert.Contains("href=\"changelog.html\"", File.ReadAllText(p)));
        }

        [Fact]
        public void The_old_changelog_files_are_gone()
        {
            Assert.False(Directory.Exists(Path.Combine(AppContext.BaseDirectory, "changelog")));
        }
    }

    public class MailgunCredentialsTests : DatabaseTestBase
    {
        private MailgunCredentials Load(string key, string domain, string fromEmail, string fromName)
        {
            Db.SetAppSetting(Constants.Settings.MAILGUN_API_KEY, key);
            Db.SetAppSetting(Constants.Settings.MAILGUN_API_URL, domain);
            Db.SetAppSetting(Constants.Settings.MAILGUN_FROM_EMAIL, fromEmail);
            Db.SetAppSetting(Constants.Settings.MAILGUN_FROM_NAME, fromName);
            return MailgunCredentials.GetCredentials(Db);
        }

        [Fact]
        public void FromSettings()
        {
            MailgunCredentials c = Load("key-123", "mg.example.com", "results@example.com", "Chronokeep Results");
            Assert.True(c.Valid());
            Assert.Equal("key-123", c.ApiKey);
            Assert.Equal("mg.example.com", c.Domain);
            Assert.Equal("api", c.Username);
            Assert.Equal("Chronokeep Results <results@example.com>", c.From());
        }

        [Fact]
        public void WithoutAName_FromIsJustTheEmail()
        {
            Assert.Equal("results@example.com", Load("key-123", "mg.example.com", "results@example.com", "").From());
        }

        [Theory]
        [InlineData("", "mg.example.com", "results@example.com")]
        [InlineData("key-123", "", "results@example.com")]
        [InlineData("key-123", "mg.example.com", "")]
        public void MissingAnyRequiredValue_IsNotValid(string key, string domain, string fromEmail)
        {
            Assert.False(Load(key, domain, fromEmail, "Name").Valid());
        }

        [Fact]
        public void NewDatabase_IsNotValid()
        {
            // The main window sets up every setting when the program starts.
            Constants.Settings.SetupSettings(Db);
            Assert.False(MailgunCredentials.GetCredentials(Db).Valid());
        }
    }

    /// <summary>
    /// Messages between the desktop registration server and the Chronokeep Registration app
    /// (D:\Chronokeep\registration, objects/responses and objects/registration).
    /// </summary>
    public class RegistrationMessageTests
    {
        private static JsonElement Json(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;

        [Fact]
        public void ConnectionSuccessful()
        {
            JsonElement json = Json(new ConnectionSuccessfulResponse { Name = "Finish Laptop", Type = "chronokeep_desktop", Version = 1 });
            Assert.Equal("registration_connection_successful", json.GetProperty("command").GetString());
            Assert.Equal("Finish Laptop", json.GetProperty("name").GetString());
            Assert.Equal("chronokeep_desktop", json.GetProperty("kind").GetString());
            Assert.Equal(1, json.GetProperty("version").GetInt32());
        }

        [Fact]
        public void Participants_HaveEveryFieldTheAppReads()
        {
            JsonElement json = Json(new ParticipantsResponse
            {
                Participants =
                [
                    new RegistrationParticipant { Id = "12", Bib = "7", FirstName = "Jane", LastName = "Runner", Birthdate = "6/16/1990", Gender = "F", Distance = "5K", Mobile = "5555550100", SmsEnabled = true, Apparel = "M" }
                ],
                Distances = ["5K", "10K"],
            });
            Assert.Equal("registration_participants", json.GetProperty("command").GetString());
            Assert.Equal(["5K", "10K"], json.GetProperty("distances").EnumerateArray().Select(d => d.GetString()));
            JsonElement p = Assert.Single(json.GetProperty("participants").EnumerateArray());
            Assert.Equal("12", p.GetProperty("id").GetString());
            Assert.Equal("7", p.GetProperty("bib").GetString());
            Assert.Equal("Jane", p.GetProperty("first").GetString());
            Assert.Equal("Runner", p.GetProperty("last").GetString());
            Assert.Equal("6/16/1990", p.GetProperty("birthdate").GetString());
            Assert.Equal("F", p.GetProperty("gender").GetString());
            Assert.Equal("5K", p.GetProperty("distance").GetString());
            Assert.Equal("5555550100", p.GetProperty("mobile").GetString());
            Assert.True(p.GetProperty("sms").GetBoolean());
            Assert.Equal("M", p.GetProperty("apparel").GetString());
        }

        [Theory]
        [InlineData(RegistrationError.UNKNOWN_MESSAGE)]
        [InlineData(RegistrationError.PARTICIPANT_NOT_FOUND)]
        [InlineData(RegistrationError.DISTANCE_NOT_FOUND)]
        public void Error_UsesTheAppsErrorNames(string error)
        {
            JsonElement json = Json(new ErrorResponse { Error = error });
            Assert.Equal("registration_error", json.GetProperty("command").GetString());
            Assert.Equal(error, json.GetProperty("error").GetString());
        }

        [Fact]
        public void Disconnect()
        {
            Assert.Equal("disconnect", Json(new DisconnectResponse()).GetProperty("command").GetString());
        }

        [Fact]
        public void RequestCommands_MatchTheApp()
        {
            Assert.Equal("participant_get", Request.GET_PARTICIPANTS);
            Assert.Equal("participant_update", Request.UPDATE_PARTICIPANT);
            Assert.Equal("participant_add", Request.ADD_PARTICIPANT);
            Assert.Equal("participant_add_update", Request.ADD_UPDATE_PARTICIPANT);
            Assert.Equal("connect", Request.CONNECT);
        }

        [Fact]
        public void ParticipantFromTheApp_IsRead_IgnoringTheAppsOwnFields()
        {
            // What the app's AddParticipantRequest sends, including its database-only fields.
            const string json = "{\"command\":\"participant_add\",\"participant\":{\"id\":\"12\",\"bib\":\"7\",\"first\":\"Jane\",\"last\":\"Runner\",\"birthdate\":\"6/16/1990\",\"gender\":\"F\",\"distance\":\"5K\",\"mobile\":\"5555550100\",\"sms\":true,\"apparel\":\"M\",\"updatedAt\":1781510400,\"chronokeepInfo\":\"\",\"uploaded\":false}}";
            ModifyParticipant request = JsonSerializer.Deserialize<ModifyParticipant>(json)!;
            Assert.Equal(Request.ADD_PARTICIPANT, request.Command);
            Assert.Equal("12", request.Participant.Id);
            Assert.Equal("Jane", request.Participant.FirstName);
            Assert.True(request.Participant.SmsEnabled);
            Assert.Equal("M", request.Participant.Apparel);
        }

        [Fact]
        public void SeveralParticipantsFromTheApp()
        {
            const string json = "{\"command\":\"participant_add_update\",\"participants\":[{\"id\":\"1\",\"first\":\"A\"},{\"id\":\"2\",\"first\":\"B\"}]}";
            ModifyMultipleParticipants request = JsonSerializer.Deserialize<ModifyMultipleParticipants>(json)!;
            Assert.Equal(["1", "2"], request.Participants.Select(p => p.Id));
        }
    }

    public class StatsParticipantTests
    {
        [Fact]
        public void ShowsTheParticipantAndWhenTheyWereLastSeen()
        {
            Objects.Participant p = new("Jane", "Runner", "", "", "", "", "",
                new EventSpecific(1, 1, "5K", "7", 0, "", "", "", false, false, "", ""), "", "", "5555550100", "", "", "", "F", "", "");
            StatsParticipant s = new(p, "Mile 3", "08:25:03");
            Assert.Equal("7", s.Bib);
            Assert.Equal("Jane", s.FirstName);
            Assert.Equal("Runner", s.LastName);
            Assert.Equal("Mile 3", s.LastSeen);
            Assert.Equal("08:25:03", s.LastSeenTime);
            Assert.Same(p, s.GetParticipant());
        }
    }
}
