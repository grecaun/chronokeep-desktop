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
using Chronokeep.Objects;

namespace Chronokeep.UI.Parts;

/// <summary>How many winners to sound an alarm for, in the whole event or one distance.</summary>
public partial class WinnerAlarmPart : UserControl
{
    /// <summary>The distance the row is for, or null for the event's row.</summary>
    public int? DistanceId { get; }

    public int Overall => Number(OverallBox);
    public int AgeGroup => Number(AgeGroupBox);
    public bool DoubleDip => DoubleDipBox.IsChecked == true;

    public WinnerAlarmPart(Event theEvent, string name) : this(name, theEvent.OverallWinnerAlarms, theEvent.AgeGroupWinnerAlarms, theEvent.WinnerAlarmsDoubleDip)
    {
        OverallBox.PlaceholderText = "Off";
        AgeGroupBox.PlaceholderText = "Off";
    }

    public WinnerAlarmPart(Distance distance) : this(distance.Name, distance.OverallWinnerAlarms, distance.AgeGroupWinnerAlarms, distance.WinnerAlarmsDoubleDip)
    {
        DistanceId = distance.Identifier;
    }

    private WinnerAlarmPart(string name, int overall, int ageGroup, bool doubleDip)
    {
        InitializeComponent();
        OverallBox.FilterTyping(TypingFilters.DigitsOnly);
        AgeGroupBox.FilterTyping(TypingFilters.DigitsOnly);
        NameBlock.Text = name;
        ToolTip.SetTip(NameBlock, name);
        OverallBox.Text = overall > 0 ? overall.ToString() : "";
        AgeGroupBox.Text = ageGroup > 0 ? ageGroup.ToString() : "";
        DoubleDipBox.IsChecked = doubleDip;
    }

    // Blank is none.
    private static int Number(TextBox box) => int.TryParse(box.Text, out int number) ? number : 0;
}
