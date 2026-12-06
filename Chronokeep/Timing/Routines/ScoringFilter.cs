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

using Chronokeep.Objects;
using System.Collections.Generic;

namespace Chronokeep.Timing.Routines
{
    /// <summary>
    /// A mixed event scores each distance its own way, so each scoring routine only gets the reads and results of the
    /// people it scores. Anyone we can't place in a distance is scored as distance based. Other events score everything
    /// the same way, so nothing is left out.
    /// </summary>
    internal static class ScoringFilter
    {
        /// <summary>Gets how a chip read is scored.</summary>
        public static int TypeOf(Event theEvent, TimingDictionary dictionary, ChipRead read)
            => theEvent.IsMixed ? dictionary.ScoringTypeOf(read) : theEvent.EventType;

        /// <summary>Gets how a result is scored.</summary>
        public static int TypeOf(Event theEvent, TimingDictionary dictionary, TimeResult result)
            => theEvent.IsMixed ? dictionary.ScoringTypeOf(result) : theEvent.EventType;

        public static List<ChipRead> Only(Event theEvent, TimingDictionary dictionary, List<ChipRead> reads, int scoringType)
            => theEvent.IsMixed ? reads.FindAll(read => dictionary.ScoringTypeOf(read) == scoringType) : reads;

        public static List<TimeResult> Only(Event theEvent, TimingDictionary dictionary, List<TimeResult> results, int scoringType)
            => theEvent.IsMixed ? results.FindAll(result => dictionary.ScoringTypeOf(result) == scoringType) : results;
    }
}
