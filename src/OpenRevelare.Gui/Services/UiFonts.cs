using Avalonia.Media;

namespace OpenRevelare.Gui.Services;

internal static class UiFonts
{
    internal static FontFamily Interface { get; } = OperatingSystem.IsMacOS()
        ? FontFamily.Default : new("Inter, Segoe UI, Microsoft YaHei, sans-serif");

    internal static FontFamily Monospace { get; } = OperatingSystem.IsMacOS()
        ? new("Menlo, PingFang SC, monospace") : new("Consolas, Cascadia Code, DejaVu Sans Mono, Microsoft YaHei, monospace");
}
