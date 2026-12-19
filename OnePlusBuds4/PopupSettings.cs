using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace OnePlusBuds4;

public enum PopupTheme
{
    PhoneCard,
    HeyMelody,
    Glass,
    Aurora,
    Neon,
    Island,
    Minimal,
    Custom
}

public enum PopupPosition
{
    Auto,
    BottomCenter,
    BottomRight,
    TopCenter
}

/// <summary>
/// Persistent settings for Windows connection popup & mode-change HUD.
/// Stored in %APPDATA%\OnePlusBuds\popup_settings.json.
/// </summary>
public sealed class PopupSettings
{
    public bool ShowConnectPopup { get; set; } = true;
    public bool ShowBattery { get; set; } = true;
    public bool ShowModeHud { get; set; } = true;
    public string Theme { get; set; } = nameof(PopupTheme.PhoneCard);
    public string Position { get; set; } = nameof(PopupPosition.Auto);
    public string CustomMediaPath { get; set; } = "";
    public double CustomBlur { get; set; } = 0;
    public bool CarouselEnabled { get; set; } = false;
    public string CarouselFrequency { get; set; } = "connection"; // connection | day | week
    public List<string> CarouselThemes { get; set; } = new()
    {
        nameof(PopupTheme.PhoneCard),
        nameof(PopupTheme.HeyMelody),
        nameof(PopupTheme.Aurora),
        nameof(PopupTheme.Island),
    };
    public int CarouselIndex { get; set; } = 0;
    public string CarouselLastStamp { get; set; } = "";
    public Dictionary<string, string> ActiveThemePacks { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static readonly PopupTheme[] AllThemes =
    {
        PopupTheme.PhoneCard,
        PopupTheme.HeyMelody,
        PopupTheme.Glass,
        PopupTheme.Aurora,
        PopupTheme.Neon,
        PopupTheme.Island,
        PopupTheme.Minimal,
        PopupTheme.Custom,
    };

    public static readonly PopupPosition[] AllPositions =
    {
        PopupPosition.Auto,
        PopupPosition.BottomCenter,
        PopupPosition.BottomRight,
        PopupPosition.TopCenter,
    };

    private static string AppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnePlusBuds");

    private static string SettingsPath => Path.Combine(AppDataDir, "popup_settings.json");

    public static PopupSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<PopupSettings>(File.ReadAllText(SettingsPath));
                if (loaded != null)
                {
                    loaded.CarouselThemes ??= new List<string> { nameof(PopupTheme.PhoneCard), nameof(PopupTheme.HeyMelody) };
                    loaded.ActiveThemePacks = loaded.ActiveThemePacks != null
                        ? new Dictionary<string, string>(loaded.ActiveThemePacks, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    // Migrate legacy store themes saved under CustomMediaPath to PhoneCard + ActiveThemePacks
                    if (loaded.GetSelectedTheme() == PopupTheme.Custom
                        && !string.IsNullOrWhiteSpace(loaded.CustomMediaPath)
                        && HeyMelodyStoreClient.TryLoadPackFromMediaPath(loaded.CustomMediaPath) is HeyMelodyThemePackInfo legacyPack)
                    {
                        string folder = legacyPack.FolderName;
                        int sep = folder.IndexOf('_');
                        if (sep > 0) loaded.SetActivePackFolder(folder[..sep], folder);
                        loaded.SetSelectedTheme(PopupTheme.PhoneCard);
                        loaded.CustomMediaPath = "";
                        loaded.Save();
                    }
                    return loaded;
                }
            }
        }
        catch { }
        return new PopupSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppDataDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public PopupTheme GetSelectedTheme() =>
        Enum.TryParse<PopupTheme>(Theme, true, out var t) ? t : PopupTheme.PhoneCard;

    public void SetSelectedTheme(PopupTheme t) => Theme = t.ToString();

    public PopupPosition GetPosition() =>
        Enum.TryParse<PopupPosition>(Position, true, out var p) ? p : PopupPosition.Auto;

    public void SetPosition(PopupPosition p) => Position = p.ToString();

    public string? GetActivePackFolder(string? productId)
    {
        if (string.IsNullOrWhiteSpace(productId)) return null;
        return ActiveThemePacks.TryGetValue(productId.Trim().ToUpperInvariant(), out var folder)
            && !string.IsNullOrWhiteSpace(folder) ? folder : null;
    }

    public void SetActivePackFolder(string? productId, string folderName)
    {
        if (string.IsNullOrWhiteSpace(productId) || string.IsNullOrWhiteSpace(folderName)) return;
        ActiveThemePacks[productId.Trim().ToUpperInvariant()] = folderName;
    }

    public bool IsInCarousel(PopupTheme t) =>
        CarouselThemes.Contains(t.ToString(), StringComparer.OrdinalIgnoreCase);

    public void ToggleCarouselTheme(PopupTheme t)
    {
        string name = t.ToString();
        int idx = CarouselThemes.FindIndex(x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) CarouselThemes.RemoveAt(idx);
        else CarouselThemes.Add(name);
    }

    public PopupTheme ResolveTheme(bool advanceCarousel)
    {
        if (!CarouselEnabled || CarouselThemes.Count < 2)
            return GetSelectedTheme();

        var valid = CarouselThemes
            .Select(s => Enum.TryParse<PopupTheme>(s, true, out var pt) ? (PopupTheme?)pt : null)
            .Where(pt => pt.HasValue)
            .Select(pt => pt!.Value)
            .ToList();
        if (valid.Count < 2) return GetSelectedTheme();

        if (advanceCarousel)
        {
            bool shouldStep = CarouselFrequency switch
            {
                "day" => CarouselLastStamp != DateTime.Now.ToString("yyyy-MM-dd"),
                "week" => CarouselLastStamp != $"{DateTime.Now.Year}-W{System.Globalization.ISOWeek.GetWeekOfYear(DateTime.Now):D2}",
                _ => true,
            };
            if (shouldStep)
            {
                CarouselIndex = (CarouselIndex + 1) % valid.Count;
                CarouselLastStamp = CarouselFrequency switch
                {
                    "day" => DateTime.Now.ToString("yyyy-MM-dd"),
                    "week" => $"{DateTime.Now.Year}-W{System.Globalization.ISOWeek.GetWeekOfYear(DateTime.Now):D2}",
                    _ => DateTime.UtcNow.ToString("O"),
                };
                Save();
            }
        }
        return valid[Math.Abs(CarouselIndex) % valid.Count];
    }

    public static string ThemeTitleKey(PopupTheme t) => t switch
    {
        PopupTheme.PhoneCard => "Phone Popup",
        PopupTheme.HeyMelody => "HeyMelody 3D",
        PopupTheme.Glass     => "Glass",
        PopupTheme.Aurora    => "Aurora",
        PopupTheme.Neon      => "Neon",
        PopupTheme.Island    => "Island",
        PopupTheme.Minimal   => "Minimal",
        PopupTheme.Custom    => "Custom",
        _                    => "Phone Popup",
    };

    public static string PositionTitleKey(PopupPosition p) => p switch
    {
        PopupPosition.Auto         => "Auto",
        PopupPosition.BottomCenter => "Bottom center",
        PopupPosition.BottomRight  => "Bottom right",
        PopupPosition.TopCenter    => "Top center",
        _                          => "Auto",
    };

    public static bool IsVideoFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".mp4" or ".wmv" or ".mov" or ".m4v" or ".avi";
    }

    public static bool IsImageFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";
    }

    /// <summary>
    /// Extracts a HeyMelody theme .zip into %APPDATA%\OnePlusBuds\Themes and returns the best
    /// video (preferring res/video-night/boot.mp4, then res/video/boot.mp4) or image path inside.
    /// </summary>
    public static string? ImportHeyMelodyZip(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) return null;
        string name = Path.GetFileNameWithoutExtension(zipPath);
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        string destDir = Path.Combine(AppDataDir, "Themes", string.IsNullOrWhiteSpace(name) ? "theme" : name);
        if (Directory.Exists(destDir))
        {
            try { Directory.Delete(destDir, true); } catch { }
        }
        Directory.CreateDirectory(destDir);
        ZipFile.ExtractToDirectory(zipPath, destDir, overwriteFiles: true);

        var allFiles = Directory.GetFiles(destDir, "*", SearchOption.AllDirectories);
        static string Norm(string p) => p.Replace('\\', '/').ToLowerInvariant();

        string? pick =
            allFiles.FirstOrDefault(f => Norm(f).Contains("/video-night/") && Path.GetFileName(f).StartsWith("boot", StringComparison.OrdinalIgnoreCase))
            ?? allFiles.FirstOrDefault(f => Norm(f).Contains("/video/") && Path.GetFileName(f).StartsWith("boot", StringComparison.OrdinalIgnoreCase))
            ?? allFiles.FirstOrDefault(f => IsVideoFile(f))
            ?? allFiles.FirstOrDefault(f => IsImageFile(f));
        return pick;
    }
}
