using Avalonia;
using Avalonia.Controls;

namespace OpenRevelare.Gui.Controls;

/// <summary>Keep the right edge of each button row aligned when translations wrap the footer.</summary>
public sealed class DialogActionsPanel : WrapPanel
{
    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        for (int start = 0; start < Children.Count;)
        {
            double width = 0, height = 0;
            int end = start;
            while (end < Children.Count)
            {
                var size = Children[end].DesiredSize;
                if (end > start && width + size.Width > finalSize.Width) break;
                width += size.Width;
                height = Math.Max(height, size.Height);
                end++;
            }

            double x = Math.Max(0, finalSize.Width - width);
            for (int i = start; i < end; i++)
            {
                var child = Children[i];
                child.Arrange(new Rect(x, y, child.DesiredSize.Width, height));
                x += child.DesiredSize.Width;
            }
            y += height;
            start = end;
        }
        return finalSize;
    }
}
