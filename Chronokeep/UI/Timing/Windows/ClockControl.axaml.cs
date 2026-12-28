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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Timing.Windows;

public partial class ClockControl : ChronokeepWindow
{
    private static ClockControl? theOne;

    private readonly IMainWindow window;
    private readonly IdbInterface database;

    private readonly Dictionary<int, Chronoclock> clockDict = [];

    private ClockControl(IMainWindow window, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        this.database = database;
        List<Chronoclock> clocks = database.GetClocks();
        foreach (Chronoclock clock in clocks)
        {
            clockDict[clock.Identifier] = clock;
        }
        UpdateView();
    }
    public static ClockControl CreateWindow(IMainWindow window, IdbInterface database)
    {
        theOne ??= new ClockControl(window, database);
        return theOne;
    }

    internal void RemoveClock(Chronoclock clock)
    {
        database.RemoveClocks([clock]);
        clockDict.Remove(clock.Identifier);
        UpdateView();
    }

    private void UpdateView()
    {
        Log.D("UI.Timing.ClockControl", "UpdateView");
        foreach (object? clItem in ClockListView.Items)
        {
            if (clItem is not ClockPart clPart) continue;
            Chronoclock clock = clPart.GetUpdatedClock();
            if (clockDict.ContainsKey(clock.Identifier))
            {
                clockDict[clock.Identifier] = clock;
            }
        }
        ClockListView.Items.Clear();
        Event? theEvent = database.GetCurrentEvent();
        if (theEvent == null) { return; }
        foreach (Chronoclock clock in clockDict.Values)
        {
            ClockListView.Items.Add(new ClockPart(clock, this, theEvent));
        }
    }

    internal void UpdateTime(string time)
    {
        TimeLabel.Text = $"Clock time is {time}";
        TimeLabel.IsVisible = true;
        CurrentTimeLabel.Text = $"System time is {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
        CurrentTimeLabel.IsVisible = true;
    }

    private List<Chronoclock> UpdatedClocks() => [.. ClockListView.Items.OfType<ClockPart>().Select(x => x.GetUpdatedClock())];

    /// <summary>Says which name or address more than one clock has, or nothing if they're all different.</summary>
    private static string UsedTwice(List<Chronoclock> clocks)
    {
        string output = "";
        if (clocks.GroupBy(x => x.Name).FirstOrDefault(x => x.Count() > 1) is { } name)
        {
            output = $"More than one clock has the name \"{name.Key}\". Give each one a different name.";
        }
        else if (clocks.GroupBy(x => x.Url).FirstOrDefault(x => x.Count() > 1) is { } url)
        {
            output = $"More than one clock has the address \"{url.Key}\". Give each one a different address.";
        }
        return output;
    }

    private void SaveClocks()
    {
        List<Chronoclock> clocks = UpdatedClocks();
        // The database ignores a clock with a name or address another one has, so when they're trading them, the one that
        // still has it is given a temporary one first.
        if (UsedTwice(clocks).Length < 1)
        {
            foreach (Chronoclock saved in database.GetClocks())
            {
                if (clocks.Exists(x => x.Identifier != saved.Identifier && (x.Name == saved.Name || x.Url == saved.Url)))
                {
                    string temporary = $"swap-{saved.Identifier}";
                    database.UpdateClock(new Chronoclock { Identifier = saved.Identifier, Name = temporary, Url = temporary, Enabled = saved.Enabled });
                }
            }
        }
        foreach (Chronoclock clock in clocks)
        {
            database.UpdateClock(clock);
        }
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        string problem = UsedTwice(UpdatedClocks());
        // The program or computer closing isn't stopped for this.
        if (problem.Length > 0 && e.CloseReason is WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)
        {
            e.Cancel = true;
            DialogBox.AsyncShow(problem);
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        Log.D("UI.Timing.ClockControl", "Window is closed.");
        theOne = null;
        SaveClocks();
        window.WindowFinalize();
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Timing.ClockControl", "Close button clicked.");
        Close();
    }

    private void AddButton_Click(object? sender, RoutedEventArgs e)
    {
        // Names and urls can't be used twice, so number them until there's one that isn't taken.
        List<Chronoclock> known = database.GetClocks();
        foreach (ClockPart part in ClockListView.Items.OfType<ClockPart>())
        {
            known.Add(part.GetUpdatedClock());
        }
        string name = "New Clock";
        string url = "chronoclock.local";
        for (int i = 2; known.Exists(x => x.Name == name || x.Url == url); i++)
        {
            name = $"New Clock {i}";
            url = $"chronoclock{i}.local";
        }
        Chronoclock newClock = new()
        {
            Name = name,
            Url = url,
            Enabled = false,
        };
        newClock.Identifier = database.AddClock(newClock);
        if (newClock.Identifier >= 0)
        {
            clockDict[newClock.Identifier] = newClock;
        }
        UpdateView();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
