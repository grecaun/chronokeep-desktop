using Avalonia.Headless.XUnit;
using Chronokeep.IO.HtmlTemplates.Printables;
using Chronokeep.IO.Pdf;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Chronokeep.Objects;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Logic
{
    /// <summary>Builds results the way the results database hands them to the printables.</summary>
    internal static class PrintableData
    {
        public static readonly DateTime EventDate = new(2026, 6, 15);

        public static Event TheEvent(int type = TimingConstants.EVENT_TYPE_DISTANCE) => new()
        {
            Identifier = 1,
            Name = "Spring Run",
            Date = EventDate.ToShortDateString(),
            EventType = type,
        };

        private static int nextId = 1;

        public static TimeResult R(
            string bib,
            string name,
            string gender = "Woman",
            string distance = "5K",
            int place = 1,
            int genderPlace = 1,
            int age = 30,
            int ageGroupId = 3,
            string ageGroupName = "30-39",
            int status = TimingConstants.TIMERESULT_STATUS_PROCESSED,
            int segment = TimingConstants.SEGMENT_FINISH,
            int occurrence = 1,
            int eventSpecificId = -1)
        {
            int id = eventSpecificId == -1 ? nextId++ : eventSpecificId;
            TimeResult r = new(1, -1, id, TimingConstants.LOCATION_FINISH, segment, occurrence, 1500 + place, 0,
                TimeResult.BibToIdentifier(bib), 1500 + place, 0, DateTime.Now, bib, status, "");
            string[] split = name.Split(' ');
            EventSpecific es = new(1, 1, distance, bib, 0, "", "", "", false, "", "")
            {
                AgeGroupId = ageGroupId,
                AgeGroupName = ageGroupName,
            };
            r.SetParticipant(new Participant(split[0], split.Length > 1 ? split[1] : "", "", "", "", "",
                new DateTime(EventDate.Year - age, 1, 1).ToShortDateString(), es, "", "", "", "", "", "", gender, "", ""));
            r.Place = place;
            r.GenderPlace = genderPlace;
            return r;
        }
    }

    public class PrintableResultsTests
    {
        private static TimeResult R(string bib, string name, string gender = "Woman", string distance = "5K", int place = 1, int genderPlace = 1,
            int age = 30, int ageGroupId = 3, string ageGroupName = "30-39", int status = TimingConstants.TIMERESULT_STATUS_PROCESSED,
            int segment = TimingConstants.SEGMENT_FINISH, int occurrence = 1, int eventSpecificId = -1)
            => PrintableData.R(bib, name, gender, distance, place, genderPlace, age, ageGroupId, ageGroupName, status, segment, occurrence, eventSpecificId);

        /// <summary>Women 41-47 in the regular 40-49 group, and a man of 44.</summary>
        private static List<TimeResult> FortiesField() =>
        [
            R("1", "W41 A", place: 1, genderPlace: 1, age: 41, ageGroupId: 5, ageGroupName: "40-49"),
            R("2", "W42 B", place: 2, genderPlace: 2, age: 42, ageGroupId: 5, ageGroupName: "40-49"),
            R("3", "W43 C", place: 3, genderPlace: 3, age: 43, ageGroupId: 5, ageGroupName: "40-49"),
            R("4", "W44 D", place: 4, genderPlace: 4, age: 44, ageGroupId: 5, ageGroupName: "40-49"),
            R("5", "M44 E", gender: "Man", place: 5, genderPlace: 1, age: 44, ageGroupId: 5, ageGroupName: "40-49"),
        ];

        private static List<string> Names(Dictionary<string, Dictionary<string, List<TimeResult>>> results, string group) =>
            [.. results["5K"][group].Select(r => r.ParticipantName)];

        [Fact]
        public void Awards_OneNamedCustomGroup_IsGivenToWomenAndMenSeparately()
        {
            var (groups, results) = PrintableResults.Awards(FortiesField(), PrintableData.TheEvent(), [],
                new AwardOptions { PrintOverall = false, PrintAgeGroups = false, NumCustom = 3 }, [new AgeGroup(1, TimingConstants.AGEGROUPS_CUSTOM_DISTANCEID, 40, 59, "Masters")]);

            Assert.Equal(["Men Masters", "Women Masters"], groups["5K"].Order());
            Assert.Equal(["W41 A", "W42 B", "W43 C"], Names(results, "Women Masters"));
            Assert.Equal(["M44 E"], Names(results, "Men Masters"));
        }

        [Fact]
        public void Awards_AnOlderUnnamedCustomGroup_IsKeptApartFromTheAgeGroupWithTheSameAges()
        {
            var (groups, results) = PrintableResults.Awards(FortiesField(), PrintableData.TheEvent(), [],
                new AwardOptions { PrintOverall = false, NumAgeGroups = 3, NumCustom = 3 }, [new AgeGroup(1, TimingConstants.AGEGROUPS_CUSTOM_DISTANCEID, 40, 49)]);

            Assert.Equal(["W41 A", "W42 B", "W43 C"], Names(results, "Women 40-49"));
            Assert.Equal(["W41 A", "W42 B", "W43 C"], Names(results, "Women 40-49 (Custom)"));
            Assert.Contains("Women 40-49 (Custom)", groups["5K"]);
        }

        [Fact]
        public void Awards_OlderCustomGroupsWithTheSameName_DontListAnyoneTwice()
        {
            var (_, results) = PrintableResults.Awards(FortiesField(), PrintableData.TheEvent(), [],
                new AwardOptions { PrintOverall = false, PrintAgeGroups = false, NumCustom = 3 },
                [new AgeGroup(1, TimingConstants.AGEGROUPS_CUSTOM_DISTANCEID, 40, 49, "Masters"), new AgeGroup(1, TimingConstants.AGEGROUPS_CUSTOM_DISTANCEID, 40, 59, "Masters")]);

            Assert.Equal(["W41 A", "W42 B", "W43 C"], Names(results, "Women Masters"));
        }

        [Fact]
        public void Overall_OnlyFinishesForKnownRunners_SortedByPlace()
        {
            TimeResult unknown = R("7", "Ghost");
            unknown.Bib = TimingConstants.CHIPREAD_DUMMYBIB;
            List<TimeResult> results =
            [
                R("2", "Bea Second", place: 2),
                R("1", "Ann First", place: 1),
                R("3", "Cat Split", segment: 5),
                R("4", "Dee Dnf", place: 3, status: TimingConstants.TIMERESULT_STATUS_DNF),
                R("5", "Eve Other", distance: "10K"),
                unknown,
            ];

            var (distanceResults, dnf) = PrintableResults.Overall(results, PrintableData.TheEvent(), ["5K"]);

            Assert.Equal(["5K"], distanceResults.Keys);
            Assert.Equal(["Ann First", "Bea Second"], distanceResults["5K"].Select(r => r.ParticipantName));
            Assert.Equal("Dee Dnf", Assert.Single(dnf["5K"]).ParticipantName);
        }

        [Fact]
        public void NoDistancesChosen_PrintsEveryDistance()
        {
            List<TimeResult> results = [R("1", "Ann First"), R("2", "Bob Other", distance: "10K")];
            var (distanceResults, _) = PrintableResults.Overall(results, PrintableData.TheEvent(), []);
            Assert.Equal(["10K", "5K"], distanceResults.Keys.Order());
        }

        [Fact]
        public void TimeEvent_KeepsEachPersonsLastLap()
        {
            List<TimeResult> results =
            [
                R("1", "Ann Laps", occurrence: 1, eventSpecificId: 100),
                R("1", "Ann Laps", occurrence: 3, eventSpecificId: 100),
                R("1", "Ann Laps", occurrence: 2, eventSpecificId: 100),
            ];
            var (distanceResults, _) = PrintableResults.Overall(results, PrintableData.TheEvent(TimingConstants.EVENT_TYPE_TIME), []);
            Assert.Equal(3, Assert.Single(distanceResults["5K"]).Occurrence);
        }

        [Fact]
        public void TimeEvent_TwoPeopleWithTheSameName_AreBothPrinted()
        {
            List<TimeResult> results =
            [
                R("1", "John Smith", gender: "Man", occurrence: 4, eventSpecificId: 100),
                R("2", "John Smith", gender: "Man", occurrence: 6, eventSpecificId: 200),
            ];
            var (distanceResults, _) = PrintableResults.Overall(results, PrintableData.TheEvent(TimingConstants.EVENT_TYPE_TIME), []);
            Assert.Equal(["1", "2"], distanceResults["5K"].Select(r => r.Bib).Order());
        }

        [Fact]
        public void ByGender_GroupsAndLeavesOutUnknownGender()
        {
            List<TimeResult> results =
            [
                R("1", "Ann First", place: 1),
                R("2", "Bob Second", gender: "Man", place: 2),
                R("3", "Cam Third", gender: "Not Specified", place: 3),
                R("4", "Dee Fourth", place: 4),
            ];
            var (distanceResults, _) = PrintableResults.ByGender(results, PrintableData.TheEvent(), []);
            Assert.Equal(["Man", "Woman"], distanceResults["5K"].Keys.Order());
            Assert.Equal(["Ann First", "Dee Fourth"], distanceResults["5K"]["Woman"].Select(r => r.ParticipantName));
        }

        [Fact]
        public void ByAgeGroup_GroupsByAgeGroupAndGender()
        {
            List<TimeResult> results =
            [
                R("1", "Ann First", ageGroupId: 3, place: 1),
                R("2", "Bob Second", gender: "Man", ageGroupId: 3, place: 2),
                R("3", "Cat Third", ageGroupId: 4, ageGroupName: "40-49", place: 3),
                R("4", "Dee Fourth", ageGroupId: 3, place: 4, status: TimingConstants.TIMERESULT_STATUS_DNF),
            ];
            var (distanceResults, dnf) = PrintableResults.ByAgeGroup(results, PrintableData.TheEvent(), []);
            Assert.Equal("Ann First", Assert.Single(distanceResults["5K"][(3, "Woman")]).ParticipantName);
            Assert.Equal("Bob Second", Assert.Single(distanceResults["5K"][(3, "Man")]).ParticipantName);
            Assert.Equal("Cat Third", Assert.Single(distanceResults["5K"][(4, "Woman")]).ParticipantName);
            Assert.Equal("Dee Fourth", Assert.Single(dnf["5K"][(3, "Woman")]).ParticipantName);
        }
    }

    public class AwardResultsTests
    {
        private static readonly Event TheEvent = PrintableData.TheEvent();

        private static TimeResult W(string bib, int genderPlace, int age, string ageGroup)
            => PrintableData.R(bib, $"Woman{bib} Runner", "Woman", "5K", genderPlace, genderPlace, age, age / 10, ageGroup);

        private static TimeResult M(string bib, int genderPlace, int age, string ageGroup)
            => PrintableData.R(bib, $"Man{bib} Runner", "Man", "5K", genderPlace + 100, genderPlace, age, age / 10, ageGroup);

        private static Dictionary<string, List<string>> Winners(List<TimeResult> results, AwardOptions options, List<AgeGroup>? custom = null)
        {
            var (_, byGroup) = PrintableResults.Awards(results, TheEvent, [], options, custom ?? []);
            return byGroup["5K"].Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.Select(r => r.Bib).ToList());
        }

        [Fact]
        public void Default_TopThreeOverallAndTopThreeInEachAgeGroup()
        {
            List<TimeResult> results =
            [
                W("1", 1, 25, "20-29"), W("2", 2, 25, "20-29"), W("3", 3, 35, "30-39"),
                W("4", 4, 25, "20-29"), W("5", 5, 25, "20-29"), W("6", 6, 35, "30-39"),
                M("10", 1, 45, "40-49"),
            ];

            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { PrintCustom = false });

            Assert.Equal(["1", "2", "3"], winners["Women"]);
            // Overall winners can also win their age group.
            Assert.Equal(["1", "2", "4"], winners["Women 20-29"]);
            Assert.Equal(["3", "6"], winners["Women 30-39"]);
            Assert.Equal(["10"], winners["Men"]);
            Assert.Equal(["10"], winners["Men 40-49"]);
        }

        [Fact]
        public void ExcludingOverallWinners_AgeGroupsGoToTheNextRunners()
        {
            List<TimeResult> results =
            [
                W("1", 1, 25, "20-29"), W("2", 2, 25, "20-29"), W("3", 3, 25, "20-29"),
                W("4", 4, 25, "20-29"), W("5", 5, 25, "20-29"),
            ];

            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { ExcludeOverallAg = true, NumAgeGroups = 2, PrintCustom = false });

            Assert.Equal(["1", "2", "3"], winners["Women"]);
            Assert.Equal(["4", "5"], winners["Women 20-29"]);
        }

        [Fact]
        public void NotPrintingOverall_StillShowsAgeGroups()
        {
            List<TimeResult> results = [W("1", 1, 25, "20-29"), W("2", 2, 35, "30-39")];
            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { PrintOverall = false, PrintCustom = false });
            Assert.False(winners.ContainsKey("Women"));
            Assert.Equal(["1"], winners["Women 20-29"]);
            Assert.Equal(["2"], winners["Women 30-39"]);
        }

        [Fact]
        public void OverallWinnerOutsideTheAgeGroupCount_CanStillWinTheirAgeGroup()
        {
            // One age group award each. The 2nd woman overall is the fastest 30-39 woman,
            // and overall winners aren't excluded, so she should win that age group.
            List<TimeResult> results =
            [
                W("1", 1, 25, "20-29"), W("2", 2, 35, "30-39"), W("3", 3, 35, "30-39"), W("4", 4, 35, "30-39"),
            ];

            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { NumAgeGroups = 1, PrintCustom = false });

            Assert.Equal(["2"], winners["Women 30-39"]);
        }

        [Fact]
        public void CustomGroups_HaveTheirOwnWinners()
        {
            List<TimeResult> results =
            [
                W("1", 1, 25, "20-29"), W("2", 2, 45, "40-49"), W("3", 3, 55, "50-59"),
            ];
            List<AgeGroup> custom = [new AgeGroup(1, 1, 40, 59, "Masters")];

            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { NumOverall = 1 }, custom);

            Assert.Equal(["2", "3"], winners["Women Masters"]);
            Assert.Equal(["2"], winners["Women 40-49"]);
            Assert.Equal(["3"], winners["Women 50-59"]);
        }

        [Fact]
        public void CustomGroups_AreAfterTheAgeGroups()
        {
            List<TimeResult> results =
            [
                W("1", 1, 25, "20-29"), W("2", 2, 45, "40-49"), W("3", 3, 55, "50-59"),
            ];

            (Dictionary<string, List<string>> groups, _) = PrintableResults.Awards(results, PrintableData.TheEvent(), [],
                new AwardOptions { PrintOverall = false }, [new AgeGroup(1, 1, 20, 59, "20-59 Open"), new AgeGroup(1, 1, 0, 29)]);

            Assert.Equal(["Women 20-29", "Women 40-49", "Women 50-59", "Women Under 30 (Custom)", "Women 20-59 Open"], Assert.Single(groups).Value);
        }

        [Fact]
        public void CustomGroups_ExcludingAgeGroupWinners_GoToTheNextRunner()
        {
            List<TimeResult> results =
            [
                W("1", 1, 25, "20-29"), W("2", 2, 45, "40-49"), W("3", 3, 45, "40-49"),
            ];
            List<AgeGroup> custom = [new AgeGroup(1, 1, 40, 59, "Masters")];

            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { NumOverall = 1, NumAgeGroups = 1, ExcludeAgeGroupsCustom = true }, custom);

            Assert.Equal(["2"], winners["Women 40-49"]);
            Assert.Equal(["3"], winners["Women Masters"]);
        }

        [Fact]
        public void CustomGroups_OverallWinnersCount()
        {
            List<TimeResult> results = [W("1", 1, 45, "40-49"), W("2", 2, 25, "20-29")];
            List<AgeGroup> custom = [new AgeGroup(1, 1, 40, 59, "Masters")];
            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions(), custom);
            Assert.Equal(["1"], winners["Women Masters"]);
        }

        [Fact]
        public void DnfsAndUnknownGendersDontWinAgeGroups()
        {
            TimeResult dnf = W("1", 1, 25, "20-29");
            dnf.Status = TimingConstants.TIMERESULT_STATUS_DNF;
            TimeResult unknown = PrintableData.R("2", "Sam Runner", "Not Specified", "5K", 5, 5, 25, 2, "20-29");
            Dictionary<string, List<string>> winners = Winners([dnf, unknown, W("3", 2, 25, "20-29")], new AwardOptions { NumOverall = 1, PrintCustom = false });
            Assert.Equal(["3"], winners["Women 20-29"]);
            Assert.DoesNotContain(winners.Keys, k => k.Contains("Not Specified") || k.StartsWith(' '));
        }

        private static TimeResult NoAgeGroup(string bib, int genderPlace) =>
            PrintableData.R(bib, $"Woman{bib} Runner", "Woman", "5K", genderPlace, genderPlace, 45, TimingConstants.TIMERESULT_DUMMYAGEGROUP, "");

        [Fact]
        public void PeopleWithoutAnAgeGroup_WinOverallAndCustomAwards_ButHaveNoAgeGroupAwards()
        {
            List<TimeResult> results =
            [
                NoAgeGroup("1", 1), W("2", 2, 25, "20-29"), W("3", 3, 45, "40-49"), NoAgeGroup("4", 4), W("5", 5, 25, "20-29"), W("6", 6, 25, "20-29"),
            ];
            List<AgeGroup> custom = [new AgeGroup(1, 1, 40, 59, "Masters")];

            Dictionary<string, List<string>> winners = Winners(results, new AwardOptions { ExcludeOverallAg = true, ExcludeOverallCustom = true }, custom);

            Assert.Equal(["1", "2", "3"], winners["Women"]);
            Assert.Equal(["5", "6"], winners["Women 20-29"]);
            Assert.Equal(["4"], winners["Women Masters"]);
            Assert.Equal(["Women", "Women 20-29", "Women Masters"], winners.Keys.Order());
        }

        [Fact]
        public void DistanceWithoutAgeGroups_OnlyHasOverallAndCustomAwards()
        {
            List<AgeGroup> custom = [new AgeGroup(1, 1, 40, 59, "Masters")];

            Dictionary<string, List<string>> winners = Winners([NoAgeGroup("1", 1), NoAgeGroup("2", 2)], new AwardOptions { NumOverall = 1 }, custom);

            Assert.Equal(["1"], winners["Women"]);
            Assert.Equal(["1", "2"], winners["Women Masters"]);
            Assert.Equal(2, winners.Count);
        }

        [Fact]
        public void Groups_ListOnlyGroupsWithWinners()
        {
            List<TimeResult> results = [W("1", 1, 25, "20-29"), M("2", 1, 35, "30-39")];
            var (groups, _) = PrintableResults.Awards(results, TheEvent, [], new AwardOptions { PrintCustom = false }, []);
            Assert.Equal(["Men", "Men 30-39", "Women", "Women 20-29"], groups["5K"]);
        }

        [Fact]
        public void Custom_awards_are_listed_after_the_age_groups_of_their_gender()
        {
            Dictionary<string, AgeGroup> custom = [];
            foreach (string gender in (string[])["Men", "Women"])
            {
                custom[$"{gender} Under 30 (Custom)"] = new AgeGroup(1, -1, 0, 29);
                custom[$"{gender} Masters"] = new AgeGroup(1, -1, 40, 100);
            }
            string[] expected =
            [
                "Overall",
                "Men", "Men Under 20", "Men 20-29", "Men Over 60", "Men Under 30 (Custom)", "Men Masters",
                "Women", "Women Under 20", "Women 20-29", "Women Over 60", "Women Under 30 (Custom)", "Women Masters",
            ];
            List<string> forward = [.. expected];
            List<string> backward = [.. expected.Reverse()];

            forward.Sort((one, two) => PrintableResults.CompareAwards(one, two, custom));
            backward.Sort((one, two) => PrintableResults.CompareAwards(one, two, custom));

            Assert.Equal(expected, forward);
            Assert.Equal(expected, backward);
        }

        [Theory]
        [InlineData("Men", "Men 10-19")]
        [InlineData("Men 10-19", "Women")]
        [InlineData("Women Under 10", "Women 10-19")]
        [InlineData("Women 60-69", "Women Over 70")]
        [InlineData("Women 20-29", "Women 30-39")]
        [InlineData("Women 5-9", "Women 10-19")]
        [InlineData("Women 20-29", "Women 100-109")]
        public void CompareGroups_FirstComesBeforeSecond(string first, string second)
        {
            Assert.True(PrintableResults.CompareGroups(first, second) < 0, $"{first} should come before {second}");
            Assert.True(PrintableResults.CompareGroups(second, first) > 0, $"{second} should come after {first}");
        }
    }

    /// <summary>The results and awards PDFs lay out the data built above.</summary>
    public class PrintablePdfTests
    {
        private static List<TimeResult> Results() =>
        [
            PrintableData.R("1", "Ann First", place: 1, genderPlace: 1, age: 25, ageGroupId: 2, ageGroupName: "20-29"),
            PrintableData.R("2", "Bob Second", gender: "Man", place: 2, genderPlace: 1, age: 35, ageGroupId: 3, ageGroupName: "30-39"),
            PrintableData.R("3", "Dee Dropped", place: 3, genderPlace: 2, status: TimingConstants.TIMERESULT_STATUS_DNF),
        ];

        private static string Text(Paragraph paragraph) => string.Concat(paragraph.Elements.OfType<Text>().Select(t => t.Content));

        /// <summary>Every piece of text in a document, in order.</summary>
        private static List<string> Texts(Document document)
        {
            List<string> output = [];
            foreach (Section section in document.Sections.Cast<Section>())
            {
                foreach (DocumentObject element in section.Elements.Cast<DocumentObject>())
                {
                    if (element is Paragraph paragraph)
                    {
                        output.Add(Text(paragraph));
                    }
                    else if (element is Table table)
                    {
                        foreach (Row row in table.Rows.Cast<Row>())
                        {
                            foreach (Cell cell in row.Cells.Cast<Cell>())
                            {
                                output.AddRange(cell.Elements.OfType<Paragraph>().Select(Text));
                            }
                        }
                    }
                }
            }
            return output;
        }

        private static List<Table> Tables(Document document) =>
            [.. document.Sections.Cast<Section>().SelectMany(s => s.Elements.Cast<DocumentObject>()).OfType<Table>()];

        [Fact]
        public void Overall()
        {
            Event e = PrintableData.TheEvent();
            var (results, dnf) = PrintableResults.Overall(Results(), e, []);
            List<string> texts = Texts(ResultsPdf.Overall(e, results, dnf));
            Assert.Contains("Spring Run", texts);
            Assert.Contains("Overall Results", texts);
            Assert.Contains("June 15, 2026", texts);
            Assert.Contains("5K", texts);
            Assert.Contains("Ann First", texts);
            Assert.Contains("Bob Second", texts);
            Assert.Contains("Dee Dropped", texts);
            Assert.Contains("DNF", texts);
            Assert.Contains("Finish (Clock)", texts);
        }

        [Fact]
        public void Gender()
        {
            Event e = PrintableData.TheEvent();
            var (results, dnf) = PrintableResults.ByGender(Results(), e, []);
            List<string> texts = Texts(ResultsPdf.ByGender(e, results, dnf));
            Assert.Contains("Gender Results", texts);
            Assert.Contains("Women", texts);
            Assert.Contains("Men", texts);
            Assert.Contains("Ann First", texts);
            Assert.Contains("Bob Second", texts);
        }

        [Fact]
        public void AgeGroup()
        {
            Event e = PrintableData.TheEvent();
            Dictionary<int, AgeGroup> groups = new()
            {
                [2] = new AgeGroup(1, 1, 20, 29) { GroupId = 2 },
                [3] = new AgeGroup(1, 1, 30, 39) { GroupId = 3 },
            };
            var (results, dnf) = PrintableResults.ByAgeGroup(Results(), e, []);
            List<string> texts = Texts(ResultsPdf.ByAgeGroup(e, results, dnf, groups));
            Assert.Contains("Age Group Results", texts);
            Assert.Contains("Ann First", texts);
            Assert.Contains("Women 20-29", texts);
        }

        [Theory]
        [InlineData(TimingConstants.DISTANCE_TYPE_EARLY, "7e")]
        [InlineData(TimingConstants.DISTANCE_TYPE_LATE, "7l")]
        [InlineData(TimingConstants.DISTANCE_TYPE_UNOFFICIAL, "7u")]
        [InlineData(TimingConstants.DISTANCE_TYPE_NORMAL, "7")]
        public void Age_groups_mark_the_type_of_an_overall_place(int type, string expected)
        {
            Event e = PrintableData.TheEvent();
            TimeResult result = PrintableData.R("1", "Ann First", place: 7);
            result.SetResultType(type);
            var (results, dnf) = PrintableResults.ByAgeGroup([result], e, []);

            Assert.Contains(expected, Texts(ResultsPdf.ByAgeGroup(e, results, dnf, new() { [3] = new AgeGroup(1, 1, 30, 39) { GroupId = 3 } })));
        }

        [Theory]
        [InlineData(0, 19, false, "Women Under 20")]
        [InlineData(80, 99, false, "Women Over 80")]
        [InlineData(60, 69, true, "Women Over 60")]
        public void The_youngest_and_oldest_age_groups_are_named_for_who_is_in_them(int start, int end, bool last, string expected)
        {
            Event e = PrintableData.TheEvent();
            AgeGroup group = new(1, 1, start, end) { GroupId = 2, LastGroup = last };
            var (results, dnf) = PrintableResults.ByAgeGroup([PrintableData.R("1", "Ann First", ageGroupId: 2, ageGroupName: group.PrettyName())], e, []);

            List<string> texts = Texts(ResultsPdf.ByAgeGroup(e, results, dnf, new() { [2] = group }));

            Assert.Equal([expected], texts.Where(x => x.StartsWith("Women")));
        }

        [Fact]
        public void Awards()
        {
            Event e = PrintableData.TheEvent();
            var (groups, results) = PrintableResults.Awards(Results(), e, [], new AwardOptions { PrintCustom = false }, []);
            List<string> texts = Texts(ResultsPdf.Awards(e, groups, results));
            Assert.Contains("Awards", texts);
            Assert.Contains("June 15, 2026", texts);
            Assert.Contains("Women 20-29", texts);
            Assert.Contains("Ann First", texts);
            Assert.DoesNotContain("Dee Dropped", texts);
        }

        [Fact]
        public void Runners_tied_for_an_award_share_its_number()
        {
            Event e = PrintableData.TheEvent();
            List<TimeResult> field =
            [
                PrintableData.R("1", "Ann One", place: 1, genderPlace: 1),
                PrintableData.R("2", "Bea Two", place: 2, genderPlace: 2),
                PrintableData.R("3", "Cat Tied", place: 3, genderPlace: 3),
                PrintableData.R("4", "Dot Tied", place: 3, genderPlace: 3),
                PrintableData.R("5", "Eve Five", place: 5, genderPlace: 5),
            ];
            var (groups, winners) = PrintableResults.Awards(field, e, [], new AwardOptions { PrintAgeGroups = false, PrintCustom = false }, []);
            List<string> texts = Texts(ResultsPdf.Awards(e, groups, winners));

            // Each row is its number, then the bib, then the name.
            string Number(string name) => texts[texts.IndexOf(name) - 2];
            Assert.Equal(["1", "2", "3", "3"], new[] { "Ann One", "Bea Two", "Cat Tied", "Dot Tied" }.Select(Number));
            Assert.DoesNotContain("Eve Five", texts);
        }

        [Fact]
        public void Someone_without_an_age_group_is_only_in_the_overall_awards()
        {
            Event e = PrintableData.TheEvent();
            TimeResult result = PrintableData.R("1", "Ann First", ageGroupId: TimingConstants.TIMERESULT_DUMMYAGEGROUP, ageGroupName: "");
            result.SetParticipant(new Participant("Ann", "First", "", "", "", "", "",
                new EventSpecific(1, 1, "5K", "1", 0, "", "", "", false, "", ""), "", "", "", "", "", "", "Woman", "", ""));
            var (results, dnf) = PrintableResults.ByAgeGroup([result], e, []);
            List<string> ages = Texts(ResultsPdf.ByAgeGroup(e, results, dnf, []));
            var (groups, winners) = PrintableResults.Awards([result], e, [], new AwardOptions { PrintCustom = false }, []);
            List<string> awards = Texts(ResultsPdf.Awards(e, groups, winners));

            Assert.DoesNotContain("Ann First", ages);
            Assert.DoesNotContain(ages, x => x.StartsWith("Women"));
            Assert.Contains("Women", awards);
            Assert.Single(awards, "Ann First");
            Assert.DoesNotContain("-1", awards);
        }

        [Fact]
        public void A_time_based_event_shows_laps_and_time()
        {
            Event e = PrintableData.TheEvent(TimingConstants.EVENT_TYPE_TIME);
            var (results, dnf) = PrintableResults.Overall(Results(), e, []);
            List<string> texts = Texts(ResultsPdf.Overall(e, results, dnf));
            Assert.Contains("Laps", texts);
            Assert.Contains("Time", texts);
            Assert.DoesNotContain("Finish (Clock)", texts);
        }

        [Fact]
        public void Each_table_repeats_its_title_and_column_names_on_every_page()
        {
            Event e = PrintableData.TheEvent();
            var (results, dnf) = PrintableResults.ByGender(Results(), e, []);
            List<Table> tables = Tables(ResultsPdf.ByGender(e, results, dnf));
            Assert.NotEmpty(tables);
            Assert.All(tables, t => Assert.True(t.Rows[0].HeadingFormat && t.Rows[1].HeadingFormat));
            Assert.All(tables, t => Assert.False(t.Rows[2].HeadingFormat));
        }

        [Theory]
        [InlineData("0:25:01.123", "0:25:01.1")]
        [InlineData("1:02:03.4", "1:02:03")]
        [InlineData("DNF", "DNF")]
        public void Times_are_shown_to_the_tenth(string time, string shown)
        {
            Assert.Equal(shown, ResultsPdf.TrimTime(time));
        }

        [AvaloniaFact]
        public void A_long_list_makes_a_pdf_over_several_pages_with_the_font_in_it()
        {
            Event e = PrintableData.TheEvent();
            List<TimeResult> list = [.. Enumerable.Range(1, 150).Select(i => PrintableData.R($"{i}", $"Runner Number{i}", place: i))];
            var (results, dnf) = PrintableResults.Overall(list, e, []);

            byte[] pdf = ResultsPdf.Render(ResultsPdf.Overall(e, results, dnf));

            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            Assert.True(PdfPages.Count(pdf) >= 3);
            Assert.Contains("Inter", System.Text.Encoding.Latin1.GetString(pdf));
        }

        [AvaloniaFact]
        public void Awards_for_a_distance_with_no_winners_still_render()
        {
            // Only custom awards, and nobody is in the custom age range.
            Event e = PrintableData.TheEvent();
            var (groups, results) = PrintableResults.Awards(Results(), e, [],
                new AwardOptions { PrintOverall = false, PrintAgeGroups = false }, [new AgeGroup(1, 1, 60, 99, "Seniors")]);

            byte[] pdf = ResultsPdf.Render(ResultsPdf.Awards(e, groups, results));

            Assert.Equal(1, PdfPages.Count(pdf));
        }
    }
}
