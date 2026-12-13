using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace OnePlusBuds4;

/// <summary>
/// Always-on-top OnePlus / HeyMelody popup (connect card across 8 themes, or compact mode-change HUD).
/// Never steals focus, adapts earbud renders to single/pair buds, displays live BlueCaster / earbud
/// codec badges (never faking Hi-Res), and supports custom images / MP4 / HeyMelody .zip packs.
/// </summary>
public sealed class ToastWindow : Window
{
    static ToastWindow? _current;
    readonly DispatcherTimer _life;
    MediaElement? _videoPlayer;
    DispatcherTimer? _videoLoopTimer;

    const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

    private static BitmapImage? LoadAsset(string file)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/Assets/{file}", UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static BitmapImage? LoadFileImage(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static readonly Dictionary<string, (BitmapSource? LeftBud, BitmapSource? RightBud)> SplitBudCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Splits HeyMelody's side-by-side connected_buds.png along its central transparent gap into
    /// individual themed Left (tip pointing RIGHT) and Right (tip pointing LEFT) earbud sprites.
    /// </summary>
    private static (BitmapSource? LeftBud, BitmapSource? RightBud) SplitConnectedBuds(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return (null, null);
        lock (SplitBudCache)
        {
            if (SplitBudCache.TryGetValue(path, out var hit)) return hit;
        }
        try
        {
            var raw = LoadFileImage(path);
            if (raw == null || raw.PixelWidth < 20 || raw.PixelHeight < 20) return (null, null);

            var bgra = new FormatConvertedBitmap(raw, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth;
            int h = bgra.PixelHeight;
            int stride = w * 4;
            var pixels = new byte[h * stride];
            bgra.CopyPixels(pixels, stride, 0);

            // Find the cleanest vertical split column in the middle 35%..65% band
            int xStart = w * 35 / 100;
            int xEnd = w * 65 / 100;
            int splitX = w / 2;
            long bestColAlpha = long.MaxValue;
            for (int x = xStart; x <= xEnd; x++)
            {
                long sum = 0;
                for (int y = 0; y < h; y++)
                    sum += pixels[y * stride + x * 4 + 3];
                if (sum < bestColAlpha)
                {
                    bestColAlpha = sum;
                    splitX = x;
                }
            }

            Int32Rect? FindBounds(int minX, int maxX, int sharedMinY, int sharedMaxY)
            {
                int bx0 = maxX, bx1 = minX;
                for (int y = sharedMinY; y <= sharedMaxY; y++)
                {
                    int row = y * stride;
                    for (int x = minX; x < maxX; x++)
                    {
                        if (pixels[row + x * 4 + 3] > 10)
                        {
                            if (x < bx0) bx0 = x;
                            if (x > bx1) bx1 = x;
                        }
                    }
                }
                if (bx1 <= bx0) return null;
                int pad = 4;
                int rx = Math.Max(minX, bx0 - pad);
                int rw = Math.Min(maxX, bx1 + pad + 1) - rx;
                int ry = Math.Max(0, sharedMinY - pad);
                int rh = Math.Min(h, sharedMaxY + pad + 1) - ry;
                return (rw > 4 && rh > 4) ? new Int32Rect(rx, ry, rw, rh) : null;
            }

            // Shared vertical span so Left and Right align identically when rendered side-by-side
            int minY = h, maxY = 0;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    if (pixels[row + x * 4 + 3] > 10)
                    {
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                        break;
                    }
                }
            }
            if (maxY <= minY) return (null, null);

            // In HeyMelody connected_buds.png:
            //   left half  (0..splitX)  = bud with tip pointing LEFT  (<--) = Right bud (R)
            //   right half (splitX..w)  = bud with tip pointing RIGHT (-->) = Left bud  (L)
            var rightRect = FindBounds(0, splitX, minY, maxY);
            var leftRect = FindBounds(splitX, w, minY, maxY);

            BitmapSource? Crop(Int32Rect? rect)
            {
                if (!rect.HasValue) return null;
                var c = new CroppedBitmap(bgra, rect.Value);
                c.Freeze();
                return c;
            }

            var result = (Crop(leftRect), Crop(rightRect));
            lock (SplitBudCache) { SplitBudCache[path] = result; }
            return result;
        }
        catch
        {
            return (null, null);
        }
    }

    private static (BitmapSource? LeftBud, BitmapSource? RightBud) LoadThemedBudSprites(
        HeyMelodyThemePackInfo? pack, string? productId, EarbudFormFactor formFactor)
    {
        // 1) Prefer exact themed earbuds from the active HeyMelody theme pack's connected_buds.png!
        if (pack != null && !string.IsNullOrEmpty(pack.ConnectedBudsPath))
        {
            var split = SplitConnectedBuds(pack.ConnectedBudsPath);
            if (split.LeftBud != null && split.RightBud != null)
                return split;
        }

        // 2) Check local control_<pid> folder if present
        if (!string.IsNullOrWhiteSpace(productId) && Directory.Exists(HeyMelodyStoreClient.ThemesRoot))
        {
            try
            {
                string pidLow = productId.Trim().ToLowerInvariant();
                var ctrl = Directory.GetDirectories(HeyMelodyStoreClient.ThemesRoot)
                    .FirstOrDefault(d =>
                    {
                        string n = System.IO.Path.GetFileName(d).ToLowerInvariant();
                        return n.StartsWith("control_") && n.Contains(pidLow);
                    });
                if (ctrl != null)
                {
                    var l = LoadFileImage(System.IO.Path.Combine(ctrl, "res", "image", "img_right.png"));
                    var r = LoadFileImage(System.IO.Path.Combine(ctrl, "res", "image", "img_left.png"));
                    if (l != null && r != null) return (l, r);
                }
            }
            catch { }
        }

        // 3) Bundled generic fallback renders
        var fallbackL = LoadAsset(formFactor == EarbudFormFactor.Ows ? "ear_right_ows.png" : "ear_right.png");
        var fallbackR = LoadAsset(formFactor == EarbudFormFactor.Ows ? "ear_left_ows.png" : "ear_left.png");
        return (fallbackL, fallbackR);
    }

    private static Color BatteryFillColor(int pct) =>
        pct <= 20 ? Color.FromRgb(0xEB, 0x57, 0x57)
        : pct <= 40 ? Color.FromRgb(0xF5, 0xB0, 0x41)
        : Color.FromRgb(0x30, 0xD1, 0x58);

    private static PopupPosition EffectivePosition(PopupTheme theme, PopupPosition pref, bool openingAnim)
    {
        if (!openingAnim) return PopupPosition.BottomRight;
        if (pref != PopupPosition.Auto) return pref;
        return theme switch
        {
            PopupTheme.Island => PopupPosition.TopCenter,
            PopupTheme.PhoneCard or PopupTheme.Custom => PopupPosition.BottomCenter,
            _ => PopupPosition.BottomRight,
        };
    }

    ToastWindow(string icon, string title, string? subtitle, double? ring, double seconds,
                bool openingAnim, EarbudFormFactor formFactor, Action? onOpenSettings,
                IReadOnlyList<BudsConnection.BatteryEntry>? batteryEntries,
                string? codecBadge, bool codecIsHiRes,
                PopupSettings? settings, PopupTheme? overrideTheme,
                string? productId, int? colorId)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 480;
        MaxHeight = 460;

        var effSettings = settings ?? new PopupSettings();
        var theme = overrideTheme ?? effSettings.GetSelectedTheme();
        bool showBattery = effSettings.ShowBattery;
        var pos = EffectivePosition(theme, effSettings.GetPosition(), openingAnim);

        UIElement body;
        Action? startOpeningAnim = null;
        double cornerRadius = 22;
        Brush bgBrush = new LinearGradientBrush(
            Color.FromArgb(0xF5, 0x1D, 0x20, 0x2A),
            Color.FromArgb(0xF8, 0x13, 0x15, 0x1C), 90);
        Brush borderBrush = new SolidColorBrush(Color.FromArgb(0x48, 255, 255, 255));
        double borderThickness = 1;
        Effect shadow = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.58 };
        bool clipOuter = false;

        var visibleEntries = showBattery ? batteryEntries : null;
        var activePack = HeyMelodyStoreClient.ResolveActivePack(productId, colorId, effSettings.GetActivePackFolder(productId));

        if (openingAnim)
        {
            switch (theme)
            {
                case PopupTheme.Island:
                {
                    cornerRadius = 26;
                    bgBrush = new SolidColorBrush(Color.FromArgb(0xFA, 0x0B, 0x0D, 0x12));
                    borderBrush = new SolidColorBrush(Color.FromArgb(0x3C, 255, 255, 255));
                    shadow = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.62 };
                    body = BuildIslandBody(icon, title, visibleEntries, codecBadge, codecIsHiRes, formFactor, activePack, productId, onOpenSettings);
                    break;
                }
                case PopupTheme.HeyMelody:
                case PopupTheme.Glass:
                case PopupTheme.Aurora:
                case PopupTheme.Neon:
                case PopupTheme.Minimal:
                {
                    cornerRadius = theme == PopupTheme.Minimal ? 18 : 24;
                    ApplyBannerThemeVisuals(theme, out bgBrush, out borderBrush, out borderThickness, out shadow);
                    body = BuildBannerBody(icon, title, subtitle, visibleEntries, codecBadge, codecIsHiRes,
                        formFactor, theme, activePack, productId, onOpenSettings, out startOpeningAnim);
                    break;
                }
                case PopupTheme.Custom:
                {
                    cornerRadius = 28;
                    clipOuter = true;
                    body = BuildCustomOrPhoneBody(icon, title, subtitle, ring, visibleEntries, codecBadge, codecIsHiRes,
                        formFactor, onOpenSettings, effSettings, useCustomMedia: true, productId, colorId,
                        ref bgBrush, ref borderBrush, out startOpeningAnim);
                    break;
                }
                default: // PopupTheme.PhoneCard
                {
                    cornerRadius = 28;
                    clipOuter = true;
                    body = BuildCustomOrPhoneBody(icon, title, subtitle, ring, visibleEntries, codecBadge, codecIsHiRes,
                        formFactor, onOpenSettings, effSettings, useCustomMedia: false, productId, colorId,
                        ref bgBrush, ref borderBrush, out startOpeningAnim);
                    break;
                }
            }
        }
        else
        {
            cornerRadius = 18;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 12, 20, 12) };
            row.Children.Add(new TextBlock { Text = icon, FontSize = 24, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Foreground = Brushes.White });
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            if (!string.IsNullOrEmpty(subtitle))
                col.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xBC, 0xC4)), Margin = new Thickness(0, 2, 0, 0) });
            if (ring is double pct)
            {
                col.Children.Add(new ProgressBar
                {
                    Minimum = 0, Maximum = 100, Value = pct, Height = 4, Width = 200, Margin = new Thickness(0, 6, 0, 0),
                    Foreground = new SolidColorBrush(BatteryFillColor((int)pct)),
                    Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(0)
                });
            }
            row.Children.Add(col);
            body = row;
        }

        var outerBorder = new Border
        {
            Margin = new Thickness(14),
            CornerRadius = new CornerRadius(cornerRadius),
            Background = bgBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(borderThickness),
            Effect = shadow,
            ClipToBounds = clipOuter,
            Child = body
        };
        Content = outerBorder;

        MouseEnter += (_, _) => { if (openingAnim) _life?.Stop(); };
        MouseLeave += (_, _) => { if (openingAnim && _life != null) { _life.Interval = TimeSpan.FromSeconds(2.5); _life.Start(); } };

        Loaded += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            var wa = SystemParameters.WorkArea;
            Left = pos switch
            {
                PopupPosition.BottomCenter or PopupPosition.TopCenter => wa.Left + (wa.Width - ActualWidth) / 2.0,
                _ => wa.Right - ActualWidth - 10,
            };
            bool fromTop = pos == PopupPosition.TopCenter;
            double finalTop = fromTop ? (wa.Top + 10) : (wa.Bottom - ActualHeight - 12);
            double startTop = fromTop ? (finalTop - 36) : (finalTop + 42);
            BeginAnimation(TopProperty, new DoubleAnimation(startTop, finalTop, TimeSpan.FromMilliseconds(360))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
            startOpeningAnim?.Invoke();
            try { _videoPlayer?.Play(); _videoLoopTimer?.Start(); } catch { }
        };
        Closed += (_, _) =>
        {
            try { _videoLoopTimer?.Stop(); _videoPlayer?.Stop(); _videoPlayer?.Close(); } catch { }
        };
        _life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(openingAnim ? Math.Max(seconds, 6.2) : seconds) };
        _life.Tick += (_, _) => Dismiss();
    }

    private static void ApplyBannerThemeVisuals(
        PopupTheme theme, out Brush bg, out Brush border, out double thickness, out Effect shadow)
    {
        thickness = 1;
        shadow = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.58 };
        switch (theme)
        {
            case PopupTheme.HeyMelody:
                bg = new LinearGradientBrush(
                    Color.FromArgb(0xF6, 0x16, 0x1E, 0x36),
                    Color.FromArgb(0xF8, 0x0F, 0x13, 0x20), 135);
                border = new SolidColorBrush(Color.FromArgb(0x78, 0x5B, 0x86, 0xFF));
                thickness = 1.25;
                break;
            case PopupTheme.Glass:
                bg = new LinearGradientBrush(
                    Color.FromArgb(0xDC, 0x28, 0x2E, 0x3E),
                    Color.FromArgb(0xE0, 0x1A, 0x1E, 0x2A), 90);
                border = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255));
                break;
            case PopupTheme.Aurora:
                var aur = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                aur.GradientStops.Add(new GradientStop(Color.FromArgb(0xF4, 0x23, 0x17, 0x45), 0.0));
                aur.GradientStops.Add(new GradientStop(Color.FromArgb(0xF4, 0x1A, 0x2F, 0x5C), 0.55));
                aur.GradientStops.Add(new GradientStop(Color.FromArgb(0xF4, 0x0E, 0x3D, 0x4C), 1.0));
                bg = aur;
                border = new SolidColorBrush(Color.FromArgb(0x78, 0x6E, 0xD4, 0xFF));
                thickness = 1.2;
                break;
            case PopupTheme.Neon:
                bg = new SolidColorBrush(Color.FromArgb(0xF6, 0x0D, 0x10, 0x18));
                border = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
                thickness = 1.6;
                shadow = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Color = Color.FromRgb(0x38, 0xBD, 0xF8), Opacity = 0.55 };
                break;
            default: // Minimal
                bg = new SolidColorBrush(Color.FromArgb(0xF6, 0x17, 0x19, 0x20));
                border = new SolidColorBrush(Color.FromArgb(0x34, 255, 255, 255));
                break;
        }
    }

    private UIElement BuildIslandBody(
        string icon, string title, IReadOnlyList<BudsConnection.BatteryEntry>? entries,
        string? codecBadge, bool codecIsHiRes, EarbudFormFactor formFactor,
        HeyMelodyThemePackInfo? pack, string? productId, Action? onOpenSettings)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(14, 10, 14, 10),
            VerticalAlignment = VerticalAlignment.Center
        };

        var (themedL, themedR) = LoadThemedBudSprites(pack, productId, formFactor);
        var caseImg = LoadCaseImage(pack, productId);
        bool hasE = entries != null && entries.Count > 0;
        bool hasL = hasE && entries!.Any(e => e.Name == "Left");
        bool hasR = hasE && entries!.Any(e => e.Name == "Right");
        bool hasC = hasE && entries!.Any(e => e.Name == "Case");
        bool singleL = hasL && !hasR && !hasC;
        bool singleR = !hasL && hasR && !hasC;
        bool bothOnly = hasL && hasR && !hasC;

        if (formFactor == EarbudFormFactor.Neck && LoadAsset("earbuds_neck.png") is BitmapSource neckImg)
        {
            row.Children.Add(new Image { Source = neckImg, Height = 30, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else if (hasC && caseImg != null)
        {
            row.Children.Add(new Image { Source = caseImg, Height = 32, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else if (singleL && themedL != null)
        {
            row.Children.Add(new Image { Source = themedL, Height = 30, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else if (singleR && themedR != null)
        {
            row.Children.Add(new Image { Source = themedR, Height = 30, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else if ((bothOnly || !hasE) && themedL != null && themedR != null)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            pair.Children.Add(new Image { Source = themedL, Height = 28, Margin = new Thickness(0, 0, 2, 0) });
            pair.Children.Add(new Image { Source = themedR, Height = 28 });
            row.Children.Add(pair);
        }
        else if (themedL != null)
        {
            row.Children.Add(new Image { Source = themedL, Height = 30, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            row.Children.Add(new TextBlock { Text = icon, FontSize = 20, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White });
        }

        var infoCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var topLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        topLine.Children.Add(new Ellipse { Width = 6.5, Height = 6.5, Fill = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        topLine.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(codecBadge))
            topLine.Children.Add(MakeCodecPill(codecBadge, codecIsHiRes, marginLeft: 8));
        infoCol.Children.Add(topLine);

        if (entries != null && entries.Count > 0)
        {
            var batRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            foreach (var e in entries)
            {
                string shortLbl = e.Name == "Left" ? (Loc.Ru ? "Л" : "L")
                    : e.Name == "Right" ? (Loc.Ru ? "П" : "R")
                    : Loc.T("Case");
                batRow.Children.Add(new TextBlock
                {
                    Text = $"{shortLbl} {e.Percent}%{(e.Charging ? "⚡" : "")}",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(e.Charging ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0xC6, 0xCC, 0xDC)),
                    Margin = new Thickness(0, 0, 10, 0)
                });
            }
            infoCol.Children.Add(batRow);
        }
        row.Children.Add(infoCol);

        var openBtn = MakePillButton("\uE713", Color.FromArgb(0x28, 255, 255, 255), Colors.White, height: 28, radius: 14, width: 28);
        openBtn.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets, Segoe UI Symbol");
        openBtn.FontSize = 13;
        openBtn.Margin = new Thickness(8, 0, 0, 0);
        openBtn.ToolTip = Loc.T("Settings");
        openBtn.Click += (_, _) => { Dismiss(); onOpenSettings?.Invoke(); };
        row.Children.Add(openBtn);
        return row;
    }

    private UIElement BuildBannerBody(
        string icon, string title, string? subtitle, IReadOnlyList<BudsConnection.BatteryEntry>? entries,
        string? codecBadge, bool codecIsHiRes, EarbudFormFactor formFactor, PopupTheme theme,
        HeyMelodyThemePackInfo? pack, string? productId,
        Action? onOpenSettings, out Action? startAnim)
    {
        var grid = new Grid { Width = 392, Margin = new Thickness(14, 12, 14, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var stage = BuildEarbudStage(icon, formFactor, entries, pack, productId, compact: true, out startAnim);
        Grid.SetColumn(stage, 0);
        grid.Children.Add(stage);

        var rightCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var hdr = new StackPanel { Orientation = Orientation.Horizontal };
        hdr.Children.Add(new TextBlock
        {
            Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(codecBadge))
            hdr.Children.Add(MakeCodecPill(codecBadge, codecIsHiRes, marginLeft: 7));
        rightCol.Children.Add(hdr);

        var subRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        subRow.Children.Add(new Ellipse
        {
            Width = 6.5, Height = 6.5,
            Fill = new SolidColorBrush(theme == PopupTheme.Neon ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x30, 0xD1, 0x58)),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
        });
        subRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(subtitle) ? Loc.T("Connected") : subtitle,
            FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xC0, 0xD2))
        });
        rightCol.Children.Add(subRow);

        if (entries != null && entries.Count > 0)
        {
            var batGrid = new UniformGrid { Columns = Math.Min(3, entries.Count), Margin = new Thickness(-3, 8, -3, 0) };
            foreach (var e in entries) batGrid.Children.Add(MakeBatteryTile(e, compact: true));
            rightCol.Children.Add(batGrid);
        }

        if (theme != PopupTheme.Minimal)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var sBtn = MakePillButton(Loc.T("Settings"), Color.FromArgb(0x28, 255, 255, 255), Color.FromRgb(0xE8, 0xEC, 0xF5), height: 26, radius: 13);
            sBtn.Padding = new Thickness(12, 0, 12, 0);
            sBtn.FontSize = 11;
            sBtn.Margin = new Thickness(0, 0, 6, 0);
            sBtn.Click += (_, _) => { Dismiss(); onOpenSettings?.Invoke(); };
            var dBtn = MakePillButton(Loc.T("Done"), theme == PopupTheme.Neon ? Color.FromRgb(0x0E, 0xA5, 0xE9) : Color.FromRgb(0x19, 0x8D, 0xF4), Colors.White, height: 26, radius: 13);
            dBtn.Padding = new Thickness(14, 0, 14, 0);
            dBtn.FontSize = 11;
            dBtn.Click += (_, _) => Dismiss();
            actions.Children.Add(sBtn);
            actions.Children.Add(dBtn);
            rightCol.Children.Add(actions);
        }

        Grid.SetColumn(rightCol, 2);
        grid.Children.Add(rightCol);
        return grid;
    }

    private static Color ColorFromHex(uint hex) =>
        Color.FromRgb((byte)((hex >> 16) & 0xFF), (byte)((hex >> 8) & 0xFF), (byte)(hex & 0xFF));

    private static BitmapSource? LoadCaseImage(HeyMelodyThemePackInfo? pack, string? productId)
    {
        if (pack != null)
        {
            if (LoadFileImage(pack.DisconnectedPath ?? "") is BitmapImage openImg) return openImg;
            if (LoadFileImage(pack.ConnectedBoxPath ?? "") is BitmapImage boxImg) return boxImg;
        }
        if (!string.IsNullOrWhiteSpace(productId) && Directory.Exists(HeyMelodyStoreClient.ThemesRoot))
        {
            try
            {
                string pidLow = productId.Trim().ToLowerInvariant();
                var ctrl = Directory.GetDirectories(HeyMelodyStoreClient.ThemesRoot)
                    .FirstOrDefault(d =>
                    {
                        string n = System.IO.Path.GetFileName(d).ToLowerInvariant();
                        return n.StartsWith("control_") && n.Contains(pidLow);
                    });
                if (ctrl != null)
                {
                    if (LoadFileImage(System.IO.Path.Combine(ctrl, "res", "image", "img_detail.png")) is BitmapImage d) return d;
                    if (LoadFileImage(System.IO.Path.Combine(ctrl, "res", "image", "img_box.png")) is BitmapImage b) return b;
                }
            }
            catch { }
        }
        return LoadAsset("case_open_buds.png");
    }

    private MediaElement CreateHeyMelodyPlayer(HeyMelodyThemePackInfo pack, double width, double height, double blur)
    {
        var media = new MediaElement
        {
            Source = new Uri(pack.VideoPath, UriKind.Absolute),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            ScrubbingEnabled = true,
            Stretch = Stretch.UniformToFill,
            Width = width,
            Height = height,
            IsMuted = true
        };
        if (blur > 0.5)
            media.Effect = new BlurEffect { Radius = Math.Clamp(blur, 0, 24) };

        double startSec = (!pack.IsBgVideoTheme && pack.HasReadyState)
            ? (pack.HasInitState ? pack.InitStartSec : pack.ReadyStartSec)
            : pack.ConnectedStartSec;
        double loopStartSec = (!pack.IsBgVideoTheme && pack.HasReadyState)
            ? pack.ReadyLoopSec
            : pack.ConnectedStartSec;
        double loopEndSec = (!pack.IsBgVideoTheme && pack.HasReadyState)
            ? pack.ReadyEndSec
            : pack.ConnectedEndSec;

        media.Loaded += (_, _) => { try { media.Play(); } catch { } };
        media.MediaFailed += (_, _) => { try { media.Visibility = Visibility.Collapsed; } catch { } };
        media.MediaOpened += (_, _) =>
        {
            try
            {
                if (startSec > 0.01)
                    media.Position = TimeSpan.FromSeconds(startSec);
                media.Play();
            }
            catch { }
        };
        media.MediaEnded += (_, _) =>
        {
            try
            {
                media.Position = TimeSpan.FromSeconds(Math.Max(0, loopStartSec));
                media.Play();
            }
            catch { }
        };

        if (loopEndSec > loopStartSec + 0.3)
        {
            var loopTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            loopTimer.Tick += (_, _) =>
            {
                try
                {
                    double posSec = media.Position.TotalSeconds;
                    double effectiveEnd = loopEndSec;
                    if (media.NaturalDuration.HasTimeSpan && media.NaturalDuration.TimeSpan.TotalSeconds > 0.5)
                        effectiveEnd = Math.Min(loopEndSec, media.NaturalDuration.TimeSpan.TotalSeconds - 0.06);
                    if (effectiveEnd > loopStartSec + 0.25 && posSec >= effectiveEnd - 0.05)
                        media.Position = TimeSpan.FromSeconds(loopStartSec);
                }
                catch { }
            };
            _videoLoopTimer = loopTimer;
        }
        _videoPlayer = media;
        return media;
    }

    private UIElement BuildCustomOrPhoneBody(
        string icon, string title, string? subtitle, double? ring,
        IReadOnlyList<BudsConnection.BatteryEntry>? entries,
        string? codecBadge, bool codecIsHiRes, EarbudFormFactor formFactor,
        Action? onOpenSettings, PopupSettings settings, bool useCustomMedia,
        string? productId, int? colorId,
        ref Brush bgBrush, ref Brush borderBrush,
        out Action? startOpeningAnim)
    {
        startOpeningAnim = null;
        const double CardWidth = 340;
        const double FullCardHeight = 352;
        const double CaseVideoHeight = 174;

        bool hasTiles = entries != null && entries.Count > 0;
        bool hasL = hasTiles && entries!.Any(e => e.Name == "Left");
        bool hasR = hasTiles && entries!.Any(e => e.Name == "Right");
        bool hasC = hasTiles && entries!.Any(e => e.Name == "Case");
        bool isSingleLeft = hasL && !hasR && !hasC;
        bool isSingleRight = !hasL && hasR && !hasC;
        bool isFullCaseMode = !hasTiles || hasC;

        string? effectiveSubtitle = isSingleLeft ? Loc.T("Left earbud")
            : isSingleRight ? Loc.T("Right earbud")
            : subtitle;

        // Always resolve the active HeyMelody theme pack so themed card color, animated scene background,
        // AND themed earbud renders (from connected_buds.png) apply to Case, Left, Right, and Both!
        HeyMelodyThemePackInfo? customPack = (useCustomMedia && !string.IsNullOrWhiteSpace(settings.CustomMediaPath))
            ? HeyMelodyStoreClient.TryLoadPackFromMediaPath(settings.CustomMediaPath) : null;
        bool customIsPack = customPack != null;

        HeyMelodyThemePackInfo? activePack = useCustomMedia
            ? customPack
            : HeyMelodyStoreClient.ResolveActivePack(productId, colorId, settings.GetActivePackFolder(productId));

        // Standard 3D case-opening video only plays in full-case mode; bgVideoRes scene plays in all modes!
        bool hasPackCaseVideo = isFullCaseMode && activePack != null && !activePack.IsBgVideoTheme && File.Exists(activePack.VideoPath);
        bool hasPackBgVideo = activePack != null && activePack.IsBgVideoTheme && File.Exists(activePack.VideoPath);
        bool hasCustomVideo = !customIsPack && !hasPackCaseVideo && !hasPackBgVideo
            && useCustomMedia && PopupSettings.IsVideoFile(settings.CustomMediaPath) && File.Exists(settings.CustomMediaPath);
        BitmapImage? customImg = (!customIsPack && !hasPackCaseVideo && !hasPackBgVideo && !hasCustomVideo
            && useCustomMedia && PopupSettings.IsImageFile(settings.CustomMediaPath))
            ? LoadFileImage(settings.CustomMediaPath) : null;
        bool isFullBleedBg = hasPackBgVideo || hasCustomVideo || customImg != null;

        bool hasThemedSolidBg = activePack != null && !activePack.IsBgVideoTheme && !isFullBleedBg;
        bool isLightCard = hasThemedSolidBg && activePack!.IsLightCard;
        if (hasThemedSolidBg)
        {
            var packColor = ColorFromHex(activePack!.BackgroundHex);
            bgBrush = new SolidColorBrush(packColor);
            borderBrush = new SolidColorBrush(isLightCard
                ? Color.FromArgb(0x22, 0, 0, 0)
                : Color.FromArgb(0x38, 255, 255, 255));
        }

        Brush fgPrimary = isLightCard ? new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1E)) : Brushes.White;
        Brush fgSecondary = isLightCard
            ? new SolidColorBrush(Color.FromRgb(0x5E, 0x63, 0x70))
            : new SolidColorBrush(Color.FromRgb(0xD2, 0xD8, 0xE6));

        var infoStack = new StackPanel
        {
            Width = CardWidth,
            Margin = new Thickness(0)
        };

        // ── 1) Standard HeyMelody 3D case-opening pack (tightly cropped top 174px, matching macOS!) ──
        if (hasPackCaseVideo)
        {
            startOpeningAnim = null;
            double vidW = CardWidth + 14;
            double vidH = vidW * (1040.0 / 960.0); // 383.5px — trims blank lower half of 960x1040 boot.mp4
            var canvas = new Canvas
            {
                Width = CardWidth,
                Height = CaseVideoHeight,
                ClipToBounds = true
            };
            // Poster fallback underneath so open case shows instantaneously even while first frame decodes
            if (LoadCaseImage(activePack, productId) is BitmapSource poster)
            {
                var posterImg = new Image { Source = poster, Width = CardWidth, Height = 148, Stretch = Stretch.Uniform };
                Canvas.SetLeft(posterImg, 0);
                Canvas.SetTop(posterImg, (CaseVideoHeight - 148) / 2.0);
                canvas.Children.Add(posterImg);
            }
            var media = CreateHeyMelodyPlayer(activePack!, vidW, vidH, blur: 0);
            Canvas.SetLeft(media, -7);
            Canvas.SetTop(media, -14);
            canvas.Children.Add(media);
            infoStack.Children.Add(canvas);
        }

        var lowerPad = new StackPanel
        {
            Margin = hasPackCaseVideo
                ? new Thickness(16, 4, 16, 14)
                : new Thickness(16, 14, 16, 14)
        };

        if (!hasPackCaseVideo)
        {
            lowerPad.Children.Add(new TextBlock
            {
                Text = title, FontSize = 16.5, FontWeight = FontWeights.SemiBold,
                Foreground = fgPrimary, HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            lowerPad.Children.Add(MakeStatusMetaRow(effectiveSubtitle, codecBadge, codecIsHiRes, fgSecondary));
        }

        if (hasPackBgVideo && isFullCaseMode)
        {
            startOpeningAnim = null;
            var hero = new Grid { Height = 122, Margin = new Thickness(0, 6, 0, 4) };
            var pairRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var budsImg = LoadFileImage(activePack!.ConnectedBudsPath ?? "");
            var boxImg = LoadFileImage(activePack.ConnectedBoxPath ?? "");
            if (budsImg != null)
                pairRow.Children.Add(new Image { Source = budsImg, Height = 96, Margin = new Thickness(0, 0, 10, 0) });
            if (boxImg != null)
                pairRow.Children.Add(new Image { Source = boxImg, Height = 90 });
            hero.Children.Add(pairRow);
            lowerPad.Children.Add(hero);
        }
        else if (hasCustomVideo || customImg != null)
        {
            startOpeningAnim = null;
            lowerPad.Children.Add(new Grid { Height = 126 });
        }
        else if (!hasPackCaseVideo)
        {
            var stage = BuildEarbudStage(icon, formFactor, entries, activePack, productId, compact: false, out startOpeningAnim);
            lowerPad.Children.Add(stage);
        }
        else
        {
            // For standard HeyMelody case-opening video: title + status sit cleanly below the 3D case!
            lowerPad.Children.Add(new TextBlock
            {
                Text = title, FontSize = 16.5, FontWeight = FontWeights.SemiBold,
                Foreground = fgPrimary, HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            lowerPad.Children.Add(MakeStatusMetaRow(effectiveSubtitle, codecBadge, codecIsHiRes, fgSecondary));
        }

        if (hasTiles)
        {
            var grid = new UniformGrid { Columns = Math.Min(3, entries!.Count), Margin = new Thickness(-3, 8, -3, 0) };
            foreach (var entry in entries!) grid.Children.Add(MakeBatteryTile(entry, compact: true, isLightCard: isLightCard));
            lowerPad.Children.Add(grid);
        }
        else if (ring is double pct && settings.ShowBattery)
        {
            lowerPad.Children.Add(new ProgressBar
            {
                Minimum = 0, Maximum = 100, Value = pct, Height = 5, Width = 260, Margin = new Thickness(0, 10, 0, 0),
                Foreground = new SolidColorBrush(BatteryFillColor((int)pct)),
                Background = new SolidColorBrush(isLightCard ? Color.FromArgb(0x24, 0, 0, 0) : Color.FromArgb(0x38, 255, 255, 255)),
                BorderThickness = new Thickness(0)
            });
        }

        var btnGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var settingsBtn = MakePillButton(
            Loc.T("Settings"),
            isLightCard ? Color.FromArgb(0x18, 0, 0, 0) : Color.FromArgb(0xCC, 0x2C, 0x30, 0x3C),
            isLightCard ? Color.FromRgb(0x1C, 0x1E, 0x26) : Color.FromRgb(0xF0, 0xF2, 0xF7),
            height: 30, radius: 15);
        settingsBtn.Click += (_, _) => { Dismiss(); onOpenSettings?.Invoke(); };
        Grid.SetColumn(settingsBtn, 0);
        btnGrid.Children.Add(settingsBtn);

        var doneBtn = MakePillButton(Loc.T("Done"), Color.FromRgb(0x19, 0x8D, 0xF4), Colors.White, height: 30, radius: 15);
        doneBtn.Click += (_, _) => Dismiss();
        Grid.SetColumn(doneBtn, 2);
        btnGrid.Children.Add(doneBtn);
        lowerPad.Children.Add(btnGrid);

        infoStack.Children.Add(lowerPad);

        if (hasPackCaseVideo)
        {
            var clipped = new Grid { Width = CardWidth, ClipToBounds = true };
            clipped.SizeChanged += (_, _) =>
            {
                if (clipped.ActualWidth > 0 && clipped.ActualHeight > 0)
                    clipped.Clip = new RectangleGeometry(new Rect(0, 0, clipped.ActualWidth, clipped.ActualHeight), 27, 27);
            };
            clipped.Children.Add(infoStack);
            return clipped;
        }

        if (!isFullBleedBg) return infoStack;

        // ── 2) Full-bleed bgVideoRes / custom media — STRICT 340 x 352 so MediaElement NEVER blows up window size! ──
        var layered = new Grid
        {
            Width = CardWidth,
            Height = FullCardHeight,
            ClipToBounds = true,
            Clip = new RectangleGeometry(new Rect(0, 0, CardWidth, FullCardHeight), 27, 27)
        };
        if (hasPackBgVideo)
        {
            layered.Children.Add(CreateHeyMelodyPlayer(activePack!, CardWidth, FullCardHeight, blur: 0));
        }
        else if (hasCustomVideo)
        {
            var media = new MediaElement
            {
                Source = new Uri(settings.CustomMediaPath, UriKind.Absolute),
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Close,
                Stretch = Stretch.UniformToFill,
                Width = CardWidth,
                Height = FullCardHeight,
                IsMuted = true
            };
            if (settings.CustomBlur > 0.5)
                media.Effect = new BlurEffect { Radius = Math.Clamp(settings.CustomBlur, 0, 24) };
            media.MediaEnded += (_, _) =>
            {
                try { media.Position = TimeSpan.Zero; media.Play(); } catch { }
            };
            _videoPlayer = media;
            layered.Children.Add(media);
        }
        else if (customImg != null)
        {
            var img = new Image
            {
                Source = customImg,
                Stretch = Stretch.UniformToFill,
                Width = CardWidth,
                Height = FullCardHeight
            };
            if (settings.CustomBlur > 0.5)
                img.Effect = new BlurEffect { Radius = Math.Clamp(settings.CustomBlur, 0, 24) };
            layered.Children.Add(img);
        }

        var scrim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        scrim.GradientStops.Add(new GradientStop(Color.FromArgb(0xA8, 0x0E, 0x10, 0x18), 0.0));
        scrim.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 0x0E, 0x10, 0x18), 0.42));
        scrim.GradientStops.Add(new GradientStop(Color.FromArgb(0xD8, 0x0E, 0x10, 0x18), 1.0));
        layered.Children.Add(new Border { Background = scrim });
        infoStack.VerticalAlignment = VerticalAlignment.Bottom;
        layered.Children.Add(infoStack);
        return layered;
    }

    private static StackPanel MakeStatusMetaRow(string? subtitle, string? codecBadge, bool codecIsHiRes, Brush fgSecondary)
    {
        var metaRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };
        metaRow.Children.Add(new Ellipse
        {
            Width = 6.5, Height = 6.5,
            Fill = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        metaRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(subtitle) ? Loc.T("Connected") : subtitle,
            FontSize = 11.5,
            Foreground = fgSecondary,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(codecBadge))
            metaRow.Children.Add(MakeCodecPill(codecBadge, codecIsHiRes, marginLeft: 7));
        return metaRow;
    }

    private static Grid BuildEarbudStage(
        string icon, EarbudFormFactor formFactor,
        IReadOnlyList<BudsConnection.BatteryEntry>? entries,
        HeyMelodyThemePackInfo? pack, string? productId,
        bool compact,
        out Action? startOpeningAnim)
    {
        startOpeningAnim = null;
        var stage = new Grid
        {
            Height = compact ? 82 : 118,
            Margin = compact ? new Thickness(0) : new Thickness(0, 8, 0, 8)
        };
        if (!compact)
        {
            stage.Children.Add(new Ellipse
            {
                Width = 156, Height = 28, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 4),
                Fill = new RadialGradientBrush(Color.FromArgb(0x66, 0x4C, 0x77, 0xF0), Color.FromArgb(0x00, 0x4C, 0x77, 0xF0))
            });
        }

        var (leftSrc, rightSrc) = LoadThemedBudSprites(pack, productId, formFactor);
        var caseSrc = LoadCaseImage(pack, productId);
        var neckSrc = LoadAsset("earbuds_neck.png");

        bool hasEntries = entries != null && entries.Count > 0;
        bool hasL = hasEntries && entries!.Any(e => e.Name == "Left");
        bool hasR = hasEntries && entries!.Any(e => e.Name == "Right");
        bool hasC = hasEntries && entries!.Any(e => e.Name == "Case");
        bool singleLeft = hasEntries && hasL && !hasR && !hasC;
        bool singleRight = hasEntries && !hasL && hasR && !hasC;
        bool showOpenCase = hasC && formFactor != EarbudFormFactor.Neck && caseSrc != null;
        double imgH = compact ? 60 : 94;

        if (formFactor == EarbudFormFactor.Neck && neckSrc != null)
        {
            var t = new TranslateTransform(0, 22);
            stage.Children.Add(new Image { Source = neckSrc, Height = imgH + 6, RenderTransform = t, RenderTransformOrigin = new Point(0.5, 0.5) });
            startOpeningAnim = () =>
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(460)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        else if (showOpenCase)
        {
            var shift = new TranslateTransform(0, 20);
            var scale = new ScaleTransform(0.86, 0.86);
            var grp = new TransformGroup(); grp.Children.Add(scale); grp.Children.Add(shift);
            stage.Children.Add(new Image
            {
                Source = caseSrc,
                Height = compact ? 74 : 108,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = grp,
                RenderTransformOrigin = new Point(0.5, 0.5)
            });
            startOpeningAnim = () =>
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };
                var dur = TimeSpan.FromMilliseconds(500);
                var rise = new DoubleAnimation(20, 0, dur) { EasingFunction = ease };
                rise.Completed += (_, _) =>
                    shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -2.8, TimeSpan.FromMilliseconds(1500)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                shift.BeginAnimation(TranslateTransform.YProperty, rise);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1.0, dur) { EasingFunction = ease });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1.0, dur) { EasingFunction = ease });
            };
        }
        else if ((singleLeft && leftSrc != null) || (singleRight && rightSrc != null))
        {
            var src = singleLeft ? leftSrc : rightSrc;
            var shift = new TranslateTransform(0, 22);
            var rot = new RotateTransform(singleLeft ? 8 : -8);
            var grp = new TransformGroup(); grp.Children.Add(rot); grp.Children.Add(shift);
            stage.Children.Add(new Image
            {
                Source = src, Height = imgH + 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = grp, RenderTransformOrigin = new Point(0.5, 0.5)
            });
            startOpeningAnim = () =>
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 };
                var dur = TimeSpan.FromMilliseconds(500);
                var rise = new DoubleAnimation(22, 0, dur) { EasingFunction = ease };
                rise.Completed += (_, _) =>
                    shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -3.2, TimeSpan.FromMilliseconds(1400)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                shift.BeginAnimation(TranslateTransform.YProperty, rise);
                rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(singleLeft ? 8 : -8, singleLeft ? -4 : 4, dur) { EasingFunction = ease });
            };
        }
        else if (leftSrc != null && rightSrc != null)
        {
            var budsPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var tlShift = new TranslateTransform(compact ? 4 : 8, 24);
            var tlRot = new RotateTransform(10);
            var tl = new TransformGroup(); tl.Children.Add(tlRot); tl.Children.Add(tlShift);

            var trShift = new TranslateTransform(compact ? -4 : -8, 24);
            var trRot = new RotateTransform(-10);
            var tr = new TransformGroup(); tr.Children.Add(trRot); tr.Children.Add(trShift);

            budsPanel.Children.Add(new Image { Source = leftSrc, Height = imgH, Margin = new Thickness(0, 0, compact ? 2 : 14, 0), RenderTransform = tl, RenderTransformOrigin = new Point(0.5, 0.5) });
            budsPanel.Children.Add(new Image { Source = rightSrc, Height = imgH, RenderTransform = tr, RenderTransformOrigin = new Point(0.5, 0.5) });
            stage.Children.Add(budsPanel);

            startOpeningAnim = () =>
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
                var dur = TimeSpan.FromMilliseconds(520);
                var animLY = new DoubleAnimation(24, 0, dur) { EasingFunction = ease };
                var animRY = new DoubleAnimation(24, 0, dur) { EasingFunction = ease };
                animLY.Completed += (_, _) =>
                    tlShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -3.2, TimeSpan.FromMilliseconds(1400)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                animRY.Completed += (_, _) =>
                    trShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 2.8, TimeSpan.FromMilliseconds(1400)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                tlShift.BeginAnimation(TranslateTransform.YProperty, animLY);
                tlShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(compact ? 4 : 8, 0, dur) { EasingFunction = ease });
                tlRot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(10, -6, dur) { EasingFunction = ease });

                trShift.BeginAnimation(TranslateTransform.YProperty, animRY);
                trShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(compact ? -4 : -8, 0, dur) { EasingFunction = ease });
                trRot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-10, 6, dur) { EasingFunction = ease });
            };
        }
        else
        {
            stage.Children.Add(new TextBlock { Text = icon, FontSize = compact ? 32 : 44, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White });
        }
        return stage;
    }

    private static Border MakeCodecPill(string codecBadge, bool codecIsHiRes, double marginLeft)
    {
        var badgeFg = codecIsHiRes ? Color.FromRgb(0xF5, 0xC8, 0x4C) : Color.FromRgb(0xB8, 0xC6, 0xE6);
        var badgeBg = codecIsHiRes ? Color.FromArgb(0x2E, 0xF5, 0xC8, 0x4C) : Color.FromArgb(0x22, 0x6E, 0x8C, 0xF7);
        var badgeBorder = codecIsHiRes ? Color.FromArgb(0x88, 0xF5, 0xC8, 0x4C) : Color.FromArgb(0x55, 0x6E, 0x8C, 0xF7);
        return new Border
        {
            Margin = new Thickness(marginLeft, 0, 0, 0),
            Padding = new Thickness(7, 1.5, 7, 1.5),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(badgeBg),
            BorderBrush = new SolidColorBrush(badgeBorder),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = codecBadge,
                FontSize = 10,
                FontWeight = codecIsHiRes ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = new SolidColorBrush(badgeFg)
            }
        };
    }

    private static Border MakeBatteryTile(BudsConnection.BatteryEntry entry, bool compact, bool isLightCard = false)
    {
        int pct = Math.Clamp(entry.Percent, 0, 100);
        var fillColor = BatteryFillColor(pct);
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = Loc.T(entry.Name),
            FontSize = compact ? 9.5 : 10.5,
            Foreground = new SolidColorBrush(isLightCard ? Color.FromRgb(0x5E, 0x64, 0x72) : Color.FromRgb(0xA4, 0xAC, 0xBE)),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var pctRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1.5, 0, compact ? 4 : 6)
        };
        pctRow.Children.Add(new TextBlock
        {
            Text = $"{pct}%",
            FontSize = compact ? 13 : 15.5,
            FontWeight = FontWeights.Bold,
            Foreground = isLightCard ? new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1E)) : Brushes.White
        });
        if (entry.Charging)
        {
            pctRow.Children.Add(new TextBlock
            {
                Text = "⚡",
                FontSize = compact ? 10 : 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 0)
            });
        }
        stack.Children.Add(pctRow);

        var trackGrid = new Grid { Height = compact ? 3 : 4 };
        if (pct > 0)
        {
            trackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
            if (pct < 100)
                trackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - pct, GridUnitType.Star) });
            var fill = new Border
            {
                Background = new SolidColorBrush(fillColor),
                CornerRadius = new CornerRadius(2)
            };
            Grid.SetColumn(fill, 0);
            trackGrid.Children.Add(fill);
        }
        stack.Children.Add(new Border
        {
            Background = new SolidColorBrush(isLightCard ? Color.FromArgb(0x20, 0, 0, 0) : Color.FromArgb(0x28, 255, 255, 255)),
            CornerRadius = new CornerRadius(2),
            Child = trackGrid
        });

        return new Border
        {
            Margin = new Thickness(3, 0, 3, 0),
            Padding = compact ? new Thickness(6, 5, 6, 5) : new Thickness(8, 8, 8, 8),
            CornerRadius = new CornerRadius(compact ? 10 : 12),
            Background = new SolidColorBrush(entry.Charging
                ? Color.FromArgb(isLightCard ? (byte)0x20 : (byte)0x26, 0x30, 0xD1, 0x58)
                : (isLightCard ? Color.FromArgb(0x10, 0, 0, 0) : Color.FromArgb(0x1E, 255, 255, 255))),
            BorderBrush = new SolidColorBrush(entry.Charging
                ? Color.FromArgb(0x66, 0x30, 0xD1, 0x58)
                : (isLightCard ? Color.FromArgb(0x18, 0, 0, 0) : Color.FromArgb(0x2A, 255, 255, 255))),
            BorderThickness = new Thickness(1),
            Child = stack
        };
    }

    private static Button MakePillButton(string text, Color bg, Color fg, double height = 34, double radius = 17, double? width = null)
    {
        var b = new Button
        {
            Content = text, Height = height, Foreground = new SolidColorBrush(fg),
            Background = new SolidColorBrush(bg), BorderThickness = new Thickness(0),
            FontSize = 12.5, FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand
        };
        if (width.HasValue) b.Width = width.Value;
        var tpl = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(cp);
        tpl.VisualTree = border;
        b.Template = tpl;
        return b;
    }

    void Dismiss()
    {
        _life.Stop();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { try { Close(); } catch { } };
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Show (replacing any popup already on screen). Safe to call from any thread.</summary>
    public static void Show(string icon, string title, string? subtitle = null, double? percent = null, double seconds = 4,
                            bool openingAnim = false, EarbudFormFactor formFactor = EarbudFormFactor.Tws, Action? onOpenSettings = null,
                            IReadOnlyList<BudsConnection.BatteryEntry>? batteryEntries = null,
                            string? codecBadge = null, bool codecIsHiRes = false,
                            PopupSettings? settings = null, PopupTheme? overrideTheme = null,
                            string? productId = null, int? colorId = null)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var old = _current; _current = null;
                if (old != null) { old._life.Stop(); old.Close(); }
                var t = new ToastWindow(icon, title, subtitle, percent, seconds, openingAnim, formFactor, onOpenSettings,
                    batteryEntries, codecBadge, codecIsHiRes, settings, overrideTheme, productId, colorId);
                _current = t;
                t.Closed += (_, _) => { if (_current == t) _current = null; };
                t.Show();
                t._life.Start();
            }
            catch { }
        });
    }
}
