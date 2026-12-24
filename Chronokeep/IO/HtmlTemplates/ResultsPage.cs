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
using Chronokeep.Database;
using Chronokeep.Objects;
using System.Collections.Generic;
using System.Linq;

namespace Chronokeep.IO.HtmlTemplates
{
    /// <summary>
    /// Makes the results page that Create HTML saves.
    /// </summary>
    internal static class ResultsPage
    {
        /// <summary>The event's finish results as a standalone web page, as Create HTML saves it.</summary>
        internal static string Html(IdbInterface database, Event theEvent) =>
            new HtmlResultsTemplate(theEvent, GetResults(theEvent, database.GetFinishTimes(theEvent.Identifier))).TransformText();

        // People removed from the event aren't shown, and events with laps only show the last one of each person.
        private static List<TimeResult> GetResults(Event theEvent, List<TimeResult> finishTimes)
        {
            List<TimeResult> output = [.. finishTimes.Where(x => !x.Removed)];
            if (Constants.Timing.EVENT_TYPE_DISTANCE != theEvent.EventType)
            {
                // In a mixed event only the people in distances with laps are cut down to their last one.
                output = [.. output.Where(x => Constants.Timing.EVENT_TYPE_DISTANCE == x.ScoringType),
                    .. output
                    .Where(x => Constants.Timing.EVENT_TYPE_DISTANCE != x.ScoringType)
                    .GroupBy(x => (x.EventSpecificId, x.UnknownId))
                    .Select(x => x.MaxBy(y => y.Occurrence)!)];
            }
            return output;
        }
    }
}
