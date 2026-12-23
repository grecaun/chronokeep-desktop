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
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Chronokeep.Maps;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Chronokeep.UI.Courses;

/// <summary>
/// Draws how high a course is along it. Pointing at it says how high and how far along that is.
/// </summary>
internal class ElevationChart : Control
{
    // A flat course isn't stretched to look like it has mountains.
    private const double LEAST_RANGE_METERS = 30;
    private const double LABEL_SIZE = 11;
    // Room over the line for the segments' names, and under it.
    private const double TOP = 16;
    private const double BOTTOM = 4;
    private const double GAP = 4;

    private ElevationProfile? profile;
    private IReadOnlyList<ElevationProfile.Loop> loops = [];
    private IReadOnlyList<(string Name, double Along)> marks = [];
    private Func<double, string> describe = _ => "";
    private double? pointed;

    /// <summary>Called with how far along the line is being pointed at, or null when nothing is.</summary>
    internal Action<double?>? Pointed { get; set; }

    /// <summary>What's being shown. Tests use it.</summary>
    internal ElevationProfile? Profile => profile;
    internal IReadOnlyList<(string Name, double Along)> Marks => marks;

    /// <summary>
    /// Changes what's shown.
    /// </summary>
    /// <param name="heights">The heights, or null to show nothing.</param>
    /// <param name="repeated">The parts to draw as loops.</param>
    /// <param name="segments">The segments to mark, and how far along the line they are.</param>
    /// <param name="about">Says what's at a spot along the line.</param>
    internal void Show(ElevationProfile? heights, IReadOnlyList<ElevationProfile.Loop> repeated, IReadOnlyList<(string Name, double Along)> segments, Func<double, string> about)
    {
        profile = heights;
        loops = repeated;
        marks = segments;
        describe = about;
        if (null == profile)
        {
            Point(null);
        }
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (null != profile && 0 < Bounds.Width)
        {
            Point(Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1) * profile.LengthMeters);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Point(null);
    }

    private void Point(double? along)
    {
        if (pointed != along)
        {
            pointed = along;
            Pointed?.Invoke(along);
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        // Pointing only works where something's drawn.
        context.FillRectangle(Brushes.Transparent, new Rect(0, 0, width, height));
        if (null == profile || 0 >= width || TOP + BOTTOM >= height || 0 >= profile.LengthMeters)
        {
            return;
        }
        IBrush text = TextElement.GetForeground(this) ?? Brushes.Gray;
        double low = profile.Heights.Min(), high = profile.Heights.Max();
        double range = Math.Max(LEAST_RANGE_METERS, high - low);
        low -= (range - (high - low)) / 2;

        List<Point> line = [];
        for (int i = 0; i < profile.Heights.Length; i++)
        {
            line.Add(new Point(X(i * profile.Spacing), Y(profile.Heights[i])));
        }
        Fill(context, line, CourseWindow.COURSE_COLOR);
        context.DrawGeometry(null, new Pen(CourseWindow.COURSE_COLOR, 1.5, lineJoin: PenLineJoin.Round), new PolylineGeometry(line, false));
        foreach (ElevationProfile.Loop loop in loops)
        {
            List<Point> part = [new Point(X(loop.Start), Y(profile.At(loop.Start)))];
            part.AddRange(line.Where(x => x.X > X(loop.Start) && x.X < X(loop.End)));
            part.Add(new Point(X(loop.End), Y(profile.At(loop.End))));
            Fill(context, part, CourseWindow.LOOP_COLOR);
            context.DrawGeometry(null, new Pen(CourseWindow.LOOP_COLOR, 2, lineJoin: PenLineJoin.Round), new PolylineGeometry(part, false));
        }

        // Names that would run into the one before are left out. Pointing at the line still says where it is.
        double free = 0;
        foreach ((string name, double along) in marks.OrderBy(x => x.Along))
        {
            double x = X(along);
            using (context.PushOpacity(0.6))
            {
                context.DrawLine(new Pen(text, 1, new DashStyle([3, 2], 0)), new Point(x, TOP), new Point(x, height));
            }
            FormattedText label = Label(name, text);
            double left = Math.Clamp(x - label.Width / 2, 0, Math.Max(0, width - label.Width));
            if (left >= free)
            {
                context.DrawText(label, new Point(left, 0));
                free = left + label.Width + GAP;
            }
        }

        if (null != pointed)
        {
            double x = X(pointed.Value), y = Y(profile.At(pointed.Value));
            context.DrawLine(new Pen(text, 1), new Point(x, TOP), new Point(x, height));
            context.DrawEllipse(Brushes.White, new Pen(CourseWindow.COURSE_COLOR, 2), new Point(x, y), 4, 4);
            FormattedText label = Label(describe(pointed.Value), text);
            // On whichever side has room for it.
            double left = x + GAP * 2 + label.Width > width ? x - GAP * 2 - label.Width : x + GAP * 2;
            context.DrawText(label, new Point(Math.Max(0, left), height - BOTTOM - label.Height));
        }

        double X(double along) => along / profile.LengthMeters * width;
        double Y(double meters) => height - BOTTOM - (meters - low) / range * (height - TOP - BOTTOM);
    }

    // Colors in under a part of the line.
    private void Fill(DrawingContext context, List<Point> line, IBrush color)
    {
        List<Point> area = [.. line, new Point(line[^1].X, Bounds.Height), new Point(line[0].X, Bounds.Height)];
        using (context.PushOpacity(0.2))
        {
            context.DrawGeometry(color, null, new PolylineGeometry(area, true));
        }
    }

    private static FormattedText Label(string text, IBrush color)
    {
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, LABEL_SIZE, color);
    }
}
