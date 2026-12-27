using Avalonia.Headless.XUnit;
using Chronokeep.Objects;
using Chronokeep.Objects.ChronokeepAPI;
using Chronokeep.Test.Network;
using Chronokeep.UI.MainPages;
using System.Net;
using System.Text.Json;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// Bibs changed here after someone was uploaded. The website keeps the bib it already has when they're uploaded again.
    /// </summary>
    public class WebsiteBibTests : SavingTestBase
    {
        private readonly FakeApiServer server = new();
        private readonly List<ApiPerson> website = [];
        private bool canCheck = true;

        public WebsiteBibTests() => server.Responder = r => Respond(r.Path, r.Body);

        public override void Dispose()
        {
            server.Dispose();
            base.Dispose();
        }

        private (HttpStatusCode, string) Respond(string path, string body)
        {
            if (path == "participants/add")
            {
                List<ApiPerson> sent = JsonSerializer.Deserialize<List<ApiPerson>>(JsonDocument.Parse(body).RootElement.GetProperty("participants"))!;
                foreach (ApiPerson person in sent)
                {
                    if (website.Find(x => x.Identifier == person.Identifier) is ApiPerson known)
                    {
                        person.Bib = known.Bib;
                        website.Remove(known);
                    }
                    website.Add(person);
                }
                return (HttpStatusCode.OK, $$"""{"count":{{sent.Count}}}""");
            }
            if (path != "participants") return (HttpStatusCode.OK, """{"count":0}""");
            return canCheck
                ? (HttpStatusCode.OK, $$"""{"participants":{{JsonSerializer.Serialize(website)}}}""")
                : (HttpStatusCode.InternalServerError, """{"message":"down"}""");
        }

        private async Task<ParticipantsPage> Uploaded(params (string Name, string Bib)[] people)
        {
            Seed();
            Ev.ApiId = Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "token", ""));
            Ev.ApiEventId = "race,2026";
            Db.UpdateEvent(Ev);
            foreach ((string name, string bib) in people)
            {
                AddParticipant(Ev.Identifier, Dist, bib, first: name);
            }
            ParticipantsPage page = new(MainWindow, Db);
            Host(page);
            await page.UploadParticipants();
            return page;
        }

        // Changes someone the way the participant window does.
        private void Edit(string name, Action<Participant> change)
        {
            Participant person = Db.GetParticipants(Ev.Identifier).Single(x => x.FirstName == name && !x.EventSpecific.IsRemoved).Clone();
            change(person);
            person.EventSpecific.Version++;
            Db.UpdateParticipant(person);
        }

        private string People() => string.Join(", ", SavedDb.GetParticipants(Ev.Identifier).OrderBy(x => x.FirstName).ThenBy(x => x.Bib)
            .Select(x => $"{x.FirstName} {x.Bib}{(x.EventSpecific.IsRemoved ? $" {x.RemovedReason}" : "")}"));

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task A_bib_changed_here_stays_after_uploading_and_downloading(bool canCheckBibs)
        {
            ParticipantsPage page = await Uploaded(("Ann", "301"), ("Bob", "302"));
            Edit("Ann", x => x.EventSpecific.Bib = "399");

            canCheck = canCheckBibs;
            await page.UploadParticipants();
            canCheck = true;
            await page.DownloadParticipants();

            Assert.Equal("Ann 301 Bib Changed, Ann 399, Bob 302", People());
            // The old bib is only added once, and isn't uploaded.
            await page.UploadParticipants();
            await page.DownloadParticipants();
            Assert.Equal("Ann 301 Bib Changed, Ann 399, Bob 302", People());
            Assert.Equal(2, website.Count);
        }

        [AvaloniaFact]
        public async Task Swapped_bibs_stay_swapped_without_adding_anyone()
        {
            ParticipantsPage page = await Uploaded(("Ann", "301"), ("Bob", "302"));
            Edit("Ann", x => x.EventSpecific.Bib = "302");
            Edit("Bob", x => x.EventSpecific.Bib = "301");

            await page.UploadParticipants();
            await page.DownloadParticipants();

            Assert.Equal("Ann 302, Bob 301", People());
        }

        [AvaloniaFact]
        public async Task A_bib_given_on_the_website_is_still_downloaded()
        {
            ParticipantsPage page = await Uploaded(("Ann", ""), ("Bob", "302"));
            // An edit that has nothing to do with bibs.
            Edit("Ann", _ => { });
            website.Single(x => x.First == "Ann").Bib = "350";
            Edit("Bob", _ => { });

            await page.UploadParticipants();
            website.Single(x => x.First == "Bob").Bib = "360";
            await page.DownloadParticipants();

            Assert.Contains("Ann 350", People());
            Assert.Contains("Bob 360", People());
            Assert.DoesNotContain("Bib Changed", People());
        }

        [AvaloniaFact]
        public async Task The_website_is_only_checked_when_someone_was_edited()
        {
            ParticipantsPage page = await Uploaded(("Ann", "301"));

            await page.UploadParticipants();

            Assert.DoesNotContain(server.Requests, r => r.Path == "participants");
        }

        private static void Set(object of, string name, object value) => of.GetType().GetProperty(name)!.SetValue(of, value);

        // Someone who registered on the website, which has them by its own id.
        private async Task<ParticipantsPage> Registered(string birthdate = "2/1/1990")
        {
            ParticipantsPage page = await Uploaded(("Ann", "301"));
            website.Add(new() { Identifier = "newCara123", Bib = "303", First = "Cara", Last = "Cole", Birthdate = birthdate, Gender = "Woman", Distance = Dist.Name });
            await page.DownloadParticipants();
            Edit("Cara", x => Set(x.EventSpecific, "Comments", "Allergic to bees"));
            return page;
        }

        private async Task Rounds(ParticipantsPage page, bool upload)
        {
            for (int i = 0; i < 3; i++)
            {
                if (upload) await page.UploadParticipants();
                await page.DownloadParticipants();
            }
        }

        [AvaloniaTheory]
        [InlineData("2/1/1990", true)]
        [InlineData("2/1/1990", false)]
        [InlineData("", true)]
        public async Task Someone_registered_on_the_website_isnt_added_again(string birthdate, bool upload)
        {
            ParticipantsPage page = await Registered(birthdate);

            await Rounds(page, upload);

            Assert.Equal("Ann 301, Cara 303", People());
            Assert.Equal("Allergic to bees", SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Cara").EventSpecific.Comments);
            Assert.Equal(upload ? 2 : 1, website.Count(x => x.First == "Cara"));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Someone_registered_on_the_website_isnt_added_again_with_a_corrected_name(bool upload)
        {
            ParticipantsPage page = await Registered();
            Edit("Cara", x => Set(x, "FirstName", "Kara"));

            await Rounds(page, upload);

            Assert.Equal("Ann 301, Kara 303", People());
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Someone_registered_on_the_website_isnt_added_again_in_another_distance(bool upload)
        {
            ParticipantsPage page = await Registered();
            Distance other = AddDistance(Ev.Identifier, "Other");
            Edit("Cara", x =>
            {
                x.EventSpecific.DistanceIdentifier = other.Identifier;
                x.EventSpecific.DistanceName = other.Name;
            });

            await Rounds(page, upload);

            Assert.Equal("Ann 301, Cara 303", People());
            Assert.Equal("Other", SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Cara").Distance);
        }

        [AvaloniaFact]
        public async Task A_changed_bib_of_someone_registered_on_the_website_only_adds_the_old_one()
        {
            ParticipantsPage page = await Registered();
            Edit("Cara", x => x.EventSpecific.Bib = "399");

            await Rounds(page, true);

            Assert.Equal("Ann 301, Cara 303 Bib Changed, Cara 399", People());
        }

        [AvaloniaFact]
        public async Task A_check_in_on_the_other_entry_still_counts()
        {
            ParticipantsPage page = await Registered();
            await page.UploadParticipants();
            website.Single(x => x.Identifier == "newCara123").CheckedIn = true;

            await page.DownloadParticipants();

            Assert.True(SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Cara").IsCheckedIn);
        }

        [AvaloniaTheory]
        [InlineData("304", "Dana", "Cole", "5/5/1960")]
        [InlineData("303", "Dana", "Dale", "2/1/1990")]
        public async Task Someone_else_on_the_website_is_still_added(string bib, string first, string last, string birthdate)
        {
            ParticipantsPage page = await Registered();
            website.Add(new() { Identifier = "newDana456", Bib = bib, First = first, Last = last, Birthdate = birthdate, Gender = "Woman", Distance = Dist.Name });

            await Rounds(page, true);

            Assert.Equal($"Ann 301, Cara 303, Dana {bib}", People());
        }

        [AvaloniaFact]
        public async Task Two_people_with_one_name_and_no_birthdates_are_both_kept_once()
        {
            ParticipantsPage page = await Registered("");
            website.Add(new() { Identifier = "newCara456", Bib = "304", First = "Cara", Last = "Cole", Birthdate = "", Gender = "Woman", Distance = Dist.Name });

            await Rounds(page, true);

            Assert.Equal("Ann 301, Cara 303, Cara 304", People());
        }
    }
}
