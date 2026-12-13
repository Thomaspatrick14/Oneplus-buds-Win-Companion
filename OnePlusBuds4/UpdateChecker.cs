using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace OnePlusBuds4;

/// <summary>
/// Optional GitHub Releases update checker for Windows.
/// Intentionally left unconfigured (<see cref="ReleasesRepo"/> is empty) so the repository
/// maintainer can fill in their own GitHub "owner/repo" before enabling in-app update checks.
/// Uses standard HttpClient + browser download link only (no scripts or self-modifying binaries
/// to avoid antivirus false positives).
/// </summary>
public static class UpdateChecker
{
    /// <summary>
    /// GitHub "owner/repo" for release checks (e.g. "Thomaspatrick14/Oneplus-buds-Win-Companion").
    /// Leave empty to keep automatic update checks inactive (zero network requests).
    /// </summary>
    public const string ReleasesRepo = "";

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(ReleasesRepo);

    public sealed record UpdateInfo(
        string Version,
        string Tag,
        string Title,
        string SummaryLine,
        string ReleaseUrl,
        string? DownloadUrl);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"OnePlusBuds-Win/{CurrentVersion}");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static string CurrentVersion
    {
        get
        {
            var asm = Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return CleanVersion(plus > 0 ? info[..plus] : info);
            }
            var v = asm.GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "1.2.0";
        }
    }

    private static string StateDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnePlusBuds");

    private static string SkippedTagFile => Path.Combine(StateDir, "update_skipped.txt");
    private static string LastCheckFile => Path.Combine(StateDir, "update_last_check.txt");

    public static string? GetSkippedTag()
    {
        try { return File.Exists(SkippedTagFile) ? File.ReadAllText(SkippedTagFile).Trim() : null; }
        catch { return null; }
    }

    public static void SetSkippedTag(string tag)
    {
        try { Directory.CreateDirectory(StateDir); File.WriteAllText(SkippedTagFile, tag); }
        catch { }
    }

    public static bool ShouldAutoCheck()
    {
        if (!IsConfigured) return false;
        try
        {
            if (File.Exists(LastCheckFile)
                && long.TryParse(File.ReadAllText(LastCheckFile).Trim(), out long unix)
                && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unix < 6 * 3600)
                return false;
        }
        catch { }
        return true;
    }

    public static async Task<UpdateInfo?> CheckLatestAsync(bool manual = false, CancellationToken ct = default)
    {
        if (!IsConfigured) return null;
        if (!manual && !ShouldAutoCheck()) return null;

        var url = $"https://api.github.com/repos/{ReleasesRepo.Trim().Trim('/')}/releases/latest";
        using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(StateDir);
            File.WriteAllText(LastCheckFile, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
        }
        catch { }

        if ((int)resp.StatusCode == 404) return null;
        resp.EnsureSuccessStatusCode();

        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (JsonNode.Parse(text) is not JsonObject obj) return null;

        string tag = obj["tag_name"]?.GetValue<string>() ?? "";
        string htmlUrl = obj["html_url"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(htmlUrl)) return null;

        string remoteVer = CleanVersion(tag);
        if (!IsNewer(remoteVer, CurrentVersion)) return null;
        if (!manual && string.Equals(GetSkippedTag(), tag, StringComparison.OrdinalIgnoreCase)) return null;

        string title = obj["name"]?.GetValue<string>() ?? tag;
        string body = obj["body"]?.GetValue<string>() ?? "";
        string summary = ExtractFirstSummaryLine(body);

        string? assetUrl = null;
        if (obj["assets"] is JsonArray assets)
        {
            foreach (var item in assets)
            {
                if (item is not JsonObject a) continue;
                string name = (a["name"]?.GetValue<string>() ?? "").ToLowerInvariant();
                string dl = a["browser_download_url"]?.GetValue<string>() ?? "";
                if (string.IsNullOrWhiteSpace(dl)) continue;
                if (name.EndsWith(".exe") || (name.EndsWith(".zip") && name.Contains("win")))
                {
                    assetUrl = dl;
                    break;
                }
            }
        }

        return new UpdateInfo(remoteVer, tag, title, summary, htmlUrl, assetUrl);
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private static string ExtractFirstSummaryLine(string body)
    {
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            if (line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("• "))
                line = line[2..].Trim();
            return line;
        }
        return "";
    }

    public static string CleanVersion(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int dash = s.IndexOf('-');
        if (dash > 0) s = s[..dash];
        return s;
    }

    public static bool IsNewer(string remote, string local)
    {
        var r = CleanVersion(remote).Split('.');
        var l = CleanVersion(local).Split('.');
        int count = Math.Max(r.Length, l.Length);
        for (int i = 0; i < count; i++)
        {
            int rv = i < r.Length && int.TryParse(r[i], out int ri) ? ri : 0;
            int lv = i < l.Length && int.TryParse(l[i], out int li) ? li : 0;
            if (rv != lv) return rv > lv;
        }
        return false;
    }
}
