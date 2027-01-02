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
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing.Readers;
using Chronokeep.UI.Util;
using System;
using System.Globalization;
using System.Threading.Tasks;
using Chronokeep.Constants;

namespace Chronokeep.UI.Timing.Windows;

public partial class RewindWindow : ChronokeepWindow
{
    private readonly ITimingPage parent;
    private readonly TimingSystem system;

    public RewindWindow(TimingSystem system, ITimingPage parent)
    {
        InitializeComponent();
        ChronokeepInitialize();
        SizeToContent = SizeToContent.Height;
        this.system = system;
        this.parent = parent;
        DateTime date = RaceClock.Now;
        FromDate.SelectedDate = date;
        ToDate.SelectedDate = date;
        FromTime.Text = "00:00:00";
        ToTime.Text = "23:59:59";
        if (system.Type != Readers.SYSTEM_IPICO && system.Type != Readers.SYSTEM_IPICO_LITE) return;
        Reader1.IsVisible = true;
        Reader2.IsVisible = true;
    }

    public bool IsTimingSystem(TimingSystem timingSystem)
    {
        return system.Equals(timingSystem);
    }

    private void Window_Closing(object sender, WindowClosingEventArgs e)
    {
        parent.CloseRewindWindow();
    }

    private void SetYesterday_Click(object sender, RoutedEventArgs e)
    {
        DateTime date = RaceClock.Now.AddDays(-1);
        FromDate.SelectedDate = date;
        ToDate.SelectedDate = date;
        FromTime.Text = "00:00:00";
        ToTime.Text = "23:59:59";
    }

    private void SetToday_Click(object sender, RoutedEventArgs e)
    {
        DateTime date = RaceClock.Now;
        FromDate.SelectedDate = date;
        ToDate.SelectedDate = date;
        FromTime.Text = "00:00:00";
        ToTime.Text = "23:59:59";
    }

    private void SetTomorrow_Click(object sender, RoutedEventArgs e)
    {
        DateTime date = RaceClock.Now.AddDays(1);
        FromDate.SelectedDate = date;
        ToDate.SelectedDate = date;
        FromTime.Text = "00:00:00";
        ToTime.Text = "23:59:59";
    }

    private void Rewind_Click(object sender, RoutedEventArgs e)
    {
        if (!DateTime.TryParse($"{FromDate.SelectedDate?.ToString("yyyy/M/d", CultureInfo.InvariantCulture) ?? RaceClock.Now.ToString("yyyy/M/d", CultureInfo.InvariantCulture)} {FromTime.Text!.Replace('_', '0')}", CultureInfo.InvariantCulture, out DateTime from))
        {
            DialogBox.AsyncShow("The start time isn't a valid time of day.");
            return;
        }
        if (!DateTime.TryParse($"{ToDate.SelectedDate?.ToString("yyyy/M/d", CultureInfo.InvariantCulture) ?? RaceClock.Now.ToString("yyyy/M/d", CultureInfo.InvariantCulture)} {ToTime.Text!.Replace('_', '0')}", CultureInfo.InvariantCulture, out DateTime to))
        {
            DialogBox.AsyncShow("The end time isn't a valid time of day.");
            return;
        }
        if (to < from)
        {
            DialogBox.AsyncShow("The end can't be before the start.");
            return;
        }
        if (system.Type is Readers.SYSTEM_IPICO or Readers.SYSTEM_IPICO_LITE)
        {
            // Read the choice here: controls can't be read from the background task.
            int reader = Reader1.IsChecked == true ? 1 : 2;
            DialogBox.AsyncShow(
                "This process can take up to 3 minutes to complete. There is no guarantee that other processes will work properly while this is occurring. Are you sure you wish to proceed?",
                "Yes",
                "No",
                async void () =>
                {
                    // Stay open and busy until the reader has finished replaying, then close.
                    BusyIndicator.IsVisible = true;
                    Rewind.IsEnabled = false;
                    string problem;
                    try
                    {
                        problem = await Task.Run(() =>
                        {
                            system.SystemInterface!.Rewind(from, to, reader);
                            return ((IpicoInterface)system.SystemInterface).GetRewind();
                        });
                    }
                    catch (Exception ex)
                    {
                        Log.E("UI.Timing.Windows.RewindWindow", $"Error rewinding the reader. {ex.Message}");
                        problem = "Unable to send the rewind to the reader. Nothing was rewound.";
                    }
                    BusyIndicator.IsVisible = false;
                    Close();
                    if (problem.Length > 0)
                    {
                        DialogBox.AsyncShow(problem);
                    }
                });
            return;
        }
        system.SystemInterface!.Rewind(from, to);
        Close();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
