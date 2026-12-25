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

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;

namespace Chronokeep.UI.Util
{
    /// <summary>
    /// How every tooltip in the program shows: after a wait, above or below its control, and never in the way of a click.
    /// </summary>
    internal static class Tooltips
    {
        // On anything wider than this, like a row in a list, the tooltip lines up with the mouse instead of the middle.
        private const double WIDE = 400;

        // Tooltips always wait, even when the mouse comes straight from a control whose tooltip was open.
        private const int ALWAYS_WAIT = -1;

        // Where the mouse last was on a control with a tooltip, from the control's left edge.
        private static double mouseX;
        // The control whose tooltip opened last. Only one is open at a time.
        private static Control? open;
        private static bool isSetUp;

        /// <summary>Sets up every tooltip added from now on. Doing it again changes nothing.</summary>
        internal static void SetUp()
        {
            if (isSetUp) return;
            isSetUp = true;
            ToolTip.TipProperty.Changed.AddClassHandler<Control>((control, _) => Prepare(control));
            ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>((control, _) => open = control);
            InputElement.PointerEnteredEvent.AddClassHandler<ToolTip>((_, _) => CloseOpen());
        }

        private static void Prepare(Control control)
        {
            // Tips change as rows are used again, so take away what the last one added.
            control.PointerMoved -= RememberMouse;
            if (ToolTip.GetTip(control) == null) return;
            control.PointerMoved += RememberMouse;
            ToolTip.SetBetweenShowDelay(control, ALWAYS_WAIT);
            ToolTip.SetPlacement(control, PlacementMode.Custom);
            ToolTip.SetCustomPopupPlacementCallback(control, Place);
        }

        private static void RememberMouse(object? sender, PointerEventArgs e) => mouseX = e.GetPosition((Visual)sender!).X;

        /// <summary>Puts a tooltip just below its control, or just above when there's no room below.</summary>
        private static void Place(CustomPopupPlacement placement)
        {
            placement.Anchor = PopupAnchor.Bottom;
            placement.Gravity = PopupGravity.Bottom;
            placement.ConstraintAdjustment = PopupPositionerConstraintAdjustment.FlipY | PopupPositionerConstraintAdjustment.SlideX;
            placement.Offset = default;
            if (placement.AnchorRectangle.Width > WIDE)
            {
                placement.AnchorRectangle = placement.AnchorRectangle.WithX(placement.AnchorRectangle.X + mouseX).WithWidth(1);
            }
        }

        /// <summary>
        /// Closes the open tooltip once the mouse is on it. It would stay open otherwise, and take a click meant for what's
        /// under it.
        /// </summary>
        private static void CloseOpen()
        {
            if (open != null) ToolTip.SetIsOpen(open, false);
        }
    }
}
