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
using System.Globalization;
using Avalonia.Controls;
using Chronokeep.Helpers;
using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.UI.API.Windows;
using Chronokeep.UI.Util;

namespace Chronokeep.UI.API.Pages;

public partial class EditYearPage : UserControl
{
    private readonly EditApiWindow window;

    private readonly ApiObject api;
    private readonly string slug;
    private readonly string year;
    private readonly string timeZone;

    private EventYearResponse? response;

    public EditYearPage(EditApiWindow window, ApiObject api, string slug, string year, string timeZone)
    {
        InitializeComponent();
        this.window = window;

        this.api = api;
        this.slug = slug;
        this.year = year;
        this.timeZone = timeZone;

        GetEventYears();
    }

    private async void GetEventYears()
    {
        try
        {
            try
            {
                response = await ApiHandlers.GetEventYear(api, slug, year);
            }
            catch (ApiException ex)
            {
                DialogBox.AsyncShow(ex.Message);
                window.Close();
                return;
            }
            YearBox.Text = response.EventYear.Year;
            DateBox.SelectedDate = EventDates.FromWebsite(response.EventYear.DateTime, TimeZones.Find(string.IsNullOrEmpty(response.EventYear.TimeZone) ? timeZone : response.EventYear.TimeZone));
            if (response.Event.Type == Constants.ApiConstants.CHRONOKEEP_EVENT_TYPE_BACKYARD_ULTRA)
            {
                RankBox.Items.Add(new ComboBoxItem
                {
                    Content = "Elapsed",
                    Tag = "Clock"
                });
                RankBox.Items.Add(new ComboBoxItem
                {
                    Content = "Cumulative",
                    Tag = "Chip"
                });
            }
            else
            {
                RankBox.Items.Add(new ComboBoxItem
                {
                    Content = "Clock",
                    Tag = "Clock"
                });
                RankBox.Items.Add(new ComboBoxItem
                {
                    Content = "Chip",
                    Tag = "Chip"
                });
                RankBox.Items.Add(new ComboBoxItem
                {
                    Content = "Mixed",
                    Tag = "Mixed"
                });
            }
            RankBox.SelectedIndex = response.EventYear.RankingType.ToLowerInvariant() switch
            {
                "chip" => 1,
                // A backyard ultra only has the first two.
                "mixed" when RankBox.Items.Count > 2 => 2,
                _ => 0
            };
            LiveBox.IsChecked = response.EventYear.Live;
            DaysAllowedText.Text = response.EventYear.DaysAllowed.ToString();
            DaysAllowedSlider.Value = response.EventYear.DaysAllowed;
            YearPanel.IsVisible = true;
            HoldingLabel.IsVisible = false;
            SaveButton.IsEnabled = true;
        }
        catch (Exception)
        {
            Log.D("UI.API.Pages.EventYearPage","Error getting years.");
        }
    }

    private void DaysAllowed_ValueChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (DaysAllowedSlider != null && DaysAllowedText != null)
        {
            DaysAllowedText.Text = DaysAllowedSlider.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private async void Done_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            await ApiHandlers.UpdateEventYear(api, slug, new ApiEventYear
            {
                Year = YearBox.Text!,
                DateTime = EventDates.ForWebsite(DateBox.SelectedDate ?? RaceClock.Now, TimeZones.Find(timeZone)),
                TimeZone = timeZone,
                Live = LiveBox.IsChecked == true,
                DaysAllowed = Convert.ToInt32(DaysAllowedSlider.Value),
                RankingType = ((string)((ComboBoxItem)RankBox.SelectedItem!).Tag!) switch
                {
                    "Chip" => "chip",
                    "Mixed" => "mixed",
                    _ => "gun"
                },
            });
            window.Close();
        }
        catch (ApiException ex)
        {
            DialogBox.AsyncShow(ex.Message);
        }
        catch (Exception)
        {
            Log.D("UI.API.Pages.EventYearPage","Error updating.");
        }
    }

    private void Cancel_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        window.Close();
    }
}
