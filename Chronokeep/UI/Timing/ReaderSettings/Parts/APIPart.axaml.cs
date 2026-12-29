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
using Avalonia.Interactivity;
using Chronokeep.Helpers;
using Chronokeep.Objects.ChronokeepPortal;
using Chronokeep.Timing.Readers;

namespace Chronokeep.UI.Timing.ReaderSettings.Parts;

public partial class ApiPart : UserControl
{
    private PortalApi api;
    private readonly ChronokeepInterface reader;

    public ApiPart(PortalApi api, ChronokeepInterface reader)
    {
        InitializeComponent();
        this.api = api;
        this.reader = reader;
        NameBox.Text = api.Nickname;
        KindBox.SelectedIndex = KindIndex(api.Kind);
        TokenBox.Text = api.Token;
        UriBox.Text = api.Uri;
        HeartbeatSwitch.IsChecked = api.Heartbeat;
        EnabledSwitch.IsChecked = api.Enabled;
        DevNameBox.Text = api.DeviceName;
        PrivateUpdateUri();
    }

    private static int KindIndex(string kind) => PortalApi.API_TYPE_CHRONOKEEP_REMOTE_SELF == kind ? 1 : 0;

    /// <summary>Shows what the portal sent, except for anything changed here that hasn't been saved.</summary>
    public void UpdateApi(PortalApi iApi)
    {
        PortalApi old = api;
        api = iApi;
        // The address is only typed when it's showing, and changing the kind replaces it.
        string uri = UriBox.Text ?? "";
        bool uriTyped = UriBox.IsVisible && uri != old.Uri;
        KindBox.SelectedIndex = ChronokeepSettings.KeepUnsaved(KindBox.SelectedIndex, KindIndex(old.Kind), KindIndex(iApi.Kind));
        PrivateUpdateUri();
        if (uriTyped && UriBox.IsVisible)
        {
            UriBox.Text = uri;
        }
        NameBox.Text = ChronokeepSettings.KeepUnsaved(NameBox.Text ?? "", old.Nickname, iApi.Nickname);
        TokenBox.Text = ChronokeepSettings.KeepUnsaved(TokenBox.Text ?? "", old.Token, iApi.Token);
        DevNameBox.Text = ChronokeepSettings.KeepUnsaved(DevNameBox.Text ?? "", old.DeviceName, iApi.DeviceName);
        HeartbeatSwitch.IsChecked = ChronokeepSettings.KeepUnsaved(HeartbeatSwitch.IsChecked == true, old.Heartbeat, iApi.Heartbeat);
        EnabledSwitch.IsChecked = ChronokeepSettings.KeepUnsaved(EnabledSwitch.IsChecked == true, old.Enabled, iApi.Enabled);
    }

    private void PrivateUpdateUri()
    {
        switch (((ComboBoxItem)KindBox.SelectedItem!).Tag)
        {
            case PortalApi.API_TYPE_CHRONOKEEP_REMOTE:
                UriBox.IsVisible = false;
                UriBox.Text = PortalApi.API_URI_CHRONOKEEP_REMOTE;
                break;
            default:
                UriBox.IsVisible = true;
                UriBox.Text = api.Uri;
                break;
        }
    }

    private void KindBox_ValueChanged(object? sender, SelectionChangedEventArgs e)
    {
        Log.D("UI.Timing.ReaderSettings.ChronokeepSettings", "Selected type changed.");
        PrivateUpdateUri();
    }
    private void DeleteApi(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Timing.ReaderSettings.ChronokeepSettings", $"Deleting api {api.Id}");
        reader.SendDeleteApi(api);
    }

    private void SaveApi(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Timing.ReaderSettings.ChronokeepSettings", $"Saving api {api.Id}");
        api.Nickname = NameBox.Text!.Trim();
        api.Token = TokenBox.Text!.Trim();
        api.Uri = UriBox.Text!.Trim();
        api.Kind = (string)((ComboBoxItem)KindBox.SelectedItem!).Tag!;
        api.Heartbeat = HeartbeatSwitch.IsChecked ?? false;
        api.Enabled = EnabledSwitch.IsChecked ?? true;
        api.DeviceName = DevNameBox.Text?.Trim() ?? "";
        // Show exactly what's saved, so these don't look like unsaved changes afterwards.
        NameBox.Text = api.Nickname;
        TokenBox.Text = api.Token;
        UriBox.Text = api.Uri;
        DevNameBox.Text = api.DeviceName;
        reader.SendSaveApi(api);
    }
}
