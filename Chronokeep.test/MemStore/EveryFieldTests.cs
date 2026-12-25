using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepRemote;
using System.Collections;
using System.Reflection;

namespace Chronokeep.Test.MemStore
{
    /// <summary>
    /// Everything that can be set on what the program saves has to come back the same, from the database and from the memory store.
    /// Properties are found by looking, so one that's added later and isn't saved is caught here.
    /// </summary>
    public class EveryFieldTests : MemStoreTestBase
    {
        // Distinct values, so two fields saved in each other's place are noticed.
        private int next = 100;

        private void SetEverything(object item, params string[] except)
        {
            foreach (PropertyInfo property in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.SetMethod == null || except.Contains(property.Name)) continue;
                Type type = property.PropertyType;
                object? value = type == typeof(string) ? $"{property.Name} é'{next++}"
                    : type == typeof(int) ? next++
                    : type == typeof(long) ? (long)next++
                    : type == typeof(double) ? next++ + 0.25
                    : type == typeof(bool) ? !(bool)property.GetValue(item)!
                    : type.IsEnum ? Enum.GetValues(type).Cast<object>().First(x => !x.Equals(property.GetValue(item)))
                    : null;
                if (value != null) property.SetValue(item, value);
            }
        }

        private static List<string> Describe(object? item, params string[] except) => item == null ? ["nothing"] :
            [.. item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(x => !except.Contains(x.Name) && (x.PropertyType == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(x.PropertyType)) && (x.PropertyType.IsValueType || x.PropertyType == typeof(string)))
                .Select(x => $"{x.Name}: {x.GetValue(item)}")];

        private void AssertSaved(object expected, Func<IdbInterface, object?> get, params string[] notSaved)
        {
            List<string> wanted = Describe(expected, notSaved);
            string Differences(IdbInterface from)
            {
                List<string> got = Describe(get(from), notSaved);
                return string.Join("; ", wanted.Except(got).Concat(got.Except(wanted).Select(x => $"got {x}")));
            }
            string database = Differences(Db), memory = Differences(Store);
            Reload();
            string reloaded = Differences(Store);
            Assert.True(database.Length + memory.Length + reloaded.Length == 0, $"database: {database}\nmemory: {memory}\nreloaded: {reloaded}");
        }

        [Fact]
        public void Event_keeps_everything()
        {
            Event e = new() { Name = "Race", Date = DateString(), YearCode = "2026" };
            e.Identifier = Store.AddEvent(e);
            Store.SetCurrentEvent(e.Identifier);
            SetEverything(e, "Identifier", "Date", "EventType", "ApiId", "RegistrationApiId");
            e.EventType = Constants.Timing.EVENT_TYPE_TIME;
            Store.UpdateEvent(e);
            Store.SetStartOptions(e);
            Store.SetFinishOptions(e);
            Store.SetStartFinishOptions(e);
            AssertSaved(e, x => x.GetEvent(e.Identifier));
        }

        [Fact]
        public void New_event_keeps_everything()
        {
            Event e = new() { Name = "Race", Date = DateString(), YearCode = "2026" };
            // A new event isn't linked to anything yet.
            SetEverything(e, "Identifier", "Date", "EventType", "ApiId", "ApiEventId", "RegistrationApiId", "RegistrationRaceId", "RegistrationCommentFields");
            e.Identifier = Store.AddEvent(e);
            AssertSaved(e, x => x.GetEvent(e.Identifier));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Distance_keeps_everything(bool update)
        {
            Event e = AddCurrentEvent();
            Distance d = new("5K", e.Identifier);
            if (update) d.Identifier = Store.AddDistance(d);
            SetEverything(d, "Identifier", "EventIdentifier", "LinkedDistance");
            if (update) Store.UpdateDistance(d); else d.Identifier = Store.AddDistance(d);
            AssertSaved(d, x => x.GetDistance(d.Identifier));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Segment_keeps_everything(bool update)
        {
            Event e = AddCurrentEvent();
            Distance d = AddStoreDistance(e.Identifier), other = AddStoreDistance(e.Identifier, "10K");
            TimingLocation aid = new(-1, e.Identifier, "Aid", 5, 0);
            aid.Identifier = Store.AddTimingLocation(aid);
            Segment s = new(e.Identifier, d.Identifier, aid.Identifier, 1, 1, 1, 1, "A", "", "");
            if (update) s.Identifier = Store.AddSegment(s);
            SetEverything(s, "Identifier", "EventId", "DistanceId", "LocationId", "Type", "ParentId", "LoopNumber", "LoopEnd", "SortDistance");
            s.DistanceId = other.Identifier;
            s.Type = Constants.Timing.SEGMENT_TYPE_LOOP;
            if (update) Store.UpdateSegment(s); else s.Identifier = Store.AddSegment(s);
            AssertSaved(s, x => x.GetSegments(e.Identifier).Find(y => y.Identifier == s.Identifier), "SortDistance", "LoopNumber", "LoopEnd");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Location_keeps_everything(bool update)
        {
            Event e = AddCurrentEvent();
            TimingLocation l = new(-1, e.Identifier, "Aid", 5, 0);
            if (update) l.Identifier = Store.AddTimingLocation(l);
            SetEverything(l, "Identifier", "EventIdentifier");
            if (update) Store.UpdateTimingLocation(l); else l.Identifier = Store.AddTimingLocation(l);
            AssertSaved(l, x => x.GetTimingLocations(e.Identifier).Find(y => y.Identifier == l.Identifier));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Age_group_keeps_everything(bool update)
        {
            Event e = AddCurrentEvent();
            Distance d = AddStoreDistance(e.Identifier);
            AgeGroup g = new(e.Identifier, d.Identifier, 1, 2);
            if (update) g.GroupId = Store.AddAgeGroup(g);
            SetEverything(g, "EventId", "DistanceId", "GroupId", "LastGroup");
            if (update) Store.UpdateAgeGroup(g); else g.GroupId = Store.AddAgeGroup(g);
            AssertSaved(g, x => x.GetAgeGroups(e.Identifier).Find(y => y.GroupId == g.GroupId), "LastGroup");
        }

        [Fact]
        public void Alarm_keeps_everything()
        {
            Event e = AddCurrentEvent();
            Alarm a = new(-1, "1", "2", true, 1);
            SetEverything(a, "Identifier");
            a.Identifier = Store.SaveAlarm(e.Identifier, a);
            AssertSaved(a, x => x.GetAlarms(e.Identifier).SingleOrDefault());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Api_keeps_everything(bool update)
        {
            ApiObject a = new(-1, "type", "url", "token", "name", "web");
            if (update) a.Identifier = Store.AddApi(a);
            SetEverything(a, "Identifier");
            if (update) Store.UpdateApi(a); else a.Identifier = Store.AddApi(a);
            AssertSaved(a, x => x.GetApi(a.Identifier));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Reader_keeps_everything(bool update)
        {
            AddCurrentEvent();
            TimingSystem t = new("10.0.0.1", Constants.Readers.SYSTEM_RFID);
            if (update) t.SystemIdentifier = Store.AddTimingSystem(t);
            t.IpAddress = "10.0.0.2";
            t.Port = 1234;
            t.LocationId = Constants.Timing.LOCATION_START;
            if (update) Store.UpdateTimingSystem(t); else t.SystemIdentifier = Store.AddTimingSystem(t);
            AssertSaved(t, x => x.GetTimingSystems().SingleOrDefault(), "LocationName", "Status", "SystemTime", "SystemStatus");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Clock_keeps_everything(bool update)
        {
            AddCurrentEvent();
            int id = update ? Store.AddClock(new Chronoclock { Name = "a", Url = "b" }) : -1;
            Chronoclock c = new();
            SetEverything(c);
            c.Identifier = id;
            if (update) Store.UpdateClock(c); else c.Identifier = Store.AddClock(c);
            AssertSaved(c, x => x.GetClocks().SingleOrDefault());
        }

        [Fact]
        public void Remote_reader_keeps_everything()
        {
            Event e = AddCurrentEvent();
            ApiObject api = new(-1, "type", "url", "token", "name", "web");
            api.Identifier = Store.AddApi(api);
            RemoteReader r = new("reader é'", api.Identifier, Constants.Timing.LOCATION_START, e.Identifier);
            Store.AddRemoteReaders(e.Identifier, [new RemoteReader("reader é'", api.Identifier, Constants.Timing.LOCATION_FINISH, e.Identifier)]);
            Store.AddRemoteReaders(e.Identifier, [r]);
            AssertSaved(r, x => x.GetRemoteReaders(e.Identifier).SingleOrDefault());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Participant_keeps_everything(bool update)
        {
            Event e = AddCurrentEvent();
            Distance d = AddStoreDistance(e.Identifier), other = AddStoreDistance(e.Identifier, "10K");
            Participant p = AddStoreParticipant(e.Identifier, d, "1");
            if (!update) Store.RemoveParticipantEntry(p);
            SetEverything(p, "Identifier", "Status", "EventSpecific");
            SetEverything(p.EventSpecific, "Identifier", "EventIdentifier", "DistanceIdentifier", "DistanceName", "Status", "CheckedIn", "AgeGroupId", "AgeGroupName", "Removed");
            p.EventSpecific.DistanceIdentifier = other.Identifier;
            p.EventSpecific.DistanceName = other.Name;
            // Whether someone's started isn't known when they're added.
            if (update) p.EventSpecific.Status = Constants.Timing.EVENTSPECIFIC_DNF;
            p.EventSpecific.Removed = Constants.Registration.Reason("Refunded");
            if (update) Store.UpdateParticipant(p); else p = Store.AddParticipant(p)!;
            AssertSaved(p.EventSpecific, x => x.GetParticipants(e.Identifier).SingleOrDefault()?.EventSpecific);
            AssertSaved(p, x => x.GetParticipants(e.Identifier).SingleOrDefault());
        }

        [Fact]
        public void Read_keeps_everything()
        {
            Event e = AddCurrentEvent();
            ChipRead r = new(e.Identifier, Constants.Timing.LOCATION_START, "chip é'", 1234567, 250, 3, "-61", 1, "reader", "box", "time", 99, 12);
            r.ReadId = Store.AddChipRead(r);
            AssertSaved(r, x => x.GetChipReads(e.Identifier).SingleOrDefault());
        }
    }
}
