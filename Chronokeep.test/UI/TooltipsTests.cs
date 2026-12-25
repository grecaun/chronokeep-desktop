using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Chronokeep.Test.UI.Infrastructure;

namespace Chronokeep.Test.UI
{
    /// <summary>How every tooltip in the program shows.</summary>
    public class TooltipsTests : UiTestBase
    {
        private static Button ButtonWithTip(string name, double width = 120)
        {
            Button output = new() { Name = name, Content = name, Width = width, Height = 30, HorizontalAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(output, $"What {name} does.");
            return output;
        }

        // Two buttons, one right under the other, with tooltips that open by themselves.
        private (TopLevel Window, Button Upper, Button Lower) TwoButtons()
        {
            Button upper = ButtonWithTip("Upper"), lower = ButtonWithTip("Lower", 400);
            Window window = Host(new StackPanel { Margin = new Thickness(0, 200, 0, 0), Children = { upper, lower } });
            ToolTip.SetServiceEnabled(window, true);
            return (window, upper, lower);
        }

        [AvaloniaTheory]
        [InlineData(VerticalAlignment.Top)]
        [InlineData(VerticalAlignment.Center)]
        [InlineData(VerticalAlignment.Bottom)]
        public void They_are_below_or_above_when_there_is_no_room(VerticalAlignment place)
        {
            Button button = ButtonWithTip("Button");
            button.VerticalAlignment = place;
            Host(button);

            Rect tip = AreaOfTip(button), area = AreaOf(button);
            Assert.True(place == VerticalAlignment.Bottom ? tip.Bottom <= area.Top : tip.Top >= area.Bottom, $"The tooltip is at {tip}, and the button at {area}.");
            Assert.Equal(area.Center.X, tip.Center.X, 1.0);
        }

        [AvaloniaTheory]
        [InlineData(HorizontalAlignment.Left)]
        [InlineData(HorizontalAlignment.Right)]
        public void They_stay_on_the_screen_at_its_sides(HorizontalAlignment side)
        {
            Button button = ButtonWithTip("Button", 30);
            button.HorizontalAlignment = side;
            ToolTip.SetTip(button, "A tooltip that's a lot wider than the button that it's for.");
            Host(button);

            Assert.False(AreaOfTip(button).Intersects(AreaOf(button)));
        }

        [AvaloniaFact]
        public void One_on_something_wide_lines_up_with_the_mouse()
        {
            Button row = ButtonWithTip("Row", 1200);
            Window window = Host(row);
            Rect area = AreaOf(row);
            window.MouseMove(new Point(area.X + 200, area.Center.Y));
            ToolTip.SetIsOpen(row, true);
            Pump();

            Rect tip = AreaOf(Assert.Single(window.GetVisualDescendants().OfType<ToolTip>()));
            Assert.Equal(area.X + 200, tip.Center.X, 1.0);
            Assert.True(tip.Top >= area.Bottom);
        }

        [AvaloniaFact]
        public async Task The_next_one_waits_too()
        {
            (TopLevel window, Button upper, Button lower) = TwoButtons();
            window.MouseMove(AreaOf(upper).Center);
            Assert.False(ToolTip.GetIsOpen(upper));
            await WaitUntil(() => ToolTip.GetIsOpen(upper), because: "the first tooltip");

            // On the end of the button, which the first tooltip doesn't cover.
            window.MouseMove(new Point(AreaOf(lower).X + 2, AreaOf(lower).Center.Y));
            Assert.False(ToolTip.GetIsOpen(lower));
            await WaitUntil(() => ToolTip.GetIsOpen(lower), because: "the next tooltip");
        }

        [AvaloniaFact]
        public async Task One_over_another_control_lets_it_be_clicked()
        {
            (TopLevel window, Button upper, Button lower) = TwoButtons();
            bool clicked = false;
            lower.Click += (_, _) => clicked = true;
            window.MouseMove(AreaOf(upper).Center);
            await WaitUntil(() => ToolTip.GetIsOpen(upper), because: "the tooltip");
            Pump();
            Point target = AreaOf(lower).Center;
            Assert.True(AreaOf(Assert.Single(window.GetVisualDescendants().OfType<ToolTip>())).Contains(target));

            window.MouseMove(target);
            Pump();
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            Pump();

            Assert.False(ToolTip.GetIsOpen(upper));
            Assert.True(clicked);
        }
    }
}
