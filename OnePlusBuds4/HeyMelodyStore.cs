using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace OnePlusBuds4;

public enum HeyMelodyRegion
{
    CN = 0,
    IN = 1,
    SG = 2,
    EU = 3,
    US = 4
}

public sealed record HeyMelodyAsset(string Url, string? Sha256, long Bytes)
{
    public string SizeText => HeyMelodyStoreClient.FormatBytes(Bytes);
}

public sealed record HeyMelodyTheme(
    long Id,
    int ThemeId,
    string ProductId,
    int Color,
    string Title,
    string Summary,
    bool IsStatic,
    string? PreviewImageUrl,
    HeyMelodyAsset? Anim,
    HeyMelodyAsset? DarkAnim,
    HeyMelodyAsset? Preview,
    HeyMelodyAsset? Tone)
{
    public string GetDisplayName(bool ru) => string.IsNullOrWhiteSpace(Title)
        ? (ru ? $"Тема {ThemeId}" : $"Theme {ThemeId}")
        : HeyMelodyStoreClient.LocalizeTitle(Title, ru);

    public string DisplayName => GetDisplayName(false);

    public string FolderName
    {
        get
        {
            string slug = HeyMelodyStoreClient.Slug(Title);
            return $"{ProductId.ToUpperInvariant()}_c{Color}_t{ThemeId}_{(string.IsNullOrEmpty(slug) ? "theme" : slug)}";
        }
    }

    public long TotalBytes =>
        (Anim?.Bytes ?? 0) + (DarkAnim?.Bytes ?? 0) + (Preview?.Bytes ?? 0) + (Tone?.Bytes ?? 0);

    public bool HasAnim => Anim != null || DarkAnim != null;
}

public sealed record HeyMelodyThemePackInfo(
    string FolderPath,
    string FolderName,
    string VideoPath,
    bool IsNightVideo,
    uint BackgroundHex,
    bool IsLightCard,
    bool HasInitState,
    double InitStartSec,
    double InitEndSec,
    bool HasReadyState,
    double ReadyStartSec,
    double ReadyEndSec,
    double ReadyLoopSec,
    double ConnectedStartSec,
    double ConnectedEndSec,
    bool IsBgVideoTheme,
    string? ConnectedBudsPath,
    string? ConnectedBoxPath,
    string? DisconnectedPath);

/// <summary>
/// Client & installer for the official HeyMelody IoT theme catalog
/// (v1/earphone/personalize/list_theme & list_series_theme).
/// Stores extracted packs in %APPDATA%\OnePlusBuds\Themes\.
/// </summary>
public static class HeyMelodyStoreClient
{
    private static readonly ConcurrentDictionary<string, byte> AutoAttempted = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> AutoInFlight = new(StringComparer.OrdinalIgnoreCase);
    private const string Channel = "2";
    private const string VersionCode = "117006005";

    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true })
    {
        Timeout = TimeSpan.FromSeconds(45)
    };

    public static string ThemesRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnePlusBuds", "Themes");

    public static string HostFor(HeyMelodyRegion r) => r switch
    {
        HeyMelodyRegion.CN => "https://iot-earbuds-cn.heytapmobi.com/",
        HeyMelodyRegion.IN => "https://iot-earbuds-in.allawnos.com/",
        HeyMelodyRegion.SG => "https://iot-earbuds-sg.allawnos.com/",
        HeyMelodyRegion.EU => "https://iot-earbuds-eu.allawnos.com/",
        HeyMelodyRegion.US => "https://iot-earbuds-us.allawnos.com/",
        _ => "https://iot-earbuds-cn.heytapmobi.com/",
    };

    public static string SecretFor(HeyMelodyRegion r) => r switch
    {
        HeyMelodyRegion.CN => "&*%earphone-OP7u3423**%$",
        HeyMelodyRegion.IN or HeyMelodyRegion.SG => "&*%earphone-OP9U3544**%$",
        HeyMelodyRegion.EU => "&*%earphone-OP6r888s**%$",
        HeyMelodyRegion.US => "&*%earbuds-OP6rus-easts*%",
        _ => "&*%earphone-OP7u3423**%$",
    };

    public static string Sign(byte[] body, string secret)
    {
        using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(secret));
        byte[] hash = hmac.ComputeHash(body);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    public static string BuildBody(params (string Key, string Value)[] extra)
    {
        var sb = new StringBuilder();
        sb.Append("{\"platform\":\"android\",\"channel\":\"").Append(Channel)
          .Append("\",\"versionCode\":\"").Append(VersionCode).Append('"');
        foreach (var (k, v) in extra)
        {
            sb.Append(",\"").Append(EscapeJson(k)).Append("\":\"").Append(EscapeJson(v)).Append('"');
        }
        sb.Append('}');
        return sb.ToString();
    }

    private static string EscapeJson(string s) => s
        .Replace("\\", "\\\\")
        .Replace("\"", "\\\"")
        .Replace("\n", "\\n")
        .Replace("\r", "\\r")
        .Replace("\t", "\\t");

    public static async Task<JsonObject> PostAsync(
        string path, (string Key, string Value)[] parameters, HeyMelodyRegion region, CancellationToken ct = default)
    {
        string body = BuildBody(parameters);
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);

        using var req = new HttpRequestMessage(HttpMethod.Post, HostFor(region) + path)
        {
            Content = new ByteArrayContent(bodyBytes)
        };
        req.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        req.Headers.TryAddWithoutValidation("appid", "earphone");
        req.Headers.TryAddWithoutValidation("ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString());
        req.Headers.TryAddWithoutValidation("nonce", Guid.NewGuid().ToString("D").ToLowerInvariant());
        req.Headers.TryAddWithoutValidation("sv", "v1");
        req.Headers.TryAddWithoutValidation("sign", Sign(bodyBytes, SecretFor(region)));

        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode}: {(text.Length > 180 ? text[..180] : text)}");
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("Empty response");

        var obj = JsonNode.Parse(text) as JsonObject
            ?? throw new InvalidDataException("Invalid JSON response");
        int code = ReadInt(obj["code"]) ?? -1;
        if (code != 0 && code != 200)
            throw new InvalidOperationException($"API {code}: {obj["msg"]?.ToString() ?? ""}");
        return obj;
    }

    public static async Task<byte[]?> DownloadBytesAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }
        catch { return null; }
    }

    public static async Task<List<HeyMelodyTheme>> ListThemesAsync(
        string productId, int? color, HeyMelodyRegion region, CancellationToken ct = default)
    {
        var colors = color.HasValue ? new[] { color.Value } : Enumerable.Range(0, 17).ToArray();
        var seen = new HashSet<long>();
        var list = new List<HeyMelodyTheme>();
        object gate = new();
        Exception? firstErr = null;

        using var sem = new SemaphoreSlim(6);
        var tasks = colors.Select(async c =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var obj = await PostAsync("v1/earphone/personalize/list_theme",
                        new[] { ("productId", productId), ("color", c.ToString()), ("language", "en") },
                        region, ct).ConfigureAwait(false);
                    if (obj["data"] is JsonArray arr)
                    {
                        lock (gate)
                        {
                            foreach (var item in arr)
                            {
                                var t = ParseTheme(item as JsonObject, productId, c);
                                if (t != null && seen.Add(t.Id)) list.Add(t);
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lock (gate) { firstErr ??= ex; }
                }

                // Also include series themes if published for this model/color
                try
                {
                    var sObj = await PostAsync("v1/earphone/personalize/list_series",
                        new[] { ("productId", productId), ("color", c.ToString()), ("language", "en") },
                        region, ct).ConfigureAwait(false);
                    if (sObj["data"] is JsonArray sArr)
                    {
                        foreach (var sNode in sArr)
                        {
                            if (sNode is not JsonObject so) continue;
                            int? sid = ReadInt(so["id"]) ?? ReadInt(so["seriesId"]);
                            if (!sid.HasValue) continue;
                            var stObj = await PostAsync("v1/earphone/personalize/list_series_theme",
                                new[] { ("productId", productId), ("seriesId", sid.Value.ToString()), ("color", c.ToString()), ("language", "en") },
                                region, ct).ConfigureAwait(false);
                            if (stObj["data"] is JsonArray stArr)
                            {
                                lock (gate)
                                {
                                    foreach (var item in stArr)
                                    {
                                        var t = ParseTheme(item as JsonObject, productId, c);
                                        if (t != null && seen.Add(t.Id)) list.Add(t);
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { }
            }
            finally { sem.Release(); }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);

        if (list.Count == 0 && firstErr != null)
            throw firstErr;

        return list
            .OrderBy(t => t.Color)
            .ThenBy(t => t.ThemeId)
            .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static HeyMelodyTheme? ParseTheme(JsonObject? d, string productId, int queriedColor)
    {
        if (d == null) return null;
        long? id = ReadLong(d["id"]);
        if (!id.HasValue) return null;

        HeyMelodyAsset? ReadAsset(string urlKey, string shaKey, string sizeKey)
        {
            string? url = ReadStr(d[urlKey]);
            if (string.IsNullOrWhiteSpace(url)) return null;
            string? sha = ReadStr(d[shaKey]);
            if (string.IsNullOrWhiteSpace(sha)) sha = null;
            long size = ReadLong(d[sizeKey]) ?? 0;
            return new HeyMelodyAsset(url, sha, size);
        }

        string? previewImg = ReadStr(d["previewListImgUrl"]);
        if (string.IsNullOrWhiteSpace(previewImg)) previewImg = null;

        return new HeyMelodyTheme(
            Id: id.Value,
            ThemeId: ReadInt(d["themeId"]) ?? 0,
            ProductId: productId.ToUpperInvariant(),
            Color: ReadInt(d["color"]) ?? queriedColor,
            Title: ReadStr(d["title"]) ?? "",
            Summary: ReadStr(d["summary"]) ?? "",
            IsStatic: ReadBool(d["isStatic"]),
            PreviewImageUrl: previewImg,
            Anim: ReadAsset("animUrl", "animSHA256", "animSize"),
            DarkAnim: ReadAsset("darkAnimUrl", "darkAnimSHA256", "darkAnimSize"),
            Preview: ReadAsset("previewAnim", "previewAnimSHA256", "previewAnimSize"),
            Tone: ReadAsset("toneUrl", "toneSHA256", "toneSize"));
    }

    public static string FolderPath(HeyMelodyTheme t) => Path.Combine(ThemesRoot, t.FolderName);

    public static bool IsInstalled(HeyMelodyTheme t) => !string.IsNullOrEmpty(FindBootVideo(FolderPath(t)));

    public static HashSet<string> InstalledFolders()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(ThemesRoot)) return set;
        foreach (var dir in Directory.GetDirectories(ThemesRoot))
        {
            string name = Path.GetFileName(dir);
            if (name.StartsWith('.')) continue;
            if (!string.IsNullOrEmpty(FindBootVideo(dir))) set.Add(name);
        }
        return set;
    }

    public static string? FindBootVideo(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
        foreach (var rel in new[] { Path.Combine("res", "video-night"), Path.Combine("res", "video") })
        {
            string sub = Path.Combine(folder, rel);
            if (!Directory.Exists(sub)) continue;
            var hit = Directory.GetFiles(sub)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(f => Path.GetFileName(f).StartsWith("boot", StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        return Directory.GetFiles(folder, "*.mp4", SearchOption.AllDirectories).FirstOrDefault();
    }

    public static string? FindLocalThumbnail(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
        foreach (var name in new[] { "connected_buds.png", "disconnected.png", "img_detail.png" })
        {
            string p = Path.Combine(folder, "res", "image", name);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static HeyMelodyThemePackInfo? TryLoadPack(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;

        string? nightVid = FindBootInDir(Path.Combine(folder, "res", "video-night"));
        string? dayVid = FindBootInDir(Path.Combine(folder, "res", "video"));
        bool isNight;
        string? vid;
        if (!string.IsNullOrEmpty(nightVid)) { isNight = true; vid = nightVid; }
        else if (!string.IsNullOrEmpty(dayVid)) { isNight = false; vid = dayVid; }
        else return null;

        bool hasInit = false, hasReady = false, isBgVideo = false;
        double initStart = 0, initEnd = 0, readyStart = 0, readyEnd = 0, readyLoop = 0;
        double connStart = 0, connEnd = 0;
        uint bgHex = isNight ? 0x404040u : 0xFAFAFAu;

        string cfgPath = Path.Combine(folder, "config.json");
        if (File.Exists(cfgPath))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(cfgPath)) is JsonObject root)
                {
                    if (root["videoRes"] is JsonObject vres)
                    {
                        string key = isNight ? "nightBackgroundColor" : "backgroundColor";
                        if (ParseHexColor(ReadStr(vres[key])) is uint parsed)
                            bgHex = parsed;
                    }
                    if (root["discoveryStates"] is JsonObject states)
                    {
                        bool initAutoCrop = false;
                        if (states["initState"] is JsonObject initSt)
                        {
                            double s = ReadDouble(initSt["startTime"]) ?? 0;
                            double e = ReadDouble(initSt["endTime"]) ?? 0;
                            if (e > s + 100) { hasInit = true; initStart = s / 1000.0; initEnd = e / 1000.0; }
                            initAutoCrop = ReadBool(initSt["autoCrop"]);
                        }
                        if (states["readyState"] is JsonObject readySt)
                        {
                            double s = ReadDouble(readySt["startTime"]) ?? 0;
                            double e = ReadDouble(readySt["endTime"]) ?? 0;
                            double lp = ReadDouble(readySt["loopTime"]) ?? s;
                            if (e > s + 500) { hasReady = true; readyStart = s / 1000.0; readyEnd = e / 1000.0; readyLoop = lp / 1000.0; }
                        }
                        if (states["connectedState"] is JsonObject connSt)
                        {
                            if (ReadDouble(connSt["startTime"]) is double s) connStart = s / 1000.0;
                            if (ReadDouble(connSt["endTime"]) is double e) connEnd = e / 1000.0;
                            if (connSt["bgVideoRes"] != null || connSt["fgAnimRes"] != null || (!hasReady && initAutoCrop))
                                isBgVideo = true;
                        }
                    }
                }
            }
            catch { }
        }

        byte r = (byte)((bgHex >> 16) & 0xFF);
        byte g = (byte)((bgHex >> 8) & 0xFF);
        byte b = (byte)(bgHex & 0xFF);
        bool isLight = !isBgVideo && (0.299 * r + 0.587 * g + 0.114 * b) > 165.0;

        string? ImgIfExists(string name)
        {
            string p = Path.Combine(folder, "res", "image", name);
            return File.Exists(p) ? p : null;
        }

        return new HeyMelodyThemePackInfo(
            FolderPath: folder,
            FolderName: Path.GetFileName(folder),
            VideoPath: vid,
            IsNightVideo: isNight,
            BackgroundHex: bgHex,
            IsLightCard: isLight,
            HasInitState: hasInit,
            InitStartSec: initStart,
            InitEndSec: initEnd,
            HasReadyState: hasReady,
            ReadyStartSec: readyStart,
            ReadyEndSec: readyEnd,
            ReadyLoopSec: readyLoop,
            ConnectedStartSec: connStart,
            ConnectedEndSec: connEnd,
            IsBgVideoTheme: isBgVideo,
            ConnectedBudsPath: ImgIfExists("connected_buds.png"),
            ConnectedBoxPath: ImgIfExists("connected_box.png"),
            DisconnectedPath: ImgIfExists("disconnected.png"));
    }

    public static HeyMelodyThemePackInfo? TryLoadPackFromMediaPath(string? mediaPath)
    {
        if (string.IsNullOrWhiteSpace(mediaPath) || !File.Exists(mediaPath)) return null;
        try
        {
            var dir = Directory.GetParent(mediaPath);
            for (int depth = 0; depth < 4 && dir != null; depth++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "config.json")))
                    return TryLoadPack(dir.FullName);
            }
        }
        catch { }
        return null;
    }

    public static HeyMelodyThemePackInfo? ResolveActivePack(string? productId, int? colorId, string? preferredFolder)
    {
        if (!Directory.Exists(ThemesRoot)) return null;
        if (!string.IsNullOrWhiteSpace(preferredFolder))
        {
            string prefPath = Path.Combine(ThemesRoot, preferredFolder);
            if (TryLoadPack(prefPath) is HeyMelodyThemePackInfo prefPack)
                return prefPack;
        }
        if (string.IsNullOrWhiteSpace(productId)) return null;

        string pidLow = productId.Trim().ToLowerInvariant();
        string? colorToken = colorId.HasValue ? $"_c{colorId.Value}_" : null;

        var dirs = Directory.GetDirectories(ThemesRoot)
            .Where(d =>
            {
                string n = Path.GetFileName(d).ToLowerInvariant();
                return !n.StartsWith('.') && !n.StartsWith("control_") && n.Contains(pidLow);
            })
            .OrderByDescending(d => colorToken != null && Path.GetFileName(d).ToLowerInvariant().Contains(colorToken))
            .ThenBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);

        foreach (var d in dirs)
        {
            if (TryLoadPack(d) is HeyMelodyThemePackInfo pack)
                return pack;
        }
        return null;
    }

    /// <summary>
    /// Automatically downloads and registers the official default HeyMelody theme for a model
    /// if no theme pack is installed yet for that productId. Safe to call repeatedly.
    /// </summary>
    public static async Task<HeyMelodyTheme?> EnsureDefaultThemeAsync(
        string productId, int? colorId, PopupSettings settings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(productId)) return null;
        string pid = productId.Trim().ToUpperInvariant();

        // Already have an active or matching installed pack?
        if (ResolveActivePack(pid, colorId, settings.GetActivePackFolder(pid)) != null)
            return null;

        string attemptKey = $"{pid}#{colorId?.ToString() ?? "any"}";
        if (AutoAttempted.ContainsKey(attemptKey) || !AutoInFlight.TryAdd(pid, 1))
            return null;

        try
        {
            HeyMelodyTheme? best = null;
            var regions = new[] { HeyMelodyRegion.CN, HeyMelodyRegion.IN, HeyMelodyRegion.SG, HeyMelodyRegion.EU };
            foreach (var region in regions)
            {
                ct.ThrowIfCancellationRequested();
                // 1) Exact detected color first (fast single request)
                if (colorId is >= 0 and <= 16)
                {
                    try
                    {
                        var exact = await ListThemesAsync(pid, colorId.Value, region, ct).ConfigureAwait(false);
                        best = PickBestDefaultTheme(exact);
                        if (best != null) break;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { }
                }
                // 2) Fallback: scan colors 0..16 in parallel on this region
                try
                {
                    var all = await ListThemesAsync(pid, null, region, ct).ConfigureAwait(false);
                    best = PickBestDefaultTheme(all);
                    if (best != null) break;
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            AutoAttempted[attemptKey] = 1;
            if (best == null) return null;

            await DownloadAndInstallAsync(best, progress: null, ct: ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(settings.GetActivePackFolder(pid)))
            {
                settings.SetActivePackFolder(pid, best.FolderName);
                settings.Save();
            }
            return best;
        }
        finally
        {
            AutoInFlight.TryRemove(pid, out _);
        }
    }

    private static HeyMelodyTheme? PickBestDefaultTheme(List<HeyMelodyTheme> themes)
    {
        var anim = themes.Where(t => t.HasAnim).ToList();
        if (anim.Count == 0) return null;
        return anim
            .OrderByDescending(t => t.ThemeId == 1 || t.Title.Contains("默认") || t.Title.Contains("Default", StringComparison.OrdinalIgnoreCase))
            .ThenBy(t => t.ThemeId)
            .FirstOrDefault();
    }

    private static string? FindBootInDir(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        string exact = Path.Combine(dir, "boot.mp4");
        if (File.Exists(exact)) return exact;
        return Directory.GetFiles(dir)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(f => Path.GetFileName(f).StartsWith("boot", StringComparison.OrdinalIgnoreCase));
    }

    private static uint? ParseHexColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        string clean = s.Trim().TrimStart('#');
        if (clean.Length == 8) clean = clean[2..];
        if (clean.Length != 6) return null;
        return uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint val) ? val : null;
    }

    private static double? ReadDouble(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out double d)) return d;
        if (v.TryGetValue<long>(out long l)) return l;
        if (v.TryGetValue<string>(out string? s) && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double p)) return p;
        return null;
    }

    /// <summary>
    /// Downloads day/night archives, verifies SHA-256, merges res/video-night into a clean folder,
    /// and returns the path to the best boot.mp4 file.
    /// </summary>
    public static async Task<string> DownloadAndInstallAsync(
        HeyMelodyTheme theme, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var jobs = new List<(HeyMelodyAsset Asset, bool IsDark)>();
        if (theme.Anim != null) jobs.Add((theme.Anim, false));
        if (theme.DarkAnim != null) jobs.Add((theme.DarkAnim, true));
        if (jobs.Count == 0)
            throw new InvalidOperationException("Theme has no animation archive");

        Directory.CreateDirectory(ThemesRoot);
        string staging = Path.Combine(ThemesRoot, ".staging_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);

        try
        {
            long totalExpected = Math.Max(1, jobs.Sum(j => Math.Max(j.Asset.Bytes, 1)));
            long completed = 0;

            foreach (var (asset, isDark) in jobs)
            {
                ct.ThrowIfCancellationRequested();
                string zipPath = Path.Combine(staging, Guid.NewGuid().ToString("N") + ".zip");
                await DownloadFileAsync(asset.Url, zipPath, asset.Sha256, got =>
                {
                    double frac = Math.Clamp((completed + got) / (double)totalExpected, 0.0, 0.98);
                    progress?.Report(frac);
                }, ct).ConfigureAwait(false);
                completed += Math.Max(asset.Bytes, 1);

                if (isDark)
                {
                    string tmpDark = Path.Combine(staging, "dark_tmp");
                    ZipFile.ExtractToDirectory(zipPath, tmpDark, overwriteFiles: true);
                    MergeNightVideo(tmpDark, staging);
                    try { Directory.Delete(tmpDark, true); } catch { }
                }
                else
                {
                    ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);
                }
                try { File.Delete(zipPath); } catch { }
            }

            if (string.IsNullOrEmpty(FindBootVideo(staging)))
                throw new InvalidDataException("Archive contains no popup video");

            string dest = FolderPath(theme);
            if (Directory.Exists(dest))
            {
                try { Directory.Delete(dest, true); } catch { }
            }
            Directory.Move(staging, dest);
            progress?.Report(1.0);
            return FindBootVideo(dest) ?? throw new InvalidDataException("Boot video missing after install");
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            throw;
        }
    }

    private static void MergeNightVideo(string fromDarkDir, string intoStaging)
    {
        string destNight = Path.Combine(intoStaging, "res", "video-night");
        string srcNight = Path.Combine(fromDarkDir, "res", "video-night");
        if (Directory.Exists(srcNight))
        {
            Directory.CreateDirectory(destNight);
            foreach (var f in Directory.GetFiles(srcNight))
                File.Copy(f, Path.Combine(destNight, Path.GetFileName(f)), overwrite: true);
            return;
        }
        string srcDay = Path.Combine(fromDarkDir, "res", "video");
        if (Directory.Exists(srcDay))
        {
            var boot = Directory.GetFiles(srcDay)
                .FirstOrDefault(f => Path.GetFileName(f).StartsWith("boot", StringComparison.OrdinalIgnoreCase));
            if (boot != null)
            {
                Directory.CreateDirectory(destNight);
                File.Copy(boot, Path.Combine(destNight, Path.GetFileName(boot)), overwrite: true);
            }
        }
    }

    private static async Task DownloadFileAsync(
        string url, string destPath, string? expectedSha256, Action<long> onBytes, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fileStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buf = new byte[65536];
        long total = 0;
        int read;
        while ((read = await netStream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            await fileStream.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
            sha.AppendData(buf, 0, read);
            total += read;
            onBytes(total);
        }
        await fileStream.FlushAsync(ct).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            string actual = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (!actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"SHA-256 mismatch for {Path.GetFileName(destPath)}");
        }
    }

    public static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (char ch in s ?? "")
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_') sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
            if (sb.Length >= 30) break;
        }
        while (sb.Length > 0 && sb[^1] == '_') sb.Length--;
        return sb.ToString();
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:0.00} GB";
        if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }

    public static string LocalizeTitle(string zh, bool ru) => zh.Trim() switch
    {
        "默认" => ru ? "По умолчанию" : "Default",
        "默认（去人声提示音）" => ru ? "По умолчанию (без голоса)" : "Default (no voice prompts)",
        "标准" => ru ? "Стандарт" : "Standard",
        "标准（弹框）" => ru ? "Стандарт (попап)" : "Standard (popup)",
        "开盖迎喜" => ru ? "Счастливое открытие кейса" : "Lucky Case Opening",
        "小布的星际旅行" => ru ? "Космическое путешествие Сяобу" : "Xiaobu's Space Journey",
        "小布点-闪亮登场" => ru ? "Сяобудянь · блестящий выход" : "Xiaobudian · Grand Entrance",
        "我眼中的小海豚" => ru ? "Дельфин в моих глазах" : "The Dolphin in My Eyes",
        "我眼中的小海豚（弹窗）" => ru ? "Дельфин в моих глазах (попап)" : "The Dolphin in My Eyes (popup)",
        "送你的诗" => ru ? "Стихотворение для тебя" : "A Poem for You",
        "送你的诗（弹窗）" => ru ? "Стихотворение для тебя (попап)" : "A Poem for You (popup)",
        "喵言喵语提示音" => ru ? "Кошачьи голосовые подсказки" : "Meow Voice Prompts",
        "布韵晴-粤语女声" => ru ? "Бу Юньцин · кантонский голос" : "Bu Yunqing · Cantonese Voice",
        "布漫妮-元气女神" => ru ? "Бу Манни · бодрая богиня" : "Bu Manni · Energizing Goddess",
        "布兜兜-妙趣童声" => ru ? "Бу Доудоу · игривый детский голос" : "Bu Doudou · Playful Kid Voice",
        "珍珠" => ru ? "Жемчужина" : "Pearl",
        "多多" => ru ? "Дуду" : "Duoduo",
        "流光夏日" => ru ? "Летнее сияние" : "Summer Glow",
        "吃点好的" => ru ? "Угости себя" : "Treat Yourself",
        "活力爆表" => ru ? "Полная энергия" : "Max Energy",
        "轻松拿捏" => ru ? "Легко и просто" : "Easy Peasy",
        "神采奕奕" => ru ? "Полон блеска" : "Full of Spark",
        "星光喜鹊" => ru ? "Звёздная сорока" : "Starry Magpie",
        "璀璨星猫" => ru ? "Блистательная звёздная кошка" : "Dazzling Star Cat",
        "星夜流光" => ru ? "Сияние звёздной ночи" : "Starry Night Glow",
        "阳光爆表" => ru ? "Солнечный заряд" : "Sunshine Overload",
        "早点休息" => ru ? "Отдыхай вовремя" : "Rest Early",
        "喝点热的" => ru ? "Что-нибудь горячее" : "Something Warm",
        "适当放松" => ru ? "Немного расслабься" : "Take It Easy",
        "量力而行" => ru ? "В своём темпе" : "At Your Own Pace",
        "满血复活" => ru ? "Полностью восстановлен" : "Fully Recharged",
        "强得可怕" => ru ? "Жутко силён" : "Scarily Strong",
        "亲密贴贴" => ru ? "Прижмись" : "Snuggle Up",
        "孙颖莎专属提示音｜OPPO Enco Clip" => ru ? "Голос Сунь Инша · OPPO Enco Clip" : "Sun Yingsha Voice · OPPO Enco Clip",
        "孙颖莎专属提示音｜OPPO Enco Clip2" => ru ? "Голос Сунь Инша · OPPO Enco Clip2" : "Sun Yingsha Voice · OPPO Enco Clip2",
        "英雄联盟手游定制耳机主题" => ru ? "Тема Wild Rift" : "Wild Rift Custom Theme",
        "PEL和平精英限定主题" => ru ? "Тема PEL PUBG Mobile" : "PEL PUBG Mobile Theme",
        "PEL和平精英限定主题追空投" => ru ? "PEL PUBG Mobile · Сброс припасов" : "PEL PUBG Mobile · Airdrop",
        "PEL和平精英限定雪地主题" => ru ? "PEL PUBG Mobile · Снег" : "PEL PUBG Mobile · Snow",
        "经典主题（柔白）" => ru ? "Классика · мягко-белая" : "Classic · Soft White",
        "经典主题（粉金）" => ru ? "Классика · розовое золото" : "Classic · Pink Gold",
        "经典主题（钛灰）" => ru ? "Классика · титаново-серая" : "Classic · Titanium Grey",
        _ => zh,
    };

    private static string? ReadStr(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<string>(out string? s)) return s;
        return v.ToString();
    }

    private static bool ReadBool(JsonNode? n)
    {
        if (n is not JsonValue v) return false;
        if (v.TryGetValue<bool>(out bool b)) return b;
        if (v.TryGetValue<int>(out int i)) return i != 0;
        if (v.TryGetValue<string>(out string? s)) return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
        return false;
    }

    private static int? ReadInt(JsonNode? n)
    {
        if (n == null) return null;
        if (n is JsonValue v)
        {
            if (v.TryGetValue<int>(out int i)) return i;
            if (v.TryGetValue<long>(out long l)) return (int)l;
            if (v.TryGetValue<string>(out string? s) && int.TryParse(s, out int p)) return p;
        }
        return null;
    }

    private static long? ReadLong(JsonNode? n)
    {
        if (n == null) return null;
        if (n is JsonValue v)
        {
            if (v.TryGetValue<long>(out long l)) return l;
            if (v.TryGetValue<int>(out int i)) return i;
            if (v.TryGetValue<string>(out string? s) && long.TryParse(s, out long p)) return p;
        }
        return null;
    }
}
