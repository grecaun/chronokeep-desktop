using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Timing;
using Chronokeep.Timing.API;
using System.Text;
using System.Text.Json;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Changes, scores and uploads made up races, and checks the website ends up with the same results. Half of them have
    /// changes made during uploads. Each race is made from its number, so one that fails can be run again.
    /// Set CHRONOKEEP_RANDOM_UPLOADS to how many more of each kind to try.
    /// </summary>
    public class RandomUploadTests : UploadTestBase
    {
        private const int STEPS = 14;
        private static readonly int Races = int.TryParse(Environment.GetEnvironmentVariable("CHRONOKEEP_RANDOM_UPLOADS"), out int races) ? races : 0;
        private static readonly int[] LINKED_TYPES = [TC.DISTANCE_TYPE_EARLY, TC.DISTANCE_TYPE_UNOFFICIAL, TC.DISTANCE_TYPE_LATE, TC.DISTANCE_TYPE_VIRTUAL, TC.DISTANCE_TYPE_NOT_RANKED, TC.DISTANCE_TYPE_DROP];
        private static readonly string[] PERSON_FIELDS = ["bib", "first", "last", "age", "gender", "age_group", "distance", "anonymous", "division"];
        private static readonly string[] RESULT_FIELDS = ["seconds", "milliseconds", "chip_seconds", "chip_milliseconds", "segment", "ranking", "age_ranking", "gender_ranking", "finish", "type", "local_time", "division_ranking", "distance_type"];

        private Random random = new();
        // What was done, to show when a race fails.
        private readonly StringBuilder story = new();
        private readonly List<Distance> distances = [];
        private readonly List<int> aids = [];
        private readonly List<int> locations = [TC.LOCATION_FINISH, TC.LOCATION_FINISH];
        private int names;

        public static TheoryData<int, int> Numbers()
        {
            TheoryData<int, int> output = [];
            foreach (int type in new[] { TC.EVENT_TYPE_DISTANCE, TC.EVENT_TYPE_TIME, TC.EVENT_TYPE_BACKYARD_ULTRA, TC.EVENT_TYPE_MIXED })
            {
                for (int i = 0; i < 6 + Races; i++) output.Add(type, i);
            }
            return output;
        }

        private bool Chance(double of) => random.NextDouble() < of;

        private T Any<T>(IReadOnlyList<T> list) => list[random.Next(list.Count)];

        private static void Set(object of, string name, object value) => of.GetType().GetProperty(name)!.SetValue(of, value);

        private void SetupRace(int type)
        {
            SetupLinked(type, e =>
            {
                e.CommonStartFinish = Chance(0.5);
                e.StartWindow = random.Next(20, 300);
                e.FinishIgnoreWithin = random.Next(20, 200);
                e.FinishMaxOccurrences = type == TC.EVENT_TYPE_DISTANCE ? random.Next(1, 4) : random.Next(5, 20);
                e.RankedBy = (RankingType)random.Next(3);
                e.UploadSpecific = Chance(0.3);
                e.DisplayPlacements = !Chance(0.1);
                Set(e, "DivisionsEnabled", Chance(0.4));
                story.AppendLine($"common {e.CommonStartFinish} specific {e.UploadSpecific} rank {e.RankedBy} max {e.FinishMaxOccurrences}");
            });
            if (!TheEvent.CommonStartFinish) locations.Add(TC.LOCATION_START);
            for (int i = random.Next(3); i > 0; i--)
            {
                int aid = ScoringDb.AddTimingLocation(new TimingLocation(-1, TheEvent.Identifier, $"Aid {i}", random.Next(1, 5), random.Next(0, 120)));
                aids.Add(aid);
                locations.Add(aid);
            }
            for (int i = 0; i < (type == TC.EVENT_TYPE_BACKYARD_ULTRA ? 1 : 2); i++) AddDistances(type, i);
            for (int i = 1; i <= 6; i++)
            {
                Distance d = Any(distances);
                AddRunner(d, $"{i}", first: $"R{i}", gender: i % 2 == 0 ? "F" : "M", birthday: $"01/02/{1950 + (i * 8)}", division: Chance(0.4) ? "A" : "");
                story.AppendLine($"bib {i} in {d.Name}");
            }
        }

        private void AddDistances(int type, int number)
        {
            bool yard = type == TC.EVENT_TYPE_BACKYARD_ULTRA;
            Distance main = AddRaceDistance($"D{number}", x =>
            {
                x.DistanceValue = 10;
                x.DistanceUnit = Constants.Distances.MILES;
                x.Upload = Chance(0.6);
                x.FinishOccurrence = random.Next(1, TheEvent.FinishMaxOccurrences + 1);
                if (yard)
                {
                    x.StartOffsetSeconds = 600;
                }
                else if (Chance(0.4))
                {
                    x.StartOffsetSeconds = random.Next(0, 600);
                    x.Wave = number + 1;
                }
                if (type == TC.EVENT_TYPE_TIME || (type == TC.EVENT_TYPE_MIXED && number == 1))
                {
                    x.ScoringType = TC.EVENT_TYPE_TIME;
                    x.EndSeconds = random.Next(1800, 6000);
                }
            });
            distances.Add(main);
            story.AppendLine($"distance {main.Name} upload {main.Upload} offset {main.StartOffsetSeconds}");
            double miles = 0;
            foreach (int aid in aids.Where(_ => Chance(0.7)))
            {
                miles += 2;
                ScoringDb.AddSegment(new Segment(TheEvent.Identifier, main.Identifier, aid, 1, 2, miles, Constants.Distances.MILES, $"At {miles}", "", ""));
            }
            if (yard || !Chance(0.5)) return;
            distances.Add(AddRaceDistance($"D{number}L", x =>
            {
                x.LinkedDistance = main.Identifier;
                x.Type = Any(LINKED_TYPES);
                x.StartOffsetSeconds = main.StartOffsetSeconds;
            }));
        }

        // Scores the event again, like the pages do after a change.
        private void Reset(string what)
        {
            ScoringDb.ResetTimingResultsEvent(TheEvent.Identifier);
            story.AppendLine(what);
        }

        private void AddReads()
        {
            for (int i = random.Next(1, 8); i > 0; i--)
            {
                string bib = $"{random.Next(1, 8)}";
                double at = Chance(0.3) ? random.Next(-60000, 700000) / 1000.0 : random.Next(6500000) / 1000.0;
                int location = Any(locations);
                ReadAt(Chip(bib), at, location);
                story.AppendLine($"read {bib} at {at} location {location}");
            }
        }

        private void ChangePerson(Participant person)
        {
            switch (random.Next(4))
            {
                case 0:
                    person.EventSpecific.DistanceIdentifier = Any(distances).Identifier;
                    break;
                case 1:
                    string bib = $"{random.Next(1, 10)}";
                    if (ScoringDb.GetParticipants(TheEvent.Identifier).Exists(x => x.Bib == bib)) return;
                    person.EventSpecific.Bib = bib;
                    break;
                case 2:
                    Set(person.EventSpecific, "Anonymous", !person.Anonymous);
                    Set(person.EventSpecific, "Division", Chance(0.5) ? "B" : "");
                    break;
                default:
                    if (Chance(0.5)) return;
                    ScoringDb.RemoveParticipantEntries([person]);
                    Reset($"{person.Bib} removed");
                    return;
            }
            ScoringDb.UpdateParticipant(person);
            Reset($"person is now {person.Bib} in distance {person.EventSpecific.DistanceIdentifier} anonymous {person.Anonymous}");
        }

        private void ChangeRead(ChipRead read)
        {
            read.Status = read.Status switch
            {
                TC.CHIPREAD_STATUS_IGNORE => TC.CHIPREAD_STATUS_NONE,
                TC.CHIPREAD_STATUS_DNF => TC.CHIPREAD_STATUS_DNF_IGNORE,
                TC.CHIPREAD_STATUS_DNS => TC.CHIPREAD_STATUS_DNS_IGNORE,
                _ => TC.CHIPREAD_STATUS_IGNORE,
            };
            ScoringDb.SetChipReadStatuses([read]);
            Reset($"read {read.ReadId} status {read.Status}");
        }

        private void RenameLocation()
        {
            TimingLocation location = ScoringDb.GetTimingLocations(TheEvent.Identifier).First(x => x.Identifier == aids[0]);
            location.Name = $"Loc{names++}";
            ScoringDb.UpdateTimingLocation(location);
            Rescore.LocationsRenamed(TheEvent, ScoringDb, [location.Identifier]);
            story.AppendLine($"location renamed {location.Name}");
            if (Chance(0.5)) Reset("and scored again");
        }

        private void RenameDistance()
        {
            Distance distance = Any(ScoringDb.GetDistances(TheEvent.Identifier));
            string old = distance.Name;
            distance.Name = $"N{names++}";
            ScoringDb.UpdateDistance(distance);
            Rescore.DistancesRenamed(TheEvent, ScoringDb, [(old, distance.Name)]);
            story.AppendLine($"distance {old} renamed {distance.Name}");
        }

        private void ChangeSegment(Segment segment)
        {
            if (Chance(0.5))
            {
                segment.Name = $"Seg{names++}";
                ScoringDb.UpdateSegment(segment);
            }
            else
            {
                ScoringDb.RemoveSegment(segment);
            }
            Reset($"segment {segment.Identifier} changed or removed");
        }

        private void Change()
        {
            List<Participant> people = ScoringDb.GetParticipants(TheEvent.Identifier);
            List<ChipRead> reads = ScoringDb.GetChipReads(TheEvent.Identifier);
            List<Segment> segments = ScoringDb.GetSegments(TheEvent.Identifier);
            int what = random.Next(13);
            if (what < 4) AddReads();
            else if (what < 8 && people.Count > 0) ChangePerson(Any(people));
            else if (what == 8 && reads.Count > 0) ChangeRead(Any(reads));
            else if (what == 9 && people.Count > 0)
            {
                string bib = Any(people).Bib;
                int status = Chance(0.3) ? TC.CHIPREAD_STATUS_DNS : TC.CHIPREAD_STATUS_DNF;
                int at = random.Next(0, 6000);
                ManualAt(bib, at, status);
                story.AppendLine($"{bib} status {status} at {at}");
            }
            else if (what == 10 && aids.Count > 0) RenameLocation();
            else if (what == 11) RenameDistance();
            else if (what == 12 && segments.Count > 0) ChangeSegment(Any(segments));
        }

        private static string Show(JsonElement person, JsonElement result) =>
            string.Join(" ", PERSON_FIELDS.Select(x => $"{x}={person.GetProperty(x)}").Concat(RESULT_FIELDS.Select(x => $"{x}={result.GetProperty(x)}")));

        // What the website should have.
        private Dictionary<(string, string, int), string> Expected()
        {
            Dictionary<(string, string, int), string> output = [];
            List<Distance> all = ScoringDb.GetDistances(TheEvent.Identifier);
            HashSet<string> uploaded = [.. all.Where(x => x.Upload && x.LinkedDistance == TC.DISTANCE_NO_LINKED_ID).Select(x => x.Name)];
            Dictionary<string, DateTime> starts = ApiController.GetStartTimes(TheEvent, all, DateTime.SpecifyKind(Gun, DateTimeKind.Local).AddMilliseconds(TheEvent.StartMilliseconds));
            foreach (TimeResult result in ScoringDb.GetTimingResults(TheEvent.Identifier))
            {
                if (result.Removed || result.DistanceName.Length < 1 || !ApiController.IsReady(result)) continue;
                if (TheEvent.UploadSpecific && !uploaded.Contains(result.DistanceName)) continue;
                if (TheEvent.EventType == TC.EVENT_TYPE_BACKYARD_ULTRA && result.IsDnf()) continue;
                DateTime start = starts.GetValueOrDefault(result.RealDistanceName, Gun);
                List<ApiResult> sent = [new ApiResult(TheEvent, result, start, "XYZ")];
                if (result.Done) sent.Add(ApiResult.Finished(TheEvent, result, start, "XYZ"));
                foreach (ApiResult one in sent)
                {
                    JsonElement json = JsonSerializer.SerializeToElement(one);
                    output[(one.PersonId, one.Location, one.Occurrence)] = Show(json, json);
                }
            }
            return output;
        }

        private string Differences()
        {
            Dictionary<(string, string, int), string> expected = Expected();
            Dictionary<(string, string, int), string> website = Website.ToDictionary(x => x.Key, x => Show(WebsitePeople[x.Key.Person], x.Value));
            // The time of the DNF for someone marked finished is from whichever lap was sent last, and is never shown.
            IEnumerable<string> old = expected.Where(x => !website.TryGetValue(x.Key, out string? has) || (has != x.Value && x.Key.Item2 != "DNF"))
                .Select(x => $"missing or old {x.Key}\n  want {x.Value}\n  have {website.GetValueOrDefault(x.Key)}");
            IEnumerable<string> extra = website.Where(x => !expected.ContainsKey(x.Key)).Select(x => $"shouldn't be there {x.Key} {x.Value}");
            return string.Join("\n", old.Concat(extra));
        }

        [Theory]
        [MemberData(nameof(Numbers))]
        public async Task The_website_has_the_same_results(int type, int number)
        {
            random = new((type * 100_003) + number);
            SetupRace(type);
            bool changeDuring = number % 2 == 1;

            for (int step = 0; step < STEPS; step++)
            {
                for (int i = random.Next(1, 4); i > 0; i--) Change();
                Score();
                if (Chance(0.3)) continue;
                story.AppendLine("upload");
                if (changeDuring && Chance(0.5))
                {
                    WhileUploading = () =>
                    {
                        story.AppendLine("while uploading:");
                        Change();
                        if (Chance(0.6)) Score();
                    };
                }
                await Upload();
                WhileUploading = null;
                for (int i = 0; i < 2; i++)
                {
                    Score();
                    await Upload();
                }
                string wrong = Differences();
                Assert.True(wrong == "", $"Step {step}\n{wrong}\n--\n{story}");
            }
        }
    }
}
