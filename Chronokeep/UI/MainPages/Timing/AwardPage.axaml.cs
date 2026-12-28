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
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.Interfaces.UI;
using Chronokeep.IO.HtmlTemplates.Printables;
using Chronokeep.IO.Pdf;
using Chronokeep.Objects;
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using MigraDoc.DocumentObjectModel;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Chronokeep.UI.MainPages.Timing;

public partial class AwardPage : UserControl, ISubPage
{
    private readonly IdbInterface database;
    private readonly TimingPage parent;
    private readonly Event? theEvent;

    private readonly ObservableCollection<AgeGroup> customAgeGroups = [];

    [GeneratedRegex("[^0-9]")]
    private static partial Regex AllowedChars();

    public AwardPage(TimingPage parent, IdbInterface database)
    {
        InitializeComponent();
        CustomGroupsListView.Attach<AgeGroup>(new ListColumns(
        [
            new ListColumn<AgeGroup>("StartAge", "Start Age", "Start Age", 110, a => a.StartAge.ToString()),
            new ListColumn<AgeGroup>("EndAge", "End Age", "End Age", 110, a => a.EndAge.ToString()),
            new ListColumn<AgeGroup>("Name", "Name", "Name", 110, a => a.CustomName),
        ]));
        // Filter typing before the box adds the text; a XAML TextInput handler runs too late to block it.
        OverallNumberParticipants.FilterTyping(IsNumber);
        AgNumberParticipants.FilterTyping(IsNumber);
        CustomNumberParticipants.FilterTyping(IsNumber);
        StartCustom.FilterTyping(IsNumber);
        EndCustom.FilterTyping(IsNumber);
        this.parent = parent;
        this.database = database;
        theEvent = database.GetCurrentEvent();
        if (theEvent == null || theEvent.Identifier < 0)
        {
            Log.E("UI.Timing.AwardPage", "Something went wrong and no proper event was returned.");
            return;
        }
        CustomGroupsListView.ItemsSource = customAgeGroups;
        List<Distance> distances = database.GetDistances(theEvent.Identifier);
        distances.Sort((x1, x2) => string.Compare(x1.Name, x2.Name, StringComparison.Ordinal));
        foreach (Distance d in distances.Where(d => d.LinkedDistance <= 0))
        {
            DistancesBox.Items.Add(new ListBoxItem()
            {
                Content = d.Name
            });
        }
        parent.SetReaders([], false);
        UpdateView();
    }

    private AwardOptions GetOptions()
    {
        return new AwardOptions
        {
            PrintOverall = OverallYes.IsChecked == true,
            PrintAgeGroups = AgYes.IsChecked == true,
            PrintCustom = CustomYes.IsChecked == true,
            NumOverall = OverallNumberParticipants.Text!.Length == 0 ? 3 : Convert.ToInt32(OverallNumberParticipants.Text),
            NumAgeGroups = AgNumberParticipants.Text!.Length == 0 ? 3 : Convert.ToInt32(AgNumberParticipants.Text),
            NumCustom = CustomNumberParticipants.Text!.Length == 0 ? 3 : Convert.ToInt32(CustomNumberParticipants.Text),
            ExcludeOverallAg = OverallExcludeAg.IsChecked == true,
            ExcludeOverallCustom = OverallExcludeCustom.IsChecked == true,
            ExcludeAgeGroupsCustom = AgExcludeCustom.IsChecked == true
        };
    }

    private void IsNumber(object? sender, Avalonia.Input.TextInputEventArgs e)
    {
        e.Handled = AllowedChars().IsMatch(e.Text!);
    }

    private Document GetPrintableAwards(List<string> distances, AwardOptions options)
    {
        (Dictionary<string, List<string>> distanceGroups, Dictionary<string, Dictionary<string, List<TimeResult>>> resultsDictionary) =
            PrintableResults.Awards(database.GetTimingResults(theEvent!.Identifier), theEvent, distances, options, customAgeGroups);
        return ResultsPdf.Awards(theEvent, distanceGroups, resultsDictionary);
    }

    public void CancelableUpdateView(CancellationToken token) { }

    public void Search(CancellationToken token) { }

    public void UpdateView()
    {
        customAgeGroups.Clear();
        foreach (AgeGroup age in database.GetAgeGroups(theEvent!.Identifier, Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID))
        {
            customAgeGroups.Add(age);
        }
    }

    public void Closing() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    private void AddCustom_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.AwardPage", "Add custom group clicked.");
        try
        {
            int start = Convert.ToInt32(StartCustom.Text);
            int end = Convert.ToInt32(EndCustom.Text);
            string custom = (CustomNameBox.Text ?? "").Trim();
            // The name is what the award is printed as, so it must be there and can't be another group's name.
            string? problem = CustomNameProblem(custom);
            if (problem != null)
            {
                DialogBox.AsyncShow(problem);
                return;
            }
            // Both ages must be within 0 to 100 and in order; "||" accepted almost anything.
            if (start >= 0 && end <= 100 && start <= end)
            {
                database.AddAgeGroup(
                    new AgeGroup(theEvent!.Identifier,
                        Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID,
                        start,
                        end,
                        custom
                        ));
                UpdateView();
                StartCustom.Text = "";
                EndCustom.Text = "";
                CustomNameBox.Text = "";
                StartCustom.Focus();
            }
            else
            {
                DialogBox.AsyncShow("Ages must be from 0 to 100, with the start no later than the end.");
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.Timing.AwardPage", ex.Message);
            DialogBox.AsyncShow("Start or end age not specified.");
        }
    }

    /// <summary>
    /// Why a custom age group can't have a name, or null if it can. Each custom group is printed as its name for each gender
    /// (Women Masters, Men Masters), so the name has to be there, and can't be another custom group's or a regular age group's.
    /// </summary>
    private string? CustomNameProblem(string name)
    {
        string? output = null;
        if (name.Length < 1)
        {
            output = "Give the custom age group a name.";
        }
        else
        {
            foreach (AgeGroup group in database.GetAgeGroups(theEvent!.Identifier))
            {
                if (Constants.Timing.AGEGROUPS_CUSTOM_DISTANCEID == group.DistanceId)
                {
                    if (name.Equals(group.CustomName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        output = $"There's already a custom age group named {group.CustomName.Trim()}.";
                        break;
                    }
                }
                else if (name.Equals(group.PrettyName(), StringComparison.OrdinalIgnoreCase))
                {
                    output = $"{group.PrettyName()} is already the name of an age group. Give the custom age group a different name.";
                    break;
                }
            }
        }
        return output;
    }

    private void DeleteCustom_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.AwardPage", "Deleting some entries... maybe.");
        List<AgeGroup> items = [];
        IList selected = CustomGroupsListView.SelectedItems;
        if (selected.Count < 1)
        {
            return;
        }
        items.AddRange(selected.Cast<AgeGroup>());
        database.RemoveAgeGroups(items);
        UpdateView();
    }

    /// <summary>
    /// The awards to print or save, for the distances and awards picked.
    /// </summary>
    /// <returns>The document, or null if no awards are picked.</returns>
    private Document? BuildDocument()
    {
        AwardOptions options = GetOptions();
        List<string> divsToPrint = [];
        if (DistancesBox.SelectedItems != null)
        {
            foreach (object? divItem in DistancesBox.SelectedItems)
            {
                if (divItem is not ListBoxItem div || div.Content == null) continue;
                if (div.Content.Equals("All"))
                {
                    divsToPrint.Clear();
                    break;
                }
                divsToPrint.Add(div.Content.ToString()!);
            }
        }
        if (options is { PrintCustom: false, PrintAgeGroups: false, PrintOverall: false })
        {
            DialogBox.AsyncShow("No awards group selected to print/save.");
            return null;
        }
        return GetPrintableAwards(divsToPrint, options);
    }

    internal string FileName() => Utils.SafeFileName($"{theEvent!.YearCode}-{theEvent.Name}-Awards.pdf".Replace(' ', '-'));

    private async void PrintButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.Timing.AwardPage", "Print clicked.");
            Document? document = BuildDocument();
            if (document == null)
            {
                return;
            }
            await PrintWindow.Open(this, document, $"{theEvent!.YearCode} {theEvent.Name} Awards".Trim(), FileName(), database);
        }
        catch (Exception ex)
        {
            Log.E("UI.Timing.AwardPage", $"Error printing. {ex.Message}");
            DialogBox.AsyncShow("Unable to print the awards.");
        }
    }

    private async void SaveButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.Timing.AwardPage", "Save clicked.");
            Document? document = BuildDocument();
            if (document == null)
            {
                return;
            }
            await PrintWindow.SavePdf(this, document, FileName(), database);
        }
        catch (Exception ex)
        {
            Log.E("UI.Timing.AwardPage", $"Error saving. {ex.Message}");
            DialogBox.AsyncShow("Unable to save the awards.");
        }
    }

    /// <summary>
    /// Saves the awards picked to a file, without asking where.
    /// </summary>
    internal async Task SaveTo(string path)
    {
        Document? document = BuildDocument();
        if (document != null)
        {
            await PrintWindow.SavePdfTo(document, path);
        }
    }

    private void DoneButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Log.D("UI.Timing.AwardPage", "Done clicked.");
        parent.LoadMainDisplay();
    }
}
