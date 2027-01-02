/*
Chronokeep Desktop - Race Scoring Software
Copyright (C) 2026 James Sentinella

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using Avalonia.Controls;
using Avalonia.Interactivity;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.IO;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.Participants;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static Chronokeep.UI.Import.ImportFilePage2Alt;

namespace Chronokeep.UI.Import;

public partial class ImportFileWindow : ChronokeepWindow
{
    private readonly IDataImporter importer;
    private readonly IMainWindow? window;
    private readonly IdbInterface database;
    private readonly bool init = true;
    internal static readonly string[] HUMAN_FIELDS = [
        "",
        "Age",
        "Anonymous",
        "Apparel",
        "Bib",
        "Birthday",
        "City",
        "Comments",
        "Country",
        "Distance",
        "Division",
        "Email",
        "Emergency Contact Name",
        "Emergency Contact Phone",
        "First Name",
        "Gender",
        "Last Name",
        "Mobile",
        "Other",
        "Owes",
        "Parent",
        "Phone",
        "Registration Date",
        "State",
        "Street",
        "Street 2",
        "Zip"
    ];

    private const int AGE = 1;
    private const int ANONYMOUS = 2;
    private const int APPAREL_ITEM = 3;
    private const int BIB = 4;
    private const int BIRTHDAY = 5;
    private const int CITY = 6;
    private const int COMMENTS = 7;
    private const int COUNTRY = 8;
    private const int DISTANCE = 9;
    private const int DIVISION = 10;
    private const int EMAIL = 11;
    private const int EMERGENCY_NAME = 12;
    private const int EMERGENCY_PHONE = 13;
    internal const int FIRST = 14;
    private const int GENDER = 15;
    internal const int LAST = 16;
    private const int MOBILE = 17;
    private const int OTHER = 18;
    private const int OWES = 19;
    private const int PARENT = 20;
    private const int PHONE = 21;
    private const int REGISTRATION_DATE = 22;
    private const int STATE = 23;
    private const int STREET = 24;
    private const int STREET2 = 25;
    private const int ZIP = 26;
    
    private UserControl? page;
    private int[] keys = [];

    // How many people are listed when their ages aren't imported.
    private const int INVALID_SHOWN = 10;

    private bool noDistance;

    private readonly Event? theEvent;

    /**
     * VERIFICATION VARIABLES
     */
    private List<Participant> existingParticipants = [];
    private List<Participant> importParticipants = [];
    private readonly List<Participant> updatedParticipants = [];

    private ImportFileWindow(IMainWindow? window, IDataImporter importer, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.importer = importer;
        this.window = window;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        SheetsBox.IsVisible = false;
        if (importer.Data!.Type == ImportData.FileType.EXCEL)
        {
            SheetsBox.ItemsSource = ((ExcelImporter)importer).SheetNames;
            SheetsBox.SelectedIndex = 0;
            init = false;
            SheetsBox.IsVisible = true;
        }
        page = new ImportFilePage1(importer);
        Frame.Content = page;
        if (!App.IsWindows)
        {
            MainGrid.RowDefinitions =
            [
                new RowDefinition(new GridLength(10)),
                new RowDefinition(new GridLength(1, GridUnitType.Auto)),
                new RowDefinition(new GridLength(1, GridUnitType.Star))
            ];
        }
    }

    public static ImportFileWindow NewWindow(IMainWindow window, IDataImporter importer, IdbInterface database)
    {
        return new ImportFileWindow(window, importer, database);
    }

    private void StartImport(HeaderPart[] headerListBoxItems)
    {
        importer.FetchData();
        keys = new int[HUMAN_FIELDS.Length + 1];
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = 0;
        }
        foreach (HeaderPart item in headerListBoxItems)
        {
            Log.D("ImportFileWindow", $"Header is {item.HeaderLabel.Text}");
            if (item.HeaderBox.SelectedIndex != 0)
            {
                keys[item.HeaderBox.SelectedIndex] = item.Index;
            }
        }
        ImportData data = importer.Data!;
        string[] distancesFromFile = data.GetDistanceNames(keys[DISTANCE]);
        if (distancesFromFile.Length <= 0)
        {
            noDistance = true;
            distancesFromFile =
            [
                "",
                ];
        }
        Event? currentEvent = database.GetCurrentEvent();
        if (currentEvent == null || currentEvent.Identifier < 0)
        {
            Log.E("IO.ImportFileWindow", "No event selected.");
            Close();
            return;
        }
        List<Distance> distancesFromDatabase = database.GetDistances(currentEvent.Identifier);
        page = new ImportFilePage2Alt(distancesFromFile, distancesFromDatabase, noDistance);
        Frame.Content = page;
        SheetsBox.IsVisible = false;
        Done.IsEnabled = true;
        Cancel.IsEnabled = true;
    }

    private async void ImportWork(List<ImportDistance> fileDistances)
    {
        try
        {
            // Make sure Age Groups are set properly.
            Dictionary<(int, int), AgeGroup> ageGroups = [];
            Dictionary<int, AgeGroup> lastAgeGroup = [];
            foreach (AgeGroup g in database.GetAgeGroups(theEvent!.Identifier))
            {
                for (int i = g.StartAge; i <= g.EndAge; i++)
                {
                    ageGroups[(g.DistanceId, i)] = g;
                }
                if (lastAgeGroup.TryGetValue(g.DistanceId, out AgeGroup? group) &&
                    group.StartAge >= g.StartAge) continue;
                group = g;
                lastAgeGroup[g.DistanceId] = group;
            }

            List<string> invalidAges = [];
            await Task.Run(() =>
            {
                ImportData data = importer.Data!;
                int thisYear = EventDates.Parse(theEvent.Date).Year;
                Dictionary<string, Distance> divHashName = [];
                Dictionary<int, Distance> divHashId = [];
                List<Distance> distances = database.GetDistances(theEvent.Identifier);
                foreach (Distance d in distances)
                {
                    divHashName[d.Name.Trim().ToLower()] = d;
                    divHashId[d.Identifier] = d;
                }
                bool backYardUltra = Constants.Timing.EVENT_TYPE_BACKYARD_ULTRA == theEvent.EventType;
                Distance? backyardDistance = null;
                // Ensure we don't add more distances for backyard ultra events.
                if (!backYardUltra)
                {
                    bool newDistances = false;
                    foreach (ImportDistance id in fileDistances)
                    {
                        string nameFromFile = id.NameFromFile.Trim().ToLower();
                        if (id.DistanceId == -1)
                        {
                            // A file without a distance column puts everyone in the first distance on "Auto";
                            // don't create an unused "Default Distance" for it.
                            if (noDistance && distances.Count > 0) continue;
                            if (divHashName.TryGetValue(nameFromFile, out Distance? dist)) continue;
                            dist = new Distance(id.NameFromFile.Trim(), theEvent.Identifier) { ScoringType = theEvent.ScoringType(null) };
                            database.AddDistance(dist);
                            dist.Identifier = database.GetDistanceId(dist);
                            divHashName[nameFromFile] = dist;
                            newDistances = true;
                        }
                        else
                        {
                            if (divHashId.TryGetValue(id.DistanceId, out Distance? theDistance))
                            {
                                divHashName[nameFromFile] = theDistance;
                            }
                            else
                            {
                                Log.E("IO.ImportFileWindow", "Distance doesn't exist in the database...");
                            }
                        }
                    }
                    if (newDistances)
                    {
                        window?.UpdateRegistrationDistances();
                    }
                }
                else
                {
                    if (distances.Count > 0)
                    {
                        backyardDistance = distances[0];
                    }
                    else
                    {
                        backyardDistance = new Distance("Backyard", theEvent.Identifier) { ScoringType = theEvent.ScoringType(null) };
                        database.AddDistance(backyardDistance);
                        backyardDistance.Identifier = database.GetDistanceId(backyardDistance);
                        window?.UpdateRegistrationDistances();
                    }
                }
                int numEntries = data.Data.Count;
                importParticipants = [];
                updatedParticipants.Clear();
                // new distances might have been added
                distances = database.GetDistances(theEvent.Identifier);
                // Rows without a distance go to the distance chosen for the file (only offered when the file
                // has no distance column), or the first distance.
                Distance defaultDistance = distances[0];
                if (noDistance && fileDistances.Count > 0
                    && divHashName.TryGetValue(fileDistances[0].NameFromFile.Trim().ToLower(), out Distance? chosen))
                {
                    defaultDistance = chosen;
                }
                for (int counter = 0; counter < numEntries; counter++)
                {
                    Distance thisDiv = defaultDistance;
                    if (data.Data[counter][keys[DISTANCE]].Trim().Length > 0)
                    {
                        string distName = data.Data[counter][keys[DISTANCE]].Trim().ToLower();
                        // Always set distance to our backyard distance if we're importing for a backyard ultra event, otherwise figure out the proper distance.
                        thisDiv = backYardUltra ? backyardDistance! : divHashName[distName];
                    }
                    string birthday = "";
                    int age;
                    if (keys[BIRTHDAY] != 0)
                    {
                        birthday = data.Data[counter][keys[BIRTHDAY]] ?? ""; // birthday
                    }
                    // Anyone without a birthday, or with something that isn't one, can still have an age.
                    string ageText = data.Data[counter][keys[AGE]].Trim();
                    if (!Birthdates.TryParse(birthday, out _) && ageText.Length > 0)
                    {
                        if (int.TryParse(ageText, out age) && age is >= 1 and <= ModifyParticipantWindow.MAX_AGE)
                        {
                            birthday = Birthdates.JanuaryFirst(thisYear - age);
                        }
                        else
                        {
                            string name = $"{data.Data[counter][keys[FIRST]]} {data.Data[counter][keys[LAST]]}".Trim();
                            invalidAges.Add($"{name} - Age {ageText}");
                        }
                    }
                    Participant output = new(
                        data.Data[counter][keys[FIRST]] ?? "", // First Name
                        data.Data[counter][keys[LAST]] ?? "", // Last Name
                        data.Data[counter][keys[STREET]] ?? "", // Street
                        data.Data[counter][keys[CITY]] ?? "", // City
                        data.Data[counter][keys[STATE]] ?? ""   , // State
                        data.Data[counter][keys[ZIP]] ?? "", // Zip
                        birthday, // Birthday
                        new EventSpecific(
                            theEvent.Identifier,
                            thisDiv.Identifier,
                            thisDiv.Name,
                            data.Data[counter][keys[BIB]] ?? "", // Bib number
                            0,                            // checked in
                            data.Data[counter][keys[COMMENTS]] ?? "", // comments
                            data.Data[counter][keys[OWES]] ?? "", // owes
                            data.Data[counter][keys[OTHER]] ?? "", // other
                            (data.Data[counter][keys[ANONYMOUS]] ?? "").Length > 0, // Set Anonymous if anything is in the field
                            data.Data[counter][keys[APPAREL_ITEM]] ?? "",
                            data.Data[counter][keys[DIVISION]] ?? ""
                        )
                        {
                            RegistrationDate = EventDates.FromFile(data.Data[counter][keys[REGISTRATION_DATE]]),
                        },
                        data.Data[counter][keys[EMAIL]] ?? "", // email
                        data.Data[counter][keys[PHONE]] ?? "", // phone
                        data.Data[counter][keys[MOBILE]] ?? "", // mobile
                        data.Data[counter][keys[PARENT]] ?? "", // parent
                        data.Data[counter][keys[COUNTRY]] ?? "", // country
                        data.Data[counter][keys[STREET2]] ?? "",  // street2
                        data.Data[counter][keys[GENDER]] ?? "",  // gender
                        data.Data[counter][keys[EMERGENCY_NAME]] ?? "", // Emergency Name
                        data.Data[counter][keys[EMERGENCY_PHONE]] ?? ""  // Emergency Phone
                    );
                    int agDivId = theEvent.CommonAgeGroups ? Constants.Timing.COMMON_AGEGROUPS_DISTANCEID : output.EventSpecific.DistanceIdentifier;
                    age = output.GetAge(theEvent.Date);
                    if (age < 0)
                    {
                        output.EventSpecific.AgeGroupId = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
                        output.EventSpecific.AgeGroupName = "";
                    }
                    else if (ageGroups.TryGetValue((agDivId, age), out AgeGroup? group))
                    {
                        output.EventSpecific.AgeGroupId = group.GroupId;
                        output.EventSpecific.AgeGroupName = group.PrettyName();
                    }
                    else if (AgeGroup.TooOldFor(lastAgeGroup.GetValueOrDefault(agDivId), age) is { } lGroup)
                    {
                        output.EventSpecific.AgeGroupId = lGroup.GroupId;
                        output.EventSpecific.AgeGroupName = lGroup.PrettyName();
                    }
                    else
                    {
                        output.EventSpecific.AgeGroupId = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
                        output.EventSpecific.AgeGroupName = "";
                    }
                    importParticipants.Add(output);
                }
                // Check import participants for multiples.
                existingParticipants = database.GetParticipants(theEvent.Identifier);
                HashSet<Participant> duplicates = [];
                // Details are tidied up when they're saved, such as an apartment going on its own line, so both sides are
                // compared that way.
                foreach (Participant p in importParticipants)
                {
                    p.FormatData(theEvent.UseMaleFemale);
                }
                List<(Participant Saved, Participant Tidied)> existing = [.. existingParticipants.Select(x => (x, x.Clone()))];
                foreach ((_, Participant tidied) in existing)
                {
                    tidied.FormatData(theEvent.UseMaleFemale);
                }
                for (int inner = 0; inner < importParticipants.Count; inner++)
                {
                    // Check against everyone currently in the database.
                    foreach ((Participant part, _) in existing.Where(x => importParticipants[inner].Is(x.Tidied)))
                    {
                        // check if its someone who's already in the database thus we don't need to add to multiples so
                        // we can remove them from the import
                        if ((importParticipants[inner].Bib == part.Bib || importParticipants[inner].Bib.Length < 1 && part.Bib.Length > 0)
                            && importParticipants[inner].Distance.Equals(part.Distance, StringComparison.OrdinalIgnoreCase))
                        {
                            // bib remains the same or isn't set in new import
                            duplicates.Add(importParticipants[inner]);
                        }
                        else if (importParticipants[inner].Bib.Length > 0 && part.Bib.Length < 1
                            && importParticipants[inner].Distance.Equals(part.Distance, StringComparison.OrdinalIgnoreCase))
                        {
                            // bib is an update, add to duplicates so we don't add it again,
                            // then give the existing participant the new bib. The imported row has no
                            // database ids, so saving it instead would update nothing.
                            duplicates.Add(importParticipants[inner]);
                            part.EventSpecific.Bib = importParticipants[inner].Bib;
                            part.EventSpecific.Version += 1;
                            updatedParticipants.Add(part);
                        }
                    }
                }
                // remove all duplicates from the import
                importParticipants.RemoveAll(duplicates.Contains);
                Participant.MarkChangedDetails(importParticipants, existingParticipants, theEvent.UseMaleFemale);
            });
            try
            {
                await Task.Run(() =>
                {
                    Log.D("ImportFileWindow", "Updating participants.");
                    foreach (Participant p in updatedParticipants)
                    {
                        p.Trim();
                        p.FormatData(theEvent.UseMaleFemale);
                    }
                    database.UpdateParticipants(updatedParticipants);
                    Log.D("ImportFileWindow", "Adding new participants.");
                    database.AddParticipants(importParticipants);
                });
                Log.D("ImportFileWindow", "All done with the import.");
                TimingWorker.Recalculate(database, theEvent.Identifier);
                window?.NetworkClearResults();
                window?.NotifyTimingWorker();
                Close();
                if (invalidAges.Count > 0)
                {
                    DialogBox.AsyncShow(InvalidAgeMessage(invalidAges));
                }
            }
            catch (Exception e)
            {
                Log.E("IO.ImportFileWindow", $"Error processing bib conflicts. ${e}");
                DialogBox.AsyncShow("Unable to save the participants in the file.");
                AllowImport();
            }
        }
        catch (Exception e)
        {
            Log.E("IO.ImportFileWindow", $"Error importing. ${e}");
            DialogBox.AsyncShow("Unable to import the file.");
            AllowImport();
        }
    }

    /// <summary>Says whose ages weren't imported.</summary>
    private static string InvalidAgeMessage(List<string> invalid)
    {
        StringBuilder output = new($"Ages have to be from 1 to {ModifyParticipantWindow.MAX_AGE}, so these people were imported without one:");
        foreach (string person in invalid.Take(INVALID_SHOWN))
        {
            output.Append($"\n{person}");
        }
        if (invalid.Count > INVALID_SHOWN)
        {
            output.Append($"\nand {invalid.Count - INVALID_SHOWN} more");
        }
        return output.ToString();
    }

    private void AllowImport()
    {
        Done.IsEnabled = true;
        Cancel.IsEnabled = true;
    }

    internal static int GetHeaderBoxIndex(string s)
    {
        Log.D("ImportFileWindow", $"Looking for a value for: {s}");
        if (s.Contains("First", StringComparison.OrdinalIgnoreCase))
        {
            return FIRST;
        }

        if (s.Contains("Last", StringComparison.OrdinalIgnoreCase))
        {
            return LAST;
        }

        if (s.Contains("Gender", StringComparison.OrdinalIgnoreCase)
            && !s.Contains("Race Group", StringComparison.OrdinalIgnoreCase))
        {
            return GENDER;
        }

        if (string.Equals(s, "Birthday", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Birthdate", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "DOB", StringComparison.OrdinalIgnoreCase)
            || (s.Contains("Date", StringComparison.OrdinalIgnoreCase) && s.Contains("Birth", StringComparison.OrdinalIgnoreCase)))
        {
            return BIRTHDAY;
        }

        if (string.Equals(s, "Street", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Address", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Street Address", StringComparison.OrdinalIgnoreCase))
        {
            return STREET;
        }

        if (string.Equals(s, "Street 2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Address 2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Apartment", StringComparison.OrdinalIgnoreCase))
        {
            return STREET2;
        }

        if (string.Equals(s, "City", StringComparison.OrdinalIgnoreCase))
        {
            return CITY;
        }

        if ((s.Contains("State", StringComparison.OrdinalIgnoreCase)
             || s.Contains("Province", StringComparison.OrdinalIgnoreCase))
            && !s.Contains("Statement", StringComparison.OrdinalIgnoreCase))
        {
            return STATE;
        }

        if (s.Contains("Zip", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Postal Code", StringComparison.OrdinalIgnoreCase))
        {
            return ZIP;
        }

        if (string.Equals(s, "Country", StringComparison.OrdinalIgnoreCase))
        {
            return COUNTRY;
        }

        if (string.Equals(s, "Phone", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Phone Number", StringComparison.OrdinalIgnoreCase))
        {
            return PHONE;
        }

        if (s.Contains("Mobile", StringComparison.OrdinalIgnoreCase))
        {
            return MOBILE;
        }

        if (s.Contains("Email", StringComparison.OrdinalIgnoreCase))
        {
            return EMAIL;
        }

        if (string.Equals(s, "Parent", StringComparison.OrdinalIgnoreCase))
        {
            return PARENT;
        }

        if ((s.Contains("Bib", StringComparison.OrdinalIgnoreCase)
             || s.Contains("pinney", StringComparison.OrdinalIgnoreCase))
            && !s.Contains("Race Group", StringComparison.OrdinalIgnoreCase))
        {
            return BIB;
        }

        if (
            (s.Contains("Shirt", StringComparison.OrdinalIgnoreCase)
             || s.Contains("Hat", StringComparison.OrdinalIgnoreCase)
             || s.Contains("Fleece", StringComparison.OrdinalIgnoreCase)
             || s.Contains("Apparel", StringComparison.OrdinalIgnoreCase)
             || s.Contains("Hoodie", StringComparison.OrdinalIgnoreCase)
            )
            && !(s.Contains("Quantity", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Options", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Details", StringComparison.OrdinalIgnoreCase)
                )
        )
        {
            return APPAREL_ITEM;
        }

        if (string.Equals(s, "Owes", StringComparison.OrdinalIgnoreCase))
        {
            return OWES;
        }

        if (string.Equals(s, "Comments", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "Notes", StringComparison.OrdinalIgnoreCase))
        {
            return COMMENTS;
        }

        if (string.Equals(s, "Other", StringComparison.OrdinalIgnoreCase))
        {
            return OTHER;
        }

        if (s.Contains("Division", StringComparison.OrdinalIgnoreCase))
        {
            return DIVISION;
        }

        if (s.Contains("Distance", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Event", StringComparison.OrdinalIgnoreCase))
        {
            return DISTANCE;
        }

        if ((s.Contains("emergency", StringComparison.OrdinalIgnoreCase) && s.Contains("name", StringComparison.OrdinalIgnoreCase))
            || string.Equals(s, "Emergency", StringComparison.OrdinalIgnoreCase))
        {
            return EMERGENCY_NAME;
        }

        if (s.Contains("emergency", StringComparison.OrdinalIgnoreCase)
            && (s.Contains("phone", StringComparison.OrdinalIgnoreCase) || s.Contains("cell", StringComparison.OrdinalIgnoreCase)))
        {
            return EMERGENCY_PHONE;
        }

        if (string.Equals(s, "Age", StringComparison.OrdinalIgnoreCase))
        {
            return AGE;
        }

        if (string.Equals(s, "Registration Date", StringComparison.OrdinalIgnoreCase))
        {
            return REGISTRATION_DATE;
        }

        if (s.Contains("Anonymous", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Private", StringComparison.OrdinalIgnoreCase))
        {
            return ANONYMOUS;
        }
        return 0;
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window?.WindowFinalize();
        importer.Finish();
    }

    private void SheetsBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (init) { return; }
        int selection = ((ComboBox)sender!).SelectedIndex;
        Log.D("ImportFileWindow", $"You've selected number {selection}");
        if (page is ImportFilePage1 page1)
        {
            page1.UpdateSheetNo(selection + 1);
        }
    }

    private void Done_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("ImportFileWindow", "Import - Done button clicked.");
        Done.IsEnabled = false;
        Cancel.IsEnabled = false;
        switch (page)
        {
            case ImportFilePage1 page1:
                List<string> repeats = page1.RepeatHeaders();
                List<string> requiredNotFound = page1.RequiredNotFound();
                if (repeats.Count > 0)
                {
                    StringBuilder sb = new("Repeats for the following headers were found:");
                    foreach (string s in repeats)
                    {
                        sb.Append('\n');
                        sb.Append(s);
                    }
                    DialogBox.AsyncShow(sb.ToString());
                }
                else if (requiredNotFound.Count > 0)
                {
                    StringBuilder sb = new("Required fields not found:");
                    foreach (string s in requiredNotFound)
                    {
                        sb.Append('\n');
                        sb.Append(s);
                    }
                    DialogBox.AsyncShow(sb.ToString());
                }
                else
                {
                    Log.D("ImportFileWindow", "No repeat headers found.");
                    try
                    {
                        StartImport(page1.GetListBoxItems());
                    }
                    catch (InvalidDataException ex)
                    {
                        DialogBox.AsyncShow(ex.Message);
                        Close();
                    }
                    catch
                    {
                        DialogBox.AsyncShow("Error importing participant data. Please check the file.");
                        Close();
                    }
                }
                break;
            case ImportFilePage2Alt page2:
                Log.D("ImportFileWindow", "Importing participants.");
                // The buttons stay off until it's done, so it can't be started again while it's running.
                ImportWork(page2.GetDistances());
                return;
            default:
                Log.D("ImportFileWindow", "Abort! Abort! Something went terribly wrong.");
                break;
        }
        AllowImport();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("ImportFileWindow", "Import - Cancel button clicked.");
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
