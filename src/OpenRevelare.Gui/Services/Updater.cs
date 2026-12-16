using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenRevelare.Gui.Services;

/// <summary>Only published Film releases in our fork can trigger an application update.</summary>
public static class Updater
{
    public const string Repo = "searobbers/Open-Revelare-Film";
    public const string ReleasesPageUrl = $"https://github.com/{Repo}/releases";
    internal const string ApiUrl = $"https://api.github.com/repos/{Repo}/releases?per_page=100";
    private const string TagPrefix = "film-v";

    public sealed record UpdateInfo(string Version, string ReleaseDate, string DownloadUrl, string Changelog);
    internal readonly record struct CheckResult(bool Succeeded, UpdateInfo? Update);

    /// <summary>
    /// Opens a URL in the user's browser — the C# stand-in for Python's <c>webbrowser.open</c>,
    /// used by the update notice's 前往下载 button. Silent on failure: a missing browser must not
    /// take down the dialog that offered the link.
    /// </summary>
    public static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    // Keep startup failures silent, but distinguish them from "up to date" on a manual check.
    internal static async Task<CheckResult> CheckAsync(string currentVersion, int timeoutSec = 6)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(timeoutSec)
        };
        return await CheckAsync(http, currentVersion);
    }

    internal static async Task<CheckResult> CheckAsync(HttpClient http, string currentVersion)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            request.Headers.UserAgent.ParseAdd($"Open-Revelare-Film/{currentVersion}");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode ||
                JsonNode.Parse(await response.Content.ReadAsStringAsync()) is not JsonArray releases)
                return default;

            UpdateInfo? best = null;
            foreach (var entry in releases)
            {
                if (entry is not JsonObject release || release["draft"]?.GetValue<bool>() != false ||
                    release["prerelease"]?.GetValue<bool>() != false) continue;
                string tag = release["tag_name"]?.GetValue<string>() ?? "";
                if (!tag.StartsWith(TagPrefix, StringComparison.Ordinal)) continue;
                string version = tag[TagPrefix.Length..];
                if (!Version.TryParse(version, out var parsed) || parsed.Build < 0 ||
                    parsed.ToString() != version || Compare(version, best?.Version ?? currentVersion) <= 0)
                    continue;

                string date = release["published_at"]?.GetValue<string>() ?? "";
                best = new UpdateInfo(version, date.Length >= 10 ? date[..10] : date,
                    PlatformAssetUrl(release, tag), MarkdownToText(release["body"]?.GetValue<string>() ?? ""));
            }
            return new CheckResult(true, best);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                                   System.Text.Json.JsonException or InvalidOperationException)
        {
            return default;
        }
    }

    private static string PlatformAssetUrl(JsonObject release, string tag)
    {
        var page = $"{ReleasesPageUrl}/tag/{tag}";
        if (release["assets"] is not JsonArray assets) return page;
        string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x86_64";
        string suffix = OperatingSystem.IsMacOS() ? $"-{arch}.dmg"
            : OperatingSystem.IsLinux() ? $"-{arch}.AppImage" : "-setup.exe";
        string name = $"Open-Revelare-Film-{tag[TagPrefix.Length..]}{suffix}";
        // Derive the target from the known repository, not an arbitrary URL in the response.
        return assets.Any(a => a?["name"]?.GetValue<string>() == name)
            ? $"{ReleasesPageUrl}/download/{tag}/{name}" : page;
    }

    /// <summary>
    /// Minimal Markdown→text for a release body. The notice is a plain TextBlock with no
    /// renderer, so <c>### macOS 首次打开</c> and <c>**Beta**</c> would otherwise reach the user
    /// as punctuation. A de-emphasiser, not a parser: it handles the marks this project's release
    /// notes actually use and leaves everything else — links included — legible as written.
    /// </summary>
    private static string MarkdownToText(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\r\n", "\n");
        s = Regex.Replace(s, @"^\s{0,3}#{1,6}\s*", "", RegexOptions.Multiline);   // ### heading
        s = Regex.Replace(s, @"^\s{0,3}>\s?", "", RegexOptions.Multiline);        // > quote
        s = Regex.Replace(s, @"(\*\*|__)(.+?)\1", "$2", RegexOptions.Singleline); // **bold**
        s = Regex.Replace(s, "`([^`]*)`", "$1");                                  // `code`
        // Trim, and never let more than one blank line through: release authors write their notes
        // for a page with margins, and the notice is a dialog that has to stay one screen.
        return Regex.Replace(s.Trim(), @"\n{3,}", "\n\n");
    }

    /// <summary>Compare dotted versions (including four-part hotfixes) component-wise. &gt;0 when a is newer.</summary>
    internal static int Compare(string a, string b)
    {
        int[] pa = Parse(a), pb = Parse(b);
        int n = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < n; i++)
        {
            int va = i < pa.Length ? pa[i] : 0, vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static int[] Parse(string v)
    {
        string[] parts = v.Trim().Split('.');
        var outp = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i], out outp[i]);
        return outp;
    }
}
