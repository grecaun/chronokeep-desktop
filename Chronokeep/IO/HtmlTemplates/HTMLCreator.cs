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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace Chronokeep.IO.HtmlTemplates
{
    public partial class HtmlPrintableTemplate
    {
        private readonly TimeResult result;
        private readonly int numOverall, numGender, numAgeGroup;
        private readonly string GenderStr, AgeGroupStr, pace, paceStr, distanceValueStr;
        private readonly double distanceValue;

        public static int TopMargin = 0;
        public static int LeftMargin = 0;
        public static double Scale = 1.0;

        public HtmlPrintableTemplate(
            TimeResult result,
            int numOverall,
            int numGender,
            int numAgeGroup,
            Distance? distance,
            int laps = 1)
        {
            this.result = result;
            this.numOverall = numOverall;
            this.numGender = numGender;
            this.numAgeGroup = numAgeGroup;
            GenderStr = result.Gender == "Man" ? "Men" : result.Gender == "Woman" ? "Women" : result.Gender == "Not Specified" || result.Gender.Equals("ns", StringComparison.OrdinalIgnoreCase) ? "" : result.Gender;
            AgeGroupStr = $"{GenderStr} {result.PrettyAgeGroupName()}".Trim();
            // The distance is the length of one lap in events with laps.
            distanceValue = Math.Round((distance?.DistanceValue ?? 0.0) * laps, 3);
            distanceValueStr = distance?.DistanceUnit switch
            {
                Constants.Distances.KILOMETERS => "kilometers",
                Constants.Distances.METERS => "meters",
                Constants.Distances.MILES => "miles",
                Constants.Distances.YARDS => "yards",
                Constants.Distances.FEET => "feet",
                _ => "??",
            };
            // Without a distance value there's no pace to show (dividing by 0 used to print a made-up one).
            pace = distanceValue > 0 ? Constants.Timing.SecondsToMinuteTime((long)(result.ChipSeconds / distanceValue)) : "";
            paceStr = distanceValue <= 0 ? "" : distance?.DistanceUnit switch
            {
                Constants.Distances.KILOMETERS => "min/km",
                Constants.Distances.METERS => "min/meter",
                Constants.Distances.MILES => "min/mile",
                Constants.Distances.YARDS => "min/yard",
                Constants.Distances.FEET => "min/foot",
                _ => "min/??",
            };

        }

        private static string ScaledTextOne()
        {
            // CSS always uses a period for decimals, whatever the computer uses.
            return (Scale * 2).ToString("F1", CultureInfo.InvariantCulture);
        }

        private static string ScaledTextTwo()
        {
            return Scale.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static int ScaledImageHeight()
        {
            return (int)(Scale * 100);
        }

        private static int ScaledColumnWidth()
        {
            return (int)(Scale * 125);
        }

        private static int ScaledDividerWidth()
        {
            return (int)(Scale * 35);
        }

        private static int ScaledTotalWidth()
        {
            return (int)(Scale * 500);
        }
    }

    public partial class HtmlResultsTemplate
    {
        private readonly Event theEvent;
        private readonly Dictionary<string, List<TimeResult>> distanceResults = [];
        private readonly bool linkPart;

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
            resultList.Sort(TimeResult.CompareByDistancePlace);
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
            if (finish != null)
            {
                // The finish is shown above the table. In a race of laps it's the latest lap, which is listed with the others.
                bool laps = Constants.Timing.EVENT_TYPE_DISTANCE != finish.ScoringType;
                resultList.RemoveAll(r =>
                    (!laps && r.Occurrence == finish.Occurrence && r.LocationId == Constants.Timing.LOCATION_FINISH)
                    || (r.SegmentId == Constants.Timing.SEGMENT_START)
                    );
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

    public partial class HtmlCertificateEmailTemplate
    {
        private readonly string eventName;
        private readonly string distanceName;
        private readonly string participantName;
        private readonly string time;
        private readonly string resultsLink;
        private readonly string unsubscribe;

        public HtmlCertificateEmailTemplate(
            Event theEvent,
            TimeResult result,
            string email,
            bool singleDist,
            ApiObject? api)
        {
            eventName = $"{theEvent.Year} {theEvent.Name}";
            distanceName = "";
            if (!singleDist)
            {
                distanceName = $" {result.DistanceName}";
            }
            participantName = result.First;
            time = result.ChipTimeNoMilliseconds;
            resultsLink = "";
            string[] eventIds = theEvent.ApiEventId.Split(',');
            if (api is { WebUrl.Length: > 1 })
            {
                if (eventIds.Length == 2 && result.Bib.Length > 0)
                {
                    // The runner's own page on the website, which shows a certificate to everyone it has one for.
                    bool certificate = !result.Anonymous
                        && theEvent.ResultScoringType(result) == Constants.Timing.EVENT_TYPE_DISTANCE;
                    resultsLink = $"<p><a href=\"{api.WebUrl}results/{eventIds[0]}/{eventIds[1]}/{Uri.EscapeDataString(result.Bib)}\">"
                        + $"{(certificate ? "See your results and certificate" : "See your results")}</a></p>";
                }
                else
                {
                    string eventPage = eventIds.Length == 2 ? $"results/{eventIds[0]}/{eventIds[1]}" : "";
                    resultsLink = $"<p><a href=\"{api.WebUrl}{eventPage}\">Click here for more results.</a></p>";
                }
            }
            // People type their own email when they sign up, so it's encoded to keep it in the link and out of the page.
            // The website decodes it.
            unsubscribe = $"<br>If you don't want to receive these emails <a href=\"https://www.chronokeep.com/unsubscribe/{Uri.EscapeDataString(email)}\">click here</a>.";
        }
    }
}

