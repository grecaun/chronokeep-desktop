using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.Timing.Routines;
using System.Data.SQLite;
using System.Reflection;
using System.Text;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>
    /// Scores the Pigtails events in CHRONOKEEP_PIGTAILS_DB with the segments they had, then again with an out and back
    /// segment followed by a loop, and compares the two. Writes what it finds to CHRONOKEEP_PIGTAILS_REPORT.
    /// </summary>
    public class PigtailsLoopScoringTests
    {
        private const double LOOP_MILES = 9.4;

        [Fact]
        public void Pigtails_ScoresTheSameWithLoops()
        {
            string? file = Environment.GetEnvironmentVariable("CHRONOKEEP_PIGTAILS_DB");
            if (string.IsNullOrEmpty(file))
            {
                return;
            }
            string reportPath = Environment.GetEnvironmentVariable("CHRONOKEEP_PIGTAILS_REPORT")
                ?? Path.Combine(Path.GetTempPath(), "pigtails-loops.txt");
            string work = Path.Combine(Path.GetTempPath(), "chronokeep-pigtails", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            Globals.ErrorLogPath = Path.Combine(work, "error_log.txt");
            string copy = Path.Combine(work, Path.GetFileName(file));
            File.Copy(file, copy);
            StringBuilder report = new();
            try
            {
                SqLiteInterface db = new(copy);
                db.Initialize(UpdateQuestions.For(copy));
                foreach (Event ev in db.GetEvents().Where(e => e.Name.Contains("Pigtails", StringComparison.OrdinalIgnoreCase)))
                {
                    if (db.GetTimingResults(ev.Identifier).Count == 0)
                    {
                        continue;
                    }
                    report.AppendLine($"#{ev.Identifier} {ev.Date} {ev.Name}");
                    db.ResetTimingResultsEvent(ev.Identifier);
                    Score(db, ev);
                    Dictionary<string, Row> before = Snapshot(db, ev);
                    List<Distance> distances = db.GetDistances(ev.Identifier);
                    List<Segment> segments = db.GetSegments(ev.Identifier);
                    HashSet<int> changed = [];
                    foreach (Distance d in distances.Where(d => d.LinkedDistance <= 0))
                    {
                        List<Segment> course = Course(ev, d);
                        if (course.Count == 0)
                        {
                            report.AppendLine($"    {d.Name} (finish crossing {d.FinishOccurrence}): left as it was, it isn't one of the courses described.");
                            continue;
                        }
                        db.RemoveSegments([.. segments.Where(s => s.DistanceId == d.Identifier)]);
                        SegmentCopies.Add(db, course);
                        changed.Add(d.Identifier);
                        List<Segment> saved = [.. db.GetSegments(ev.Identifier).Where(s => s.DistanceId == d.Identifier)];
                        CourseLayout layout = new(saved, ev.EventType, d.FinishOccurrence,
                            new Dictionary<int, int> { [TimingConstants.LOCATION_FINISH] = ev.FinishMaxOccurrences },
                            startReader: CourseLayout.StartReader(ev, d));
                        report.AppendLine($"    {d.Name} (finish crossing {d.FinishOccurrence}): {string.Join(", ", saved.OrderBy(s => s.Type).Select(Describe))}{(saved.Any(s => layout.StartsAtStartLine(s.Identifier)) ? " - starts at the start line" : "")}");
                        foreach (string error in layout.Errors)
                        {
                            report.AppendLine($"        error: {error}");
                        }
                        foreach (string warning in layout.Warnings)
                        {
                            report.AppendLine($"        warning: {warning}");
                        }
                        report.AppendLine($"        written out: {string.Join(", ", layout.Expand().OrderBy(s => s.Occurrence).Select(s => $"{s.Occurrence}={s.Name}{(s.LoopNumber > 0 ? $" {s.LoopNumber}" : "")}@{s.CumulativeDistance:0.#}"))}");
                    }
                    db.ResetTimingResultsEvent(ev.Identifier);
                    Score(db, ev);
                    Dictionary<string, Row> after = Snapshot(db, ev);
                    List<string> lines = Compare(before, after);
                    report.AppendLine($"    {before.Count} results before, {after.Count} after, {lines.Count} differences");
                    foreach (string line in lines.Take(60))
                    {
                        report.AppendLine($"        {line}");
                    }
                    // What one runner in each changed distance looks like now.
                    Dictionary<int, int> linked = distances.ToDictionary(d => d.Identifier, d => d.LinkedDistance > 0 ? d.LinkedDistance : d.Identifier);
                    List<TimeResult> results = db.GetTimingResults(ev.Identifier);
                    Dictionary<int, int> distanceOf = db.GetParticipants(ev.Identifier).ToDictionary(p => p.EventSpecific.Identifier, p => p.EventSpecific.DistanceIdentifier);
                    foreach (int distanceId in changed)
                    {
                        TimeResult? finisher = results
                            .Where(r => r.SegmentId == TimingConstants.SEGMENT_FINISH && r.Status == TimingConstants.TIMERESULT_STATUS_PROCESSED && linked.GetValueOrDefault(distanceOf.GetValueOrDefault(r.EventSpecificId)) == distanceId)
                            .OrderBy(r => r.Place).FirstOrDefault();
                        if (finisher == null)
                        {
                            continue;
                        }
                        report.AppendLine($"    bib {finisher.Bib} ({finisher.DistanceName}):");
                        foreach (TimeResult r in results.Where(r => r.Bib == finisher.Bib).OrderBy(r => r.Occurrence))
                        {
                            report.AppendLine($"        occ {r.Occurrence,2} seg {r.SegmentId,5} loop {r.Loop,2} {r.SegmentName,-20} {r.Time} place {r.Place}");
                        }
                    }
                    report.AppendLine();
                }
                SQLiteConnection.ClearAllPools();
            }
            catch (Exception ex)
            {
                report.AppendLine($"threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
            finally
            {
                File.WriteAllText(reportPath, report.ToString());
            }
        }

        private static string Describe(Segment s) => s.IsLoop
            ? $"loop '{s.Name}' every {s.Occurrence} crossings, starts at {s.CumulativeDistance}, {s.SegmentDistance} long, {s.LoopCount} times"
            : s.IsSubSegment
                ? $"'{s.Name}' crossing {s.Occurrence} of the loop at {s.CumulativeDistance} into it"
                : $"'{s.Name}' crossing {s.Occurrence} at {s.CumulativeDistance}";

        /// <summary>The course as described: what's run before the loops, and how many loops.</summary>
        private static List<Segment> Course(Event ev, Distance d)
        {
            (double start, int loops)? shape = d.FinishOccurrence switch
            {
                43 => (2.6, 21),  // 200 mile: 1.3 out and back, 21 loops
                31 => (0, 16),    // 150 mile: 16 loops
                21 => (6, 10),    // 100 mile: 3 out and back, 10 loops
                13 => (6, 6),     // 100K: the 100 mile out and back, 6 loops
                7 => (3, 3),      // 50K: 1.5 out and back, 3 loops
                _ => null
            };
            if (shape == null)
            {
                return [];
            }
            (double start, int loops) = shape.Value;
            List<Segment> output = [];
            // Each loop is two crossings of the finish, out and back in. The out and back is a segment of its own. Without
            // one, as for the 150 mile, the loop leaves from the start line.
            if (start > 0)
            {
                output.Add(new Segment(ev.Identifier, d.Identifier, TimingConstants.LOCATION_FINISH, 1, start, start, 1, "Out & Back", "", ""));
            }
            Segment loop = new(ev.Identifier, d.Identifier, TimingConstants.LOCATION_FINISH, 2, LOOP_MILES, start, 1, "Loop", "", "")
            {
                Identifier = -1000,
                Type = TimingConstants.SEGMENT_TYPE_LOOP,
                LoopCount = loops
            };
            output.Add(loop);
            output.Add(new Segment(ev.Identifier, d.Identifier, TimingConstants.LOCATION_FINISH, 1, 0, 0, 1, "Out", "", "")
            {
                ParentId = -1000
            });
            return output;
        }

        private record Row(string Value, string Places);

        private static Dictionary<string, Row> Snapshot(SqLiteInterface db, Event ev)
        {
            Dictionary<string, Row> output = [];
            foreach (TimeResult r in db.GetTimingResults(ev.Identifier))
            {
                string who = r.EventSpecificId > 0 ? $"bib {r.Bib}" : $"chip {r.UnknownId}";
                string kind = r.SegmentId switch
                {
                    TimingConstants.SEGMENT_FINISH => "finish",
                    TimingConstants.SEGMENT_START => "start",
                    TimingConstants.SEGMENT_NONE => "none",
                    _ => "segment"
                };
                string key = $"{who} loc {r.LocationId} occ {r.Occurrence}";
                string value = $"{kind} time {r.Time} chip {r.ChipTime} status {r.Status}";
                output[output.ContainsKey(key) ? $"{key} (again {Guid.NewGuid():N})" : key] = new(value, $"place {r.Place} gender {r.GenderPlace} age {r.AgePlace} division {r.DivisionPlace}");
            }
            return output;
        }

        private static List<string> Compare(Dictionary<string, Row> before, Dictionary<string, Row> after)
        {
            List<string> output = [];
            foreach (var (key, row) in before.OrderBy(b => b.Key))
            {
                if (!after.TryGetValue(key, out Row? now))
                {
                    output.Add($"gone:    {key}: {row.Value} {row.Places}");
                }
                else if (now.Value != row.Value)
                {
                    output.Add($"changed: {key}: {row.Value} -> {now.Value}");
                }
                else if (now.Places != row.Places)
                {
                    output.Add($"places:  {key}: {row.Value}: {row.Places} -> {now.Places}");
                }
            }
            foreach (var (key, row) in after.Where(a => !before.ContainsKey(a.Key)).OrderBy(a => a.Key))
            {
                output.Add($"new:     {key}: {row.Value} {row.Places}");
            }
            return output;
        }

        /// <summary>Scores an event the way TimingWorker does, until there's nothing left to do.</summary>
        private static void Score(SqLiteInterface db, Event ev)
        {
            IMainWindow window = FakeMainWindow.Create(out _);
            Type workerType = typeof(TimingWorker);
            object worker = workerType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                [typeof(IMainWindow), typeof(IdbInterface)])!.Invoke([window, db]);
            TimingDictionary dictionary = (TimingDictionary)workerType
                .GetField("Dictionary", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            workerType.GetMethod("RecalculateDictionaries", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(worker, [ev]);
            for (int pass = 0; pass < 3; pass++)
            {
                if (db.UnprocessedReadsExist(ev.Identifier) || Rescore.Unscored(ev, db, dictionary))
                {
                    DistanceRoutine.ProcessRace(ev, db, dictionary, window);
                }
                if (db.UnprocessedResultsExist(ev.Identifier))
                {
                    DistanceRoutine.ProcessPlacements(ev, db, dictionary);
                }
            }
        }
    }
}
