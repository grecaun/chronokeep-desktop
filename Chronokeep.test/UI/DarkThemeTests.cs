using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Chronokeep.Test.UI.Infrastructure;

namespace Chronokeep.Test.UI
{
    public class DarkThemeTests : UiTestBase
    {
        private static Color? ColorOf(IBrush? brush) => (brush as ISolidColorBrush)?.Color;

        [AvaloniaFact]
        public void The_accent_is_the_computers_with_white_on_it()
        {
            Application app = Application.Current!;
            ThemeVariant? was = app.RequestedThemeVariant;
            try
            {
                App.KeepAccentBright(app);
                app.RequestedThemeVariant = ThemeVariant.Dark;
                ToggleButton toggle = new() { Content = "Draw", IsChecked = true };
                CheckBox box = new() { IsChecked = true };
                ToggleSwitch onOff = new() { IsChecked = true };
                HyperlinkButton link = new() { Content = "Link" };
                Host(new StackPanel { Children = { toggle, box, onOff, link } });
                // The background fades in.
                foreach (ContentPresenter x in toggle.GetVisualDescendants().OfType<ContentPresenter>())
                {
                    x.Transitions = null;
                }
                Pump();

                Color accent = app.PlatformSettings!.GetColorValues().AccentColor1;
                ContentPresenter face = toggle.GetVisualDescendants().OfType<ContentPresenter>().First();
                Assert.Equal((accent, Colors.White), (ColorOf(face.Background), ColorOf(face.Foreground)));
                Assert.Contains(box.GetVisualDescendants().OfType<Border>(), x => ColorOf(x.Background) == accent);
                Assert.Contains(onOff.GetVisualDescendants().OfType<Border>(), x => ColorOf(x.Background) == accent);
                Assert.Contains(onOff.GetVisualDescendants().OfType<Ellipse>(), x => ColorOf(x.Fill) == Colors.White);
                Assert.Contains(link.GetVisualDescendants().OfType<ContentPresenter>(), x => ColorOf(x.Foreground) == accent);
            }
            finally
            {
                app.RequestedThemeVariant = was;
                app.Resources.Remove("SystemAccentColorLight2");
                app.Resources.Remove("SystemAccentColorLight3");
            }
        }

        [AvaloniaFact]
        public void A_selected_table_row_uses_the_accent_in_both_themes()
        {
            Application app = Application.Current!;
            ThemeVariant? was = app.RequestedThemeVariant;
            try
            {
                foreach ((ThemeVariant theme, string color) in new[] { (ThemeVariant.Dark, "SystemAccentColor"), (ThemeVariant.Light, "SystemAccentColorLight1") })
                {
                    app.RequestedThemeVariant = theme;
                    ListBox table = new() { ItemsSource = new[] { "One", "Two" }, SelectedIndex = 1 };
                    table.Classes.Add("columns");
                    Host(table);

                    ContentPresenter row = table.ContainerFromIndex(1)!.GetVisualDescendants().OfType<ContentPresenter>().First();
                    Assert.True(app.TryGetResource(color, theme, out object? accent));
                    Assert.Equal((Color)accent!, ColorOf(row.Background));
                }
            }
            finally
            {
                app.RequestedThemeVariant = was;
            }
        }

        [AvaloniaFact]
        public void Disabled_controls_can_be_read_in_both_themes()
        {
            Application app = Application.Current!;
            ThemeVariant? was = app.RequestedThemeVariant;
            try
            {
                foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = theme;
                    Control[] controls = [new Button { Content = "Edit" }, new TextBox { Text = "Name" }, new ComboBox(), new ToggleSwitch(), new CalendarDatePicker()];
                    StackPanel panel = new() { IsEnabled = false };
                    panel.Children.AddRange(controls);
                    Host(panel);

                    // The theme greys them out by itself, so fading them as well makes them too faint.
                    Assert.All(controls.SelectMany(x => x.GetVisualDescendants().OfType<TextBox>().Append(x)), x => Assert.Equal(1, x.Opacity));
                    Assert.True(app.TryGetResource("ForegroundBrush", theme, out object? normal));
                    ContentPresenter face = controls[0].GetVisualDescendants().OfType<ContentPresenter>().First();
                    Assert.NotEqual(ColorOf((IBrush)normal!), ColorOf(face.Foreground));
                }
            }
            finally
            {
                app.RequestedThemeVariant = was;
            }
        }
    }
}
