using Chronokeep.Objects;
using Chronokeep.Timing;
using TimingConstants = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    public class WinnerAlarmTests : RoutineTestBase
    {
        /// <summary>A race that started 30 minutes ago, with a woman and a man from each bib's age group finishing.</summary>
        private void StartedRecently(Action<Event>? configure = null)
        {
            DateTime start = DateTime.Now.AddMinutes(-30);
            SetupEvent(configure: e =>
            {
                e.Date = start.ToShortDateString();
                e.StartSeconds = (long)start.TimeOfDay.TotalSeconds;
                configure?.Invoke(e);
            });
        }

        private void Finish(Distance d, string bib, double minutesAgo, string gender = "F", string birthday = "01/02/1990")
        {
            AddRunner(d, bib, gender: gender, birthday: birthday);
            Finish(bib, minutesAgo);
        }

        private void Finish(string bib, double minutesAgo) =>
            Db.AddChipRead(new ChipRead(TheEvent.Identifier, TimingConstants.LOCATION_FINISH, Chip(bib), DateTime.Now.AddMinutes(-minutesAgo)));

        private List<string> Winners() => [.. WinnerAlarms.Winners(TheEvent, Db.GetDistances(TheEvent.Identifier), Db.GetFinishTimes(TheEvent.Identifier)).Select(x => x.Bib).Order()];

        [Fact]
        public void Each_winner_is_found_once_while_their_finish_is_recent()
        {
            StartedRecently(e => e.OverallWinnerAlarms = 2);
            Distance d = AddRaceDistance();
            WinnerAlarms alarms = new();
            Finish(d, "1", 1.5);
            Finish(d, "2", 0.6);
            Finish(d, "3", 0.5, "M");
            Finish(d, "4", 0.5);
            ProcessDistance();

            Assert.Equal(["2", "3"], alarms.FindNew(TheEvent, Db).Order());
            Assert.Empty(alarms.FindNew(TheEvent, Db));

            Db.ResetTimingResultsEvent(TheEvent.Identifier);
            Finish(d, "5", 0.2, "M");
            ProcessDistance();
            Assert.Equal(["5"], alarms.FindNew(TheEvent, Db));
        }

        [Theory]
        [InlineData(TimingConstants.EVENT_TYPE_DISTANCE)]
        [InlineData(TimingConstants.EVENT_TYPE_TIME)]
        [InlineData(TimingConstants.EVENT_TYPE_BACKYARD_ULTRA)]
        public void Bib_and_chip_alarms_only_sound_for_reads_from_the_last_minute(int type)
        {
            StartedRecently(e => e.EventType = type);
            Distance d = AddRaceDistance();
            Finish(d, "1", 1.5);
            Finish(d, "2", 0.5);
            Finish("3", 1.5);
            Finish("4", 0.5);
            Alarm.ClearAlarms();
            Alarm.AddAlarms([new(1, "1", "", true, 0), new(2, "2", "", true, 0), new(3, "", Chip("3"), true, 0), new(4, "", Chip("4"), true, 0)]);
            try
            {
                switch (type)
                {
                    case TimingConstants.EVENT_TYPE_TIME:
                        ProcessTime();
                        break;
                    case TimingConstants.EVENT_TYPE_BACKYARD_ULTRA:
                        ProcessBackyard();
                        break;
                    default:
                        ProcessDistance();
                        break;
                }
            }
            finally
            {
                Alarm.ClearAlarms();
            }

            Assert.Equal([("", Chip("4")), ("2", "")], FakeWindow.Alarms.Distinct().Order());
        }

        [Theory]
        [InlineData(false, new[] { "1", "2", "3", "4" })]
        [InlineData(true, new[] { "1", "2", "4" })]
        public void Overall_winners_only_count_in_their_age_group_when_double_dipping(bool doubleDip, string[] expected)
        {
            StartedRecently(e => (e.OverallWinnerAlarms, e.AgeGroupWinnerAlarms, e.WinnerAlarmsDoubleDip) = (1, 2, doubleDip));
            Distance d = AddRaceDistance();
            int young = Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, TimingConstants.COMMON_AGEGROUPS_DISTANCEID, 0, 49));
            int old = Db.AddAgeGroup(new AgeGroup(TheEvent.Identifier, TimingConstants.COMMON_AGEGROUPS_DISTANCEID, 50, 99));
            Finish(d, "1", 9);
            Finish(d, "2", 8);
            Finish(d, "3", 7);
            Finish(d, "4", 6, birthday: "01/02/1960");
            Finish(d, "5", 5);
            foreach (Participant person in Db.GetParticipants(TheEvent.Identifier))
            {
                (person.EventSpecific.AgeGroupId, person.EventSpecific.AgeGroupName) = person.Bib == "4" ? (old, "50-99") : (young, "0-49");
                Db.UpdateParticipant(person);
            }
            ProcessDistance();

            Assert.Equal(expected, Winners());
        }

        [Fact]
        public void The_events_numbers_are_for_each_distance_without_its_own()
        {
            StartedRecently(e => e.OverallWinnerAlarms = 1);
            Distance five = AddRaceDistance("5K"), ten = AddRaceDistance("10K"), own = AddRaceDistance("15K", x => x.OverallWinnerAlarms = 2);
            int ago = 20;
            foreach ((Distance d, string bib) in new[] { (five, "1"), (five, "2"), (ten, "3"), (ten, "4"), (own, "5"), (own, "6"), (own, "7") })
            {
                Finish(d, bib, ago--);
            }
            ProcessDistance();

            Assert.Equal(["1", "3", "5", "6"], Winners());
        }

        [Fact]
        public void A_distance_can_have_numbers_when_the_event_has_none()
        {
            StartedRecently();
            Distance without = AddRaceDistance("5K"), with = AddRaceDistance("10K", x => x.OverallWinnerAlarms = 3);
            Finish(without, "1", 0.5);
            Finish(with, "2", 0.5);
            Finish(with, "3", 0.4);
            ProcessDistance();

            Assert.Equal(["2", "3"], new WinnerAlarms().FindNew(TheEvent, Db).Order());
        }

        [Fact]
        public void There_are_no_winners_without_numbers_or_in_time_based_events()
        {
            StartedRecently();
            Finish(AddRaceDistance(), "1", 1);
            ProcessDistance();
            Assert.Empty(new WinnerAlarms().FindNew(TheEvent, Db));

            StartedRecently(e => (e.Name, e.EventType, e.OverallWinnerAlarms) = ("Timed", TimingConstants.EVENT_TYPE_TIME, 3));
            Finish(AddRaceDistance(configure: x => x.EndSeconds = 7200), "1", 1);
            ProcessTime();
            Assert.NotEmpty(Db.GetFinishTimes(TheEvent.Identifier));
            Assert.Empty(new WinnerAlarms().FindNew(TheEvent, Db));
        }
    }
}
