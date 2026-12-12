using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Chronokeep.Test.UI.Infrastructure;
using Chronokeep.UI.MainPages;

namespace Chronokeep.Test.UI
{
    /// <summary>
    /// A button without a background only reacts to the mouse over what's in it, so one that loses its background
    /// while the mouse is over it flickers.
    /// </summary>
    public class LinkHoverTests : UiTestBase
    {
        [AvaloniaTheory]
        [InlineData("About", "HelpDocsButton")]
        [InlineData("About", "LatestReleaseBtn")]
        [InlineData("Timing", "WebButton")]
        public void Links_react_to_the_mouse_everywhere(string pageName, string linkName)
        {
            AddEvent(makeCurrent: true);
            UserControl page = "About" == pageName ? new AboutPage(MainWindow, Db) : new TimingPage(MainWindow, Db);
            Window window = Host(page);
            window.Width = 1200;
            window.Height = 900;
            HyperlinkButton link = Find<HyperlinkButton>(page, linkName);
            foreach (Visual parent in link.GetSelfAndVisualAncestors())
            {
                parent.IsVisible = true;
            }
            link.BringIntoView();
            Pump();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Point corner = link.TranslatePoint(new Point(0, 0), window)!.Value;
            Assert.True(link.Bounds is { Width: > 20, Height: > 10 });

            List<string> missed = [];
            for (double y = 2; y < link.Bounds.Height - 1; y += 3)
            {
                for (double x = 2; x < link.Bounds.Width - 1; x += 3)
                {
                    window.MouseMove(corner + new Point(x, y));
                    Pump();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    if (!link.IsPointerOver) missed.Add($"{x},{y}");
                }
            }

            Assert.True(0 == missed.Count, $"{missed.Count} places in the {link.Bounds.Width:F0}x{link.Bounds.Height:F0} link didn't react.");
        }
    }
}
