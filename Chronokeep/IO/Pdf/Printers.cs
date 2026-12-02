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

using Chronokeep.Helpers;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace Chronokeep.IO.Pdf
{
    /// <summary>
    /// Finds the computer's printers and prints PDFs to them. macOS and Linux print through CUPS, which prints
    /// PDFs as they are. Windows can't print a PDF without a program to open it, so each page is turned into an
    /// image and printed with Windows' printing.
    /// </summary>
    internal static class Printers
    {
        // Pages are drawn at this many dots per inch when printing on Windows.
        private const int PrintDpi = 300;

        /// <summary>
        /// The printers on this computer.
        /// </summary>
        /// <returns>The printers' names and the default printer, if there is one.</returns>
        internal static (List<string> Printers, string? Default) Find()
        {
            List<string> printers = [];
            string? defaultPrinter = null;
            try
            {
                if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
                {
                    foreach (string printer in PrinterSettings.InstalledPrinters)
                    {
                        printers.Add(printer);
                    }
                    PrinterSettings settings = new();
                    if (settings.IsDefaultPrinter && printers.Contains(settings.PrinterName))
                    {
                        defaultPrinter = settings.PrinterName;
                    }
                }
                else
                {
                    (printers, defaultPrinter) = ParseLpstat(Run("lpstat", ["-e"]), Run("lpstat", ["-d"]));
                    if (printers.Count < 1)
                    {
                        // Older CUPS doesn't have -e, -a lists each printer that's taking jobs.
                        (printers, defaultPrinter) = ParseLpstat(
                            string.Join('\n', Run("lpstat", ["-a"]).Split('\n').Select(line => line.Split(' ')[0])),
                            Run("lpstat", ["-d"]));
                    }
                }
            }
            catch (Exception e)
            {
                Log.E("IO.Pdf.Printers", $"Unable to find printers. {e.Message}");
            }
            return (printers, defaultPrinter);
        }

        /// <summary>
        /// Reads what CUPS says the printers are.
        /// </summary>
        /// <param name="printerList">lpstat's list of printers, one on each line.</param>
        /// <param name="defaultLine">lpstat -d, "system default destination: NAME" when there's a default.</param>
        /// <returns>The printers and the default printer, if there is one.</returns>
        internal static (List<string> Printers, string? Default) ParseLpstat(string printerList, string defaultLine)
        {
            List<string> printers = [.. printerList.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).Distinct()];
            string? defaultPrinter = null;
            const string marker = "system default destination:";
            int index = defaultLine.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                string name = defaultLine[(index + marker.Length)..].Trim();
                if (printers.Contains(name))
                {
                    defaultPrinter = name;
                }
            }
            return (printers, defaultPrinter);
        }

        /// <summary>
        /// Reads the pages to print, like "1-3, 5". Nothing typed means every page.
        /// </summary>
        /// <param name="text">The pages typed.</param>
        /// <param name="pageCount">How many pages there are.</param>
        /// <returns>The page numbers, starting at 1, in order without repeats. Null if what's typed isn't a list of pages in the document.</returns>
        internal static List<int>? ParsePages(string? text, int pageCount)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return [.. Enumerable.Range(1, pageCount)];
            }
            SortedSet<int> pages = [];
            foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] ends = part.Split('-', StringSplitOptions.TrimEntries);
                if (ends.Length > 2
                    || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first)
                    || first < 1)
                {
                    return null;
                }
                int last = first;
                if (2 == ends.Length && !int.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out last))
                {
                    return null;
                }
                if (last < first || last > pageCount)
                {
                    return null;
                }
                for (int page = first; page <= last; page++)
                {
                    pages.Add(page);
                }
            }
            return pages.Count > 0 ? [.. pages] : null;
        }

        /// <summary>
        /// The lp command that prints a PDF on macOS and Linux.
        /// </summary>
        internal static List<string> LpArguments(string printer, int copies, List<int> pages, int pageCount, string title, string path)
        {
            List<string> output = ["-d", printer, "-n", copies.ToString(CultureInfo.InvariantCulture), "-t", title, "-o", "fit-to-page"];
            if (copies > 1)
            {
                output.AddRange(["-o", "collate=true"]);
            }
            if (pages.Count < pageCount)
            {
                output.AddRange(["-o", $"page-ranges={string.Join(',', pages)}"]);
            }
            output.Add(path);
            return output;
        }

        /// <summary>
        /// Prints a PDF.
        /// </summary>
        /// <param name="pdf">The PDF.</param>
        /// <param name="printer">The printer's name.</param>
        /// <param name="copies">How many copies, each with every page in order.</param>
        /// <param name="pages">The pages to print, starting at 1.</param>
        /// <param name="title">The name the print job shows in the printer's queue.</param>
        /// <returns>Why it couldn't be printed, or an empty string if it was sent to the printer.</returns>
        internal static async Task<string> Print(byte[] pdf, string printer, int copies, List<int> pages, string title)
        {
            string output = "";
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    await Task.Run(() =>
                    {
                        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
                        {
                            PrintWindows(pdf, printer, copies, pages, title);
                        }
                    });
                }
                else
                {
                    output = await PrintCups(pdf, printer, copies, pages, title);
                }
            }
            catch (Exception e)
            {
                Log.E("IO.Pdf.Printers", $"Unable to print to {printer}. {e.Message}");
                output = $"Unable to print to {printer}. {e.Message}";
            }
            return output;
        }

        private static async Task<string> PrintCups(byte[] pdf, string printer, int copies, List<int> pages, string title)
        {
            string output = "";
            string path = Path.Combine(Path.GetTempPath(), $"chronokeep-print-{Guid.NewGuid():N}.pdf");
            await File.WriteAllBytesAsync(path, pdf);
            try
            {
                using Process lp = new();
                lp.StartInfo.FileName = "lp";
                lp.StartInfo.UseShellExecute = false;
                lp.StartInfo.RedirectStandardError = true;
                lp.StartInfo.RedirectStandardOutput = true;
                foreach (string argument in LpArguments(printer, copies, pages, PdfPages.Count(pdf), title, path))
                {
                    lp.StartInfo.ArgumentList.Add(argument);
                }
                lp.Start();
                Task<string> errors = lp.StandardError.ReadToEndAsync();
                await lp.StandardOutput.ReadToEndAsync();
                await lp.WaitForExitAsync();
                // lp has sent the file to the printer's queue by the time it's done, so the file can go.
                if (0 != lp.ExitCode)
                {
                    string problem = (await errors).Trim();
                    Log.E("IO.Pdf.Printers", $"lp exited with {lp.ExitCode}. {problem}");
                    output = $"Unable to print to {printer}. {problem}".Trim();
                }
            }
            finally
            {
                File.Delete(path);
            }
            return output;
        }

        [SupportedOSPlatform("windows6.1")]
        private static void PrintWindows(byte[] pdf, string printer, int copies, List<int> pages, string title)
        {
            // Each copy gets every page in order.
            List<int> toPrint = [];
            for (int copy = 0; copy < copies; copy++)
            {
                toPrint.AddRange(pages);
            }
            int next = 0;
            using PrintDocument document = new();
            document.DocumentName = title;
            document.PrinterSettings.PrinterName = printer;
            // Without this Windows shows its own "Printing page" window.
            document.PrintController = new StandardPrintController();
            document.PrintPage += (_, e) =>
            {
                using SKBitmap page = PdfPages.Image(pdf, toPrint[next] - 1, PrintDpi);
                using SKData png = page.Encode(SKEncodedImageFormat.Png, 100);
                using MemoryStream stream = new(png.ToArray());
                using System.Drawing.Image image = System.Drawing.Image.FromStream(stream);
                // Bounds are in hundredths of an inch, and drawing starts at the edge of what the printer can print.
                float paperWidth = e.PageBounds.Width;
                float paperHeight = e.PageBounds.Height;
                float imageWidth = page.Width * 100f / PrintDpi;
                float imageHeight = page.Height * 100f / PrintDpi;
                float scale = Math.Min(1f, Math.Min(paperWidth / imageWidth, paperHeight / imageHeight));
                float width = imageWidth * scale;
                float height = imageHeight * scale;
                float x = ((paperWidth - width) / 2) - e.PageSettings.HardMarginX;
                float y = ((paperHeight - height) / 2) - e.PageSettings.HardMarginY;
                e.Graphics!.DrawImage(image, x, y, width, height);
                next++;
                e.HasMorePages = next < toPrint.Count;
            };
            document.Print();
        }

        /// <summary>
        /// Runs a program and returns what it printed. A program that can't be run gives an empty string.
        /// </summary>
        private static string Run(string program, List<string> arguments)
        {
            string output = "";
            try
            {
                using Process process = new();
                process.StartInfo.FileName = program;
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                foreach (string argument in arguments)
                {
                    process.StartInfo.ArgumentList.Add(argument);
                }
                process.Start();
                output = process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                if (!process.WaitForExit(5000))
                {
                    process.Kill();
                    output = "";
                }
            }
            catch (Exception e)
            {
                Log.D("IO.Pdf.Printers", $"Unable to run {program}. {e.Message}");
            }
            return output;
        }
    }
}
