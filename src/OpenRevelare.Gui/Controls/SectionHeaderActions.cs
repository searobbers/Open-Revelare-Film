using Avalonia;
using Avalonia.Controls;

namespace OpenRevelare.Gui.Controls;

/// <summary>Places independent action buttons beside a section's disclosure glyph.</summary>
public sealed class SectionHeaderActions : AvaloniaObject
{
    public static readonly AttachedProperty<Control?> ContentProperty =
        AvaloniaProperty.RegisterAttached<SectionHeaderActions, Expander, Control?>("Content");

    public static Control? GetContent(Expander expander) => expander.GetValue(ContentProperty);
    public static void SetContent(Expander expander, Control? value) => expander.SetValue(ContentProperty, value);
}
