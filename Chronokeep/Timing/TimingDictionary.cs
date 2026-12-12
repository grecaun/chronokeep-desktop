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

namespace Chronokeep.Timing
{
    public class TimingDictionary
    {
        // Dictionaries for storing information about the race.
        public readonly Dictionary<int, TimingLocation> LocationDictionary = [];
        // (DistanceId, LocationId, Occurrence)
        public readonly Dictionary<(int, int, int), Segment> SegmentDictionary = [];
        // Participants are stored based upon BIB and EVENT SPECIFIC IDENTIFIER because we use both
        public readonly Dictionary<string, Participant> ParticipantBibDictionary = [];
        public readonly Dictionary<int, Participant> ParticipantEventSpecificDictionary = [];
        // Start times. Item at 0 should always be 00:00:00.000. Key is Distance ID
        public readonly Dictionary<int, (long Seconds, int Milliseconds)> DistanceStartDict = [];
        public readonly Dictionary<int, (long Seconds, int Milliseconds)> DistanceEndDict = [];
        public readonly Dictionary<int, Distance> DistanceDictionary = [];
        public readonly Dictionary<string, Distance> DistanceNameDictionary = [];

        // Link bibs and chip reads for adding occurrence to bib based dnf entry.
        // We changed the database to allow multiple chips per bib.
        public readonly Dictionary<string, List<string>> BibToChipDictionary = [];
        public readonly Dictionary<string, string> ChipToBibDictionary = [];

        // Linked distance dictionaries
        public readonly Dictionary<string, (Distance, int)> LinkedDistanceDictionary = [];
        public readonly Dictionary<int, int> LinkedDistanceIdentifierDictionary = [];

        // HashSet for non-linked distances.
        public readonly HashSet<Distance> MainDistances = [];
        public readonly Dictionary<int, ApiObject> Apis = [];

        // Dictionaries for keeping track of Segments by distance
        public readonly Dictionary<int, List<Segment>> DistanceSegmentOrder = [];
        public readonly Dictionary<int, Segment> SegmentByIdDictionary = [];
        // Where each crossing of each reader is on the course, by distance id.
        public readonly Dictionary<int, CourseLayout> Layouts = [];
        public CourseLayout UnknownLayout = new([], Constants.Timing.EVENT_TYPE_DISTANCE, 1);
        // The distance a chip nobody has is taken to be in, when there's only one it could be.
        public int UnknownDistance = Constants.Timing.DISTANCE_DUMMYIDENTIFIER;

        /// <summary>The course layout for someone in a distance, or the one for people we can't place in a distance.</summary>
        public CourseLayout LayoutOf(Distance? distance)
            => distance != null && Layouts.TryGetValue(distance.Identifier, out CourseLayout? layout) ? layout : UnknownLayout;

        // HashSet to keep track of chips & bibs of DNS entries.
        public readonly HashSet<string> DnsChips = [];
        public readonly HashSet<string> DnsBibs = [];
        public int DnsEntryCount = 0;

        // Age groups by distance, only used when each distance has its own.
        public readonly Dictionary<int, List<AgeGroup>> AgeGroups = [];

        // How each distance is scored, by distance id, and how anyone we can't place in a distance is scored.
        public readonly Dictionary<int, int> ScoringTypes = [];
        public int UnknownScoringType = Constants.Timing.EVENT_TYPE_DISTANCE;

        /// <summary>Gets how a person is scored, from the distance they're in.</summary>
        public int ScoringTypeOf(Participant? person)
            => person != null && ScoringTypes.TryGetValue(person.EventSpecific.DistanceIdentifier, out int type) ? type : UnknownScoringType;

        /// <summary>Gets how a chip read is scored, from the distance of the bib it's for, or the bib its chip is assigned to.</summary>
        public int ScoringTypeOf(ChipRead read)
        {
            string bib = read.Bib;
            if ((bib.Length < 1 || bib == Constants.Timing.CHIPREAD_DUMMYBIB) && !ChipToBibDictionary.TryGetValue(read.ChipNumber, out bib!))
            {
                return UnknownScoringType;
            }
            return ScoringTypeOf(ParticipantBibDictionary.GetValueOrDefault(bib));
        }

        /// <summary>Gets how a result is scored, from the distance of the person it's for.</summary>
        public int ScoringTypeOf(TimeResult result)
            => ScoringTypeOf(ParticipantEventSpecificDictionary.GetValueOrDefault(result.EventSpecificId));

        /// <summary>
        /// Gets the age group to rank a person in. When each distance has its own age groups, people in a linked
        /// distance are ranked in the age groups of the distance it's linked to.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="person">The person to rank.</param>
        /// <param name="mainDistance">The distance they're being ranked in.</param>
        public int GetAgeGroupId(Event theEvent, Participant person, int mainDistance)
        {
            int output = person.EventSpecific.AgeGroupId;
            if (!theEvent.CommonAgeGroups && mainDistance != person.EventSpecific.DistanceIdentifier
                && AgeGroups.TryGetValue(mainDistance, out List<AgeGroup>? groups))
            {
                int age = person.GetAge(theEvent.Date);
                AgeGroup? group = groups.Find(x => x.StartAge <= age && age <= x.EndAge);
                if (group != null)
                {
                    output = group.GroupId;
                }
            }
            return output;
        }
    }
}

