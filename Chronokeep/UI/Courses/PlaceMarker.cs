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
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Chronokeep.Maps;

namespace Chronokeep.UI.Courses
{
    /// <summary>
    /// A point of interest on the course map: a round icon in the middle of its spot, with its name under it.
    /// </summary>
    internal class PlaceMarker : Panel
    {
        private const double SIZE = 28;
        private const double ICON_SIZE = 16;
        private const double MAX_NAME_WIDTH = 170;

        // The map is light in both themes, so this is too.
        private static readonly IBrush LABEL_BACKGROUND = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255));

        /// <summary>The name that's shown.</summary>
        public string Title { get; }

        public PlaceMarker(PointOfInterest place)
        {
            Title = place.Title;
            IBrush color = Brush.Parse(place.Main.Color);
            Children.Add(new Border
            {
                Width = SIZE,
                Height = SIZE,
                Background = color,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(SIZE / 2),
                BoxShadow = BoxShadows.Parse("0 1 3 0 #80000000"),
                Child = new Viewbox
                {
                    Width = ICON_SIZE,
                    Height = ICON_SIZE,
                    // Icons keep the space around them, so they're all the same scale.
                    Child = new Canvas { Width = 24, Height = 24, Children = { new Path { Data = Geometry.Parse(place.Main.Icon), Fill = Brushes.White } } },
                },
            });
            Border label = new()
            {
                Background = LABEL_BACKGROUND,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 0, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = Title,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontSize = 13,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = color,
                },
            };
            Children.Add(new Panel
            {
                Width = MAX_NAME_WIDTH,
                // It's wider than the icon without making the marker wider.
                Margin = new Thickness((SIZE - MAX_NAME_WIDTH) / 2, 0),
                RenderTransform = new TranslateTransform(0, SIZE + 1),
                // What's under it can still be clicked.
                IsHitTestVisible = false,
                Children = { label },
            });
            ToolTip.SetTip(this, 0 == place.Also.Length ? Title : $"{Title}\n{place.Also}");
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            Cursor = new Cursor(StandardCursorType.Hand);
        }
    }
}
