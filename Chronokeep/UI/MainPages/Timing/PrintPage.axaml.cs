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
using Chronokeep.UI.Util;
using MigraDoc.DocumentObjectModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Interactivity;

namespace Chronokeep.UI.MainPages.Timing;

public partial class PrintPage : UserControl, ISubPage
{
    private readonly TimingPage parent;
    private readonly IdbInterface database;
    private readonly Event? theEvent;

    public PrintPage(TimingPage parent, IdbInterface database)
    {
        InitializeComponent();
        this.parent = parent;
        this.database = database;
        theEvent = database.GetCurrentEvent();

        if (theEvent == null || theEvent.Identifier < 0)
        {
            return;
        }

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
    }

    public void UpdateView() { }

    public void CancelableUpdateView(CancellationToken token) { }

    public void Search(CancellationToken token) { }

    private Document GetOverallPrintableDocument(List<string> distances)
    {
        (Dictionary<string, List<TimeResult>> distanceResults, Dictionary<string, List<TimeResult>> dnfResults) =
            PrintableResults.Overall(database.GetTimingResults(theEvent!.Identifier), theEvent, distances);
        return ResultsPdf.Overall(theEvent, distanceResults, dnfResults);
    }

    private Document GetGenderPrintableDocument(List<string> distances)
    {
        (Dictionary<string, Dictionary<string, List<TimeResult>>> distanceResults, Dictionary<string, Dictionary<string, List<TimeResult>>> dnfResults) =
            PrintableResults.ByGender(database.GetTimingResults(theEvent!.Identifier), theEvent, distances);
        return ResultsPdf.ByGender(theEvent, distanceResults, dnfResults);
    }

    private Document GetAgeGroupPrintableDocument(List<string> distances)
    {
        Dictionary<int, AgeGroup> ageGroups = database.GetAgeGroups(theEvent!.Identifier).ToDictionary(x => x.GroupId);
        (Dictionary<string, Dictionary<(int, string), List<TimeResult>>> distanceResults, Dictionary<string, Dictionary<(int, string), List<TimeResult>>> dnfResults) =
            PrintableResults.ByAgeGroup(database.GetTimingResults(theEvent.Identifier), theEvent, distances);
        return ResultsPdf.ByAgeGroup(theEvent, distanceResults, dnfResults, ageGroups);
    }

    public void Closing() { }

    public void KeyboardCtrlA() { }

    public void KeyboardCtrlS() { }

    public void KeyboardCtrlZ() { }

    /// <summary>
    /// The results to print or save, for the distances and kind of results picked.
    /// </summary>
    /// <returns>The document and the name to suggest for its file, or null if no kind of results is picked.</returns>
    internal (Document Document, string FileName)? BuildDocument()
    {
        List<string> divsToPrint = [];
        if (DistancesBox.SelectedItems != null)
        {
            foreach (object? divItem in DistancesBox.SelectedItems)
            {
                if (divItem is not ListBoxItem { Content: not null } div) continue;
                if (div.Content.Equals("All"))
                {
                    divsToPrint.Clear();
                    break;
                }
                divsToPrint.Add(div.Content.ToString()!);
            }
        }
        Document document;
        string kind;
        switch (PlacementType.SelectedIndex)
        {
            case 0:
                document = GetOverallPrintableDocument(divsToPrint);
                kind = "Overall";
                break;
            case 1:
                document = GetGenderPrintableDocument(divsToPrint);
                kind = "Gender";
                break;
            case 2:
                document = GetAgeGroupPrintableDocument(divsToPrint);
                kind = "Age-Group";
                break;
            default:
                DialogBox.AsyncShow("Please select a type.");
                return null;
        }
        return (document, Utils.SafeFileName($"{theEvent!.YearCode}-{theEvent.Name}-{kind}-Results.pdf".Replace(' ', '-')));
    }

    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.Timing.PrintPage", "Print clicked.");
            (Document Document, string FileName)? results = BuildDocument();
            if (results == null)
            {
                return;
            }
            await PrintWindow.Open(this, results.Value.Document, $"{theEvent!.YearCode} {theEvent.Name} Results".Trim(), results.Value.FileName, database);
        }
        catch (Exception ex)
        {
            Log.E("UI.Timing.PrintPage", $"Error printing. {ex.Message}");
            DialogBox.AsyncShow("Unable to print the results.");
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.Timing.PrintPage", "Save clicked.");
            (Document Document, string FileName)? results = BuildDocument();
            if (results == null)
            {
                return;
            }
            await PrintWindow.SavePdf(this, results.Value.Document, results.Value.FileName, database);
        }
        catch (Exception ex)
        {
            Log.E("UI.Timing.PrintPage", $"Error saving. {ex.Message}");
            DialogBox.AsyncShow("Unable to save the results.");
        }
    }

    /// <summary>
    /// Saves the results picked to a file, without asking where.
    /// </summary>
    internal async Task SaveTo(string path)
    {
        (Document Document, string FileName)? results = BuildDocument();
        if (results != null)
        {
            await PrintWindow.SavePdfTo(results.Value.Document, path);
        }
    }

    private void Done_Click(object? sender, RoutedEventArgs e)
    {
        parent.LoadMainDisplay();
    }
}
