using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Chronokeep.IO.HtmlTemplates;
using Chronokeep.IO.HtmlTemplates.Printables;
using Chronokeep.IO.Pdf;
using Chronokeep.Objects;
using Chronokeep.Test.Logic;
using Chronokeep.Test.MemStore;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.Util;

namespace Chronokeep.Test.UI
{
    /// <summary>Reading what's typed in the print window and what CUPS says about printers.</summary>
    public class PrinterTests
    {
        [Theory]
        [InlineData("", 3, new[] { 1, 2, 3 })]
        [InlineData("  ", 2, new[] { 1, 2 })]
        [InlineData("2", 3, new[] { 2 })]
        [InlineData("1-2, 4", 5, new[] { 1, 2, 4 })]
        [InlineData("3,1-2,2", 4, new[] { 1, 2, 3 })]
        [InlineData(" 2 - 3 ", 3, new[] { 2, 3 })]
        public void Pages_typed_are_read(string text, int pageCount, int[] expected)
        {
            Assert.Equal(expected, Printers.ParsePages(text, pageCount));
        }

        [Theory]
        [InlineData("4", 3)]
        [InlineData("0", 3)]
        [InlineData("3-1", 3)]
        [InlineData("1-2-3", 3)]
        [InlineData("a", 3)]
        [InlineData("-2", 3)]
        [InlineData(",", 3)]
        public void Pages_that_arent_in_the_document_are_refused(string text, int pageCount)
        {
            Assert.Null(Printers.ParsePages(text, pageCount));
        }

        [Fact]
        public void Lp_prints_every_page_by_default()
        {
            Assert.Equal(
                ["-d", "Office", "-n", "1", "-t", "Results", "-o", "fit-to-page", "/tmp/r.pdf"],
                Printers.LpArguments("Office", 1, [1, 2, 3], 3, "Results", "/tmp/r.pdf"));
        }

        [Fact]
        public void Lp_prints_the_pages_and_copies_asked_for()
        {
            Assert.Equal(
                ["-d", "Office", "-n", "2", "-t", "Results", "-o", "fit-to-page", "-o", "collate=true", "-o", "page-ranges=1,3", "/tmp/r.pdf"],
                Printers.LpArguments("Office", 2, [1, 3], 3, "Results", "/tmp/r.pdf"));
        }

        [Fact]
        public void Cups_printers_and_the_default_are_read()
        {
            (List<string> printers, string? defaultPrinter) = Printers.ParseLpstat("Office_Laser\nFinish_Line\n\n", "system default destination: Finish_Line\n");

            Assert.Equal(["Office_Laser", "Finish_Line"], printers);
            Assert.Equal("Finish_Line", defaultPrinter);
        }

        [Fact]
        public void Cups_with_no_default_or_no_printers()
        {
            Assert.Null(Printers.ParseLpstat("Office_Laser\n", "no system default destination\n").Default);
            Assert.Empty(Printers.ParseLpstat("", "").Printers);
        }
    }

    /// <summary>The print window, with a real PDF made by Chronokeep.</summary>
    public class PrintWindowTests : UiTestBase
    {
        private static byte[] ThreePagePdf()
        {
            Event e = PrintableData.TheEvent();
            List<TimeResult> list = [.. Enumerable.Range(1, 120).Select(i => PrintableData.R($"{i}", $"Runner Number{i}", place: i))];
            var (results, dnf) = PrintableResults.Overall(list, e, []);
            return ResultsPdf.Render(ResultsPdf.Overall(e, results, dnf));
        }

        private async Task<PrintWindow> Open(byte[] pdf)
        {
            PrintWindow window = Show(new PrintWindow(pdf, "Spring Run Results", "Spring-Run-Results.pdf", Db));
            await window.Loaded;
            Pump();
            return window;
        }

        [AvaloniaFact]
        public async Task It_shows_the_first_page_and_can_go_through_the_others()
        {
            byte[] pdf = ThreePagePdf();
            int pages = PdfPages.Count(pdf);
            PrintWindow window = await Open(pdf);

            Assert.Equal($"Page 1 of {pages}", Find<TextBlock>(window, "PageLabel").Text);
            Assert.NotNull(Find<Image>(window, "PreviewImage").Source);
            Assert.False(Find<Button>(window, "PreviousPageButton").IsEnabled);

            Click(Find<Button>(window, "NextPageButton"));
            await WaitUntil(() => Find<TextBlock>(window, "PageLabel").Text == $"Page 2 of {pages}", because: "the next page");
            Assert.True(Find<Button>(window, "PreviousPageButton").IsEnabled);
        }

        [AvaloniaFact]
        public async Task Pages_that_arent_in_the_pdf_say_so()
        {
            byte[] pdf = ThreePagePdf();
            int pages = PdfPages.Count(pdf);
            PrintWindow window = await Open(pdf);
            Find<TextBox>(window, "PagesBox").Text = $"{pages + 1}";

            Assert.Null(window.PagesToPrint());

            Assert.Equal($"Pages should be like 1-3, 5, between 1 and {pages}.", Find<TextBlock>(window, "StatusBlock").Text);
        }

        [AvaloniaFact]
        public async Task Saving_writes_the_pdf()
        {
            byte[] pdf = ThreePagePdf();
            PrintWindow window = await Open(pdf);
            string path = Path.Combine(Path.GetDirectoryName(DbPath)!, "results.pdf");

            window.SaveTo(path);

            Assert.Equal(pdf, File.ReadAllBytes(path));
            Assert.Equal($"Saved to {path}", Find<TextBlock>(window, "StatusBlock").Text);
        }
    }

    /// <summary>The margins and size of the web server's printable certificates.</summary>
    public class CertificateSettingsTests : UiTestBase
    {
        public override void Dispose()
        {
            HtmlPrintableTemplate.TopMargin = 0;
            HtmlPrintableTemplate.LeftMargin = 0;
            HtmlPrintableTemplate.Scale = 1.0;
            base.Dispose();
        }

        [AvaloniaFact]
        public void Saved_settings_are_kept_and_the_certificates_are_made_again()
        {
            PrintSettingsWindow window = Show(new PrintSettingsWindow(Db, MainWindow));
            Find<TextBox>(window, "TopMarginBox").Text = "12";
            Find<TextBox>(window, "LeftMarginBox").Text = "8";
            Find<TextBox>(window, "ScalingBox").Text = (1.5).ToString();
            int refreshes = MainWindow.NetworkUpdateResultsCalls;

            Click(Find<Button>(window, "SaveButton"));

            Assert.Equal(refreshes + 1, MainWindow.NetworkUpdateResultsCalls);
            HtmlPrintableTemplate.TopMargin = 0;
            HtmlPrintableTemplate.LeftMargin = 0;
            HtmlPrintableTemplate.Scale = 1.0;
            // The same as starting the program again, when they come from what was saved.
            PrintSettingsWindow.LoadSettings(MemStoreTestBase.CreateStore(SavedDb));
            Assert.Equal((12, 8, 1.5), (HtmlPrintableTemplate.TopMargin, HtmlPrintableTemplate.LeftMargin, HtmlPrintableTemplate.Scale));
        }

        [AvaloniaFact]
        public void Settings_that_were_never_saved_keep_the_defaults()
        {
            PrintSettingsWindow.LoadSettings(Db);

            Assert.Equal((0, 0, 1.0), (HtmlPrintableTemplate.TopMargin, HtmlPrintableTemplate.LeftMargin, HtmlPrintableTemplate.Scale));
        }
    }
}
