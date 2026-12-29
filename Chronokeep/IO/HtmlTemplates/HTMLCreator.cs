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
using Chronokeep.Objects;
using DocumentFormat.OpenXml.Wordprocessing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Chronokeep.IO.HtmlTemplates
{
    public partial class HtmlResultsTemplate
    {
        private readonly Event theEvent;
        private readonly Dictionary<string, List<TimeResult>> distanceResults = [];
        private readonly bool linkPart;

        // The page is saved as one file, so its styles are in it.
        private static string Styles => $"{Style("bootstrap.min.css")}\n{Style("style.min.css")}";

        private static string Style(string fileName)
        {
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Chronokeep.IO.HtmlTemplates.css.{fileName}")!;
            using StreamReader reader = new(stream);
            return reader.ReadToEnd();
        }

        // The same wording as the results website, with this page's names for the times.
        private string RankedByNote => theEvent.RankedBy switch
        {
            RankingType.Chip => "*Results are ranked based upon the Chip Time and not the Time.",
            RankingType.Mixed => "*Top 3 results are ranked by Time, all other results ranked by Chip Time.",
            _ => "*Results are ranked based upon the Time and not the Chip Time.",
        };

        public HtmlResultsTemplate(
            Event theEvent,
            List<TimeResult> resultList,
            bool linkPart = false)
        {
            this.theEvent = theEvent;
            resultList.Sort(TimeResult.CompareFinishesByPlace);
            foreach (TimeResult result in resultList)
            {
                if (!distanceResults.TryGetValue(result.DistanceName, out List<TimeResult>? distResList))
                {
                    distResList = [];
                    distanceResults[result.DistanceName] = distResList;
                }

                distResList.Add(result);
            }
            this.linkPart = linkPart;
        }
    }
    public partial class HtmlParticipantTemplate
    {
        private readonly Event theEvent;
        private readonly List<TimeResult> resultList;
        private readonly TimeResult? finish;
        private readonly TimeResult? start;
        // Who the page is about.
        private readonly string name = "Unknown";
        private readonly string gender = "";
        private readonly string age = "";
        private readonly string distanceName = "";
        private readonly string bib = "";
        private readonly string rankingGender = "";

        // Their gender and age, leaving out whichever isn't known.
        private string GenderAndAge => string.Join(" - ", new[] { gender == "Not Specified" ? "" : gender, age }.Where(x => x.Length > 0));

        // Whose course to show, or blank when their distance doesn't have one.
        private readonly string courseBib;
        // Paces to show with their times, each with what it's for and the same pace in the other unit.
        private readonly List<(string Title, string Pace, string Other)> paces = [];
        // The pace of each lap of a time based race.
        private readonly Dictionary<TimeResult, string> lapPaces = new(ReferenceEqualityComparer.Instance);

        public HtmlParticipantTemplate(
            Event theEvent,
            List<TimeResult> rList,
            string courseBib = "",
            Participant? runner = null,
            Distance? distance = null)
        {
            this.courseBib = courseBib;
            this.theEvent = theEvent;
            // Work on a copy: the caller's list is reused (the web server caches it per bib),
            // and this constructor sorts and removes items.
            resultList = [.. rList];
            resultList.Sort(TimeResult.CompareBySystemTime);
            foreach (TimeResult result in resultList)
            {
                if (result.LocationId == Constants.Timing.LOCATION_FINISH)
                {
                    if (finish == null || finish.Occurrence < result.Occurrence)
                    {
                        finish = result;
                    }
                }
                if (result.SegmentId == Constants.Timing.SEGMENT_START)
                {
                    start = result;
                }
            }
            // Someone who hasn't finished is known from the last place they were read, or from signing up if they haven't been.
            TimeResult? person = finish ?? resultList.LastOrDefault();
            if (person != null)
            {
                name = person.PrettyParticipantName;
                gender = person.Gender;
                age = person.AgeStr(theEvent.Date);
                distanceName = person.DistanceName;
                bib = person.Bib;
            }
            else if (runner != null)
            {
                name = runner.Anonymous ? $"Bib {runner.Bib}" : $"{runner.FirstName} {runner.LastName}".Trim();
                gender = runner.Gender;
                age = runner.Age(theEvent.Date);
                distanceName = runner.Distance;
                bib = runner.Bib;
            }
            FindPaces(distance);
            // The start is shown above the table.
            resultList.RemoveAll(r => r.SegmentId == Constants.Timing.SEGMENT_START);
            if (finish != null)
            {
                // The finish is shown above the table. In a race of laps it's the latest lap, which is listed with the others.
                // Someone who hasn't finished can have a split there instead, which is only in the table.
                bool laps = Constants.Timing.EVENT_TYPE_DISTANCE != finish.ScoringType;
                resultList.RemoveAll(r => !laps && finish.Finish && r.Occurrence == finish.Occurrence && r.LocationId == Constants.Timing.LOCATION_FINISH);
                rankingGender = finish.Gender.ToUpper();
                rankingGender = rankingGender switch
                {
                    "WOMAN" => "Women",
                    "MAN" => "Men",
                    _ => finish.Gender
                };
            }
            Log.D("IO.HtmlTemplates.HtmlParticipantTemplate", "Template created.");
        }

        // Works out the paces to show. The website shows the same ones, so change both together.
        private void FindPaces(Distance? distance)
        {
            // Hours of a backyard ultra include waiting for the next one, and someone who dropped out has no pace.
            if (resultList.Exists(r => r.IsDnf() || r.IsDns() || Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == r.ScoringType))
            {
                return;
            }
            bool metric = distance?.DistanceUnit is Constants.Distances.KILOMETERS or Constants.Distances.METERS;
            int unit = metric ? Constants.Distances.KILOMETERS : Constants.Distances.MILES;
            int otherUnit = metric ? Constants.Distances.MILES : Constants.Distances.KILOMETERS;
            void Add(string title, double seconds, double meters)
            {
                string pace = Constants.Timing.Pace(seconds, meters, unit);
                if (pace.Length > 0)
                {
                    paces.Add((title, pace, Constants.Timing.Pace(seconds, meters, otherUnit)));
                }
            }
            static double Seconds(TimeResult result) => result.ChipSeconds + (result.ChipMilliseconds / 1000.0);
            if (finish is { Finish: true })
            {
                bool laps = Constants.Timing.EVENT_TYPE_TIME == finish.ScoringType;
                Add(laps ? "Overall Pace" : "Pace", finish.ChipSeconds, finish.MetersCompleted);
                if (laps)
                {
                    double seconds = 0, meters = 0;
                    foreach (TimeResult lap in resultList.Where(r => r.Finish).OrderBy(r => r.Occurrence))
                    {
                        string pace = Constants.Timing.Pace(Seconds(lap) - seconds, lap.MetersCompleted - meters, unit);
                        if (pace.Length > 0)
                        {
                            lapPaces[lap] = pace;
                        }
                        seconds = Seconds(lap);
                        meters = lap.MetersCompleted;
                    }
                }
                return;
            }
            // They're still running, so it's from the last place they were read that has a distance.
            TimeResult? latest = resultList.FindLast(r => r.MetersCompleted > 0);
            if (latest == null)
            {
                return;
            }
            TimeResult? before = resultList.FindLast(r => r.MetersCompleted > 0 && r.MetersCompleted < latest.MetersCompleted);
            if (before != null)
            {
                Add("Current Pace", latest.ChipSeconds - before.ChipSeconds, latest.MetersCompleted - before.MetersCompleted);
            }
            Add("Overall Pace", latest.ChipSeconds, latest.MetersCompleted);
        }
    }
}
