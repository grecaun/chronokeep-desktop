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

using Chronokeep.Helpers;
using System;
using System.Text.Json.Serialization;

namespace Chronokeep.Objects.ChronokeepAPI
{
    public class ApiResult
    {
        // The local time at the race, with how far it is from UTC. This is what clocks there showed, even if they changed during it.
        private static string TimeAtRace(DateTime utc, Event theEvent) =>
            new DateTimeOffset(utc).ToOffset(TimeZones.Find(theEvent.TimeZone).GetUtcOffset(utc)).ToString("o");

        /// <param name="start">When the clock time of the result's distance is counted from, in the race's local time.</param>
        public ApiResult(Event theEvent, TimeResult result, DateTime start, string uniquePad)
        {
            PersonId = $"{result.EventSpecificId}-{uniquePad}";
            Bib = result.Bib;
            First = result.Anonymous ? "" : result.First;
            Last = result.Anonymous ? "" : result.Last;
            Age = result.Age(theEvent.Date);
            Gender = result.Gender;
            AgeGroup = result.PrettyAgeGroupName();
            Distance = result.DistanceName;
            ChipSeconds = (int)result.ChipSeconds;
            ChipMilliseconds = result.ChipMilliseconds;
            Segment = result.SegmentName;
            Location = result.LocationName;
            Occurrence = result.Occurrence;
            Ranking = result.Place;
            AgeRanking = result.AgePlace;
            GenderRanking = result.GenderPlace;
            Finish = result.SegmentId == Constants.Timing.SEGMENT_FINISH;
            Type = result.Type;
            Anonymous = result.Anonymous;
            LocalTime = TimeAtRace(RaceClock.ToUtc(start, theEvent).AddSeconds(result.Seconds).AddMilliseconds(result.Milliseconds), theEvent);
            Division = result.Division;
            DivisionRanking = result.DivisionPlace;
            DistanceType = Event.ApiType(theEvent.ResultScoringType(result));
            // With Display Placements off places aren't shown anywhere, so they aren't sent to the website either.
            if (!theEvent.DisplayPlacements)
            {
                Ranking = 0;
                AgeRanking = 0;
                GenderRanking = 0;
                DivisionRanking = 0;
            }
            if (result.Status == Constants.Timing.TIMERESULT_STATUS_DNF)
            {
                Type = Constants.Timing.API_TYPE_DNF;
                Seconds = 0;
                Milliseconds = 0;
            }
            else if (result.Status == Constants.Timing.TIMERESULT_STATUS_DNS)
            {
                Type = Constants.Timing.API_TYPE_DNS;
                Seconds = 0;
                Milliseconds = 0;
            }
            else
            {
                string[] split1 = result.Time.Split('.');
                string[] split2 = split1[0].Split(':');
                Log.D("Objects.API.APIResult", $"Time is {result.Time} - Split1 {split1[0]} - Split2 length {split2.Length}");
                Seconds = split2.Length switch
                {
                    3 =>
                        // HOURS : MINUTES : SECONDS -- Seconds * 1 + Minutes * 60 + Hours * 60 * 60
                        Convert.ToInt32(split2[2]) + Convert.ToInt32(split2[1]) * 60 +
                        Convert.ToInt32(split2[0]) * 60 * 60,
                    2 =>
                        // MINUTES : SECONDS -- Seconds * 1 + Minutes * 60
                        Convert.ToInt32(split2[1]) + Convert.ToInt32(split2[0]) * 60,
                    1 =>
                        // SECONDS
                        Convert.ToInt32(split2[0]),
                    _ => 0
                };
                Milliseconds = split1.Length == 2 ? Convert.ToInt32(split1[1]) : 0;
            }
        }

        /// <summary>
        /// Gets the DNF to upload for someone marked finished in a time based race, which tells the website they aren't
        /// running anymore. It's never shown, so it has its own location to not replace any of their laps.
        /// </summary>
        /// <param name="theEvent">The event.</param>
        /// <param name="result">Any of their results.</param>
        /// <param name="start">When their distance started.</param>
        /// <param name="uniquePad">What keeps people from other computers apart.</param>
        /// <returns>The DNF.</returns>
        public static ApiResult Finished(Event theEvent, TimeResult result, DateTime start, string uniquePad)
        {
            ApiResult output = new(theEvent, result, start, uniquePad)
            {
                Type = Constants.Timing.API_TYPE_DNF,
                Segment = "DNF",
                Location = "DNF",
                Occurrence = 0,
                Finish = false,
                Seconds = 0,
                Milliseconds = 0,
                ChipSeconds = 0,
                ChipMilliseconds = 0,
                Ranking = 0,
                AgeRanking = 0,
                GenderRanking = 0,
                DivisionRanking = 0,
            };
            return output;
        }

        [JsonPropertyName("person_id")]
        public string PersonId { get; set; }
        [JsonPropertyName("bib")]
        public string Bib { get; set; }
        [JsonPropertyName("first")]
        public string First { get; set; }
        [JsonPropertyName("last")]
        public string Last { get; set; }
        [JsonPropertyName("age")]
        public int Age { get; set; }
        [JsonPropertyName("gender")]
        public string Gender { get; set; }
        [JsonPropertyName("age_group")]
        public string AgeGroup { get; set; }
        [JsonPropertyName("distance")]
        public string Distance { get; set; }
        [JsonPropertyName("seconds")]
        public int Seconds { get; set; }
        [JsonPropertyName("milliseconds")]
        public int Milliseconds { get; set; }
        [JsonPropertyName("chip_seconds")]
        public int ChipSeconds { get; set; }
        [JsonPropertyName("chip_milliseconds")]
        public int ChipMilliseconds { get; set; }
        [JsonPropertyName("segment")]
        public string Segment { get; set; }
        [JsonPropertyName("location")]
        public string Location { get; set; }
        [JsonPropertyName("occurence")]
        public int Occurrence { get; set; }
        [JsonPropertyName("ranking")]
        public int Ranking { get; set; }
        [JsonPropertyName("age_ranking")]
        public int AgeRanking { get; set; }
        [JsonPropertyName("gender_ranking")]
        public int GenderRanking { get; set; }
        [JsonPropertyName("finish")]
        public bool Finish { get; set; }
        [JsonPropertyName("type")]
        public int Type { get; set; }
        [JsonPropertyName("anonymous")]
        public bool Anonymous { get; set; }
        [JsonPropertyName("local_time")]
        public string LocalTime { get; set; }
        [JsonPropertyName("division")]
        public string Division { get; set; }
        [JsonPropertyName("division_ranking")]
        public int DivisionRanking { get; set; }
        /// <summary>How the result's distance is scored, so a mixed event shows each distance its own way.</summary>
        [JsonPropertyName("distance_type")]
        public string DistanceType { get; set; } = "";
    }
}

