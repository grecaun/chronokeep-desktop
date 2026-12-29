using Avalonia.Headless.XUnit;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.Objects;
using System;
using System.Linq;
using Xunit;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>What a runner's page lists before they finish, and the page Create HTML saves.</summary>
    public class RunnerPageTests : SavingTestBase
    {
        // A two lap course: lap 1 is a segment on the finish's first crossing, and the finish is its second.
        private (Participant Person, int Lap) TwoLaps()
        {
            Seed();
            Dist.FinishOccurrence = 2;
            Db.UpdateDistance(Dist);
            Segment lap = new(Ev.Identifier, Dist.Identifier, TC.LOCATION_FINISH, 1, 0, 2.5, Constants.Distances.KILOMETERS, "Lap One", "", "");
            Db.AddSegment(lap);
            return (AddParticipant(Ev.Identifier, Dist, "7", first: "Pat"), Db.GetSegments(Ev.Identifier).Single().Identifier);
        }

        private string Page(string bib) =>
            new HtmlParticipantTemplate(Db.GetCurrentEvent()!, Db.GetTimingResults(Ev.Identifier).FindAll(r => r.Bib == bib)).TransformText();

        [AvaloniaFact]
        public void Lap_split_shows_before_they_finish()
        {
            (Participant p, int lap) = TwoLaps();
            AddResult(p, 1, 900, segment: lap);
            string page = Page("7");
            Assert.Contains("Lap One", page);
            Assert.Contains("0:15:00", page);
        }

        [AvaloniaFact]
        public void Lap_split_shows_for_someone_who_dropped_out_somewhere_else()
        {
            (Participant p, int lap) = TwoLaps();
            AddResult(p, 1, 900, segment: lap);
            Db.AddTimingLocation(new TimingLocation(-1, Ev.Identifier, "Aid", 1, 10));
            int aid = Db.GetTimingLocations(Ev.Identifier).Single().Identifier;
            Db.AddTimingResults([new TimeResult(Ev.Identifier, TC.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier, aid, TC.SEGMENT_FINISH, 2, 0, 0,
                TimeResult.BibToIdentifier("7"), 0, 0, DateTime.Now, "7", TC.TIMERESULT_STATUS_DNF, "")]);
            string page = Page("7");
            Assert.Contains("DNF", page);
            Assert.Contains("Lap One", page);
        }

        [AvaloniaFact]
        public void Lap_split_shows_after_they_finish()
        {
            (Participant p, int lap) = TwoLaps();
            AddResult(p, 1, 900, segment: lap);
            AddResult(p, 2, 1900);
            Assert.Contains("Lap One", Page("7"));
        }

        [AvaloniaFact]
        public void Start_at_its_own_location_isnt_in_the_table()
        {
            (Participant p, _) = TwoLaps();
            Db.AddTimingResults([new TimeResult(Ev.Identifier, TC.TIMERESULT_DUMMYREAD, p.EventSpecific.Identifier, TC.LOCATION_START, TC.SEGMENT_START, 0, 5, 0,
                TimeResult.BibToIdentifier("7"), 0, 0, DateTime.Now, "7", TC.TIMERESULT_STATUS_PROCESSED, "")]);
            string page = Page("7");
            Assert.Contains("Start Time", page);
            Assert.DoesNotContain("Partial Times", page);
        }

        [AvaloniaFact]
        public void The_saved_results_page_is_one_file_that_says_its_encoding()
        {
            Seed();
            AddResult(AddParticipant(Ev.Identifier, Dist, "7", first: "Łucja", last: "Kovač"), 1, 900);

            string html = ResultsPage.Html(Db, Db.GetCurrentEvent()!);

            Assert.Contains("Łucja Kovač", html);
            Assert.Contains("<meta charset=\"UTF-8\">", html);
            // Bootstrap's styles, and Chronokeep's.
            Assert.Contains(".table-responsive-sm", html);
            Assert.Contains(".table-distance-header", html);
            Assert.DoesNotContain("<link", html);
            Assert.DoesNotContain("<script", html);
        }

        [AvaloniaFact]
        public void Total_times_of_a_lap_race_show_on_a_phone()
        {
            Seed(e => e.EventType = TC.EVENT_TYPE_TIME);
            AddResult(AddParticipant(Ev.Identifier, Dist, "7"), 1, 900);

            Assert.Contains("<td class=\"text-center\">0:15:00", ResultsPage.Html(Db, Db.GetCurrentEvent()!));
        }
    }
}
