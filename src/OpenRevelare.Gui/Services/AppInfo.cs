using System.Reflection;

namespace OpenRevelare.Gui.Services;

/// <summary>The GUI project version drives the About dialog, installer and Film update check.</summary>
public static class AppInfo
{
    public static string Version =>
        FormatVersion(Assembly.GetExecutingAssembly().GetName().Version);

    internal static string FormatVersion(Version? version) =>
        version?.ToString(version.Revision > 0 ? 4 : 3) ?? "0.0.0";
}
