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
using Avalonia.Layout;
using Avalonia.Media;
using Chronokeep.Database;
using Chronokeep.Helpers;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Parts;

/// <summary>Picks the time zone of each event in a database that's being updated, for as many at once as are checked.</summary>
public partial class TimeZoneQuestionPart : UserControl
{
    private readonly List<(EventTimeZone Event, CheckBox Check, TextBlock Zone)> rows = [];

    public TimeZoneQuestionPart(TimeZoneQuestion question)
    {
        InitializeComponent();
        ZoneBox.ShowTimeZones(TimeZones.Computer);
        foreach (EventTimeZone theEvent in question.Events)
        {
            AddRow(theEvent);
        }
        AllBox.IsCheckedChanged += (_, _) =>
        {
            foreach (var row in rows)
            {
                row.Check.IsChecked = AllBox.IsChecked;
            }
        };
        SetButton.Click += (_, _) => SetChecked();
    }

    private void AddRow(EventTimeZone theEvent)
    {
        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("40,*,130,80,250") };
        CheckBox check = new() { IsChecked = true };
        TextBlock zone = Cell(4, NameOf(theEvent.TimeZone));
        grid.Children.AddRange([check, Cell(1, theEvent.Name), Cell(2, theEvent.Date), Cell(3, theEvent.Start), zone]);
        Rows.Children.Add(grid);
        rows.Add((theEvent, check, zone));
    }

    private static TextBlock Cell(int column, string text)
    {
        TextBlock output = new() { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(output, text);
        Grid.SetColumn(output, column);
        return output;
    }

    private string NameOf(string id) => ZoneBox.Items.OfType<TimeZones.Choice>().FirstOrDefault(x => x.Id == id)?.Name ?? id;

    private void SetChecked()
    {
        string id = ZoneBox.PickedTimeZone();
        foreach (var row in rows.Where(x => x.Check.IsChecked == true))
        {
            row.Event.TimeZone = id;
            row.Zone.Text = NameOf(id);
            ToolTip.SetTip(row.Zone, row.Zone.Text);
        }
    }
}
