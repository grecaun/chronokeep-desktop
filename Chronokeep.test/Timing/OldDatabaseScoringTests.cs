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
    /// Scores every event in a folder of old databases again and compares it with what was scored at the time.
    /// Only runs when CHRONOKEEP_OLD_DATABASES is set to the folder. Each event is taken from the database with the
    /// most results for it, copied so the original isn't touched. Every difference is written to
    /// CHRONOKEEP_OLD_DATABASES_REPORT (or old-database-scoring.txt in the temp folder).
    /// </summary>
    public class OldDatabaseScoringTests
    {
        [Fact]
        public void OldDatabases_ScoreTheSameAsTheyDid()
        {
            string? folder = Environment.GetEnvironmentVariable("CHRONOKEEP_OLD_DATABASES");
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }
            string reportPath = Environment.GetEnvironmentVariable("CHRONOKEEP_OLD_DATABASES_REPORT")
                ?? Path.Combine(Path.GetTempPath(), "old-database-scoring.txt");
            // To look at one event: only events whose name has this in it, and every result and read for one bib.
            string? only = Environment.GetEnvironmentVariable("CHRONOKEEP_OLD_DATABASES_ONLY");
            string? dumpBib = Environment.GetEnvironmentVariable("CHRONOKEEP_OLD_DATABASES_BIB");
            string work = Path.Combine(Path.GetTempPath(), "chronokeep-old-databases", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            Globals.ErrorLogPath = Path.Combine(work, "error_log.txt");
            StringBuilder report = new();
            int compared = 0, different = 0;
            try
            {
                foreach (var (file, eventIds) in PickEvents(folder, only))
                {
                    string copy = Path.Combine(work, Path.GetFileName(file));
                    File.Copy(file, copy);
                    SqLiteInterface db;
                    try
                    {
                        db = new SqLiteInterface(copy);
                        db.Initialize(UpdateQuestions.For(copy));
                    }
                    catch (Exception ex)
                    {
                        report.AppendLine($"{Path.GetFileName(file)}: couldn't upgrade. {ex.Message}");
                        continue;
                    }
                    foreach (Event ev in db.GetEvents().Where(e => eventIds.Contains(e.Identifier)))
                    {
                        string name = $"{Path.GetFileName(file)} #{ev.Identifier} {ev.Date} {ev.YearCode} {ev.Name} (type {ev.EventType})";
                        try
                        {
                            Dictionary<string, Row> before = Snapshot(db, ev);
                            db.ResetTimingResultsEvent(ev.Identifier);
                            Score(db, ev);
                            Dictionary<string, Row> after = Snapshot(db, ev);
                            if (!string.IsNullOrEmpty(dumpBib))
                            {
                                report.AppendLine($"{name}: bib {dumpBib}");
                                foreach (TimeResult r in db.GetTimingResults(ev.Identifier).Where(r => r.Bib == dumpBib).OrderBy(r => r.SystemTime))
                                {
                                    report.AppendLine($"    result loc {r.LocationId} seg {r.SegmentId} occ {r.Occurrence} time {r.Time} read {r.ReadId}");
                                }
                                foreach (ChipRead r in db.GetChipReads(ev.Identifier).Where(r => r.ChipBib == dumpBib || r.ReadBib == dumpBib).OrderBy(r => r.Time))
                                {
                                    report.AppendLine($"    read {r.ReadId} loc {r.LocationId} status {r.Status} at {r.Time:HH:mm:ss.fff}");
                                }
                            }
                            compared++;
                            List<string> lines = Compare(before, after);
                            if (lines.Count > 0)
                            {
                                different++;
                                report.AppendLine($"{name}: {lines.Count} of {before.Count} differ");
                                foreach (string line in lines.Take(25))
                                {
                                    report.AppendLine($"    {line}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            different++;
                            report.AppendLine($"{name}: threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                        }
                    }
                    SQLiteConnection.ClearAllPools();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    try
                    {
                        File.Delete(copy);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
            finally
            {
                report.Insert(0, $"{compared} events scored again, {different} different.\n\n");
                File.WriteAllText(reportPath, report.ToString());
            }
        }

        /// <summary>For each event with results, the database with the most of them (the newest when that's a tie).</summary>
        private static List<(string File, HashSet<int> EventIds)> PickEvents(string folder, string? only)
        {
            Dictionary<(string, string), (string File, int Id, int Count, DateTime Written)> best = [];
            foreach (string file in Directory.GetFiles(folder, "*.sqlite"))
            {
                try
                {
                    using SQLiteConnection connection = new($"Data Source={file};Version=3;Read Only=True;FailIfMissing=True");
                    connection.Open();
                    using SQLiteCommand command = connection.CreateCommand();
                    command.CommandText = "SELECT e.event_id, e.event_name, e.event_date, (SELECT COUNT(*) FROM time_results r WHERE r.event_id=e.event_id) FROM events e;";
                    using SQLiteDataReader reader = command.ExecuteReader();
                    DateTime written = File.GetLastWriteTime(file);
                    while (reader.Read())
                    {
                        int count = reader.GetInt32(3);
                        if (count < 1)
                        {
                            continue;
                        }
                        if (!string.IsNullOrEmpty(only) && !reader.GetString(1).Contains(only, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        var key = (reader.GetString(1), reader.GetString(2));
                        if (!best.TryGetValue(key, out var current) || count > current.Count || (count == current.Count && written > current.Written))
                        {
                            best[key] = (file, reader.GetInt32(0), count, written);
                        }
                    }
                }
                catch (SQLiteException)
                {
                    // Too old to have results.
                }
            }
            return [.. best.Values.GroupBy(b => b.File).Select(g => (g.Key, g.Select(b => b.Id).ToHashSet()))];
        }

        private record Row(string Value, int Group, string Gender, bool Finish, int Place, int GenderPlace);

        // Each result by who it's for, where and which crossing. Results for people who've since been deleted are
        // left out: they were scored when they were in the race, and can't be now, which isn't a scoring change.
        private static Dictionary<string, Row> Snapshot(SqLiteInterface db, Event ev)
        {
            Dictionary<int, Participant> people = db.GetParticipants(ev.Identifier).ToDictionary(p => p.EventSpecific.Identifier);
            Dictionary<int, int> linked = db.GetDistances(ev.Identifier)
                .ToDictionary(d => d.Identifier, d => d.LinkedDistance > 0 ? d.LinkedDistance : d.Identifier);
            Dictionary<string, Row> output = [];
            foreach (TimeResult r in db.GetTimingResults(ev.Identifier))
            {
                Participant? person = null;
                if (r.EventSpecificId > 0 && !people.TryGetValue(r.EventSpecificId, out person))
                {
                    continue;
                }
                string who = person != null ? $"bib {r.Bib}" : $"chip {r.UnknownId}";
                string key = $"{who} loc {r.LocationId} seg {r.SegmentId} occ {r.Occurrence}";
                string value = $"time {r.Time} chip {r.ChipTime} dnf {r.IsDnf()} dns {r.IsDns()} type {r.Type}";
                int group = person == null ? -1 : linked.GetValueOrDefault(person.EventSpecific.DistanceIdentifier, person.EventSpecific.DistanceIdentifier);
                Row row = new(value, group, person?.Gender.ToLower() ?? "", r.SegmentId == TimingConstants.SEGMENT_FINISH, r.Place, r.GenderPlace);
                // Two results for the same crossing would be a problem of their own.
                output[output.ContainsKey(key) ? $"{key} (again {Guid.NewGuid():N})" : key] = row;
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
                    output.Add($"gone:    {key}: {row.Value} place {row.Place}");
                }
                else if (now.Value != row.Value)
                {
                    output.Add($"changed: {key}: {row.Value} -> {now.Value}");
                }
            }
            foreach (var (key, row) in after.Where(a => !before.ContainsKey(a.Key)).OrderBy(a => a.Key))
            {
                output.Add($"new:     {key}: {row.Value} place {row.Place}");
            }
            // The finishing order of everyone placed both times, overall and by gender. Place numbers themselves move
            // when someone ahead was deleted or edited after the race, so only the order is compared.
            List<(string Key, Row Before, Row After)> placed = [.. before
                .Where(b => b.Value.Finish && b.Value.Place > 0 && after.TryGetValue(b.Key, out Row? a) && a.Place > 0)
                .Select(b => (b.Key, b.Value, after[b.Key]))];
            OrderChanges(output, "overall", placed.GroupBy(p => $"{p.Before.Group}"), p => p.Place);
            OrderChanges(output, "gender", placed.GroupBy(p => $"{p.Before.Group} {p.Before.Gender}"), p => p.GenderPlace);
            return output;
        }

        private static void OrderChanges(List<string> output, string what, IEnumerable<IGrouping<string, (string Key, Row Before, Row After)>> groups, Func<Row, int> place)
        {
            foreach (var group in groups)
            {
                var ordered = group.OrderBy(p => place(p.Before)).ThenBy(p => place(p.After)).ToList();
                for (int i = 1; i < ordered.Count; i++)
                {
                    if (place(ordered[i].After) < place(ordered[i - 1].After))
                    {
                        output.Add($"order:   {what} {group.Key}: {ordered[i - 1].Key} was {place(ordered[i - 1].Before)} now {place(ordered[i - 1].After)}, {ordered[i].Key} was {place(ordered[i].Before)} now {place(ordered[i].After)} ({ordered[i - 1].After.Value} / {ordered[i].After.Value})");
                    }
                }
            }
        }

        /// <summary>Scores an event the way TimingWorker does, until there's nothing left to do.</summary>
        private static void Score(SqLiteInterface db, Event ev)
        {
            IMainWindow window = FakeMainWindow.Create(out _);
            Type workerType = typeof(TimingWorker);
            object worker = workerType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
                [typeof(IMainWindow), typeof(Chronokeep.Database.IdbInterface)])!.Invoke([window, db]);
            TimingDictionary dictionary = (TimingDictionary)workerType
                .GetField("Dictionary", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            workerType.GetMethod("RecalculateDictionaries", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(worker, [ev]);
            for (int pass = 0; pass < 3; pass++)
            {
                if (db.UnprocessedReadsExist(ev.Identifier) || Rescore.Unscored(ev, db, dictionary))
                {
                    switch (ev.EventType)
                    {
                        case TimingConstants.EVENT_TYPE_TIME:
                            TimeRoutine.ProcessRace(ev, db, dictionary, window);
                            break;
                        case TimingConstants.EVENT_TYPE_BACKYARD_ULTRA:
                            BackyardUltraRoutine.ProcessRace(ev, db, dictionary, window);
                            break;
                        case TimingConstants.EVENT_TYPE_MIXED:
                            DistanceRoutine.ProcessRace(ev, db, dictionary, window);
                            TimeRoutine.ProcessRace(ev, db, dictionary, window);
                            break;
                        default:
                            DistanceRoutine.ProcessRace(ev, db, dictionary, window);
                            break;
                    }
                }
                if (db.UnprocessedResultsExist(ev.Identifier))
                {
                    switch (ev.EventType)
                    {
                        case TimingConstants.EVENT_TYPE_TIME:
                            TimeRoutine.ProcessLapTimes(ev, db);
                            TimeRoutine.ProcessPlacements(ev, db, dictionary);
                            break;
                        case TimingConstants.EVENT_TYPE_BACKYARD_ULTRA:
                            BackyardUltraRoutine.ProcessPlacements(ev, db, dictionary);
                            break;
                        case TimingConstants.EVENT_TYPE_MIXED:
                            DistanceRoutine.ProcessPlacements(ev, db, dictionary);
                            TimeRoutine.ProcessLapTimes(ev, db);
                            TimeRoutine.ProcessPlacements(ev, db, dictionary);
                            break;
                        default:
                            DistanceRoutine.ProcessPlacements(ev, db, dictionary);
                            break;
                    }
                }
            }
        }
    }
}
