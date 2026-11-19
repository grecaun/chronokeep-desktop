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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Chronokeep.Objects.ChronokeepRemote;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Parts;

/// <summary>
/// One remote reader in the Timing page's Remote Status expander: its name, then the pieces of its latest status
/// (battery, temperature and so on), with warnings in orange and anything urgent in bold red.
/// </summary>
public class RemoteReaderStatus : StackPanel
{
    private readonly TextBlock nameBlock = new()
    {
        FontSize = 12,
        FontWeight = FontWeight.SemiBold,
    };
    private readonly WrapPanel statusPanel = new()
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
    };

    public RemoteReaderStatus(string readerName, List<StatusPart> parts)
    {
        Margin = new Thickness(5, 2, 5, 4);
        Children.Add(nameBlock);
        Children.Add(statusPanel);
        ReaderName = readerName;
        nameBlock.Text = readerName;
        for (int i = 0; i < parts.Count; i++)
        {
            TextBlock block = new()
            {
                Text = i < parts.Count - 1 ? $"{parts[i].Text}  ·  " : parts[i].Text,
                Tag = parts[i].Level,
                FontSize = 12,
                Opacity = parts[i].Level == StatusLevel.Muted ? 0.65 : 1.0,
                FontWeight = parts[i].Level == StatusLevel.Danger ? FontWeight.Bold : FontWeight.Normal,
            };
            // Normal text keeps the theme's color.
            if (StatusBrush(parts[i].Level) is IBrush brush)
            {
                block.Foreground = brush;
            }
            statusPanel.Children.Add(block);
        }
    }

    public string ReaderName { get; }

    /// <summary>The pieces of the status as shown, each with its level in its Tag.</summary>
    public IEnumerable<TextBlock> Parts => statusPanel.Children.OfType<TextBlock>();

    /// <summary>The status line's text, pieces separated by " · ".</summary>
    public string StatusText => string.Concat(Parts.Select(t => t.Text));

    private static IBrush? StatusBrush(StatusLevel level) => level switch
    {
        StatusLevel.Warning => Brush.Parse("Orange"),
        StatusLevel.Danger => Brush.Parse("#e5484d"),
        _ => null,
    };
}
