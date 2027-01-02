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
using Avalonia.Input;
using Avalonia.Interactivity;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.Objects;
using Chronokeep.Timing;
using Chronokeep.UI.MainPages;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;

namespace Chronokeep.UI.Participants;

public partial class ModifyParticipantWindow : ChronokeepWindow, IHoldsEdits
{
    // Anyone older doesn't get an age.
    internal const int MAX_AGE = 120;

    private readonly IMainWindow? window;
    private readonly IdbInterface database;
    private readonly TimingPage? tPage;
    private readonly Event? theEvent;
    private readonly Participant? person;

    private bool participantChanged;

    public ModifyParticipantWindow(IMainWindow window, IdbInterface database, Participant? person)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.window = window;
        tPage = null;
        this.database = database;
        this.person = person;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null)
        {
            DialogBox.AsyncShow("Unable to get event.");
            this.Close();
        }
        if (person == null)
        {
            Add.Click += Add_Click;
            UpdateDistances();
        }
        else
        {
            Add.Click += Modify_Click;
            UpdateAllFields();
        }
        BibBox.Focus();
    }

    public ModifyParticipantWindow(TimingPage tPage, IdbInterface database, int eventSpecificId, string bib)
    {
        InitializeComponent();
        ChronokeepInitialize();
        window = null;
        this.tPage = tPage;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null)
        {
            DialogBox.AsyncShow("Unable to get event.");
            Close();
        }
        person = database.GetParticipantEventSpecific(theEvent!.Identifier, eventSpecificId);
        if (person == null)
        {
            BibBox.Text = bib;
            Add.Click += Add_Click;
            UpdateDistances();
        }
        else
        {
            Add.Click += Modify_Click;
            UpdateAllFields();
        }
        BibBox.IsEnabled = false;
    }

    public static ModifyParticipantWindow NewWindow(IMainWindow window, IdbInterface database, Participant? person = null)
    {
        return new ModifyParticipantWindow(window, database, person);
    }

    private void UpdateDistances()
    {
        if (theEvent == null || theEvent.Identifier < 0)
            return;
        List<Distance> divs = database.GetDistances(theEvent.Identifier);
        DistanceBox.Items.Clear();
        divs.Sort();
        foreach (Distance d in divs)
        {
            DistanceBox.Items.Add(new ComboBoxItem()
            {
                Content = d.Name,
                Tag = d.Identifier.ToString()
            });
        }
        DistanceBox.SelectedIndex = 0;
        List<string> divisions = database.GetDivisions(theEvent.Identifier);
        divisions.RemoveAll(x => x.Trim().Length < 1);
        divisions.Sort((x, y) => string.Compare(x, y, StringComparison.Ordinal));
        GenderBox.SelectedIndex = 0;
        DivisionBox.ItemsSource = divisions;
    }

    private void UpdateAllFields()
    {
        if (person == null || theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }
        List<Distance> divs = database.GetDistances(theEvent.Identifier);
        DistanceBox.Items.Clear();
        divs.Sort();
        ComboBoxItem? selected = null;
        foreach (Distance d in divs)
        {
            ComboBoxItem item = new()
            {
                Content = d.Name,
                Tag = d.Identifier.ToString()
            };
            if (d.Identifier == person.EventSpecific.DistanceIdentifier)
            {
                selected = item;
            }
            DistanceBox.Items.Add(item);
        }
        DistanceBox.SelectedItem = selected;
        BibBox.Text = person.Bib;
        FirstBox.Text = person.FirstName;
        LastBox.Text = person.LastName;
        BirthdayBox.SelectedDate = Birthdates.TryParse(person.Birthdate, out DateTime birthday) ? birthday : null;
        AgeBox.Text = person.Age(theEvent.Date);
        GenderBox.Items.Clear();
        GenderBox.Items.Add(new ComboBoxItem
        {
            Content = "Not Specified",
        });
        GenderBox.Items.Add(new ComboBoxItem
        {
            Content = theEvent.UseMaleFemale ? "Male" : "Man",
        });
        GenderBox.Items.Add(new ComboBoxItem
        {
            Content = theEvent.UseMaleFemale ? "Female" : "Woman",
        });
        GenderBox.Items.Add(new ComboBoxItem
        {
            Content = "Non-Binary",
        });
        GenderBox.Items.Add(new ComboBoxItem
        {
            Content = "Other",
        });
        bool genderFound = false;
        ComboBoxItem? otherBoxItem = null, notSpecifiedBoxItem = null;
        foreach (object? item in GenderBox.Items)
        {
            if (item is not ComboBoxItem cbi) continue;
            if (cbi.Content == null) continue;
            if (person.Gender.Equals(cbi.Content.ToString()))
            {
                GenderBox.SelectedItem = cbi;
                genderFound = true;
            }
            switch (cbi.Content.ToString())
            {
                case "Not Specified":
                    notSpecifiedBoxItem = cbi;
                    break;
                case "Other":
                    otherBoxItem = cbi;
                    break;
            }
        }
        if (person.Gender.Length < 1 || person.Gender.Equals("NS", StringComparison.OrdinalIgnoreCase))
        {
            GenderBox.SelectedItem = notSpecifiedBoxItem;
            genderFound = true;
        }
        if (!genderFound)
        {
            GenderBox.SelectedItem = otherBoxItem;
            OtherGenderBox.Text = person.Gender;
            ShowOtherGender();
        }
        else
        {
            DismissOtherGender();
        }
        StreetBox.Text = person.Street;
        Street2Box.Text = person.Street2;
        CityBox.Text = person.City;
        StateBox.Text = person.State;
        ZipBox.Text = person.Zip;
        CountryBox.Text = person.Country;
        EmailBox.Text = person.Email;
        PhoneBox.Text = person.Phone;
        MobileBox.Text = person.Mobile;
        ParentBox.Text = person.Parent;
        CommentsBox.Text = person.Comments;
        EcNameBox.Text = person.EcName;
        EcPhoneBox.Text = person.EcPhone;
        AnonymousBox.IsChecked = person.Anonymous;
        ApparelBox.Text = person.EventSpecific.Apparel;
        DivisionBox.Text = person.EventSpecific.Division;
        ShowRegistrationState(person.EventSpecific);
        Add.Content = "Update";
        Done.Content = "Cancel";
        List<string> divisions = database.GetDivisions(theEvent.Identifier);
        divisions.RemoveAll(x => x.Trim().Length < 1);
        divisions.Sort((x, y) => string.Compare(x, y, StringComparison.Ordinal));
        DivisionBox.ItemsSource = divisions;
    }

    private void Clear()
    {
        BibBox.Text = "";
        FirstBox.Text = "";
        LastBox.Text = "";
        BirthdayBox.SelectedDate = null;
        AgeBox.Text = "";
        GenderBox.SelectedIndex = 0;
        OtherGenderBox.Text = "";
        StreetBox.Text = "";
        Street2Box.Text = "";
        CityBox.Text = "";
        StateBox.Text = "";
        ZipBox.Text = "";
        CountryBox.Text = "";
        EmailBox.Text = "";
        PhoneBox.Text = "";
        MobileBox.Text = "";
        ParentBox.Text = "";
        CommentsBox.Text = "";
        EcNameBox.Text = "";
        EcPhoneBox.Text = "";
        AnonymousBox.IsChecked = false;
        ApparelBox.Text = "";
        DivisionBox.Text = "";
        List<string> divisions = database.GetDivisions(theEvent!.Identifier);
        divisions.RemoveAll(x => x.Trim().Length < 1);
        divisions.Sort((x, y) => string.Compare(x, y, StringComparison.Ordinal));
        DivisionBox.ItemsSource = divisions;
    }

    // Why Runsignup removed the person being edited ("transferred"), or "" when they never were.
    private string removedReason = "";

    /// <summary>
    /// For someone Runsignup removed, shows why (Transferred, Deferred...) and a switch: on means
    /// removed, off means reactivated (back in the race for good, later downloads won't remove them).
    /// Anyone else sees nothing.
    /// </summary>
    private void ShowRegistrationState(EventSpecific entry)
    {
        removedReason = Constants.Registration.Reason(entry.Removed);
        RemovedPanel.IsVisible = removedReason.Length > 0;
        if (removedReason.Length == 0) return;
        RemovedLabel.Text = Constants.Registration.Label(removedReason);
        RemovedSwitch.IsChecked = entry.IsRemoved;
        UpdateRemovedTip();
    }

    private void RemovedSwitch_IsCheckedChanged(object? sender, RoutedEventArgs e) => UpdateRemovedTip();

    private void UpdateRemovedTip()
    {
        string label = Constants.Registration.Label(removedReason);
        ToolTip.SetTip(RemovedPanel, RemovedSwitch.IsChecked == true
            ? $"Removed in Runsignup: {label}. Switch off to put them back in the race."
            : $"Put back in the race after being removed: {label}. Switch on to remove them again.");
    }

    /// <summary>The state the switch says, or the person's own when it isn't shown.</summary>
    private string ChosenRegistrationState(EventSpecific original)
    {
        if (!RemovedPanel.IsVisible || removedReason.Length == 0) return original.Removed;
        return RemovedSwitch.IsChecked == true
            ? Constants.Registration.Removed(removedReason)
            : Constants.Registration.Reactivated(removedReason);
    }

    private void ShowOtherGender()
    {
        OtherGenderBox?.IsVisible = true;
    }

    private void DismissOtherGender()
    {
        OtherGenderBox?.IsVisible = false;
    }

    private Participant? FromFields()
    {
        if (theEvent == null || theEvent.Identifier < 0)
        {
            return null;
        }
        if (DistanceBox.SelectedItem == null)
        {
            DialogBox.AsyncShow("Please select a distance.");
            return null;
        }
        int eventSpecificId = -1, participantId = -1;
        if (person != null)
        {
            eventSpecificId = person.EventSpecific.Identifier;
            participantId = person.Identifier;
        }
        string gender = "Not Specified";
        if (GenderBox.SelectedItem != null && GenderBox.SelectedItem is ComboBoxItem selectedGender)
        {
            gender = selectedGender.Content!.ToString()!;
        }
        if (gender.Equals("Other", StringComparison.OrdinalIgnoreCase))
        {
            gender = OtherGenderBox.Text ?? "";
            if (gender.Length < 1)
            {
                gender = "Not Specified";
            }
        }
        if (!int.TryParse(AgeBox.Text, out int age))
        {
            age = 0;
        }
        string birthdate = BirthdayBox.SelectedDate?.ToString(Birthdates.Format, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        // An age that was changed on its own replaces the birthdate, since the two wouldn't match.
        bool onlyAgeChanged = person != null && birthdate == person.Birthdate && age != person.GetAge(theEvent.Date);
        // Check if we've been given an age or the birthdate value is empty or set to today.
        if (age != 0 && (onlyAgeChanged || birthdate.Length < 1 || birthdate == DateTime.Now.ToString(Birthdates.Format, System.Globalization.CultureInfo.InvariantCulture)))
        {
            if (age is < 0 or > MAX_AGE)
            {
                DialogBox.AsyncShow($"Please enter an age from 1 to {MAX_AGE}.");
                return null;
            }
            int year = EventDates.TryParse(theEvent.Date, out DateTime eventDate) ? eventDate.Year : 0;
            year = year < 1969 ? DateTime.Now.Year : year;
            birthdate = Birthdates.JanuaryFirst(year - age);
        }
        Log.D("UI.Participants.ModifyParticipantWindow", $"----- Birthdate ----- {birthdate}");
        Participant output = new(
            participantId,
            FirstBox.Text ?? "",
            LastBox.Text ?? "",
            StreetBox.Text ?? "",
            CityBox.Text ?? "",
            StateBox.Text ?? "",
            ZipBox.Text ?? "",
            birthdate,
            new EventSpecific(
                eventSpecificId,
                theEvent.Identifier,
                Convert.ToInt32(((ComboBoxItem)DistanceBox.SelectedItem!).Tag),
                "",
                BibBox.Text ?? "",
                0,
                CommentsBox.Text ?? "",
                "",
                "",
                Constants.Timing.EVENTSPECIFIC_UNKNOWN,
                "",
                Constants.Timing.TIMERESULT_DUMMYAGEGROUP,
                AnonymousBox.IsChecked == true,
                ApparelBox.Text ?? "",
                DivisionBox.Text ?? "",
                Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION,
                Constants.Timing.EVENTSPECIFIC_DEFAULT_VERSION
                ),
            EmailBox.Text ?? "",
            PhoneBox.Text ?? "",
            MobileBox.Text ?? "",
            ParentBox.Text ?? "",
            CountryBox.Text ?? "",
            Street2Box.Text ?? "",
            gender,
            EcNameBox.Text ?? "",
            EcPhoneBox.Text ?? ""
            );
        age = output.GetAge(theEvent.Date);
        Dictionary<(int, int), AgeGroup> ageGroups = [];
        Dictionary<int, AgeGroup> lastAgeGroup = [];
        foreach (AgeGroup g in database.GetAgeGroups(theEvent.Identifier))
        {
            for (int i = g.StartAge; i <= g.EndAge; i++)
            {
                ageGroups[(g.DistanceId, i)] = g;
            }
            if (!lastAgeGroup.TryGetValue(g.DistanceId, out AgeGroup? oAgeGrp) || oAgeGrp.StartAge < g.StartAge)
            {
                lastAgeGroup[g.DistanceId] = g;
            }
        }
        int agDivId = theEvent.CommonAgeGroups ? Constants.Timing.COMMON_AGEGROUPS_DISTANCEID : output.EventSpecific.DistanceIdentifier;
        if (ageGroups.Count < 0 || age < 0)
        {
            Log.D("UI.Participants.ModifyParticipantWindow", "Age Groups not found or Age is less than 0.");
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
            Log.D("UI.Participants.ModifyParticipantWindow", "Age Group not found.");
            output.EventSpecific.AgeGroupId = Constants.Timing.TIMERESULT_DUMMYAGEGROUP;
            output.EventSpecific.AgeGroupName = "";
        }
        return output;
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (participantChanged)
        {
            TimingWorker.Recalculate(database, theEvent!.Identifier);
            window?.NotifyTimingWorker();
            if (tPage != null)
            {
                tPage.DatasetChanged();
                tPage.UpdateView();
                tPage.NotifyTimingWorker();
            }
        }
        window?.WindowFinalize();
    }

    private void Box_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return)
        {
            Add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private void GenderBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        string selectedGender = ((ComboBoxItem)GenderBox.SelectedItem!).Content!.ToString()!;
        if (selectedGender.Equals("Other", StringComparison.OrdinalIgnoreCase))
        {
            ShowOtherGender();
        }
        else
        {
            DismissOtherGender();
        }
    }

    private void Done_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Participants.ModifyParticipantWindow", "Done clicked.");
        Close();
    }

    private void Modify_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Participants.ModifyParticipantWindow", "Modify clicked.");
        Participant? newPart = FromFields();
        // Copy old Version values when modifying.
        if (newPart == null) return;
        // Keep what this window doesn't show, such as check-in, instead of resetting it.
        newPart.EventSpecific.CopyFieldsNotInEditor(person!.EventSpecific);
        newPart.EventSpecific.Removed = ChosenRegistrationState(person.EventSpecific);
        // Removing or reactivating someone changes who places, so results are worked out again.
        if (newPart.EventSpecific.Removed != person.EventSpecific.Removed)
        {
            participantChanged = true;
        }
        newPart.EventSpecific.Version = person.EventSpecific.Version;
        newPart.EventSpecific.UploadedVersion = person.EventSpecific.UploadedVersion;
        Participant? offendingBib = null;
        // If bib isn't empty and isn't the dummy bib, offer to swap bibs.
        if (newPart.Bib.Length > 0 && newPart.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
        {
            offendingBib = database.GetParticipantBib(theEvent!.Identifier, newPart.Bib);
        }
        // People with the same name and no other details are saved as the same person, so their entries are compared. One
        // person can also have two entries that share a bib, which is only asked about when the bib is being changed.
        bool samePerson = offendingBib != null && newPart.Identifier == offendingBib.Identifier;
        if (offendingBib != null && newPart.EventSpecific.Identifier != offendingBib.EventSpecific.Identifier
            && (!samePerson || (!offendingBib.EventSpecific.IsRemoved && newPart.Bib != person.Bib)))
        {
            // bib is taken - person object holds old bib #
            bool modifyBibs = false;
            DialogBox.AsyncShow(
                "This bib is already taken. Swap bibs?",
                "Yes",
                "No",
                () =>
                {
                    modifyBibs = true;
                    string oldBib = person.EventSpecific.Bib;
                    string newBib = newPart.EventSpecific.Bib;
                    // Both participants are being updated, so increment their version numbers.
                    newPart.EventSpecific.Version += 1;
                    offendingBib.EventSpecific.Version += 1;
                    // One person can't have two entries with the same bib, even for a moment, or one replaces the other.
                    if (samePerson)
                    {
                        newPart.EventSpecific.Bib = $"swap-{newPart.EventSpecific.Identifier}";
                        database.UpdateParticipant(newPart);
                    }
                    offendingBib.EventSpecific.Bib = oldBib;
                    database.UpdateParticipant(offendingBib);
                    newPart.EventSpecific.Bib = newBib;
                    database.UpdateParticipant(newPart);
                    participantChanged = true;
                    Close();
                });
            if (!modifyBibs)
            {
                BibBox.Text = person.EventSpecific.Bib;
            }
        }
        else
        {
            Log.D("UI.Participants.ModifyParticipantWindow", $"NewPart not null ---- Should update --- NewPart birthdate ---- {newPart.Birthdate}");
            // New Part has information that doesn't match the old participant.
            // so increment the version
            if (!newPart.Matches(person))
            {
                newPart.EventSpecific.Version += 1;
            }
            // Taking a bib away changes results as much as giving one. Checked first because saving changes the person.
            if (person.Bib != Constants.Timing.CHIPREAD_DUMMYBIB || newPart.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
            {
                participantChanged = true;
            }
            var entered = newPart.EntryKey();
            string name = $"{newPart.FirstName} {newPart.LastName}".Trim();
            database.UpdateParticipant(newPart);
            // Two entries that are the same in every way can't both be saved.
            if (entered != newPart.EntryKey())
            {
                DialogBox.AsyncShow($"{AlreadyEntered(name, entered.Item7)}, so the name, birthdate, address, distance, and bib weren't changed. Give one of them a different bib, or remove one.");
            }
            Close();
        }
    }

    /// <summary>The start of a message about an entry that's the same as one that's already saved.</summary>
    private static string AlreadyEntered(string name, string bib)
    {
        string bibText = bib.Length > 0 && bib != Constants.Timing.CHIPREAD_DUMMYBIB ? $"bib {bib}" : "no bib";
        return $"There's already an entry for {name} with the same details, the same distance, and {bibText}";
    }

    private void Add_Click(object? sender, RoutedEventArgs e)
    {
        Log.D("UI.Participants.ModifyParticipantWindow", "Add clicked.");
        if (person != null && person.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
        {
            participantChanged = true;
        }
        Participant? newPart = FromFields();
        if (newPart == null) return;
        // Two entries that are the same in every way can't both be saved, so adding this one would delete the other.
        List<Participant> people = database.GetParticipants(theEvent!.Identifier);
        if (people.Exists(x => x.EntryKey() == newPart.EntryKey()))
        {
            DialogBox.AsyncShow($"{AlreadyEntered($"{newPart.FirstName} {newPart.LastName}".Trim(), newPart.Bib)}, so they weren't added again. Give one of them a different bib, or change the entry that's there.");
            return;
        }
        Participant.MarkChangedDetails([newPart], people, theEvent.UseMaleFemale);
        Participant? offendingBib = null;
        // If bib isn't empty and isn't the dummy bib, offer to remove bib from old participant.
        if (newPart.Bib.Length > 0 && newPart.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
        {
            offendingBib = database.GetParticipantBib(theEvent!.Identifier, newPart.Bib);
        }
        if (offendingBib != null)
        {
            // bib is taken
            DialogBox.AsyncShow(
                "This bib is already taken. Assign no bib to the previous bib owner?",
                "Yes",
                "No",
                () =>
                {
                    if (newPart.FirstName.Trim().Length < 1 && newPart.LastName.Trim().Length < 1)
                    {
                        DialogBox.AsyncShow("Invalid name given.");
                        return;
                    }
                    // only update the participant with the old bib if we're actually adding the person
                    // but also make sure to increment their version because they were in fact updated
                    offendingBib.EventSpecific.Bib = Constants.Timing.CHIPREAD_DUMMYBIB;
                    offendingBib.EventSpecific.Version += 1;
                    database.UpdateParticipant(offendingBib);
                    database.AddParticipant(newPart);
                    if (newPart.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
                    {
                        participantChanged = true;
                    }
                    FinishAdding();
                });
        }
        else
        {
            if (newPart.FirstName.Trim().Length < 1 && newPart.LastName.Trim().Length < 1)
            {
                DialogBox.AsyncShow("Invalid name given.");
                return;
            }
            database.AddParticipant(newPart);
            if (newPart.Bib != Constants.Timing.CHIPREAD_DUMMYBIB)
            {
                participantChanged = true;
            }
            FinishAdding();
        }
    }

    /// <summary>Gets ready for the next person, or closes when this was opened from the Timing page to add someone for one bib.</summary>
    private void FinishAdding()
    {
        if (tPage != null)
        {
            Close();
            return;
        }
        Clear();
        BibBox.Focus();
    }

    string IHoldsEdits.HowToLetGo => "close the window with that person's details";

    bool IHoldsEdits.Holds(HeldEdit edit, int id) => edit == HeldEdit.Person && person?.EventSpecific.Identifier == id;

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
