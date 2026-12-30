using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.Objects;
using Chronokeep.Test.Network;
using Chronokeep.Timing;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System.Net;
using TC = Chronokeep.Constants.Timing;

namespace Chronokeep.Test.UI
{
    /// <summary>Turning off uploads for a distance that has results on the website.</summary>
    public class UploadsOffTests : SavingTestBase
    {
        private readonly FakeApiServer server = new() { Responder = _ => (HttpStatusCode.OK, """{"count":1}""") };
        private Distance other = null!;

        public override void Dispose()
        {
            Rescore.WebsiteCleared(Ev.Identifier);
            server.Dispose();
            base.Dispose();
        }

        // Two distances with a result each, both on the website.
        private void SeedUploaded(bool uploadSpecific = true, bool linked = true, bool uploaded = true)
        {
            AllowDialogs();
            Seed(e => e.UploadSpecific = uploadSpecific);
            Rescore.WebsiteCleared(Ev.Identifier);
            other = AddDistance(Ev.Identifier, "Other");
            foreach (Distance distance in new[] { Dist, other })
            {
                distance.Upload = true;
                Db.UpdateDistance(distance);
            }
            if (linked)
            {
                Ev.ApiId = Db.AddApi(new ApiObject(0, Constants.ApiConstants.CHRONOKEEP_RESULTS_SELF, server.Url, "Local", "token", ""));
                Ev.ApiEventId = "race,2026";
                Db.UpdateEvent(Ev);
            }
            AddResult(AddParticipant(Ev.Identifier, Dist, "1"), 1, 1000);
            AddResult(AddParticipant(Ev.Identifier, other, "2", first: "Second"), 1, 2000);
            if (!uploaded) return;
            List<TimeResult> results = Db.GetTimingResults(Ev.Identifier);
            results.ForEach(r => r.Uploaded = TC.TIMERESULT_UPLOADED_TRUE);
            Db.SetUploadedTimingResults(results);
        }

        private DistancesPage OpenDistances()
        {
            DistancesPage page = new(MainWindow, Db);
            Host(page);
            return page;
        }

        private static DistancePart Row(DistancesPage page, Distance distance) =>
            Items<DistancePart>(page, "DistancesBox").Single(x => x.GetDistance().Identifier == distance.Identifier);

        private static void TurnOff(DistancesPage page, Distance distance) => Find<ToggleSwitch>(Row(page, distance), "Upload").IsChecked = false;

        private bool Uploads(Distance distance) => SavedDb.GetDistances(Ev.Identifier).Single(x => x.Identifier == distance.Identifier).Upload;

        private List<string> NotUploaded() => [.. SavedDb.GetNonUploadedResults(Ev.Identifier).Select(x => x.DistanceName)];

        [AvaloniaTheory]
        [InlineData("update", true)]
        [InlineData("update", false)]
        [InlineData("keys", true)]
        [InlineData("add", true)]
        [InlineData("leave", true)]
        [InlineData("leave", false)]
        public async Task Saving_asks_and_only_removes_them_when_told_to(string action, bool remove)
        {
            SeedUploaded();
            DistancesPage page = OpenDistances();
            TurnOff(page, Dist);
            bool left = false;

            switch (action)
            {
                case "update": Click(Find<Button>(page, "UpdateBtn")); break;
                case "keys": page.KeyboardCtrlS(); break;
                case "add": page.KeyboardCtrlA(); break;
                case "leave":
                    Assert.False(page.ReadyToLeave(() =>
                    {
                        left = true;
                        page.Closing();
                    }));
                    break;
            }
            Pump();
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.StartsWith($"Results for {Dist.Name} have already been uploaded.", DialogText(box));
            Assert.True(Uploads(Dist));
            Assert.False(left);
            Answer(box, remove);

            Assert.False(Uploads(Dist));
            Assert.True(Uploads(other));
            Assert.Equal("leave" == action, left);
            if (remove)
            {
                await WaitUntil(() => NotUploaded().Count > 0, because: "the results to be removed");
                Assert.Equal([Dist.Name], NotUploaded());
                FakeApiServer.Request request = server.Single();
                Assert.Equal(("DELETE", "results/delete"), (request.Method, request.Path));
                Assert.Contains($"\"{Dist.Name}\"", request.Body);
            }
            else
            {
                await Settle();
                Assert.Empty(server.Requests);
                Assert.Empty(NotUploaded());
            }
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaTheory]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        public void Nothing_is_asked_when_there_is_nothing_to_remove(bool linked, bool uploaded, bool turnOff)
        {
            SeedUploaded(linked: linked, uploaded: uploaded);
            DistancesPage page = OpenDistances();
            if (turnOff) TurnOff(page, Dist);

            Assert.True(page.ReadyToLeave(() => { }));
            Click(Find<Button>(page, "UpdateBtn"));

            Assert.Empty(OpenDialogs());
            Assert.Equal(!turnOff, Uploads(Dist));
        }

        [AvaloniaFact]
        public async Task Results_that_cant_be_removed_keep_uploading()
        {
            SeedUploaded();
            server.Responder = r => r.Body.Contains($"\"{other.Name}\"") ? (HttpStatusCode.OK, """{"count":1}""") : (HttpStatusCode.InternalServerError, """{"message":"down"}""");
            DistancesPage page = OpenDistances();
            TurnOff(page, Dist);
            TurnOff(page, other);

            Click(Find<Button>(page, "UpdateBtn"));
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.Contains($"{Dist.Name}, {other.Name}", DialogText(box));
            Answer(box, true);
            DialogBox problem = await WaitForDialog("couldn't be removed");

            Assert.Contains(Dist.Name, DialogText(problem));
            Assert.DoesNotContain(other.Name, DialogText(problem));
            Assert.Equal((true, false), (Uploads(Dist), Uploads(other)));
            Assert.Equal((true, false), (Row(page, Dist).UploadShown, Row(page, other).UploadShown));
            Assert.Equal([other.Name], NotUploaded());
        }

        [AvaloniaFact]
        public async Task Renaming_it_too_asks_one_at_a_time_and_removes_the_old_name()
        {
            SeedUploaded();
            MainWindow.RegistrationRunning = true;
            string oldName = Dist.Name;
            DistancesPage page = OpenDistances();
            TurnOff(page, Dist);
            Find<TextBox>(Row(page, Dist), "DistanceName").Text = "5 Mile";

            Click(Find<Button>(page, "UpdateBtn"));
            DialogBox rename = Assert.Single(OpenDialogs());
            Assert.Contains("You're renaming", DialogText(rename));
            Answer(rename, true);
            DialogBox remove = Assert.Single(OpenDialogs());
            Assert.StartsWith("Results for", DialogText(remove));
            Answer(remove, true);
            await WaitUntil(() => server.Requests.Count > 0, because: "the results to be removed");

            Assert.Contains($"\"{oldName}\"", server.Single().Body);
            Assert.Equal("5 Mile", SavedDb.GetDistances(Ev.Identifier).Single(x => x.Identifier == Dist.Identifier).Name);
            Assert.False(Uploads(Dist));
        }

        // Removes a distance with a person in it, up to the question about its results.
        private DialogBox RemoveUploaded(DistancesPage page)
        {
            page.RemoveDistance(Row(page, Dist).GetDistance());
            Pump();
            Answer(Assert.Single(OpenDialogs()), true);
            Pump();
            return Assert.Single(OpenDialogs());
        }

        private async Task ClearOutOfDate()
        {
            Rescore.CheckSent(Ev, Db);
            await Rescore.ClearOutOfDate(Ev, Db.GetApi(Ev.ApiId)!, ["race", "2026"], Db);
        }

        [AvaloniaTheory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public async Task Removing_a_distance_asks_and_leaves_the_rest_of_the_website_alone(bool uploadSpecific, bool remove)
        {
            SeedUploaded(uploadSpecific);
            // Everything uploaded since Chronokeep was opened is kept track of.
            Rescore.Remember(Ev.Identifier, Db.GetTimingResults(Ev.Identifier));
            DistancesPage page = OpenDistances();

            DialogBox box = RemoveUploaded(page);
            Assert.StartsWith($"Results for {Dist.Name} have already been uploaded.", DialogText(box));
            Assert.Equal(2, SavedDb.GetDistances(Ev.Identifier).Count);
            Answer(box, remove);
            Pump();
            Assert.Equal(other.Name, Assert.Single(SavedDb.GetDistances(Ev.Identifier)).Name);
            if (remove) await WaitUntil(() => server.Requests.Count > 0, because: "the results to be removed");
            else await Settle();
            await ClearOutOfDate();

            if (remove) Assert.Contains($"\"{Dist.Name}\"", server.Single().Body);
            else Assert.Empty(server.Requests);
            Assert.Empty(NotUploaded());
            Assert.Empty(OpenDialogs());
        }

        [AvaloniaFact]
        public async Task A_removed_distances_results_are_tried_again_at_the_next_upload()
        {
            SeedUploaded();
            server.Responder = _ => (HttpStatusCode.InternalServerError, """{"message":"down"}""");

            Answer(RemoveUploaded(OpenDistances()), true);
            DialogBox problem = await WaitForDialog("couldn't be removed");
            Assert.Contains(Dist.Name, DialogText(problem));
            server.Responder = _ => (HttpStatusCode.OK, """{"count":1}""");
            int before = server.Requests.Count;
            await ClearOutOfDate();

            Assert.Contains(server.Requests.Skip(before), x => x.Body.Contains($"\"{Dist.Name}\""));
        }

        [AvaloniaTheory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void Removing_a_distance_that_isnt_on_the_website_doesnt_ask_about_it(bool linked, bool uploaded)
        {
            SeedUploaded(linked: linked, uploaded: uploaded);
            DistancesPage page = OpenDistances();

            page.RemoveDistance(Row(page, Dist).GetDistance());
            Pump();
            Answer(Assert.Single(OpenDialogs()), true);
            Pump();

            Assert.Empty(OpenDialogs());
            Assert.Single(SavedDb.GetDistances(Ev.Identifier));
        }

        [AvaloniaFact]
        public void Copying_from_a_distance_that_isnt_uploaded_asks()
        {
            SeedUploaded();
            other.Upload = false;
            Db.UpdateDistance(other);
            DistancesPage page = OpenDistances();
            ComboBox copy = Find<ComboBox>(Row(page, Dist), "CopyFromBox");

            copy.SelectedItem = copy.Items.OfType<ComboBoxItem>().Single(x => (string)x.Tag! == other.Identifier.ToString());
            Pump();
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.StartsWith($"Results for {Dist.Name} have", DialogText(box));
            Answer(box, false);

            Assert.False(Uploads(Dist));
        }

        [AvaloniaFact]
        public async Task Results_waiting_to_be_scored_again_are_still_asked_about()
        {
            SeedUploaded();
            Db.ResetTimingResultsEvent(Ev.Identifier);
            DistancesPage page = OpenDistances();
            TurnOff(page, Dist);

            Click(Find<Button>(page, "UpdateBtn"));
            Answer(Assert.Single(OpenDialogs()), true);
            await WaitUntil(() => !Rescore.UploadedDistances(Ev, Db).Contains(Dist.Name), because: "the results to be removed");

            Assert.Equal([other.Name], Rescore.UploadedDistances(Ev, Db));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Picking_which_distances_upload_on_the_dashboard_asks_about_the_rest(bool remove)
        {
            SeedUploaded(uploadSpecific: false);
            Dist.Upload = false;
            Db.UpdateDistance(Dist);
            DashboardPage page = new(MainWindow, Db);
            Host(page);

            Click(Find<Button>(page, "EditButton"));
            Find<ToggleSwitch>(page, "UploadSpecificDistanceResults").IsChecked = true;
            Click(Find<Button>(page, "EditButton"));
            DialogBox box = Assert.Single(OpenDialogs());
            Assert.StartsWith($"Results for {Dist.Name} have", DialogText(box));
            Answer(box, remove);

            Assert.True(SavedDb.GetEvent(Ev.Identifier)!.UploadSpecific);
            if (remove)
            {
                await WaitUntil(() => NotUploaded().Count > 0, because: "the results to be removed");
                Assert.Equal([Dist.Name], NotUploaded());
                Assert.Contains($"\"{Dist.Name}\"", server.Single().Body);
            }
            else
            {
                await Settle();
                Assert.Empty(server.Requests);
            }
            // Saving again doesn't ask again.
            Click(Find<Button>(page, "EditButton"));
            Click(Find<Button>(page, "EditButton"));
            Assert.Empty(OpenDialogs());
        }
    }
}
