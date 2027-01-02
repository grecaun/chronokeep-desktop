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
using Chronokeep.Helpers;
using System.Collections.Generic;

namespace Chronokeep.UI.Parts;

/// <summary>A list to pick a time zone from.</summary>
internal static class TimeZoneBox
{
    /// <summary>Fills in the list and picks one.</summary>
    public static void ShowTimeZones(this ComboBox box, string picked)
    {
        List<TimeZones.Choice> choices = TimeZones.Choices(picked);
        box.ItemsSource = choices;
        box.SelectedItem = choices.Find(x => x.Id == picked);
    }

    public static string PickedTimeZone(this ComboBox box) => (box.SelectedItem as TimeZones.Choice)?.Id ?? TimeZones.Computer;
}
