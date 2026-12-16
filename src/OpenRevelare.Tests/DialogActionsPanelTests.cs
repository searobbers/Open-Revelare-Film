using Avalonia;
using Avalonia.Controls;
using OpenRevelare.Gui.Views;
using Xunit;

namespace OpenRevelare.Tests;

public class DialogActionsPanelTests
{
    [Theory]
    [InlineData(false, 220, 0)]
    [InlineData(true, 320, 0)]
    [InlineData(true, 220, 40)]
    public void Optional_actions_and_wrapped_rows_keep_the_primary_button_on_the_right(
        bool showMiddle, int availableWidth, int primaryTop)
    {
        static Button ActionButton() => new() { Width = 80, Height = 32, Margin = new Thickness(8, 8, 0, 0) };
        var cancel = ActionButton();
        var middle = ActionButton();
        middle.IsVisible = showMiddle;
        var primary = ActionButton();
        var panel = DialogLayout.Actions(cancel, middle, primary);

        panel.Measure(new Size(availableWidth, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, availableWidth, panel.DesiredSize.Height));

        Assert.Equal(availableWidth, primary.Bounds.Right);
        Assert.Equal(cancel.Bounds.Y + primaryTop, primary.Bounds.Y);
        Assert.Equal(cancel.Bounds.Height, primary.Bounds.Height);
        if (showMiddle)
        {
            Assert.Equal(cancel.Bounds.Y, middle.Bounds.Y);
            Assert.Equal(8, middle.Bounds.Left - cancel.Bounds.Right);
            if (primaryTop > 0) Assert.Equal(primary.Bounds.Right, middle.Bounds.Right);
        }
        else Assert.Equal(8, primary.Bounds.Left - cancel.Bounds.Right);
    }
}
