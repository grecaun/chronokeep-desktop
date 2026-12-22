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
        /// <summary>What part of the pin is shown. A loop starts and finishes at the same spot, so its two halves make a whole one.</summary>
        internal enum Shape { Whole, LoopStart, LoopFinish }

        // The map is light in both themes, so these are too.
        private static readonly IBrush SEGMENT_COLOR = new SolidColorBrush(Color.FromRgb(30, 90, 200));
        /// <summary>For where the whole course starts and finishes.</summary>
        internal static readonly IBrush COURSE_COLOR = new SolidColorBrush(Color.FromRgb(20, 115, 60));
        private static readonly IBrush LABEL_BACKGROUND = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
        // A teardrop with a hole in its head.
        private const string PIN_SHAPE = "M 11,0 C 4.9,0 0,4.9 0,11 C 0,19 11,30 11,30 C 11,30 22,19 22,11 C 22,4.9 17.1,0 11,0 Z M 11,6.5 A 4.5,4.5 0 1 0 11,15.5 A 4.5,4.5 0 1 0 11,6.5 Z";

        // How much higher each label is than the one under it, when there's more than one at a spot.
        private const double LABEL_STEP = 44;
        private const double LABEL_GAP = 3;

        private const string LEFT_HALF = "M 11,0 C 4.9,0 0,4.9 0,11 C 0,19 11,30 11,30 L 11,15.5 A 4.5,4.5 0 0 1 11,6.5 Z";
        private const string RIGHT_HALF = "M 11,0 C 17.1,0 22,4.9 22,11 C 22,19 11,30 11,30 L 11,15.5 A 4.5,4.5 0 0 0 11,6.5 Z";
        private const double PIN_WIDTH = 22;

        private readonly TextBlock title;
        private readonly TextBlock distance;
        private readonly Border label;

        /// <summary>The distance shown under the segment's name.</summary>
        public string DistanceText
        {
            get => distance.Text ?? "";
            set
            {
                distance.Text = value;
                distance.IsVisible = 0 < value.Length;
            }
        }

        /// <summary>The name at the top of the label.</summary>
        public string Title
        {
            get => title.Text ?? "";
            set => title.Text = value;
        }

        /// <summary>
        /// Puts the label over the ones of other segments that are at the same spot.
        /// </summary>
        /// <param name="under">How many labels are under this one.</param>
        public void Stack(int under)
        {
            label.Margin = new Thickness(0, 0, 0, LABEL_GAP + under * LABEL_STEP);
        }

        /// <param name="color">The pin's and label's color, if it isn't a segment's.</param>
        public SegmentMarker(string name, Shape shape = Shape.Whole, IBrush? color = null)
        {
            color ??= SEGMENT_COLOR;
            distance = new TextBlock
            {
                FontSize = 11,
                Foreground = Brushes.DimGray,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            StackPanel text = new();
            title = new TextBlock
            {
                Text = name,
                FontSize = 14,
                FontWeight = FontWeight.SemiBold,
                Foreground = color,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            text.Children.Add(title);
            text.Children.Add(distance);
            label = new Border
            {
                Background = LABEL_BACKGROUND,
                BorderBrush = color,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 3),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = text,
            };
            // Half a pin takes up as much room as a whole one, so its tip is still in the middle.
            Panel pin = new() { Width = PIN_WIDTH, HorizontalAlignment = HorizontalAlignment.Center };
            // The hole in the pin can be clicked too, but only on this half.
            pin.Children.Add(new Border
            {
                Background = Brushes.Transparent,
                Width = Shape.Whole == shape ? PIN_WIDTH : PIN_WIDTH / 2,
                HorizontalAlignment = Shape.LoopFinish == shape ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            });
            pin.Children.Add(new Path
            {
                Data = Geometry.Parse(Shape.LoopStart == shape ? LEFT_HALF : Shape.LoopFinish == shape ? RIGHT_HALF : PIN_SHAPE),
                Fill = color,
                Stroke = Brushes.White,
                StrokeThickness = 1.5,
                HorizontalAlignment = HorizontalAlignment.Left,
            });
            Children.Add(label);
            Children.Add(pin);
            // The map puts the middle of the bottom, the pin's tip, on the spot.
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Bottom;
            Cursor = new Cursor(StandardCursorType.Hand);
            // The halves are in two markers, and rounding each one to a pixel can put them a pixel apart.
            UseLayoutRounding = Shape.Whole == shape;
            Stack(0);
        }
    }
}
