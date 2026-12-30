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
        private int uploadsLeft = int.MaxValue;

        public WebsiteBibTests() => server.Responder = r => Respond(r.Path, r.Body);

        public override void Dispose()
        {
            server.Dispose();
            base.Dispose();
        }

        private (HttpStatusCode, string) Respond(string path, string body)
        {
            if (path == "participants/add" && uploadsLeft-- < 1) return (HttpStatusCode.InternalServerError, """{"message":"down"}""");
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

        // Whether the website has someone, and whether they were edited here since.
        private (bool OnWebsite, bool Edited) State(string name)
        {
            EventSpecific saved = SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == name && !x.EventSpecific.IsRemoved).EventSpecific;
            return (saved.IsOnWebsite, saved.WasEdited);
        }

        [AvaloniaFact]
        public async Task Everyone_uploaded_is_marked_until_theyre_deleted()
        {
            ParticipantsPage page = await Uploaded(("Ann", "301"), ("Bob", "302"));
            Edit("Bob", _ => { });
            AddParticipant(Ev.Identifier, Dist, "303", first: "Cat");
            Assert.Equal([(true, false), (true, true), (false, false)], new[] { "Ann", "Bob", "Cat" }.Select(State));

            // Uploading again only changes what's new.
            int version = SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Ann").EventSpecific.Version;
            await page.UploadParticipants();
            Assert.Equal([(true, false), (true, false), (true, false)], new[] { "Ann", "Bob", "Cat" }.Select(State));
            Assert.Equal(version, SavedDb.GetParticipants(Ev.Identifier).Single(x => x.FirstName == "Ann").EventSpecific.Version);

            Edit("Bob", _ => { });
            await page.DeleteUploaded();
            Assert.Equal([(false, false), (false, true), (false, false)], new[] { "Ann", "Bob", "Cat" }.Select(State));
        }

        [AvaloniaFact]
        public async Task People_stay_marked_when_the_website_cant_delete_them()
        {
            ParticipantsPage page = await Uploaded(("Ann", "301"));
            server.Responder = _ => (HttpStatusCode.InternalServerError, """{"message":"down"}""");

            await page.DeleteUploaded();

            Assert.Equal((true, false), State("Ann"));
        }

        [AvaloniaFact]
        public async Task Someone_edited_during_their_first_upload_still_counts_as_edited()
        {
            uploadsLeft = 0;
            ParticipantsPage page = await Uploaded(("Ann", "301"));
            Assert.Equal((false, false), State("Ann"));
            uploadsLeft = 1;
            TaskCompletionSource edited = new();
            server.Responder = r =>
            {
                if (r.Path == "participants/add") edited.Task.Wait(5000);
                return Respond(r.Path, r.Body);
            };

            Task upload = page.UploadParticipants();
            Edit("Ann", _ => { });
            edited.SetResult();
            await upload;

            Assert.Equal((true, true), State("Ann"));
        }

        [AvaloniaFact]
        public async Task Only_people_sent_are_marked_when_an_upload_stops_partway()
        {
            int batch = Constants.Timing.API_LOOP_COUNT;
            uploadsLeft = 0;
            ParticipantsPage page = await Uploaded([.. Enumerable.Range(1, batch + 2).Select(x => ($"P{x}", $"{x}"))]);
            Assert.DoesNotContain(SavedDb.GetParticipants(Ev.Identifier), x => x.EventSpecific.IsOnWebsite);

            uploadsLeft = 1;
            await page.UploadParticipants();

            List<Participant> saved = SavedDb.GetParticipants(Ev.Identifier);
            Assert.Equal(batch, saved.Count(x => x.EventSpecific.IsOnWebsite));
            Assert.All(saved, x => Assert.Equal(website.Exists(y => y.First == x.FirstName), x.EventSpecific.IsOnWebsite));
            Assert.DoesNotContain(saved, x => x.EventSpecific.WasEdited);
        }

        [AvaloniaFact]
        public async Task Someone_whose_old_bib_the_website_kept_is_marked_and_still_edited()
        {
            // Uploaded before this was recorded.
            ParticipantsPage page = await Uploaded(("Ann", "301"));
            Participant ann = Db.GetParticipants(Ev.Identifier).Single();
            ann.EventSpecific.MarkNotOnWebsite();
            Db.UpdateParticipant(ann);
            Edit("Ann", x => x.EventSpecific.Bib = "399");

            await page.UploadParticipants();

            Assert.Equal((true, true), State("Ann"));
        }

        [AvaloniaFact]
        public async Task People_found_on_the_website_are_marked_when_downloading()
        {
            uploadsLeft = 0;
            ParticipantsPage page = await Uploaded(("Ann", "301"), ("Bob", "302"), ("Dee", "304"));
            Edit("Bob", x => x.EventSpecific.Status = Constants.Timing.EVENTSPECIFIC_UNKNOWN);
            foreach ((string name, string bib) in new[] { ("Ann", "301"), ("Bob", "302"), ("Cat", "303") })
            {
                string birthdate = Db.GetParticipants(Ev.Identifier).Find(x => x.FirstName == name)?.Birthdate ?? "2/1/1990";
                string last = Db.GetParticipants(Ev.Identifier).Find(x => x.FirstName == name)?.LastName ?? "Cole";
                website.Add(new() { Identifier = $"new{name}", Bib = bib, First = name, Last = last, Birthdate = birthdate, Gender = "Woman", Distance = Dist.Name });
            }

            await page.DownloadParticipants();

            Assert.Equal([(true, false), (true, true), (true, false), (false, false)], new[] { "Ann", "Bob", "Cat", "Dee" }.Select(State));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Linking_to_another_website_event_clears_the_marks(bool same)
        {
            await Uploaded(("Ann", "301"), ("Bob", "302"));
            Edit("Bob", _ => { });
            Event linked = Db.GetCurrentEvent()!;
            Chronokeep.Timing.Rescore.Unlinking(linked);
            if (!same) linked.ApiEventId = "race,2027";

            Chronokeep.Timing.Rescore.Linked(linked, Db);

            Assert.Equal([(same, false), (same, true)], new[] { "Ann", "Bob" }.Select(State));
        }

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
