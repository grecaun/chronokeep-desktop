using Chronokeep.Helpers;
using Chronokeep.Database;
using Chronokeep.Database.SQLite;
using Chronokeep.Objects;
using System.Data.SQLite;

namespace Chronokeep.Test.Database
{
    /// <summary>
    /// Builds databases as they looked at older versions (by undoing the later upgrade steps on a
    /// fresh database) and checks that opening them upgrades them to the current version.
    /// </summary>
    public class UpgradeTests : DatabaseTestBase
    {
        private const int CurrentVersion = 85;

        private void SetVersion(int version)
            => Exec($"UPDATE settings SET value='{version}' WHERE setting='{Constants.Settings.DATABASE_VERSION}';");

        private bool ColumnExists(string table, string column)
            => Convert.ToInt64(Scalar($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}';")) == 1;

        private bool TableExists(string table) => Count("sqlite_master", $"type='table' AND name='{table}'") == 1;

        private int StoredVersion() => int.Parse(Db.GetAppSetting(Constants.Settings.DATABASE_VERSION)!.Value);

        /// <summary>Opens the database the way the app does at startup.</summary>
        private SqLiteInterface Reopen()
        {
            SqLiteInterface db = new(DbPath);
            db.Initialize(UpdateQuestions.For(DbPath));
            return db;
        }

        /// <summary>Sets an event up the way older versions did when its distances shared segments.</summary>
        private void Share(Event e) => Exec($"UPDATE events SET event_distance_specific_segments=0 WHERE event_id={e.Identifier};");

        /// <summary>Undoes upgrade step 84 (times in UTC).</summary>
        private void DowngradeTo84()
        {
            foreach (Event e in Db.GetEvents())
            {
                using SQLiteConnection connection = new($"Data Source={DbPath};Version=3;Foreign Keys=False");
                connection.Open();
                SavedTimes.ShiftReads(e.Identifier, SavedTimes.Offset(e.Identifier, connection), connection);
                Exec($"UPDATE events SET event_start_time_seconds={e.StartSeconds}, event_start_time_milliseconds={e.StartMilliseconds} WHERE event_id={e.Identifier};");
            }
            Exec("ALTER TABLE events DROP COLUMN event_time_zone;" +
                $"UPDATE settings SET value='63' WHERE setting='{Constants.Settings.MINIMUM_COMPATIBLE_DATABASE}';");
        }

        /// <summary>Undoes upgrade steps 83 and 84 (83 is alarms for winners).</summary>
        private void DowngradeTo83()
        {
            DowngradeTo84();
            foreach (string table in new[] { "event", "distance" })
            {
                foreach (string column in new[] { "overall_winner_alarms", "age_group_winner_alarms", "winner_alarms_double_dip" })
                {
                    Exec($"ALTER TABLE {table}s DROP COLUMN {table}_{column};");
                }
            }
        }

        /// <summary>Undoes upgrade steps 81 to 84 (81 is more than one loop at a location, and 82 needs no undo).</summary>
        private void DowngradeTo81()
        {
            DowngradeTo83();
            Exec(
            "DROP INDEX idx_segment_crossing;" +
            Update.CreateSegmentsTable("segments_old").Replace("loop_count INTEGER NOT NULL DEFAULT 0", "loop_count INTEGER NOT NULL DEFAULT 0," +
                "UNIQUE (event_id, distance_id, location_id, location_occurance, segment_type, parent_segment_id) ON CONFLICT IGNORE") +
            "INSERT INTO segments_old SELECT * FROM segments;" +
            "DROP TABLE segments;" +
            "ALTER TABLE segments_old RENAME TO segments;" +
            "CREATE INDEX idx_segment_id ON segments(segment_id);");
        }

        /// <summary>Undoes upgrade steps 79 to 81 (79 and 80 are courses drawn on the map, then sharing them).</summary>
        private void DowngradeTo79()
        {
            DowngradeTo81();
            Exec("DROP TABLE courses; DROP TABLE distance_courses;");
        }

        /// <summary>Undoes upgrade steps 78 and 79 (78 is loop segments, and the loop each result was in).</summary>
        private void DowngradeTo78()
        {
            DowngradeTo79();
            Exec(
            "CREATE TABLE segments_old (" +
            "segment_id INTEGER PRIMARY KEY," +
            "event_id INTEGER NOT NULL REFERENCES events(event_id)," +
            "distance_id INTEGER DEFAULT -1," +
            "location_id INTEGER DEFAULT -1," +
            "location_occurance INTEGER DEFAULT 1," +
            "name VARCHAR DEFAULT ''," +
            "distance_segment DECIMAL (10,2) DEFAULT 0.0," +
            "distance_cumulative DECIMAL (10,2) DEFAULT 0.0," +
            "distance_unit INTEGER DEFAULT 0," +
            "gps VARCHAR NOT NULL DEFAULT ''," +
            "map_link VARCHAR NOT NULL DEFAULT ''," +
            "UNIQUE (event_id, distance_id, location_id, location_occurance) ON CONFLICT IGNORE);" +
            "INSERT INTO segments_old SELECT segment_id, event_id, distance_id, location_id, location_occurance, name, " +
            "distance_segment, distance_cumulative, distance_unit, gps, map_link FROM segments;" +
            "DROP TABLE segments;" +
            "ALTER TABLE segments_old RENAME TO segments;" +
            "CREATE INDEX idx_segment_id ON segments(segment_id);" +
            "ALTER TABLE time_results DROP COLUMN timeresult_loop;");
        }

        /// <summary>Undoes upgrade steps 76 and 78 (each distance's scoring type, and loops).</summary>
        private void DowngradeTo76()
        {
            DowngradeTo78();
            Exec("ALTER TABLE distances DROP COLUMN distance_scoring_type;");
        }

        /// <summary>Undoes upgrade steps 75 and 76 (75 is the Runsignup registration schema; birthdates need no undo).</summary>
        private void DowngradeTo75()
        {
            DowngradeTo76();
            Exec(
            "DROP TABLE registration_distances;" +
            "ALTER TABLE events DROP COLUMN registration_api_id;" +
            "ALTER TABLE events DROP COLUMN registration_race_id;" +
            "ALTER TABLE events DROP COLUMN registration_comment_fields;" +
            "ALTER TABLE eventspecific DROP COLUMN eventspecific_external_id;" +
            "ALTER TABLE eventspecific DROP COLUMN eventspecific_removed;");
        }

        /// <summary>Undoes upgrade steps 74 and 75 (74 adds event_use_male_female).</summary>
        private void DowngradeTo74()
        {
            DowngradeTo75();
            Exec("ALTER TABLE events DROP COLUMN event_use_male_female;");
        }

        /// <summary>Undoes upgrade steps 63 through 74 so the schema matches version 63.</summary>
        private void DowngradeTo63()
        {
            DowngradeTo74();
            Exec(
                // 71: chronoclocks
                "DROP TABLE chronoclocks;" +
                // 70
                "ALTER TABLE events DROP COLUMN event_start_max_occurrences;" +
                // 69
                "ALTER TABLE eventspecific DROP COLUMN eventspecific_uploaded_version;" +
                "ALTER TABLE eventspecific DROP COLUMN eventspecific_version;" +
                // 68
                "ALTER TABLE time_results DROP COLUMN timeresult_division_place;" +
                "ALTER TABLE eventspecific DROP COLUMN eventspecific_division;" +
                // 67
                "ALTER TABLE distances DROP COLUMN distance_certification;" +
                // 66
                "ALTER TABLE distances DROP COLUMN distance_upload_results;" +
                "ALTER TABLE events DROP COLUMN event_upload_specific_distance_results;" +
                // 65: indexes
                "DROP INDEX idx_event_id; DROP INDEX idx_segment_id; DROP INDEX idx_location_id;" +
                "DROP INDEX idx_chipread_id; DROP INDEX idx_participant_id; DROP INDEX idx_distance_id;" +
                // 64
                "DROP TABLE sms_subscriptions;" +
                "DROP TABLE sms_alert;" +
                "CREATE TABLE sms_alert(event_id INTEGER NOT NULL REFERENCES events(event_id), " +
                "eventspecific_id INTEGER NOT NULL REFERENCES eventspecific(eventspecific_id), UNIQUE(event_id, eventspecific_id));" +
                "ALTER TABLE segments DROP COLUMN map_link;" +
                "ALTER TABLE segments DROP COLUMN gps;" +
                "ALTER TABLE events DROP COLUMN event_days_allowed;" +
                // 63
                "ALTER TABLE events DROP COLUMN event_age_groups_as_divisions;");
        }

        [Fact]
        public void Version76_GivesEachDistanceItsEventsScoringType()
        {
            Event timed = AddEvent("Timed");
            timed.EventType = Constants.Timing.EVENT_TYPE_TIME;
            Db.UpdateEvent(timed);
            int distanceId = Db.AddDistance(new Distance("6 Hour", timed.Identifier));
            DowngradeTo76();
            SetVersion(76);

            SqLiteInterface upgraded = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal(Constants.Timing.EVENT_TYPE_TIME, upgraded.GetDistance(distanceId)!.ScoringType);
        }

        private int SegmentUnit(string name) => Convert.ToInt32(Scalar($"SELECT distance_unit FROM segments WHERE name='{name}';"));

        [Fact]
        public void Version77_PutsEachDistancesSegmentsInTheUnitMostOfThemUse()
        {
            Event e = AddEvent();
            Distance laps = AddDistance(e.Identifier);
            laps.DistanceUnit = Constants.Distances.KILOMETERS;
            Db.UpdateDistance(laps);
            Distance other = AddDistance(e.Identifier, "Other");
            other.DistanceUnit = Constants.Distances.KILOMETERS;
            Db.UpdateDistance(other);
            Db.AddSegments([
                new Segment(e.Identifier, laps.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 55, Constants.Distances.KILOMETERS, "55k", "", ""),
                new Segment(e.Identifier, laps.Identifier, Constants.Timing.LOCATION_FINISH, 2, 0, 60, Constants.Distances.MILES, "60k", "", ""),
                new Segment(e.Identifier, laps.Identifier, Constants.Timing.LOCATION_FINISH, 3, 0, 65, Constants.Distances.KILOMETERS, "65k", "", ""),
                new Segment(e.Identifier, laps.Identifier, Constants.Timing.LOCATION_FINISH, 4, 0, 0, Constants.Distances.UNKNOWN, "No unit", "", ""),
                // Tied, so the distance's own unit is used.
                new Segment(e.Identifier, other.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 5, Constants.Distances.MILES, "Other 5", "", ""),
                new Segment(e.Identifier, other.Identifier, Constants.Timing.LOCATION_FINISH, 2, 0, 10, Constants.Distances.KILOMETERS, "Other 10", "", ""),
            ]);
            DowngradeTo78();
            SetVersion(77);

            Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal(Constants.Distances.KILOMETERS, SegmentUnit("55k"));
            Assert.Equal(Constants.Distances.KILOMETERS, SegmentUnit("60k"));
            Assert.Equal(Constants.Distances.KILOMETERS, SegmentUnit("65k"));
            Assert.Equal(Constants.Distances.UNKNOWN, SegmentUnit("No unit"));
            Assert.Equal(Constants.Distances.KILOMETERS, SegmentUnit("Other 5"));
            Assert.Equal(Constants.Distances.KILOMETERS, SegmentUnit("Other 10"));
        }

        private (Event Race, List<DateTime> Reads) AddOldRace(DateTime start, string name = "Race")
        {
            Event e = new() { Name = name, Date = EventDates.From(start), YearCode = "2026", StartSeconds = (long)start.TimeOfDay.TotalSeconds };
            e.Identifier = Db.AddEvent(e);
            List<DateTime> reads = [start, start.AddMinutes(20), start.AddMinutes(80), start.AddHours(10)];
            Db.AddChipReads([.. reads.Select(x => new ChipRead(e.Identifier, Constants.Timing.LOCATION_FINISH, "C1", x))]);
            return (e, reads);
        }

        private static List<UpdateQuestion> Answer(List<UpdateQuestion> questions, params (int EventId, string Zone)[] answers)
        {
            foreach ((int id, string zone) in answers)
            {
                questions.OfType<TimeZoneQuestion>().Single().Events.Single(x => x.EventId == id).TimeZone = zone;
            }
            return questions;
        }

        [Fact]
        public void Version84_ChangesTimesToUTCFromEachEventsTimeZone()
        {
            // The clocks change during this one in New York, and not in Tokyo.
            (Event york, List<DateTime> yorkReads) = AddOldRace(new(2026, 10, 31, 20, 0, 0), "York");
            (Event tokyo, List<DateTime> tokyoReads) = AddOldRace(new(2026, 6, 15, 8, 0, 0), "Tokyo");
            DowngradeTo84();
            SetVersion(84);
            List<UpdateQuestion> answers = UpdateQuestions.For(DbPath);
            Assert.Equal([("Tokyo", "08:00:00", TimeZones.Computer), ("York", "20:00:00", TimeZones.Computer)],
                Assert.IsType<TimeZoneQuestion>(Assert.Single(answers)).Events.Select(x => (x.Name, x.Start, x.TimeZone)));

            SqLiteInterface db = new(DbPath);
            db.Initialize(Answer(answers, (york.Identifier, "America/New_York"), (tokyo.Identifier, "Asia/Tokyo")));

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal("85", Db.GetAppSetting(Constants.Settings.MINIMUM_COMPATIBLE_DATABASE)!.Value);
            Assert.Empty(UpdateQuestions.For(DbPath));
            Assert.Equal(24 * 3600, Convert.ToInt32(Scalar($"SELECT event_start_time_seconds FROM events WHERE event_id={york.Identifier};")));
            Assert.Equal(-1 * 3600, Convert.ToInt32(Scalar($"SELECT event_start_time_seconds FROM events WHERE event_id={tokyo.Identifier};")));
            foreach ((Event race, List<DateTime> reads) in new[] { (york, yorkReads), (tokyo, tokyoReads) })
            {
                Assert.Equal(race.StartSeconds, db.GetEvent(race.Identifier)!.StartSeconds);
                Assert.Equal(reads, db.GetChipReads(race.Identifier).Select(x => x.Time).Order());
            }
        }

        [Fact]
        public void Version84_KeepsTheTimeFromTheStartWhenTheClocksSkippedIt()
        {
            // There was no 2:30 in New York that day, so it can only have been timed by a computer set to somewhere else.
            (Event e, List<DateTime> reads) = AddOldRace(new(2026, 3, 8, 2, 30, 0));
            DowngradeTo84();
            SetVersion(84);

            SqLiteInterface db = new(DbPath);
            db.Initialize(Answer(UpdateQuestions.For(DbPath), (e.Identifier, "America/New_York")));

            DateTime start = RaceClock.StartOf(db.GetEvent(e.Identifier)!)!.Value;
            Assert.Equal(reads.Select(x => x - reads[0]), db.GetChipReads(e.Identifier).Select(x => x.Time - start).Order());
        }

        [Fact]
        public void Version84_IsntChangedWithoutAnAnswer()
        {
            AddOldRace(new(2026, 6, 15, 8, 0, 0));
            DowngradeTo84();
            SetVersion(84);

            Assert.Throws<InvalidOperationException>(() => new SqLiteInterface(DbPath).Initialize());

            Assert.Equal(84, StoredVersion());
            Assert.False(ColumnExists("events", "event_time_zone"));
        }

        [Fact]
        public void Version81_KeepsSegmentsAndLetsLoopsShareALocation()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Segment Loop(string name) => new(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 2, 0, Constants.Distances.MILES, name, "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 3,
            };
            int loop = Db.AddSegment(Loop("Big"));
            int point = Db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 1, Constants.Distances.MILES, "Point", "gps", "map") { ParentId = loop });
            DowngradeTo81();
            SetVersion(81);

            SqLiteInterface upgraded = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal([(loop, "Big", 3, Constants.Timing.SEGMENT_NO_PARENT, ""), (point, "Point", 0, loop, "gps")],
                upgraded.GetSegments(e.Identifier).Select(s => (s.Identifier, s.Name, s.LoopCount, s.ParentId, s.Gps)));
            int small = upgraded.AddSegment(Loop("Small"));
            Assert.NotEqual(loop, small);
            // Anything else still can't be the same crossing.
            Assert.Equal(point, upgraded.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 1, Constants.Distances.MILES, "Again", "", "") { ParentId = loop }));
            Assert.Equal(3, upgraded.GetSegments(e.Identifier).Count);
        }

        [Fact]
        public void Version80_KeepsCoursesAndGivesThemOwners()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier), without = AddDistance(e.Identifier, "Other");
            DowngradeTo83();
            Exec("DROP TABLE courses; DROP TABLE distance_courses; CREATE TABLE courses (event_id INTEGER NOT NULL, distance_id INTEGER NOT NULL, " +
                "course_gpx VARCHAR NOT NULL DEFAULT '', UNIQUE (event_id, distance_id) ON CONFLICT REPLACE);" +
                $"INSERT INTO courses VALUES ({e.Identifier}, {d.Identifier}, 'drawn');");
            SetVersion(80);

            SqLiteInterface db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Course kept = Assert.Single(db.GetCourses(e.Identifier));
            Assert.Equal((d.Identifier, "drawn", e.Identifier, false), (kept.DistanceId, kept.Gpx, kept.OwnerEventId, kept.IsShared));
            db.ShareCourse(kept.Identifier, e.Identifier, without.Identifier);
            Assert.Equal(2, db.GetCourses(e.Identifier).Count);
        }

        [Fact]
        public void Version78_KeepsSegmentsAndAddsLoops()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Db.AddSegments([new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 3, Constants.Distances.MILES, "Mile 3", "", "")]);
            DowngradeTo78();
            SetVersion(78);

            SqLiteInterface db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Segment kept = Assert.Single(db.GetSegments(e.Identifier));
            Assert.Equal(("Mile 3", Constants.Timing.SEGMENT_TYPE_NORMAL, Constants.Timing.SEGMENT_NO_PARENT, 0), (kept.Name, kept.Type, kept.ParentId, kept.LoopCount));
            Assert.True(ColumnExists("time_results", "timeresult_loop"));
            // A loop and a point in it can use the same reader and occurrence as a normal segment.
            int loop = db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 5, 3, Constants.Distances.MILES, "Loop", "", "")
            {
                Type = Constants.Timing.SEGMENT_TYPE_LOOP,
                LoopCount = 2,
            });
            db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 1, Constants.Distances.MILES, "In loop", "", "") { ParentId = loop });
            List<Segment> all = db.GetSegments(e.Identifier);
            Assert.Equal(3, all.Count);
            Assert.Equal((Constants.Timing.SEGMENT_TYPE_LOOP, 2), (all.Single(x => x.Name == "Loop").Type, all.Single(x => x.Name == "Loop").LoopCount));
            Assert.Equal(loop, all.Single(x => x.Name == "In loop").ParentId);
        }

        [Fact]
        public void Version77_LeavesSegmentsInOneUnitAlone()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Db.AddSegments([
                new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 0, 3, Constants.Distances.MILES, "Mile 3", "", ""),
                new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 2, 0, 6, Constants.Distances.MILES, "Mile 6", "", ""),
            ]);
            DowngradeTo78();
            SetVersion(77);

            Reopen();

            Assert.Equal(Constants.Distances.MILES, SegmentUnit("Mile 3"));
            Assert.Equal(Constants.Distances.MILES, SegmentUnit("Mile 6"));
        }

        private void AddResult(int eventId, int eventSpecificId, int occurrence, int segmentId, string unknown = "") => Exec(
            "INSERT INTO time_results (event_id, eventspecific_id, location_id, segment_id, timeresult_occurance, timeresult_time, timeresult_chiptime, timeresult_unknown_id) " +
            $"VALUES ({eventId}, {eventSpecificId}, {Constants.Timing.LOCATION_FINISH}, {segmentId}, {occurrence}, '0:10:00.000', '0:10:00.000', '{unknown}');");

        private int ResultSegment(int eventId, int eventSpecificId, int occurrence, string unknown = "") => Convert.ToInt32(Scalar(
            $"SELECT segment_id FROM time_results WHERE event_id={eventId} AND eventspecific_id={eventSpecificId} AND timeresult_occurance={occurrence} AND timeresult_unknown_id='{unknown}';"));

        private static Segment Shared(int eventId, int occurrence, string name, int distanceId = -1) =>
            new(eventId, distanceId, Constants.Timing.LOCATION_FINISH, occurrence, 1.5, 3, Constants.Distances.MILES, name, "45,-122", "https://example.com");

        [Fact]
        public void Opening_GivesEachDistanceACopyOfTheSharedSegments()
        {
            Event e = AddEvent();
            Distance half = AddDistance(e.Identifier, "Half");
            Distance full = AddDistance(e.Identifier, "Full");
            Distance early = AddDistance(e.Identifier, "Half Early");
            early.LinkedDistance = half.Identifier;
            Db.UpdateDistance(early);
            int lap = Db.AddSegment(Shared(e.Identifier, 1, "Lap"));
            Segment loopSegment = Shared(e.Identifier, 2, "Loop");
            loopSegment.Type = Constants.Timing.SEGMENT_TYPE_LOOP;
            loopSegment.LoopCount = 3;
            int loop = Db.AddSegment(loopSegment);
            Segment inside = Shared(e.Identifier, 1, "In loop");
            inside.ParentId = loop;
            int point = Db.AddSegment(inside);
            Participant a = AddParticipant(e.Identifier, half, "1", first: "A");
            Participant b = AddParticipant(e.Identifier, full, "2", first: "B");
            Participant c = AddParticipant(e.Identifier, early, "3", first: "C");
            foreach (Participant p in new[] { a, b, c })
            {
                AddResult(e.Identifier, p.EventSpecific.Identifier, 1, lap);
                AddResult(e.Identifier, p.EventSpecific.Identifier, 2, point);
                AddResult(e.Identifier, p.EventSpecific.Identifier, 3, Constants.Timing.SEGMENT_FINISH);
            }
            AddResult(e.Identifier, Constants.Timing.TIMERESULT_DUMMYPERSON, 1, lap, "Chip:X");
            Share(e);

            SqLiteInterface db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            // Older versions show each distance's own segments too.
            Assert.Equal(1, Count("events", $"event_id={e.Identifier} AND event_distance_specific_segments=1"));
            List<Segment> segments = db.GetSegments(e.Identifier);
            // The linked distance uses the half's.
            Assert.Equal(6, segments.Count);
            foreach (Distance d in new[] { half, full })
            {
                List<Segment> own = [.. segments.Where(s => s.DistanceId == d.Identifier)];
                Assert.Equal(["In loop", "Lap", "Loop"], own.Select(s => s.Name).Order());
                Assert.Equal(own.Single(s => s.IsLoop).Identifier, own.Single(s => s.Name == "In loop").ParentId);
                Assert.Equal(3, own.Single(s => s.IsLoop).LoopCount);
                Segment copied = own.Single(s => s.Name == "Lap");
                Assert.Equal((1.5, 3.0, Constants.Distances.MILES, "45,-122", "https://example.com", 1),
                    (copied.SegmentDistance, copied.CumulativeDistance, copied.DistanceUnit, copied.Gps, copied.MapLink, copied.Occurrence));
            }
            foreach ((Participant p, Distance d) in new[] { (a, half), (b, full), (c, half) })
            {
                int Own(string name) => segments.Single(s => s.DistanceId == d.Identifier && s.Name == name).Identifier;
                Assert.Equal(Own("Lap"), ResultSegment(e.Identifier, p.EventSpecific.Identifier, 1));
                Assert.Equal(Own("In loop"), ResultSegment(e.Identifier, p.EventSpecific.Identifier, 2));
                Assert.Equal(Constants.Timing.SEGMENT_FINISH, ResultSegment(e.Identifier, p.EventSpecific.Identifier, 3));
            }
            // Opening it again doesn't copy them again.
            Assert.Equal(segments.Select(x => x.Identifier), Reopen().GetSegments(e.Identifier).Select(x => x.Identifier));
            // It can't be told which distance a chip nobody has is in.
            Assert.Equal(Constants.Timing.SEGMENT_NONE, ResultSegment(e.Identifier, Constants.Timing.TIMERESULT_DUMMYPERSON, 1, "Chip:X"));
        }

        [Fact]
        public void Opening_WithOneDistanceKeepsTheSegmentsOfChipsNobodyHas()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            int lap = Db.AddSegment(Shared(e.Identifier, 1, "Lap"));
            AddResult(e.Identifier, Constants.Timing.TIMERESULT_DUMMYPERSON, 1, lap, "Chip:X");
            Share(e);

            Segment copied = Assert.Single(Reopen().GetSegments(e.Identifier));

            Assert.Equal(d.Identifier, copied.DistanceId);
            Assert.Equal(copied.Identifier, ResultSegment(e.Identifier, Constants.Timing.TIMERESULT_DUMMYPERSON, 1, "Chip:X"));
        }

        [Fact]
        public void Opening_LeavesSegmentsThatArentSharedAlone()
        {
            Event own = AddEvent("Own");
            Distance d = AddDistance(own.Identifier);
            int kept = Db.AddSegment(Shared(own.Identifier, 1, "Kept", d.Identifier));
            Db.AddSegment(Shared(own.Identifier, 1, "Never used"));
            Event sharing = AddEvent("Sharing");
            Distance other = AddDistance(sharing.Identifier);
            Db.AddSegment(Shared(sharing.Identifier, 1, "Shared"));
            Db.AddSegment(Shared(sharing.Identifier, 1, "Replaced", other.Identifier));
            int leftover = Db.AddSegment(Shared(sharing.Identifier, 2, "Leftover", other.Identifier));
            Share(sharing);

            SqLiteInterface db = Reopen();

            Assert.Equal(kept, Assert.Single(db.GetSegments(own.Identifier)).Identifier);
            Assert.Equal(["Leftover", "Shared"], db.GetSegments(sharing.Identifier).Select(s => s.Name).Order());
            Assert.Equal(leftover, db.GetSegments(sharing.Identifier).Single(s => s.Name == "Leftover").Identifier);
        }

        [Fact]
        public void CurrentDatabase_IsNotChanged()
        {
            Assert.Equal(CurrentVersion, StoredVersion());
            Reopen();
            Assert.Equal(CurrentVersion, StoredVersion());
        }

        /// <summary>Stores a birthday exactly as given, bypassing the app's normalization, like an older version would.</summary>
        private void SetRawBirthday(int participantId, string? birthday)
            => Exec($"UPDATE participants SET participant_birthday={(birthday == null ? "NULL" : $"'{birthday}'")} WHERE participant_id={participantId};");

        private string? RawBirthday(int participantId)
            => Scalar($"SELECT participant_birthday FROM participants WHERE participant_id={participantId};") as string;

        [Theory]
        [InlineData("en-US", "6/15/2026")]
        [InlineData("en-GB", "15/06/2026")]
        [InlineData("de-DE", "15.06.2026")]
        [InlineData("fi-FI", "15.6.2026")]
        public void Version75_RewritesEventDatesWrittenInTheComputersFormat(string culture, string stored)
        {
            Event e = AddEvent();
            DowngradeTo75();
            SetVersion(75);
            Exec($"UPDATE events SET event_date='{stored}' WHERE event_id={e.Identifier};");

            Timing.CultureScope.In(culture, () => Reopen());

            Assert.Equal("2026/06/15", Scalar($"SELECT event_date FROM events WHERE event_id={e.Identifier};") as string);
        }

        [Fact]
        public void Version75_RewritesParticipantBirthdatesAsYearMonthDay()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Participant slashed = AddParticipant(e.Identifier, d, "1", first: "Slash");
            Participant unpadded = AddParticipant(e.Identifier, d, "2", first: "Unpadded");
            Participant timestamped = AddParticipant(e.Identifier, d, "3", first: "Stamp");
            Participant iso = AddParticipant(e.Identifier, d, "4", first: "Iso");
            Participant blank = AddParticipant(e.Identifier, d, "5", first: "Blank");
            Participant junk = AddParticipant(e.Identifier, d, "6", first: "Junk");
            SetRawBirthday(slashed.Identifier, "1990-03-04");
            SetRawBirthday(unpadded.Identifier, "1990/3/4");
            SetRawBirthday(timestamped.Identifier, "1985-07-08 00:00:00");
            SetRawBirthday(iso.Identifier, "2001-12-31");
            SetRawBirthday(blank.Identifier, "");
            SetRawBirthday(junk.Identifier, "unknown");
            DowngradeTo75();
            SetVersion(75);

            Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal("1990/03/04", RawBirthday(slashed.Identifier));
            Assert.Equal("1990/03/04", RawBirthday(unpadded.Identifier));
            Assert.Equal("1985/07/08", RawBirthday(timestamped.Identifier));
            Assert.Equal("2001/12/31", RawBirthday(iso.Identifier));
            Assert.Equal("", RawBirthday(blank.Identifier));
            Assert.Equal("unknown", RawBirthday(junk.Identifier));
            Assert.Equal("1901/01/01", RawBirthday(0));
        }

        [Fact]
        public void Version75_MergesTwoRowsForOnePersonThatOnlyDifferedInDateFormat()
        {
            Event first = AddEvent("First Race");
            Event second = AddEvent("Second Race");
            Distance d1 = AddDistance(first.Identifier);
            Distance d2 = AddDistance(second.Identifier);
            Participant kept = AddParticipant(first.Identifier, d1, "1", birthday: "1990-01-02");
            // Same name, street and zip; stored by an older version as 1990/1/2, so it was a separate row.
            Participant duplicate = AddParticipant(second.Identifier, d2, "2", birthday: "1991-05-05");
            SetRawBirthday(duplicate.Identifier, "1990/1/2");
            Assert.NotEqual(kept.Identifier, duplicate.Identifier);
            DowngradeTo75();
            SetVersion(75);

            Reopen();

            Assert.Equal(1, Count("participants", "participant_first='Jane'"));
            Assert.Equal("1990/01/02", RawBirthday(kept.Identifier));
            Assert.Equal(0, Count("participants", $"participant_id={duplicate.Identifier}"));
            Assert.Equal(2, Count("eventspecific", $"participant_id={kept.Identifier}"));
            Assert.Equal(1, Count("eventspecific", $"participant_id={kept.Identifier} AND event_id={second.Identifier}"));
        }

        [Fact]
        public void Version75_KeepsTheRowAlreadyInTheStoredFormatWhenMerging()
        {
            Event e = AddEvent();
            Event other = AddEvent("Other");
            Distance d = AddDistance(e.Identifier);
            Distance d2 = AddDistance(other.Identifier);
            Participant oldFormat = AddParticipant(e.Identifier, d, "1", birthday: "1980-01-01");
            Participant newFormat = AddParticipant(other.Identifier, d2, "2", birthday: "1990-01-02");
            SetRawBirthday(oldFormat.Identifier, "1990-01-02");
            DowngradeTo75();
            SetVersion(75);

            Reopen();

            Assert.Equal(0, Count("participants", $"participant_id={oldFormat.Identifier}"));
            Assert.Equal("1990/01/02", RawBirthday(newFormat.Identifier));
            Assert.Equal(2, Count("eventspecific", $"participant_id={newFormat.Identifier}"));
        }

        [Fact]
        public void Version75_DoesNotMergeRowsWithANullZip()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Participant a = AddParticipant(e.Identifier, d, "1", birthday: "1990-01-02");
            Participant b = AddParticipant(e.Identifier, d, "2", birthday: "1970-01-01");
            Exec($"UPDATE participants SET participant_zip=NULL WHERE participant_id IN ({a.Identifier},{b.Identifier});");
            SetRawBirthday(b.Identifier, "1990-1-2");
            DowngradeTo75();
            SetVersion(75);

            Reopen();

            Assert.Equal("1990/01/02", RawBirthday(a.Identifier));
            Assert.Equal("1990/01/02", RawBirthday(b.Identifier));
        }

        [Fact]
        public void Version75_AddsTheRunsignupSchemaWithDefaultsForExistingRows()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            Participant p = AddParticipant(e.Identifier, d, "1");
            DowngradeTo75();
            SetVersion(75);

            Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.True(TableExists("registration_distances"));
            foreach (string column in new[] { "registration_api_id", "registration_race_id", "registration_comment_fields" })
            {
                Assert.True(ColumnExists("events", column), column);
            }
            Assert.True(ColumnExists("eventspecific", "eventspecific_external_id"));
            Assert.True(ColumnExists("eventspecific", "eventspecific_removed"));
            Event upgraded = Db.GetEvent(e.Identifier)!;
            Assert.Equal(Constants.ApiConstants.NULL_ID, upgraded.RegistrationApiId);
            Assert.Equal("", upgraded.RegistrationRaceId);
            Assert.False(upgraded.IsRegistrationLinked);
            Participant upgradedRunner = Assert.Single(Db.GetParticipants(e.Identifier));
            Assert.Equal("", upgradedRunner.EventSpecific.ExternalId);
            Assert.False(upgradedRunner.EventSpecific.IsRemoved);
            Assert.Equal(p.EventSpecific.Identifier, upgradedRunner.EventSpecific.Identifier);
        }

        [Fact]
        public void Version74_UpgradesToCurrent()
        {
            DowngradeTo74();
            SetVersion(74);

            Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.True(ColumnExists("events", "event_use_male_female"));
        }

        [Fact]
        public void Version73_ClearsOldPlaceholderBibsAndChips()
        {
            var e = AddEvent();
            var d = AddDistance(e.Identifier);
            var p = AddParticipant(e.Identifier, d, "1");
            Exec($"UPDATE eventspecific SET eventspecific_bib='-1' WHERE eventspecific_id={p.EventSpecific.Identifier};" +
                 $"INSERT INTO chipreads (event_id, location_id, read_chipnumber, read_seconds, read_milliseconds, read_antenna, read_reader, " +
                 $"read_box, read_logindex, read_rssi, read_isrewind, read_readertime, read_starttime, read_time_seconds, read_time_milliseconds, read_bib) " +
                 $"VALUES ({e.Identifier}, -2, '-1', 1, 0, 0, '', '', 0, 0, 0, '', 0, 1, 0, '-1');");
            DowngradeTo74();
            SetVersion(73);

            Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal(0L, Count("eventspecific", "eventspecific_bib='-1'"));
            Assert.Equal(0L, Count("chipreads", "read_chipnumber='-1' OR read_bib='-1'"));
            Assert.Equal(1L, Count("chipreads", "read_chipnumber='' AND read_bib=''"));
        }

        [Fact]
        public void Version72_UpgradesAndKeepsParticipants()
        {
            var e = AddEvent();
            var d = AddDistance(e.Identifier);
            AddParticipant(e.Identifier, d, "1");
            DowngradeTo74();
            SetVersion(72);

            var db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal("1", Assert.Single(db.GetParticipants(e.Identifier)).Bib);
        }

        [Fact]
        public void Version63_UpgradesToCurrentAndKeepsData()
        {
            var e = AddEvent();
            var d = AddDistance(e.Identifier);
            AddParticipant(e.Identifier, d, "1", division: "Elite");
            Db.AddSegment(new Segment(e.Identifier, d.Identifier, Constants.Timing.LOCATION_FINISH, 1, 1, 1, 0, "Lap", "gps", "map"));
            DowngradeTo63();
            SetVersion(63);
            Assert.False(ColumnExists("events", "event_use_male_female"));

            var db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.True(TableExists("chronoclocks"));
            Assert.True(TableExists("sms_subscriptions"));
            Assert.True(ColumnExists("eventspecific", "eventspecific_division"));
            Assert.True(ColumnExists("distances", "distance_certification"));
            Assert.True(ColumnExists("segments", "map_link"));
            Assert.True(ColumnExists("sms_alert", "segment_id"));
            Assert.Equal(e.Name, Assert.Single(db.GetEvents()).Name);
            Assert.Equal("1", Assert.Single(db.GetParticipants(e.Identifier)).Bib);
            Assert.Single(db.GetSegments(e.Identifier));
            // New columns start with their defaults.
            Assert.Equal("", Assert.Single(db.GetParticipants(e.Identifier)).Division);
            Assert.True(db.GetDistance(d.Identifier)!.Upload);
        }

        /// <summary>
        /// Undoes upgrade steps 62 down to the target, after DowngradeTo63. Steps 56 and 53 rebuild whole
        /// tables, so databases older than 57 aren't built here.
        /// </summary>
        private void DowngradeTo(int target)
        {
            DowngradeTo63();
            string[] undo =
            [
                // 62: alerts were keyed by bib.
                "DROP TABLE sms_alert; DROP TABLE email_alert;" +
                "CREATE TABLE email_alert(event_id INTEGER NOT NULL REFERENCES events(event_id), email_bib VARCHAR NOT NULL);" +
                "CREATE TABLE sms_alert(event_id INTEGER NOT NULL REFERENCES events(event_id), sms_bib VARCHAR NOT NULL);",
                // 61
                "ALTER TABLE results_api DROP COLUMN api_web_url;",
                // 60: no email alerts, and the older text alert table.
                "DROP TABLE email_alert; DROP TABLE sms_alert;" +
                "CREATE TABLE sms_alert(event_id INTEGER NOT NULL REFERENCES events(event_id), sms_bib INTEGER NOT NULL);",
                // 59
                "ALTER TABLE eventspecific DROP COLUMN eventspecific_apparel;",
                // 58: no email ban list, and the older phone ban list.
                "DROP TABLE email_ban_list; DROP TABLE sms_ban_list; CREATE TABLE sms_ban_list(banned_phone VARCHAR(100));",
                // 57
                "ALTER TABLE distances DROP COLUMN distance_sms_enabled; ALTER TABLE eventspecific DROP COLUMN eventspecific_sms_enabled;",
            ];
            for (int version = 62; version >= target; version--)
            {
                Exec(undo[62 - version]);
            }
        }

        [Theory]
        [InlineData(62)]
        [InlineData(61)]
        [InlineData(60)]
        [InlineData(59)]
        [InlineData(58)]
        [InlineData(57)]
        public void Versions_57_to_62_upgrade_to_current_and_keep_data(int version)
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            AddParticipant(e.Identifier, d, "1", first: "Ann");
            Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS, "https://example.com/", "Results", "tok", ""));
            Db.AddChipReads([NewRead(e.Identifier, "1001", 60)]);
            DowngradeTo(version);
            SetVersion(version);

            SqLiteInterface db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.Equal(e.Name, Assert.Single(db.GetEvents()).Name);
            Participant ann = Assert.Single(db.GetParticipants(e.Identifier));
            // Apparel arrived in step 59, so older databases start without it.
            Assert.Equal(("1", "Ann", version >= 60 ? "M" : ""), (ann.Bib, ann.FirstName, ann.EventSpecific.Apparel));
            Assert.Single(db.GetChipReads(e.Identifier));
            Assert.Equal("Results", Assert.Single(db.GetAllApi()).Nickname);
            Assert.Equal(1, Count("distances", $"distance_id={d.Identifier} AND distance_sms_enabled=0"));
            // Every table and column later versions added is there.
            Assert.True(ColumnExists("results_api", "api_web_url"));
            Assert.True(ColumnExists("eventspecific", "eventspecific_apparel"));
            Assert.True(ColumnExists("sms_alert", "eventspecific_id"));
            Assert.True(TableExists("email_ban_list"));
            Assert.True(TableExists("sms_subscriptions"));
        }

        [Fact]
        public void Version82_ClearsWhatEmailsAndTextsUsedAndKeepsTheirTables()
        {
            string[] tables = ["sms_alert", "email_alert", "sms_subscriptions", "sms_ban_list", "email_ban_list"];
            string[] blanked = ["TWILIO_ACCOUNT_SID", "TWILIO_AUTH_TOKEN", "TWILIO_PHONE_NUMBER",
                "MAILGUN_API_KEY", "MAILGUN_API_URL", "MAILGUN_FROM_EMAIL", "MAILGUN_FROM_NAME"];
            string[] removed = ["SETTING_CERTIFICATE_TOP_MARGIN", "SETTING_CERTIFICATE_LEFT_MARGIN", "SETTING_CERTIFICATE_SCALE"];
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            int person = AddParticipant(e.Identifier, d, "1").EventSpecific.Identifier;
            Exec($"INSERT INTO sms_alert(event_id, eventspecific_id) VALUES ({e.Identifier}, {person});" +
                $"INSERT INTO email_alert(event_id, eventspecific_id) VALUES ({e.Identifier}, {person});" +
                $"INSERT INTO sms_subscriptions(event_id, bib, phone) VALUES ({e.Identifier}, '1', '555-0100');" +
                "INSERT INTO sms_ban_list VALUES ('555-0100'); INSERT INTO email_ban_list VALUES ('a@example.com');" +
                "UPDATE distances SET distance_sms_enabled=1; UPDATE eventspecific SET eventspecific_sms_enabled=1;");
            foreach (string name in blanked.Concat(removed))
            {
                Db.SetAppSetting(name, "1");
            }
            Db.SetAppSetting(Constants.Settings.CONTACT_EMAIL, "contact@example.com");
            DowngradeTo83();
            SetVersion(82);

            SqLiteInterface db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.All(tables, x => Assert.True(TableExists(x), x));
            Assert.All(tables, x => Assert.Equal((x, 0L), (x, Count(x))));
            Assert.Equal(0, Count("distances", "distance_sms_enabled!=0"));
            Assert.Equal(0, Count("eventspecific", "eventspecific_sms_enabled!=0"));
            Assert.All(blanked, x => Assert.Equal((x, ""), (x, db.GetAppSetting(x)?.Value)));
            Assert.All(removed, x => Assert.Equal(0, Count("settings", $"setting='{x}'")));
            Assert.Equal("contact@example.com", db.GetAppSetting(Constants.Settings.CONTACT_EMAIL)!.Value);
            Assert.Equal("1", Assert.Single(db.GetParticipants(e.Identifier)).Bib);
        }

        [Fact]
        public void Version83_StartsWithWinnerAlarmsOff()
        {
            Event e = AddEvent();
            Distance d = AddDistance(e.Identifier);
            DowngradeTo83();
            SetVersion(83);

            SqLiteInterface db = Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Event saved = db.GetEvent(e.Identifier)!;
            Assert.Equal((e.Name, 0, 0, false), (saved.Name, saved.OverallWinnerAlarms, saved.AgeGroupWinnerAlarms, saved.WinnerAlarmsDoubleDip));
            Distance distance = db.GetDistance(d.Identifier)!;
            Assert.Equal((d.Name, 0, 0, false), (distance.Name, distance.OverallWinnerAlarms, distance.AgeGroupWinnerAlarms, distance.WinnerAlarmsDoubleDip));
        }

        [Fact]
        public void Version71_UpgradesToCurrent()
        {
            DowngradeTo74();
            Exec("DROP TABLE chronoclocks;");
            SetVersion(71);

            Reopen();

            Assert.Equal(CurrentVersion, StoredVersion());
            Assert.True(TableExists("chronoclocks"));
        }
    }
}
