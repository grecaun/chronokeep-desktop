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
using System.Collections.Generic;

namespace Chronokeep.UI.Parts;

/// <summary>A distance some of the people selected are in, and the one to switch them to.</summary>
public partial class DistanceSwitchPart : UserControl
{
    /// <summary>The id of the distance they're in now.</summary>
    public int From { get; }

    /// <summary>The id of the distance picked, which is the one they're in until the user picks another.</summary>
    public int To => DistanceBox.SelectedItem is ComboBoxItem { Tag: int id } ? id : From;

    public DistanceSwitchPart(Distance from, int people, List<Distance> distances)
    {
        InitializeComponent();
        From = from.Identifier;
        DistanceName.Text = from.Name;
        PeopleCount.Text = 1 == people ? "1 person" : $"{people} people";
        foreach (Distance distance in distances)
        {
            ComboBoxItem item = new() { Content = distance.Name, Tag = distance.Identifier };
            DistanceBox.Items.Add(item);
            if (distance.Identifier == From)
            {
                DistanceBox.SelectedItem = item;
            }
        }
    }
}
