using System.Reflection;
using System.Text;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Test.Database;
using static Chronokeep.Constants.Settings;

namespace Chronokeep.Test.IO
{
    /// <summary>The encrypted file settings and API connections are saved to and loaded from.</summary>
    public class SettingsFileTests : DatabaseTestBase
    {
        private const string PASSWORD = "correct horse";
        private readonly string path = Path.Combine(Path.GetTempPath(), $"ck_settings_{Guid.NewGuid():N}.json");

        public override void Dispose()
        {
            File.Delete(path);
            base.Dispose();
        }

        [Fact]
        public void Everything_comes_back_on_another_computer()
        {
            SetupSettings(Db);
            Dictionary<string, string> values = new()
            {
                { SERVER_NAME, "Front Desk" }, { AUTO_SHOW_CHANGELOG, SETTING_FALSE }, { DEFAULT_EXPORT_DIR, Path.GetTempPath() },
                { DEFAULT_TIMING_SYSTEM, Constants.Readers.SYSTEM_IPICO }, { COMPANY_NAME, "Zoë's Timing" }, { CONTACT_EMAIL, "a@example.com" },
                { UPDATE_ON_PAGE_CHANGE, SETTING_FALSE }, { EXIT_NO_PROMPT, SETTING_TRUE }, { DEFAULT_CHIP_TYPE, CHIP_TYPE_HEX },
                { CHECK_UPDATES, SETTING_TRUE }, { BACKUP_ON_UPDATE, SETTING_TRUE }, { CURRENT_THEME, THEME_SYSTEM }, { UPLOAD_INTERVAL, "12" }, { DOWNLOAD_INTERVAL, "13" },
                { ANNOUNCER_WINDOW, "90" }, { SEEN_WINDOW, "0" }, { ALARM_SOUND, "10" },
                { RESULTS_COLUMNS, "{}" }, { RAW_READS_COLUMNS, "{\"a\":1}" },
                { PARTICIPANTS_COLUMNS, "{\"b\":1}" }, { CONFLICTS_COLUMNS, "{}" }, { STATS_ACTIVE_COLUMNS, "{}" }, { STATS_PEOPLE_COLUMNS, "{}" },
                { CHIP_READER_COLUMNS, "{}" },
                { MAP_VIEW, "47.5,-121.8,12" },
            };
            Assert.Equal(SettingsFile.Saved.Keys.Order(), values.Keys.Order());
            foreach ((string name, string value) in values) Db.SetAppSetting(name, value);
            Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, "https://results.example.com/", "Mine", "api-secret", "https://web.example.com/"));
            Db.AddApi(new ApiObject(0, Constants.ApiConstants.RUNSIGNUP, "runsignup-secret", "Signup", "runsignup-key", ""));

            SettingsFile.Save(path, SettingsFile.Read(Db), PASSWORD);

            string saved = File.ReadAllText(path), decoded = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            foreach (string secret in new[] { "api-secret", "runsignup-key", "a@example.com", PASSWORD })
            {
                Assert.DoesNotContain(secret, saved);
                Assert.DoesNotContain(secret, decoded);
            }

            foreach (string name in values.Keys) Db.SetAppSetting(name, "");
            foreach (ApiObject api in Db.GetAllApi()) Db.RemoveApi(api.Identifier);
            (int added, bool folderMissing) = SettingsFile.Apply(Db, SettingsFile.Load(path, PASSWORD)!);

            Assert.Equal((2, false), (added, folderMissing));
            foreach ((string name, string value) in values) Assert.Equal((name, value), (name, Db.GetAppSetting(name)!.Value));
            Assert.Equal([
                    (Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, "https://results.example.com/", "Mine", "api-secret", "https://web.example.com/"),
                    (Constants.ApiConstants.RUNSIGNUP, "runsignup-secret", "Signup", "runsignup-key", "")],
                Db.GetAllApi().OrderBy(x => x.Identifier).Select(x => (x.Type, x.Url, x.Nickname, x.AuthToken, x.WebUrl)));
        }

        [Fact]
        public void A_file_with_email_text_and_certificate_settings_still_loads()
        {
            SettingsFile.Save(path, new()
            {
                Settings = new()
                {
                    { COMPANY_NAME, "Example Timing" }, { "TWILIO_AUTH_TOKEN", "token" }, { "MAILGUN_API_KEY", "key" }, { "SETTING_CERTIFICATE_SCALE", "1.1" },
                },
            }, PASSWORD);

            SettingsFile.Apply(Db, SettingsFile.Load(path, PASSWORD)!);

            Assert.Equal("Example Timing", Db.GetAppSetting(COMPANY_NAME)!.Value);
            Assert.All(new[] { "TWILIO_AUTH_TOKEN", "MAILGUN_API_KEY", "SETTING_CERTIFICATE_SCALE" }, x => Assert.Null(Db.GetAppSetting(x)));
        }

        [Fact]
        public void Every_setting_is_saved_or_left_out_on_purpose()
        {
            string[] leftOut = [DATABASE_VERSION, HARDWARE_IDENTIFIER, PROGRAM_VERSION, CURRENT_EVENT, LAST_USED_API_ID, MINIMUM_COMPATIBLE_DATABASE, PROGRAM_UNIQUE_MODIFIER, AI_AGENTS, AI_CHANGES];
            // The values settings can have, and the names that aren't settings.
            string[] notSettings = [nameof(PROGRAM_DIR), nameof(HELP_DIR), nameof(NULL_EVENT_ID), nameof(SETTING_TRUE), nameof(SETTING_FALSE)];
            IEnumerable<string> all = typeof(Constants.Settings).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(x => x.IsLiteral && !notSettings.Contains(x.Name) && !x.Name.StartsWith("THEME_") && !x.Name.StartsWith("CHIP_TYPE_")
                    && !x.Name.StartsWith("WAIVER_") && !(x.Name.StartsWith("DEFAULT_") && (string)x.GetRawConstantValue()! is { } v && v.All(char.IsDigit)))
                .Select(x => (string)x.GetRawConstantValue()!);

            Assert.Equal(all.Order(), SettingsFile.Saved.Keys.Concat(leftOut).Order());
        }

        [Fact]
        public void Loading_never_changes_what_belongs_to_this_computer()
        {
            SetupSettings(Db);
            Db.SetAppSetting(PROGRAM_UNIQUE_MODIFIER, "AAA");
            SettingsFile.Contents contents = new()
            {
                // As if somebody made the file by hand.
                Settings = new() { { PROGRAM_UNIQUE_MODIFIER, "ZZZ" }, { AI_AGENTS, SETTING_TRUE }, { AI_CHANGES, SETTING_TRUE }, { CURRENT_EVENT, "5" }, { DATABASE_VERSION, "1" }, { "SOMETHING_NEW", "x" } },
            };

            SettingsFile.Apply(Db, contents);

            Assert.Equal("AAA", Db.GetAppSetting(PROGRAM_UNIQUE_MODIFIER)!.Value);
            Assert.Equal(SETTING_FALSE, Db.GetAppSetting(AI_AGENTS)!.Value);
            Assert.Equal(SETTING_FALSE, Db.GetAppSetting(AI_CHANGES)!.Value);
            Assert.Equal(NULL_EVENT_ID, Db.GetAppSetting(CURRENT_EVENT)!.Value);
            Assert.NotEqual("1", Db.GetAppSetting(DATABASE_VERSION)!.Value);
            Assert.Null(Db.GetAppSetting("SOMETHING_NEW"));
        }

        [Fact]
        public void Values_that_cant_be_used_are_left_as_they_were()
        {
            SetupSettings(Db);
            string folder = Db.GetAppSetting(DEFAULT_EXPORT_DIR)!.Value;
            SettingsFile.Contents contents = new()
            {
                Settings = new()
                {
                    { UPLOAD_INTERVAL, "0" }, { ALARM_SOUND, "99" }, { CURRENT_THEME, "THEME_PINK" }, { DEFAULT_TIMING_SYSTEM, "SUNDIAL" },
                    { CHECK_UPDATES, "maybe" }, { DEFAULT_EXPORT_DIR, "/no/such/folder" }, { COMPANY_NAME, "Loaded" },
                },
                Apis = [new("UNKNOWN_V9", "https://x", "", "t", ""), new(null!, null!, null!, null!, null!)],
            };

            Assert.Equal((0, true), SettingsFile.Apply(Db, contents));

            Assert.Equal((DEFAULT_INTERVAL, DEFAULT_ALARM, THEME_LIGHT, Constants.Readers.DEFAULT_TIMING_SYSTEM, SETTING_FALSE, folder, "Loaded"),
                (Db.GetAppSetting(UPLOAD_INTERVAL)!.Value, Db.GetAppSetting(ALARM_SOUND)!.Value, Db.GetAppSetting(CURRENT_THEME)!.Value,
                    Db.GetAppSetting(DEFAULT_TIMING_SYSTEM)!.Value, Db.GetAppSetting(CHECK_UPDATES)!.Value, Db.GetAppSetting(DEFAULT_EXPORT_DIR)!.Value,
                    Db.GetAppSetting(COMPANY_NAME)!.Value));
        }

        [Fact]
        public void Connections_already_here_are_kept_as_they_are()
        {
            int mine = Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS, "https://api", "Mine", "key", ""));
            SettingsFile.Contents contents = new()
            {
                Apis =
                [
                    new(Constants.ApiConstants.CHRONOKEEP_RESULTS, "https://api", "Theirs", "key", ""),
                    new(Constants.ApiConstants.CHRONOKEEP_RESULTS, "https://api", "Other", "key2", ""),
                ],
            };

            Assert.Equal(1, SettingsFile.Apply(Db, contents).ApisAdded);
            Assert.Equal(0, SettingsFile.Apply(Db, contents).ApisAdded);

            Assert.Equal("Mine", Db.GetApi(mine)!.Nickname);
            Assert.Equal(["Mine", "Other"], Db.GetAllApi().Select(x => x.Nickname).Order());
        }

        [Fact]
        public void The_wrong_password_or_a_changed_file_isnt_loaded()
        {
            SettingsFile.Save(path, new SettingsFile.Contents { Settings = new() { { COMPANY_NAME, "Mine" } } }, PASSWORD);

            Assert.Null(SettingsFile.Load(path, "Correct horse"));
            Assert.Null(SettingsFile.Load(path, ""));
            // Accents can be typed as one character or two.
            SettingsFile.Save(path, new SettingsFile.Contents(), "café café");
            Assert.NotNull(SettingsFile.Load(path, "café café"));

            System.Text.Json.Nodes.JsonNode file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            byte[] data = Convert.FromBase64String((string)file["Data"]!);
            data[0] ^= 1;
            file["Data"] = Convert.ToBase64String(data);
            File.WriteAllText(path, file.ToJsonString());
            Assert.Null(SettingsFile.Load(path, "café café"));
        }

        [Theory]
        [InlineData("", "isn't a Chronokeep settings file")]
        [InlineData("not json", "isn't a Chronokeep settings file")]
        [InlineData("[]", "isn't a Chronokeep settings file")]
        [InlineData("{\"name\":\"other\"}", "isn't a Chronokeep settings file")]
        [InlineData("{\"Program\":\"Chronokeep Settings\",\"Version\":2}", "newer version")]
        [InlineData("{\"Program\":\"Chronokeep Settings\",\"Version\":1}", "damaged")]
        [InlineData("{\"Program\":\"Chronokeep Settings\",\"Version\":1,\"Iterations\":2000000000,\"Salt\":\"AAAAAAAAAAAAAAAAAAAAAA==\",\"Nonce\":\"AAAAAAAAAAAAAAAA\",\"Tag\":\"AAAAAAAAAAAAAAAAAAAAAA==\",\"Data\":\"\"}", "damaged")]
        public void Other_files_are_explained(string text, string expected)
        {
            File.WriteAllText(path, text);

            Assert.Contains(expected, Assert.Throws<SettingsFile.SettingsFileException>(() => SettingsFile.Check(path)).Message);
        }

        [Fact]
        public void A_missing_file_is_explained() =>
            Assert.Contains("Unable to read", Assert.Throws<SettingsFile.SettingsFileException>(() => SettingsFile.Check(path)).Message);
    }
}
