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
using Avalonia.Layout;
using Avalonia.Media;
using Chronokeep.Objects.ChronokeepRemote;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.UI.Parts;

/// <summary>
/// One remote reader in the Timing page's Remote Status expander, its fields on the same lines for every reader:
/// <code>
/// Reader name (device name)
/// Temperature · Battery · Readers · Reading
/// Last seen · Uptime · Upload errors
/// Version
/// </code>
/// Each line runs on with a dot between fields. Warnings are orange and anything urgent bold red. Temperature and
/// battery are left out (with their dots) when the device didn't send them; other fields the device didn't send are
/// a muted "--". With no heartbeat to show (none sent, or the API couldn't be reached) a message takes the place of
/// the fields.
/// </summary>
public class RemoteReaderStatus : StackPanel
{
    private const double FieldFontSize = 12;
    private const string Separator = "\u00b7";

    public RemoteReaderStatus(string readerName, ReaderStatus status, DateTimeOffset now)
    {
        ReaderName = readerName;
        Status = status;
        Margin = new Thickness(5, 2, 5, 6);

        NameText = Field(readerName, StatusLevel.Normal);
        NameText.FontWeight = FontWeight.SemiBold;
        NameText.Classes.Add("name");
        DeviceText = Field(status.Device != null ? $"({status.Device})" : "", StatusLevel.Muted);
        DeviceText.IsVisible = status.Device != null;
        DeviceText.Margin = new Thickness(6, 0, 0, 0);
        StackPanel nameLine = new() { Orientation = Orientation.Horizontal };
        nameLine.Children.Add(NameText);
        nameLine.Children.Add(DeviceText);
        Children.Add(nameLine);

        MessageText = Field(status.Message);
        MessageText.IsVisible = status.Message != null;
        Children.Add(MessageText);

        bool fields = status.Message == null;
        TemperatureText = Field(status.Temperature);
        TemperatureText.IsVisible = status.Temperature != null;
        BatteryText = Field(status.Battery);
        BatteryText.IsVisible = status.Battery != null;
        ReadersText = Field(status.Readers);
        ReadingText = Field(status.Reading);
        SeenText = Field(null);
        UptimeText = Field(status.Uptime);
        UploadErrorsText = Field(status.UploadErrors);
        VersionText = Field(status.Version);

        Children.Add(Line(fields, TemperatureText, BatteryText, ReadersText, ReadingText));
        Children.Add(Line(fields, SeenText, UptimeText, UploadErrorsText));
        VersionText.IsVisible = fields;
        Children.Add(VersionText);

        UpdateSeen(now);
    }

    public string ReaderName { get; }
    public ReaderStatus Status { get; }

    public TextBlock NameText { get; }
    public TextBlock DeviceText { get; }
    public TextBlock MessageText { get; }
    public TextBlock TemperatureText { get; }
    public TextBlock BatteryText { get; }
    public TextBlock ReadersText { get; }
    public TextBlock ReadingText { get; }
    public TextBlock SeenText { get; }
    public TextBlock UptimeText { get; }
    public TextBlock UploadErrorsText { get; }
    public TextBlock VersionText { get; }

    /// <summary>The fields in the order they're laid out, each with its level in its Tag.</summary>
    public IEnumerable<TextBlock> Fields =>
        [TemperatureText, BatteryText, ReadersText, ReadingText, SeenText, UptimeText, UploadErrorsText, VersionText];

    /// <summary>The lines of fields as shown, like "52.3 °C · 13.15 V · 2/2 · Reading", leaving out hidden fields.</summary>
    public IEnumerable<string> LineTexts
    {
        get
        {
            foreach (WrapPanel line in Children.OfType<WrapPanel>())
            {
                yield return string.Join(" ", line.Children.OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text));
            }
        }
    }

    /// <summary>Counts the "last seen" field up to <paramref name="now"/>, so it keeps moving between fetches.</summary>
    public void UpdateSeen(DateTimeOffset now)
    {
        if (Status.Received is DateTimeOffset received)
        {
            Show(SeenText, HeartbeatStatus.Seen(received, now));
        }
    }

    /// <summary>
    /// The fields in a line with a dot between each shown field. Which fields show is settled when the row is made,
    /// so the dots are too.
    /// </summary>
    private static WrapPanel Line(bool visible, params TextBlock[] fields)
    {
        WrapPanel line = new() { Orientation = Orientation.Horizontal, IsVisible = visible };
        bool first = true;
        foreach (TextBlock field in fields)
        {
            if (!field.IsVisible)
            {
                line.Children.Add(field);
                continue;
            }
            if (!first)
            {
                TextBlock dot = Field(Separator, StatusLevel.Muted);
                dot.Margin = new Thickness(5, 0);
                line.Children.Add(dot);
            }
            line.Children.Add(field);
            first = false;
        }
        return line;
    }

    private static TextBlock Field(StatusPart? part)
    {
        TextBlock block = Field("", StatusLevel.Normal);
        if (part != null)
        {
            Show(block, part);
        }
        return block;
    }

    private static TextBlock Field(string text, StatusLevel level)
    {
        TextBlock block = new()
        {
            FontSize = FieldFontSize,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Show(block, new StatusPart(text, level));
        return block;
    }

    private static void Show(TextBlock block, StatusPart part)
    {
        block.Text = part.Text;
        block.Tag = part.Level;
        ToolTip.SetTip(block, part.Text);
        block.Opacity = part.Level == StatusLevel.Muted ? 0.65 : 1.0;
        block.FontWeight = part.Level == StatusLevel.Danger ? FontWeight.Bold : block.Classes.Contains("name") ? FontWeight.SemiBold : FontWeight.Normal;
        // Normal text keeps the theme's color.
        if (StatusBrush(part.Level) is IBrush brush)
        {
            block.Foreground = brush;
        }
        else
        {
            block.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    private static IBrush? StatusBrush(StatusLevel level) => level switch
    {
        StatusLevel.Warning => Brush.Parse("Orange"),
        StatusLevel.Danger => Brush.Parse("#e5484d"),
        _ => null,
    };
}
