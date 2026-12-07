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

namespace Chronokeep.UI.Parts;

public partial class SegmentHeaderPart : UserControl
{
    /// <param name="scoringType">How the distance the segments are for is scored.</param>
    public SegmentHeaderPart(int scoringType)
    {
        InitializeComponent();
        // In a time based race the occurrence is the crossing in a lap, and in a backyard ultra the crossing in the hour.
        if (Constants.Timing.EVENT_TYPE_DISTANCE == scoringType) return;
        ToolTip.SetTip(Occurrence, Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == scoringType ? "Which crossing of the reader in an hour it is." : "Which crossing of the reader in a lap it is.");
    }
}
