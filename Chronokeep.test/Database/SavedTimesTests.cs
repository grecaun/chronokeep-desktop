using Chronokeep.Helpers;
using Chronokeep.Objects;

namespace Chronokeep.Test.Database
{
    /// <summary>Starts and reads are saved in UTC and are the race's local time in the program.</summary>
    public class SavedTimesTests : DatabaseTestBase
    {
        private const string NEW_YORK = "America/New_York";

        private Event AddIn(string zone, DateTime start, int milliseconds = 0)
        {
            Event e = new()
            {
                Name = $"Race in {zone}",
                Date = EventDates.From(start),
                YearCode = "2026",
                StartSeconds = (long)start.TimeOfDay.TotalSeconds,
                StartMilliseconds = milliseconds,
                TimeZone = zone,
            };
            e.Identifier = Db.AddEvent(e);
            return e;
        }

        private void AddReads(Event e, params DateTime[] times)
        {
            foreach (DateTime time in times)
            {
                Db.AddChipRead(new ChipRead(e.Identifier, Constants.Timing.LOCATION_FINISH, "C1", time));
            }
        }

        private List<DateTime> Times(Event e) => [.. Db.GetChipReads(e.Identifier).Select(x => x.Time).Order()];

        private long SavedStart(Event e) => Convert.ToInt64(Scalar($"SELECT event_start_time_seconds FROM events WHERE event_id={e.Identifier};"));

        [Theory]
        [InlineData("America/New_York", 4)]
        [InlineData("America/Los_Angeles", 7)]
        [InlineData("Asia/Tokyo", -9)]
        [InlineData("UTC", 0)]
        public void Times_are_saved_in_UTC_and_read_back_as_local(string zone, int hoursToUtc)
        {
            DateTime start = new(2026, 6, 15, 8, 0, 0), finish = new(2026, 6, 15, 8, 30, 0);
            Event e = AddIn(zone, start, 250);
            AddReads(e, finish);

            Assert.Equal((8 + hoursToUtc) * 3600, SavedStart(e));
            Assert.Equal(Constants.Timing.RfidDateToEpoch(finish.AddHours(hoursToUtc)), Convert.ToInt64(Scalar("SELECT read_seconds FROM chipreads;")));
            Assert.Equal(Constants.Timing.RfidDateToEpoch(finish.AddHours(hoursToUtc)), Convert.ToInt64(Scalar("SELECT read_time_seconds FROM chipreads;")));
            Event saved = Db.GetEvent(e.Identifier)!;
            Assert.Equal((28800, 250, zone), (saved.StartSeconds, saved.StartMilliseconds, saved.TimeZone));
            Assert.Equal([finish], Times(e));
        }

        [Fact]
        public void The_same_read_isnt_saved_twice()
        {
            Event e = AddIn(NEW_YORK, new(2026, 6, 15, 8, 0, 0));
            AddReads(e, new(2026, 6, 15, 8, 30, 0), new(2026, 6, 15, 8, 30, 0));
            Assert.Single(Times(e));
        }

        [Fact]
        public void A_start_one_second_before_midnight_UTC_has_still_started()
        {
            Event e = AddIn("Europe/Berlin", new(2026, 6, 15, 1, 59, 59), 500);
            Event saved = Db.GetEvent(e.Identifier)!;
            Assert.Equal((2 * 3600 - 1, 500), (saved.StartSeconds, saved.StartMilliseconds));
            Assert.NotEqual(-1, SavedStart(e));
        }

        [Fact]
        public void A_race_that_hasnt_started_stays_that_way()
        {
            Event e = new() { Name = "Later", Date = "2026/06/15", TimeZone = NEW_YORK };
            e.Identifier = Db.AddEvent(e);
            AddReads(e, new DateTime(2026, 6, 15, 7, 0, 0));
            Assert.Equal(-1, Db.GetEvent(e.Identifier)!.StartSeconds);
            Assert.Equal([new(2026, 6, 15, 7, 0, 0)], Times(e));
        }

        [Fact]
        public void Changing_the_date_past_a_clock_change_keeps_every_local_time()
        {
            Event e = AddIn(NEW_YORK, new(2026, 6, 15, 8, 0, 0));
            // An hour apart, so each is moved to where the next one was.
            DateTime[] times = [.. Enumerable.Range(0, 5).Select(x => new DateTime(2026, 6, 15, 8 + x, 30, 0))];
            AddReads(e, times);

            e.Date = "2026/12/15";
            Db.UpdateEvent(e);

            Assert.Equal(13 * 3600, SavedStart(e));
            Assert.Equal(times, Times(e));
        }

        [Fact]
        public void Changing_the_time_zone_changes_how_times_are_shown_but_not_when_they_were()
        {
            Event e = AddIn(NEW_YORK, new(2026, 6, 15, 8, 0, 0));
            AddReads(e, new DateTime(2026, 6, 15, 8, 30, 0));
            long savedStart = SavedStart(e), savedRead = Convert.ToInt64(Scalar("SELECT read_seconds FROM chipreads;"));

            Assert.True(e.ChangeTimeZone("America/Los_Angeles"));
            Db.UpdateEvent(e);

            Assert.Equal((savedStart, savedRead), (SavedStart(e), Convert.ToInt64(Scalar("SELECT read_seconds FROM chipreads;"))));
            Assert.Equal(5 * 3600, Db.GetEvent(e.Identifier)!.StartSeconds);
            Assert.Equal([new(2026, 6, 15, 5, 30, 0)], Times(e));
        }

        [Fact]
        public void The_time_zone_cant_move_the_start_to_another_day()
        {
            Event e = AddIn(NEW_YORK, new(2026, 6, 15, 1, 0, 0));
            Assert.False(e.ChangeTimeZone("America/Los_Angeles"));
            Assert.Equal((NEW_YORK, 3600), (e.TimeZone, e.StartSeconds));
        }

        [Fact]
        public void Every_time_zone_to_pick_from_is_one_this_computer_knows()
        {
            List<TimeZones.Choice> choices = TimeZones.Choices("America/Boise");
            Assert.DoesNotContain(choices, x => x.Id is "Etc/UTC" or "US/Pacific");
            Assert.All(choices, x => Assert.Equal(x.Id, TimeZones.Find(x.Id).Id));
            Assert.Equal(choices.Count, choices.Select(x => x.Name).Distinct().Count());
            Assert.Superset(new HashSet<string> { "UTC", "America/Boise", "America/New_York", "America/Los_Angeles", TimeZones.Computer }, choices.Select(x => x.Id).ToHashSet());
        }

        [Theory]
        [InlineData("US/Pacific", "America/Los_Angeles")] // what a Mac in Los Angeles says it's in
        [InlineData("US/Arizona", "America/Phoenix")]
        [InlineData("Pacific Standard Time", "America/Los_Angeles")]
        [InlineData("America/Boise", "America/Boise")]
        [InlineData("Pacific/Honolulu", "Pacific/Honolulu")]
        [InlineData("Etc/UTC", "UTC")]
        [InlineData("UTC", "UTC")]
        [InlineData("Made Up", "Made Up")]
        public void Time_zones_are_saved_by_their_current_name(string id, string expected)
        {
            Assert.Equal(expected, TimeZones.IanaName(id));
        }
    }
}
