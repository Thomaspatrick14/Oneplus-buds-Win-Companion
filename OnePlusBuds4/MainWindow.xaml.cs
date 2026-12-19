using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinForms = System.Windows.Forms;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace OnePlusBuds4;

public partial class MainWindow : Window
{
    // ── Custom title bar ──
    private void OnTitleBarDrag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) WindowState = WindowState.Minimized;
        else DragMove();
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnClose(object sender, RoutedEventArgs e)
    {
        _wasConnected = false;
        _reconnectTimer?.Stop();
        _pollTimer?.Stop();
        _flashTimer?.Stop();
        _bcWatchTimer?.Stop();
        _buds?.Close();
        _blueCaster.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        _logWindow.AllowClose = true;
        _logWindow.Close();
        Environment.Exit(0);
    }
    private void OnAbout(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();
    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        _logWindow.Owner = this;
        _logWindow.Show();
        _logWindow.Activate();
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        var res = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
        if (res != null)
        {
            using var stream = asm.GetManifestResourceStream(res)!;
            return new System.Drawing.Icon(stream);
        }
        return System.Drawing.SystemIcons.Application;
    }

    private BudsConnection? _buds;
    private bool _ready;
    private bool _connecting;
    private EarbudProfile _profile = ModelCatalog.DefaultProfile;
    private string? _detectedProductId;
    private int? _detectedColorId;
    private string _firmwareVersion = "";
    private HashSet<ushort> _supportedCmds = new();
    private readonly HashSet<byte> _reportedSwitches = new();
    private byte? _currentBudsCodec;
    private byte[] _offeredBudsCodecs = Array.Empty<byte>();
    private bool _pushSubscribed;
    private bool _inEarSensorSeen;
    private bool _lidClosedDisconnect;
    private DateTime _lastFallAlert = DateTime.MinValue;
    private (byte?, byte?, byte?) _lastWearTuple;
    private ushort _ancHoldMask;
    private bool _ancHoldSupported;
    private bool _tapSensSupported;
    private int _tapSensitivity = 3;
    private byte _gameSoundSelected;
    private byte[] _gameSoundAvailable = Array.Empty<byte>();
    private bool _preferredDeviceSupported;
    private string? _preferredDeviceMac;
    private readonly Dictionary<byte, int> _realmeDynamicBands = new();
    private readonly Dictionary<byte, Slider> _realmeDynamicSliders = new();
    private readonly Dictionary<byte, TextBlock> _realmeDynamicValues = new();
    private bool _personalAncStored;
    private bool _fitTestRunning;
    private bool _personalAncRunning;
    private FitTestDialog? _fitDialog;
    private GoldenSoundDialog? _goldenDialog;
    private PersonalAncDialog? _personalAncDialog;
    private List<BudsConnection.GoldenRecord> _goldenRecords = new();
    private uint _goldenActiveUid;
    private BudsConnection.GoldenFilterReply? _goldenHearingFilter;
    private BudsConnection.GoldenFilterReply? _goldenScanFilter;
    private string _goldenStage = "idle";
    private int _goldenStep;
    private int _goldenSliderIdx = BudsConnection.GoldenStartIndex;
    private uint _goldenSessionUid;
    private string _goldenSessionName = "Profile 1";
    private sbyte[] _goldenSessionValues = Enumerable.Repeat((sbyte)-25, 12).ToArray();
    private byte[] _goldenSessionScan = Array.Empty<byte>();
    private DateTime _goldenLastToneSent = DateTime.MinValue;
    private System.Threading.CancellationTokenSource? _goldenToneCts;
    private readonly Dictionary<ushort, Button> _ancHoldButtons = new();
    private bool _suppressEvents;
    private bool? _bothInCase;
    private bool? _anyInEar;
    private bool _wasConnected;
    private bool _batteryNotificationShown;
    private string? _lastBatterySummary;
    private List<BudsConnection.BatteryEntry> _batteryEntries = new();
    private DateTime _connectedAt = DateTime.MinValue;
    private DateTime _lastLidPopupAt = DateTime.MinValue;
    private byte _flashingSide;
    private System.Windows.Threading.DispatcherTimer? _flashTimer;
    private WinForms.NotifyIcon? _tray;
    private System.Windows.Threading.DispatcherTimer? _pollTimer;
    private System.Windows.Threading.DispatcherTimer? _reconnectTimer;
    private readonly PacketLogWindow _logWindow = new();
    private readonly BlueCasterClient _blueCaster = new();
    private BlueCasterClient.BcProfileSummary? _bcProfile;
    private bool _bcSuppressEvents;
    private bool _bcApplying;
    private bool _bcAdvExpanded;
    private bool _bcVolSuppress;
    private int? _bcVolHeldPercent;
    private int _bcLastNonZeroVol = 50;
    private DateTime _bcVolLastSent = DateTime.MinValue;
    private DateTime _bcLinkLastUi = DateTime.MinValue;
    private System.Threading.CancellationTokenSource? _bcVolReleaseCts;
    private System.Windows.Threading.DispatcherTimer? _bcWatchTimer;
    private readonly PopupSettings _popupSettings = PopupSettings.Load();
    private readonly Dictionary<PopupTheme, Button> _popupThemeButtons = new();
    private bool _popupSuppressEvents;
    private System.Threading.CancellationTokenSource? _autoThemeCts;
    private UpdateChecker.UpdateInfo? _availableUpdate;
    private readonly HashSet<string> _collapsedCards = new(StringComparer.Ordinal);
    private int _reconnectTicks;

    // Dynamic control references
    private readonly Dictionary<string, Button> _noiseButtons = new();
    private readonly Dictionary<string, Button> _levelButtons = new();
    private readonly Dictionary<string, Button> _scopeButtons = new();
    private Button? _vocalTransBtn;
    private Button? _normalTransBtn;
    private readonly Dictionary<byte, Button> _eqButtons = new();
    private readonly Dictionary<byte, ToggleButton> _switchToggles = new();
    private readonly Dictionary<byte, bool> _switchState = new();
    private int[] _eqBands = BudsConnection.EqBands;
    private Slider[] _bands = Array.Empty<Slider>();
    private byte _spatialMode;
    private int _headMotionType;
    private bool _findingEarbuds;
    private List<BudsConnection.MultiConnectDevice> _multiDevices = new();

    [System.Runtime.InteropServices.DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    internal static void EnableDarkMode(Window window)
    {
        try
        {
            var helper = new System.Windows.Interop.WindowInteropHelper(window);
            if (helper.Handle != IntPtr.Zero)
            {
                int dark = 1;
                DwmSetWindowAttribute(helper.Handle, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(helper.Handle, 19, ref dark, sizeof(int));
            }
        }
        catch { }
    }

    private record DeviceItem(string Name, string Mac) { public override string ToString() => Name; }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private static extern uint RegisterWindowMessage(string lpString);

    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVNODES_CHANGED = 0x0007;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private uint _taskbarCreatedMsg;

    public MainWindow() : this(false) { }

    public MainWindow(bool startMinimized)
    {
        InitializeComponent();
        InitCollapsibleCards();
        SetupTray();

        var helper = new System.Windows.Interop.WindowInteropHelper(this);
        helper.EnsureHandle();
        EnableDarkMode(this);

        var source = System.Windows.Interop.HwndSource.FromHwnd(helper.Handle);
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
        source?.AddHook(WndProc);

        StateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            _wasConnected = false;
            _reconnectTimer?.Stop();
            _pollTimer?.Stop();
            _bcWatchTimer?.Stop();
            _buds?.Close();
            _blueCaster.Dispose();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            _logWindow.AllowClose = true;
            _logWindow.Close();
            Environment.Exit(0);
        };

        if (startMinimized) { WindowState = WindowState.Minimized; Hide(); }
        _ = InitAppAsync();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            if (_tray != null) _tray.Visible = true;
        }
        else if (msg == WM_DEVICECHANGE)
        {
            int wp = wParam.ToInt32();
            if ((wp == DBT_DEVNODES_CHANGED || wp == DBT_DEVICEARRIVAL) && !_ready && !_connecting)
            {
                var mac = SelectedMac();
                if (mac != null)
                {
                    string? devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name;
                    if (IsDeviceAvailable(mac, devName))
                    {
                        _reconnectTimer?.Stop();
                        _ = ConnectAsync(mac);
                    }
                }
            }
        }
        return IntPtr.Zero;
    }

    private bool IsDeviceAvailable(string mac, string? devName) =>
        BudsConnection.IsDeviceConnected(mac, devName)
        || (_blueCaster.IsConnected && _blueCaster.IsStreamingDevice(mac));

    private async Task InitAppAsync()
    {
        if (Loc.Ru) Loc.Apply(this);
        InitHeadMotionCombo();
        InitBlueCasterCombos();
        InitPopupSettingsUi();
        _blueCaster.StateChanged += OnBlueCasterStateChanged;
        _blueCaster.LinkUpdated += OnBlueCasterLinkUpdated;
        _blueCaster.Disconnected += OnBlueCasterDisconnected;
        await Task.Run(() => _blueCaster.TryConnect(1500));
        StartBlueCasterWatcher();
        LoadDevices();
        PopulateSlotCombo();
        InitGestureCombos();
        SetControlsEnabled(false);
        RefreshBlueCasterUi();
        UpdateStartupCheckState();
        ScheduleUpdateCheck();
        await AutoConnectAsync();
    }

    private void ScheduleUpdateCheck()
    {
        if (!UpdateChecker.IsConfigured) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(3500);
                var info = await UpdateChecker.CheckLatestAsync(manual: false);
                if (info == null) return;
                await Dispatcher.InvokeAsync(() =>
                {
                    _availableUpdate = info;
                    UpdateBannerTitle.Text = $"{Loc.T("Update available")}: v{info.Version}";
                    if (!string.IsNullOrWhiteSpace(info.SummaryLine))
                    {
                        UpdateBannerSub.Text = info.SummaryLine;
                        UpdateBannerSub.Visibility = Visibility.Visible;
                    }
                    UpdateBanner.Visibility = Visibility.Visible;
                });
            }
            catch { }
        });
    }

    private void OnUpdateDownloadClick(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate != null)
            UpdateChecker.OpenUrl(_availableUpdate.DownloadUrl ?? _availableUpdate.ReleaseUrl);
    }

    private void OnUpdateDismissClick(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate != null)
            UpdateChecker.SetSkippedTag(_availableUpdate.Tag);
        UpdateBanner.Visibility = Visibility.Collapsed;
    }

    private void StartBlueCasterWatcher()
    {
        if (_bcWatchTimer != null) return;
        _bcWatchTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _bcWatchTimer.Tick += async (_, _) =>
        {
            if (_blueCaster.IsConnected) return;
            bool ok = await Task.Run(() => _blueCaster.TryConnect(500));
            if (!ok) return;
            LoadDevices();
            RefreshBlueCasterUi();
            UpdateTrayBlueCasterMenu();
            if (!_ready && !_connecting)
            {
                var mac = SelectedMac();
                if (mac != null && _blueCaster.IsStreamingDevice(mac))
                    await ConnectAsync(mac);
            }
        };
        _bcWatchTimer.Start();
    }

    // ── Device list ──
    private void LoadDevices()
    {
        string? prevMac = SelectedMac();
        var merged = new List<(string Name, string Mac)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, mac) in BudsConnection.PairedDevices())
        {
            if (!BudsConnection.IsSupportedName(name)) continue;
            string norm = BlueCasterClient.NormalizeMac(mac);
            if (seen.Add(norm)) merged.Add((name, norm));
        }

        if (_blueCaster.IsConnected)
        {
            var snap = _blueCaster.Snapshot;
            foreach (var p in snap.Profiles)
            {
                if (p.LeAudio || string.IsNullOrWhiteSpace(p.DeviceAddress)) continue;
                string name = !string.IsNullOrWhiteSpace(p.DeviceName) ? p.DeviceName : p.Name;
                if (!BudsConnection.IsSupportedName(name)) continue;
                string norm = BlueCasterClient.NormalizeMac(p.DeviceAddress);
                if (seen.Add(norm)) merged.Add((name, norm));
            }
            foreach (var d in snap.Devices)
            {
                if (string.IsNullOrWhiteSpace(d.Address) || !BudsConnection.IsSupportedName(d.Name)) continue;
                string norm = BlueCasterClient.NormalizeMac(d.Address);
                if (seen.Add(norm)) merged.Add((d.Name, norm));
            }
        }

        DeviceCombo.Items.Clear();
        DeviceItem? preferred = null;
        DeviceItem? fallback = null;
        DeviceItem? prevItem = null;
        DeviceItem? streamingItem = null;
        string? prevNorm = string.IsNullOrWhiteSpace(prevMac) ? null : BlueCasterClient.NormalizeMac(prevMac);
        string? streamAddr = _blueCaster.IsConnected ? _blueCaster.StreamingDeviceAddress() : null;
        string? streamNorm = string.IsNullOrWhiteSpace(streamAddr) ? null : BlueCasterClient.NormalizeMac(streamAddr);

        foreach (var (name, mac) in merged)
        {
            var n = name.ToLowerInvariant();
            var item = new DeviceItem(name, mac);
            DeviceCombo.Items.Add(item);

            string itemNorm = BlueCasterClient.NormalizeMac(mac);
            if (prevNorm != null && itemNorm == prevNorm)
                prevItem = item;
            if (streamNorm != null && itemNorm == streamNorm)
                streamingItem = item;

            bool isOnePlus = n.Contains("oneplus") && n.Contains("buds");
            if (isOnePlus)
            {
                if (preferred == null || n.Contains("buds pro 4") || n.Contains("buds 4")) preferred = item;
            }
            else
            {
                fallback ??= item;
            }
        }
        preferred ??= fallback;

        // Remember last successfully connected device (upstream v1.2.0) when still in list
        DeviceItem? lastItem = null;
        string? lastMac = LoadLastDeviceMac();
        if (lastMac != null)
        {
            string lastNorm = BlueCasterClient.NormalizeMac(lastMac);
            foreach (var obj in DeviceCombo.Items)
            {
                if (obj is DeviceItem d && BlueCasterClient.NormalizeMac(d.Mac) == lastNorm)
                {
                    lastItem = d;
                    break;
                }
            }
        }

        preferred = (!_ready && streamingItem != null) ? streamingItem : (prevItem ?? lastItem ?? preferred);
        if (preferred != null)
        {
            DeviceCombo.SelectedItem = preferred;
            UpdateProfileForDevice(preferred.Name, resetHardwareId: true);
            SetStatus("Select a device and press Connect");
        }
        else
        {
            DeviceCombo.Text = "";
            UpdateProfileForDevice(null, resetHardwareId: true);
            SetStatus(BudsConnection.PairedDevices().Count > 0
                ? "Pick a device or type a MAC, then Connect"
                : "No paired OnePlus Buds found — pair in Windows Bluetooth settings or paste MAC");
        }
        RefreshBlueCasterUi();
        UpdateTrayBlueCasterMenu();
    }

    // ── Last-used device (stored next to Loc's lang.txt, compatible with upstream v1.2.0) ──
    private static readonly string LastDeviceFile = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnePlusBuds", "last_device.txt");

    private static string? LoadLastDeviceMac()
    {
        try
        {
            if (!System.IO.File.Exists(LastDeviceFile)) return null;
            var mac = System.IO.File.ReadAllText(LastDeviceFile).Trim();
            return mac.Length > 0 ? mac : null;
        }
        catch { return null; }
    }

    private static void SaveLastDeviceMac(string mac)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(LastDeviceFile);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(LastDeviceFile, mac);
        }
        catch { }
    }

    private void OnDeviceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        string? name = (DeviceCombo.SelectedItem as DeviceItem)?.Name;
        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(DeviceCombo.Text))
            name = DeviceCombo.Text;
        UpdateProfileForDevice(name, resetHardwareId: true);
        RefreshBlueCasterUi();
        UpdateTrayBlueCasterMenu();
    }

    private void UpdateProfileForDevice(string? name, bool resetHardwareId)
    {
        if (resetHardwareId)
        {
            _detectedProductId = null;
            _detectedColorId = null;
            _firmwareVersion = "";
            _supportedCmds.Clear();
            _reportedSwitches.Clear();
            _currentBudsCodec = null;
            _offeredBudsCodecs = Array.Empty<byte>();
            _ancHoldMask = 0;
            _ancHoldSupported = false;
            _tapSensSupported = false;
            _gameSoundAvailable = Array.Empty<byte>();
            _preferredDeviceSupported = false;
            _preferredDeviceMac = null;
            _realmeDynamicBands.Clear();
            _personalAncStored = false;
            _goldenHearingFilter = null;
            _goldenScanFilter = null;
        }
        var resolved = ModelCatalog.Resolve(_detectedProductId, name);
        _inEarSensorSeen = LoadInEarSeenFlag(resolved.Id);
        _goldenRecords = LoadGoldenRecords(resolved.Id);
        ApplyDeviceProfile(resolved);
        ScheduleAutoThemeDownload(_detectedProductId ?? resolved.Id, _detectedColorId);
    }

    private Style PillStyle => (Style)FindResource("Pill");
    private Style TogglePillStyle => (Style)FindResource("TogglePill");

    private void ApplyDeviceProfile(EarbudProfile profile)
    {
        _profile = profile;
        string display = CurrentModelName();
        if (TitleText != null) TitleText.Text = display;
        if (DeviceTitleText != null) DeviceTitleText.Text = display;
        Title = display;
        UpdateModelMetaText();

        RebuildNoiseUi();
        RebuildEqUi();
        RebuildSpatialUi();
        RebuildBassCardUi();
        CustomEqCard.Visibility = profile.SupportsCustomEq ? Visibility.Visible : Visibility.Collapsed;
        if (profile.SupportsCustomEq)
            BuildBands(profile.CustomEqBands.Length > 0 ? profile.CustomEqBands : BudsConnection.EqBands);
        RebuildSmartFeaturesUi();
        DualConnectCard.Visibility = profile.SupportsDualConnection ? Visibility.Visible : Visibility.Collapsed;
        MultiRefreshBtn.Visibility = profile.SupportsMultiConnectManager ? Visibility.Visible : Visibility.Collapsed;
        EarbudControlsCard.Visibility = profile.SupportsGestures ? Visibility.Visible : Visibility.Collapsed;
        UpdateGestureUiForProfile();

        UpdateTrayTooltip(display);
        SetControlsEnabled(_ready);
        RefreshBlueCasterUi();
    }

    private void RebuildBassCardUi()
    {
        bool show3Band = _profile.SupportsDynamicSound3Band;
        BassCard.Visibility = (_profile.SupportsBassWave || show3Band) ? Visibility.Visible : Visibility.Collapsed;
        if (BassCardHeader != null)
            BassCardHeader.Text = Loc.T(show3Band ? "DYNAMIC SOUND (3-BAND)" : "BASSWAVE™");
        if (BassWaveControls != null)
            BassWaveControls.Visibility = show3Band ? Visibility.Collapsed : Visibility.Visible;
        if (show3Band) BassSlider.Visibility = Visibility.Collapsed;
        if (RealmeDynamicPanel == null) return;
        RealmeDynamicPanel.Visibility = show3Band ? Visibility.Visible : Visibility.Collapsed;
        if (!show3Band) return;
        RealmeDynamicPanel.Children.Clear();
        _realmeDynamicSliders.Clear();
        _realmeDynamicValues.Clear();
        var loBrush = (System.Windows.Media.Brush)new BrushConverter().ConvertFrom("#9AA0B0")!;
        var accBrush = (System.Windows.Media.Brush)new BrushConverter().ConvertFrom("#4C77F0")!;
        foreach (var (bandId, labelKey) in new (byte, string)[] { (0, "Low"), (1, "Mid"), (2, "High") })
        {
            var captured = bandId;
            var row = new Grid { Margin = new Thickness(2, 4, 2, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            var lbl = new TextBlock { Text = Loc.T(labelKey), Foreground = loBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var sl = new Slider { Minimum = -5, Maximum = 5, Value = _realmeDynamicBands.GetValueOrDefault(bandId, 0), IsSnapToTickEnabled = true, TickFrequency = 1, IsEnabled = _ready, VerticalAlignment = VerticalAlignment.Center };
            var val = new TextBlock { Text = "0", Foreground = accBrush, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            sl.ValueChanged += (_, ev) =>
            {
                int v = Math.Clamp((int)Math.Round(ev.NewValue), -5, 5);
                val.Text = (v > 0 ? "+" : "") + v;
                _realmeDynamicBands[captured] = v;
                if (!_suppressEvents && _ready)
                    Do(BudsConnection.SetRealmeDynamicBand(captured, v), $"{labelKey} {(v > 0 ? "+" : "")}{v}");
            };
            Grid.SetColumn(lbl, 0); Grid.SetColumn(sl, 1); Grid.SetColumn(val, 2);
            row.Children.Add(lbl); row.Children.Add(sl); row.Children.Add(val);
            RealmeDynamicPanel.Children.Add(row);
            _realmeDynamicSliders[bandId] = sl;
            _realmeDynamicValues[bandId] = val;
        }
        RefreshRealmeDynamicSliders();
    }

    private void RefreshRealmeDynamicSliders()
    {
        _suppressEvents = true;
        foreach (var kv in _realmeDynamicSliders)
        {
            int v = _realmeDynamicBands.GetValueOrDefault(kv.Key, 0);
            kv.Value.Value = v;
            kv.Value.IsEnabled = _ready;
            if (_realmeDynamicValues.TryGetValue(kv.Key, out var tb)) tb.Text = (v > 0 ? "+" : "") + v;
        }
        _suppressEvents = false;
    }

    private (string? Label, bool IsHiRes) GetLiveCodecBadge(bool includeHiResSuffix = false)
    {
        if (_blueCaster.IsConnected && _blueCaster.Snapshot.Stream.State == "streaming"
            && _blueCaster.Snapshot.Stream.Info is { } bcInfo
            && !string.IsNullOrWhiteSpace(bcInfo.Codec))
        {
            string name = BlueCasterClient.FormatCodecDisplay(bcInfo.Codec);
            bool isHiRes = bcInfo.HiResSet || BlueCasterClient.IsHiResCodec(bcInfo.Codec);
            string rate = bcInfo.SampleRate >= 88200
                ? (bcInfo.SampleRate % 1000 == 0 ? $" · {bcInfo.SampleRate / 1000} kHz" : $" · {bcInfo.SampleRate / 1000.0:0.0} kHz")
                : "";
            return (name + rate, isHiRes);
        }
        if (_currentBudsCodec.HasValue)
        {
            byte c = _currentBudsCodec.Value;
            bool isHiRes = c is 3 or 5 or 6 or 7 or 8;
            string name = BudsConnection.CodecName(c);
            return (includeHiResSuffix && isHiRes ? $"{name} · Hi-Res" : name, isHiRes);
        }
        return (null, false);
    }

    private string CurrentAncPopupSubtitle()
    {
        string conn = Loc.T("Connected");
        if (string.IsNullOrEmpty(_lastAncKey) || _lastAncKey == "?") return conn;
        string? mode = _lastAncKey switch
        {
            "off" => Loc.T("Off"),
            "trans" => Loc.T("Transparency"),
            "trans:vocal" => Loc.T("Vocal enhancement"),
            var k when k.StartsWith("adaptive", StringComparison.Ordinal) => Loc.T("Adaptive"),
            var k when k.StartsWith("anc", StringComparison.Ordinal) => Loc.T("Noise cancellation"),
            _ => null
        };
        return string.IsNullOrEmpty(mode) ? conn : $"{conn} · {mode}";
    }

    private static Border MakeMetaChip(string text, System.Windows.Media.Color bg, System.Windows.Media.Color border, System.Windows.Media.Color fg, bool bold = false) =>
        new()
        {
            Margin = new Thickness(0, 0, 5, 5),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = new SolidColorBrush(fg)
            }
        };

    private void UpdateModelMetaText()
    {
        if (MetaChipsPanel == null) return;
        MetaChipsPanel.Children.Clear();

        var neutralBg = System.Windows.Media.Color.FromRgb(0x25, 0x29, 0x36);
        var neutralBorder = System.Windows.Media.Color.FromRgb(0x36, 0x3D, 0x4E);
        var neutralFg = System.Windows.Media.Color.FromRgb(0xBC, 0xC4, 0xD6);

        var accentBg = System.Windows.Media.Color.FromArgb(0x28, 0x4C, 0x77, 0xF0);
        var accentBorder = System.Windows.Media.Color.FromArgb(0x66, 0x4C, 0x77, 0xF0);
        var accentFg = System.Windows.Media.Color.FromRgb(0x93, 0xB0, 0xFF);

        var hiResBg = System.Windows.Media.Color.FromArgb(0x2B, 0xF5, 0xC8, 0x4C);
        var hiResBorder = System.Windows.Media.Color.FromArgb(0x80, 0xF5, 0xC8, 0x4C);
        var hiResFg = System.Windows.Media.Color.FromRgb(0xF5, 0xC8, 0x4C);

        var bcBg = System.Windows.Media.Color.FromArgb(0x24, 0x30, 0xD1, 0x58);
        var bcBorder = System.Windows.Media.Color.FromArgb(0x6E, 0x30, 0xD1, 0x58);
        var bcFg = System.Windows.Media.Color.FromRgb(0x5E, 0xE2, 0x7F);

        if (!string.IsNullOrEmpty(_detectedProductId))
            MetaChipsPanel.Children.Add(MakeMetaChip($"PID {_detectedProductId}", neutralBg, neutralBorder, neutralFg));
        if (!string.IsNullOrEmpty(_firmwareVersion))
            MetaChipsPanel.Children.Add(MakeMetaChip($"FW {_firmwareVersion}", neutralBg, neutralBorder, neutralFg));

        var (codecLabel, codecIsHiRes) = GetLiveCodecBadge(includeHiResSuffix: false);
        if (!string.IsNullOrWhiteSpace(codecLabel))
            MetaChipsPanel.Children.Add(MakeMetaChip(codecLabel,
                codecIsHiRes ? hiResBg : accentBg,
                codecIsHiRes ? hiResBorder : accentBorder,
                codecIsHiRes ? hiResFg : accentFg,
                bold: codecIsHiRes));

        if (_detectedColorId.HasValue)
            MetaChipsPanel.Children.Add(MakeMetaChip($"{Loc.T("Colour")} #{_detectedColorId.Value}", neutralBg, neutralBorder, neutralFg));
        if (_profile.CustomEqBands.Length == 10)
            MetaChipsPanel.Children.Add(MakeMetaChip(Loc.T("10-Band EQ"), accentBg, accentBorder, accentFg));
        if (_profile.Noise.HasAdaptiveScopes)
            MetaChipsPanel.Children.Add(MakeMetaChip(Loc.T("Adaptive Pro"), accentBg, accentBorder, accentFg));
        if (_buds?.IsUsingBlueCaster == true || (_blueCaster.IsConnected && _blueCaster.Snapshot.Stream.State == "streaming"))
            MetaChipsPanel.Children.Add(MakeMetaChip(_buds?.IsUsingBlueCaster == true ? "BlueCaster · RFCOMM" : "BlueCaster", bcBg, bcBorder, bcFg, bold: true));

        MetaChipsPanel.Visibility = MetaChipsPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateBudsCodecInfoText();
    }

    private void UpdateBudsCodecInfoText()
    {
        if (BudsCodecInfoText == null) return;
        var parts = new List<string>();
        if (_currentBudsCodec.HasValue)
            parts.Add($"{Loc.T("Active earbud codec")}: {BudsConnection.CodecName(_currentBudsCodec.Value)}");

        // Prefer real A2DP/LE Audio codecs discovered by BlueCaster for this exact device; fall back to 0x8123 bitmask
        var supportedLabels = new List<string>();
        if (_blueCaster.IsConnected)
        {
            var bcOpts = _blueCaster.GetAvailableCodecOptions(_bcProfile?.DeviceAddress ?? SelectedMac())
                .Where(o => o.Key != "auto" && o.Key != "lc3_ll")
                .ToArray();
            if (bcOpts.Length > 0 && _blueCaster.FindDeviceForMac(_bcProfile?.DeviceAddress ?? SelectedMac()) != null)
            {
                foreach (var o in bcOpts)
                {
                    string lbl = o.Key == "lc3" ? "LC3" : o.Label;
                    if (!supportedLabels.Contains(lbl, StringComparer.OrdinalIgnoreCase))
                        supportedLabels.Add(lbl);
                }
                if (_offeredBudsCodecs.Contains((byte)9) && !supportedLabels.Contains("LC3", StringComparer.OrdinalIgnoreCase))
                    supportedLabels.Add("LC3");
            }
        }
        if (supportedLabels.Count == 0 && _offeredBudsCodecs.Length > 0)
        {
            foreach (var code in _offeredBudsCodecs)
            {
                string lbl = BudsConnection.CodecName(code);
                if (!supportedLabels.Contains(lbl, StringComparer.OrdinalIgnoreCase))
                    supportedLabels.Add(lbl);
            }
        }
        if (supportedLabels.Count > 0)
            parts.Add($"{Loc.T("Supported")}: {string.Join(", ", supportedLabels)}");

        BudsCodecInfoText.Text = string.Join("  ·  ", parts);
        BudsCodecInfoText.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RebuildNoiseUi()
    {
        NoiseCard.Visibility = _profile.Noise.IsSupported ? Visibility.Visible : Visibility.Collapsed;
        NoiseMainGrid.Children.Clear();
        AncLevelsGrid.Children.Clear();
        AdaptiveScopeGrid.Children.Clear();
        VocalTransGrid.Children.Clear();
        _noiseButtons.Clear();
        _levelButtons.Clear();
        _scopeButtons.Clear();
        _vocalTransBtn = null;
        _normalTransBtn = null;
        if (!_profile.Noise.IsSupported) return;

        var nr = _profile.Noise;
        int cols = (nr.HasAnc ? 1 : 0) + (nr.HasAdaptive ? 1 : 0) + (nr.HasTransparency ? 1 : 0) + (nr.HasOff ? 1 : 0);
        NoiseMainGrid.Columns = Math.Max(1, cols);

        if (nr.HasAnc)
        {
            var btn = MakePill(_profile.IsPro3 ? "ANC" : "Noise Cancellation", 10.5, (_, _) => OnAnc());
            NoiseMainGrid.Children.Add(btn);
            _noiseButtons["anc"] = btn;
        }
        if (nr.HasAdaptive)
        {
            var btn = MakePill("Adaptive", 11, (_, _) => OnAdaptive());
            NoiseMainGrid.Children.Add(btn);
            _noiseButtons["adaptive"] = btn;
        }
        if (nr.HasTransparency)
        {
            var btn = MakePill("Transparency", 11, (_, _) => OnTrans());
            NoiseMainGrid.Children.Add(btn);
            _noiseButtons["trans"] = btn;
        }
        if (nr.HasOff)
        {
            var btn = MakePill("Off", 12, (_, _) => OnOff());
            NoiseMainGrid.Children.Add(btn);
            _noiseButtons["off"] = btn;
        }

        AncLevelsGrid.Columns = Math.Max(1, nr.Levels.Length);
        foreach (var lvl in nr.Levels)
        {
            string lbl = (_profile.IsPro3 && lvl.Label == "Moderate") ? "Mid" : lvl.Label;
            var captured = lvl;
            var btn = MakePill(lbl, 11, (_, _) => OnLevel(captured));
            AncLevelsGrid.Children.Add(btn);
            _levelButtons[lvl.Label] = btn;
        }
        AncLevelsGrid.Visibility = (_profile.IsPro3 && nr.Levels.Length > 0) ? Visibility.Visible : Visibility.Collapsed;

        AdaptiveScopeGrid.Columns = Math.Max(1, nr.AdaptiveScopes.Length);
        foreach (var sc in nr.AdaptiveScopes)
        {
            var captured = sc;
            var btn = MakePill(sc.Label, 11, (_, _) => OnAdaptiveScope(captured));
            AdaptiveScopeGrid.Children.Add(btn);
            _scopeButtons[sc.Label] = btn;
        }
        AdaptiveScopePanel.Visibility = Visibility.Collapsed;

        if (nr.HasVocalTransparency)
        {
            _normalTransBtn = MakePill("Transparency", 11, (_, _) => OnTrans());
            _vocalTransBtn = MakePill("Vocal enhancement", 11, (_, _) => OnVocalTrans());
            VocalTransGrid.Children.Add(_normalTransBtn);
            VocalTransGrid.Children.Add(_vocalTransBtn);
        }
        VocalTransGrid.Visibility = Visibility.Collapsed;
        RebuildAncHoldCycleUi();
    }

    private void RebuildAncHoldCycleUi()
    {
        if (AncHoldPanel == null || AncHoldGrid == null) return;
        AncHoldGrid.Children.Clear();
        _ancHoldButtons.Clear();
        var nr = _profile.Noise;
        if (!nr.IsSupported || !_ready || !_ancHoldSupported)
        {
            AncHoldPanel.Visibility = Visibility.Collapsed;
            return;
        }
        var items = new List<(ushort Bit, string Label)>();
        if (nr.HasAnc)          items.Add((0x0002, "ANC"));
        if (nr.HasAdaptive)     items.Add((0x0800, "Adaptive"));
        if (nr.HasTransparency) items.Add((0x0004, "Transparency"));
        if (nr.HasOff)          items.Add((0x0001, "Off"));
        AncHoldGrid.Columns = Math.Max(1, items.Count);
        foreach (var (bit, label) in items)
        {
            ushort captured = bit;
            var btn = MakePill(label, 10.5, (_, _) => OnToggleAncHoldBit(captured));
            btn.Height = 32;
            btn.IsEnabled = _ready;
            btn.Tag = (_ancHoldMask & bit) != 0 ? "sel" : null;
            AncHoldGrid.Children.Add(btn);
            _ancHoldButtons[bit] = btn;
        }
        AncHoldPanel.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnToggleAncHoldBit(ushort bit)
    {
        if (!_ready) return;
        ushort next = (ushort)(_ancHoldMask ^ bit);
        if (next == 0) { SetStatus("Keep at least one mode in the hold cycle"); return; }
        _ancHoldMask = next;
        foreach (var kv in _ancHoldButtons) kv.Value.Tag = (_ancHoldMask & kv.Key) != 0 ? "sel" : null;
        Do(BudsConnection.SetAncHoldCycle(next), "Hold cycle updated");
    }

    private void RebuildEqUi()
    {
        EqCard.Visibility = _profile.EqPresets.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        EqDynamicGrid.Children.Clear();
        _eqButtons.Clear();
        if (_profile.EqPresets.Length == 0) return;
        EqDynamicGrid.Columns = Math.Min(3, _profile.EqPresets.Length);
        foreach (var p in _profile.EqPresets)
        {
            var captured = p;
            var btn = MakePill(p.Label, 11.5, (_, _) => OnEqPreset(captured));
            EqDynamicGrid.Children.Add(btn);
            _eqButtons[p.Id] = btn;
        }
    }

    private void RebuildSpatialUi()
    {
        SpatialCard.Visibility = _profile.SupportsSpatialAudio ? Visibility.Visible : Visibility.Collapsed;
        if (!_profile.SupportsSpatialAudio) return;
        SpatialHeadBtn.Visibility = _profile.SupportsHeadTracking ? Visibility.Visible : Visibility.Collapsed;
        SpatialGrid.Columns = _profile.SupportsHeadTracking ? 3 : 2;
        SpatialFixedBtn.Content = Loc.T(_profile.SupportsHeadTracking ? "Fixed" : "On");
        SpatialOffBtn.Content = Loc.T("Off");
        SpatialHeadBtn.Content = Loc.T("Head tracking");
        HighlightSpatial();
    }

    private bool IsSwitchAvailable(byte fid)
    {
        if (_supportedCmds.Count > 0)
        {
            if (fid == BudsConnection.FeatureId.VoiceCommand && _profile.Id != "063C10" && !_supportedCmds.Contains(61193)) return false;
            if (fid == BudsConnection.FeatureId.AutoVolume && !_supportedCmds.Contains(28)) return false;
            if (fid == BudsConnection.FeatureId.HeadMotion && !_supportedCmds.Contains(308)) return false;
            if (fid == BudsConnection.FeatureId.GoldenSound && !_supportedCmds.Contains(277)) return false;
        }
        if (_reportedSwitches.Count > 0 && !_reportedSwitches.Contains(fid)) return false;
        return true;
    }

    private void RebuildSmartFeaturesUi()
    {
        SmartFeaturesCard.Visibility = _profile.HasSmartFeatures ? Visibility.Visible : Visibility.Collapsed;
        SmartFeaturesHeader.Text = Loc.T(_profile.IsPro4 ? "BUDS PRO 4 FEATURES" : "SMART FEATURES");
        SmartSwitchesPanel.Children.Clear();
        _switchToggles.Clear();
        if (!_profile.HasSmartFeatures) return;

        void AddSwitch(string labelKey, byte fid, string? subtitleKey = null)
        {
            if (!IsSwitchAvailable(fid)) return;
            var row = new Grid { Margin = new Thickness(2, 4, 2, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            labelStack.Children.Add(new TextBlock
            {
                Text = Loc.T(labelKey),
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE6, 0xE8, 0xEE)),
                FontSize = 12.5
            });
            if (!string.IsNullOrEmpty(subtitleKey))
            {
                labelStack.Children.Add(new TextBlock
                {
                    Text = Loc.T(subtitleKey),
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x90, 0xA0)),
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }
            var toggle = new ToggleButton
            {
                Style = TogglePillStyle,
                IsChecked = _switchState.TryGetValue(fid, out var on) && on,
                IsEnabled = _ready,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Click += (_, _) => OnFeatureSwitchClicked(fid, toggle.IsChecked == true);
            Grid.SetColumn(labelStack, 0);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(labelStack);
            row.Children.Add(toggle);
            SmartSwitchesPanel.Children.Add(row);
            _switchToggles[fid] = toggle;
        }

        byte gameSwId = ActiveGameModeSwitchId();
        if (_profile.SupportsSpeechPerception) AddSwitch("Conversation awareness", BudsConnection.FeatureId.SpeechPerception);
        if (_profile.SupportsHeadMotion)       AddSwitch("Head motion", BudsConnection.FeatureId.HeadMotion);
        if (_profile.SupportsSleepDetection)   AddSwitch("Sleep detection", BudsConnection.FeatureId.SleepDetection);
        if (_profile.SupportsVoiceCommand)     AddSwitch("Voice commands", BudsConnection.FeatureId.VoiceCommand);
        if (_profile.SupportsZenMode)          AddSwitch("Zen Mode Air", BudsConnection.FeatureId.ZenMode);
        if (_profile.SupportsGameMode)         AddSwitch("Game Mode (Low latency)", gameSwId);
        if (_profile.SupportsHiResAudio)       AddSwitch("Hi-Res Audio (LHDC)", BudsConnection.FeatureId.HiResAudio);
        if (_profile.SupportsWearDetection)    AddSwitch("In-ear detection", BudsConnection.FeatureId.WearDetection);
        if (_profile.SupportsFallDetection)
            AddSwitch("Fall detection", BudsConnection.FeatureId.LostReminder, "Alerts you with a sound and notification if an earbud falls out");
        if (_profile.SupportsWindNoise || _reportedSwitches.Contains(BudsConnection.FeatureId.WindNoise))
            AddSwitch("Wind noise reduction", BudsConnection.FeatureId.WindNoise);
        if (_reportedSwitches.Contains(BudsConnection.FeatureId.VocalEnhance))
            AddSwitch("Vocal enhance", BudsConnection.FeatureId.VocalEnhance);
        if (_reportedSwitches.Contains(BudsConnection.FeatureId.VirtualBass))
            AddSwitch("Virtual bass", BudsConnection.FeatureId.VirtualBass);
        if (_profile.SupportsGoldenSound)      AddSwitch("Golden Sound", BudsConnection.FeatureId.GoldenSound);
        if (_profile.SupportsPersonalAnc)      AddSwitch("Personalized ANC", BudsConnection.FeatureId.PersonalAnc);
        if (_profile.SupportsAutoVolume)       AddSwitch("Auto volume", BudsConnection.FeatureId.AutoVolume, "Monitors ambient noise and automatically adjusts volume for clear sound and hearing protection");
        if (_profile.SupportsSwiftPair)        AddSwitch("Swift Pair", BudsConnection.FeatureId.SwiftPair);

        HeadMotionTypePanel.Visibility = (_profile.SupportsHeadMotion && IsSwitchAvailable(BudsConnection.FeatureId.HeadMotion)
            && _switchState.TryGetValue(BudsConnection.FeatureId.HeadMotion, out var hm) && hm)
            ? Visibility.Visible : Visibility.Collapsed;

        // Calibration & diagnostics buttons (Fit Test, Golden Sound, Personalized ANC)
        if (CalibrationPanel != null)
        {
            bool fit = _ready && _supportedCmds.Contains(1029);
            bool gold = _ready && (_supportedCmds.Contains(1037) || _supportedCmds.Contains(277) || _profile.SupportsGoldenSound);
            bool panc = _ready && _profile.SupportsPersonalAnc && (_supportedCmds.Contains(1042) || _supportedCmds.Contains(282));
            FitTestBtn.Visibility = fit ? Visibility.Visible : Visibility.Collapsed;
            GoldenCalibBtn.Visibility = gold ? Visibility.Visible : Visibility.Collapsed;
            PersonalAncBtn.Visibility = panc ? Visibility.Visible : Visibility.Collapsed;
            FitTestBtn.Content = Loc.T("Fit test");
            GoldenCalibBtn.Content = Loc.T("Golden Sound");
            PersonalAncBtn.Content = Loc.T("Personalized ANC");
            int cnt = (fit ? 1 : 0) + (gold ? 1 : 0) + (panc ? 1 : 0);
            CalibrationGrid.Columns = Math.Max(1, cnt);
            CalibrationPanel.Visibility = cnt > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (TapSensitivityPanel != null)
        {
            TapSensitivityPanel.Visibility = (_ready && _tapSensSupported) ? Visibility.Visible : Visibility.Collapsed;
            TapSensitivitySlider.IsEnabled = _ready;
        }
        RefreshGameSoundCombo();

        PromptVolumePanel.Visibility = _profile.SupportsPromptVolume ? Visibility.Visible : Visibility.Collapsed;
        FindEarbudsPanel.Visibility = _profile.SupportsFindEarbuds ? Visibility.Visible : Visibility.Collapsed;
        FindEarbudsBtn.Content = Loc.T(_findingEarbuds ? "Stop ringing" : "Ring earbuds");
    }

    private byte ActiveGameModeSwitchId() =>
        (_supportedCmds.Contains(61192) || _reportedSwitches.Contains(BudsConnection.FeatureId.GameModeMain))
            ? BudsConnection.FeatureId.GameModeMain
            : BudsConnection.FeatureId.GameMode;

    private Button MakePill(string labelKey, double fontSize, RoutedEventHandler onClick)
    {
        var tb = new TextBlock
        {
            Text = Loc.T(labelKey),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            FontSize = fontSize,
            LineHeight = fontSize + 2
        };
        var btn = new Button { Style = PillStyle, Content = tb, ToolTip = Loc.T(labelKey) };
        btn.Click += onClick;
        return btn;
    }

    private string CurrentModelName()
    {
        if (!string.IsNullOrEmpty(_detectedProductId)) return _profile.Name;
        var devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name;
        if (!string.IsNullOrWhiteSpace(devName) && BudsConnection.IsSupportedName(devName)) return devName;
        return _profile.Name;
    }

    private string? SelectedMac()
    {
        if (DeviceCombo.SelectedItem is DeviceItem d) return d.Mac;
        var t = DeviceCombo.Text?.Trim();
        return string.IsNullOrWhiteSpace(t) ? null : t;
    }

    private void OnRefreshDevices(object s, RoutedEventArgs e) => LoadDevices();

    private async void OnConnectClick(object s, RoutedEventArgs e)
    {
        var mac = SelectedMac();
        if (mac == null) { SetStatus("Pick a device or type a MAC first"); return; }
        string? devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name ?? DeviceCombo.Text;

        // Native 1-click flow: when BlueCaster owns the Bluetooth adapter (WinUSB) and audio isn't
        // streaming to this device yet, automatically ensure a profile & start the stream first,
        // then seamlessly open the RFCOMM control tunnel!
        if (_blueCaster.IsConnected && _blueCaster.IsOwningAdapter && !_blueCaster.IsStreamingDevice(mac))
        {
            ConnectBtn.IsEnabled = false;
            SetStatus("Connecting audio (BlueCaster)…");
            var (prof, profErr) = await _blueCaster.EnsureProfileForDeviceAsync(mac, devName);
            if (prof == null)
            {
                ConnectBtn.IsEnabled = true;
                SetStatus(profErr != null ? $"BlueCaster failed: {profErr}" : "BlueCaster failed");
                return;
            }
            var (_, startErr) = await _blueCaster.StartStreamAsync(prof.Name);
            if (startErr != null)
            {
                ConnectBtn.IsEnabled = true;
                SetStatus($"BlueCaster failed: {startErr}");
                RefreshBlueCasterUi();
                return;
            }
            // Wait up to 12 s for A2DP stream to reach "streaming" before opening RFCOMM
            var deadline = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < deadline && _blueCaster.IsConnected && !_blueCaster.IsStreamingDevice(mac))
            {
                if (_blueCaster.Snapshot.Stream.State == "error") break;
                await Task.Delay(250);
            }
            ConnectBtn.IsEnabled = true;
            if (_blueCaster.IsStreamingDevice(mac))
            {
                await Task.Delay(650);
                if (!_ready && !_connecting)
                    await ConnectAsync(mac);
            }
            else
            {
                RefreshBlueCasterUi();
                StartReconnectWatcher();
            }
            return;
        }

        await ConnectAsync(mac);
    }

    private async Task AutoConnectAsync()
    {
        var mac = SelectedMac();
        if (mac == null) return;
        string? devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name;
        if (IsDeviceAvailable(mac, devName))
            await ConnectAsync(mac);
        else
        {
            SetStatus("Waiting for earbuds to connect to Windows…");
            StartReconnectWatcher();
        }
    }

    private void ConnectTransport(BudsConnection conn, string mac, EarbudProfile profile)
    {
        bool bcStreamingThis = _blueCaster.IsConnected && _blueCaster.IsStreamingDevice(mac);
        if (bcStreamingThis)
        {
            if (!_blueCaster.SupportsRfcomm)
                throw new InvalidOperationException("BlueCaster RFCOMM not supported — update BlueCaster to 2.0.2-beta.10+");
            conn.ConnectViaBlueCaster(_blueCaster, profile.Uuid);
            return;
        }
        if (_blueCaster.IsOwningAdapter)
        {
            try
            {
                conn.Connect(profile.Uuid);
                return;
            }
            catch
            {
                if (!_blueCaster.SupportsRfcomm)
                    throw new InvalidOperationException("BlueCaster RFCOMM not supported — update BlueCaster to 2.0.2-beta.10+");
                if (_blueCaster.IsStreamingLeAudio() || _bcProfile?.LeAudio == true)
                    throw new InvalidOperationException("BlueCaster LE Audio active — switch profile to Classic A2DP for earbud controls");
                throw new InvalidOperationException("BlueCaster active (WinUSB) — start audio stream to connect earbud controls");
            }
        }
        try
        {
            conn.Connect(profile.Uuid);
        }
        catch when (_blueCaster.IsConnected && _blueCaster.SupportsRfcomm && _blueCaster.IsStreamingDevice(mac))
        {
            conn.ConnectViaBlueCaster(_blueCaster, profile.Uuid);
        }
    }

    private async Task ConnectAsync(string? mac)
    {
        if (mac == null) { SetStatus("Pick a device or type a MAC first"); return; }
        if (_connecting) return;

        string? devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name ?? DeviceCombo.Text;
        if (string.IsNullOrWhiteSpace(devName))
        {
            foreach (var (pName, pMac) in BudsConnection.PairedDevices())
            {
                if (pMac.Equals(mac, StringComparison.OrdinalIgnoreCase)) { devName = pName; break; }
            }
        }
        UpdateProfileForDevice(devName, resetHardwareId: true);
        _connecting = true;
        _ready = false;
        _bothInCase = null; _anyInEar = null;
        _lastAncKey = null;
        _findingEarbuds = false;
        _multiDevices.Clear();
        RenderMultiConnectDevices();
        SetControlsEnabled(false);
        ConnectBtn.IsEnabled = false;
        _reconnectTimer?.Stop();
        _pollTimer?.Stop();
        _buds?.Close();
        _buds = new BudsConnection(mac);
        _buds.PacketReceived += OnPacketReceived;
        _buds.PacketReceived += d => _logWindow.LogPacket(d, true);
        _buds.PacketSent += d => _logWindow.LogPacket(d, false);
        _buds.Disconnected += OnDisconnected;
        _logWindow.SetSender(p => { try { _buds?.Send(p); } catch { } });
        bool canUseBc = _blueCaster.IsConnected && _blueCaster.SupportsRfcomm;
        SetStatus($"Connecting to {mac}…");
        try
        {
            var buds = _buds;
            var prof = _profile;
            var connectTask = Task.Run(() => ConnectTransport(buds, mac, prof));
            var timeout = Task.Delay(TimeSpan.FromSeconds(canUseBc ? 45 : 6));
            if (await Task.WhenAny(connectTask, timeout) == timeout)
            {
                buds.Close();
                SetStatus("Waiting for earbuds to connect…");
                StartReconnectWatcher();
                return;
            }
            await connectTask;
            _ready = true;
            _wasConnected = true;
            _connectedAt = DateTime.UtcNow;
            _lidClosedDisconnect = false;
            _pushSubscribed = false;
            _batteryNotificationShown = false;
            _batteryEntries.Clear();
            _lastWearTuple = default;
            _reconnectTimer?.Stop();
            SetControlsEnabled(true);
            RenderBatteryCards();
            UpdateModelMetaText();
            UpdateWornText();
            RefreshBlueCasterUi();
            SetStatus(_buds.IsUsingBlueCaster ? $"Connected to {mac} (BlueCaster)" : "Connected to " + mac);
            SaveLastDeviceMac(mac);
            _buds.RequestProductId();
            _buds.RequestCapabilities();
            _buds.RequestFirmware();
            _buds.RequestColorId();
            _buds.RequestBroadcastCodes();
            _buds.RequestBattery();
            _buds.RequestFullState(_profile);
            RequestModelExtras();
            StartBatteryTimer(4);

            _ = Task.Delay(5000).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (!_batteryNotificationShown && _ready)
                {
                    _batteryNotificationShown = true;
                    string model = CurrentModelName();
                    string title = Loc.Ru ? $"{model} — {Loc.T("Connected")}" : $"{model} Connected";
                    string msg = !string.IsNullOrWhiteSpace(_lastBatterySummary)
                        ? LocBattery(_lastBatterySummary.Replace("   ", "  •  "))
                        : Loc.T("Connected successfully");
                    ShowNotification(title, msg, WinForms.ToolTipIcon.Info);
                    if (_popupSettings.ShowConnectPopup)
                    {
                        var (codecLbl, codecHiRes) = GetLiveCodecBadge(includeHiResSuffix: true);
                        var theme = _popupSettings.ResolveTheme(advanceCarousel: true);
                        ToastWindow.Show("🎧", model, _batteryEntries.Count > 0 ? CurrentAncPopupSubtitle() : msg,
                            null, 6.2, openingAnim: true, formFactor: _profile.FormFactor, onOpenSettings: ShowFromTray,
                            batteryEntries: _batteryEntries.Count > 0 ? _batteryEntries : null,
                            codecBadge: codecLbl, codecIsHiRes: codecHiRes,
                            settings: _popupSettings, overrideTheme: theme,
                            productId: _detectedProductId ?? _profile.Id, colorId: _detectedColorId);
                    }
                }
            }));
        }
        catch (SocketException ex)
        {
            SetStatus($"Waiting for earbuds to connect… ({ex.SocketErrorCode})");
            StartReconnectWatcher();
        }
        catch (Exception ex)
        {
            SetStatus(string.IsNullOrWhiteSpace(ex.Message) ? "Waiting for earbuds to connect…" : ex.Message);
            StartReconnectWatcher();
        }
        finally
        {
            _connecting = false;
            ConnectBtn.IsEnabled = true;
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        if (ConnectBtn != null) ConnectBtn.Content = Loc.T(enabled ? "Reconnect" : "Connect");
        foreach (var b in _eqButtons.Values) b.IsEnabled = enabled;
        SpatialOffBtn.IsEnabled = enabled;
        SpatialFixedBtn.IsEnabled = enabled;
        SpatialHeadBtn.IsEnabled = enabled;
        BassToggle.IsEnabled = enabled;
        ApplyEqBtn.IsEnabled = enabled;
        SlotCombo.IsEnabled = enabled;
        foreach (var t in _switchToggles.Values) t.IsEnabled = enabled;
        HeadMotionCombo.IsEnabled = enabled;
        PromptVolumeSlider.IsEnabled = enabled;
        FindEarbudsBtn.IsEnabled = enabled;
        DualConnectToggle.IsEnabled = enabled;
        MultiRefreshBtn.IsEnabled = enabled;
        GestureLeftBtn.IsEnabled = enabled;
        GestureRightBtn.IsEnabled = enabled;
        SingleTapCombo.IsEnabled = enabled;
        DoubleTapCombo.IsEnabled = enabled;
        TripleTapCombo.IsEnabled = enabled;
        SlideCombo.IsEnabled = enabled;
        TouchHoldCombo.IsEnabled = enabled;
        CallDoubleTapCombo.IsEnabled = enabled;
        CallTouchHoldCombo.IsEnabled = enabled;
        CallTripleCombo.IsEnabled = enabled;
        if (BcUnlockHiResBtn != null) BcUnlockHiResBtn.IsEnabled = enabled;
        if (TapSensitivitySlider != null) TapSensitivitySlider.IsEnabled = enabled;
        if (GameSoundCombo != null) GameSoundCombo.IsEnabled = enabled;
        if (FitTestBtn != null) FitTestBtn.IsEnabled = enabled;
        if (GoldenCalibBtn != null) GoldenCalibBtn.IsEnabled = enabled;
        if (PersonalAncBtn != null) PersonalAncBtn.IsEnabled = enabled;
        foreach (var b in _ancHoldButtons.Values) b.IsEnabled = enabled;
        foreach (var sl in _realmeDynamicSliders.Values) sl.IsEnabled = enabled;
        UpdateAncEnabled();
    }

    private void UpdateAncEnabled()
    {
        bool en = _ready && _bothInCase != true && (!_inEarSensorSeen || _anyInEar != false);
        foreach (var b in _noiseButtons.Values) b.IsEnabled = en;
        foreach (var b in _levelButtons.Values) b.IsEnabled = en;
        foreach (var b in _scopeButtons.Values) b.IsEnabled = en;
        if (_vocalTransBtn != null) _vocalTransBtn.IsEnabled = en;
        if (_normalTransBtn != null) _normalTransBtn.IsEnabled = en;
    }

    private void ApplyWear(BudsConnection.WearState w)
    {
        if (w.AnyInEar && !_inEarSensorSeen)
        {
            _inEarSensorSeen = true;
            SaveInEarSeenFlag(_detectedProductId ?? _profile.Id);
        }
        if (w.LidJustClosed) _lidClosedDisconnect = true;
        if (w.FallDetected && _switchState.TryGetValue(BudsConnection.FeatureId.LostReminder, out var lrOn) && lrOn
            && (DateTime.UtcNow - _lastFallAlert).TotalSeconds > 30)
        {
            _lastFallAlert = DateTime.UtcNow;
            ShowNotification(Loc.T("Earbud may have fallen out"), Loc.T("Use Find My Earbuds if you cannot locate it."), WinForms.ToolTipIcon.Warning);
            ToastWindow.Show("⚠", Loc.T("Earbud may have fallen out"), null, null, 4.0);
        }
        bool? was = _anyInEar;
        var prevTuple = _lastWearTuple;
        _lastWearTuple = (w.LeftState, w.RightState, w.CaseState);
        bool detailChanged = prevTuple != _lastWearTuple;
        _bothInCase = w.BothInCase;
        _anyInEar = w.AnyInEar;
        UpdateAncEnabled();
        UpdateWornText();
        MarkOffWhenNotWorn();
        if (was != _anyInEar) RequestFullStateThrottled();
        else if (detailChanged && _ready) { try { _buds?.RequestBattery(); } catch { } }
    }

    private static readonly SolidColorBrush WornMutedBrush =
        new(System.Windows.Media.Color.FromRgb(0x8A, 0x90, 0xA0));

    private void UpdateWornText()
    {
        if (WornPillBorder == null || WornText == null) return;
        string label = "";
        bool inEar = false;
        if (_ready)
        {
            if (_bothInCase == true) label = Loc.T("In case");
            else if (_inEarSensorSeen && _anyInEar.HasValue)
            {
                inEar = _anyInEar.Value;
                label = Loc.T(inEar ? "Worn" : "Not worn");
            }
        }
        WornText.Text = label;
        WornPillBorder.Visibility = string.IsNullOrEmpty(label) ? Visibility.Collapsed : Visibility.Visible;
        if (WornDot != null) WornDot.Fill = inEar ? ChargeGreen : WornMutedBrush;
        UpdateEarbudIndicators();
    }

    private void UpdateEarbudIndicators()
    {
        if (LeftBudBadge == null || RightBudBadge == null) return;
        bool leftPresent = _ready && (_batteryEntries.Any(e => e.Name == "Left") || _lastWearTuple.Item1 is 2 or 3 or 4 or 5 or 7);
        bool leftWorn = _ready && _lastWearTuple.Item1 is 3 or 7;
        bool rightPresent = _ready && (_batteryEntries.Any(e => e.Name == "Right") || _lastWearTuple.Item2 is 2 or 3 or 4 or 5 or 7);
        bool rightWorn = _ready && _lastWearTuple.Item2 is 3 or 7;

        ApplyBudBadgeStyle(LeftBudBadge, LeftBudText, leftPresent, leftWorn, _flashingSide == 1);
        ApplyBudBadgeStyle(RightBudBadge, RightBudText, rightPresent, rightWorn, _flashingSide == 2);
    }

    private static void ApplyBudBadgeStyle(Border badge, TextBlock text, bool present, bool worn, bool flashing)
    {
        if (flashing)
        {
            badge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0x77, 0xF0));
            badge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA6, 0xC4, 0xFF));
            text.Foreground = System.Windows.Media.Brushes.White;
        }
        else if (worn)
        {
            badge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x39, 0x62, 0xD6));
            badge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6D, 0x92, 0xFF));
            text.Foreground = System.Windows.Media.Brushes.White;
        }
        else if (present)
        {
            badge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x28, 0x2F, 0x42));
            badge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x47, 0x54, 0x73));
            text.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xCC, 0xD4, 0xE6));
        }
        else
        {
            badge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x23, 0x26, 0x31));
            badge.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x32, 0x37, 0x46));
            text.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6C, 0x74, 0x86));
        }
    }

    private void FlashBudIndicator(byte side)
    {
        if (side is not (1 or 2)) return;
        _flashingSide = side;
        UpdateEarbudIndicators();
        _flashTimer?.Stop();
        _flashTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer?.Stop();
            _flashingSide = 0;
            UpdateEarbudIndicators();
        };
        _flashTimer.Start();
    }

    private void StartBatteryTimer(int seconds = 4)
    {
        _pollTimer?.Stop();
        _pollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _pollTimer.Tick += (_, _) =>
        {
            if (!_ready || _buds == null) return;
            try
            {
                _buds.RequestBattery();
                if (!_pushSubscribed && _profile.Noise.IsSupported) _buds.RequestAncNow();
            }
            catch { }
        };
        _pollTimer.Start();
    }

    private void RequestModelExtras()
    {
        if (!_ready || _buds == null) return;
        try
        {
            if (_supportedCmds.Count == 0 || _supportedCmds.Contains(276)) _buds.RequestCurrentCodec();
            if (_supportedCmds.Contains(291)) _buds.RequestOfferedCodecs();
            if (_supportedCmds.Contains(307)) _buds.RequestTapSensitivity();
            if (_supportedCmds.Contains(299)) _buds.RequestGameSound();
            if (_supportedCmds.Contains(306)) _buds.RequestPreferredDevice();
            if (_profile.SupportsPersonalAnc && _supportedCmds.Contains(282)) _buds.RequestPersonalAncStored();
            if (_supportedCmds.Contains(277)) _buds.RequestGoldenActive();
            if (_supportedCmds.Contains(286)) _buds.RequestGoldenScan();
        }
        catch { }
    }

    // ── Incoming packets ──
    private void OnPacketReceived(byte[] d) => Dispatcher.BeginInvoke(() => HandlePacket(d));

    private void HandlePacket(byte[] d)
    {
        // 1) Expand 0x812F batch replies
        if (d.Length >= 11 && d[4] == 0x2F && d[5] == 0x81)
        {
            foreach (var sub in BudsConnection.DecodeBatchReplies(d)) HandlePacket(sub);
            return;
        }

        // 2) Immediately answer bud-initiated requests (0x0500 Unix time, 0x050C/1C/1D, F2/F4)
        if (BudsConnection.ReplyToBudRequest(d) is byte[] autoReply)
        {
            try { _buds?.Send(autoReply, urgent: true); } catch { }
            return;
        }

        // 3) Broadcast code table reply (0x8200) -> subscribe to offered push events
        if (BudsConnection.DecodeBroadcastCodes(d) is byte[] offeredCodes)
        {
            SubscribeToPushEvents(offeredCodes);
            return;
        }

        if (d.Length >= 10 && d[5] == 0x84)
        {
            byte cmd = d[4];
            if (_pendingAck.TryGetValue(cmd, out var label))
            {
                _pendingAck.Remove(cmd);
                SetStatus(d[9] == 0 ? $"{label} ✓" : $"{label} failed (error {d[9]})");
            }
            if (cmd == 0x05 && d[9] != 0 && _fitTestRunning)
            {
                _fitTestRunning = false;
                _fitDialog?.SetError(Loc.T("Earbuds must be worn in both ears to run Fit Test"));
            }
            if (cmd == 0x0D && d[9] != 0)
            {
                if (_goldenStage == "scanning") BeginGoldenHearingTest();
                else if (_goldenStage == "testing")
                {
                    _goldenStage = "error";
                    _goldenDialog?.SetStage("error", message: Loc.T("Earbuds refused Golden Sound test — check that both earbuds are in ear"));
                }
            }
            if (cmd == 0x12 && d[9] != 0 && _personalAncRunning)
            {
                _personalAncRunning = false;
                _personalAncDialog?.SetRunning(false, Loc.T("Personalized ANC test refused — make sure both earbuds are worn"));
            }
            if (cmd is 0x03 or 0x1A or 0x22 or 0x31 or 0x04 or 0x2D or 0x23 or 0x29 or 0x0B)
            {
                _ = Task.Delay(250).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                {
                    if (!_ready || _buds == null) return;
                    try
                    {
                        if (cmd is 0x03 or 0x1A or 0x22 or 0x31)
                        {
                            var sw = _profile.SwitchIdsToQuery();
                            if (sw.Length > 0) _buds.RequestSwitches(sw);
                        }
                        if (cmd is 0x22 or 0x03 or 0x1A && _profile.SupportsSpatialAudio) _buds.RequestSpatialAudio();
                        if (cmd is 0x31 or 0x03 && _profile.SupportsHeadMotion) _buds.RequestHeadMotionType();
                        if (cmd == 0x04 && _ancHoldSupported) _buds.RequestAncHoldCycle();
                        if (cmd == 0x2D && _tapSensSupported) _buds.RequestTapSensitivity();
                        if (cmd == 0x23 && _gameSoundAvailable.Length > 0) _buds.RequestGameSound();
                        if (cmd is 0x29 or 0x0B && _profile.SupportsMultiConnectManager)
                        {
                            _buds.RequestMultiConnect();
                            if (_preferredDeviceSupported) _buds.RequestPreferredDevice();
                        }
                    }
                    catch { }
                }));
            }
        }

        if (BudsConnection.DecodeProductId(d) is string pid)
        {
            bool changed = _detectedProductId != pid;
            _detectedProductId = pid;
            var resolved = ModelCatalog.Resolve(pid, (DeviceCombo.SelectedItem as DeviceItem)?.Name);
            if (resolved != _profile || changed)
            {
                _inEarSensorSeen = LoadInEarSeenFlag(resolved.Id);
                _goldenRecords = LoadGoldenRecords(resolved.Id);
                ApplyDeviceProfile(resolved);
                try
                {
                    var sw = resolved.SwitchIdsToQuery();
                    if (sw.Length > 0) _buds?.RequestSwitches(sw);
                    if (resolved.SupportsSpatialAudio) _buds?.RequestSpatialAudio();
                    if (resolved.SupportsPromptVolume) _buds?.RequestPromptVolume();
                    if (resolved.SupportsHeadMotion) _buds?.RequestHeadMotionType();
                    if (resolved.SupportsMultiConnectManager) _buds?.RequestMultiConnect();
                    if (resolved.SupportsDynamicSound3Band) _buds?.RequestRealmeDynamicSound();
                    RequestModelExtras();
                }
                catch { }
            }
            ScheduleAutoThemeDownload(pid, _detectedColorId);
        }
        if (BudsConnection.DecodeCapabilities(d) is HashSet<ushort> caps)
        {
            bool first = _supportedCmds.Count == 0;
            _supportedCmds = caps;
            RebuildSmartFeaturesUi();
            if (first) RequestModelExtras();
        }
        if (BudsConnection.DecodeFirmwareVersion(d) is string fw) { _firmwareVersion = fw; UpdateModelMetaText(); }
        if (BudsConnection.DecodeColorId(d) is int col)
        {
            bool colChanged = _detectedColorId != col;
            _detectedColorId = col;
            UpdateModelMetaText();
            if (colChanged) ScheduleAutoThemeDownload(_detectedProductId ?? _profile.Id, col);
        }
        if (BudsConnection.DecodeCurrentCodec(d) is byte cc) { _currentBudsCodec = cc; UpdateModelMetaText(); }
        if (BudsConnection.DecodeOfferedCodecs(d) is byte[] oc) { _offeredBudsCodecs = oc; UpdateBudsCodecInfoText(); }

        if (BudsConnection.HasMarker(d, 0x0F, 0x81) || (d.Length >= 10 && d[4] == 0x04 && d[5] == 0x05)) ApplyEq(d);
        if (BudsConnection.HasMarker(d, 0x24, 0x81) || (d.Length >= 12 && d[4] == 0x08 && d[5] == 0x05)) ApplyBassValue(d);
        if (BudsConnection.DecodeRealmeDynamicSound(d) is Dictionary<byte, int> dyn)
        {
            foreach (var kv in dyn) _realmeDynamicBands[kv.Key] = kv.Value;
            RefreshRealmeDynamicSliders();
        }
        if (BudsConnection.HasMarker(d, 0x0D, 0x81) || (d.Length >= 10 && d[4] == 0x03 && d[5] == 0x05)) ApplyFeatureSwitches(d);
        if (BudsConnection.HasMarker(d, 0x81, 0x25) || (d.Length >= 10 && d[4] == 0x06 && d[5] == 0x81)
            || (d.Length >= 12 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x01))
            ApplyBattery(d);
        if (BudsConnection.HasMarker(d, 0x22, 0x81) || (d.Length >= 10 && d[4] == 0x06 && d[5] == 0x05)) ApplyCustomEqList(d);
        if (BudsConnection.HasMarker(d, 0x08, 0x81)) ApplyGestures(d);
        if (BudsConnection.DecodeSpatialAudio(d) is byte sp) { _spatialMode = sp; HighlightSpatial(); }
        if (BudsConnection.DecodePromptVolume(d) is int pv)
        {
            _suppressEvents = true;
            PromptVolumeSlider.Value = pv;
            PromptVolumeValue.Text = $"{pv * 10}%";
            _suppressEvents = false;
        }
        if (BudsConnection.DecodeHeadMotionType(d) is int hm)
        {
            _headMotionType = hm;
            _suppressEvents = true;
            HeadMotionCombo.SelectedIndex = hm == 1 ? 1 : 0;
            _suppressEvents = false;
        }
        if (BudsConnection.DecodeMultiConnect(d) is List<BudsConnection.MultiConnectDevice> mc)
        {
            _multiDevices = mc;
            RenderMultiConnectDevices();
        }
        if (BudsConnection.DecodeAncHoldCycle(d) is var hc && hc.HasValue)
        {
            _ancHoldMask = hc.Value.Mask;
            _ancHoldSupported = true;
            RebuildAncHoldCycleUi();
        }
        if (BudsConnection.DecodeTapSensitivity(d) is var ts && ts.HasValue)
        {
            _tapSensitivity = ts.Value.Level;
            _tapSensSupported = true;
            _suppressEvents = true;
            TapSensitivitySlider.Value = _tapSensitivity;
            TapSensitivityValue.Text = $"{_tapSensitivity} / 5";
            TapSensitivityPanel.Visibility = Visibility.Visible;
            _suppressEvents = false;
        }
        if (BudsConnection.DecodeGameSound(d) is BudsConnection.GameSoundState gs)
        {
            _gameSoundSelected = gs.Selected;
            _gameSoundAvailable = gs.Available;
            RefreshGameSoundCombo();
        }
        if (BudsConnection.TryDecodePreferredDevice(d, out var prefMac))
        {
            _preferredDeviceMac = prefMac;
            _preferredDeviceSupported = true;
            RenderMultiConnectDevices();
        }
        if (BudsConnection.DecodeGameModePush(d, _detectedProductId ?? _profile.Id) is bool gm)
        {
            byte swId = ActiveGameModeSwitchId();
            _switchState[swId] = gm;
            _reportedSwitches.Add(swId);
            if (_switchToggles.TryGetValue(swId, out var gt))
            { _suppressEvents = true; gt.IsChecked = gm; _suppressEvents = false; }
        }
        if (BudsConnection.DecodePublicEvent(d) is BudsConnection.PublicEvent ev)
        {
            if (ev.PromptVolume.HasValue)
            {
                _suppressEvents = true;
                PromptVolumeSlider.Value = ev.PromptVolume.Value;
                PromptVolumeValue.Text = $"{ev.PromptVolume.Value * 10}%";
                _suppressEvents = false;
            }
            if (ev.HasPreferredDevice)
            {
                _preferredDeviceMac = ev.PreferredDeviceMac;
                _preferredDeviceSupported = true;
                RenderMultiConnectDevices();
            }
            if (ev.TapSensitivity.HasValue)
            {
                _tapSensitivity = ev.TapSensitivity.Value;
                _tapSensSupported = true;
                _suppressEvents = true;
                TapSensitivitySlider.Value = _tapSensitivity;
                TapSensitivityValue.Text = $"{_tapSensitivity} / 5";
                TapSensitivityPanel.Visibility = Visibility.Visible;
                _suppressEvents = false;
            }
        }

        // Calibration pushes & replies
        if (BudsConnection.DecodeFitTest(d) is BudsConnection.FitTestResult fit)
        {
            _fitTestRunning = false;
            _fitDialog?.UpdateResult(fit);
            SetStatus("Fit test complete");
        }
        if (BudsConnection.DecodePersonalAncStored(d) is bool pStored)
        {
            _personalAncStored = pStored;
            _personalAncDialog?.UpdateStored(pStored);
        }
        if (BudsConnection.DecodePersonalAncResult(d) is int pRes)
        {
            _personalAncRunning = false;
            if (pRes == 1)
            {
                _personalAncStored = true;
                _personalAncDialog?.UpdateStored(true);
                _personalAncDialog?.SetRunning(false, Loc.T("Personalized ANC calibration complete"));
                try { _buds?.Send(BudsConnection.SetPersonalAnc(2)); } catch { }
            }
            else
            {
                _personalAncDialog?.SetRunning(false, Loc.T("Personalized ANC test inconclusive — adjust earbuds and retry"));
            }
        }
        HandleGoldenPacket(d);

        var ancReply = BudsConnection.DecodeAncReply(d, _profile);
        if (ancReply.Valid) ApplyAncState(ancReply);
        var anc = BudsConnection.DecodeAncMode(d, _profile);
        if (anc.Valid) ApplyAncState(anc);
        var autoLevel = BudsConnection.DecodeAncAutoLevel(d) ?? BudsConnection.DecodeAncReplyAutoLevel(d);
        if (autoLevel != null) ApplyAutoLevel(autoLevel);

        var wear = BudsConnection.DecodeWear(d);
        if (wear.HasValue) ApplyWear(wear.Value);

        bool isGestureEvent = d.Length >= 10 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0xF1;
        if (isGestureEvent && d.Length > 10 && d[10] is 1 or 2)
            FlashBudIndicator(d[10]);
        bool isUnhandledChange = d.Length >= 6 && d[5] == 0x05
            && d[4] is not (0x00 or 0x01 or 0x02 or 0x03 or 0x04 or 0x06 or 0x08 or 0x0C or 0x10 or 0x1C or 0x1D);
        if (isGestureEvent || isUnhandledChange)
        {
            RequestFullStateThrottled();
            _ = Task.Delay(350).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (_ready && _buds != null && _profile.Noise.IsSupported)
                {
                    try { _buds.RequestAncNow(); } catch { }
                }
            }));
        }
    }

    private void SubscribeToPushEvents(byte[] offered)
    {
        if (!_ready || _buds == null) return;
        byte[] desired = { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x08, 0x0B, 0x0E, 0x0F, 0xF1, 0xF2, 0xF4, 0xF5 };
        var offeredSet = new HashSet<byte>(offered);
        var toSub = desired.Where(c => offeredSet.Contains(c)).ToArray();
        if (toSub.Length == 0) return;
        try
        {
            if (_supportedCmds.Count == 0 || _supportedCmds.Contains(517))
                _buds.Send(BudsConnection.SubscribeEvents(toSub));
            else
                foreach (var c in toSub) _buds.Send(BudsConnection.SubscribeSingleEvent(c));
            _pushSubscribed = true;
            StartBatteryTimer(5);
        }
        catch { }
    }

    private DateTime _lastStateRequest;
    private void RequestFullStateThrottled()
    {
        if (_buds == null || !_ready) return;
        var now = DateTime.UtcNow;
        if ((now - _lastStateRequest).TotalMilliseconds < 250) return;
        _lastStateRequest = now;
        try { _buds.RequestFullState(_profile); } catch { }
    }

    private void OnDisconnected()
    {
        Dispatcher.BeginInvoke(async () =>
        {
            if (_wasConnected)
            {
                _wasConnected = false;
                _batteryNotificationShown = false;
                string model = CurrentModelName();
                string title = Loc.Ru ? $"{model} — {Loc.T("Disconnected")}" : $"{model} Disconnected";
                string msg = !string.IsNullOrWhiteSpace(_lastBatterySummary)
                    ? $"{Loc.T("Last battery")}: {LocBattery(_lastBatterySummary.Replace("   ", "  •  "))}"
                    : Loc.T("Bluetooth connection lost.");
                ShowNotification(title, msg, WinForms.ToolTipIcon.Warning);
                UpdateTrayTooltip(title);
            }
            bool closedCleanly = _lidClosedDisconnect;
            _lidClosedDisconnect = false;
            _ready = false;
            _pushSubscribed = false;
            _lastAncKey = null;
            _findingEarbuds = false;
            _fitTestRunning = false;
            _personalAncRunning = false;
            _batteryEntries.Clear();
            _lastWearTuple = default;
            _flashingSide = 0;
            SetControlsEnabled(false);
            RenderBatteryCards();
            UpdateWornText();
            UpdateModelMetaText();
            RefreshBlueCasterUi();
            if (closedCleanly)
            {
                SetStatus("Case closed — waiting for earbuds…");
                StartReconnectWatcher(12);
            }
            else
            {
                await TryReconnectAsync();
            }
        });
    }

    private readonly Dictionary<byte, string> _pendingAck = new();
    private void Do(byte[] packet, string label)
    {
        if (!_ready || _buds == null) { SetStatus("Not connected"); return; }
        try
        {
            if (packet.Length > 4) _pendingAck[packet[4]] = label;
            _buds.Send(packet);
            SetStatus(label + "…");
        }
        catch (Exception ex) { SetStatus(label + " failed: " + ex.Message); }
    }

    // ── ANC UI Sync ──
    private bool _ancAuto;
    private string? _lastAncKey;

    private void SelectInDict<TKey>(Dictionary<TKey, Button> dict, TKey? active) where TKey : notnull
    {
        foreach (var kv in dict)
            kv.Value.Tag = (active != null && EqualityComparer<TKey>.Default.Equals(kv.Key, active)) ? "sel" : null;
    }

    private void ClearTags(IEnumerable<Button> buttons) { foreach (var b in buttons) b.Tag = null; }

    private void ApplyAncState(BudsConnection.AncState s)
    {
        _ancAuto = s.Auto;
        string ancKey = s.Off ? "off"
            : s.Trans ? (s.VocalTrans ? "trans:vocal" : "trans")
            : (s.Adaptive && _profile.Noise.HasAdaptive) ? ("adaptive:" + s.AdaptiveScope)
            : s.Anc ? "anc:" + s.Level : "?";

        if (_lastAncKey != null && ancKey != _lastAncKey && ancKey != "?" && _ready && _popupSettings.ShowModeHud)
        {
            var (ico, ttl) = s.Off ? ("🔇", Loc.T("Noise control off"))
                : s.Trans ? ("👂", Loc.T(s.VocalTrans ? "Vocal enhancement" : "Transparency mode"))
                : s.Adaptive ? ("✨", Loc.T("Adaptive mode"))
                : ("🎧", Loc.T("Noise cancellation"));
            string? sub = s.Anc && !string.IsNullOrEmpty(s.Level) ? Loc.T(s.Level)
                : (s.Adaptive && !string.IsNullOrEmpty(s.AdaptiveScope) ? Loc.T(s.AdaptiveScope) : null);
            ToastWindow.Show(ico, ttl, sub, null, 2.2);
        }
        if (ancKey != "?") _lastAncKey = ancKey;

        if (s.Off)
        {
            SelectInDict(_noiseButtons, "off");
            if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
            AdaptiveScopePanel.Visibility = Visibility.Collapsed;
            VocalTransGrid.Visibility = Visibility.Collapsed;
            ClearTags(_levelButtons.Values);
            ClearTags(_scopeButtons.Values);
        }
        else if (s.Trans)
        {
            SelectInDict(_noiseButtons, "trans");
            if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
            AdaptiveScopePanel.Visibility = Visibility.Collapsed;
            ClearTags(_levelButtons.Values);
            ClearTags(_scopeButtons.Values);
            if (_profile.Noise.HasVocalTransparency)
            {
                VocalTransGrid.Visibility = Visibility.Visible;
                if (_normalTransBtn != null) _normalTransBtn.Tag = s.VocalTrans ? null : "sel";
                if (_vocalTransBtn != null) _vocalTransBtn.Tag = s.VocalTrans ? "sel" : null;
            }
        }
        else if (s.Adaptive && _profile.Noise.HasAdaptive)
        {
            SelectInDict(_noiseButtons, "adaptive");
            if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
            VocalTransGrid.Visibility = Visibility.Collapsed;
            ClearTags(_levelButtons.Values);
            if (_profile.Noise.HasAdaptiveScopes)
            {
                AdaptiveScopePanel.Visibility = Visibility.Visible;
                if (!string.IsNullOrEmpty(s.AdaptiveScope))
                    SelectInDict(_scopeButtons, s.AdaptiveScope);
            }
        }
        else if (s.Anc)
        {
            SelectInDict(_noiseButtons, "anc");
            if (_profile.Noise.Levels.Length > 0) AncLevelsGrid.Visibility = Visibility.Visible;
            AdaptiveScopePanel.Visibility = Visibility.Collapsed;
            VocalTransGrid.Visibility = Visibility.Collapsed;
            ClearTags(_scopeButtons.Values);
            if (!string.IsNullOrEmpty(s.Level) && _levelButtons.ContainsKey(s.Level))
                SelectInDict(_levelButtons, s.Level);
        }
        MarkOffWhenNotWorn();
    }

    private void ApplyAutoLevel(string level)
    {
        if (!_ancAuto) return;
        foreach (var kv in _levelButtons)
        {
            if (kv.Key != "Auto") kv.Value.Tag = (kv.Key == level) ? "sub" : null;
        }
    }

    private void MarkOffWhenNotWorn()
    {
        if (_bothInCase == true || (_inEarSensorSeen && _anyInEar == false))
        {
            ClearTags(_noiseButtons.Values);
            ClearTags(_levelButtons.Values);
            ClearTags(_scopeButtons.Values);
            if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
            AdaptiveScopePanel.Visibility = Visibility.Collapsed;
            if (_noiseButtons.TryGetValue("off", out var offBtn)) offBtn.Tag = "auto";
        }
    }

    private void ApplyEq(byte[] d)
    {
        var preset = BudsConnection.DecodeEqPreset(d);
        if (preset.HasValue && _eqButtons.ContainsKey(preset.Value))
            SelectInDict(_eqButtons, preset.Value);
    }

    private void ApplyBassValue(byte[] d)
    {
        int? value = BudsConnection.DecodeBassWaveValue(d);
        if (!value.HasValue) return;
        _suppressEvents = true;
        BassSlider.Value = value.Value;
        BassValue.Text = (value.Value > 0 ? "+" : "") + value.Value;
        _suppressEvents = false;
    }

    private void ApplyFeatureSwitches(byte[] d)
    {
        var map = BudsConnection.DecodeFeatureSwitches(d);
        if (map.Count == 0) return;
        int prevReported = _reportedSwitches.Count;
        foreach (var k in map.Keys) _reportedSwitches.Add(k);
        if (prevReported == 0 && _reportedSwitches.Count > 0)
            RebuildSmartFeaturesUi();
        _suppressEvents = true;
        foreach (var kv in map)
        {
            _switchState[kv.Key] = kv.Value;
            if (kv.Key == BudsConnection.FeatureId.BassWave)
            {
                BassToggle.IsChecked = kv.Value;
                BassSlider.Visibility = kv.Value ? Visibility.Visible : Visibility.Collapsed;
            }
            if (kv.Key == BudsConnection.FeatureId.DualConnection)
                DualConnectToggle.IsChecked = kv.Value;
            if (_switchToggles.TryGetValue(kv.Key, out var t))
                t.IsChecked = kv.Value;
            if (kv.Key == BudsConnection.FeatureId.HeadMotion)
                HeadMotionTypePanel.Visibility = (_profile.SupportsHeadMotion && IsSwitchAvailable(BudsConnection.FeatureId.HeadMotion) && kv.Value)
                    ? Visibility.Visible : Visibility.Collapsed;
        }
        _suppressEvents = false;
    }

    private static readonly SolidColorBrush ChargeGreen =
        new(System.Windows.Media.Color.FromRgb(0x4C, 0xC9, 0x5A));

    private static System.Windows.Media.Color BatteryColor(int pct) =>
        pct <= 20 ? System.Windows.Media.Color.FromRgb(0xEB, 0x57, 0x57)
        : pct <= 40 ? System.Windows.Media.Color.FromRgb(0xF5, 0xB0, 0x41)
        : System.Windows.Media.Color.FromRgb(0x30, 0xD1, 0x58);

    private void ApplyBattery(byte[] d)
    {
        var entries = BudsConnection.DecodeBatteryEntries(d);
        if (entries == null || entries.Count == 0) return;

        bool hadCase = _batteryEntries.Any(e => e.Name == "Case");
        bool hasCaseNow = entries.Any(e => e.Name == "Case");
        _batteryEntries = entries;

        string b = string.Join("   ", entries.Select(e => $"{e.Name}: {e.Percent}%{(e.Charging ? " ⚡" : "")}"));
        _lastBatterySummary = b;
        RenderBatteryCards();
        UpdateEarbudIndicators();

        string formatted = b.Replace("   ", "  •  ");
        UpdateTrayTooltip(LocBattery(formatted));

        double minPct = entries.Min(e => (double)e.Percent);
        var (codecLbl, codecHiRes) = GetLiveCodecBadge(includeHiResSuffix: true);

        if (!_batteryNotificationShown)
        {
            _batteryNotificationShown = true;
            if (_popupSettings.ShowConnectPopup)
            {
                var theme = _popupSettings.ResolveTheme(advanceCarousel: true);
                ToastWindow.Show("🎧", CurrentModelName(), CurrentAncPopupSubtitle(), minPct, 6.2,
                    openingAnim: true, formFactor: _profile.FormFactor, onOpenSettings: ShowFromTray,
                    batteryEntries: _batteryEntries, codecBadge: codecLbl, codecIsHiRes: codecHiRes,
                    settings: _popupSettings, overrideTheme: theme,
                    productId: _detectedProductId ?? _profile.Id, colorId: _detectedColorId);
            }
        }
        else if (!hadCase && hasCaseNow
            && (DateTime.UtcNow - _connectedAt).TotalSeconds > 4
            && (DateTime.UtcNow - _lastLidPopupAt).TotalSeconds > 15)
        {
            _lastLidPopupAt = DateTime.UtcNow;
            if (_popupSettings.ShowConnectPopup)
            {
                var theme = _popupSettings.ResolveTheme(advanceCarousel: true);
                ToastWindow.Show("🎧", CurrentModelName(), CurrentAncPopupSubtitle(), minPct, 6.2,
                    openingAnim: true, formFactor: _profile.FormFactor, onOpenSettings: ShowFromTray,
                    batteryEntries: _batteryEntries, codecBadge: codecLbl, codecIsHiRes: codecHiRes,
                    settings: _popupSettings, overrideTheme: theme,
                    productId: _detectedProductId ?? _profile.Id, colorId: _detectedColorId);
            }
        }
    }

    private void RenderBatteryCards()
    {
        if (BatteryCardsGrid == null || BatteryText == null) return;
        BatteryCardsGrid.Children.Clear();
        if (!_ready || _batteryEntries.Count == 0)
        {
            BatteryText.Text = Loc.T("Battery: —");
            BatteryCardsGrid.Visibility = Visibility.Collapsed;
            return;
        }

        BatteryText.Text = Loc.T("Battery");
        BatteryCardsGrid.Columns = Math.Min(3, _batteryEntries.Count);

        foreach (var entry in _batteryEntries)
        {
            int pct = Math.Clamp(entry.Percent, 0, 100);
            var fillColor = BatteryColor(pct);
            var stack = new StackPanel();

            stack.Children.Add(new TextBlock
            {
                Text = Loc.T(entry.Name),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA2, 0xB4)),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            var pctRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 5)
            };
            pctRow.Children.Add(new TextBlock
            {
                Text = $"{pct}%",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = System.Windows.Media.Brushes.White
            });
            if (entry.Charging)
            {
                pctRow.Children.Add(new TextBlock
                {
                    Text = "⚡",
                    FontSize = 11.5,
                    Foreground = ChargeGreen,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 0, 0)
                });
            }
            stack.Children.Add(pctRow);

            var trackGrid = new Grid { Height = 3.5 };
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
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x28, 255, 255, 255)),
                CornerRadius = new CornerRadius(2),
                Child = trackGrid
            });

            BatteryCardsGrid.Children.Add(new Border
            {
                Margin = new Thickness(3, 0, 3, 0),
                Padding = new Thickness(8, 7, 8, 7),
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(entry.Charging
                    ? System.Windows.Media.Color.FromArgb(0x1E, 0x30, 0xD1, 0x58)
                    : System.Windows.Media.Color.FromRgb(0x25, 0x29, 0x36)),
                BorderBrush = new SolidColorBrush(entry.Charging
                    ? System.Windows.Media.Color.FromArgb(0x66, 0x30, 0xD1, 0x58)
                    : System.Windows.Media.Color.FromRgb(0x34, 0x3B, 0x4C)),
                BorderThickness = new Thickness(1),
                Child = stack
            });
        }
        BatteryCardsGrid.Visibility = Visibility.Visible;
    }

    private static string LocBattery(string s) => !Loc.Ru ? s :
        s.Replace("Left", "Л").Replace("Right", "П").Replace("Case", "Кейс");

    private void ApplyCustomEqList(byte[] d)
    {
        var list = BudsConnection.DecodeCustomEqList(d);
        if (list.Count > 0 && list[0].Frequencies is int[] freqs && freqs.Length > 0 && freqs.All(f => f > 0))
            BuildBands(freqs);
        if (SlotCombo.IsDropDownOpen) return;
        if (SameSlots(list, _customEqSlots)) return;
        _customEqSlots = list;
        PopulateSlotCombo();
    }

    private static bool SameSlots(List<BudsConnection.EqEntry> a, List<BudsConnection.EqEntry> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Id != b[i].Id || a[i].Name != b[i].Name || a[i].IsSelected != b[i].IsSelected)
                return false;
        return true;
    }

    private async Task TryReconnectAsync()
    {
        if (_buds == null) return;
        var mac = _buds.Mac;
        _ready = false;
        _lastAncKey = null;
        SetStatus($"Reconnecting to {mac}…");
        try
        {
            var buds = _buds;
            var prof = _profile;
            await Task.Run(() => ConnectTransport(buds, mac, prof));
            _ready = true;
            _wasConnected = true;
            _connectedAt = DateTime.UtcNow;
            _lidClosedDisconnect = false;
            _pushSubscribed = false;
            _batteryNotificationShown = false;
            _batteryEntries.Clear();
            _lastWearTuple = default;
            _reconnectTimer?.Stop();
            SetControlsEnabled(true);
            RenderBatteryCards();
            UpdateModelMetaText();
            UpdateWornText();
            RefreshBlueCasterUi();
            SetStatus(_buds.IsUsingBlueCaster ? $"Connected to {mac} (BlueCaster)" : "Connected to " + mac);
            SaveLastDeviceMac(mac);
            _buds.RequestProductId();
            _buds.RequestCapabilities();
            _buds.RequestFirmware();
            _buds.RequestColorId();
            _buds.RequestBroadcastCodes();
            _buds.RequestBattery();
            _buds.RequestFullState(_profile);
            RequestModelExtras();
            StartBatteryTimer(4);
        }
        catch
        {
            SetStatus("Earbuds unavailable — press Connect to retry.");
            StartReconnectWatcher(2);
        }
    }

    private void StartReconnectWatcher(int seconds = 2)
    {
        if (_reconnectTimer == null)
        {
            _reconnectTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            _reconnectTimer.Tick += async (_, _) =>
            {
                if (_ready || _connecting) return;
                _reconnectTicks++;
                // Periodically probe for BlueCaster in case the user launched it after this app
                if (!_blueCaster.IsConnected && _reconnectTicks % 3 == 0)
                {
                    bool foundBc = await Task.Run(() => _blueCaster.TryConnect(600));
                    if (foundBc)
                    {
                        LoadDevices();
                        RefreshBlueCasterUi();
                    }
                }
                if (_blueCaster.IsConnected)
                {
                    var streamMac = _blueCaster.StreamingDeviceAddress();
                    if (!string.IsNullOrWhiteSpace(streamMac))
                    {
                        var curMac = SelectedMac();
                        if (curMac == null || BlueCasterClient.NormalizeMac(curMac) != BlueCasterClient.NormalizeMac(streamMac))
                            LoadDevices();
                    }
                }
                var mac = SelectedMac();
                if (mac == null) return;
                string? devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name;
                if (IsDeviceAvailable(mac, devName))
                {
                    _reconnectTimer.Stop();
                    await ConnectAsync(mac);
                }
            };
        }
        else
        {
            _reconnectTimer.Interval = TimeSpan.FromSeconds(seconds);
        }
        _reconnectTimer.Start();
    }

    private string _lastStatus = "Connecting…";
    private void SetStatus(string s)
    {
        _lastStatus = s;
        StatusText.Text = Loc.Status(s);
    }

    // ── Noise Control Actions ──
    private void OnAnc()
    {
        SelectInDict(_noiseButtons, "anc");
        if (_profile.Noise.Levels.Length > 0) AncLevelsGrid.Visibility = Visibility.Visible;
        AdaptiveScopePanel.Visibility = Visibility.Collapsed;
        VocalTransGrid.Visibility = Visibility.Collapsed;
        ushort mask = _profile.Noise.AncSend != 0 ? _profile.Noise.AncSend : (ushort)0x0002;
        Do(BudsConnection.AncMask(mask), _profile.IsPro3 ? "ANC on" : "Noise Cancellation");
    }

    private void OnAdaptive()
    {
        SelectInDict(_noiseButtons, "adaptive");
        if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
        VocalTransGrid.Visibility = Visibility.Collapsed;
        ClearTags(_levelButtons.Values);
        if (_profile.Noise.HasAdaptiveScopes) AdaptiveScopePanel.Visibility = Visibility.Visible;
        ushort mask = _profile.Noise.AdaptiveMask != 0 ? _profile.Noise.AdaptiveMask : (ushort)0x0800;
        Do(BudsConnection.AncMask(mask), "Adaptive");
    }

    private void OnAdaptiveScope(NoiseMaskOption scope)
    {
        SelectInDict(_noiseButtons, "adaptive");
        SelectInDict(_scopeButtons, scope.Label);
        Do(BudsConnection.AncAdaptiveScope(scope.Mask), $"Adaptive · {scope.Label}");
    }

    private void OnTrans()
    {
        SelectInDict(_noiseButtons, "trans");
        if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
        AdaptiveScopePanel.Visibility = Visibility.Collapsed;
        ClearTags(_levelButtons.Values);
        if (_profile.Noise.HasVocalTransparency)
        {
            VocalTransGrid.Visibility = Visibility.Visible;
            if (_normalTransBtn != null) _normalTransBtn.Tag = "sel";
            if (_vocalTransBtn != null) _vocalTransBtn.Tag = null;
        }
        ushort mask = _profile.Noise.TransSend != 0 ? _profile.Noise.TransSend : (ushort)0x0004;
        Do(BudsConnection.AncMask(mask), "Transparency");
    }

    private void OnVocalTrans()
    {
        if (_profile.Noise.VocalTransMask == 0) return;
        SelectInDict(_noiseButtons, "trans");
        if (_normalTransBtn != null) _normalTransBtn.Tag = null;
        if (_vocalTransBtn != null) _vocalTransBtn.Tag = "sel";
        Do(BudsConnection.AncMask(_profile.Noise.VocalTransMask), "Vocal enhancement");
    }

    private void OnOff()
    {
        SelectInDict(_noiseButtons, "off");
        if (!_profile.IsPro3) AncLevelsGrid.Visibility = Visibility.Collapsed;
        AdaptiveScopePanel.Visibility = Visibility.Collapsed;
        VocalTransGrid.Visibility = Visibility.Collapsed;
        ClearTags(_levelButtons.Values);
        ClearTags(_scopeButtons.Values);
        ushort mask = _profile.Noise.OffSend != 0 ? _profile.Noise.OffSend : (ushort)0x0001;
        Do(BudsConnection.AncMask(mask), "ANC off");
    }

    private void OnLevel(NoiseMaskOption lvl)
    {
        SelectInDict(_noiseButtons, "anc");
        SelectInDict(_levelButtons, lvl.Label);
        string key = lvl.Label switch
        {
            "High" => "ANC High", "Moderate" => "ANC Moderate", "Low" => "ANC Low", "Auto" => "ANC Auto", _ => lvl.Label
        };
        Do(BudsConnection.AncMask(lvl.Mask), key);
    }

    // ── EQ Presets ──
    private void OnEqPreset(EqPresetOption preset)
    {
        SelectInDict(_eqButtons, preset.Id);
        Do(BudsConnection.Eq(preset.Id), $"EQ: {preset.Label}");
    }

    // ── Spatial Audio ──
    private void HighlightSpatial()
    {
        SpatialOffBtn.Tag = _spatialMode == 0 ? "sel" : null;
        SpatialFixedBtn.Tag = _spatialMode == 1 ? "sel" : null;
        SpatialHeadBtn.Tag = _spatialMode == 2 ? "sel" : null;
    }

    private void SetSpatial(byte mode)
    {
        bool hadHiRes = mode != 0 && _switchState.TryGetValue(BudsConnection.FeatureId.HiResAudio, out var hrOn) && hrOn;
        _spatialMode = mode;
        HighlightSpatial();
        if (hadHiRes && _switchToggles.TryGetValue(BudsConnection.FeatureId.HiResAudio, out var hr))
        { _suppressEvents = true; hr.IsChecked = false; _switchState[BudsConnection.FeatureId.HiResAudio] = false; _suppressEvents = false; }
        string lbl = mode == 0 ? "Spatial Audio: Off" : (mode == 1 ? "Spatial Audio: Fixed" : "Spatial Audio: Head tracking");
        byte[] pkt = (_supportedCmds.Count == 0 || _supportedCmds.Contains(1058))
            ? BudsConnection.SetSpatialAudio(mode)
            : BudsConnection.Switch(BudsConnection.FeatureId.SpatialSwitch, mode != 0);
        if (hadHiRes && _ready && _buds != null)
        {
            try { _buds.Send(BudsConnection.Switch(BudsConnection.FeatureId.HiResAudio, false)); } catch { }
            _ = Task.Delay(150).ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (_ready) Do(pkt, lbl); }));
        }
        else
        {
            Do(pkt, lbl);
        }
    }
    private void OnSpatialOff(object s, RoutedEventArgs e) => SetSpatial(0);
    private void OnSpatialFixed(object s, RoutedEventArgs e) => SetSpatial(1);
    private void OnSpatialHead(object s, RoutedEventArgs e) => SetSpatial(2);

    // ── Smart / Buds Pro 4 Features ──
    private void OnFeatureSwitchClicked(byte fid, bool on)
    {
        if (_suppressEvents) return;
        byte[]? mutexPkt = null;
        if (on && fid == BudsConnection.FeatureId.SpeechPerception
            && _switchState.TryGetValue(BudsConnection.FeatureId.VoiceCommand, out var vcOn) && vcOn)
        {
            if (_switchToggles.TryGetValue(BudsConnection.FeatureId.VoiceCommand, out var vc))
            { _suppressEvents = true; vc.IsChecked = false; _suppressEvents = false; }
            _switchState[BudsConnection.FeatureId.VoiceCommand] = false;
            mutexPkt = BudsConnection.Switch(BudsConnection.FeatureId.VoiceCommand, false);
        }
        else if (on && fid == BudsConnection.FeatureId.VoiceCommand
            && _switchState.TryGetValue(BudsConnection.FeatureId.SpeechPerception, out var spOn) && spOn)
        {
            if (_switchToggles.TryGetValue(BudsConnection.FeatureId.SpeechPerception, out var sp))
            { _suppressEvents = true; sp.IsChecked = false; _suppressEvents = false; }
            _switchState[BudsConnection.FeatureId.SpeechPerception] = false;
            mutexPkt = BudsConnection.Switch(BudsConnection.FeatureId.SpeechPerception, false);
        }
        else if (on && fid == BudsConnection.FeatureId.HiResAudio && _spatialMode != 0)
        {
            _spatialMode = 0;
            HighlightSpatial();
            mutexPkt = (_supportedCmds.Count == 0 || _supportedCmds.Contains(1058))
                ? BudsConnection.SetSpatialAudio(0)
                : BudsConnection.Switch(BudsConnection.FeatureId.SpatialSwitch, false);
        }

        _switchState[fid] = on;
        if (fid == BudsConnection.FeatureId.HeadMotion)
        {
            HeadMotionTypePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on && _ready) try { _buds?.RequestHeadMotionType(); } catch { }
        }

        void SendTarget()
        {
            if (!_ready || _buds == null) return;
            if (fid == BudsConnection.FeatureId.HiResAudio && on && (_supportedCmds.Count == 0 || _supportedCmds.Contains(1050)))
            {
                try { _buds.Send(BudsConnection.SetHighAudioCodec(codecType: 8, hiRes: true, allCapability: 0)); } catch { }
            }
            Do(BudsConnection.Switch(fid, on), $"{BudsConnection.FeatureId.Name(fid)}: {(on ? "On" : "Off")}");
        }

        if (mutexPkt != null && _ready && _buds != null)
        {
            try { _buds.Send(mutexPkt); } catch { }
            _ = Task.Delay(150).ContinueWith(_ => Dispatcher.BeginInvoke(SendTarget));
        }
        else
        {
            SendTarget();
        }
    }

    private void InitHeadMotionCombo()
    {
        _suppressEvents = true;
        HeadMotionCombo.Items.Clear();
        HeadMotionCombo.Items.Add(Loc.T("Nod: Answer · Shake: Decline"));
        HeadMotionCombo.Items.Add(Loc.T("Shake: Answer · Nod: Decline"));
        HeadMotionCombo.SelectedIndex = _headMotionType == 1 ? 1 : 0;
        _suppressEvents = false;
    }

    private void OnHeadMotionTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || !_ready || HeadMotionCombo.SelectedIndex < 0) return;
        _headMotionType = HeadMotionCombo.SelectedIndex;
        Do(BudsConnection.SetHeadMotionType(_headMotionType),
            _headMotionType == 0 ? "Head motion: Nod to answer" : "Head motion: Shake to answer");
    }

    private void OnPromptVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int lvl = Math.Clamp((int)Math.Round(e.NewValue), 1, 10);
        if (PromptVolumeValue != null) PromptVolumeValue.Text = $"{lvl * 10}%";
        if (_suppressEvents || !_ready) return;
        Do(BudsConnection.SetPromptVolume(lvl), $"Prompt volume: {lvl * 10}%");
    }

    private void OnToggleFindEarbuds(object sender, RoutedEventArgs e)
    {
        if (!_ready) { SetStatus("Not connected"); return; }
        _findingEarbuds = !_findingEarbuds;
        FindEarbudsBtn.Content = Loc.T(_findingEarbuds ? "Stop ringing" : "Ring earbuds");
        Do(BudsConnection.SetFindMode(_findingEarbuds), _findingEarbuds ? "Ringing earbuds" : "Stopped ringing");
    }

    // ── Dual Connection ──
    private void OnDualConnectToggle(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        bool on = DualConnectToggle.IsChecked == true;
        _switchState[BudsConnection.FeatureId.DualConnection] = on;
        Do(BudsConnection.Switch(BudsConnection.FeatureId.DualConnection, on), $"Dual connection: {(on ? "On" : "Off")}");
        // Companion auto-switch sync (0x0413: 08 00 00 after ON, 08 00 01 after OFF)
        _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (_ready) try { _buds?.Send(BudsConnection.SetDualAutoSwitch(!on)); } catch { }
        }));
        if (on && _profile.SupportsMultiConnectManager)
            _ = Task.Delay(500).ContinueWith(_ => Dispatcher.BeginInvoke(() => { try { _buds?.RequestMultiConnect(); } catch { } }));
    }

    private void OnRefreshMultiConnect(object sender, RoutedEventArgs e)
    {
        if (_ready) try { _buds?.RequestMultiConnect(); } catch { }
    }

    private void RenderMultiConnectDevices()
    {
        MultiDevicesPanel.Children.Clear();
        foreach (var dev in _multiDevices)
        {
            var row = new Grid { Margin = new Thickness(2, 4, 2, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = (dev.IsConnected ? "● " : "○ ") + dev.Name,
                Foreground = new SolidColorBrush(dev.IsConnected ? System.Windows.Media.Color.FromRgb(0xE6, 0xE8, 0xEE) : System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xB0)),
                FontSize = 12.5,
                FontWeight = dev.IsConnected ? FontWeights.SemiBold : FontWeights.Normal
            });
            info.Children.Add(new TextBlock
            {
                Text = Loc.T(dev.IsAudioActive ? "Audio active" : (dev.IsConnected ? "Connected" : "Disconnected")),
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x90, 0xA0)),
                FontSize = 10.5
            });
            Grid.SetColumn(info, 0);
            row.Children.Add(info);

            if (_preferredDeviceSupported)
            {
                var capturedPref = dev;
                bool isPref = !string.IsNullOrEmpty(_preferredDeviceMac)
                    && _preferredDeviceMac.Equals(dev.Mac, StringComparison.OrdinalIgnoreCase);
                var starBtn = new Button
                {
                    Content = isPref ? "★" : "☆",
                    Style = PillStyle,
                    Height = 28,
                    Width = 30,
                    FontSize = 13,
                    Margin = new Thickness(0, 0, 6, 0),
                    Foreground = new SolidColorBrush(isPref ? System.Windows.Media.Color.FromRgb(0xF5, 0xC5, 0x42) : System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xB0)),
                    ToolTip = Loc.T(isPref ? "Preferred device (click for Automatic)" : "Set as preferred audio device"),
                    IsEnabled = _ready
                };
                starBtn.Click += (_, _) =>
                {
                    string? nextMac = isPref ? null : capturedPref.Mac;
                    _preferredDeviceMac = nextMac;
                    Do(BudsConnection.SetPreferredDevice(nextMac),
                        nextMac != null ? $"Preferred device: {capturedPref.Name}" : "Preferred device: Automatic");
                    RenderMultiConnectDevices();
                };
                Grid.SetColumn(starBtn, 1);
                row.Children.Add(starBtn);
            }

            if (dev.IsCurrentDevice)
            {
                var cur = new TextBlock
                {
                    Text = Loc.T("This PC"),
                    Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0x77, 0xF0)),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(cur, 2);
                row.Children.Add(cur);
            }
            else
            {
                var captured = dev;
                var btn = new Button
                {
                    Content = Loc.T(dev.IsConnected ? "Disconnect" : "Connect"),
                    Style = PillStyle,
                    Height = 28,
                    Width = 96,
                    FontSize = 11,
                    Margin = new Thickness(0),
                    IsEnabled = _ready
                };
                btn.Click += (_, _) =>
                {
                    byte op = captured.IsConnected ? (byte)2 : (byte)1;
                    byte[]? pkt = (_profile.IsRealme && !_supportedCmds.Contains(1065))
                        ? BudsConnection.SetRealmeDeviceAction(captured.IsConnected ? (byte)0x00 : (byte)0x01, captured.Mac)
                        : BudsConnection.SetMultiConnectOp(op, captured.Mac);
                    if (pkt != null)
                    {
                        Do(pkt, captured.IsConnected ? $"Disconnecting {captured.Name}" : $"Connecting {captured.Name}");
                        _ = Task.Delay(900).ContinueWith(_ => Dispatcher.BeginInvoke(() => { try { _buds?.RequestMultiConnect(); } catch { } }));
                    }
                };
                Grid.SetColumn(btn, 2);
                row.Children.Add(btn);
            }
            MultiDevicesPanel.Children.Add(row);
        }
    }

    // ── Custom EQ (dynamic 6-band or 10-band) ──
    private void BuildBands(int[] targetBands)
    {
        if (targetBands.Length == 0) targetBands = BudsConnection.EqBands;
        bool same = _bands.Length == targetBands.Length && _eqBands.SequenceEqual(targetBands);
        CustomEqHeader.Text = Loc.T(targetBands.Length == 10 ? "CUSTOM EQ (10-BAND)" : "CUSTOM EQ");
        if (same && BandRows.Children.Count == targetBands.Length) return;

        _eqBands = targetBands;
        _bands = new Slider[targetBands.Length];
        BandRows.Children.Clear();

        var loBrush = (System.Windows.Media.Brush)new BrushConverter().ConvertFrom("#9AA0B0")!;
        var accBrush = (System.Windows.Media.Brush)new BrushConverter().ConvertFrom("#4C77F0")!;

        for (int i = 0; i < targetBands.Length; i++)
        {
            int hz = targetBands[i];
            var grid = new Grid { Margin = new Thickness(2, 2, 2, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

            var lbl = new TextBlock { Text = hz >= 1000 ? $"{hz / 1000}k" : $"{hz}", Foreground = loBrush, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
            Grid.SetColumn(lbl, 0);

            var slider = new Slider { Minimum = -6, Maximum = 6, Value = 0, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(slider, 1);
            _bands[i] = slider;

            var val = new TextBlock { Text = "0", Foreground = accBrush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(val, 2);
            slider.ValueChanged += (_, ev) => { int v = (int)Math.Round(ev.NewValue); val.Text = (v > 0 ? "+" : "") + v; };

            grid.Children.Add(lbl); grid.Children.Add(slider); grid.Children.Add(val);
            BandRows.Children.Add(grid);
        }
    }

    private int[] BandValues()
    {
        var db = new int[_bands.Length];
        for (int i = 0; i < _bands.Length; i++) db[i] = (int)Math.Round(_bands[i].Value);
        return db;
    }

    private List<BudsConnection.EqEntry> _customEqSlots = new();
    private record SlotItem(byte Id, string Label) { public override string ToString() => Label; }
    private string EqName() => string.IsNullOrWhiteSpace(EqNameBox.Text) ? "Custom" : EqNameBox.Text.Trim();
    private byte SelectedSlotId() => SlotCombo.SelectedItem is SlotItem s ? s.Id : (byte)(SlotCombo.SelectedIndex + 1);

    private void PopulateSlotCombo()
    {
        int prevIndex = SlotCombo.SelectedIndex;
        SlotCombo.Items.Clear();
        foreach (var eq in _customEqSlots)
            SlotCombo.Items.Add(new SlotItem(eq.Id, $"{eq.Name}{(eq.IsSelected ? " ✓" : "")}"));
        SlotCombo.SelectedIndex = prevIndex >= 0 && prevIndex < SlotCombo.Items.Count ? prevIndex : 0;
    }

    private void OnApplyCustomEq(object sender, RoutedEventArgs e)
    {
        if (!_ready || _buds == null) { SetStatus("Not connected"); return; }
        Do(BudsConnection.CustomEq(EqName(), BandValues(), op: 1, eqId: 0, bands: _eqBands), $"Create EQ '{EqName()}'");
        _buds.RequestCustomEqList();
    }

    private void OnSelectEq(object sender, RoutedEventArgs e)
    {
        if (!_ready || _buds == null) { SetStatus("Not connected"); return; }
        byte id = SelectedSlotId();
        var eq = _customEqSlots.Find(x => x.Id == id);
        if (eq == null) { SetStatus($"Slot {id} is empty — create an EQ first"); return; }
        Do(BudsConnection.CustomEq(eq.Name, eq.DbValues, op: 2, eqId: id, bands: eq.Frequencies ?? _eqBands), $"Select EQ '{eq.Name}' (slot {id})");
    }

    private void OnDeleteEq(object sender, RoutedEventArgs e)
    {
        if (!_ready || _buds == null) { SetStatus("Not connected"); return; }
        byte id = SelectedSlotId();
        var eq = _customEqSlots.Find(x => x.Id == id);
        if (eq == null) { SetStatus($"Slot {id} is empty — nothing to delete"); return; }
        Do(BudsConnection.CustomEq(eq.Name, eq.DbValues, op: 3, eqId: id, bands: eq.Frequencies ?? _eqBands), $"Delete EQ '{eq.Name}' (slot {id})");
        _buds.RequestCustomEqList();
    }

    // ── BassWave ──
    private void OnBassToggle(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        bool on = BassToggle.IsChecked == true;
        BassSlider.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!_ready || _buds == null) return;
        int v = (int)Math.Round(BassSlider.Value);
        Do(BudsConnection.Switch(BudsConnection.FeatureId.BassWave, on), on ? $"BassWave on ({(v > 0 ? "+" : "")}{v})" : "BassWave off");
        if (on) { try { _buds.Send(BudsConnection.BassWave(v)); } catch { } }
    }

    private void OnBassChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int v = (int)Math.Round(e.NewValue);
        if (BassValue != null) BassValue.Text = (v > 0 ? "+" : "") + v;
        if (_suppressEvents || !_ready || _buds == null || BassToggle.IsChecked != true) return;
        Do(BudsConnection.BassWave(v), $"BassWave {(v > 0 ? "+" : "")}{v}");
    }

    // ── System tray ──
    private WinForms.ToolStripMenuItem? _trayShowItem;
    private WinForms.ToolStripSeparator? _trayBcSep;
    private WinForms.ToolStripMenuItem? _trayBcStreamItem;
    private WinForms.ToolStripMenuItem? _trayBcCodecMenu;
    private WinForms.ToolStripMenuItem? _trayPreviewItem;
    private WinForms.ToolStripMenuItem? _trayLangItem;
    private WinForms.ToolStripMenuItem? _trayStartupItem;
    private WinForms.ToolStripMenuItem? _trayExitItem;

    private static string LangMenuText() =>
        Loc.T("Language") + ": " + (Loc.Ru ? "Русский → English" : "English → Русский");

    private void ApplyLanguage()
    {
        Loc.Apply(this);
        Loc.Apply(_logWindow);
        _logWindow.RefreshLocalization();
        if (_trayShowItem != null) _trayShowItem.Text = Loc.T("Show");
        if (_trayPreviewItem != null) _trayPreviewItem.Text = Loc.T("Preview popup");
        if (_trayLangItem != null) _trayLangItem.Text = LangMenuText();
        if (_trayStartupItem != null) _trayStartupItem.Text = Loc.T("Start with Windows");
        if (_trayExitItem != null) _trayExitItem.Text = Loc.T("Exit");
        InitHeadMotionCombo();
        InitBlueCasterCombos();
        InitPopupSettingsUi();
        ApplyDeviceProfile(_profile);
        RenderMultiConnectDevices();
        SetStatus(_lastStatus);
        UpdateWornText();
        RefreshBlueCasterUi();
        UpdateTrayBlueCasterMenu();
        if (_availableUpdate != null && UpdateBannerTitle != null)
            UpdateBannerTitle.Text = $"{Loc.T("Update available")}: v{_availableUpdate.Version}";
        if (LeftBudBadge != null) LeftBudBadge.ToolTip = Loc.T("Left");
        if (RightBudBadge != null) RightBudBadge.ToolTip = Loc.T("Right");
        RenderBatteryCards();
        if (_ready && _lastBatterySummary != null)
            UpdateTrayTooltip(LocBattery(_lastBatterySummary.Replace("   ", "  •  ")));
        else
            UpdateTrayTooltip(CurrentModelName());
        RefreshGestureCombos();
    }

    private void SetupTray()
    {
        _tray = new WinForms.NotifyIcon { Icon = LoadTrayIcon(), Text = "OnePlus Buds", Visible = true };
        _tray.DoubleClick += (_, _) => ShowFromTray();
        var menu = new WinForms.ContextMenuStrip();
        _trayShowItem = new WinForms.ToolStripMenuItem(Loc.T("Show"));
        _trayShowItem.Click += (_, _) => ShowFromTray();
        menu.Items.Add(_trayShowItem);

        _trayBcSep = new WinForms.ToolStripSeparator { Visible = false };
        menu.Items.Add(_trayBcSep);

        _trayBcStreamItem = new WinForms.ToolStripMenuItem(Loc.T("Connect audio")) { Visible = false };
        _trayBcStreamItem.Click += (_, _) => Dispatcher.BeginInvoke(() => OnBcStreamToggleClick(this, new RoutedEventArgs()));
        menu.Items.Add(_trayBcStreamItem);

        _trayBcCodecMenu = new WinForms.ToolStripMenuItem(Loc.T("Audio codec")) { Visible = false };
        menu.Items.Add(_trayBcCodecMenu);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        _trayPreviewItem = new WinForms.ToolStripMenuItem(Loc.T("Preview popup"));
        _trayPreviewItem.Click += (_, _) =>
        {
            var previewEntries = _batteryEntries.Count > 0
                ? _batteryEntries
                : new List<BudsConnection.BatteryEntry>
                {
                    new("Left", 90, false),
                    new("Right", 90, false),
                    new("Case", 75, true)
                };
            ShowPopupPreview(previewEntries);
        };
        menu.Items.Add(_trayPreviewItem);

        _trayLangItem = new WinForms.ToolStripMenuItem(LangMenuText());
        _trayLangItem.Click += (_, _) => { Loc.Set(!Loc.Ru); ApplyLanguage(); };
        menu.Items.Add(_trayLangItem);

        _trayStartupItem = new WinForms.ToolStripMenuItem(Loc.T("Start with Windows"))
        { CheckOnClick = true, Checked = IsRunOnStartupEnabled() };
        _trayStartupItem.Click += (_, _) => { SetRunOnStartup(_trayStartupItem.Checked); UpdateStartupCheckState(); };
        menu.Items.Add(_trayStartupItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());
        _trayExitItem = new WinForms.ToolStripMenuItem(Loc.T("Exit"));
        _trayExitItem.Click += (_, _) => OnClose(this, new RoutedEventArgs());
        menu.Items.Add(_trayExitItem);
        _tray.ContextMenuStrip = menu;
    }

    private void UpdateTrayBlueCasterMenu()
    {
        if (_trayBcSep == null || _trayBcStreamItem == null || _trayBcCodecMenu == null) return;
        bool show = _blueCaster.IsConnected && _bcProfile != null;
        _trayBcSep.Visible = show;
        _trayBcStreamItem.Visible = show;
        _trayBcCodecMenu.Visible = show;
        if (!show || _bcProfile == null) return;

        var snap = _blueCaster.Snapshot;
        var st = snap.Stream;
        bool streaming = st.State == "streaming";
        bool busy = st.State is "connecting" or "reconnecting";
        string liveCodec = streaming && st.Info != null
            ? BlueCasterClient.FormatCodecDisplay(st.Info.Codec)
            : BlueCasterClient.FormatCodecDisplay(snap.AutoCodec ? "auto" : _bcProfile.Codec);

        _trayBcStreamItem.Text = streaming
            ? $"BlueCaster: {Loc.T("Disconnect audio")} ({liveCodec})"
            : (busy ? $"BlueCaster: {Loc.T("Connecting audio…")}" : $"BlueCaster: {Loc.T("Connect audio")}");

        string effectiveCodec = snap.AutoCodec ? "auto" : _bcProfile.Codec;
        _trayBcCodecMenu.Text = $"{Loc.T("Audio codec")}: {liveCodec}";
        _trayBcCodecMenu.DropDownItems.Clear();
        var avail = _blueCaster.GetAvailableCodecOptions(_bcProfile.DeviceAddress, effectiveCodec);
        foreach (var opt in avail)
        {
            string key = opt.Key;
            string lbl = key == "auto" ? Loc.T(opt.Label) : opt.Label;
            var item = new WinForms.ToolStripMenuItem(lbl)
            {
                Checked = key.Equals(effectiveCodec, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => Dispatcher.BeginInvoke(async () =>
            {
                if (_bcProfile == null || _bcApplying) return;
                var (q, sr, bd, abr, ll) = BlueCasterClient.ReadCodecSettings(_bcProfile, key);
                await ApplyCurrentBcCodecAsync(key, q, sr, bd, abr, ll);
            });
            _trayBcCodecMenu.DropDownItems.Add(item);
        }
    }

    private void OnStateChanged(object? sender, EventArgs e) { if (WindowState == WindowState.Minimized) Hide(); }
    internal void ShowFromTray() { Show(); WindowState = WindowState.Normal; Activate(); Focus(); }

    private const string StartupRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "OnePlusBuds";

    public static bool IsRunOnStartupEnabled()
    {
        try { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(StartupRegKey, false); return key?.GetValue(StartupValueName) != null; }
        catch { return false; }
    }

    public static void SetRunOnStartup(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(StartupRegKey, true);
            if (key == null) return;
            if (enable)
            {
                string exePath = Environment.ProcessPath ?? "";
                if (string.IsNullOrEmpty(exePath)) try { exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? ""; } catch { }
                if (!string.IsNullOrEmpty(exePath)) key.SetValue(StartupValueName, $"\"{exePath}\" --minimized");
            }
            else key.DeleteValue(StartupValueName, false);
        }
        catch { }
    }

    internal void UpdateStartupCheckState() { if (_trayStartupItem != null) _trayStartupItem.Checked = IsRunOnStartupEnabled(); }

    private DateTime _lastNotificationTime = DateTime.MinValue;
    private string _lastNotificationContent = "";

    private void ShowNotification(string title, string message, WinForms.ToolTipIcon icon)
    {
        var now = DateTime.UtcNow;
        string key = $"{title}::{message}";
        if (key == _lastNotificationContent && (now - _lastNotificationTime).TotalSeconds < 3) return;
        _lastNotificationTime = now;
        _lastNotificationContent = key;
        if (_tray != null)
        {
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (!_tray.Visible) _tray.Visible = true;
                    _tray.BalloonTipTitle = title;
                    _tray.BalloonTipText = message;
                    _tray.BalloonTipIcon = icon;
                    _tray.ShowBalloonTip(4000);
                }
                catch { }
            });
        }
    }

    private void UpdateTrayTooltip(string text)
    {
        if (_tray == null) return;
        try { _tray.Text = text.Length > 63 ? text[..60] + "..." : text; } catch { }
    }

    // ── Earbud Controls (Gestures — supports Tap AND Pinch models!) ──
    private byte _selectedGestureSide = 1;
    private bool _suppressGestureEvents;
    private readonly Dictionary<(byte side, byte cat, byte gid), byte> _gestureMap = new();

    private record GestureActionItem(byte ActionId, string Label) { public override string ToString() => Loc.T(Label); }

    private static readonly GestureActionItem[] SingleTapActions = { new(0x01, "Play / Pause"), new(0x00, "None") };
    private static readonly GestureActionItem[] DoubleTapActions = { new(0x06, "Next track"), new(0x05, "Previous track"), new(0x01, "Play / Pause"), new(0x03, "Voice Assistant"), new(0x11, "Game Mode"), new(0x00, "None") };
    private static readonly GestureActionItem[] TripleTapActions = { new(0x03, "Voice Assistant"), new(0x05, "Previous track"), new(0x06, "Next track"), new(0x11, "Game Mode"), new(0x00, "None") };
    private static readonly GestureActionItem[] SlideActions     = { new(0x08, "Volume control"), new(0x00, "None") };
    private static readonly GestureActionItem[] PinchSlideActions = { new(0x07, "Volume control"), new(0x00, "None") };
    private static readonly GestureActionItem[] TouchHoldActions = { new(0x07, "Noise control"), new(0x03, "Voice Assistant"), new(0x00, "None") };
    private static readonly GestureActionItem[] PinchHoldActions = { new(0x08, "Noise control"), new(0x03, "Voice Assistant"), new(0x00, "None") };
    private static readonly GestureActionItem[] CallDoubleTapActions = { new(0x1D, "Answer / End call"), new(0x00, "None") };
    private static readonly GestureActionItem[] CallTouchHoldActions = { new(0x1C, "Decline call"), new(0x00, "None") };
    private static readonly GestureActionItem[] CallMuteActions      = { new(0x19, "Mute / Unmute mic"), new(0x00, "None") };

    private void InitGestureCombos()
    {
        SingleTapCombo.ItemsSource = SingleTapActions;
        DoubleTapCombo.ItemsSource = DoubleTapActions;
        TripleTapCombo.ItemsSource = TripleTapActions;
        CallDoubleTapCombo.ItemsSource = CallDoubleTapActions;
        CallTouchHoldCombo.ItemsSource = CallTouchHoldActions;
        CallTripleCombo.ItemsSource = CallMuteActions;
        UpdateGestureUiForProfile();
    }

    private void UpdateGestureUiForProfile()
    {
        bool pinch = _profile.SupportsPinch;
        SingleTapLbl.Text = Loc.T(pinch ? "Single pinch" : "Single-tap");
        DoubleTapLbl.Text = Loc.T(pinch ? "Double pinch" : "Double-tap");
        TripleTapLbl.Text = Loc.T(pinch ? "Triple pinch" : "Triple-tap");
        SlideLbl.Text     = Loc.T("Slide");
        TouchHoldLbl.Text = Loc.T(pinch ? "Squeeze & hold" : "Touch & hold");
        CallDoubleLbl.Text = Loc.T(pinch ? "Single pinch" : "Double-tap");
        CallHoldLbl.Text   = Loc.T(pinch ? "Double pinch" : "Long touch & hold");
        CallTripleLbl.Text = Loc.T("Triple pinch");
        CallTripleRow.Visibility = pinch ? Visibility.Visible : Visibility.Collapsed;

        _suppressGestureEvents = true;
        SlideCombo.ItemsSource = pinch ? PinchSlideActions : SlideActions;
        TouchHoldCombo.ItemsSource = pinch ? PinchHoldActions : TouchHoldActions;
        _suppressGestureEvents = false;
        UpdateGestureCombos();
    }

    private void RefreshGestureCombos()
    {
        _suppressGestureEvents = true;
        try
        {
            foreach (var cb in new[] { SingleTapCombo, DoubleTapCombo, TripleTapCombo, SlideCombo, TouchHoldCombo, CallDoubleTapCombo, CallTouchHoldCombo, CallTripleCombo })
            {
                var src = cb.ItemsSource;
                var sel = cb.SelectedItem;
                cb.ItemsSource = null;
                cb.ItemsSource = src;
                cb.SelectedItem = sel;
            }
        }
        finally { _suppressGestureEvents = false; }
    }

    private void OnGestureLeftTab(object sender, RoutedEventArgs e)
    {
        _selectedGestureSide = 1; GestureLeftBtn.Tag = "sel"; GestureRightBtn.Tag = null; UpdateGestureCombos();
    }

    private void OnGestureRightTab(object sender, RoutedEventArgs e)
    {
        _selectedGestureSide = 2; GestureRightBtn.Tag = "sel"; GestureLeftBtn.Tag = null; UpdateGestureCombos();
    }

    private byte GetAction(byte side, byte cat, byte gid, byte defaultAct)
    {
        if (_gestureMap.TryGetValue((side, cat, gid), out var act)) return act;
        if (cat == 6 && _gestureMap.TryGetValue((4, cat, gid), out var both)) return both;
        return defaultAct;
    }

    private static void SelectComboAction(ComboBox cb, GestureActionItem[] items, byte actionId)
    {
        for (int i = 0; i < items.Length; i++)
            if (items[i].ActionId == actionId) { cb.SelectedIndex = i; return; }
        if (items.Length > 0 && cb.SelectedIndex < 0) cb.SelectedIndex = 0;
    }

    private void UpdateGestureCombos()
    {
        _suppressGestureEvents = true;
        try
        {
            bool pinch = _profile.SupportsPinch;
            SelectComboAction(SingleTapCombo, SingleTapActions, GetAction(_selectedGestureSide, 1, 1, 0x01));
            SelectComboAction(DoubleTapCombo, DoubleTapActions, GetAction(_selectedGestureSide, 1, 2, 0x06));
            SelectComboAction(TripleTapCombo, TripleTapActions, GetAction(_selectedGestureSide, 1, 3, _selectedGestureSide == 1 ? (byte)0x03 : (byte)0x05));
            if (pinch)
            {
                SelectComboAction(SlideCombo, PinchSlideActions, GetAction(_selectedGestureSide, 1, 5, 0x07));
                SelectComboAction(TouchHoldCombo, PinchHoldActions, GetAction(_selectedGestureSide, 1, 4, 0x08));
                SelectComboAction(CallDoubleTapCombo, CallDoubleTapActions, GetAction(_selectedGestureSide, 6, 1, 0x1D));
                SelectComboAction(CallTouchHoldCombo, CallTouchHoldActions, GetAction(_selectedGestureSide, 6, 2, 0x1C));
                SelectComboAction(CallTripleCombo, CallMuteActions, GetAction(_selectedGestureSide, 6, 3, 0x19));
            }
            else
            {
                SelectComboAction(SlideCombo, SlideActions, GetAction(_selectedGestureSide, 1, 4, 0x08));
                SelectComboAction(TouchHoldCombo, TouchHoldActions, GetAction(_selectedGestureSide, 1, 5, 0x07));
                SelectComboAction(CallDoubleTapCombo, CallDoubleTapActions, GetAction(_selectedGestureSide, 6, 2, 0x1D));
                SelectComboAction(CallTouchHoldCombo, CallTouchHoldActions, GetAction(_selectedGestureSide, 6, 6, 0x1C));
            }
        }
        finally { _suppressGestureEvents = false; }
    }

    private void ApplyGestures(byte[] d)
    {
        var entries = BudsConnection.DecodeGestures(d);
        if (entries.Count == 0) return;
        foreach (var e in entries) _gestureMap[(e.Side, e.Category, e.GestureId)] = e.ActionId;
        UpdateGestureCombos();
    }

    private void OnGestureComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressGestureEvents || !_ready || _buds == null) return;
        if (sender is not ComboBox cb || cb.SelectedItem is not GestureActionItem item) return;

        bool pinch = _profile.SupportsPinch;
        byte cat = 1, gid = 1;
        string name = "Gesture";

        if (cb == SingleTapCombo)          { cat = 1; gid = 1; name = pinch ? "Single pinch" : "Single-tap"; }
        else if (cb == DoubleTapCombo)     { cat = 1; gid = 2; name = pinch ? "Double pinch" : "Double-tap"; }
        else if (cb == TripleTapCombo)     { cat = 1; gid = 3; name = pinch ? "Triple pinch" : "Triple-tap"; }
        else if (cb == SlideCombo)         { cat = 1; gid = pinch ? (byte)5 : (byte)4; name = "Slide"; }
        else if (cb == TouchHoldCombo)     { cat = 1; gid = pinch ? (byte)4 : (byte)5; name = pinch ? "Squeeze & hold" : "Touch & hold"; }
        else if (cb == CallDoubleTapCombo) { cat = 6; gid = pinch ? (byte)1 : (byte)2; name = pinch ? "Call Single pinch" : "Call Double-tap"; }
        else if (cb == CallTouchHoldCombo) { cat = 6; gid = pinch ? (byte)2 : (byte)6; name = pinch ? "Call Double pinch" : "Call Long touch"; }
        else if (cb == CallTripleCombo)    { cat = 6; gid = 3; name = "Call Triple pinch"; }

        byte side = (pinch && cat == 6) ? (byte)4 : _selectedGestureSide;
        _gestureMap[(side, cat, gid)] = item.ActionId;
        string sideName = _selectedGestureSide == 1 ? "Left" : "Right";
        var pkt = pinch
            ? BudsConnection.SetKeyFunction(_selectedGestureSide, cat, gid, item.ActionId)
            : BudsConnection.SetGesture(_selectedGestureSide, cat, gid, item.ActionId);
        Do(pkt, $"{sideName} {name} -> {item.Label}");
    }

    // ── BlueCaster Hi-Res Codec & Stream Control ────────────────────
    private record BcChoice(string Key, string Label, bool Localize = false)
    {
        public override string ToString() => Localize ? Loc.T(Label) : Label;
    }
    private record BcIntChoice(int Value, string Label, bool Localize = false)
    {
        public override string ToString() => Localize ? Loc.T(Label) : Label;
    }

    private static readonly BcIntChoice[] BcSampleRates =
    {
        new(0,      "Auto", true),
        new(44100,  "44.1 kHz"),
        new(48000,  "48 kHz"),
        new(96000,  "96 kHz"),
        new(192000, "192 kHz"),
    };

    private static readonly BcIntChoice[] BcBitDepths =
    {
        new(0,  "Auto", true),
        new(16, "16-bit"),
        new(24, "24-bit"),
    };

    private static readonly BcChoice[] BcMicModes =
    {
        new("off",  "Off",  true),
        new("auto", "Auto", true),
        new("on",   "On",   true),
    };

    private void InitBlueCasterCombos()
    {
        if (BcCodecCombo == null) return;
        _bcSuppressEvents = true;
        try
        {
            var prevCodec = (BcCodecCombo.SelectedItem as BcChoice)?.Key;
            var prevQual  = (BcQualityCombo.SelectedItem as BcChoice)?.Key;
            var prevRate  = (BcSampleRateCombo.SelectedItem as BcIntChoice)?.Value;
            var prevDepth = (BcBitDepthCombo.SelectedItem as BcIntChoice)?.Value;
            var prevMic   = (BcMicCombo.SelectedItem as BcChoice)?.Key;

            string? mac = _bcProfile?.DeviceAddress ?? SelectedMac();
            var avail = _blueCaster.IsConnected
                ? _blueCaster.GetAvailableCodecOptions(mac, prevCodec)
                : BlueCasterClient.KnownCodecs.Where(c => c.Key is not ("lc3" or "lc3_ll")).ToArray();

            BcCodecCombo.ItemsSource = avail
                .Select(c => new BcChoice(c.Key, c.Label, c.Key == "auto")).ToArray();
            BcMicCombo.ItemsSource = BcMicModes;

            string selCodec = prevCodec ?? "auto";
            SelectBcChoice(BcCodecCombo, selCodec);
            PopulateBcCodecDependentCombos(mac, selCodec, prevQual ?? "hq", prevRate ?? 0, prevDepth ?? 0);
            SelectBcChoice(BcMicCombo, prevMic ?? "off");
        }
        finally { _bcSuppressEvents = false; }
    }

    private void PopulateBcCodecDependentCombos(string? mac, string codec, string? preferQuality, int preferRate, int preferDepth)
    {
        var opts = BlueCasterClient.QualitiesForCodec(codec)
            .Select(q => new BcChoice(q.Key, q.Label)).ToArray();
        BcQualityCombo.ItemsSource = opts;
        SelectBcChoice(BcQualityCombo, preferQuality ?? "hq");

        var cap = _blueCaster.IsConnected ? _blueCaster.GetCodecCap(mac, codec) : null;
        if (cap != null && cap.SampleRates.Count > 0)
        {
            var rates = new List<BcIntChoice> { new(0, "Auto", true) };
            foreach (int sr in cap.SampleRates.OrderBy(r => r))
                rates.Add(new(sr, sr % 1000 == 0 ? $"{sr / 1000} kHz" : $"{sr / 1000.0:0.#} kHz"));
            BcSampleRateCombo.ItemsSource = rates.ToArray();
        }
        else
        {
            BcSampleRateCombo.ItemsSource = BcSampleRates;
        }
        SelectBcIntChoice(BcSampleRateCombo, preferRate);

        if (cap != null && cap.BitDepths.Count > 0)
        {
            var depths = new List<BcIntChoice> { new(0, "Auto", true) };
            foreach (int bd in cap.BitDepths.OrderBy(d => d))
                depths.Add(new(bd, $"{bd}-bit"));
            BcBitDepthCombo.ItemsSource = depths.ToArray();
            BcBitDepthCombo.IsEnabled = true;
        }
        else if (cap != null)
        {
            BcBitDepthCombo.ItemsSource = new[] { new BcIntChoice(0, "Auto", true) };
            BcBitDepthCombo.IsEnabled = false;
        }
        else
        {
            BcBitDepthCombo.ItemsSource = BcBitDepths;
            BcBitDepthCombo.IsEnabled = true;
        }
        SelectBcIntChoice(BcBitDepthCombo, preferDepth);

        if (BcLowLatencyRow != null)
        {
            bool showLl = codec.Equals("lhdcv5", StringComparison.OrdinalIgnoreCase)
                && (cap == null || cap.Lhdcv5LowLatency);
            BcLowLatencyRow.Visibility = showLl ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static void SelectBcChoice(ComboBox cb, string key)
    {
        if (cb.ItemsSource is IEnumerable<BcChoice> items)
        {
            int idx = 0;
            foreach (var it in items)
            {
                if (it.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) { cb.SelectedIndex = idx; return; }
                idx++;
            }
        }
        if (cb.Items.Count > 0 && cb.SelectedIndex < 0) cb.SelectedIndex = 0;
    }

    private static void SelectBcIntChoice(ComboBox cb, int value)
    {
        if (cb.ItemsSource is IEnumerable<BcIntChoice> items)
        {
            int idx = 0;
            foreach (var it in items)
            {
                if (it.Value == value) { cb.SelectedIndex = idx; return; }
                idx++;
            }
        }
        if (cb.Items.Count > 0 && cb.SelectedIndex < 0) cb.SelectedIndex = 0;
    }

    private void OnBlueCasterStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            RefreshBlueCasterUi();
            UpdateModelMetaText();
            UpdateTrayBlueCasterMenu();
            // When BlueCaster finishes bringing up Classic A2DP ("streaming"), auto-open RFCOMM for earbud settings!
            if (!_ready && !_connecting)
            {
                var streamMac = _blueCaster.StreamingDeviceAddress();
                if (!string.IsNullOrWhiteSpace(streamMac))
                {
                    var curMac = SelectedMac();
                    if (curMac == null || BlueCasterClient.NormalizeMac(curMac) != BlueCasterClient.NormalizeMac(streamMac))
                        LoadDevices();
                    var targetMac = SelectedMac();
                    if (targetMac != null && _blueCaster.IsStreamingDevice(targetMac))
                    {
                        var snapMac = targetMac;
                        // Give BlueCaster ~700ms to finish its own initial OPPO Hi-Res probe before we open RFCOMM
                        _ = Task.Delay(700).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                        {
                            if (!_ready && !_connecting && _blueCaster.IsStreamingDevice(snapMac))
                                _ = ConnectAsync(snapMac);
                        }));
                    }
                }
            }
        });
    }

    private void OnBlueCasterLinkUpdated()
    {
        var now = DateTime.UtcNow;
        if ((now - _bcLinkLastUi).TotalMilliseconds < 350) return;
        _bcLinkLastUi = now;
        Dispatcher.BeginInvoke(() =>
        {
            UpdateBcLinkBadge();
            RefreshBcLiveStatusLine();
        });
    }

    private void OnBlueCasterDisconnected()
    {
        Dispatcher.BeginInvoke(() =>
        {
            _bcProfile = null;
            _bcVolHeldPercent = null;
            RefreshBlueCasterUi();
            UpdateModelMetaText();
            UpdateTrayBlueCasterMenu();
        });
    }

    private void UpdateBcRfcommHint()
    {
        if (BcRfcommHintText == null) return;
        if (!_blueCaster.IsConnected)
        {
            BcRfcommHintText.Visibility = Visibility.Collapsed;
            return;
        }
        if (!_blueCaster.SupportsRfcomm)
        {
            BcRfcommHintText.Text = Loc.T("BlueCaster RFCOMM not supported — update BlueCaster to 2.0.2-beta.10+");
            BcRfcommHintText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xC2, 0x4A));
            BcRfcommHintText.Visibility = Visibility.Visible;
            return;
        }
        if (_blueCaster.IsOwningAdapter && (_blueCaster.IsStreamingLeAudio() || _bcProfile?.LeAudio == true))
        {
            BcRfcommHintText.Text = Loc.T("BlueCaster LE Audio active — switch profile to Classic A2DP for earbud controls");
            BcRfcommHintText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xC2, 0x4A));
            BcRfcommHintText.Visibility = Visibility.Visible;
            return;
        }
        // Keep main card clean when everything works or is simply ready to connect
        BcRfcommHintText.Visibility = Visibility.Collapsed;
    }

    private void UpdateBcLinkBadge()
    {
        if (BcLinkBadge == null || BcLinkBarsText == null || BcLinkLabelText == null) return;
        var st = _blueCaster.IsConnected ? _blueCaster.Snapshot.Stream : null;
        var q = _blueCaster.LatestLinkQuality;
        if (st == null || st.State != "streaming" || q == null)
        {
            BcLinkBadge.Visibility = Visibility.Collapsed;
            return;
        }

        string bars = q.Level switch
        {
            >= 4 => "▂▄▆█",
            3    => "▂▄▆",
            2    => "▂▄",
            _    => "▂"
        };
        string label = q.Status switch
        {
            "good"    => Loc.T("Good"),
            "fair"    => Loc.T("Fair"),
            "pc_busy" => Loc.T("PC busy"),
            _         => Loc.T("Poor"),
        };
        var brush = q.Status switch
        {
            "good"            => ChargeGreen,
            "fair" or "pc_busy" => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xC2, 0x4A)),
            _                 => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE0, 0x52, 0x52)),
        };

        BcLinkBarsText.Text = bars;
        BcLinkBarsText.Foreground = brush;
        BcLinkLabelText.Text = label;
        BcLinkLabelText.Foreground = brush;
        BcLinkBadge.ToolTip = q.Rssi.HasValue
            ? $"{q.LiveKbps} kbps · RSSI {q.Rssi} dBm · Queue {q.QueueMs} ms"
            : $"{q.LiveKbps} kbps · Queue {q.QueueMs} ms";
        BcLinkBadge.Visibility = Visibility.Visible;
    }

    private void RefreshBcLiveStatusLine()
    {
        if (BcStatusText == null || !_blueCaster.IsConnected) return;
        var snap = _blueCaster.Snapshot;
        var st = snap.Stream;
        if (st.State == "streaming" && st.Info != null)
        {
            var info = st.Info;
            var tags = new List<string> { BlueCasterClient.FormatCodecDisplay(info.Codec) };
            if (info.SampleRate > 0)
                tags.Add(info.SampleRate % 1000 == 0 ? $"{info.SampleRate / 1000} kHz" : $"{info.SampleRate / 1000.0:0.#} kHz");
            if (info.Bits > 0) tags.Add($"{info.Bits}-bit");
            int liveKbps = _blueCaster.LatestLinkQuality?.LiveKbps ?? 0;
            int shownKbps = st.SlowLink ?? (liveKbps > 0 ? liveKbps : info.BitrateKbps);
            if (shownKbps > 0) tags.Add($"{shownKbps} kbps");
            if (info.Abr) tags.Add("ABR");
            if (info.LowLatency) tags.Add("LL");
            BcStatusText.Text = "● " + string.Join(" · ", tags);
            BcStatusText.Foreground = ChargeGreen;
        }
        else if (st.State is "connecting" or "reconnecting")
        {
            BcStatusText.Text = "◐ " + Loc.T("Connecting audio…");
            BcStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xC2, 0x4A));
        }
        else
        {
            string adapter = snap.AdapterStatus is "ready" or "running"
                ? (snap.ActiveAdapterName ?? Loc.T("Adapter ready"))
                : Loc.T("Ready to connect");
            BcStatusText.Text = $"○ {Loc.T("Idle")} · {adapter}";
            BcStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xB0));
        }
    }

    private void RefreshBcVolumeUi()
    {
        if (BcVolumeSlider == null || BcVolumeText == null || BcMuteBtn == null) return;
        var st = _blueCaster.IsConnected ? _blueCaster.Snapshot.Stream : null;
        bool active = st != null && st.State == "streaming" && st.Volume.HasValue;
        BcVolumeSlider.IsEnabled = active;
        BcMuteBtn.IsEnabled = active;
        if (!active)
        {
            BcVolumeText.Text = "—";
            BcMuteBtn.Content = "🔊";
            return;
        }
        if (_bcVolHeldPercent.HasValue) return;
        int pct = BlueCasterClient.VolumeToPercent(st!.Volume!.Value);
        if (pct > 0) _bcLastNonZeroVol = pct;
        _bcVolSuppress = true;
        try
        {
            BcVolumeSlider.Value = pct;
            BcVolumeText.Text = $"{pct}%";
            BcMuteBtn.Content = pct == 0 ? "🔇" : "🔊";
        }
        finally { _bcVolSuppress = false; }
    }

    private void RefreshBcMicQuickButton()
    {
        if (BcMicQuickBtn == null) return;
        var prof = _bcProfile;
        if (prof == null || !_blueCaster.IsConnected)
        {
            BcMicQuickBtn.Visibility = Visibility.Collapsed;
            return;
        }
        BcMicQuickBtn.Visibility = Visibility.Visible;
        var st = _blueCaster.Snapshot.Stream;
        bool liveCall = st.State == "streaming" && !string.IsNullOrEmpty(st.VoiceCodec);
        if (!prof.HasMicOutput)
        {
            BcMicQuickBtn.Content = "🎙 " + Loc.T("Mic: Off");
            BcMicQuickBtn.Tag = null;
            BcMicQuickBtn.Opacity = 0.65;
            BcMicQuickBtn.ToolTip = Loc.T("Set up headset mic output in BlueCaster (↗)");
            return;
        }
        BcMicQuickBtn.Opacity = 1.0;
        BcMicQuickBtn.ToolTip = Loc.T("Headset mic");
        if (liveCall)
        {
            BcMicQuickBtn.Content = $"🔴 {Loc.T("Mic")}";
            BcMicQuickBtn.Tag = "sel";
        }
        else if (prof.MicMuted || prof.HeadsetMic == "off")
        {
            BcMicQuickBtn.Content = "🔇 " + Loc.T("Mic: Off");
            BcMicQuickBtn.Tag = null;
        }
        else
        {
            BcMicQuickBtn.Content = "🎙 " + Loc.T(prof.HeadsetMic == "on" ? "Mic: On" : "Mic: Auto");
            BcMicQuickBtn.Tag = "sub";
        }
    }

    private void RefreshBlueCasterUi()
    {
        if (BlueCasterCard == null || BcStatusText == null) return;

        if (!_blueCaster.IsConnected)
        {
            UpdateBcRfcommHint();
            UpdateBcLinkBadge();
            BcVersionText.Text = "";
            bool installed = BlueCasterClient.IsInstalled;
            BcStatusText.Text = Loc.T(installed
                ? "BlueCaster ready to start in background"
                : "BlueCaster not running — Windows uses AAC/SBC");
            BcStatusText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xB0));
            BcOfflinePanel.Visibility = Visibility.Visible;
            if (BcOfflineInstalledRow != null) BcOfflineInstalledRow.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            if (BcGitHubBtn != null) BcGitHubBtn.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
            BcNoProfilePanel.Visibility = Visibility.Collapsed;
            BcControlsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var snap = _blueCaster.Snapshot;
        var ver = string.IsNullOrWhiteSpace(_blueCaster.ServerVersion) ? "IPC v1" : _blueCaster.ServerVersion.Replace("bluecaster-core/", "v");
        if (_buds?.IsUsingBlueCaster == true && _ready)
        {
            BcVersionText.Text = ver + " · RFCOMM ✓";
            BcVersionText.Foreground = ChargeGreen;
        }
        else
        {
            BcVersionText.Text = _blueCaster.SupportsRfcomm ? ver + " · RFCOMM" : ver;
            BcVersionText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6E, 0x8C, 0xF7));
        }
        BcOfflinePanel.Visibility = Visibility.Collapsed;

        var mac = SelectedMac();
        _bcProfile = _blueCaster.FindProfileForDevice(mac);
        UpdateBcRfcommHint();
        RefreshBcLiveStatusLine();
        UpdateBcLinkBadge();

        if (_bcProfile == null)
        {
            BcNoProfilePanel.Visibility = Visibility.Visible;
            BcControlsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        BcNoProfilePanel.Visibility = Visibility.Collapsed;
        BcControlsPanel.Visibility = Visibility.Visible;

        var st = snap.Stream;
        bool streaming = st.State == "streaming";
        bool busyStream = st.State is "connecting" or "reconnecting";
        BcStreamBtn.Content = Loc.T(streaming ? "Disconnect audio" : (busyStream ? "Connecting audio…" : "Connect audio"));
        BcStreamBtn.Tag = (streaming || busyStream) ? null : "sel";

        if (BcResyncBtn != null)
            BcResyncBtn.Visibility = (streaming && _blueCaster.SupportsStreamResync) ? Visibility.Visible : Visibility.Collapsed;

        if (BcMediaEqRow != null)
            BcMediaEqRow.Visibility = _blueCaster.SupportsToolControls ? Visibility.Visible : Visibility.Collapsed;

        bool alreadyStreamingLhdc = streaming && string.Equals(st.Info?.Codec, "lhdcv5", StringComparison.OrdinalIgnoreCase);
        BcUnlockHiResBtn.Visibility = (_profile.SupportsHiResAudio && !alreadyStreamingLhdc) ? Visibility.Visible : Visibility.Collapsed;
        BcUnlockHiResBtn.IsEnabled = _ready;

        if (BcAdvToggleText != null)
            BcAdvToggleText.Text = Loc.T(_bcAdvExpanded ? "▾ Advanced codec settings" : "▸ Advanced codec settings");
        if (BcAdvancedPanel != null)
            BcAdvancedPanel.Visibility = _bcAdvExpanded ? Visibility.Visible : Visibility.Collapsed;

        RefreshBcVolumeUi();
        RefreshBcMicQuickButton();

        // Don't overwrite dropdowns while the user is actively picking or applying an option
        if (_bcApplying || BcCodecCombo.IsDropDownOpen || BcQualityCombo.IsDropDownOpen
            || BcSampleRateCombo.IsDropDownOpen || BcBitDepthCombo.IsDropDownOpen || BcMicCombo.IsDropDownOpen)
            return;

        _bcSuppressEvents = true;
        try
        {
            string effectiveCodec = snap.AutoCodec ? "auto" : _bcProfile.Codec;
            string devMac = _bcProfile.DeviceAddress;
            var avail = _blueCaster.GetAvailableCodecOptions(devMac, effectiveCodec);
            var existingKeys = (BcCodecCombo.ItemsSource as IEnumerable<BcChoice>)?.Select(x => x.Key).ToArray() ?? Array.Empty<string>();
            if (!existingKeys.SequenceEqual(avail.Select(x => x.Key), StringComparer.OrdinalIgnoreCase))
            {
                BcCodecCombo.ItemsSource = avail
                    .Select(c => new BcChoice(c.Key, c.Label, c.Key == "auto")).ToArray();
            }
            SelectBcChoice(BcCodecCombo, effectiveCodec);
            PopulateBcCodecDependentCombos(devMac, effectiveCodec, _bcProfile.Quality, _bcProfile.SampleRate, _bcProfile.BitDepth);
            BcAbrToggle.IsChecked = _bcProfile.Abr;
            BcLowLatencyToggle.IsChecked = _bcProfile.Lhdcv5LowLatency;
            if (BcMediaEqToggle != null) BcMediaEqToggle.IsChecked = _bcProfile.MediaEqEnabled;
            SelectBcChoice(BcMicCombo, _bcProfile.HeadsetMic);
        }
        finally { _bcSuppressEvents = false; }
        UpdateBudsCodecInfoText();
    }

    private async void OnBcStartBackgroundClick(object sender, RoutedEventArgs e)
    {
        if (BcStartBgBtn != null) BcStartBgBtn.IsEnabled = false;
        SetStatus("Starting BlueCaster in background…");
        bool ok = await _blueCaster.EnsureConnectedAsync(autoStartCore: true, timeoutMs: 6500);
        if (BcStartBgBtn != null) BcStartBgBtn.IsEnabled = true;
        if (ok)
        {
            SetStatus("BlueCaster connected ✓");
            LoadDevices();
            RefreshBlueCasterUi();
            UpdateTrayBlueCasterMenu();
            var mac = SelectedMac();
            if (mac != null && _blueCaster.IsStreamingDevice(mac) && !_ready && !_connecting)
                await ConnectAsync(mac);
        }
        else
        {
            SetStatus("BlueCaster not found — launch BlueCaster first");
            RefreshBlueCasterUi();
        }
    }

    private async void OnBcAutoCreateAndStreamClick(object sender, RoutedEventArgs e)
    {
        if (!_blueCaster.IsConnected) return;
        var mac = SelectedMac();
        if (mac == null) { SetStatus("Pick a device or type a MAC first"); return; }
        string? devName = (DeviceCombo.SelectedItem as DeviceItem)?.Name ?? DeviceCombo.Text;
        if (BcAutoSetupBtn != null) BcAutoSetupBtn.IsEnabled = false;
        SetStatus("Connecting audio (BlueCaster)…");
        var (prof, err) = await _blueCaster.EnsureProfileForDeviceAsync(mac, devName);
        if (prof != null)
        {
            var (_, startErr) = await _blueCaster.StartStreamAsync(prof.Name);
            err = startErr;
        }
        if (BcAutoSetupBtn != null) BcAutoSetupBtn.IsEnabled = true;
        SetStatus(err == null ? "BlueCaster stream started ✓" : $"BlueCaster failed: {err}");
        RefreshBlueCasterUi();
        UpdateTrayBlueCasterMenu();
    }

    private async void OnBcLaunchClick(object sender, RoutedEventArgs e)
    {
        if (BlueCasterClient.TryLaunchBlueCaster())
        {
            SetStatus("Launching BlueCaster…");
            await Task.Delay(2500);
            if (!_blueCaster.IsConnected)
            {
                bool ok = await Task.Run(() => _blueCaster.TryConnect(3000));
                if (ok) { LoadDevices(); RefreshBlueCasterUi(); UpdateTrayBlueCasterMenu(); SetStatus("BlueCaster connected ✓"); }
            }
        }
        else
        {
            OpenUrl(BlueCasterClient.RepoUrl);
            SetStatus("BlueCaster not installed — opened GitHub page");
        }
    }

    private void OnBcOpenGitHubClick(object sender, RoutedEventArgs e) => OpenUrl(BlueCasterClient.RepoUrl);

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private async void OnBcCodecChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_bcSuppressEvents || _bcApplying || !_blueCaster.IsConnected || _bcProfile == null) return;
        string codec = (BcCodecCombo.SelectedItem as BcChoice)?.Key ?? "auto";
        string curEffective = _blueCaster.Snapshot.AutoCodec ? "auto" : _bcProfile.Codec;
        if (string.Equals(codec, curEffective, StringComparison.OrdinalIgnoreCase)) return;

        // Restore remembered per-codec tuning values (just like BlueCaster's own Home codec picker)
        var (q, sr, bd, abr, ll) = BlueCasterClient.ReadCodecSettings(_bcProfile, codec);
        _bcSuppressEvents = true;
        try
        {
            PopulateBcCodecDependentCombos(_bcProfile.DeviceAddress, codec, q, sr, bd);
            BcAbrToggle.IsChecked = abr;
            BcLowLatencyToggle.IsChecked = ll;
        }
        finally { _bcSuppressEvents = false; }

        await ApplyCurrentBcCodecAsync(codec, q, sr, bd, abr, ll);
    }

    private async void OnBcTuningChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_bcSuppressEvents || _bcApplying || !_blueCaster.IsConnected || _bcProfile == null) return;
        await ApplyCurrentBcTuningFromUiAsync();
    }

    private async void OnBcTuningToggleClick(object sender, RoutedEventArgs e)
    {
        if (_bcSuppressEvents || _bcApplying || !_blueCaster.IsConnected || _bcProfile == null) return;
        await ApplyCurrentBcTuningFromUiAsync();
    }

    private Task ApplyCurrentBcTuningFromUiAsync()
    {
        string codec = (BcCodecCombo.SelectedItem as BcChoice)?.Key ?? "auto";
        string quality = (BcQualityCombo.SelectedItem as BcChoice)?.Key ?? "hq";
        int sampleRate = (BcSampleRateCombo.SelectedItem as BcIntChoice)?.Value ?? 0;
        int bitDepth = (BcBitDepthCombo.SelectedItem as BcIntChoice)?.Value ?? 0;
        bool abr = BcAbrToggle.IsChecked == true;
        bool ll = BcLowLatencyToggle.IsChecked == true;
        return ApplyCurrentBcCodecAsync(codec, quality, sampleRate, bitDepth, abr, ll);
    }

    private async Task ApplyCurrentBcCodecAsync(string codec, string quality, int sampleRate, int bitDepth, bool abr, bool ll)
    {
        if (!_blueCaster.IsConnected || _bcProfile == null || _bcApplying) return;
        _bcApplying = true;
        BcCodecCombo.IsEnabled = false;
        SetStatus($"Applying {BlueCasterClient.FormatCodecDisplay(codec)}…");
        var prof = _bcProfile;
        string? err;
        try
        {
            if (codec is "lc3" or "lc3_ll"
                && _blueCaster.FindLeProfileForDevice(prof.DeviceAddress) is BlueCasterClient.BcProfileSummary leProf)
            {
                var (_, startErr) = await _blueCaster.StartStreamAsync(leProf.Name);
                err = startErr;
            }
            else
            {
                err = await _blueCaster.ApplyCodecSettingsAsync(
                    prof, codec, quality, sampleRate, bitDepth, abr, ll, startIfIdle: false);
            }
        }
        finally
        {
            _bcApplying = false;
            BcCodecCombo.IsEnabled = true;
        }
        SetStatus(err == null
            ? $"BlueCaster: {BlueCasterClient.FormatCodecDisplay(codec)} ✓"
            : $"BlueCaster failed: {err}");
        RefreshBlueCasterUi();
        UpdateTrayBlueCasterMenu();
    }

    private async void OnBcStreamToggleClick(object sender, RoutedEventArgs e)
    {
        if (!_blueCaster.IsConnected || _bcProfile == null) return;
        BcStreamBtn.IsEnabled = false;
        bool streaming = _blueCaster.Snapshot.Stream.State is "streaming" or "connecting" or "reconnecting";
        var (_, err) = streaming
            ? await _blueCaster.StopStreamAsync()
            : await _blueCaster.StartStreamAsync(_bcProfile.Name);
        BcStreamBtn.IsEnabled = true;
        SetStatus(err == null
            ? (streaming ? "BlueCaster stream stopped ✓" : "BlueCaster stream started ✓")
            : $"BlueCaster failed: {err}");
        RefreshBlueCasterUi();
        UpdateTrayBlueCasterMenu();
    }

    private async void OnBcResyncClick(object sender, RoutedEventArgs e)
    {
        if (!_blueCaster.IsConnected || !_blueCaster.SupportsStreamResync) return;
        BcResyncBtn.IsEnabled = false;
        var (_, err) = await _blueCaster.ResyncStreamAsync();
        BcResyncBtn.IsEnabled = true;
        SetStatus(err == null ? "Audio resynced ✓" : $"BlueCaster failed: {err}");
    }

    private async void OnBcMicQuickClick(object sender, RoutedEventArgs e)
    {
        if (!_blueCaster.IsConnected || _bcProfile == null) return;
        var prof = _bcProfile;
        if (!prof.HasMicOutput)
        {
            SetStatus("Set up headset mic output in BlueCaster (↗)");
            return;
        }
        BcMicQuickBtn.IsEnabled = false;
        string? err;
        if (prof.MicMuted || prof.HeadsetMic == "off")
        {
            if (prof.HeadsetMic == "off")
                (_, err) = await _blueCaster.SetHeadsetMicAsync(prof.Name, "auto");
            else if (_blueCaster.SupportsToolControls)
                (_, err) = await _blueCaster.SetMicMutedAsync(prof.Name, false);
            else
                (_, err) = await _blueCaster.SetHeadsetMicAsync(prof.Name, "auto");
        }
        else
        {
            if (_blueCaster.SupportsToolControls)
                (_, err) = await _blueCaster.SetMicMutedAsync(prof.Name, true);
            else
                (_, err) = await _blueCaster.SetHeadsetMicAsync(prof.Name, "off");
        }
        BcMicQuickBtn.IsEnabled = true;
        if (err != null) SetStatus($"BlueCaster mic failed: {err}");
        RefreshBcMicQuickButton();
    }

    private async void OnBcMicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_bcSuppressEvents || !_blueCaster.IsConnected || _bcProfile == null) return;
        string mode = (BcMicCombo.SelectedItem as BcChoice)?.Key ?? "off";
        var (_, err) = await _blueCaster.SetHeadsetMicAsync(_bcProfile.Name, mode);
        if (err != null) SetStatus($"BlueCaster mic failed: {err}");
    }

    private async void OnBcMediaEqToggle(object sender, RoutedEventArgs e)
    {
        if (_bcSuppressEvents || !_blueCaster.IsConnected || _bcProfile == null) return;
        bool on = BcMediaEqToggle.IsChecked == true;
        var (_, err) = await _blueCaster.SetMediaEqAsync(_bcProfile.Name, on);
        if (err != null) SetStatus($"BlueCaster failed: {err}");
    }

    private void OnBcAdvToggleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _bcAdvExpanded = !_bcAdvExpanded;
        if (BcAdvToggleText != null)
            BcAdvToggleText.Text = Loc.T(_bcAdvExpanded ? "▾ Advanced codec settings" : "▸ Advanced codec settings");
        if (BcAdvancedPanel != null)
            BcAdvancedPanel.Visibility = _bcAdvExpanded ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void OnBcVolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_bcVolSuppress || !_blueCaster.IsConnected) return;
        int pct = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        if (BcVolumeText != null) BcVolumeText.Text = $"{pct}%";
        if (BcMuteBtn != null) BcMuteBtn.Content = pct == 0 ? "🔇" : "🔊";
        if (pct > 0) _bcLastNonZeroVol = pct;
        _bcVolHeldPercent = pct;
        SendBcVolumeThrottled(pct, force: false);
    }

    private void OnBcVolumeSliderReleased(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_blueCaster.IsConnected || BcVolumeSlider == null) return;
        int pct = Math.Clamp((int)Math.Round(BcVolumeSlider.Value), 0, 100);
        SendBcVolumeThrottled(pct, force: true);
        ScheduleBcVolumeHoldRelease();
    }

    private void OnBcMuteClick(object sender, RoutedEventArgs e)
    {
        if (!_blueCaster.IsConnected || BcVolumeSlider == null) return;
        int cur = Math.Clamp((int)Math.Round(BcVolumeSlider.Value), 0, 100);
        int target = cur == 0 ? Math.Clamp(_bcLastNonZeroVol, 10, 100) : 0;
        if (cur > 0) _bcLastNonZeroVol = cur;
        _bcVolHeldPercent = target;
        _bcVolSuppress = true;
        try
        {
            BcVolumeSlider.Value = target;
            BcVolumeText.Text = $"{target}%";
            BcMuteBtn.Content = target == 0 ? "🔇" : "🔊";
        }
        finally { _bcVolSuppress = false; }
        SendBcVolumeThrottled(target, force: true);
        ScheduleBcVolumeHoldRelease();
    }

    private void SendBcVolumeThrottled(int pct, bool force)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _bcVolLastSent).TotalMilliseconds < 70) return;
        _bcVolLastSent = now;
        _ = _blueCaster.SetVolumeAsync(BlueCasterClient.PercentToVolume(pct));
    }

    private void ScheduleBcVolumeHoldRelease()
    {
        try { _bcVolReleaseCts?.Cancel(); _bcVolReleaseCts?.Dispose(); } catch { }
        var cts = new System.Threading.CancellationTokenSource();
        _bcVolReleaseCts = cts;
        _ = Task.Delay(600, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(_bcVolReleaseCts, cts))
                {
                    _bcVolHeldPercent = null;
                    RefreshBcVolumeUi();
                }
            });
        });
    }

    private void OnBcUnlockHiResClick(object sender, RoutedEventArgs e)
    {
        if (!_ready || _buds == null) { SetStatus("Not connected"); return; }
        // Disable Spatial Audio first if active (mutually exclusive with LHDC Hi-Res on Buds firmware)
        if (_spatialMode != 0)
        {
            _spatialMode = 0;
            HighlightSpatial();
            try
            {
                _buds.Send(_supportedCmds.Count == 0 || _supportedCmds.Contains(1058)
                    ? BudsConnection.SetSpatialAudio(0)
                    : BudsConnection.Switch(BudsConnection.FeatureId.SpatialSwitch, false));
            }
            catch { }
        }
        if (_supportedCmds.Count == 0 || _supportedCmds.Contains(1050))
        {
            try { _buds.Send(BudsConnection.SetHighAudioCodec(codecType: 8, hiRes: true, allCapability: 0)); } catch { }
        }
        if (_switchToggles.TryGetValue(BudsConnection.FeatureId.HiResAudio, out var hr))
        {
            _suppressEvents = true;
            hr.IsChecked = true;
            _switchState[BudsConnection.FeatureId.HiResAudio] = true;
            _suppressEvents = false;
        }
        Do(BudsConnection.Switch(BudsConnection.FeatureId.HiResAudio, true), "Unlock Hi-Res (LHDC 192 kHz)");
    }

    // ── Tap Sensitivity & Game Sound Effects ────────────────────────
    private record GameSoundChoice(byte Type, string Label) { public override string ToString() => Label; }

    private static string GameSoundLabel(byte t) => t switch
    {
        0 => Loc.T("Off"),
        1 => "Peacekeeper Elite",
        2 => "MOBA",
        3 => Loc.T("Shooting games"),
        4 => "RPG",
        _ => $"{Loc.T("Mode")} {t}"
    };

    private void RefreshGameSoundCombo()
    {
        if (GameSoundPanel == null || GameSoundCombo == null) return;
        if (!_ready || _gameSoundAvailable.Length == 0)
        {
            GameSoundPanel.Visibility = Visibility.Collapsed;
            return;
        }
        _suppressEvents = true;
        GameSoundCombo.ItemsSource = _gameSoundAvailable.Select(t => new GameSoundChoice(t, GameSoundLabel(t))).ToArray();
        int idx = Array.IndexOf(_gameSoundAvailable, _gameSoundSelected);
        GameSoundCombo.SelectedIndex = idx >= 0 ? idx : 0;
        GameSoundCombo.IsEnabled = _ready;
        GameSoundPanel.Visibility = Visibility.Visible;
        _suppressEvents = false;
    }

    private void OnGameSoundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || !_ready || GameSoundCombo.SelectedItem is not GameSoundChoice ch) return;
        _gameSoundSelected = ch.Type;
        Do(BudsConnection.SetGameSound(ch.Type), $"Game sound: {ch.Label}");
    }

    private void OnTapSensitivityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int lvl = Math.Clamp((int)Math.Round(e.NewValue), 1, 5);
        _tapSensitivity = lvl;
        if (TapSensitivityValue != null) TapSensitivityValue.Text = $"{lvl} / 5";
        if (_suppressEvents || !_ready) return;
        Do(BudsConnection.SetTapSensitivity(lvl), $"Tap sensitivity: {lvl}");
    }

    // ── Fit Test, Golden Sound Calibration & Personalized ANC ───────
    private void OnOpenFitTest(object sender, RoutedEventArgs e)
    {
        if (!_ready) { SetStatus("Not connected"); return; }
        _fitDialog = new FitTestDialog(
            onStart: () =>
            {
                _fitTestRunning = true;
                Do(BudsConnection.SetFitTest(true), "Running Fit Test");
                _ = Task.Delay(20000).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                {
                    if (_fitTestRunning)
                    {
                        _fitTestRunning = false;
                        _fitDialog?.SetError(Loc.T("Fit test timed out — ensure both earbuds are in ear"));
                    }
                }));
            },
            onStop: () =>
            {
                if (_fitTestRunning && _ready) try { _buds?.Send(BudsConnection.SetFitTest(false)); } catch { }
                _fitTestRunning = false;
            })
        { Owner = this };
        _fitDialog.ShowDialog();
        _fitDialog = null;
    }

    private void OnOpenPersonalAnc(object sender, RoutedEventArgs e)
    {
        if (!_ready) { SetStatus("Not connected"); return; }
        _personalAncDialog = new PersonalAncDialog(
            _personalAncStored,
            onRun: () =>
            {
                _personalAncRunning = true;
                Do(BudsConnection.SetPersonalAnc(1), "Personalized ANC test");
                _ = Task.Delay(25000).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                {
                    if (_personalAncRunning)
                    {
                        _personalAncRunning = false;
                        _personalAncDialog?.SetRunning(false, Loc.T("Personalized ANC timed out — ensure both earbuds are worn"));
                    }
                }));
            },
            onApplyStored: () =>
            {
                Do(BudsConnection.SetPersonalAnc(2), "Applied Personalized ANC");
                _personalAncDialog?.SetRunning(false, Loc.T("Stored Personalized ANC profile applied"));
            },
            onCancel: () =>
            {
                if (_personalAncRunning && _ready) try { _buds?.Send(BudsConnection.SetPersonalAnc(3)); } catch { }
                _personalAncRunning = false;
            })
        { Owner = this };
        _personalAncDialog.ShowDialog();
        _personalAncDialog = null;
    }

    private void OnOpenGoldenCalibration(object sender, RoutedEventArgs e)
    {
        if (!_ready) { SetStatus("Not connected"); return; }
        _goldenDialog = new GoldenSoundDialog(
            onStart: StartGoldenCalibration,
            onSlider: GoldenUpdateSlider,
            onNext: GoldenNextStep,
            onAbort: AbortGoldenCalibration,
            onApply: ApplyGoldenRecord,
            onDelete: rec =>
            {
                _goldenRecords.RemoveAll(r => r.Uid == rec.Uid);
                SaveGoldenRecords(_detectedProductId ?? _profile.Id, _goldenRecords);
                _goldenDialog?.UpdateRecords(_goldenRecords, _goldenActiveUid);
                RefreshGoldenRadar();
            })
        { Owner = this };
        _goldenDialog.UpdateRecords(_goldenRecords, _goldenActiveUid);
        RefreshGoldenRadar();
        _goldenDialog.SetStage("idle");
        _goldenDialog.ShowDialog();
        _goldenDialog = null;
    }

    private void RefreshGoldenRadar()
    {
        if (_goldenDialog == null) return;
        if (_goldenHearingFilter != null)
        {
            var (l, r) = BudsConnection.GoldenRadarRadii(_goldenHearingFilter, _goldenScanFilter);
            _goldenDialog.UpdateRadar(l, r, exactBiquad: true);
            return;
        }
        var rec = _goldenRecords.Find(r => r.Uid == _goldenActiveUid) ?? _goldenRecords.FirstOrDefault();
        if (rec != null)
        {
            var (l, r) = BudsConnection.GoldenRadarFallback(rec.Values);
            _goldenDialog.UpdateRadar(l, r, exactBiquad: false);
            return;
        }
        _goldenDialog.UpdateRadar(null, null, exactBiquad: false);
    }

    private void StartGoldenCalibration(string name)
    {
        if (!_ready || _buds == null) return;
        _goldenSessionUid = (uint)Random.Shared.Next(100_000, int.MaxValue);
        _goldenSessionValues = Enumerable.Repeat((sbyte)-25, 12).ToArray();
        _goldenSessionScan = Array.Empty<byte>();
        string trimmed = (name ?? "").Trim();
        _goldenSessionName = string.IsNullOrEmpty(trimmed) ? $"Profile {_goldenRecords.Count + 1}" : trimmed;
        _goldenStep = 0;
        _goldenSliderIdx = BudsConnection.GoldenStartIndex;

        if (_profile.SupportsHearingScan && _supportedCmds.Contains(1045))
        {
            _goldenStage = "scanning";
            _goldenDialog?.SetStage("scanning");
            try { _buds.Send(BudsConnection.GoldenEarScan(true, _goldenSessionUid)); } catch { }
            uint uidSnapshot = _goldenSessionUid;
            _ = Task.Delay(14000).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (_goldenStage == "scanning" && _goldenSessionUid == uidSnapshot)
                {
                    try { _buds?.Send(BudsConnection.GoldenEarScan(false, uidSnapshot)); } catch { }
                    BeginGoldenHearingTest();
                }
            }));
        }
        else
        {
            BeginGoldenHearingTest();
        }
    }

    private void BeginGoldenHearingTest()
    {
        if (!_ready || _buds == null) return;
        _goldenStage = "testing";
        _goldenStep = 0;
        _goldenSliderIdx = BudsConnection.GoldenStartIndex;
        _goldenDialog?.SetStage("testing", 0, _goldenSliderIdx);
        try { _buds.Send(BudsConnection.GoldenHearingTest(true)); } catch { }
        _ = Task.Delay(350).ContinueWith(_ => Dispatcher.BeginInvoke(() => SendGoldenToneNow(0, BudsConnection.GoldenStartIndex)));
    }

    private void GoldenUpdateSlider(int idx)
    {
        _goldenSliderIdx = Math.Clamp(idx, 0, BudsConnection.GoldenSliderStops.Length - 1);
        if (_goldenStage != "testing" || !_ready) return;
        _goldenToneCts?.Cancel();
        double elapsed = (DateTime.UtcNow - _goldenLastToneSent).TotalMilliseconds;
        int stepSnap = _goldenStep, idxSnap = _goldenSliderIdx;
        if (elapsed >= 300)
        {
            SendGoldenToneNow(stepSnap, idxSnap);
        }
        else
        {
            var cts = new System.Threading.CancellationTokenSource();
            _goldenToneCts = cts;
            _ = Task.Delay((int)(300 - elapsed), cts.Token).ContinueWith(t =>
            {
                if (!t.IsCanceled) Dispatcher.BeginInvoke(() => SendGoldenToneNow(stepSnap, idxSnap));
            });
        }
    }

    private void SendGoldenToneNow(int step, int stopIdx)
    {
        if (!_ready || _buds == null || _goldenStage != "testing") return;
        _goldenLastToneSent = DateTime.UtcNow;
        byte side = (byte)(step < 6 ? 1 : 2);
        byte freq = (byte)((step % 6) + 1);
        sbyte db = BudsConnection.GoldenSliderStops[Math.Clamp(stopIdx, 0, BudsConnection.GoldenSliderStops.Length - 1)];
        try { _buds.Send(BudsConnection.GOLDEN_TONE_STOP); } catch { }
        _ = Task.Delay(50).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (_ready && _buds != null && _goldenStage == "testing")
                try { _buds.Send(BudsConnection.GoldenTone(side, freq, db)); } catch { }
        }));
    }

    private void GoldenNextStep()
    {
        if (_goldenStage != "testing") return;
        _goldenToneCts?.Cancel();
        sbyte raw = BudsConnection.GoldenSliderStops[Math.Clamp(_goldenSliderIdx, 0, BudsConnection.GoldenSliderStops.Length - 1)];
        _goldenSessionValues[_goldenStep] = BudsConnection.SnapGoldenValue(raw);
        try { _buds?.Send(BudsConnection.GOLDEN_TONE_STOP); } catch { }

        if (_goldenStep + 1 < 12)
        {
            _goldenStep++;
            _goldenSliderIdx = BudsConnection.GoldenStartIndex;
            _goldenDialog?.SetStage("testing", _goldenStep, _goldenSliderIdx);
            int nextStep = _goldenStep;
            _ = Task.Delay(250).ContinueWith(_ => Dispatcher.BeginInvoke(() => SendGoldenToneNow(nextStep, BudsConnection.GoldenStartIndex)));
        }
        else
        {
            try { _buds?.Send(BudsConnection.GoldenHearingTest(false)); } catch { }
            var rec = new BudsConnection.GoldenRecord
            {
                Uid = _goldenSessionUid,
                Name = _goldenSessionName,
                Values = (sbyte[])_goldenSessionValues.Clone(),
                Scan = (byte[])_goldenSessionScan.Clone(),
                Desc = 0
            };
            _goldenRecords.RemoveAll(r => r.Uid == rec.Uid);
            _goldenRecords.Insert(0, rec);
            SaveGoldenRecords(_detectedProductId ?? _profile.Id, _goldenRecords);
            ApplyGoldenRecord(rec);
            _goldenStage = "done";
            _goldenDialog?.UpdateRecords(_goldenRecords, _goldenActiveUid);
            _goldenDialog?.SetStage("done", message: Loc.T("Calibration complete and applied to earbuds"));
            RefreshGoldenRadar();
        }
    }

    private void AbortGoldenCalibration()
    {
        _goldenToneCts?.Cancel();
        if (_ready && _buds != null)
        {
            try
            {
                if (_goldenStage == "scanning") _buds.Send(BudsConnection.GoldenEarScan(false, _goldenSessionUid));
                else if (_goldenStage == "testing")
                {
                    _buds.Send(BudsConnection.GOLDEN_TONE_STOP);
                    _buds.Send(BudsConnection.GoldenHearingTest(false));
                }
            }
            catch { }
        }
        _goldenStage = "idle";
        _goldenDialog?.SetStage("idle");
    }

    private void ApplyGoldenRecord(BudsConnection.GoldenRecord rec)
    {
        if (!_ready || _buds == null) return;
        _goldenActiveUid = rec.Uid;
        var pkts = BudsConnection.GoldenApplyPackets(rec.Uid, rec.Name, rec.Values, rec.Scan, rec.Desc);
        for (int i = 0; i < pkts.Count; i++)
        {
            var pkt = pkts[i];
            _ = Task.Delay(i * 140).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (_ready && _buds != null) try { _buds.Send(pkt); } catch { }
            }));
        }
        _switchState[BudsConnection.FeatureId.GoldenSound] = true;
        if (_switchToggles.TryGetValue(BudsConnection.FeatureId.GoldenSound, out var gt))
        { _suppressEvents = true; gt.IsChecked = true; _suppressEvents = false; }
        SetStatus($"Applied Golden Sound: {rec.Name}");
        try
        {
            if (_supportedCmds.Count == 0 || _supportedCmds.Contains(278))
                _buds.Send(BudsConnection.GoldenFilterQuery(rec.Uid, rec.Values));
            if (rec.Scan.Length > 0 && (_supportedCmds.Count == 0 || _supportedCmds.Contains(287)))
                _buds.Send(BudsConnection.GoldenScanFilterQuery(rec.Uid, rec.Scan));
        }
        catch { }
        _goldenDialog?.UpdateRecords(_goldenRecords, _goldenActiveUid);
        RefreshGoldenRadar();
    }

    private void HandleGoldenPacket(byte[] d)
    {
        if (BudsConnection.DecodeGoldenActive(d) is BudsConnection.GoldenRecord active)
        {
            _goldenActiveUid = active.Uid;
            var existing = _goldenRecords.Find(r => r.Uid == active.Uid);
            if (existing != null)
            {
                existing.Values = active.Values;
                if (!string.IsNullOrEmpty(active.Name)) existing.Name = active.Name;
            }
            else
            {
                _goldenRecords.Insert(0, active);
            }
            SaveGoldenRecords(_detectedProductId ?? _profile.Id, _goldenRecords);
            if (_goldenHearingFilter == null && _ready)
                try { _buds?.Send(BudsConnection.GoldenFilterQuery(active.Uid, active.Values)); } catch { }
            _goldenDialog?.UpdateRecords(_goldenRecords, _goldenActiveUid);
            RefreshGoldenRadar();
        }
        if (BudsConnection.DecodeGoldenActiveScan(d) is var scan && scan.HasValue)
        {
            var existing = _goldenRecords.Find(r => r.Uid == scan.Value.Uid);
            if (existing != null)
            {
                existing.Scan = scan.Value.Scan;
                SaveGoldenRecords(_detectedProductId ?? _profile.Id, _goldenRecords);
                if (_goldenScanFilter == null && _ready)
                    try { _buds?.Send(BudsConnection.GoldenScanFilterQuery(scan.Value.Uid, scan.Value.Scan)); } catch { }
            }
        }
        if (BudsConnection.DecodeGoldenEarScanPush(d) is var pushScan && pushScan.HasValue)
        {
            _goldenSessionScan = pushScan.Value.Scan;
            if (_goldenStage == "scanning") BeginGoldenHearingTest();
        }
        if (BudsConnection.DecodeGoldenStatusPush(d) is var st && st.HasValue && st.Value.Status != 0)
        {
            if (_goldenStage == "scanning") BeginGoldenHearingTest();
            else if (_goldenStage == "testing")
            {
                _goldenStage = "error";
                _goldenDialog?.SetStage("error", message: Loc.T("Test paused — keep both earbuds worn"));
            }
        }
        if (BudsConnection.DecodeGoldenFilter(d) is BudsConnection.GoldenFilterReply flt)
        {
            bool isScan = d.Length >= 6 && d[4] == 0x1F && d[5] == 0x81;
            if (isScan) _goldenScanFilter = flt;
            else
            {
                _goldenHearingFilter = flt;
                if (flt.EnhanceType != 0)
                {
                    var rec = _goldenRecords.Find(r => r.Uid == flt.Uid);
                    if (rec != null)
                    {
                        rec.Desc = flt.EnhanceType;
                        SaveGoldenRecords(_detectedProductId ?? _profile.Id, _goldenRecords);
                    }
                }
            }
            RefreshGoldenRadar();
        }
    }

    // ── Local state persistence (%APPDATA%\OnePlusBuds) ─────────────
    private static string AppDataDir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnePlusBuds");

    private static bool LoadInEarSeenFlag(string pid)
    {
        try { return System.IO.File.Exists(System.IO.Path.Combine(AppDataDir, $"inear_{pid.ToUpperInvariant()}.flag")); }
        catch { return false; }
    }

    private static void SaveInEarSeenFlag(string pid)
    {
        try
        {
            System.IO.Directory.CreateDirectory(AppDataDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppDataDir, $"inear_{pid.ToUpperInvariant()}.flag"), "1");
        }
        catch { }
    }

    private static List<BudsConnection.GoldenRecord> LoadGoldenRecords(string pid)
    {
        try
        {
            string path = System.IO.Path.Combine(AppDataDir, $"golden_{pid.ToUpperInvariant()}.json");
            if (!System.IO.File.Exists(path)) return new List<BudsConnection.GoldenRecord>();
            return System.Text.Json.JsonSerializer.Deserialize<List<BudsConnection.GoldenRecord>>(
                System.IO.File.ReadAllText(path)) ?? new List<BudsConnection.GoldenRecord>();
        }
        catch { return new List<BudsConnection.GoldenRecord>(); }
    }

    private static void SaveGoldenRecords(string pid, List<BudsConnection.GoldenRecord> list)
    {
        try
        {
            System.IO.Directory.CreateDirectory(AppDataDir);
            string path = System.IO.Path.Combine(AppDataDir, $"golden_{pid.ToUpperInvariant()}.json");
            System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(list));
        }
        catch { }
    }

    // ── Connection Popup Settings UI ────────────────────────────────
    private record PopupChoice<T>(T Value, string LabelKey)
    {
        public override string ToString() => Loc.T(LabelKey);
    }

    private static readonly PopupChoice<PopupPosition>[] PopupPosChoices =
    {
        new(PopupPosition.Auto,         "Auto"),
        new(PopupPosition.BottomCenter, "Bottom center"),
        new(PopupPosition.BottomRight,  "Bottom right"),
        new(PopupPosition.TopCenter,    "Top center"),
    };

    private static readonly PopupChoice<string>[] CarouselFreqChoices =
    {
        new("connection", "Every connection"),
        new("day",        "Every day"),
        new("week",       "Every week"),
    };

    private void InitPopupSettingsUi()
    {
        if (PopupSettingsCard == null || PopupThemesGrid == null) return;
        _popupSuppressEvents = true;
        try
        {
            PopupEnabledToggle.IsChecked = _popupSettings.ShowConnectPopup;
            PopupBatteryToggle.IsChecked = _popupSettings.ShowBattery;
            PopupHudToggle.IsChecked = _popupSettings.ShowModeHud;
            PopupCarouselToggle.IsChecked = _popupSettings.CarouselEnabled;
            PopupBlurSlider.Value = Math.Clamp(_popupSettings.CustomBlur, 0, 24);
            PopupBlurValue.Text = ((int)Math.Round(PopupBlurSlider.Value)).ToString();

            PopupPosCombo.ItemsSource = null;
            PopupPosCombo.ItemsSource = PopupPosChoices;
            var curPos = _popupSettings.GetPosition();
            for (int i = 0; i < PopupPosChoices.Length; i++)
                if (PopupPosChoices[i].Value == curPos) { PopupPosCombo.SelectedIndex = i; break; }

            PopupCarouselFreqCombo.ItemsSource = null;
            PopupCarouselFreqCombo.ItemsSource = CarouselFreqChoices;
            for (int i = 0; i < CarouselFreqChoices.Length; i++)
                if (CarouselFreqChoices[i].Value.Equals(_popupSettings.CarouselFrequency, StringComparison.OrdinalIgnoreCase))
                { PopupCarouselFreqCombo.SelectedIndex = i; break; }
            if (PopupCarouselFreqCombo.SelectedIndex < 0) PopupCarouselFreqCombo.SelectedIndex = 0;

            RebuildPopupThemesUi();
            UpdatePopupSettingsVisibility();
        }
        finally { _popupSuppressEvents = false; }
    }

    private void RebuildPopupThemesUi()
    {
        if (PopupThemesGrid == null) return;
        PopupThemesGrid.Children.Clear();
        _popupThemeButtons.Clear();
        foreach (var theme in PopupSettings.AllThemes)
        {
            var captured = theme;
            var btn = MakePill(PopupSettings.ThemeTitleKey(theme), 10.5, (_, _) => OnPopupThemeClicked(captured));
            btn.Height = 34;
            PopupThemesGrid.Children.Add(btn);
            _popupThemeButtons[theme] = btn;
        }
        RefreshPopupThemeHighlights();
    }

    private void RefreshPopupThemeHighlights()
    {
        var cur = _popupSettings.GetSelectedTheme();
        foreach (var kv in _popupThemeButtons)
        {
            bool sel = _popupSettings.CarouselEnabled
                ? _popupSettings.IsInCarousel(kv.Key)
                : kv.Key == cur;
            kv.Value.Tag = sel ? "sel" : null;
        }
    }

    private void UpdatePopupSettingsVisibility()
    {
        if (PopupCustomPanel == null) return;
        bool showCustom = _popupSettings.GetSelectedTheme() == PopupTheme.Custom
            || (_popupSettings.CarouselEnabled && _popupSettings.IsInCarousel(PopupTheme.Custom));
        PopupCustomPanel.Visibility = showCustom ? Visibility.Visible : Visibility.Collapsed;
        bool hasMedia = !string.IsNullOrWhiteSpace(_popupSettings.CustomMediaPath)
            && System.IO.File.Exists(_popupSettings.CustomMediaPath);
        PopupMediaFileText.Text = hasMedia ? System.IO.Path.GetFileName(_popupSettings.CustomMediaPath) : "";
        PopupMediaFileText.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
        PopupClearMediaBtn.IsEnabled = hasMedia;

        PopupCarouselPanel.Visibility = _popupSettings.CarouselEnabled ? Visibility.Visible : Visibility.Collapsed;
        PopupCarouselHint.Visibility = (_popupSettings.CarouselEnabled && _popupSettings.CarouselThemes.Count < 2)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPopupThemeClicked(PopupTheme theme)
    {
        if (_popupSettings.CarouselEnabled)
            _popupSettings.ToggleCarouselTheme(theme);
        else
            _popupSettings.SetSelectedTheme(theme);
        _popupSettings.Save();
        RefreshPopupThemeHighlights();
        UpdatePopupSettingsVisibility();
    }

    private void OnPopupSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_popupSuppressEvents) return;
        _popupSettings.ShowConnectPopup = PopupEnabledToggle.IsChecked == true;
        _popupSettings.ShowBattery = PopupBatteryToggle.IsChecked == true;
        _popupSettings.ShowModeHud = PopupHudToggle.IsChecked == true;
        _popupSettings.CarouselEnabled = PopupCarouselToggle.IsChecked == true;
        _popupSettings.Save();
        RefreshPopupThemeHighlights();
        UpdatePopupSettingsVisibility();
    }

    private void OnPopupPosChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_popupSuppressEvents || PopupPosCombo.SelectedItem is not PopupChoice<PopupPosition> ch) return;
        _popupSettings.SetPosition(ch.Value);
        _popupSettings.Save();
    }

    private void OnPopupCarouselFreqChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_popupSuppressEvents || PopupCarouselFreqCombo.SelectedItem is not PopupChoice<string> ch) return;
        _popupSettings.CarouselFrequency = ch.Value;
        _popupSettings.Save();
    }

    private void OnPopupChooseMedia(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Choose image, video or HeyMelody .zip…"),
            Filter = "Media & HeyMelody Theme (*.png;*.jpg;*.jpeg;*.bmp;*.mp4;*.wmv;*.mov;*.zip)|*.png;*.jpg;*.jpeg;*.bmp;*.mp4;*.wmv;*.mov;*.zip|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        string chosen = dlg.FileName;
        if (chosen.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string? imported = PopupSettings.ImportHeyMelodyZip(chosen);
            if (string.IsNullOrEmpty(imported))
            {
                SetStatus("Could not find video or image inside .zip");
                return;
            }
            chosen = imported;
        }
        _popupSettings.CustomMediaPath = chosen;
        if (!_popupSettings.CarouselEnabled) _popupSettings.SetSelectedTheme(PopupTheme.Custom);
        _popupSettings.Save();
        RefreshPopupThemeHighlights();
        UpdatePopupSettingsVisibility();
        SetStatus("Custom theme loaded ✓");
    }

    private void OnPopupClearMedia(object sender, RoutedEventArgs e)
    {
        _popupSettings.CustomMediaPath = "";
        _popupSettings.Save();
        UpdatePopupSettingsVisibility();
    }

    private void OnPopupBlurChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int val = Math.Clamp((int)Math.Round(e.NewValue), 0, 24);
        if (PopupBlurValue != null) PopupBlurValue.Text = val.ToString();
        if (_popupSuppressEvents) return;
        _popupSettings.CustomBlur = val;
        _popupSettings.Save();
    }

    private void ScheduleAutoThemeDownload(string? pid, int? colorId)
    {
        if (string.IsNullOrWhiteSpace(pid)) return;
        string targetPid = pid.Trim().ToUpperInvariant();
        if (HeyMelodyStoreClient.ResolveActivePack(targetPid, colorId, _popupSettings.GetActivePackFolder(targetPid)) != null)
            return;

        _autoThemeCts?.Cancel();
        var cts = new System.Threading.CancellationTokenSource();
        _autoThemeCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(750, cts.Token).ConfigureAwait(false);
                var installed = await HeyMelodyStoreClient.EnsureDefaultThemeAsync(targetPid, colorId, _popupSettings, cts.Token).ConfigureAwait(false);
                if (installed != null && !cts.IsCancellationRequested)
                {
                    await Dispatcher.InvokeAsync(() => SetStatus("Default theme downloaded ✓"));
                }
            }
            catch { }
        });
    }

    private void ShowPopupPreview(List<BudsConnection.BatteryEntry> entries, PopupTheme? forceTheme = null)
    {
        var (codecLbl, codecHiRes) = GetLiveCodecBadge(includeHiResSuffix: true);
        var theme = forceTheme ?? _popupSettings.ResolveTheme(advanceCarousel: false);
        ToastWindow.Show("🎧", CurrentModelName(), CurrentAncPopupSubtitle(), 90, 6.2,
            openingAnim: true, formFactor: _profile.FormFactor, onOpenSettings: ShowFromTray,
            batteryEntries: entries, codecBadge: codecLbl, codecIsHiRes: codecHiRes,
            settings: _popupSettings, overrideTheme: theme,
            productId: _detectedProductId ?? _profile.Id, colorId: _detectedColorId);
    }

    private void OnOpenThemeStore(object sender, RoutedEventArgs e)
    {
        string pid = !string.IsNullOrWhiteSpace(_detectedProductId) ? _detectedProductId : _profile.Id;
        var win = new ThemeStoreWindow(pid, _detectedColorId, _popupSettings, ApplyStoreTheme)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void ApplyStoreTheme(HeyMelodyTheme theme, bool showPreview)
    {
        string targetPid = !string.IsNullOrWhiteSpace(_detectedProductId) ? _detectedProductId : _profile.Id;
        _popupSettings.SetActivePackFolder(targetPid, theme.FolderName);
        _popupSettings.SetActivePackFolder(theme.ProductId, theme.FolderName);
        if (!_popupSettings.CarouselEnabled)
            _popupSettings.SetSelectedTheme(PopupTheme.PhoneCard);
        _popupSettings.Save();
        RefreshPopupThemeHighlights();
        UpdatePopupSettingsVisibility();
        SetStatus("Custom theme loaded ✓");
        if (showPreview)
        {
            var entries = _batteryEntries.Count > 0
                ? _batteryEntries
                : new List<BudsConnection.BatteryEntry>
                {
                    new("Left", 90, false),
                    new("Right", 90, false),
                    new("Case", 75, true)
                };
            ShowPopupPreview(entries, forceTheme: PopupTheme.PhoneCard);
        }
    }

    private void OnPopupPreviewCase(object sender, RoutedEventArgs e) =>
        ShowPopupPreview(new List<BudsConnection.BatteryEntry>
        {
            new("Left", 90, false),
            new("Right", 90, false),
            new("Case", 75, true)
        });

    private void OnPopupPreviewLeft(object sender, RoutedEventArgs e) =>
        ShowPopupPreview(new List<BudsConnection.BatteryEntry> { new("Left", 85, false) });

    private void OnPopupPreviewRight(object sender, RoutedEventArgs e) =>
        ShowPopupPreview(new List<BudsConnection.BatteryEntry> { new("Right", 85, false) });

    private void OnPopupPreviewBoth(object sender, RoutedEventArgs e) =>
        ShowPopupPreview(new List<BudsConnection.BatteryEntry>
        {
            new("Left", 85, false),
            new("Right", 85, false)
        });

    // ── Collapsible cards (persisted across restarts) ──

    private static string CollapsedCardsFilePath =>
        System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OnePlusBuds",
            "collapsed_cards.json");

    private void LoadCollapsedCards()
    {
        _collapsedCards.Clear();
        try
        {
            var path = CollapsedCardsFilePath;
            if (!System.IO.File.Exists(path)) return;
            var list = System.Text.Json.JsonSerializer.Deserialize<List<string>>(System.IO.File.ReadAllText(path));
            if (list == null) return;
            foreach (var k in list)
                if (!string.IsNullOrWhiteSpace(k)) _collapsedCards.Add(k);
        }
        catch { }
    }

    private void SaveCollapsedCards()
    {
        try
        {
            var path = CollapsedCardsFilePath;
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(_collapsedCards.OrderBy(x => x).ToList()));
        }
        catch { }
    }

    private static bool IsInsideInteractiveControl(DependencyObject? source, DependencyObject stopAt)
    {
        var cur = source;
        while (cur != null && cur != stopAt)
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Controls.Primitives.TextBoxBase
                or System.Windows.Controls.Primitives.Selector
                or Slider)
                return true;
            cur = cur is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(cur)
                : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void InitCollapsibleCards()
    {
        LoadCollapsedCards();
        (string Key, Border Card, double BodyTopGap)[] cards =
        {
            ("noise", NoiseCard, 10),
            ("eq", EqCard, 10),
            ("spatial", SpatialCard, 10),
            ("bluecaster", BlueCasterCard, 6),
            ("bass", BassCard, 0),
            ("customEq", CustomEqCard, 10),
            ("smart", SmartFeaturesCard, 10),
            ("dual", DualConnectCard, 6),
            ("gestures", EarbudControlsCard, 10),
            ("popup", PopupSettingsCard, 10),
        };
        foreach (var (key, card, bodyTopGap) in cards)
            MakeCardCollapsible(key, card, bodyTopGap);
    }

    private void MakeCardCollapsible(string key, Border card, double bodyTopGap)
    {
        if (card?.Child is not StackPanel root || root.Children.Count < 2) return;

        var origHeader = root.Children[0];
        var bodyChildren = new List<UIElement>(root.Children.Count - 1);
        for (int i = 1; i < root.Children.Count; i++)
            bodyChildren.Add(root.Children[i]);

        root.Children.Clear();

        if (origHeader is FrameworkElement fe)
        {
            var m = fe.Margin;
            fe.Margin = new Thickness(m.Left, m.Top, m.Right, 0);
            fe.VerticalAlignment = VerticalAlignment.Center;
            if (origHeader is System.Windows.Controls.Panel hdrPanel)
            {
                foreach (var child in hdrPanel.Children)
                {
                    if (child is TextBlock tb && tb.Margin.Bottom > 0)
                    {
                        var tm = tb.Margin;
                        tb.Margin = new Thickness(tm.Left, tm.Top, tm.Right, 0);
                    }
                }
            }
        }

        var normalBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x90, 0xA0));
        var hoverBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE6, 0xE8, 0xEE));
        var chevronRotate = new RotateTransform(0);
        var chevronPath = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 1,1.5 L 5,5.5 L 9,1.5"),
            Stroke = normalBrush,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 10,
            Height = 7,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var chevronHost = new Border
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(8, 0, 0, 0),
            Background = System.Windows.Media.Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = chevronRotate,
            Child = chevronPath,
        };

        var headerHost = new Grid
        {
            Background = System.Windows.Media.Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        headerHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(origHeader, 0);
        Grid.SetColumn(chevronHost, 1);
        headerHost.Children.Add(origHeader);
        headerHost.Children.Add(chevronHost);

        var bodyPanel = new StackPanel
        {
            Margin = new Thickness(0, bodyTopGap, 0, 0),
        };
        foreach (var child in bodyChildren)
            bodyPanel.Children.Add(child);

        root.Children.Add(headerHost);
        root.Children.Add(bodyPanel);

        void ApplyState(bool collapsed)
        {
            bodyPanel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            chevronRotate.Angle = collapsed ? -90 : 0;
            card.Padding = collapsed ? new Thickness(16, 12, 16, 12) : new Thickness(16);
        }

        ApplyState(_collapsedCards.Contains(key));

        headerHost.MouseEnter += (_, _) => chevronPath.Stroke = hoverBrush;
        headerHost.MouseLeave += (_, _) => chevronPath.Stroke = normalBrush;
        headerHost.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled || IsInsideInteractiveControl(e.OriginalSource as DependencyObject, headerHost))
                return;
            bool nextCollapsed = !_collapsedCards.Contains(key);
            if (nextCollapsed) _collapsedCards.Add(key);
            else _collapsedCards.Remove(key);
            ApplyState(nextCollapsed);
            SaveCollapsedCards();
            e.Handled = true;
        };
    }
}
