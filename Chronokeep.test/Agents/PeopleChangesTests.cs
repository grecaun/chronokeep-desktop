using Avalonia.Headless.XUnit;
using Chronokeep.Agents.Changes;
using Chronokeep.Objects;

namespace Chronokeep.Test.Agents
{
    /// <summary>Changing people and chips.</summary>
    public class PeopleChangesTests : ChangeTestBase
    {
        private static ChangePersonArguments Person(string? bib = null, string? name = null, string? first = null, string? last = null, string? newBib = null, string? distance = null, int? age = null, string? gender = null, string? division = null) =>
            new(bib, name, first, last, newBib, distance, age, gender, division);

        [AvaloniaFact]
        public void A_person_is_added()
        {
            string answer = Make("add_person", new AddPersonArguments("pat", "Lee", "5k", "a12", 30, "f", "Team"));

            Participant saved = Saved("A12");
            Assert.Equal(("Pat", "Lee", FiveK.Identifier, "Woman", "Team", 30), (saved.FirstName, saved.LastName, saved.EventSpecific.DistanceIdentifier, saved.Gender, saved.Division, saved.GetAge(Race.Date)));
            Assert.StartsWith("Added Pat Lee: 5K, bib A12, age 30, Woman, division Team.", answer);
        }

        [AvaloniaFact]
        public void A_person_is_not_added_twice_or_with_a_taken_bib()
        {
            Runner("1");
            Make("add_person", new AddPersonArguments("Pat", "Lee", "5K", null, null, null, null));

            Assert.Contains("same as another entry", Refused("add_person", new AddPersonArguments("Pat", "Lee", "5K", null, null, null, null)));
            Assert.Contains("already Sam Runner's", Refused("add_person", new AddPersonArguments("Pat", "Lee", "5K", "1", null, null, null)));
            Assert.Contains("need a name", Refused("add_person", new AddPersonArguments(" ", "", "5K", "2", null, null, null)));
            Assert.Contains("no distance 10K", Refused("add_person", new AddPersonArguments("Pat", "Lee", "10K", "2", null, null, null)));
            Assert.Contains("from 1 to 120", Refused("add_person", new AddPersonArguments("Pat", "Lee", "5K", "2", 0, null, null)));
        }

        [AvaloniaFact]
        public void Only_what_is_given_changes()
        {
            Participant before = Runner("1").Clone();

            string answer = Make("change_person", Person("1", last: "Smith", newBib: "b2", gender: "man"));

            Participant saved = Saved("B2");
            Assert.Equal(("Sam", "Smith", "Man"), (saved.FirstName, saved.LastName, saved.Gender));
            // What agents never see stays as it was.
            Assert.Equal((before.Birthdate, before.Street, before.Email, before.Phone, before.Mobile, before.EcName, before.Comments),
                (saved.Birthdate, saved.Street, saved.Email, saved.Phone, saved.Mobile, saved.EcName, saved.Comments));
            Assert.Equal(before.EventSpecific.Version + 1, saved.EventSpecific.Version);
            Assert.StartsWith("Changed Sam Runner (bib 1): name Sam Runner to Sam Smith, bib 1 to B2, gender", answer);
            Assert.DoesNotContain(before.Street, answer);
        }

        [AvaloniaFact]
        public void An_age_replaces_the_birthdate_only_when_it_is_different()
        {
            Participant person = Runner("1");
            string birthdate = person.Birthdate;
            int age = person.GetAge(Race.Date);

            Assert.Contains("already has those details", Refused("change_person", Person("1", age: age)));
            Assert.Equal(birthdate, Saved("1").Birthdate);
            Make("change_person", Person("1", age: age + 5));
            Assert.Equal(age + 5, Saved("1").GetAge(Race.Date));
        }

        [AvaloniaFact]
        public void Someone_without_a_bib_is_found_by_name_and_a_bib_can_be_taken_away()
        {
            Runner("1");

            Make("change_person", Person("1", newBib: ""));
            Assert.Equal("", Assert.Single(SavedDb.GetParticipants(Race.Identifier)).Bib);
            Make("change_person", Person(name: "sam runner", newBib: "5"));
            Assert.Equal("Sam", Saved("5").FirstName);
            Assert.Contains("nobody in Big Race is bib 1", Refused("change_person", Person("1", newBib: "6")));
            Assert.Contains("Say who", Refused("change_person", Person(newBib: "6")));
        }

        [AvaloniaFact]
        public void Anonymous_people_are_not_named()
        {
            Db.AddParticipant(new("Secret", "Person", "", "", "", "", "", new(Race.Identifier, FiveK.Identifier, FiveK.Name, "1", 0, "", "", "", true, "", ""), "", "", "", "", "", "", "F", "", ""));

            string answer = Make("change_person", Person("1", newBib: "2"));

            Assert.DoesNotContain("Secret", answer);
            Assert.DoesNotContain("Secret", Refused("add_person", new AddPersonArguments("Pat", "Lee", "5K", "2", null, null, null)));
            Assert.Contains("anonymous", Refused("change_person", Person("2", first: "Pat")));
            Assert.Contains("nobody in", Refused("change_person", Person(name: "Secret Person", newBib: "3")));
        }

        [AvaloniaFact]
        public void Several_people_move_together_or_not_at_all()
        {
            Runner("1");
            Runner("2", "Alex");
            Runner("3", "Kim");

            Assert.Contains("bib 9", Refused("change_distance", new ChangeDistanceArguments(["1", "9"], "5K Early")));
            Assert.Equal(FiveK.Identifier, Saved("1").EventSpecific.DistanceIdentifier);
            Make("change_distance", new ChangeDistanceArguments(["1", "2", "2"], "5K Early"));

            Assert.Equal([Early.Identifier, Early.Identifier, FiveK.Identifier], new[] { "1", "2", "3" }.Select(b => Saved(b).EventSpecific.DistanceIdentifier));
            Assert.Equal("5K Early", Db.GetParticipantBib(Race.Identifier, "1")!.Distance);
            Assert.Contains("already in 5K Early", Refused("change_distance", new ChangeDistanceArguments(["1"], "5K Early")));
        }

        [AvaloniaFact]
        public void A_chip_is_only_taken_from_another_bib_when_asked_to()
        {
            Assert.Contains("Nobody has bib 12", Make("assign_chip", new AssignChipArguments("00AB", "12", false)));
            Assert.Contains("is bib 12's", Refused("assign_chip", new AssignChipArguments("ab", "13", false)));
            Assert.Contains("taken from bib 12", Make("assign_chip", new AssignChipArguments("AB", "13", true)));
            Assert.Equal("13", Assert.Single(SavedDb.GetBibChips(Race.Identifier)).Bib);

            Assert.Contains("from bib 13", Make("remove_chip", new RemoveChipArguments("AB")));
            Assert.Empty(SavedDb.GetBibChips(Race.Identifier));
            Assert.Contains("isn't anyone's", Refused("remove_chip", new RemoveChipArguments("AB")));
        }
    }
}
