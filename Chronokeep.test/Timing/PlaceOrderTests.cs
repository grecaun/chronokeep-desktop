using Chronokeep.IO.HtmlTemplates;
using Chronokeep.IO.HtmlTemplates.Printables;
using Chronokeep.IO.Pdf;
using Chronokeep.Objects;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Lists of results are in the order of the places people were given.</summary>
    public class PlaceOrderTests : RoutineTestBase
    {
        private static readonly AwardOptions OneWinner = new() { PrintOverall = true, NumOverall = 1, NumAgeGroups = 1, NumCustom = 1 };

        // Bibs 1 to 3 are ranked with 3, 2 and 1 laps, and bib 9 has 4 laps in a distance that's ranked after theirs.
        private void TimeRace(int type = TC.DISTANCE_TYPE_UNOFFICIAL)
        {
            SetupEvent(TC.EVENT_TYPE_TIME);
            Distance main = AddRaceDistance("1 Hour", x => { x.EndSeconds = 3600; x.DistanceValue = 1; });
            Distance linked = AddRaceDistance("1 Hour Linked", x => { x.LinkedDistance = main.Identifier; x.Type = type; x.Ranking = 1; x.EndSeconds = 3600; x.DistanceValue = 1; });
            int ageGroup = Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, TC.COMMON_AGEGROUPS_DISTANCEID, 0, 99));
            foreach ((string bib, Distance distance, int laps) in new[] { ("1", main, 3), ("2", main, 2), ("3", main, 1), ("9", linked, 4) })
            {
                Participant runner = AddRunner(distance, bib, first: $"R{bib}");
                runner.EventSpecific.AgeGroupId = ageGroup;
                runner.EventSpecific.AgeGroupName = "0-99";
                Db.UpdateParticipant(runner);
                for (int lap = 1; lap <= laps; lap++)
                {
                    ReadAt(Chip(bib), lap * 600);
                }
            }
            ProcessTime();
        }

        private int PlaceOf(string bib) => Results().Where(r => r.Bib == bib && r.Finish).Max(r => r.Place);

        [Fact]
        public void Overall_results_are_in_place_order()
        {
            TimeRace();
            Assert.Equal([1, 2, 3, 4], new[] { "1", "2", "3", "9" }.Select(PlaceOf));

            Assert.Equal(["1", "2", "3", "9"], PrintableResults.Overall(Results(), TheEvent, []).Results["1 Hour"].Select(r => r.Bib));
        }

        [Fact]
        public void Age_group_award_goes_to_first_place()
        {
            TimeRace();
            Dictionary<string, List<TimeResult>> awards = PrintableResults.Awards(Results(), TheEvent, [], OneWinner, []).Results["1 Hour"];

            Assert.Equal(1, PlaceOf("1"));
            Assert.Equal(["1"], awards["F"].Select(r => r.Bib));
            Assert.Equal(["1"], awards["F Under 100"].Select(r => r.Bib));
        }

        [Fact]
        public void Html_results_are_in_place_order()
        {
            TimeRace();
            string html = ResultsPage.Html(Db, TheEvent);

            Assert.Equal(["R1", "R2", "R3", "R9"], new[] { "R1", "R2", "R3", "R9" }.OrderBy(name => html.IndexOf($"{name} Bib", StringComparison.Ordinal)));
            Assert.Contains("R1 Bib1", html);
        }

        [Fact]
        public void Time_based_people_who_arent_ranked_are_after_those_who_are()
        {
            TimeRace(TC.DISTANCE_TYPE_NOT_RANKED);
            Assert.True(PlaceOf("9") < 1);

            Assert.Equal(["1", "2", "3", "9"], PrintableResults.Overall(Results(), TheEvent, []).Results["1 Hour"].Select(r => r.Bib));
        }

        [Fact]
        public void People_who_arent_ranked_are_after_those_who_are()
        {
            SetupEvent();
            Distance main = AddRaceDistance("5K");
            Distance walk = AddRaceDistance("5K Walk", x => { x.LinkedDistance = main.Identifier; x.Type = TC.DISTANCE_TYPE_NOT_RANKED; });
            AddRunner(main, "1");
            AddRunner(walk, "9");
            ReadAt(Chip("1"), 1500);
            ReadAt(Chip("9"), 3000);
            ProcessDistance();

            Assert.Equal(["1", "9"], PrintableResults.Overall(Results(), TheEvent, []).Results["5K"].Select(r => r.Bib));
        }

        [Fact]
        public void Printed_places_are_hidden_when_theyre_turned_off()
        {
            SetupEvent(configure: e => e.DisplayPlacements = false);
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "1");
            ReadAt(Chip("1"), 1500);
            ProcessDistance();
            var (results, dnf) = PrintableResults.Overall(Results(), TheEvent, []);

            Document document = ResultsPdf.Overall(TheEvent, results, dnf);

            Row row = document.LastSection.Elements.OfType<Table>().First().Rows.Cast<Row>().Last();
            string Cell(int i) => string.Concat(row.Cells[i].Elements.OfType<Paragraph>().SelectMany(p => p.Elements.OfType<Text>()).Select(t => t.Content));
            Assert.Equal(["", "1", "", ""], new[] { 0, 1, 3, 5 }.Select(Cell));
        }

        [Fact]
        public void Html_places_are_hidden_when_theyre_turned_off()
        {
            SetupEvent();
            Distance d = AddRaceDistance("5K");
            AddRunner(d, "77");
            ReadAt(Chip("77"), 1500);
            ProcessDistance();
            const string place = "<td class=\"text-center\">1</td>";
            Assert.Contains(place, ResultsPage.Html(Db, TheEvent));

            TheEvent.DisplayPlacements = false;
            Db.UpdateEvent(TheEvent);

            Assert.DoesNotContain(place, ResultsPage.Html(Db, TheEvent));
        }

        [Fact]
        public void Someone_marked_as_did_not_start_isnt_announced_as_finishing()
        {
            SetupEvent();
            Distance d = AddRaceDistance("5K");
            Participant runner = AddRunner(d, "1");
            ManualAt("1", 1500, TC.CHIPREAD_STATUS_DNS);
            ProcessDistance();
            Assert.True(Assert.Single(Results()).IsDns());

            List<AnnouncerParticipant> list = AnnouncerParticipant.Merge([], Results(), _ => runner, Gun.AddSeconds(1490), 5, false);

            Assert.Equal([], list.Select(x => $"{x.Bib} {x.FinishTime}"));
        }

        [Fact]
        public void Html_shows_the_laps_of_someone_marked_finished_like_the_printout_does()
        {
            SetupEvent(TC.EVENT_TYPE_TIME);
            Distance d = AddRaceDistance("1 Hour", x => { x.EndSeconds = 3600; x.DistanceValue = 1; });
            AddRunner(d, "1");
            ReadAt(Chip("1"), 600);
            ReadAt(Chip("1"), 1200);
            ManualAt("1", 1500, TC.CHIPREAD_STATUS_DNF);
            ProcessTime();
            Assert.Equal(2, Assert.Single(PrintableResults.Overall(Results(), TheEvent, []).Results["1 Hour"]).Occurrence);

            string html = ResultsPage.Html(Db, TheEvent);

            Assert.Contains("0:20:00", html);
        }

        [Fact]
        public void Points_have_the_same_name_in_linked_distances()
        {
            SetupEvent(TC.EVENT_TYPE_TIME);
            int aid = Db.AddTimingLocation(new TimingLocation(TheEvent.Identifier, "Aid") { MaxOccurrences = 10 });
            Distance main = AddRaceDistance("1 Hour", x => { x.EndSeconds = 3600; x.DistanceValue = 2; });
            Distance linked = AddRaceDistance("1 Hour Early", x => { x.LinkedDistance = main.Identifier; x.Type = TC.DISTANCE_TYPE_EARLY; x.EndSeconds = 3600; x.DistanceValue = 2; });
            Db.AddSegment(new Segment(TheEvent.Identifier, main.Identifier, aid, 1, 1, 1, Chronokeep.Constants.Distances.MILES, "Aid", "", ""));
            foreach ((string bib, Distance distance) in new[] { ("1", main), ("2", linked) })
            {
                AddRunner(distance, bib);
                ReadAt(Chip(bib), 300, aid);
                ReadAt(Chip(bib), 600);
            }
            ProcessTime();

            List<string> names = [.. Results().Where(r => r.LocationId == aid).OrderBy(r => r.Bib).Select(r => r.SegmentName)];
            Assert.Equal(["Aid 1", "Aid 1"], names);
        }
    }
}
