using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Helpers;
using Chronokeep.Objects;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Util;
using static Chronokeep.Constants.Settings;

namespace Chronokeep.Test.UI
{
    /// <summary>The Settings page: loading, saving, the theme picker, the program id, and database resets.</summary>
    public class SettingsPageTests : UiTestBase
    {
        private readonly (int Upload, int Download, int Announcer, int Seen) savedGlobals =
            (Globals.UploadInterval, Globals.DownloadInterval, Globals.AnnouncerWindow, Globals.SeenWindow);

        public override void Dispose()
        {
            // Saving settings also sets these process-wide values; put them back for other tests.
            (Globals.UploadInterval, Globals.DownloadInterval, Globals.AnnouncerWindow, Globals.SeenWindow) = savedGlobals;
            base.Dispose();
        }

        private SettingsPage Open()
        {
            SettingsPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private string Setting(string name) => Db.GetAppSetting(name)!.Value;

        private static void SelectByTag(ComboBox box, string tag)
        {
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag! == tag);
            Pump();
        }

        [AvaloniaFact]
        public void Opening_shows_the_stored_settings()
        {
            Db.SetAppSetting(COMPANY_NAME, "Northwest Timing");
            Db.SetAppSetting(CONTACT_EMAIL, "results@example.com");
            Db.SetAppSetting(DEFAULT_TIMING_SYSTEM, Constants.Readers.SYSTEM_IPICO);
            Db.SetAppSetting(ANNOUNCER_WINDOW, "120");
            Db.SetAppSetting(EXIT_NO_PROMPT, SETTING_TRUE);

            SettingsPage page = Open();

            Assert.Equal("Northwest Timing", Find<TextBox>(page, "CompanyNameBox").Text);
            Assert.Equal("results@example.com", Find<TextBox>(page, "ContactEmailBox").Text);
            Assert.Equal(Constants.Readers.SYSTEM_IPICO, ((ComboBoxItem)Find<ComboBox>(page, "DefaultTimingBox").SelectedItem!).Tag);
            Assert.Equal(120, Find<Slider>(page, "AnnouncerSlider").Value);
            Assert.True(Find<ToggleSwitch>(page, "ExitNoPrompt").IsChecked);
        }

        [AvaloniaFact]
        public void Save_stores_edited_settings_and_trims_text()
        {
            SettingsPage page = Open();
            Find<TextBox>(page, "CompanyNameBox").Text = "  Northwest Timing  ";
            Find<TextBox>(page, "ContactEmailBox").Text = "results@example.com";
            Find<TextBox>(page, "RegistrationServerNameBox").Text = "Front Desk";
            SelectByTag(Find<ComboBox>(page, "DefaultTimingBox"), Constants.Readers.SYSTEM_CHRONOKEEP_PORTAL);
            Find<ToggleSwitch>(page, "CheckUpdates").IsChecked = false;
            Find<ToggleSwitch>(page, "BackUpOnUpdate").IsChecked = true;
            Find<Slider>(page, "AnnouncerSlider").Value = 300;
            Find<Slider>(page, "AnnRepSlider").Value = 12;

            Click(Find<Button>(page, "Save"));

            Assert.Equal("Northwest Timing", Setting(COMPANY_NAME));
            Assert.Equal("results@example.com", Setting(CONTACT_EMAIL));
            Assert.Equal("Front Desk", Setting(SERVER_NAME));
            Assert.Equal(Constants.Readers.SYSTEM_CHRONOKEEP_PORTAL, Setting(DEFAULT_TIMING_SYSTEM));
            Assert.Equal(SETTING_FALSE, Setting(CHECK_UPDATES));
            Assert.Equal(SETTING_TRUE, Setting(BACKUP_ON_UPDATE));
            Assert.True(Find<ToggleSwitch>(Open(), "BackUpOnUpdate").IsChecked);
            Assert.Equal("300", Setting(ANNOUNCER_WINDOW));
            Assert.Equal("12", Setting(SEEN_WINDOW));
            Assert.Equal(300, Globals.AnnouncerWindow);
            Assert.Equal(12, Globals.SeenWindow);
            Assert.Equal("Northwest Timing", Find<TextBox>(page, "CompanyNameBox").Text);
        }

        [AvaloniaFact]
        public void Leaving_the_page_saves_only_when_save_on_page_change_is_on()
        {
            Db.SetAppSetting(UPDATE_ON_PAGE_CHANGE, SETTING_TRUE);
            SettingsPage saving = Open();
            Find<TextBox>(saving, "CompanyNameBox").Text = "Saved on leave";
            saving.Closing();
            Assert.Equal("Saved on leave", Setting(COMPANY_NAME));

            SettingsPage notSaving = Open();
            Find<ToggleSwitch>(notSaving, "UpdatePage").IsChecked = false;
            Find<TextBox>(notSaving, "CompanyNameBox").Text = "Not saved";
            notSaving.Closing();
            Assert.Equal("Saved on leave", Setting(COMPANY_NAME));
        }

        [AvaloniaFact]
        public void Picking_a_theme_applies_and_stores_it_right_away()
        {
            SettingsPage page = Open();
            MainWindow.Themes.Clear();

            SelectByTag(Find<ComboBox>(page, "ThemeColorBox"), THEME_DARK);

            Assert.Equal(THEME_DARK, Setting(CURRENT_THEME));
            Assert.Equal(THEME_DARK, MainWindow.Themes.Last());
        }

        [AvaloniaFact]
        public void Regenerate_replaces_the_program_id_with_three_new_characters()
        {
            Db.SetAppSetting(PROGRAM_UNIQUE_MODIFIER, "AAA");
            SettingsPage page = Open();

            Find<TextBox>(page, "CompanyNameBox").Text = "Not saved yet";
            Click(Find<Button>(page, "RegenerateUniqueProgramIdButton"));

            string id = Setting(PROGRAM_UNIQUE_MODIFIER);
            Assert.Matches("^[A-Z0-9]{3}$", id);
            Assert.NotEqual("AAA", id);
            Assert.Equal(id, Find<TextBox>(page, "UniqueProgramId").Text);
            Assert.Equal("Not saved yet", Find<TextBox>(page, "CompanyNameBox").Text);
        }

        [AvaloniaTheory]
        [InlineData(true, 3)]
        [InlineData(true, 4)]
        [InlineData(false, 0)]
        public async Task Backup_database_says_where_the_backup_is_or_that_it_failed(bool works, int earlier)
        {
            AllowDialogs();
            string data = Directory.CreateTempSubdirectory("ck-settings-backup-").FullName;
            ProgramFolders.DataOverride = data;
            try
            {
                string database = Path.Combine(data, global::Chronokeep.UI.MainWindow.DATABASE_FILE_NAME);
                if (works) new global::Chronokeep.Database.SqLiteInterface(database).Initialize();
                else File.WriteAllText(database, new string('x', 5000));
                for (int day = 1; day <= earlier; day++)
                {
                    File.WriteAllText(ProgramDatabase.BackupPath(data, new DateTime(2020, 1, day)), "old");
                }
                SettingsPage page = Open();
                Button button = Find<Button>(page, "BackupDatabase");

                Click(button);
                await WaitForDialog(works ? "The database was backed up to " : "Unable to back up the database.");

                string[] backups = Directory.GetFiles(data, "*-backup-*");
                Assert.Equal(works ? earlier + 1 : 0, backups.Length);
                string message = DialogText(Assert.Single(OpenDialogs()));
                if (works) Assert.Contains(backups.Max()!, message);
                Assert.Equal(earlier == 4, message.Contains("There are 5 database backups in the Data folder."));
                Assert.True(button.IsEnabled);
            }
            finally
            {
                ProgramFolders.DataOverride = null;
                System.Data.SQLite.SQLiteConnection.ClearAllPools();
                Directory.Delete(data, true);
            }
        }

        [AvaloniaFact]
        public void Reset_and_rebuild_buttons_do_nothing_until_confirmed()
        {
            SeedEvent();
            SettingsPage page = Open();

            // The confirmation needs the real main window, so it is never answered here.
            Click(Find<Button>(page, "ResetDb"));
            Click(Find<Button>(page, "RebuildDb"));

            Assert.Single(Db.GetEvents());
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Confirmed_reset_clears_events_and_restores_default_settings(bool hard)
        {
            SeedEvent();
            Db.SetAppSetting(COMPANY_NAME, "Northwest Timing");
            SettingsPage page = Open();
            int statusUpdates = MainWindow.UpdateStatusCalls;

            await page.ResetDatabase(hard);

            Assert.Empty(Db.GetEvents());
            Assert.NotNull(Db.GetAppSetting(UPDATE_ON_PAGE_CHANGE));
            Assert.Equal("", Find<TextBox>(page, "CompanyNameBox").Text);
            Assert.True(Find<Button>(page, hard ? "RebuildDb" : "ResetDb").IsEnabled);
            Assert.Equal(statusUpdates + 1, MainWindow.UpdateStatusCalls);
        }

        private void Enter(PasswordWindow window, string password, string? repeat = null)
        {
            Find<TextBox>(window, "PasswordBox").Text = password;
            if (repeat != null) Find<TextBox>(window, "RepeatBox").Text = repeat;
            Click(Find<Button>(window, "OkButton"));
        }

        private static string? ErrorIn(PasswordWindow window) =>
            Find<TextBlock>(window, "ErrorText") is { IsVisible: true } error ? error.Text : null;

        [AvaloniaFact]
        public async Task Settings_saved_to_a_file_can_be_loaded_again()
        {
            AllowDialogs();
            string path = Path.Combine(Path.GetTempPath(), $"ck_settings_{Guid.NewGuid():N}.json");
            try
            {
                Db.SetAppSetting(PROGRAM_UNIQUE_MODIFIER, "AAA");
                Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS, "https://api", "Mine", "key", ""));
                SettingsPage page = Open();
                // What's on the page is saved, also when Save wasn't clicked.
                Find<TextBox>(page, "CompanyNameBox").Text = "Northwest Timing";
                Find<Slider>(page, "UploadSlider").Value = 17;
                SelectByTag(Find<ComboBox>(page, "ThemeColorBox"), THEME_SYSTEM);

                page.SaveToFile_Ask(path);
                PasswordWindow window = AddedWindow<PasswordWindow>();
                Enter(window, "short", "short");
                Assert.Contains("at least 8", ErrorIn(window));
                Enter(window, "long enough", "long enouhg");
                Assert.Contains("aren't the same", ErrorIn(window));
                Assert.False(File.Exists(path));
                Enter(window, "long enough", "long enough");
                Answer(await WaitForDialog("Settings saved"), false);
                Assert.False(window.IsVisible);

                Find<TextBox>(page, "CompanyNameBox").Text = "Other";
                Find<Slider>(page, "UploadSlider").Value = 30;
                SelectByTag(Find<ComboBox>(page, "ThemeColorBox"), THEME_DARK);
                Click(Find<Button>(page, "Save"));
                Db.SetAppSetting(PROGRAM_UNIQUE_MODIFIER, "BBB");
                Db.RemoveApi(Db.GetAllApi().Single().Identifier);

                page.LoadFromFile_Ask(path);
                window = AddedWindow<PasswordWindow>();
                Assert.False(Find<StackPanel>(window, "RepeatPanel").IsVisible);
                Enter(window, "wrong password");
                await WaitUntil(() => ErrorIn(window) != null, because: "the password was wrong");
                Assert.Contains("isn't the password", ErrorIn(window));
                Assert.Equal("Other", Setting(COMPANY_NAME));
                Enter(window, "long enough");

                Answer(await WaitForDialog("1 API connection was added"), false);
                Assert.Equal("Northwest Timing", Find<TextBox>(page, "CompanyNameBox").Text);
                Assert.Equal(("17", 17), (Setting(UPLOAD_INTERVAL), Globals.UploadInterval));
                Assert.Equal(THEME_SYSTEM, MainWindow.Themes.Last());
                Assert.Equal("BBB", Find<TextBox>(page, "UniqueProgramId").Text);
                Assert.Equal("Mine", Assert.Single(Db.GetAllApi()).Nickname);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [AvaloniaFact]
        public async Task Loading_something_else_says_so_without_asking_for_a_password()
        {
            AllowDialogs();
            string path = Path.GetTempFileName();
            try
            {
                Open().LoadFromFile_Ask(path);

                Answer(await WaitForDialog("isn't a Chronokeep settings file"), false);
                Assert.Empty(MainWindow.AddedWindows.OfType<PasswordWindow>());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [AvaloniaFact]
        public void Open_windows_follow_the_theme()
        {
            Avalonia.Application app = Avalonia.Application.Current!;
            Avalonia.Styling.ThemeVariant? before = app.RequestedThemeVariant;
            try
            {
                app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
                PasswordWindow window = new("", "", "", false, _ => Task.FromResult<string?>(null));
                window.Show();
                string? light = window.Background?.ToString();

                app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
                Pump();

                Assert.NotNull(light);
                Assert.NotEqual(light, window.Background?.ToString());
                window.Close();
            }
            finally
            {
                app.RequestedThemeVariant = before;
            }
        }

        [AvaloniaFact]
        public void AI_agents_are_off_until_turned_on_and_saved()
        {
            SettingsPage page = Open();
            ToggleSwitch agents = Find<ToggleSwitch>(page, "AiAgents");
            Button connect = Find<Button>(page, "AgentSetup");
            Assert.False(agents.IsChecked);
            Assert.False(connect.IsVisible);

            agents.IsChecked = true;
            Pump();
            Assert.True(connect.IsVisible);

            Click(Find<Button>(page, "Save"));
            Assert.Equal(SETTING_TRUE, Setting(AI_AGENTS));
            Assert.True(Find<ToggleSwitch>(Open(), "AiAgents").IsChecked);
        }

        [AvaloniaFact]
        public void AI_agents_can_only_make_changes_when_they_can_view_events()
        {
            SettingsPage page = Open();
            ToggleSwitch view = Find<ToggleSwitch>(page, "AiAgents"), change = Find<ToggleSwitch>(page, "AiChanges");
            Assert.False(change.IsChecked);
            Assert.False(change.IsEffectivelyEnabled);

            view.IsChecked = true;
            Pump();
            Assert.True(change.IsEffectivelyEnabled);
            Assert.False(change.IsChecked);
            change.IsChecked = true;
            Click(Find<Button>(page, "Save"));
            Assert.Equal((SETTING_TRUE, SETTING_TRUE), (Setting(AI_AGENTS), Setting(AI_CHANGES)));

            page = Open();
            Assert.True(Find<ToggleSwitch>(page, "AiChanges").IsChecked);
            Find<ToggleSwitch>(page, "AiAgents").IsChecked = false;
            Pump();
            Assert.False(Find<ToggleSwitch>(page, "AiChanges").IsChecked);
            Click(Find<Button>(page, "Save"));
            Assert.Equal((SETTING_FALSE, SETTING_FALSE), (Setting(AI_AGENTS), Setting(AI_CHANGES)));
        }

        [AvaloniaFact]
        public async Task Connecting_an_AI_agent_shows_what_is_copied()
        {
            Db.SetAppSetting(AI_AGENTS, SETTING_TRUE);
            SettingsPage page = Open();

            Click(Find<Button>(page, "AgentSetup"));

            AgentSetupWindow window = AddedWindow<AgentSetupWindow>();
            TextBox claude = Find<TextBox>(window, "ClaudeCommand"), other = Find<TextBox>(window, "OtherConfig");
            Button copyClaude = Find<Button>(window, "CopyClaude"), copyOther = Find<Button>(window, "CopyOther");
            Assert.Equal(Chronokeep.Agents.AgentServer.SetupCommand(), claude.Text);
            Assert.True(claude.IsReadOnly && other.IsReadOnly);
            System.Text.Json.JsonElement server = System.Text.Json.JsonDocument.Parse(other.Text!).RootElement.GetProperty("mcpServers").GetProperty("chronokeep");
            Assert.Equal(Environment.ProcessPath, server.GetProperty("command").GetString());
            Assert.Equal("--mcp", server.GetProperty("args")[0].GetString());

            Task<string?> Copied() => Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard!);
            Click(copyClaude);
            Assert.Equal(claude.Text, await Copied());
            Assert.Equal("Copied", ContentText(copyClaude));
            Click(copyOther);
            Assert.Equal(other.Text, await Copied());
            Assert.Equal(new string?[] { "Copy", "Copied" }, new[] { ContentText(copyClaude), ContentText(copyOther) });

            Click(Find<Button>(window, "HelpButton"));
            Assert.EndsWith("agents.html", Assert.Single(OpenedPages).AbsolutePath);
            Click(Find<Button>(window, "DoneButton"));
            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public void Tooltips_are_below_their_controls()
        {
            Db.SetAppSetting(AI_AGENTS, SETTING_TRUE);
            SettingsPage page = Open();
            Control[] controls = [(Control)Find<ToggleSwitch>(page, "AiAgents").Parent!, (Control)Find<ToggleSwitch>(page, "AiChanges").Parent!, Find<Button>(page, "AgentSetup"),
                Find<Button>(page, "SaveToFile"), Find<Button>(page, "LoadFromFile")];

            Assert.All(controls, x => Assert.True(AreaOfTip(x).Top >= AreaOf(x).Bottom, $"The tooltip for {x.Name ?? "AiAgents"} isn't below it."));
        }
    }
}
