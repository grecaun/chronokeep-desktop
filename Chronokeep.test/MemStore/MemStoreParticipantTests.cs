using Chronokeep.Network.API;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;

namespace Chronokeep.Test.MemStore
{
    public class MemStoreParticipantTests : MemStoreTestBase
    {
        [Fact]
        public void AddParticipant_CachesAndPersists()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var p = AddStoreParticipant(e.Identifier, d, "1");

            Assert.True(p.EventSpecific.Identifier > 0);
            Assert.Equal("5K", p.Distance);
            Assert.Same(p, Store.GetParticipantEventSpecific(e.Identifier, p.EventSpecific.Identifier));
            Assert.Single(Db.GetParticipants(e.Identifier));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Someone_deleted_doesnt_come_back_when_an_older_copy_is_saved(bool severalAtOnce)
        {
            Event e = AddCurrentEvent();
            Distance d = AddStoreDistance(e.Identifier);
            Participant person = AddStoreParticipant(e.Identifier, d, "1");
            Store.RemoveParticipantEntries([person]);

            if (severalAtOnce)
            {
                Store.UpdateParticipants([person]);
            }
            else
            {
                Store.UpdateParticipant(person);
            }

            Assert.Empty(Db.GetParticipants(e.Identifier));
            Assert.Empty(Store.GetParticipants(e.Identifier));
        }

        private static Participant Returning(int eventId, Distance d, string bib, string gender, string email, string city = "", string state = "") => new(
            "Jane", "Runner", "123 Main St", city, state, "97477", "01/02/1990",
            new EventSpecific(eventId, d.Identifier, d.Name, bib, 0, "", "", "", false, "", ""),
            email, "", "", "", "", "", gender, "", "");

        private static (string, string, string, string, string, string, string) Details(Participant p) =>
            (p.Gender, p.Email, p.Phone, p.City, p.State, p.Country, p.EcName);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Adding_someone_from_another_event_saves_their_new_details_and_keeps_the_rest(bool severalAtOnce)
        {
            Event last = AddCurrentEvent("Last Year");
            Participant before = AddStoreParticipant(last.Identifier, AddStoreDistance(last.Identifier), "1");
            Event now = AddCurrentEvent("This Year");
            Distance d = AddStoreDistance(now.Identifier);
            Participant person = Returning(now.Identifier, d, "2", "Non-Binary", "new@example.com");

            if (severalAtOnce)
            {
                Store.AddParticipants([person]);
            }
            else
            {
                Store.AddParticipant(person);
            }

            var expected = ("Non-Binary", "new@example.com", before.Phone, before.City, before.State, before.Country, before.EcName);
            Assert.Equal(expected, Details(Assert.Single(Store.GetParticipants(now.Identifier))));
            Reload();
            Assert.Equal(expected, Details(Assert.Single(Store.GetParticipants(now.Identifier))));
            Assert.Equal(expected, Details(Assert.Single(Db.GetParticipants(last.Identifier))));
        }

        [Fact]
        public void Adding_someone_without_a_gender_keeps_the_one_they_had()
        {
            Event last = AddCurrentEvent("Last Year");
            string gender = AddStoreParticipant(last.Identifier, AddStoreDistance(last.Identifier), "1").Gender;
            Event now = AddCurrentEvent("This Year");

            Store.AddParticipant(Returning(now.Identifier, AddStoreDistance(now.Identifier), "2", "Not Specified", ""));

            Assert.Equal(gender, Assert.Single(Db.GetParticipants(now.Identifier)).Gender);
        }

        [Fact]
        public void A_new_city_isnt_mixed_with_the_old_state()
        {
            Event last = AddCurrentEvent("Last Year");
            AddStoreParticipant(last.Identifier, AddStoreDistance(last.Identifier), "1");
            Event now = AddCurrentEvent("This Year");

            Store.AddParticipant(Returning(now.Identifier, AddStoreDistance(now.Identifier), "2", "F", "", city: "Vancouver"));

            Participant saved = Assert.Single(Db.GetParticipants(now.Identifier));
            Assert.Equal(("Vancouver", "", ""), (saved.City, saved.State, saved.Country));
        }

        [Fact]
        public void Someone_deleted_and_added_again_has_the_details_they_were_added_with()
        {
            Event e = AddCurrentEvent();
            Distance d = AddStoreDistance(e.Identifier);
            Store.RemoveParticipantEntries([AddStoreParticipant(e.Identifier, d, "1")]);

            Store.AddParticipant(Returning(e.Identifier, d, "1", "Man", "new@example.com"));

            Participant saved = Assert.Single(Db.GetParticipants(e.Identifier));
            Assert.Equal(("Man", "new@example.com"), (saved.Gender, saved.Email));
        }

        [Fact]
        public void Someones_other_entry_shows_their_new_details_right_away()
        {
            Event e = AddCurrentEvent();
            Participant first = AddStoreParticipant(e.Identifier, AddStoreDistance(e.Identifier), "1");

            Store.AddParticipant(Returning(e.Identifier, AddStoreDistance(e.Identifier, "10K"), "2", "F", "new@example.com"));

            Assert.Equal("new@example.com", Store.GetParticipantEventSpecific(e.Identifier, first.EventSpecific.Identifier)!.Email);
            Assert.All(Db.GetParticipants(e.Identifier), x => Assert.Equal("new@example.com", x.Email));
        }

        [Fact]
        public void AddParticipant_AssignsCommonAgeGroup()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var g = new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 30, 39);
            Store.AddAgeGroup(g);

            var p = AddStoreParticipant(e.Identifier, d, "1", birthday: "01/02/1990");

            Assert.Equal(g.GroupId, p.EventSpecific.AgeGroupId);
            Assert.Equal("30-39", p.EventSpecific.AgeGroupName);
            Assert.Equal(g.GroupId, Db.GetParticipantBib(e.Identifier, "1")!.EventSpecific.AgeGroupId);
        }

        [Fact]
        public void AddParticipant_AssignsDistanceAgeGroup_WhenNotCommon()
        {
            var e = AddCurrentEvent();
            e.CommonAgeGroups = false;
            Store.UpdateEvent(e);
            var d = AddStoreDistance(e.Identifier);
            var g = new AgeGroup(e.Identifier, d.Identifier, 30, 39);
            Store.AddAgeGroup(g);

            var p = AddStoreParticipant(e.Identifier, d, "1", birthday: "01/02/1990");

            Assert.Equal(g.GroupId, p.EventSpecific.AgeGroupId);
        }

        // The event is on 15 June 2026.
        [Theory]
        [InlineData("01/02/2026", false, "")]          // 0, younger than the first group
        [InlineData("01/02/1970", false, "40-59")]     // 56
        [InlineData("01/02/1920", false, "")]          // 106, older than every group
        [InlineData("01/02/1920", true, "Over 40")]    // 106, in the last group, which takes anyone older
        [InlineData("01/02/2026", true, "")]
        public void People_who_dont_fit_an_age_group_arent_put_in_one(string birthday, bool lastGroup, string expected)
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            Store.AddAgeGroup(new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 1, 39));
            Store.AddAgeGroup(new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 40, 59) { LastGroup = lastGroup });

            var p = AddStoreParticipant(e.Identifier, d, "1", birthday: birthday);

            Assert.Equal(expected, p.EventSpecific.AgeGroupName);
            Assert.Equal(expected.Length > 0, p.EventSpecific.AgeGroupId != Constants.Timing.TIMERESULT_DUMMYAGEGROUP);
        }

        [Fact]
        public void A_group_that_ends_at_99_takes_anyone_older()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var g = new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 90, 99);
            Store.AddAgeGroup(new AgeGroup(e.Identifier, Constants.Timing.COMMON_AGEGROUPS_DISTANCEID, 0, 89));
            Store.AddAgeGroup(g);

            var p = AddStoreParticipant(e.Identifier, d, "1", birthday: "01/02/1920");

            Assert.Equal(g.GroupId, p.EventSpecific.AgeGroupId);
        }

        [Fact]
        public void AddParticipants_CachesEveryone()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            Store.AddParticipants([
                NewParticipant(e.Identifier, d, "1", first: "A"),
                NewParticipant(e.Identifier, d, "2", first: "B")]);

            Assert.Equal(2, Store.GetParticipants(e.Identifier).Count);
            Assert.Equal(2, Db.GetParticipants(e.Identifier).Count);
        }

        [Fact]
        public void Lookups_FindCachedParticipants()
        {
            var e = AddCurrentEvent();
            var fiveK = AddStoreDistance(e.Identifier, "5K");
            var tenK = AddStoreDistance(e.Identifier, "10K");
            var p = AddStoreParticipant(e.Identifier, fiveK, "42", first: "Look");
            AddStoreParticipant(e.Identifier, tenK, "43", first: "Other");
            Store.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = "42", Chip = "C42" }]);

            Assert.Equal("Look", Store.GetParticipantBib(e.Identifier, "42")!.FirstName);
            Assert.Equal("Look", Store.GetParticipantChip(e.Identifier, "C42")!.FirstName);
            Assert.Equal("Look", Store.GetParticipant(e.Identifier, p.Identifier)!.FirstName);
            Assert.Equal("Look", Store.GetParticipant(e.Identifier, NewParticipant(e.Identifier, fiveK, "", first: "LOOK"))!.FirstName);
            Assert.Equal(p.Identifier, Store.GetParticipantId(NewParticipant(e.Identifier, fiveK, "", first: "Look")));
            Assert.Equal("Look", Assert.Single(Store.GetParticipants(e.Identifier, fiveK.Identifier)).FirstName);
            Assert.Null(Store.GetParticipantBib(e.Identifier, "999"));
            Assert.Empty(Store.GetParticipants(e.Identifier + 100));
        }

        [Fact]
        public void A_bib_belongs_to_whoever_wasnt_removed()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var removed = AddStoreParticipant(e.Identifier, d, "42", first: "Gone");
            removed.EventSpecific.Removed = Constants.Registration.Removed("refunded");
            Store.UpdateParticipant(removed);
            Store.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = "42", Chip = "C42" }]);

            // They're still found when nobody else has the bib.
            Assert.Equal("Gone", Store.GetParticipantBib(e.Identifier, "42")!.FirstName);
            Assert.Equal("Gone", Store.GetParticipantChip(e.Identifier, "C42")!.FirstName);

            AddStoreParticipant(e.Identifier, d, "42", first: "Here");

            Assert.Equal("Here", Store.GetParticipantBib(e.Identifier, "42")!.FirstName);
            Assert.Equal("Here", Store.GetParticipantChip(e.Identifier, "C42")!.FirstName);
        }

        [Fact]
        public void UpdateParticipant_UpdatesCacheAndDatabase()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var p = AddStoreParticipant(e.Identifier, d, "1");
            p.Status = Constants.Timing.EVENTSPECIFIC_FINISHED;

            Store.UpdateParticipant(p);

            Assert.Equal(Constants.Timing.EVENTSPECIFIC_FINISHED, Store.GetParticipantBib(e.Identifier, "1")!.Status);
            Assert.Equal(Constants.Timing.EVENTSPECIFIC_FINISHED, Db.GetParticipantBib(e.Identifier, "1")!.Status);
        }

        [Fact]
        public void UpdateParticipants_UpdatesEveryone()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            AddStoreParticipant(e.Identifier, d, "1", first: "A");
            AddStoreParticipant(e.Identifier, d, "2", first: "B");
            var parts = Store.GetParticipants(e.Identifier);
            parts.ForEach(p => p.Status = Constants.Timing.EVENTSPECIFIC_DNF);

            Store.UpdateParticipants(parts);

            Assert.All(Db.GetParticipants(e.Identifier), p => Assert.Equal(Constants.Timing.EVENTSPECIFIC_DNF, p.Status));
        }

        [Fact]
        public void RemoveParticipantVariants_RemoveFromCache()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var a = AddStoreParticipant(e.Identifier, d, "1", first: "A");
            var b = AddStoreParticipant(e.Identifier, d, "2", first: "B");
            var c = AddStoreParticipant(e.Identifier, d, "3", first: "C");

            Store.RemoveParticipant(a.Identifier);
            Store.RemoveParticipantEntry(b);
            Assert.Equal("3", Assert.Single(Store.GetParticipants(e.Identifier)).Bib);

            Store.RemoveParticipantEntries([c]);
            Assert.Empty(Store.GetParticipants(e.Identifier));
            Assert.Empty(Db.GetParticipants(e.Identifier));
        }

        [Fact]
        public void GetDivisions_ReturnsDistinctDivisions()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            Store.AddParticipants([
                NewParticipant(e.Identifier, d, "1", first: "A", division: "Elite"),
                NewParticipant(e.Identifier, d, "2", first: "B", division: "Elite"),
                NewParticipant(e.Identifier, d, "3", first: "C", division: "Open")]);
            Assert.Equal(["Elite", "Open"], Store.GetDivisions(e.Identifier).Order());
        }

        [Fact]
        public void GetDistanceParticipantsStatus_GroupsByStatus()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            AddStoreParticipant(e.Identifier, d, "1", first: "A");
            var finished = AddStoreParticipant(e.Identifier, d, "2", first: "B");
            finished.Status = Constants.Timing.EVENTSPECIFIC_FINISHED;
            Store.UpdateParticipant(finished);

            var byStatus = Store.GetDistanceParticipantsStatus(e.Identifier, d.Identifier);

            Assert.Single(byStatus[Constants.Timing.EVENTSPECIFIC_FINISHED]);
            Assert.Single(byStatus[Constants.Timing.EVENTSPECIFIC_UNKNOWN]);
        }

        /// <summary>A copy of an entry with another first name and email, the way the participant window makes one.</summary>
        private static Participant Edited(Participant p, string first, string email) => new(p.Identifier, first, p.LastName,
            p.Street, p.City, p.State, p.Zip, p.Birthdate, p.EventSpecific, email, p.Phone, p.Mobile, p.Parent, p.Country,
            p.Street2, p.Gender, p.EcName, p.EcPhone);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Editing_someone_changes_their_other_entry_too(bool severalAtOnce)
        {
            Event e = AddCurrentEvent();
            Participant five = AddStoreParticipant(e.Identifier, AddStoreDistance(e.Identifier), "1");
            Participant ten = AddStoreParticipant(e.Identifier, AddStoreDistance(e.Identifier, "10K"), "2");
            Assert.Equal(five.Identifier, ten.Identifier);

            Participant edited = Edited(five, five.FirstName, "new@example.com");
            if (severalAtOnce) Store.UpdateParticipants([edited]);
            else Store.UpdateParticipant(edited);

            Participant other = Store.GetParticipantBib(e.Identifier, "2")!;
            Assert.Equal("new@example.com", other.Email);
            // Saving the other entry, such as when it's scored, doesn't undo the edit.
            Store.UpdateParticipants([other]);
            Assert.All(Db.GetParticipants(e.Identifier), x => Assert.Equal("new@example.com", x.Email));
        }

        /// <summary>Which of someone's entries are marked as edited, checking that the database has the same.</summary>
        private Dictionary<string, bool> Edits(Event e)
        {
            Dictionary<string, int> saved = Db.GetParticipants(e.Identifier).ToDictionary(x => x.Bib, x => x.EventSpecific.Version);
            Assert.Equal(saved, Store.GetParticipants(e.Identifier).ToDictionary(x => x.Bib, x => x.EventSpecific.Version));
            return Store.GetParticipants(e.Identifier).ToDictionary(x => x.Bib, x => x.EventSpecific.WasEdited);
        }

        [Fact]
        public void Downloading_doesnt_undo_an_edit_to_someone_with_two_entries()
        {
            Event e = AddCurrentEvent();
            Distance fiveK = AddStoreDistance(e.Identifier);
            Participant five = AddStoreParticipant(e.Identifier, fiveK, "1");
            Participant ten = AddStoreParticipant(e.Identifier, AddStoreDistance(e.Identifier, "10K"), "2");
            AddStoreParticipant(e.Identifier, fiveK, "3", first: "Someone", last: "Else");
            Store.SetAppSetting(Constants.Settings.PROGRAM_UNIQUE_MODIFIER, "X");
            List<ApiPerson> website = [new(five, "X"), new(ten, "X")];
            Participant edited = five.Clone();
            edited.Update(five.FirstName, five.LastName, "Non-Binary", five.Birthdate, fiveK, "1", "555-0100");
            edited.EventSpecific.Version += 1;

            Store.UpdateParticipant(edited);
            Assert.Equal(new() { ["1"] = true, ["2"] = true, ["3"] = false }, Edits(e));
            ChronokeepParticipantSource.Download(Store, e, website);

            foreach (Participant entry in Db.GetParticipants(e.Identifier).Where(x => x.Bib != "3"))
            {
                Assert.Equal("Non-Binary", entry.Gender);
                Assert.Equal("555-0100", entry.Mobile);
            }
        }

        [Fact]
        public void Only_changing_details_here_marks_the_other_entry()
        {
            Event e = AddCurrentEvent();
            Participant five = AddStoreParticipant(e.Identifier, AddStoreDistance(e.Identifier), "1");
            AddStoreParticipant(e.Identifier, AddStoreDistance(e.Identifier, "10K"), "2");

            // Downloaded details aren't an edit.
            Store.UpdateParticipant(Edited(five, five.FirstName, "downloaded@example.com"));
            Assert.Equal(new() { ["1"] = false, ["2"] = false }, Edits(e));

            // Neither is changing something that's only about one entry.
            Participant changed = five.Clone();
            changed.EventSpecific.Bib = "4";
            changed.EventSpecific.Version += 1;
            Store.UpdateParticipants([changed]);
            Assert.Equal(new() { ["4"] = true, ["2"] = false }, Edits(e));
        }

        [Fact]
        public void Fixing_a_name_to_match_someone_saved_keeps_their_details()
        {
            Event lastYear = AddCurrentEvent("Last Year");
            AddStoreParticipant(lastYear.Identifier, AddStoreDistance(lastYear.Identifier), "9");
            Event thisYear = AddCurrentEvent("This Year");
            Participant typo = NewParticipant(thisYear.Identifier, AddStoreDistance(thisYear.Identifier), "1", first: "Jnae");
            typo = Store.AddParticipant(Edited(typo, "Jnae", ""))!;

            Store.UpdateParticipant(Edited(typo, "Jane", ""));

            Assert.Equal("jane@example.com", Assert.Single(Db.GetParticipants(lastYear.Identifier)).Email);
            Assert.Equal("jane@example.com", Assert.Single(Store.GetParticipants(thisYear.Identifier)).Email);
        }
    }

    public class MemStoreBibChipTests : MemStoreTestBase
    {
        [Fact]
        public void AddBibChipAssociation_TrimsCachesAndLabelsReads()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            AddStoreParticipant(e.Identifier, d, "5", first: "Chip", last: "Owner");
            Store.AddChipRead(NewRead(e.Identifier, "C5"));

            Store.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = " 5 ", Chip = " C5 " }]);

            var assoc = Assert.Single(Store.GetBibChips(e.Identifier));
            Assert.Equal("5", assoc.Bib);
            Assert.Equal("C5", assoc.Chip);
            var read = Assert.Single(Store.GetChipReads(e.Identifier));
            Assert.Equal("5", read.Bib);
            Assert.Equal("Chip Owner", read.Name);
            Assert.Single(Db.GetBibChips(e.Identifier));
        }

        [Fact]
        public void IgnoredChips_UseEventIdNegativeOne()
        {
            AddCurrentEvent();
            Store.AddBibChipAssociation(-1, [new BibChipAssociation { EventId = -1, Bib = "", Chip = "IGNORE-ME" }]);
            Assert.Equal("IGNORE-ME", Assert.Single(Store.GetBibChips(-1)).Chip);

            Store.RemoveBibChipAssociation(-1, "IGNORE-ME");
            Assert.Empty(Store.GetBibChips(-1));
        }

        [Fact]
        public void RemoveBibChipAssociation_ClearsReadLabels()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            AddStoreParticipant(e.Identifier, d, "5", first: "Chip");
            Store.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = "5", Chip = "C5" }]);
            Store.AddChipRead(NewRead(e.Identifier, "C5"));

            Store.RemoveBibChipAssociation(e.Identifier, "C5");

            Assert.Empty(Store.GetBibChips(e.Identifier));
            var read = Assert.Single(Store.GetChipReads(e.Identifier));
            Assert.Equal("", read.Bib);
            Assert.Equal("", read.Name);
        }

        [Fact]
        public void RemoveBibChipAssociation_ByChip_DoesNotLeaveStaleBibMapping()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            Store.AddBibChipAssociation(e.Identifier, [new BibChipAssociation { EventId = e.Identifier, Bib = "5", Chip = "C5" }]);
            Store.AddChipRead(NewRead(e.Identifier, "C5"));
            Store.RemoveBibChipAssociation(e.Identifier, "C5");

            // Adding the bib's runner afterwards must not label the now-unassigned chip's read.
            AddStoreParticipant(e.Identifier, d, "5", first: "Late");

            Assert.Equal("", Assert.Single(Store.GetChipReads(e.Identifier)).Name);
        }

        [Fact]
        public void RemoveOneOfTwoChips_KeepsTheOtherChipLabelled()
        {
            var e = AddCurrentEvent();
            var d = AddStoreDistance(e.Identifier);
            var a = new BibChipAssociation { EventId = e.Identifier, Bib = "5", Chip = "A" };
            var b = new BibChipAssociation { EventId = e.Identifier, Bib = "5", Chip = "B" };
            Store.AddBibChipAssociation(e.Identifier, [a, b]);
            Store.AddChipReads([NewRead(e.Identifier, "A", 1), NewRead(e.Identifier, "B", 2)]);

            Store.RemoveBibChipAssociation(a);
            // A participant change re-labels reads using the bib-to-chip map.
            AddStoreParticipant(e.Identifier, d, "5", first: "Two", last: "Chips");

            var reads = Store.GetChipReads(e.Identifier).ToDictionary(r => r.ChipNumber);
            Assert.Equal("", reads["A"].Name);
            Assert.Equal("Two Chips", reads["B"].Name);
            Assert.Equal("B", Assert.Single(Store.GetBibChips(e.Identifier)).Chip);
        }

        [Fact]
        public void RemoveBibChipAssociations_RemovesAll()
        {
            var e = AddCurrentEvent();
            var items = new List<BibChipAssociation>
            {
                new() { EventId = e.Identifier, Bib = "1", Chip = "A" },
                new() { EventId = e.Identifier, Bib = "2", Chip = "B" },
                new() { EventId = e.Identifier, Bib = "3", Chip = "C" },
            };
            Store.AddBibChipAssociation(e.Identifier, items);

            Store.RemoveBibChipAssociation(items[0]);
            Store.RemoveBibChipAssociations([items[1], items[2]]);

            Assert.Empty(Store.GetBibChips(e.Identifier));
            Assert.Empty(Db.GetBibChips(e.Identifier));
        }
    }
}
