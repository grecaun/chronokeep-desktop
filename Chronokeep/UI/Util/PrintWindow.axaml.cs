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
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Chronokeep.Database;
using Chronokeep.Helpers;
using Chronokeep.IO.Pdf;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Chronokeep.UI.Util;

/// <summary>
/// Shows a PDF made by Chronokeep and prints it or saves it.
/// </summary>
public partial class PrintWindow : ChronokeepWindow
{
    // The preview is drawn at this many dots per inch, enough to read on screen.
    private const int PreviewDpi = 60;

    private readonly byte[] pdf;
    private readonly string title;
    private readonly string fileName;
    private readonly IdbInterface? database;
    private readonly int pageCount;
    private int previewPage = 0;
    private Bitmap? preview;

    /// <summary>
    /// Finishes once the printers have been found and the first page has been drawn.
    /// </summary>
    internal Task Loaded { get; }

    /// <param name="pdf">The PDF.</param>
    /// <param name="title">What the PDF is, shown in the printer's queue.</param>
    /// <param name="fileName">The name suggested when saving it.</param>
    /// <param name="database">Where to find the folder exports are saved in.</param>
    internal PrintWindow(byte[] pdf, string title, string fileName, IdbInterface? database)
    {
        InitializeComponent();
        ChronokeepInitialize();
        this.pdf = pdf;
        this.title = title;
        this.fileName = fileName;
        this.database = database;
        pageCount = PdfPages.Count(pdf);
        PageLabel.Text = $"Page 1 of {pageCount}";
        Closed += (_, _) => preview?.Dispose();
        Loaded = Task.WhenAll(LoadPrinters(), ShowPage(0));
    }

    /// <summary>
    /// Makes the PDF, then opens the print window over the window a page is in.
    /// </summary>
    /// <param name="from">The page asking to print.</param>
    /// <param name="document">What to print.</param>
    /// <param name="title">What it is, shown in the printer's queue.</param>
    /// <param name="fileName">The name suggested when saving it.</param>
    /// <param name="database">Where to find the folder exports are saved in.</param>
    /// <returns>The window, or null if the PDF couldn't be made.</returns>
    internal static async Task<PrintWindow?> Open(Control from, MigraDoc.DocumentObjectModel.Document document, string title, string fileName, IdbInterface? database)
    {
        byte[] pdf;
        try
        {
            pdf = await Task.Run(() => ResultsPdf.Render(document));
        }
        catch (Exception e)
        {
            Log.E("UI.Util.PrintWindow", $"Unable to make the PDF. {e.Message}");
            DialogBox.AsyncShow("Unable to make the PDF.");
            return null;
        }
        PrintWindow output = new(pdf, title, fileName, database);
        if (TopLevel.GetTopLevel(from) is Window owner)
        {
            _ = output.ShowDialog(owner);
        }
        else
        {
            output.Show();
        }
        return output;
    }

    private async Task LoadPrinters()
    {
        (List<string> printers, string? defaultPrinter) = await Task.Run(Printers.Find);
        PrinterBox.ItemsSource = printers;
        if (printers.Count < 1)
        {
            PrinterBox.PlaceholderText = "No printers found";
            StatusBlock.Text = "No printers were found. You can still save it as a PDF.";
            return;
        }
        PrinterBox.SelectedItem = defaultPrinter ?? printers[0];
        PrintButton.IsEnabled = true;
    }

    private async Task ShowPage(int page)
    {
        previewPage = page;
        PageLabel.Text = $"Page {page + 1} of {pageCount}";
        PreviousPageButton.IsEnabled = page > 0;
        NextPageButton.IsEnabled = page < pageCount - 1;
        try
        {
            byte[] png = await Task.Run(() =>
            {
                using SKBitmap image = PdfPages.Image(pdf, page, PreviewDpi);
                using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
                return data.ToArray();
            });
            // A newer page may have been asked for while this one was drawn.
            if (page != previewPage)
            {
                return;
            }
            Bitmap? old = preview;
            using MemoryStream stream = new(png);
            preview = new Bitmap(stream);
            PreviewImage.Source = preview;
            old?.Dispose();
            PreviewLoading.IsVisible = false;
        }
        catch (Exception e)
        {
            Log.E("UI.Util.PrintWindow", $"Unable to show page {page + 1}. {e.Message}");
            PreviewLoading.Text = "Unable to show a preview.";
        }
    }

    private async void PreviousPage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (previewPage > 0)
            {
                await ShowPage(previewPage - 1);
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.Util.PrintWindow", ex.Message);
        }
    }

    private async void NextPage_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (previewPage < pageCount - 1)
            {
                await ShowPage(previewPage + 1);
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.Util.PrintWindow", ex.Message);
        }
    }

    /// <summary>
    /// The pages typed, or null (and a message saying why) if they aren't pages in the PDF.
    /// </summary>
    internal List<int>? PagesToPrint()
    {
        List<int>? output = Printers.ParsePages(PagesBox.Text, pageCount);
        if (output == null)
        {
            StatusBlock.Text = 1 == pageCount
                ? "There's only 1 page. Leave Pages empty to print it."
                : $"Pages should be like 1-3, 5, between 1 and {pageCount}.";
        }
        return output;
    }

    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (PrinterBox.SelectedItem is not string printer)
            {
                StatusBlock.Text = "Pick a printer.";
                return;
            }
            List<int>? pages = PagesToPrint();
            if (pages == null)
            {
                return;
            }
            int copies = (int)(CopiesBox.Value ?? 1);
            SetWorking(true);
            StatusBlock.Text = "Printing...";
            string problem = await Printers.Print(pdf, printer, copies, pages, title);
            SetWorking(false);
            if (problem.Length > 0)
            {
                StatusBlock.Text = problem;
                return;
            }
            Close();
        }
        catch (Exception ex)
        {
            Log.E("UI.Util.PrintWindow", $"Error printing. {ex.Message}");
            SetWorking(false);
            StatusBlock.Text = "Unable to print.";
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string? path = await PickPdfPath(this, fileName, database);
            if (path != null)
            {
                SaveTo(path);
            }
        }
        catch (Exception ex)
        {
            Log.E("UI.Util.PrintWindow", $"Error saving. {ex.Message}");
            StatusBlock.Text = "Unable to save the PDF.";
        }
    }

    /// <summary>
    /// Saves the PDF to a file.
    /// </summary>
    internal void SaveTo(string path)
    {
        string problem = WritePdf(pdf, path);
        StatusBlock.Text = problem.Length > 0 ? problem : $"Saved to {path}";
    }

    /// <summary>
    /// Makes the PDF, asks where to save it, and saves it, saying where it was saved.
    /// </summary>
    /// <param name="from">The page asking to save.</param>
    /// <param name="document">What to save.</param>
    /// <param name="fileName">The name suggested.</param>
    /// <param name="database">Where to find the folder exports are saved in.</param>
    internal static async Task SavePdf(Control from, MigraDoc.DocumentObjectModel.Document document, string fileName, IdbInterface? database)
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(from);
        if (topLevel == null)
        {
            return;
        }
        string? path = await PickPdfPath(topLevel, fileName, database);
        if (path == null)
        {
            return;
        }
        await SavePdfTo(document, path);
    }

    /// <summary>
    /// Makes the PDF and saves it to a file, saying where it was saved.
    /// </summary>
    internal static async Task SavePdfTo(MigraDoc.DocumentObjectModel.Document document, string path)
    {
        byte[] pdf;
        try
        {
            pdf = await Task.Run(() => ResultsPdf.Render(document));
        }
        catch (Exception e)
        {
            Log.E("UI.Util.PrintWindow", $"Unable to make the PDF. {e.Message}");
            DialogBox.AsyncShow("Unable to make the PDF.");
            return;
        }
        string problem = WritePdf(pdf, path);
        DialogBox.AsyncShow(problem.Length > 0 ? problem : $"Saved to {path}");
    }

    /// <summary>
    /// Asks where to save a PDF, starting in the folder exports are saved in.
    /// </summary>
    /// <returns>The file picked, or null if none was.</returns>
    private static async Task<string?> PickPdfPath(TopLevel topLevel, string fileName, IdbInterface? database)
    {
        IStorageFolder? startingFolder = null;
        try
        {
            string? folder = database?.GetAppSetting(Constants.Settings.DEFAULT_EXPORT_DIR)?.Value;
            if (folder != null)
            {
                startingFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(folder));
            }
        }
        catch
        {
            startingFolder = null;
        }
        IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            FileTypeChoices = [Utils.PdfType],
            SuggestedFileName = fileName,
            SuggestedStartLocation = startingFolder,
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>
    /// Writes a PDF to a file that every user on the computer can open or replace.
    /// </summary>
    /// <returns>Why it couldn't be saved, or an empty string if it was.</returns>
    private static string WritePdf(byte[] pdf, string path)
    {
        string output = "";
        try
        {
            File.WriteAllBytes(path, pdf);
            ProgramFolders.ShareFile(path);
        }
        catch (Exception e)
        {
            Log.E("UI.Util.PrintWindow", $"Unable to save {path}. {e.Message}");
            output = $"Unable to save to {Path.GetFileName(path)}. Check that it isn't open in another program.";
        }
        return output;
    }

    private void SetWorking(bool working)
    {
        PrintButton.IsEnabled = !working && PrinterBox.SelectedItem != null;
        SaveButton.IsEnabled = !working;
        CancelButton.IsEnabled = !working;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override Border? TitleBar()
    {
        return ChronokeepToolBar;
    }
}
