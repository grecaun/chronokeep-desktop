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
using Chronokeep.UI.Parts;
using Chronokeep.UI.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Chronokeep.UI.ChipAssignment;

public partial class BibChipAssociationWindow : ChronokeepWindow
{
    // The most rows that weren't imported to list.
    private const int INVALID_SHOWN = 10;

    private readonly IDataImporter importer;
    private readonly IWindowCallback window;
    private readonly IdbInterface database;
    private readonly bool init = true;
    private int[]? keys;

    public bool ImportComplete;

    private BibChipAssociationWindow(IWindowCallback window, IDataImporter importer, IdbInterface database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.importer = importer;
        this.window = window;
        this.database = database;
        Topmost = true;
        if (importer.Data!.Type == ImportData.FileType.EXCEL)
        {
            SheetsContainer.IsVisible = true;
            SheetsBox.ItemsSource = ((ExcelImporter)importer).SheetNames;
            SheetsBox.SelectedIndex = 0;
            init = false;
        }
        else
        {
            SheetsContainer.IsVisible = false;
        }
        for (int i = 1; i < importer.Data.GetNumHeaders(); i++)
        {
            HeaderListBox.Items.Add(new BibChipHeaderPart(importer.Data.Headers[i], i));
        }
    }

    public static BibChipAssociationWindow NewWindow(IWindowCallback window, IDataImporter importer, IdbInterface database)
    {
        return new BibChipAssociationWindow(window, importer, database);
    }

    private List<string> RepeatHeaders()
    {
        Log.D("UI.BibChipAssociationWindow", "Checking for repeat headers in user selection.");
        int[] check = new int[BibChipHeaderPart.HUMAN_FIELDS.Length];
        bool repeat = false;
        List<string> output = [];
        foreach (object? item in HeaderListBox.Items)
        {
            if (item is not BibChipHeaderPart part) continue;
            int val = part.HeaderBox.SelectedIndex;
            if (val <= 0) continue;
            if (check[val] > 0)
            {
                output.Add(part.HeaderBox.SelectedItem!.ToString()!);
                repeat = true;
            }
            else
            {
                check[val] = 1;
            }
        }
        return repeat ? output : [];
    }

    private void SheetsBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (init) { return; }
        int selection = ((ComboBox)sender!).SelectedIndex;
        Log.D("UI.BibChipAssociationWindow", $"You've selected number {selection}");
        ExcelImporter excelImporter = (ExcelImporter)importer;
        // Sheets are counted from 1.
        excelImporter.ChangeSheet(selection + 1);
        excelImporter.FetchHeaders();
        HeaderListBox.Items.Clear();
        for (int i = 1; i < importer.Data!.GetNumHeaders(); i++)
        {
            HeaderListBox.Items.Add(new BibChipHeaderPart(importer.Data.Headers[i], i));
        }
    }

    private async void Done_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Log.D("UI.BibChipAssociationWindow", "Bib Chip Association = Done Clicked.");
            List<string> headers = RepeatHeaders();
            int eventId = database.GetCurrentEvent()!.Identifier;
            if (headers.Count == 0)
            {
                keys = new int[3];
                foreach (BibChipHeaderPart? item in HeaderListBox.Items.Cast<BibChipHeaderPart?>())
                {
                    if (item!.HeaderBox.SelectedIndex != 0)
                    {
                        keys[item.HeaderBox.SelectedIndex] = item.Index;
                    }
                }
                if (keys[1] == 0 || keys[2] == 0)
                {
                    DialogBox.AsyncShow("Choose both a Bib and a Chip column.");
                    return;
                }
                // This closes the file, so it's only done once the columns are right.
                importer.FetchData();
                bool extraAssoc = Headers.IsChecked == false;
                List<BibChipAssociation> conflicts = [];
                List<BibChipAssociation> invalid = [];
                await Task.Run(() =>
                {
                    Dictionary<string, string> currentAssociations = database.GetBibChips(eventId).ToDictionary(x => x.Chip, x => x.Bib, ChipMatch.Comparer);
                    List<BibChipAssociation> items = [];
                    ImportData data = importer.Data!;
                    int numEntries = data.Data.Count;
                    if (extraAssoc)
                    {
                        items.Add(new BibChipAssociation
                        {
                            Bib = data.Headers[keys[1]],
                            Chip = data.Headers[keys[2]]
                        });
                    }
                    for (int counter = 0; counter < numEntries; counter++)
                    {
                        try
                        {
                            items.Add(new BibChipAssociation
                            {
                                Bib = data.Data[counter][keys[1]],
                                Chip = data.Data[counter][keys[2]]
                            });
                        }
                        catch
                        {
                            Log.E("UI.BibChipAssociationWindow", "One or more values not an integer.");
                        }
                    }
                    // Rows missing a bib or a chip can't link anything.
                    items.RemoveAll(assoc => string.IsNullOrWhiteSpace(assoc.Bib) || string.IsNullOrWhiteSpace(assoc.Chip));
                    // Spaces around them aren't part of the bib or chip.
                    foreach (BibChipAssociation assoc in items)
                    {
                        assoc.TrimFields();
                    }
                    invalid.AddRange(items.Where(assoc => Constants.Settings.AlphaNum().IsMatch(assoc.Bib)));
                    items.RemoveAll(invalid.Contains);
                    // Chips already linked to a different bib need confirmation before they're replaced.
                    foreach (BibChipAssociation assoc in items)
                    {
                        if (currentAssociations.TryGetValue(assoc.Chip, out string? oBib) && !oBib.Equals(assoc.Bib, StringComparison.OrdinalIgnoreCase))
                        {
                            conflicts.Add(assoc);
                        }
                    }
                    // Associations are equal when their bibs are, and a bib's other chips are still added.
                    HashSet<BibChipAssociation> held = new(conflicts, ReferenceEqualityComparer.Instance);
                    items.RemoveAll(held.Contains);
                    database.AddBibChipAssociation(eventId, items);
                });
                Log.D("UI.BibChipAssociationWindow", "All done with bib chip associations.");
                ImportComplete = true;
                if (invalid.Count > 0 && conflicts.Count < 1)
                {
                    DialogBox.AsyncShow(InvalidMessage(invalid));
                }
                if (conflicts.Count > 0)
                {
                    // The dialog doesn't wait, so the replacement happens from its Yes button.
                    StringBuilder error = new("Some chips in the file are already linked to a different bib. Replace them with the file's bibs?");
                    foreach (BibChipAssociation assoc in conflicts)
                    {
                        error.Append($"\nChip {assoc.Chip} - Bib {assoc.Bib}");
                    }
                    // One dialog for both, since two opened together get in each other's way.
                    if (invalid.Count > 0)
                    {
                        error.Append($"\n\n{InvalidMessage(invalid)}");
                    }
                    DialogBox.AsyncShow(
                        error.ToString(),
                        "Yes",
                        "No",
                        () =>
                        {
                            database.AddBibChipAssociation(eventId, conflicts);
                            // This window closed before the answer, so the page is still showing the old bibs.
                            window.WindowFinalize();
                        }
                    );
                }
                Close();
            }
            else
            {
                string val = headers.Aggregate("", (current, str) => $"{current} {str}");
                DialogBox.AsyncShow($"Multiple values given for: {val}");
            }
        }
        catch (InvalidDataException ex)
        {
            DialogBox.AsyncShow(ex.Message);
            Close();
        }
        catch (Exception ex)
        {
            Log.E("UI.BibChipAssociationWindow", $"Error importing chips. {ex}");
            DialogBox.AsyncShow("Unable to import the file.");
        }
    }

    /// <summary>Says which rows weren't imported because their bibs have something other than letters and numbers in them.</summary>
    private static string InvalidMessage(List<BibChipAssociation> invalid)
    {
        StringBuilder output = new("Bibs can only have letters and numbers in them, so these weren't imported:");
        foreach (BibChipAssociation assoc in invalid.Take(INVALID_SHOWN))
        {
            output.Append($"\nBib {assoc.Bib} - Chip {assoc.Chip}");
        }
        if (invalid.Count > INVALID_SHOWN)
        {
            output.Append($"\nand {invalid.Count - INVALID_SHOWN} more");
        }
        return output.ToString();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        importer.Finish();
        Log.D("UI.BibChipAssociationWindow", "Bib Chip Association - Cancel Button clicked.");
        ImportComplete = false;
        Close();
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        window.WindowFinalize();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
