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
/// Draws how high a course is as it's run, with every time through each loop. Pointing at it says how high and how far along that is.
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

    // Spots on the line closer together than this look the same.
    private const double LEAST_WIDTH = 0.5;

    private ElevationProfile? profile;
    private IReadOnlyList<ElevationProfile.Part> parts = [];
    private IReadOnlyList<(string Name, double Run)> marks = [];
    private bool colorLoops;
    private Func<ElevationProfile.Part, double, string> describe = (_, _) => "";
    // How many meters have been run where it's being pointed at.
    private double? pointed;

    private double RunMeters => 0 < parts.Count ? parts[^1].End : 0;

    /// <summary>Called with how far along the line is being pointed at, or null when nothing is.</summary>
    internal Action<double?>? Pointed { get; set; }

    /// <summary>What's being shown. Tests use it.</summary>
    internal ElevationProfile? Profile => profile;
    internal IReadOnlyList<ElevationProfile.Part> Parts => parts;
    internal IReadOnlyList<(string Name, double Run)> Marks => marks;

    /// <summary>
    /// Changes what's shown.
    /// </summary>
    /// <param name="heights">The heights, or null to show nothing.</param>
    /// <param name="run">The parts of the course in the order they're run.</param>
    /// <param name="showLoops">Whether to draw loops in their own color.</param>
    /// <param name="segments">The segments to mark, and how many meters have been run at them.</param>
    /// <param name="about">Says what's at a spot along the line in one of the parts.</param>
    internal void Show(ElevationProfile? heights, IReadOnlyList<ElevationProfile.Part> run, bool showLoops, IReadOnlyList<(string Name, double Run)> segments, Func<ElevationProfile.Part, double, string> about)
    {
        profile = heights;
        parts = run;
        colorLoops = showLoops;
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
            Point(Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1) * RunMeters);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Point(null);
    }

    private void Point(double? run)
    {
        if (pointed != run)
        {
            pointed = run;
            Pointed?.Invoke(null == run ? null : Spot(run.Value)?.Along);
            InvalidateVisual();
        }
    }

    // The part of the course being run after some meters, and how far along the line that is.
    private (ElevationProfile.Part Part, double Along)? Spot(double run)
    {
        ElevationProfile.Part? part = parts.FirstOrDefault(x => run <= x.End) ?? parts.LastOrDefault();
        return null == part ? null : (part, Math.Min(part.To, part.From + run - part.Start));
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        // Pointing only works where something's drawn.
        context.FillRectangle(Brushes.Transparent, new Rect(0, 0, width, height));
        if (null == profile || 0 >= width || TOP + BOTTOM >= height || 0 >= RunMeters)
        {
            return;
        }
        IBrush text = TextElement.GetForeground(this) ?? Brushes.Gray;
        double low = profile.Heights.Min(), high = profile.Heights.Max();
        double range = Math.Max(LEAST_RANGE_METERS, high - low);
        low -= (range - (high - low)) / 2;

        foreach (ElevationProfile.Part part in parts)
        {
            List<Point> line = [new Point(X(part.Start), Y(profile.At(part.From)))];
            for (int i = (int)(part.From / profile.Spacing) + 1; i < profile.Heights.Length && i * profile.Spacing < part.To; i++)
            {
                double x = X(part.Start + i * profile.Spacing - part.From);
                if (LEAST_WIDTH <= x - line[^1].X)
                {
                    line.Add(new Point(x, Y(profile.Heights[i])));
                }
            }
            line.Add(new Point(X(part.End), Y(profile.At(part.To))));
            IBrush color = colorLoops && null != part.Around ? CourseWindow.LOOP_COLOR : CourseWindow.COURSE_COLOR;
            Fill(context, line, color);
            context.DrawGeometry(null, new Pen(color, 1.5, lineJoin: PenLineJoin.Round), new PolylineGeometry(line, false));
        }

        // Names that would run into the one before are left out. Pointing at the line still says where it is.
        double free = 0;
        foreach ((string name, double run) in marks.OrderBy(x => x.Run))
        {
            double x = X(run);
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

        if (null != pointed && Spot(pointed.Value) is (ElevationProfile.Part at, double along))
        {
            double x = X(pointed.Value), y = Y(profile.At(along));
            context.DrawLine(new Pen(text, 1), new Point(x, TOP), new Point(x, height));
            context.DrawEllipse(Brushes.White, new Pen(CourseWindow.COURSE_COLOR, 2), new Point(x, y), 4, 4);
            FormattedText label = Label(describe(at, along), text);
            // On whichever side has room for it.
            double left = x + GAP * 2 + label.Width > width ? x - GAP * 2 - label.Width : x + GAP * 2;
            context.DrawText(label, new Point(Math.Max(0, left), height - BOTTOM - label.Height));
        }

        double X(double run) => run / RunMeters * width;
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
