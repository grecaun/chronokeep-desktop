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

namespace Chronokeep.UI.Courses
{
    /// <summary>
    /// A segment on the course map: a pin whose tip is on the line, under a label with the segment's name and distance.
    /// </summary>
    internal class SegmentMarker : StackPanel
    {
        // The map is light in both themes, so these are too.
        private static readonly IBrush SEGMENT_COLOR = new SolidColorBrush(Color.FromRgb(30, 90, 200));
        private static readonly IBrush LABEL_BACKGROUND = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
        // A teardrop with a hole in its head.
        private const string PIN_SHAPE = "M 11,0 C 4.9,0 0,4.9 0,11 C 0,19 11,30 11,30 C 11,30 22,19 22,11 C 22,4.9 17.1,0 11,0 Z M 11,6.5 A 4.5,4.5 0 1 0 11,15.5 A 4.5,4.5 0 1 0 11,6.5 Z";

        private readonly TextBlock distance;

        /// <summary>The distance shown under the segment's name.</summary>
        public string DistanceText
        {
            get => distance.Text ?? "";
            set => distance.Text = value;
        }

        public SegmentMarker(string name)
        {
            distance = new TextBlock
            {
                FontSize = 11,
                Foreground = Brushes.DimGray,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            StackPanel text = new();
            text.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 14,
                FontWeight = FontWeight.SemiBold,
                Foreground = SEGMENT_COLOR,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            text.Children.Add(distance);
            Children.Add(new Border
            {
                Background = LABEL_BACKGROUND,
                BorderBrush = SEGMENT_COLOR,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 3),
                Margin = new Thickness(0, 0, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = text,
            });
            Children.Add(new Path
            {
                Data = Geometry.Parse(PIN_SHAPE),
                Fill = SEGMENT_COLOR,
                Stroke = Brushes.White,
                StrokeThickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            // The map puts the middle of the bottom, the pin's tip, on the spot.
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Bottom;
            Cursor = new Cursor(StandardCursorType.Hand);
            // Clear but not empty, so the hole in the pin can be clicked too.
            Background = Brushes.Transparent;
        }
    }
}
