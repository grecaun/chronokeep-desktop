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

using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace Chronokeep.UI.MainPages;

public partial class SettingsPage : UserControl, IMainPage
{
    private readonly IMainWindow mWindow;
    private readonly IdbInterface database;

    public SettingsPage(IMainWindow mainWindow, IdbInterface database)
    {
        InitializeComponent();
        mWindow = mainWindow;
        this.database = database;
        DefaultTimingBox.Items.Clear();
        DefaultTimingBox.Items.Add(new ComboBoxItem
        {
            Content = Constants.Readers.SYSTEM_NAMES[Constants.Readers.SYSTEM_RFID],
            Tag = Constants.Readers.SYSTEM_RFID
        });
        DefaultTimingBox.Items.Add(new ComboBoxItem
        {
            Content = Constants.Readers.SYSTEM_NAMES[Constants.Readers.SYSTEM_CHRONOKEEP_PORTAL],
            Tag = Constants.Readers.SYSTEM_CHRONOKEEP_PORTAL
        });
        DefaultTimingBox.Items.Add(new ComboBoxItem
        {
            Content = Constants.Readers.SYSTEM_NAMES[Constants.Readers.SYSTEM_IPICO],
            Tag = Constants.Readers.SYSTEM_IPICO
        });
        DefaultTimingBox.Items.Add(new ComboBoxItem
        {
            Content = Constants.Readers.SYSTEM_NAMES[Constants.Readers.SYSTEM_IPICO_LITE],
            Tag = Constants.Readers.SYSTEM_IPICO_LITE
        });
        ThemeColorBox.Items.Add(new ComboBoxItem
        {
            Content = "System",
            Tag = Constants.Settings.THEME_SYSTEM
        });
        ThemeColorBox.Items.Add(new ComboBoxItem
        {
            Content = "Light",
            Tag = Constants.Settings.THEME_LIGHT
        });
        ThemeColorBox.Items.Add(new ComboBoxItem
        {
            Content = "Dark",
            Tag = Constants.Settings.THEME_DARK
        });
        UpdateView();
    }

    public void UpdateView()
    {
        AppSetting setting = database.GetAppSetting(Constants.Settings.DEFAULT_TIMING_SYSTEM)!;
        DefaultTimingBox.SelectedIndex = setting.Value switch
        {
            Constants.Readers.SYSTEM_CHRONOKEEP_PORTAL => 1,
            Constants.Readers.SYSTEM_IPICO => 2,
            Constants.Readers.SYSTEM_IPICO_LITE => 3,
            _ => 0,
        };
        CompanyNameBox.Text = database.GetAppSetting(Constants.Settings.COMPANY_NAME)!.Value;
        ContactEmailBox.Text = database.GetAppSetting(Constants.Settings.CONTACT_EMAIL)!.Value;
        DefaultExportDirBox.Text = database.GetAppSetting(Constants.Settings.DEFAULT_EXPORT_DIR)!.Value;
        UpdatePage.IsChecked = database.GetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE)!.Value == Constants.Settings.SETTING_TRUE;
        ExitNoPrompt.IsChecked = database.GetAppSetting(Constants.Settings.EXIT_NO_PROMPT)!.Value == Constants.Settings.SETTING_TRUE;
        CheckUpdates.IsChecked = database.GetAppSetting(Constants.Settings.CHECK_UPDATES)!.Value == Constants.Settings.SETTING_TRUE;
        AutoChangelog.IsChecked = database.GetAppSetting(Constants.Settings.AUTO_SHOW_CHANGELOG)!.Value == Constants.Settings.SETTING_TRUE;
        AiAgents.IsChecked = database.GetAppSetting(Constants.Settings.AI_AGENTS)?.Value == Constants.Settings.SETTING_TRUE;
        AppSetting themeSetting = database.GetAppSetting(Constants.Settings.CURRENT_THEME)!;
        ThemeColorBox.SelectedIndex = themeSetting.Value switch
        {
            Constants.Settings.THEME_SYSTEM => 0,
            Constants.Settings.THEME_LIGHT => 1,
            _ => 2,
        };
        if (int.TryParse(database.GetAppSetting(Constants.Settings.UPLOAD_INTERVAL)!.Value, out int uploadInt) && uploadInt is > 0 and <= 60)
        {
            UploadSlider.Value = uploadInt;
            UploadBlock.Text = uploadInt.ToString();
        }
        if (int.TryParse(database.GetAppSetting(Constants.Settings.DOWNLOAD_INTERVAL)!.Value, out int downloadInt) && downloadInt is > 0 and <= 60)
        {
            DownloadSlider.Value = downloadInt;
            DownloadBlock.Text = downloadInt.ToString();
        }
        if (int.TryParse(database.GetAppSetting(Constants.Settings.ANNOUNCER_WINDOW)!.Value, out int announcerWindow) && announcerWindow is >= 30 and <= 1200)
        {
            AnnouncerSlider.Value = announcerWindow;
            AnnouncerBlock.Text = announcerWindow.ToString();
        }
        if (int.TryParse(database.GetAppSetting(Constants.Settings.SEEN_WINDOW)!.Value, out int seenWindow) && seenWindow is >= 0 and <= 300)
        {
            AnnRepSlider.Value = seenWindow;
            AnnRepBlock.Text = seenWindow.ToString();
        }
        if (int.TryParse(database.GetAppSetting(Constants.Settings.ALARM_SOUND)!.Value, out int alarm))
        {
            AlarmSoundBox.SelectedIndex = alarm;
        }
        RegistrationServerNameBox.Text = database.GetAppSetting(Constants.Settings.SERVER_NAME)!.Value;
        MapDataBox.PlaceholderText = Maps.MapData.DEFAULT_DATA_URL;
        MapDataBox.Text = database.GetAppSetting(Constants.Settings.MAP_DATA_URL)?.Value ?? "";
        MapShadingBox.PlaceholderText = Maps.MapData.DEFAULT_SHADING_URL;
        MapShadingBox.Text = database.GetAppSetting(Constants.Settings.MAP_SHADING_URL)?.Value ?? "";
        TwilioAccountSidBox.Text = database.GetAppSetting(Constants.Settings.TWILIO_ACCOUNT_SID)!.Value;
        TwilioAuthTokenBox.Text = database.GetAppSetting(Constants.Settings.TWILIO_AUTH_TOKEN)!.Value;
        TwilioPhoneNumberBox.Text = database.GetAppSetting(Constants.Settings.TWILIO_PHONE_NUMBER)!.Value;
        MailgunFromNameBox.Text = database.GetAppSetting(Constants.Settings.MAILGUN_FROM_NAME)!.Value;
        MailgunFromEmailBox.Text = database.GetAppSetting(Constants.Settings.MAILGUN_FROM_EMAIL)!.Value;
        MailgunApiKeyBox.Text = database.GetAppSetting(Constants.Settings.MAILGUN_API_KEY)!.Value;
        MailgunApiUrlBox.Text = database.GetAppSetting(Constants.Settings.MAILGUN_API_URL)!.Value;
        UniqueProgramId.Text = database.GetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER)!.Value;
    }

    private void SaveSettings()
    {
        Log.D("UI.MainPages.SettingsPage", "Saving.");
        database.SetAppSetting(Constants.Settings.COMPANY_NAME, CompanyNameBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.CONTACT_EMAIL, ContactEmailBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.DEFAULT_TIMING_SYSTEM, (string)((ComboBoxItem)DefaultTimingBox.SelectedItem!).Tag!);
        database.SetAppSetting(Constants.Settings.CURRENT_THEME, (string)((ComboBoxItem)ThemeColorBox.SelectedItem!).Tag!);
        database.SetAppSetting(Constants.Settings.DEFAULT_EXPORT_DIR, DefaultExportDirBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.UPDATE_ON_PAGE_CHANGE, UpdatePage.IsChecked == true ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
        database.SetAppSetting(Constants.Settings.EXIT_NO_PROMPT, ExitNoPrompt.IsChecked == true ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
        database.SetAppSetting(Constants.Settings.CHECK_UPDATES, CheckUpdates.IsChecked == true ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
        database.SetAppSetting(Constants.Settings.AUTO_SHOW_CHANGELOG, AutoChangelog.IsChecked == true ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
        database.SetAppSetting(Constants.Settings.AI_AGENTS, AiAgents.IsChecked == true ? Constants.Settings.SETTING_TRUE : Constants.Settings.SETTING_FALSE);
        database.SetAppSetting(Constants.Settings.UPLOAD_INTERVAL, Convert.ToInt32(UploadSlider.Value).ToString());
        Globals.UploadInterval = Convert.ToInt32(UploadSlider.Value);
        database.SetAppSetting(Constants.Settings.DOWNLOAD_INTERVAL, Convert.ToInt32(DownloadSlider.Value).ToString());
        Globals.DownloadInterval = Convert.ToInt32(DownloadSlider.Value);
        database.SetAppSetting(Constants.Settings.ANNOUNCER_WINDOW, Convert.ToInt32(AnnouncerSlider.Value).ToString());
        Globals.AnnouncerWindow = Convert.ToInt32(AnnouncerSlider.Value);
        database.SetAppSetting(Constants.Settings.SEEN_WINDOW, Convert.ToInt32(AnnRepSlider.Value).ToString());
        Globals.SeenWindow = Convert.ToInt32(AnnRepSlider.Value);
        database.SetAppSetting(Constants.Settings.ALARM_SOUND, AlarmSoundBox.SelectedIndex.ToString());
        database.SetAppSetting(Constants.Settings.SERVER_NAME, RegistrationServerNameBox.Text!.Trim());

        SaveMapAddresses();

        Constants.GlobalVars.SetTwilioCredentials(TwilioAccountSidBox.Text!.Trim(), TwilioAuthTokenBox.Text!.Trim(), TwilioPhoneNumberBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.TWILIO_ACCOUNT_SID, Constants.GlobalVars.TwilioCredentials.AccountSid);
        database.SetAppSetting(Constants.Settings.TWILIO_AUTH_TOKEN, Constants.GlobalVars.TwilioCredentials.AuthToken);
        database.SetAppSetting(Constants.Settings.TWILIO_PHONE_NUMBER, Constants.GlobalVars.TwilioCredentials.PhoneNumber);

        database.SetAppSetting(Constants.Settings.MAILGUN_FROM_NAME, MailgunFromNameBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.MAILGUN_FROM_EMAIL, MailgunFromEmailBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.MAILGUN_API_KEY, MailgunApiKeyBox.Text!.Trim());
        database.SetAppSetting(Constants.Settings.MAILGUN_API_URL, MailgunApiUrlBox.Text!.Trim());
    }

    /// <summary>
    /// Saves where the course map comes from. An address that can't be used isn't saved, and the user is told.
    /// </summary>
    private void SaveMapAddresses()
    {
        string data = MapDataBox.Text?.Trim() ?? "";
        string shading = MapShadingBox.Text?.Trim() ?? "";
        List<string> problems = [];
        if (Maps.MapData.IsDataAddress(data))
        {
            database.SetAppSetting(Constants.Settings.MAP_DATA_URL, data);
        }
        else
        {
            problems.Add("The map data address wasn't saved. It needs to be a web address.");
        }
        if (Maps.MapData.IsShadingAddress(shading))
        {
            database.SetAppSetting(Constants.Settings.MAP_SHADING_URL, shading);
        }
        else
        {
            problems.Add("The hill shading address wasn't saved. It needs to be a web address with {z}, {x} and {y} in it.");
        }
        if (0 < problems.Count)
        {
            DialogBox.AsyncShow(string.Join("\n\n", problems));
        }
    }

    public static void UpdateDatabase() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS()
    {
        Save_Click(null, null);
    }

    public void KeyboardCtrlZ()
    {
        UpdateView();
    }

    public void Closing()
    {
        Log.D("UI.MainPages.SettingsPage", "Closing page.");
        if (UpdatePage.IsChecked == true)
        {
            SaveSettings();
        }
    }

    // The confirmation dialog doesn't wait for an answer, so the reset runs from its Yes button.
    // Checking a flag right after showing it meant the reset never ran.
    private void ResetDB_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SettingsPage", "Reset button clicked.");
        DialogBox.AsyncShow(
            "This deletes all of the data stored in the database.  You cannot recover any of the data in the database after this step.\n\nAre you sure you wish to continue?",
            "Yes",
            "No",
            async () => await ResetDatabase(hard: false));
    }

    private void RebuildDB_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SettingsPage", "Rebuild button clicked.");
        DialogBox.AsyncShow(
            "This deletes all of the tables and values in the database, then rebuilds all of the tables.  You cannot recover any of the data in the database after this step.\n\nAre you sure you wish to continue?",
            "Yes",
            "No",
            async () => await ResetDatabase(hard: true));
    }

    /// <summary>
    /// Clears the database after the user confirms: a reset deletes the data, a hard reset (rebuild)
    /// also drops and recreates the tables. Default settings are written back either way.
    /// </summary>
    internal async Task ResetDatabase(bool hard)
    {
        Button button = hard ? RebuildDb : ResetDb;
        try
        {
            button.IsEnabled = false;
            await Task.Run(() =>
            {
                if (hard)
                {
                    database.HardResetDatabase();
                }
                else
                {
                    database.ResetDatabase();
                }
                Constants.Settings.SetupSettings(database);
            });
            UpdateView();
            UseShown();
            Globals.UpdateIgnoredChips(database);
            mWindow.UpdateStatus();
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.SettingsPage", hard ? "Error rebuilding database." : "Error resetting database.");
            DialogBox.AsyncShow(hard ? "Unable to rebuild the database." : "Unable to reset the database.");
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs? e)
    {
        Log.D("UI.MainPages.SettingsPage", "Save button clicked.");
        SaveSettings();
        UpdateView();
    }

    private void ThemeColorBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ThemeColorBox.SelectedItem is not ComboBoxItem selectedItem) return;
        database.SetAppSetting(Constants.Settings.CURRENT_THEME, (string)((ComboBoxItem)ThemeColorBox.SelectedItem!).Tag!);
        string theme = selectedItem.Tag != null ? (string)selectedItem.Tag : "light";
        mWindow.UpdateTheme(theme);
    }

    private async void ChangeExport_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.MainPages.SettingsPage", "Change export directory button clicked.");
            TopLevel? topLevel = TopLevel.GetTopLevel((Window)mWindow);
            if (topLevel == null) return;
            IStorageFolder? oldFold;
            try
            {
                oldFold = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(DefaultExportDirBox.Text ?? ""));
            }
            catch
            {
                oldFold = null;
            }
            IReadOnlyList<IStorageFolder> folder = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Default Export Directory",
                SuggestedStartLocation = oldFold,
            });
            if (folder.Count > 0)
            {
                DefaultExportDirBox.Text = folder[0].Path.ToString();
            }
        }
        catch (Exception)
        {
            Log.D("UI.MainPages.SettingsPage", "Error changing export directory.");
        }
    }

    private async void SaveToFile_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SettingsPage", "Save settings to a file clicked.");
        try
        {
            if (TopLevel.GetTopLevel(this) is not { } topLevel) return;
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Settings",
                FileTypeChoices = [Utils.SettingsType],
                SuggestedFileName = "Chronokeep Settings.json",
            });
            if (file is null) return;
            if (file.TryGetLocalPath() is not { } path)
            {
                DialogBox.AsyncShow("Unable to save to that location. Pick a folder on this computer.");
                return;
            }
            SaveToFile_Ask(path);
        }
        catch (Exception ex)
        {
            Log.E("UI.MainPages.SettingsPage", $"Error picking where to save settings. {ex.Message}");
        }
    }

    internal void SaveToFile_Ask(string path)
    {
        // What's on the page is what's saved.
        SaveSettings();
        SettingsFile.Contents contents = SettingsFile.Read(database);
        string? done = null;
        Ask(new PasswordWindow(
            "Save Settings",
            "Your API keys are in this file, so it's protected with a password. You need the password to load the file, and it can't be recovered if it's forgotten.",
            "Save", true, async password =>
            {
                try
                {
                    await Task.Run(() => SettingsFile.Save(path, contents, password));
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    return "Unable to save to that location.";
                }
                done = "Settings saved.";
                return null;
            }), () => done);
    }

    private async void LoadFromFile_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SettingsPage", "Load settings from a file clicked.");
        try
        {
            if (TopLevel.GetTopLevel(this) is not { } topLevel) return;
            IReadOnlyList<IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Load Settings",
                FileTypeFilter = [Utils.SettingsType],
            });
            if (files.Count == 0) return;
            if (files[0].TryGetLocalPath() is not { } path)
            {
                DialogBox.AsyncShow("Unable to read from that location. Pick a file on this computer.");
                return;
            }
            LoadFromFile_Ask(path);
        }
        catch (Exception ex)
        {
            Log.E("UI.MainPages.SettingsPage", $"Error picking a settings file. {ex.Message}");
        }
    }

    internal void LoadFromFile_Ask(string path)
    {
        try
        {
            SettingsFile.Check(path);
        }
        catch (SettingsFile.SettingsFileException ex)
        {
            DialogBox.AsyncShow(ex.Message);
            return;
        }
        string? done = null;
        Ask(new PasswordWindow(
            "Load Settings",
            "This replaces the settings on this computer with the ones in the file, and adds any API connections you don't have. The program identifier isn't changed.",
            "Load", false, async password =>
            {
                SettingsFile.Contents? contents;
                try
                {
                    contents = await Task.Run(() => SettingsFile.Load(path, password));
                }
                catch (SettingsFile.SettingsFileException ex)
                {
                    return ex.Message;
                }
                if (contents == null) return "That isn't the password for this file.";
                done = UseLoaded(SettingsFile.Apply(database, contents));
                return null;
            }), () => done);
    }

    // Some settings are kept in memory while the program runs.
    private void UseShown()
    {
        Globals.UploadInterval = Convert.ToInt32(UploadSlider.Value);
        Globals.DownloadInterval = Convert.ToInt32(DownloadSlider.Value);
        Globals.AnnouncerWindow = Convert.ToInt32(AnnouncerSlider.Value);
        Globals.SeenWindow = Convert.ToInt32(AnnRepSlider.Value);
        Constants.GlobalVars.SetTwilioCredentials(database);
    }

    // Puts loaded settings to use, without having to restart.
    private string UseLoaded((int ApisAdded, bool FolderMissing) loaded)
    {
        // Shows them, and picking the theme applies it.
        UpdateView();
        UseShown();
        string message = "Settings loaded.";
        if (loaded.ApisAdded > 0) message += loaded.ApisAdded == 1 ? " 1 API connection was added." : $" {loaded.ApisAdded} API connections were added.";
        if (loaded.FolderMissing) message += " The export directory wasn't changed, since this computer doesn't have that folder.";
        return message;
    }

    // The page can't be left while the window's open, or a page opened since then would save the old settings again. What was
    // done is said once it's closed, since windows opened over each other at the same time take the focus from each other.
    private void Ask(PasswordWindow window, Func<string?> done)
    {
        mWindow.AddWindow(window);
        window.Closed += (_, _) =>
        {
            if (done() is { } message) DialogBox.AsyncShow(message);
        };
        window.ShowDialog((Window)mWindow);
    }

    private void UploadSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (UploadSlider != null && UploadBlock != null)
        {
            UploadBlock.Text = UploadSlider.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void DownloadSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (DownloadSlider != null && DownloadBlock != null)
        {
            DownloadBlock.Text = DownloadSlider.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void AnnouncerSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (AnnouncerSlider != null && AnnouncerBlock != null)
        {
            AnnouncerBlock.Text = AnnouncerSlider.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void AnnRepSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (AnnRepSlider != null && AnnRepBlock != null)
        {
            AnnRepBlock.Text = AnnRepSlider.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void PlayBtn_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SettingsPage", "Play alarm sound clicked.");
        try
        {
            AudioPlaybackEngine.PlaySound(AlarmSoundBox.SelectedIndex);
        }
        catch (ArgumentException) { }
        catch (Exception ex)
        {
            DialogBox.AsyncShow($"Error trying to play sound. {ex.Message}{ex.GetType()}");
        }
    }

    private void AgentSetup_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.MainPages.SettingsPage", "Connect an AI agent clicked.");
        AgentSetupWindow window = new();
        mWindow.AddWindow(window);
        window.Show();
    }

    private void RegenerateUniqueProgramIDButton_Click(object? sender, RoutedEventArgs e)
    {
        string randomMod = Constants.Settings.AlphaNum().Replace(Guid.NewGuid().ToString("N"), "").ToUpper()[0..3];
        database.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, randomMod);
        UpdateView();
    }
}
