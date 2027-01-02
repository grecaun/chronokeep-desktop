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
using Chronokeep.Interfaces.UI;
using System;
using System.Collections.Generic;

namespace Chronokeep.Agents.Changes
{
    /// <summary>A change that's been checked and is ready to be made.</summary>
    /// <param name="Summary">What it changes, with the old and new values. This goes in the log and back to the agent.</param>
    /// <param name="Save">Makes it, and returns anything else worth saying, or "".</param>
    internal sealed record Change(string Summary, Func<string> Save)
    {
        /// <summary>What it touches, which can't be changed while a page or window that saves the same thing is open.</summary>
        internal List<(HeldEdit Edit, int Id)> Touches { get; init; } = [];
        /// <summary>Whether results have to be worked out again.</summary>
        internal bool Rescore { get; init; } = true;
        /// <summary>Whether the distances on registration apps are different now.</summary>
        internal bool DistancesChanged { get; init; }
    }
}
