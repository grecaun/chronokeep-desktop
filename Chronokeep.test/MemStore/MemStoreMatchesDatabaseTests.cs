using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Network.API;
using Chronokeep.Network.Runsignup;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Objects.Runsignup;
using Chronokeep.UI.MainPages;
using System.Data.SQLite;
using System.Reflection;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.MemStore
{
    /// <summary>
    /// The app works on the memory store and is started again from the database, so both have to hold the
    /// same thing after every change.
    /// </summary>
    public class MemStoreMatchesDatabaseTests : MemStoreTestBase
    {
        private Event ev = null!;
        private Distance distance = null!;

        private void Setup()
        {
            ev = AddCurrentEvent();
            distance = AddStoreDistance(ev.Identifier);
        }

        private Participant Person(string bib, string first = "Jane") => AddStoreParticipant(ev.Identifier, distance, bib, first);

        private ChipRead Read(string chip, int seconds) => new(ev.Identifier, TC.LOCATION_FINISH, chip, new DateTime(2026, 6, 15, 8, 0, 0).AddSeconds(seconds));

        private TimeResult Finish(Participant person, int readId, int occurrence = 1) =>
            new(ev.Identifier, readId, person.EventSpecific.Identifier, TC.LOCATION_FINISH, TC.SEGMENT_FINISH, occurrence, 600, 0, "", 600, 0, DateTime.Now, person.Bib, TC.TIMERESULT_STATUS_PROCESSED, "");

        private SqLiteInterface NewFile(string name)
        {
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, name);
            SQLiteConnection.CreateFile(path);
            SqLiteInterface file = new(path);
            file.Initialize();
            return file;
        }

        private static string People(IEnumerable<Participant> people) =>
            string.Join(" ", people.OrderBy(x => x.EventSpecific.Identifier).Select(x => $"{x.EventSpecific.Identifier}:{x.Bib}:{x.FirstName}:{x.EventSpecific.EventIdentifier}:{x.EventSpecific.DistanceIdentifier}:{x.EventSpecific.Removed}"));

        [Fact]
        public void Changing_what_a_page_was_given_changes_nothing_until_its_saved()
        {
            Setup();
            Store.AddSegment(new Segment(ev.Identifier, -1, TC.LOCATION_FINISH, 1, 0, 1, 1, "Old", "", ""));
            Store.AddTimingLocation(new TimingLocation(ev.Identifier, "Old"));
            AgeGroup group = new(ev.Identifier, -1, 0, 49);
            Store.AddAgeGroup(group);

            group.EndAge = 9;

            Store.GetDistances(ev.Identifier)[0].StartOffsetSeconds = 99;
            Store.GetDistance(distance.Identifier)!.StartOffsetSeconds = 99;
            distance.StartOffsetSeconds = 99;
            Store.GetSegments(ev.Identifier)[0].Name = "New";
            Store.GetTimingLocations(ev.Identifier)[0].Name = "New";
            Store.GetAgeGroups(ev.Identifier)[0].EndAge = 9;
            Store.GetAgeGroups(ev.Identifier, -1)[0].EndAge = 9;

            Assert.Equal(0, Store.GetDistances(ev.Identifier)[0].StartOffsetSeconds);
            Assert.Equal("Old", Store.GetSegments(ev.Identifier)[0].Name);
            Assert.Equal("Old", Store.GetTimingLocations(ev.Identifier)[0].Name);
            Assert.Equal(49, Store.GetAgeGroups(ev.Identifier)[0].EndAge);
        }

        [Fact]
        public void Renaming_or_removing_a_location_shows_on_its_reads_and_results()
        {
            Setup();
            TimingLocation aid = new(ev.Identifier, "Aid");
            aid.Identifier = Store.AddTimingLocation(aid);
            Participant ann = Person("1", "Ann");
            Store.AddChipReads([new ChipRead(ev.Identifier, aid.Identifier, "C1", new DateTime(2026, 6, 15, 8, 30, 0))]);
            int readId = Store.GetChipReads(ev.Identifier)[0].ReadId;
            Store.AddTimingResults([new(ev.Identifier, readId, ann.EventSpecific.Identifier, aid.Identifier, TC.SEGMENT_NONE, 1, 600, 0, "", 600, 0, DateTime.Now, "1", TC.TIMERESULT_STATUS_PROCESSED, "")]);

            aid.Name = "Bridge";
            Store.UpdateTimingLocation(aid);

            Assert.Equal("Bridge", Store.GetChipReads(ev.Identifier)[0].LocationName);
            Assert.Equal("Bridge", Store.GetTimingResults(ev.Identifier)[0].LocationName);

            Store.RemoveTimingLocation(aid);

            Assert.Equal("", Store.GetChipReads(ev.Identifier)[0].LocationName);
        }

        [Fact]
        public void Renaming_a_segment_shows_on_its_results()
        {
            Setup();
            Segment half = new(ev.Identifier, distance.Identifier, TC.LOCATION_FINISH, 1, 1, 1, 1, "Half", "", "");
            half.Identifier = Store.AddSegment(half);
            Participant ann = Person("1", "Ann");
            Store.AddTimingResults([new(ev.Identifier, TC.TIMERESULT_DUMMYREAD, ann.EventSpecific.Identifier, TC.LOCATION_FINISH, half.Identifier, 1, 600, 0, "", 600, 0, DateTime.Now, "1", TC.TIMERESULT_STATUS_PROCESSED, "")]);

            half.Name = "Halfway";
            Store.UpdateSegment(half);

            Assert.Equal("Halfway", Store.GetTimingResults(ev.Identifier)[0].SegmentName);
        }

        [Fact]
        public void Changing_a_person_shows_on_their_results()
        {
            Setup();
            Participant ann = Person("1", "Ann");
            Store.AddTimingResults([Finish(ann, TC.TIMERESULT_DUMMYREAD)]);

            Participant changed = NewParticipant(ev.Identifier, distance, "1", "Anne", division: "Masters");
            changed.Identifier = ann.Identifier;
            changed.EventSpecific.Identifier = ann.EventSpecific.Identifier;
            Store.UpdateParticipants([changed]);

            TimeResult result = Assert.Single(Store.GetTimingResults(ev.Identifier));
            Assert.Equal("Anne", result.First);
            Assert.Equal("Masters", result.Division);
        }

        [Fact]
        public void Removing_a_person_takes_their_name_off_their_reads()
        {
            Setup();
            Participant ann = Person("1", "Ann");
            Store.AddChipReads([new ChipRead(ev.Identifier, TC.LOCATION_FINISH, "1", new DateTime(2026, 6, 15, 8, 30, 0), TC.CHIPREAD_STATUS_NONE)]);
            Assert.Equal("Ann Runner", Store.GetChipReads(ev.Identifier)[0].Name);

            Store.RemoveParticipantEntries([ann]);

            Assert.Equal("", Store.GetChipReads(ev.Identifier)[0].Name);
        }

        [Fact]
        public void Adding_a_segment_distance_or_location_that_is_already_there_keeps_whats_saved()
        {
            Setup();
            Segment first = new(ev.Identifier, distance.Identifier, TC.LOCATION_FINISH, 1, 1, 1, 1, "First", "", "");
            Store.AddSegment(first);
            Store.AddSegment(new Segment(ev.Identifier, distance.Identifier, TC.LOCATION_FINISH, 1, 2, 2, 1, "Second", "", ""));
            Store.AddDistance(new Distance(distance.Name, ev.Identifier) { DistanceValue = 99 });
            Store.AddTimingLocations([new TimingLocation(-1, ev.Identifier, "Aid", 2, 10)]);
            Store.AddTimingLocations([new TimingLocation(-1, ev.Identifier, "Aid", 5, 50)]);

            Assert.Equal("First", Assert.Single(Store.GetSegments(ev.Identifier)).Name);
            Assert.Equal(3.1, Assert.Single(Store.GetDistances(ev.Identifier)).DistanceValue);
            Assert.Equal(2, Assert.Single(Store.GetTimingLocations(ev.Identifier)).MaxOccurrences);
        }

        [Fact]
        public void Removing_a_distance_removes_its_peoples_results()
        {
            Setup();
            Distance other = AddStoreDistance(ev.Identifier, "10K");
            Participant ann = Person("1", "Ann");
            Participant bob = AddStoreParticipant(ev.Identifier, other, "2", "Bob");
            Store.AddTimingResults([Finish(ann, TC.TIMERESULT_DUMMYREAD), Finish(bob, TC.TIMERESULT_DUMMYREAD)]);

            Store.RemoveDistance(other);

            Assert.Equal("Ann", Assert.Single(Store.GetTimingResults(ev.Identifier)).First);
            Assert.Equal("Ann", Assert.Single(Db.GetTimingResults(ev.Identifier)).First);
        }

        [Fact]
        public void Saving_an_event_to_a_file_copies_everything_and_leaves_the_open_event_alone()
        {
            // Another event first, so the ids in the file aren't the ids in the app.
            Event other = AddCurrentEvent("Earlier");
            Distance otherDistance = AddStoreDistance(other.Identifier);
            AddStoreParticipant(other.Identifier, otherDistance, "99", "Pad");
            Setup();
            Distance early = new("Early", ev.Identifier) { LinkedDistance = distance.Identifier, Type = TC.DISTANCE_TYPE_EARLY };
            Store.AddDistance(early);
            Store.AddAgeGroups([new AgeGroup(ev.Identifier, -1, 0, 99), new AgeGroup(ev.Identifier, TC.AGEGROUPS_CUSTOM_DISTANCEID, 0, 12, "Kids")]);
            Participant ann = Person("", "Ann");
            Participant ben = Person("", "Ben");
            AddStoreParticipant(ev.Identifier, early, "2", "Bob");
            ann.Status = TC.EVENTSPECIFIC_FINISHED;
            ben.Status = TC.EVENTSPECIFIC_DNF;
            Store.UpdateParticipants([ann, ben]);
            Store.AddChipReads([Read("C1", 5), Read("C2", 6)]);
            List<ChipRead> reads = Store.GetChipReads(ev.Identifier);
            TimeResult annResult = Finish(ann, reads[0].ReadId);
            annResult.Uploaded = TC.TIMERESULT_UPLOADED_TRUE;
            TimeResult unknown = new(ev.Identifier, reads[1].ReadId, TC.TIMERESULT_DUMMYPERSON, TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 700, 0, "Chip:C2", 700, 0, DateTime.Now, "", 0, "");
            Store.AddTimingResults([annResult, Finish(ben, TC.TIMERESULT_DUMMYREAD), unknown]);
            string Everything() => People(Store.GetParticipants(ev.Identifier))
                + string.Join(",", Store.GetChipReads(ev.Identifier).Select(x => $"{x.ReadId}/{x.EventId}"))
                + string.Join(",", Store.GetDistances(ev.Identifier).Select(x => $"{x.Identifier}/{x.EventIdentifier}/{x.LinkedDistance}"))
                + string.Join(",", Store.GetTimingResults(ev.Identifier).Select(x => $"{x.EventIdentifier}/{x.EventSpecificId}/{x.ReadId}/{x.Uploaded}"));
            string before = Everything();
            SqLiteInterface file = NewFile("saved.sqlite");

            int id = DashboardPage.Save_Event(Store.GetCurrentEvent()!, Store, file);

            Assert.Equal(before, Everything());
            Assert.Equal(["Ann", "Ben", "Bob"], file.GetParticipants(id).Select(x => x.FirstName).Order());
            Distance savedEarly = file.GetDistances(id).Single(x => x.Name == "Early");
            Assert.Equal(file.GetDistances(id).Single(x => x.Name == "5K").Identifier, savedEarly.LinkedDistance);
            Participant savedAnn = file.GetParticipants(id).Single(x => x.FirstName == "Ann");
            Participant savedBen = file.GetParticipants(id).Single(x => x.FirstName == "Ben");
            Assert.Equal(TC.EVENTSPECIFIC_FINISHED, savedAnn.Status);
            Assert.Equal(TC.EVENTSPECIFIC_DNF, savedBen.Status);
            List<AgeGroup> groups = file.GetAgeGroups(id);
            Assert.Equal(2, groups.Count);
            Assert.Equal(groups.Single(x => x.DistanceId == -1).GroupId, savedAnn.EventSpecific.AgeGroupId);
            List<TimeResult> results = file.GetTimingResults(id);
            Assert.Equal(3, results.Count);
            Assert.Equal(file.GetChipReads(id).Single(x => x.ChipNumber == "C1").ReadId, results.Single(x => x.EventSpecificId == savedAnn.EventSpecific.Identifier).ReadId);
            Assert.Contains(results, x => x.EventSpecificId == savedBen.EventSpecific.Identifier);
            Assert.All(results, x => Assert.False(x.IsUploaded()));
        }

        private SqLiteInterface FileWithAnEvent()
        {
            SqLiteInterface file = NewFile("in.sqlite");
            Event e = new() { Name = "Imported", Date = DateString(), YearCode = "2026" };
            e.Identifier = file.AddEvent(e);
            Distance d = new("5K", e.Identifier);
            d.Identifier = file.AddDistance(d);
            Participant p = file.AddParticipant(NewParticipant(e.Identifier, d, "1"))!;
            file.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = "1", Chip = "C1" }]);
            file.AddChipReads([new ChipRead(e.Identifier, TC.LOCATION_FINISH, "C1", new DateTime(2026, 6, 15, 9, 0, 0))]);
            ChipRead read = file.GetChipReads(e.Identifier)[0];
            read.Status = TC.CHIPREAD_STATUS_USED;
            file.UpdateChipRead(read);
            file.AddTimingResult(new TimeResult(e.Identifier, read.ReadId, p.EventSpecific.Identifier, TC.LOCATION_FINISH, TC.SEGMENT_FINISH, 1, 3600, 0, "", 3600, 0, read.Time, "1", 3, ""));
            return file;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Importing_an_event_brings_everything_in_whether_or_not_one_is_open(bool open)
        {
            if (open)
            {
                Setup();
                Person("1", "Other");
            }
            SqLiteInterface file = FileWithAnEvent();

            int id = DashboardPage.Save_Event(file.GetEvents()[0], file, Store);
            Store.SetCurrentEvent(id);

            Assert.Contains(Store.GetEvents(), x => x.Identifier == id);
            Assert.Equal("Jane", Assert.Single(Store.GetParticipants(id)).FirstName);
            Assert.Single(Store.GetBibChips(id));
            Assert.Equal(TC.CHIPREAD_STATUS_USED, Assert.Single(Store.GetChipReads(id)).Status);
            Assert.Single(Store.GetTimingResults(id));
        }

        [Fact]
        public void Another_events_rows_come_from_the_database()
        {
            Setup();
            Event old = ev;
            Distance oldDistance = distance;
            Participant p = Person("1", "Ann");
            Store.AddBibChipAssociation(ev.Identifier, [new BibChipAssociation { Bib = "1", Chip = "C1" }]);
            Store.AddChipReads([Read("C1", 5)]);
            Store.AddTimingResult(Finish(p, Store.GetChipReads(ev.Identifier)[0].ReadId));
            Store.SaveAlarm(ev.Identifier, new Alarm(-1, "1", "", true, 1));
            AddCurrentEvent("New Race");

            Assert.Single(Store.GetParticipants(old.Identifier));
            Assert.Single(Store.GetParticipants(old.Identifier, oldDistance.Identifier));
            Assert.Single(Store.GetBibChips(old.Identifier));
            Assert.Single(Store.GetChipReads(old.Identifier));
            Assert.Single(Store.GetTimingResults(old.Identifier));
            Assert.Single(Store.GetAlarms(old.Identifier));
            Assert.Empty(Store.GetChipReads(Store.GetCurrentEvent()!.Identifier));
        }

        [Fact]
        public void Chips_belong_to_the_event_theyre_added_to()
        {
            Setup();
            Store.AddBibChipAssociation(ev.Identifier, [new BibChipAssociation { Bib = "1", Chip = "C1" }]);

            Assert.Equal(ev.Identifier, Assert.Single(Store.GetBibChips(ev.Identifier)).EventId);
            Store.RemoveBibChipAssociations(Store.GetBibChips(ev.Identifier));

            Assert.Empty(Store.GetBibChips(ev.Identifier));
            Assert.Empty(Db.GetBibChips(ev.Identifier));
        }

        [Fact]
        public void Assigning_a_chip_keeps_the_names_of_manual_entries()
        {
            Setup();
            Person("1", "Ann");
            Store.AddChipRead(new ChipRead(ev.Identifier, TC.LOCATION_FINISH, "1", new DateTime(2026, 6, 15, 9, 0, 0), TC.CHIPREAD_STATUS_NONE));
            string name = Store.GetChipReads(ev.Identifier)[0].Name;

            Store.AddBibChipAssociation(ev.Identifier, [new BibChipAssociation { Bib = "2", Chip = "C2" }]);

            Assert.Equal("Ann Runner", name);
            Assert.Equal(name, Store.GetChipReads(ev.Identifier)[0].Name);
        }

        // Holds a lock on another thread for a while, like something slow would.
        private static Task Hold(Lock toHold, int ms)
        {
            ManualResetEventSlim held = new();
            Task output = Task.Factory.StartNew(() =>
            {
                toHold.Enter();
                try
                {
                    held.Set();
                    Thread.Sleep(ms);
                }
                finally
                {
                    toHold.Exit();
                }
            }, TaskCreationOptions.LongRunning);
            held.Wait();
            return output;
        }

        [Fact]
        public async Task A_write_waits_for_the_database_however_long_it_takes()
        {
            Setup();
            Task holder = Hold((Lock)typeof(SqLiteInterface).GetField("dbLock", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Db)!, 4000);

            Store.AddChipReads([Read("C1", 5)]);
            await holder;

            Assert.Single(Db.GetChipReads(ev.Identifier));
        }

        [Fact]
        public async Task A_person_is_saved_when_the_cache_is_busy_for_longer_than_a_read_would_wait()
        {
            Setup();
            Task holder = Hold((Lock)typeof(Chronokeep.MemStore.MemStore).GetField("memStoreLock", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!, 6000);

            Store.AddParticipants([NewParticipant(ev.Identifier, distance, "1")]);
            await holder;

            Assert.Single(Db.GetParticipants(ev.Identifier));
        }

        [Fact]
        public void A_runsignup_bib_change_keeps_the_old_bib_as_its_own_row()
        {
            Setup();
            ev.RegistrationApiId = 1;
            ev.RegistrationRaceId = "5";
            Store.UpdateEvent(ev);
            Store.SetRegistrationDistances(ev.Identifier, [new RegistrationDistance(ev.Identifier, "e1", "5K", distance.Identifier)]);
            RsuDownloadData Data(string bib) => new()
            {
                Participants = [new RsuParticipant { RegistrationId = "r1", EventId = "e1", FirstName = "Ann", LastName = "Lee", Birthdate = "1990-01-02", Gender = "F", Bib = bib }],
                RaceEvents = [new RsuEvent("e1", "5K", "6/15/2026 8:00", "5K")],
            };

            RunsignupDownload.Apply(Store, ev, Data("10"));
            RunsignupDownload.Apply(Store, ev, Data("20"));

            Assert.Equal(People(Db.GetParticipants(ev.Identifier)), People(Store.GetParticipants(ev.Identifier)));
            List<Participant> people = Db.GetParticipants(ev.Identifier);
            Assert.Equal(["10", "20"], people.Select(x => x.Bib).Order());
            Assert.True(people.Single(x => x.Bib == "10").EventSpecific.IsRemoved);
            Assert.False(people.Single(x => x.Bib == "20").EventSpecific.IsRemoved);
        }

        [Fact]
        public void An_api_bib_change_keeps_the_old_bib_as_its_own_row()
        {
            Setup();
            Store.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, "X");
            Participant p = Person("10", "Ann");

            ChronokeepParticipantSource.Download(Store, ev, [new ApiPerson { Identifier = $"X-{p.EventSpecific.Identifier}", Bib = "20", First = "Ann", Last = p.LastName, Birthdate = p.Birthdate, Distance = distance.Name, Gender = p.Gender }]);

            Assert.Equal(People(Db.GetParticipants(ev.Identifier)), People(Store.GetParticipants(ev.Identifier)));
            Assert.Equal(["10", "20"], Db.GetParticipants(ev.Identifier).Select(x => x.Bib).Order());
        }

        [Fact]
        public void A_bib_change_doesnt_put_back_details_that_changed_with_it()
        {
            Setup();
            Store.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, "X");
            Participant p = Person("10", "Ann");

            ChronokeepParticipantSource.Download(Store, ev, [new ApiPerson { Identifier = $"X-{p.EventSpecific.Identifier}", Bib = "20", First = "Ann", Last = p.LastName, Birthdate = p.Birthdate, Distance = distance.Name, Gender = "Non-Binary", Mobile = "555-0177" }]);

            Assert.Equal(People(Db.GetParticipants(ev.Identifier)), People(Store.GetParticipants(ev.Identifier)));
            Assert.All(Db.GetParticipants(ev.Identifier), x => Assert.Equal(("Non-Binary", "555-0177"), (x.Gender, x.Mobile)));
        }

        [Fact]
        public void The_same_person_twice_without_a_bib_is_one_entry_in_both()
        {
            Setup();
            Person("", "Same");
            Person("", "Same");

            Assert.Equal(People(Db.GetParticipants(ev.Identifier)), People(Store.GetParticipants(ev.Identifier)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Deleting_a_runner_deletes_their_results(bool single)
        {
            Setup();
            Participant p = Person("6", "Jo");
            Store.AddChipReads([Read("C1", 5)]);
            Store.AddTimingResult(Finish(p, Store.GetChipReads(ev.Identifier)[0].ReadId));
            if (single) Store.RemoveParticipantEntry(p);
            else Store.RemoveParticipantEntries([p]);

            Assert.Empty(Store.GetTimingResults(ev.Identifier));
            Assert.Equal(0, Count("time_results"));
        }

        [Fact]
        public void Adding_an_api_again_keeps_the_one_events_are_linked_to()
        {
            int first = Store.AddApi(new ApiObject());
            int second = Store.AddApi(new ApiObject());

            Assert.Equal(first, second);
            Assert.Single(Store.GetAllApi());
            Assert.Equal(first, Assert.Single(Db.GetAllApi()).Identifier);
        }

        [Fact]
        public void Changing_an_api_to_match_another_removes_neither()
        {
            Store.AddApi(new ApiObject { Url = "https://a/", AuthToken = "1" });
            int second = Store.AddApi(new ApiObject { Url = "https://b/", AuthToken = "2" });
            ApiObject api = Store.GetApi(second)!;
            api.Url = "https://a/";
            api.AuthToken = "1";

            Store.UpdateApi(api);

            Assert.Equal(2, Db.GetAllApi().Count);
            Assert.Equal("https://b/", Store.GetApi(second)!.Url);
            Assert.Equal("2", Store.GetApi(second)!.AuthToken);
        }

        [Fact]
        public void A_clock_with_a_name_or_address_thats_taken_isnt_added()
        {
            int first = Store.AddClock(new Chronoclock { Name = "A", Url = "a.local" });
            int second = Store.AddClock(new Chronoclock { Name = "A", Url = "b.local" });
            int third = Store.AddClock(new Chronoclock { Name = "C", Url = "c.local" });
            Store.UpdateClock(new Chronoclock { Identifier = third, Name = "A", Url = "c.local" });

            Assert.True(first > 0);
            Assert.Equal(-1, second);
            Assert.Equal(["A", "C"], Store.GetClocks().Select(x => x.Name).Order());
            Assert.Equal(["A", "C"], Db.GetClocks().Select(x => x.Name).Order());
        }

        [Fact]
        public void Clocks_are_there_with_no_event_open()
        {
            Store.AddClock(new Chronoclock { Name = "A", Url = "a.local" });
            Reload();

            Assert.Single(Store.GetClocks());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Resetting_the_database_leaves_one_that_can_be_started_again(bool hard)
        {
            Setup();
            Constants.Settings.SetupSettings(Store);
            string version = Db.GetAppSetting(Constants.Settings.DATABASE_VERSION)!.Value;
            Store.AddClock(new Chronoclock { Name = "A", Url = "a.local" });
            Exec($"INSERT INTO sms_subscriptions(event_id, bib, first, last, phone) VALUES ({ev.Identifier}, '1', '', '', '5551234567');");
            Store.SetRegistrationDistances(ev.Identifier, [new RegistrationDistance(ev.Identifier, "e1", "5K", distance.Identifier)]);
            Store.AddBibChipAssociation(-1, [new BibChipAssociation { Bib = "", Chip = "IGNORED" }]);

            if (hard) Store.HardResetDatabase();
            else Store.ResetDatabase();
            Constants.Settings.SetupSettings(Store);

            Assert.Empty(Store.GetEvents());
            Assert.Empty(Store.GetBibChips(-1));
            Assert.Empty(Store.GetClocks());
            foreach (string table in new[] { "events", "chronoclocks", "sms_subscriptions", "registration_distances", "bib_chip_assoc" })
            {
                Assert.Equal(0, Count(table));
            }
            Assert.Equal(version, Db.GetAppSetting(Constants.Settings.DATABASE_VERSION)?.Value);
            Assert.Equal(version, Store.GetAppSetting(Constants.Settings.DATABASE_VERSION)?.Value);
            Reload();
            Setup();
            Assert.Single(Db.GetEvents());
        }

        [Fact]
        public void Default_settings_saved_together_are_in_the_store_and_the_database()
        {
            Store.SetAppSetting(Constants.Settings.SEEN_WINDOW, "60");
            Constants.Settings.SetupSettings(Store);

            Assert.Equal("60", Store.GetAppSetting(Constants.Settings.SEEN_WINDOW)!.Value);
            foreach (string name in new[] { Constants.Settings.SERVER_NAME, Constants.Settings.PROGRAM_UNIQUE_MODIFIER, Constants.Settings.CONTACT_EMAIL })
            {
                Assert.NotNull(Store.GetAppSetting(name));
                Assert.Equal(Store.GetAppSetting(name)!.Value, Db.GetAppSetting(name)!.Value);
            }
            Assert.Equal("60", Db.GetAppSetting(Constants.Settings.SEEN_WINDOW)!.Value);
        }

        [Fact]
        public void The_announcers_repeat_window_is_still_set_after_a_restart()
        {
            Constants.Settings.SetupSettings(Store);
            Store.SetAppSetting(Constants.Settings.SEEN_WINDOW, "60");
            Reload();
            Constants.Settings.SetupSettings(Store);

            Assert.Equal("60", Store.GetAppSetting(Constants.Settings.SEEN_WINDOW)!.Value);
        }

        [Fact]
        public void A_reader_saved_again_or_under_another_address_is_replaced()
        {
            TimingSystem system = new("10.0.0.5", Constants.Readers.SYSTEM_RFID) { LocationId = TC.LOCATION_FINISH };
            Store.AddTimingSystem(system);
            system.LocationId = TC.LOCATION_START;
            Store.AddTimingSystem(system);
            Assert.Single(Db.GetTimingSystems());

            system.IpAddress = "";
            Store.RemoveTimingSystem(system);

            Assert.Empty(Store.GetTimingSystems());
            Assert.Empty(Db.GetTimingSystems());
        }

        [Fact]
        public void Upload_is_saved_when_a_distance_is_updated()
        {
            Setup();
            distance.Upload = true;
            Store.UpdateDistance(distance);

            Assert.True(Store.GetDistance(distance.Identifier)!.Upload);
        }

        [Fact]
        public void Someone_older_than_every_age_group_isnt_in_one()
        {
            Setup();
            ev.CommonAgeGroups = true;
            Store.UpdateEvent(ev);
            Store.AddAgeGroups([new AgeGroup(ev.Identifier, -1, 0, 39), new AgeGroup(ev.Identifier, -1, 40, 59)]);

            Participant old = AddStoreParticipant(ev.Identifier, distance, "7", "Old", birthday: "01/01/1940");
            Participant ageless = AddStoreParticipant(ev.Identifier, distance, "8", "None", birthday: "");
            Participant ann = Person("9", "Ann");
            typeof(Participant).GetField("birthdate", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(ann, "");
            Store.UpdateParticipant(ann);

            // 40-59 isn't an "Over 40" group, so an 86 year old doesn't fit it.
            Assert.Equal(TC.TIMERESULT_DUMMYAGEGROUP, old.EventSpecific.AgeGroupId);
            Assert.Equal(TC.TIMERESULT_DUMMYAGEGROUP, ageless.EventSpecific.AgeGroupId);
            Assert.Equal(TC.TIMERESULT_DUMMYAGEGROUP, ann.EventSpecific.AgeGroupId);
            Assert.Equal(TC.TIMERESULT_DUMMYAGEGROUP, Db.GetParticipants(ev.Identifier).Single(x => x.Bib == "7").EventSpecific.AgeGroupId);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Removing_a_distance_removes_whats_in_it(bool byId)
        {
            Setup();
            Distance d = AddStoreDistance(ev.Identifier, "Gone");
            AddStoreParticipant(ev.Identifier, d, "1");
            Store.AddSegment(new Segment(ev.Identifier, d.Identifier, TC.LOCATION_FINISH, 1, 0, 1, 1, "S", "", ""));
            Store.AddAgeGroup(new AgeGroup(ev.Identifier, d.Identifier, 0, 99));

            if (byId) Store.RemoveDistance(d.Identifier);
            else Store.RemoveDistance(d);

            Assert.Empty(Store.GetParticipants(ev.Identifier));
            Assert.Empty(Store.GetSegments(ev.Identifier));
            Assert.Empty(Store.GetAgeGroups(ev.Identifier));
        }

        [Fact]
        public void Laps_are_named_the_same_after_a_distance_is_renamed()
        {
            Setup();
            ev.EventType = TC.EVENT_TYPE_TIME;
            Store.UpdateEvent(ev);
            Participant p = Person("1");
            distance.Name = "Renamed";
            Store.UpdateDistance(distance);
            Store.AddChipReads([Read("C1", 5)]);
            Store.AddTimingResult(Finish(p, Store.GetChipReads(ev.Identifier)[0].ReadId, occurrence: 2));
            string name = Store.GetTimingResults(ev.Identifier)[0].SegmentName;
            Reload();

            Assert.Equal(Store.GetTimingResults(ev.Identifier)[0].SegmentName, name);
        }

        [Fact]
        public void Separating_the_start_and_finish_names_both()
        {
            Setup();
            ev.CommonStartFinish = false;
            Store.UpdateEvent(ev);
            Store.AddChipReads([new ChipRead(ev.Identifier, TC.LOCATION_START, "C1", new DateTime(2026, 6, 15, 8, 0, 0)), Read("C1", 5)]);

            Assert.Equal(["Finish", "Start"], Store.GetChipReads(ev.Identifier).Select(x => x.LocationName).Order());
        }

        [Theory]
        [InlineData("Street2")]
        [InlineData("City")]
        [InlineData("State")]
        [InlineData("Country")]
        [InlineData("Gender")]
        [InlineData("Email")]
        [InlineData("Phone")]
        [InlineData("Mobile")]
        [InlineData("Parent")]
        [InlineData("EcName")]
        [InlineData("EcPhone")]
        public void A_change_to_any_detail_counts_as_an_edit(string field)
        {
            Setup();
            Participant p = Person("1");
            Participant edited = p.Clone();
            Assert.True(edited.Matches(p));
            typeof(Participant).GetProperty(field)!.SetValue(edited, "Changed");

            Assert.False(edited.Matches(p));
        }
    }
}
