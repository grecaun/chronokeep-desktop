using Chronokeep.Agents;
using Chronokeep.Database;
using Chronokeep.Objects;
using Chronokeep.Test.MemStore;
using Chronokeep.Timing;
using System.Data.SQLite;
using MemStoreType = Chronokeep.MemStore.MemStore;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.Timing
{
    /// <summary>Someone's bib and the bib their chip or entry has can have different capitals.</summary>
    public class BibCapitalsTests : RoutineTestBase
    {
        private readonly MemStoreType store;

        internal override IdbInterface ScoringDb => store;

        public BibCapitalsTests()
        {
            store = MemStoreTestBase.CreateStore(Db);
        }

        public override void Dispose()
        {
            MemStoreType.ResetVariables();
            base.Dispose();
        }

        private Participant Setup(int type = TC.EVENT_TYPE_DISTANCE)
        {
            SetupEvent(type);
            Distance distance = AddRaceDistance(configure: x => x.EndSeconds = 7200);
            Participant output = AddParticipant(TheEvent.Identifier, distance, "A12", "Pat", "Tester", "01/02/1990", "F", "");
            store.AddBibChipAssociation(TheEvent.Identifier, [new BibChipAssociation { EventId = TheEvent.Identifier, Bib = "a12", Chip = "500" }]);
            return output;
        }

        [Theory]
        [InlineData(TC.EVENT_TYPE_DISTANCE)]
        [InlineData(TC.EVENT_TYPE_TIME)]
        [InlineData(TC.EVENT_TYPE_BACKYARD_ULTRA)]
        public void A_chip_counts_for_the_person(int type)
        {
            Participant person = Setup(type);
            ReadAt("500", 5);
            ReadAt("500", 1500);

            switch (type)
            {
                case TC.EVENT_TYPE_TIME: ProcessTime(); break;
                case TC.EVENT_TYPE_BACKYARD_ULTRA: ProcessBackyard(); break;
                default: ProcessDistance(); break;
            }

            TimeResult finish = FinishFor("A12");
            Assert.Equal(person.EventSpecific.Identifier, finish.EventSpecificId);
            Assert.Equal(1, finish.Place);
            Assert.All(Results(), x => Assert.Equal("Bib:A12", x.UnknownId));
            Assert.All(store.GetChipReads(TheEvent.Identifier), x => Assert.Equal("Pat Tester", x.Name));
            Assert.All(Db.GetChipReads(TheEvent.Identifier), x => Assert.Equal(("A12", "Pat Tester"), (x.Bib, x.Name)));
        }

        [Fact]
        public void An_entry_counts_for_the_person()
        {
            Participant person = Setup();
            ManualAt("a12", 900, TC.CHIPREAD_STATUS_DNF);

            ProcessDistance();

            Assert.Equal((person.EventSpecific.Identifier, TC.TIMERESULT_STATUS_DNF), (FinishFor("A12").EventSpecificId, FinishFor("A12").Status));
        }

        [Fact]
        public void A_chip_marked_dns_stops_the_person_being_scored()
        {
            Setup();
            ChipRead dns = ReadAt("500", -100);
            dns.Status = TC.CHIPREAD_STATUS_DNS;
            store.SetChipReadStatus(dns);

            Assert.Contains("A12", BuildDictionary().DnsBibs);
        }

        [Fact]
        public void Reads_are_scored_again_when_the_person_is_added_or_removed()
        {
            Participant person = Setup();
            ReadAt("500", 1500);
            Dictionary<int, (string, string)> before = Rescore.GetPeople(TheEvent, store);

            store.RemoveParticipantEntries([person]);

            Assert.Equal("A12", Assert.Single(store.GetChipReads(TheEvent.Identifier)).Bib);
            Assert.True(Rescore.PeopleChanged(TheEvent, store, before));
        }

        /// <summary>Writes every bib saved in the way older versions could, then opens the event again.</summary>
        private void SaveInLowercase()
        {
            Exec("UPDATE eventspecific SET eventspecific_bib=lower(eventspecific_bib); UPDATE bib_chip_assoc SET bib=lower(bib); " +
                "UPDATE chipreads SET read_bib=lower(read_bib); UPDATE alarms SET alarm_bib=lower(alarm_bib); " +
                "UPDATE time_results SET timeresult_unknown_id=replace(timeresult_unknown_id, 'A12', 'a12');");
            MemStoreType.ResetVariables();
            store.Initialize();
        }

        private long LowercaseResults() => Count("time_results", "timeresult_unknown_id='Bib:a12'");

        [Fact]
        public void Bibs_saved_in_lowercase_are_shown_and_found_in_capitals()
        {
            Participant person = Setup();
            ManualAt("a12", 1500, TC.CHIPREAD_STATUS_NONE);
            ProcessDistance();
            store.SaveAlarm(TheEvent.Identifier, new Alarm(-1, "a12", "", true, 3));
            SaveInLowercase();

            foreach (IdbInterface database in new IdbInterface[] { store, Db })
            {
                Assert.Equal("A12", Assert.Single(database.GetParticipants(TheEvent.Identifier)).Bib);
                Assert.Equal("A12", Assert.Single(database.GetBibChips(TheEvent.Identifier)).Bib);
                Assert.Equal("A12", Assert.Single(database.GetChipReads(TheEvent.Identifier)).Bib);
                Assert.Equal("A12", Assert.Single(database.GetAlarms(TheEvent.Identifier)).Bib);
                Assert.All(database.GetTimingResults(TheEvent.Identifier), x => Assert.Equal(("A12", "Bib:A12"), (x.Bib, x.UnknownId)));
                Assert.Equal(person.EventSpecific.Identifier, database.GetParticipantBib(TheEvent.Identifier, "a12")?.EventSpecific.Identifier);
                Assert.Equal(person.EventSpecific.Identifier, database.GetParticipantChip(TheEvent.Identifier, "500")?.EventSpecific.Identifier);
            }
        }

        [Fact]
        public void Results_saved_in_lowercase_are_replaced_and_changed_instead_of_added_again()
        {
            Setup();
            ReadAt("500", 1500);
            ProcessDistance();
            long before = Count("time_results");
            SaveInLowercase();
            Assert.True(LowercaseResults() > 0);

            List<TimeResult> results = store.GetTimingResults(TheEvent.Identifier);
            results.ForEach(x => x.Uploaded = TC.TIMERESULT_UPLOADED_TRUE);
            store.SetUploadedTimingResults(results);
            Assert.Equal(before, Count("time_results", $"timeresult_uploaded={TC.TIMERESULT_UPLOADED_TRUE}"));
            store.AddTimingResults(results);

            Assert.Equal((before, 0), (Count("time_results"), LowercaseResults()));
            SaveInLowercase();
            store.RemoveTimingResult(results[0]);
            Assert.Equal(before - 1, Count("time_results"));
        }

        [Fact]
        public void A_read_or_alarm_saved_in_lowercase_isnt_added_again()
        {
            Setup();
            ManualAt("A12", 1500, TC.CHIPREAD_STATUS_NONE);
            store.SaveAlarm(TheEvent.Identifier, new Alarm(-1, "A12", "", true, 3));
            SaveInLowercase();

            ManualAt("A12", 1500, TC.CHIPREAD_STATUS_NONE);
            store.SaveAlarm(TheEvent.Identifier, new Alarm(-1, "A12", "", true, 4));

            Assert.Equal((1, 1), (Count("chipreads"), Count("alarms")));
        }

        [Fact]
        public void Agents_see_the_persons_chips_and_reads()
        {
            Participant person = Setup();
            ReadAt("500", 1500);
            using SQLiteConnection connection = new($"Data Source={DbPath};Version=3;Foreign Keys=False");
            connection.Open();

            RaceData race = new(TheEvent, connection, DateTime.Now);

            Assert.Equal(["500"], race.ChipsByBib[person.Bib]);
            Assert.Single(race.ReadsOf[RaceData.Key(person)]);
            Assert.Equal("Pat", race.PersonWith("A12")?.FirstName);
        }
    }
}
