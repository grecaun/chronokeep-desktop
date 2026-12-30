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

using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.UI.API.Windows;
using Chronokeep.UI.Util;

namespace Chronokeep.UI.API.Pages;

public partial class ApiPage2 : UserControl
{
    private readonly ApiWindow window;
    private readonly IdbInterface database;
    private readonly ApiObject api;
    private readonly Event theEvent;

    private List<ApiEvent> events = [];

    public ApiPage2(ApiWindow window, IdbInterface database, ApiObject api, Event theEvent)
    {
        InitializeComponent();
        this.window = window;
        this.database = database;
        this.api = api;
        this.theEvent = theEvent;
        GetEvents();
    }

    private async void GetEvents()
    {
        try
        {
            try
            {
                // An account without any events can send nothing instead of an empty list.
                events = (await ApiHandlers.GetEvents(api)).Events ?? [];
            }
            catch (ApiException ex)
            {
                DialogBox.AsyncShow(ex.Message);
                window.Close();
                return;
            }
            Log.D("UI.API.APIPage2", "Adding events to combo box.");
            events.Sort((a, b) => b.CompareTo(a));
            events.Insert(0, new ApiEvent
            {
                Name = "New Event"
            });
            List<ApiEvent> ev = [.. events];
            EventList.ItemsSource = ev;
            ApiEvent maybeEvent = ev.Find(x => x.Name.Equals(theEvent.Name, StringComparison.OrdinalIgnoreCase))!;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                EventList.SelectedItem = maybeEvent;
                EventList.ScrollIntoView(maybeEvent);
                if (EventList.SelectedItem == null)
                {
                    EventList.SelectedIndex = 0;
                }
            });
            NameBox.Text = theEvent.Name;
            SlugBox.Text = theEvent.Name.Replace(' ', '-').Replace("'", "").Replace("/", "").Replace("\\", "").ToLower();
            ContactBox.Text = database.GetAppSetting(Constants.Settings.CONTACT_EMAIL)!.Value;
            EventPanel.IsVisible = true;
            HoldingLabel.IsVisible = false;
        }
        catch (Exception ex)
        {
            Log.E("UI.API.Pages.ApiPage2", $"Error getting events. {ex.Message}");
            DialogBox.AsyncShow("Unable to load the account's events.");
            window.Close();
        }
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        List<ApiEvent> ev = [.. events];
        if (SearchBox.Text!.Trim().Length > 0)
        {
            Log.D("UI.API.APIPage2", $"searchBox.Text {SearchBox.Text}");
            ev.RemoveAll(x =>
                !x.Name.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase)
                && !x.Name.Contains("New Event", StringComparison.OrdinalIgnoreCase)
            );
        }
        EventList.ItemsSource = ev;
        ApiEvent maybeEvent = ev.Find(x => x.Name.Equals(theEvent.Name, StringComparison.OrdinalIgnoreCase))!;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            EventList.SelectedItem = maybeEvent;
            EventList.ScrollIntoView(maybeEvent);
            if (EventList.SelectedItem == null)
            {
                EventList.SelectedIndex = 0;
            }
        });
    }

    private void EventBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        NewPanel.IsVisible = EventList.SelectedIndex < 1;
    }

    private void EventList_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        Log.D("UI.ChangeEventWindow", "Double Click detected.");
        Next_Click(sender, null);
    }

    private async void Next_Click(object? sender, RoutedEventArgs? e)
    {
        // It's off while adding, so clicking twice doesn't add it twice.
        if (!NextButton.IsEnabled) return;
        NextButton.IsEnabled = false;
        try
        {
            if (EventList == null)
            {
                window.Close();
                return;
            }
            string slug;
            if (EventList.SelectedItem == null)
            {
                DialogBox.AsyncShow("Please select an event.");
                return;
            }
            if (((ApiEvent?)EventList.SelectedItem)?.Slug == null || ((ApiEvent)EventList.SelectedItem).Slug.Length < 1)
            {
                try
                {
                    string type = theEvent.EventType switch
                    {
                        Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA => Constants.ApiConstants
                            .CHRONOKEEP_EVENT_TYPE_BACKYARD_ULTRA,
                        Constants.Timing.EVENT_TYPE_TIME => Constants.ApiConstants.CHRONOKEEP_EVENT_TYPE_TIME,
                        Constants.Timing.EVENT_TYPE_DISTANCE => Constants.ApiConstants.CHRONOKEEP_EVENT_TYPE_DISTANCE,
                        Constants.Timing.EVENT_TYPE_MIXED => Constants.ApiConstants.CHRONOKEEP_EVENT_TYPE_MIXED,
                        _ => Constants.ApiConstants.CHRONOKEEP_EVENT_TYPE_UNKNOWN
                    };
                    ModifyEventResponse addResponse = await ApiHandlers.AddEvent(api, new ApiEvent
                    {
                        Name = NameBox.Text!,
                        CertificateName = CertNameBox.Text!,
                        Slug = SlugBox.Text!,
                        Website = WebsiteBox.Text!,
                        Image = ImageBox.Text!,
                        ContactEmail = ContactBox.Text!,
                        AccessRestricted = (bool)RestrictBox.IsChecked!,
                        Type = type
                    });
                    slug = addResponse.Event.Slug;
                }
                catch (ApiException ex)
                {
                    DialogBox.AsyncShow(ex.Message);
                    return;
                }
            }
            else
            {
                slug = ((ApiEvent)EventList.SelectedItem).Slug;
            }
            window.GotoPage3(slug);
        }
        catch (Exception)
        {
            Log.D("UI.API.Pages.ApiPage2", "Error proceeding.");
        }
        finally
        {
            NextButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        window.Close();
    }
}
