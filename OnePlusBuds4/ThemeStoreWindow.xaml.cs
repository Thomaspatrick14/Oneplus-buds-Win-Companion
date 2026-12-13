using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace OnePlusBuds4;

public partial class ThemeStoreWindow : Window
{
    private readonly string _connectedPid;
    private readonly int? _connectedColor;
    private readonly PopupSettings _popupSettings;
    private readonly Action<HeyMelodyTheme, bool> _onApplyTheme; // (theme, showPreview)

    private List<HeyMelodyTheme> _themes = new();
    private HashSet<string> _installed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, double> _progress = new();
    private readonly Dictionary<string, BitmapImage> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _thumbBorders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _thumbFetching = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastProgressRender = DateTime.MinValue;
    private CancellationTokenSource? _loadCts;
    private bool _suppress;
    private bool _loading;
    private bool _busyAll;

    private record ModelChoice(string Id, string Name) { public override string ToString() => $"{Name}  ·  {Id}"; }
    private record ColorChoice(int? Color, string Label) { public override string ToString() => Label; }
    private record RegionChoice(HeyMelodyRegion Region) { public override string ToString() => Region.ToString(); }

    public ThemeStoreWindow(
        string connectedProductId,
        int? connectedColorId,
        PopupSettings popupSettings,
        Action<HeyMelodyTheme, bool> onApplyTheme)
    {
        _connectedPid = string.IsNullOrWhiteSpace(connectedProductId) ? "067814" : connectedProductId.ToUpperInvariant();
        _connectedColor = connectedColorId;
        _popupSettings = popupSettings;
        _onApplyTheme = onApplyTheme;

        InitializeComponent();
        if (Loc.Ru) Loc.Apply(this);
        SourceInitialized += (_, _) => MainWindow.EnableDarkMode(this);
        Closed += (_, _) => { try { _loadCts?.Cancel(); } catch { } };

        InitCombos();
        Loaded += async (_, _) => await LoadThemesAsync();
    }

    private Style PillStyle => (Style)FindResource("Pill");

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void InitCombos()
    {
        _suppress = true;
        try
        {
            var models = ModelCatalog.All
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(p => new ModelChoice(p.Id, p.Name))
                .ToArray();
            ModelCombo.ItemsSource = models;
            int mIdx = Array.FindIndex(models, m => m.Id.Equals(_connectedPid, StringComparison.OrdinalIgnoreCase));
            ModelCombo.SelectedIndex = mIdx >= 0 ? mIdx : 0;

            var colors = new List<ColorChoice> { new(null, Loc.T("All")) };
            for (int c = 0; c <= 16; c++) colors.Add(new(c, c.ToString()));
            ColorCombo.ItemsSource = colors;
            if (_connectedColor is >= 0 and <= 16)
                ColorCombo.SelectedIndex = _connectedColor.Value + 1;
            else
                ColorCombo.SelectedIndex = 0;

            var regions = Enum.GetValues<HeyMelodyRegion>().Select(r => new RegionChoice(r)).ToArray();
            RegionCombo.ItemsSource = regions;
            RegionCombo.SelectedIndex = 0; // CN
        }
        finally { _suppress = false; }
    }

    private string SelectedPid => (ModelCombo.SelectedItem as ModelChoice)?.Id ?? _connectedPid;
    private int? SelectedColor => (ColorCombo.SelectedItem as ColorChoice)?.Color;
    private HeyMelodyRegion SelectedRegion => (RegionCombo.SelectedItem as RegionChoice)?.Region ?? HeyMelodyRegion.CN;

    private async void OnModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        _suppress = true;
        if (!SelectedPid.Equals(_connectedPid, StringComparison.OrdinalIgnoreCase))
            ColorCombo.SelectedIndex = 0; // All colors when switching model manually
        _suppress = false;
        await LoadThemesAsync();
    }

    private async void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        await LoadThemesAsync();
    }

    private async void OnLoadClick(object sender, RoutedEventArgs e) => await LoadThemesAsync();

    private async void OnQuickMyBuds(object sender, RoutedEventArgs e) =>
        await SwitchCatalogAsync(_connectedPid, _connectedColor);

    private async void OnQuickEncoX4(object sender, RoutedEventArgs e) =>
        await SwitchCatalogAsync("06EC10", 3);

    private async void OnQuickEncoFree4(object sender, RoutedEventArgs e) =>
        await SwitchCatalogAsync("068C10", 1);

    private async void OnQuickEncoAir5Pro(object sender, RoutedEventArgs e) =>
        await SwitchCatalogAsync("06C410", 1);

    private async Task SwitchCatalogAsync(string pid, int? color)
    {
        _suppress = true;
        try
        {
            if (ModelCombo.ItemsSource is ModelChoice[] models)
            {
                int idx = Array.FindIndex(models, m => m.Id.Equals(pid, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) ModelCombo.SelectedIndex = idx;
            }
            RegionCombo.SelectedIndex = 0; // CN
            ColorCombo.SelectedIndex = color is >= 0 and <= 16 ? color.Value + 1 : 0;
        }
        finally { _suppress = false; }
        await LoadThemesAsync();
    }

    private async Task LoadThemesAsync()
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        _loading = true;
        LoadBtn.IsEnabled = false;
        DownloadAllBtn.IsEnabled = false;
        ErrorBorder.Visibility = Visibility.Collapsed;
        FewThemesHint.Visibility = Visibility.Collapsed;
        StatusLineText.Text = Loc.T("Loading themes…");
        ThemesListPanel.Children.Clear();

        try
        {
            var pid = SelectedPid;
            var col = SelectedColor;
            var reg = SelectedRegion;
            var fetched = await HeyMelodyStoreClient.ListThemesAsync(pid, col, reg, ct);
            if (ct.IsCancellationRequested) return;
            _themes = fetched;
            _installed = HeyMelodyStoreClient.InstalledFolders();
            RenderThemes();

            if (_themes.Count == 0)
            {
                StatusLineText.Text = Loc.T("No themes published for this model yet");
            }
            else
            {
                long total = _themes.Sum(t => t.TotalBytes);
                StatusLineText.Text = $"{_themes.Count} · {HeyMelodyStoreClient.FormatBytes(total)}";
            }
            FewThemesHint.Visibility = (_themes.Count <= 1 && !pid.Equals("06EC10", StringComparison.OrdinalIgnoreCase))
                ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorBorder.Visibility = Visibility.Visible;
            StatusLineText.Text = "";
        }
        finally
        {
            _loading = false;
            LoadBtn.IsEnabled = true;
            DownloadAllBtn.IsEnabled = !_busyAll && _themes.Count > 0;
        }
    }

    private bool IsActiveTheme(HeyMelodyTheme t)
    {
        string? activeForConn = _popupSettings.GetActivePackFolder(_connectedPid);
        if (!string.IsNullOrWhiteSpace(activeForConn))
            return activeForConn.Equals(t.FolderName, StringComparison.OrdinalIgnoreCase);
        string? activeForModel = _popupSettings.GetActivePackFolder(t.ProductId);
        if (!string.IsNullOrWhiteSpace(activeForModel))
            return activeForModel.Equals(t.FolderName, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(_popupSettings.CustomMediaPath))
        {
            string folder = HeyMelodyStoreClient.FolderPath(t);
            return _popupSettings.CustomMediaPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private void RenderThemes()
    {
        ThemesListPanel.Children.Clear();
        int dlCount = _themes.Count(t => _installed.Contains(t.FolderName));
        DownloadedCountText.Text = dlCount > 0 ? $"{Loc.T("Downloaded")}: {dlCount}" : "";

        if (_themes.Count == 0)
        {
            ThemesListPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("No themes loaded"),
                Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x82, 0x96)),
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 40, 0, 40)
            });
            return;
        }

        for (int i = 0; i < _themes.Count; i++)
        {
            var t = _themes[i];
            ThemesListPanel.Children.Add(BuildThemeRow(t));
            if (i < _themes.Count - 1)
            {
                ThemesListPanel.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)),
                    Margin = new Thickness(0, 6, 0, 6)
                });
            }
        }
    }

    private Grid BuildThemeRow(HeyMelodyTheme t)
    {
        bool installed = _installed.Contains(t.FolderName);
        bool active = IsActiveTheme(t);
        bool downloading = _progress.TryGetValue(t.Id, out double frac);

        var row = new Grid { Margin = new Thickness(2, 2, 2, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Thumbnail
        var thumbBorder = new Border
        {
            Width = 48, Height = 48, CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x29, 0x36)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            ClipToBounds = true
        };
        var imgSource = TryGetCachedOrLocalThumb(t, installed, thumbBorder);
        if (imgSource != null)
            thumbBorder.Child = new Image { Source = imgSource, Stretch = Stretch.UniformToFill };
        else
            thumbBorder.Child = new TextBlock { Text = "🎧", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(thumbBorder, 0);
        row.Children.Add(thumbBorder);

        // Info column
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new WrapPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = t.GetDisplayName(Loc.Ru),
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        titleRow.Children.Add(MakeTag($"c{t.Color}", false));
        if (t.Anim != null) titleRow.Children.Add(MakeTag(t.Anim.SizeText, false));
        if (t.DarkAnim != null) titleRow.Children.Add(MakeTag(Loc.T("night"), false));
        if (installed) titleRow.Children.Add(MakeTag(Loc.T("downloaded"), false));
        if (active) titleRow.Children.Add(MakeTag(Loc.T("active"), true));
        info.Children.Add(titleRow);

        string sub = $"ID {t.ThemeId}" + (string.IsNullOrWhiteSpace(t.Summary) ? "" : $"  ·  {t.Summary}");
        info.Children.Add(new TextBlock
        {
            Text = sub,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x90, 0xA0)),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 3, 8, 0)
        });
        Grid.SetColumn(info, 2);
        row.Children.Add(info);

        // Action column
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (downloading)
        {
            var progCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 120 };
            progCol.Children.Add(new ProgressBar
            {
                Minimum = 0, Maximum = 100, Value = frac * 100.0, Height = 6,
                Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0x77, 0xF0)),
                Background = new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255)),
                BorderThickness = new Thickness(0)
            });
            progCol.Children.Add(new TextBlock
            {
                Text = $"{(int)(frac * 100)}%",
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xB0)),
                FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0)
            });
            actions.Children.Add(progCol);
        }
        else if (!t.HasAnim)
        {
            actions.Children.Add(new TextBlock
            {
                Text = Loc.T("Preview only"),
                Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x82, 0x96)),
                FontSize = 11, VerticalAlignment = VerticalAlignment.Center
            });
        }
        else if (installed)
        {
            if (!active)
            {
                var useBtn = new Button { Content = Loc.T("Use"), Style = PillStyle, Tag = "sel" };
                useBtn.Click += (_, _) => ActivateInstalled(t, preview: false);
                actions.Children.Add(useBtn);
            }
            var prevBtn = new Button { Content = Loc.T("Preview"), Style = PillStyle };
            prevBtn.Click += (_, _) => ActivateInstalled(t, preview: true);
            actions.Children.Add(prevBtn);

            var redoBtn = new Button { Content = Loc.T("Redo"), Style = PillStyle };
            redoBtn.Click += async (_, _) => await DownloadOneAsync(t);
            actions.Children.Add(redoBtn);

            var dirBtn = new Button { Content = "📁", Style = PillStyle, ToolTip = Loc.T("Open folder") };
            dirBtn.Click += (_, _) => OpenInExplorer(HeyMelodyStoreClient.FolderPath(t));
            actions.Children.Add(dirBtn);
        }
        else
        {
            var dlBtn = new Button { Content = Loc.T("Download"), Style = PillStyle, Tag = "sel" };
            dlBtn.Click += async (_, _) => await DownloadOneAsync(t);
            actions.Children.Add(dlBtn);
        }

        Grid.SetColumn(actions, 3);
        row.Children.Add(actions);
        return row;
    }

    private BitmapImage? TryGetCachedOrLocalThumb(HeyMelodyTheme t, bool installed, Border hostBorder)
    {
        if (installed)
        {
            var local = HeyMelodyStoreClient.FindLocalThumbnail(HeyMelodyStoreClient.FolderPath(t));
            if (local != null)
            {
                if (_thumbCache.TryGetValue(local, out var cachedLocal)) return cachedLocal;
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(local, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 96;
                    bmp.EndInit();
                    bmp.Freeze();
                    _thumbCache[local] = bmp;
                    return bmp;
                }
                catch { }
            }
        }
        if (!string.IsNullOrWhiteSpace(t.PreviewImageUrl))
        {
            string url = t.PreviewImageUrl;
            if (_thumbCache.TryGetValue(url, out var cachedRemote)) return cachedRemote;
            _thumbBorders[url] = hostBorder;
            if (_thumbFetching.Add(url))
            {
                _ = LoadRemoteThumbAsync(url);
            }
        }
        return null;
    }

    private async Task LoadRemoteThumbAsync(string url)
    {
        try
        {
            byte[]? bytes = await HeyMelodyStoreClient.DownloadBytesAsync(url);
            if (bytes == null || bytes.Length == 0) return;
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 96;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            await Dispatcher.InvokeAsync(() =>
            {
                _thumbCache[url] = bmp;
                if (_thumbBorders.TryGetValue(url, out var border))
                    border.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
            });
        }
        catch { }
    }

    private static Border MakeTag(string text, bool highlight) =>
        new()
        {
            Margin = new Thickness(0, 0, 4, 2),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(highlight
                ? Color.FromArgb(0x2E, 0x30, 0xD1, 0x58)
                : Color.FromArgb(0x26, 0x4C, 0x77, 0xF0)),
            BorderBrush = new SolidColorBrush(highlight
                ? Color.FromArgb(0x70, 0x30, 0xD1, 0x58)
                : Color.FromArgb(0x55, 0x4C, 0x77, 0xF0)),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(highlight
                    ? Color.FromRgb(0x64, 0xE6, 0x84)
                    : Color.FromRgb(0xB2, 0xC6, 0xFF))
            }
        };

    private void ActivateInstalled(HeyMelodyTheme t, bool preview)
    {
        string? video = HeyMelodyStoreClient.FindBootVideo(HeyMelodyStoreClient.FolderPath(t));
        if (string.IsNullOrEmpty(video)) return;
        _onApplyTheme(t, preview);
        StatusLineText.Text = $"{Loc.T("Active pack")}: {t.GetDisplayName(Loc.Ru)}";
        RenderThemes();
    }

    private void ReportDownloadProgress(long themeId, double frac)
    {
        _progress[themeId] = frac;
        var now = DateTime.UtcNow;
        if (frac >= 0.99 || (now - _lastProgressRender).TotalMilliseconds >= 140)
        {
            _lastProgressRender = now;
            RenderThemes();
        }
    }

    private async Task DownloadOneAsync(HeyMelodyTheme t)
    {
        if (_progress.ContainsKey(t.Id) || _busyAll) return;
        ErrorBorder.Visibility = Visibility.Collapsed;
        _progress[t.Id] = 0;
        RenderThemes();
        try
        {
            var prog = new Progress<double>(f => ReportDownloadProgress(t.Id, f));
            await HeyMelodyStoreClient.DownloadAndInstallAsync(t, prog);
            _installed.Add(t.FolderName);
            _progress.Remove(t.Id);
            _onApplyTheme(t, true);
            StatusLineText.Text = $"{Loc.T("Active pack")}: {t.GetDisplayName(Loc.Ru)}";
            RenderThemes();
        }
        catch (Exception ex)
        {
            _progress.Remove(t.Id);
            ErrorText.Text = $"{t.GetDisplayName(Loc.Ru)}: {ex.Message}";
            ErrorBorder.Visibility = Visibility.Visible;
            RenderThemes();
        }
    }

    private async void OnDownloadAllClick(object sender, RoutedEventArgs e)
    {
        if (_busyAll || _loading) return;
        var pending = _themes.Where(t => t.HasAnim && !_installed.Contains(t.FolderName)).ToList();
        if (pending.Count == 0)
        {
            StatusLineText.Text = Loc.T("Everything for this model is already downloaded");
            return;
        }
        _busyAll = true;
        DownloadAllBtn.IsEnabled = false;
        ErrorBorder.Visibility = Visibility.Collapsed;
        int ok = 0;
        try
        {
            foreach (var t in pending)
            {
                StatusLineText.Text = $"{Loc.T("Download")} {ok + 1} / {pending.Count}: {t.GetDisplayName(Loc.Ru)}…";
                _progress[t.Id] = 0;
                RenderThemes();
                var prog = new Progress<double>(f => ReportDownloadProgress(t.Id, f));
                await HeyMelodyStoreClient.DownloadAndInstallAsync(t, prog);
                _installed.Add(t.FolderName);
                _progress.Remove(t.Id);
                ok++;
                RenderThemes();
            }
            StatusLineText.Text = $"{Loc.T("Downloaded")}: {ok}";
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorBorder.Visibility = Visibility.Visible;
        }
        finally
        {
            _busyAll = false;
            DownloadAllBtn.IsEnabled = _themes.Count > 0;
            RenderThemes();
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(HeyMelodyStoreClient.ThemesRoot);
        OpenInExplorer(HeyMelodyStoreClient.ThemesRoot);
    }

    private static void OpenInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); }
        catch { }
    }
}
