using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace OnePlusBuds4;

/// <summary>
/// Native IPC v1 client for BlueCaster (https://github.com/SeiyaFunaokaJP/BlueCaster).
/// Connects to bluecaster-core.exe over the per-user / service named pipe to:
///   - read live Hi-Res A2DP codec state (LHDC V5 up to 192 kHz / 1000 kbps, LDAC, aptX Adaptive, AAC, SBC XQ)
///   - change codec / quality / sample rate / bit depth / ABR / LHDC V5 Low Latency / headset mic / stream state
///   - tunnel OnePlus/OPPO HeyMelody RFCOMM commands via BlueCaster's `rfcomm.*` passthrough when WinUSB owns the BT adapter.
/// </summary>
public sealed class BlueCasterClient : IDisposable
{
    public const int ProtocolVersion = 1;
    public const int MaxFrameBytes = 4 * 1024 * 1024;
    public const string RepoUrl = "https://github.com/SeiyaFunaokaJP/BlueCaster";

    public static readonly string[] HeyMelodyServiceUuids =
    {
        "0000079a-d102-11e1-9b23-00025b00a5a5",
        "00001107-d102-11e1-9b23-00025b00a5a5",
        "0100079a-d102-11e1-9b23-00025b00a5a5",
        "0200079a-d102-11e1-9b23-00025b00a5a5",
        "0000079c-d102-11e1-9b23-00025b00a5a5",
        "0100079c-d102-11e1-9b23-00025b00a5a5",
        "5ce76944-230f-4694-bad6-a24d3038665c",
        "00001101-0000-1000-8000-00805f9b34fb",
    };

    public sealed record CodecOption(string Key, string Label);

    public static readonly CodecOption[] KnownCodecs =
    {
        new("auto",       "Auto"),
        new("lhdcv5",     "LHDC V5"),
        new("ldac",       "LDAC"),
        new("aptxad",     "aptX Adaptive"),
        new("aptxhd",     "aptX HD"),
        new("aptxll",     "aptX Low Latency"),
        new("aptx",       "aptX"),
        new("aac",        "AAC"),
        new("sbcxq",      "SBC XQ"),
        new("sbc",        "SBC"),
        new("opus",       "Opus"),
        new("lc3",        "LC3 (LE Audio)"),
        new("lc3_ll",     "LC3 Low Latency"),
    };

    public sealed class BcDevice
    {
        public string Address { get; init; } = "";
        public string Name { get; init; } = "";
        public bool Saved { get; init; }
        public bool Audio { get; init; }
        public bool LeAudio { get; init; }
        public List<string> Codecs { get; init; } = new();
        public List<BcCodecCap> CodecCaps { get; init; } = new();
    }

    public sealed class BcCodecCap
    {
        public string Codec { get; init; } = "";
        public List<int> SampleRates { get; init; } = new();
        public List<int> BitDepths { get; init; } = new();
        public int MaxBitrate { get; init; }
        public bool Lhdcv5LowLatency { get; init; }
    }

    public sealed class BcStreamInfo
    {
        public string Codec { get; init; } = "";
        public int BitrateKbps { get; init; }
        public int SampleRate { get; init; }
        public int Channels { get; init; }
        public int Bits { get; init; }
        public string? RequestedCodec { get; init; }
        public bool RequestedInUse { get; init; }
        public bool Abr { get; init; }
        public bool BitrateCapped { get; init; }
        public bool HiResSet { get; init; }
        public bool LowLatency { get; init; }
    }

    public sealed class BcStreamStatus
    {
        public string State { get; init; } = "idle";
        public string? Profile { get; init; }
        public BcStreamInfo? Info { get; init; }
        public int? Volume { get; init; }
        public int? Battery { get; init; }
        public int? SlowLink { get; init; }
        public string? VoiceCodec { get; init; }
        public int VoiceRate { get; init; }
        public string? VoiceLink { get; init; }
    }

    public sealed class BcLinkSample
    {
        public double BytesPerSecond { get; init; }
        public long Dropped { get; init; }
        public long CaptureDropped { get; init; }
        public double Airtime { get; init; }
        public int QueueMs { get; init; }
        public int? Rssi { get; init; }
    }

    public sealed record BcLinkQuality(
        int Level,       // 1..4 bars
        string Status,   // "good" | "fair" | "poor" | "pc_busy"
        int LiveKbps,
        int? Rssi,
        int QueueMs,
        double Airtime);

    public sealed class BcProfileSummary
    {
        public string Name { get; init; } = "";
        public string DeviceAddress { get; init; } = "";
        public string DeviceName { get; init; } = "";
        public string Codec { get; init; } = "auto";
        public string Quality { get; init; } = "hq";
        public bool Abr { get; init; }
        public bool Lhdcv5LowLatency { get; init; }
        public int SampleRate { get; init; }
        public int BitDepth { get; init; }
        public string HeadsetMic { get; init; } = "off";
        public bool MicMuted { get; init; }
        public string MicDeviceId { get; init; } = "";
        public bool MediaEqEnabled { get; init; }
        public bool LeAudio { get; init; }
        public JsonObject Raw { get; init; } = new();

        public bool HasMicOutput => !string.IsNullOrWhiteSpace(MicDeviceId);
    }

    public sealed class BcSnapshot
    {
        public string AdapterStatus { get; set; } = "stopped";
        public string? ActiveAdapterName { get; set; }
        public List<BcDevice> Devices { get; set; } = new();
        public List<BcProfileSummary> Profiles { get; set; } = new();
        public string? ActiveProfile { get; set; }
        public BcStreamStatus Stream { get; set; } = new();
        public JsonObject? SettingsRaw { get; set; }
        public bool AutoCodec { get; set; } = true;
    }

    // ── Events ──────────────────────────────────────────────────────
    public event Action? StateChanged;
    public event Action? LinkUpdated;
    public event Action? Disconnected;
    public event Action<int, byte[]>? RfcommDataReceived;
    public event Action<int, string>? RfcommClosed;
    public event Action<string, bool>? MediaButtonEvent;

    // ── State ───────────────────────────────────────────────────────
    private readonly SemaphoreSlim _writeSem = new(1, 1);
    private readonly object _stateLock = new();
    private readonly object _linkLock = new();
    private readonly List<BcLinkSample> _linkSamples = new(44);
    private BcLinkQuality? _latestLinkQuality;
    private bool _linkSubscribed;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly ConcurrentDictionary<int, byte> _openRfcommChannels = new();
    private long _nextId = 1;
    private NamedPipeClientStream? _pipe;
    private CancellationTokenSource? _ioCts;
    private volatile bool _running;
    private long _rev;

    public bool IsConnected => _running && _pipe != null;
    public bool IsOwningAdapter => IsConnected && (Snapshot.AdapterStatus is "ready" or "running" || !string.IsNullOrEmpty(Snapshot.ActiveAdapterName));
    public string ServerVersion { get; private set; } = "";
    public HashSet<string> Features { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool SupportsRfcomm => Features.Contains("rfcomm");
    public bool SupportsToolControls => Features.Contains("tool_controls");
    public bool SupportsStreamResync => Features.Contains("stream_resync");
    public BcLinkQuality? LatestLinkQuality { get { lock (_linkLock) return _latestLinkQuality; } }
    public static bool IsInstalled => FindBlueCasterCoreExecutable() != null || FindBlueCasterExecutable() != null;

    private BcSnapshot _state = new();
    public BcSnapshot Snapshot
    {
        get { lock (_stateLock) return _state; }
    }

    // ── Connecting & Pipe Discovery ─────────────────────────────────
    public static string? GetCurrentUserSid()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out IntPtr token))
            return null;
        try
        {
            GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out uint needed);
            if (needed == 0) return null;
            IntPtr buf = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!GetTokenInformation(token, TokenUser, buf, needed, out _)) return null;
                IntPtr sidPtr = Marshal.ReadIntPtr(buf); // SID_AND_ATTRIBUTES.Sid is first field
                if (!ConvertSidToStringSidW(sidPtr, out IntPtr strPtr)) return null;
                try { return Marshal.PtrToStringUni(strPtr); }
                finally { LocalFree(strPtr); }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { CloseHandle(token); }
    }

    public static IEnumerable<string> CandidatePipeNames()
    {
        string? sid = GetCurrentUserSid();
        if (!string.IsNullOrEmpty(sid))
            yield return $@"\\.\pipe\bluecaster-{sid}";
        yield return @"\\.\pipe\bluecaster-service";
        if (!string.IsNullOrEmpty(sid))
            yield return $@"\\.\pipe\a2dpwb-{sid}";
    }

    private static IEnumerable<string> CandidateInstallDirs()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fixedDirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlueCaster"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BlueCaster"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BlueCaster"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BlueCaster Service"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "BlueCaster"),
        };
        foreach (var d in fixedDirs)
            if (!string.IsNullOrWhiteSpace(d) && seen.Add(d)) yield return d;

        if (!OperatingSystem.IsWindows()) yield break;

        // Also check Windows Uninstall registry entries (custom install paths)
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            foreach (var subPath in new[]
            {
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
            })
            {
                Microsoft.Win32.RegistryKey? root = null;
                try { root = hive.OpenSubKey(subPath); } catch { }
                if (root == null) continue;
                using (root)
                {
                    foreach (var name in root.GetSubKeyNames())
                    {
                        string? dir = null;
                        try
                        {
                            using var k = root.OpenSubKey(name);
                            var disp = k?.GetValue("DisplayName") as string;
                            if (disp == null || !disp.Contains("BlueCaster", StringComparison.OrdinalIgnoreCase)) continue;
                            var loc = k?.GetValue("InstallLocation") as string;
                            if (!string.IsNullOrWhiteSpace(loc)) dir = loc.Trim().Trim('"');
                            else if (k?.GetValue("DisplayIcon") is string icon && !string.IsNullOrWhiteSpace(icon))
                                dir = Path.GetDirectoryName(icon.Split(',')[0].Trim().Trim('"'));
                        }
                        catch { }
                        if (!string.IsNullOrWhiteSpace(dir) && seen.Add(dir)) yield return dir;
                    }
                }
            }
        }
    }

    /// <summary>Locate bluecaster-core.exe so we can start the daemon headlessly in the background.</summary>
    public static string? FindBlueCasterCoreExecutable()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var d in CandidateInstallDirs())
        {
            var p = Path.Combine(d, "bluecaster-core.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    /// <summary>Locate the installed BlueCaster GUI executable on Windows.</summary>
    public static string? FindBlueCasterExecutable()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var d in CandidateInstallDirs())
        {
            var p = Path.Combine(d, "bluecaster.exe");
            if (File.Exists(p)) return p;
        }
        return FindBlueCasterCoreExecutable();
    }

    /// <summary>
    /// Starts bluecaster-core.exe --background silently without opening BlueCaster's GUI window
    /// (same launch protocol as BlueCaster's own ui-host).
    /// </summary>
    public static bool TryStartCoreBackground()
    {
        var core = FindBlueCasterCoreExecutable();
        if (core == null) return false;
        try
        {
            var psi = new ProcessStartInfo(core, "--background")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(core) ?? "",
            };
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }

    public static bool TryLaunchBlueCaster()
    {
        var exe = FindBlueCasterExecutable();
        if (exe == null) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Connects to a running BlueCaster core, or optionally launches bluecaster-core.exe --background
    /// silently and waits for its IPC pipe to come online.
    /// </summary>
    public async Task<bool> EnsureConnectedAsync(bool autoStartCore = false, int timeoutMs = 5000)
    {
        if (IsConnected) return true;
        if (await Task.Run(() => TryConnect(1500)).ConfigureAwait(false))
            return true;
        if (!autoStartCore) return false;
        if (!TryStartCoreBackground()) return false;

        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1500, timeoutMs));
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (await Task.Run(() => TryConnect(1200)).ConfigureAwait(false))
                return true;
        }
        return false;
    }

    public bool TryConnect(int handshakeTimeoutMs = 3000)
    {
        Disconnect();
        if (!OperatingSystem.IsWindows()) return false;

        foreach (var pipeName in CandidatePipeNames())
        {
            var stream = OpenPipe(pipeName);
            if (stream == null) continue;
            if (PerformHandshakeAsync(stream, handshakeTimeoutMs).GetAwaiter().GetResult())
            {
                var cts = new CancellationTokenSource();
                _pipe = stream;
                _ioCts = cts;
                _running = true;
                _ = Task.Run(() => ReadLoopAsync(stream, cts.Token));
                SyncLinkSubscription();
                StateChanged?.Invoke();
                return true;
            }
            try { stream.Dispose(); } catch { }
        }
        return false;
    }

    private static NamedPipeClientStream? OpenPipe(string pipeName)
    {
        // Per BlueCaster docs/integration.md & win-sys/src/pipe_peer.rs:
        // 1) Open with GENERIC_READ | FILE_WRITE_DATA only (never GENERIC_WRITE).
        // 2) Wrap the FILE_FLAG_OVERLAPPED SafePipeHandle in NamedPipeClientStream(isAsync: true),
        //    NOT FileStream! In .NET 8 FileStream has a single shared buffer/async semaphore that
        //    serializes WriteAsync behind an active ReadAsync, whereas PipeStream performs genuine
        //    full-duplex concurrent ReadAsync + WriteAsync over IOCP!
        SafePipeHandle handle = CreateFileW(
            pipeName,
            GENERIC_READ | FILE_WRITE_DATA,
            0,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }
        try
        {
            return new NamedPipeClientStream(PipeDirection.InOut, isAsync: true, isConnected: true, handle);
        }
        catch
        {
            handle.Dispose();
            return null;
        }
    }

    private async Task<bool> PerformHandshakeAsync(NamedPipeClientStream stream, int timeoutMs)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            var hello = new JsonObject
            {
                ["type"] = "hello",
                ["protocol"] = ProtocolVersion,
                ["client"] = "oneplus-buds-win/1.3.0"
            };
            await WriteFrameAsync(stream, hello, cts.Token).ConfigureAwait(false);

            bool gotWelcome = false;
            bool gotSnapshot = false;

            while (!cts.IsCancellationRequested && (!gotWelcome || !gotSnapshot))
            {
                var msg = await ReadFrameRawAsync(stream, cts.Token).ConfigureAwait(false);
                if (msg == null) return false;
                string? type = msg["type"]?.GetValue<string>();
                if (type == "reject") return false;
                if (type == "welcome")
                {
                    ServerVersion = msg["server"]?.GetValue<string>() ?? "bluecaster-core";
                    var feats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (msg["features"] is JsonArray arr)
                    {
                        foreach (var f in arr)
                            if (f?.GetValue<string>() is string s) feats.Add(s);
                    }
                    Features = feats;
                    gotWelcome = true;
                }
                else if (type == "snapshot")
                {
                    _rev = msg["rev"]?.GetValue<long>() ?? 0;
                    if (msg["state"] is JsonObject st) ApplySnapshot(st);
                    gotSnapshot = true;
                }
            }
            return gotWelcome && gotSnapshot;
        }
        catch
        {
            return false;
        }
    }

    // ── Framing (u32 LE length + UTF-8 JSON) ────────────────────────
    public static byte[] EncodeFrame(JsonNode message)
    {
        byte[] json = Encoding.UTF8.GetBytes(message.ToJsonString());
        if (json.Length > MaxFrameBytes)
            throw new InvalidOperationException($"IPC frame too large: {json.Length} bytes");
        var frame = new byte[4 + json.Length];
        frame[0] = (byte)(json.Length & 0xFF);
        frame[1] = (byte)((json.Length >> 8) & 0xFF);
        frame[2] = (byte)((json.Length >> 16) & 0xFF);
        frame[3] = (byte)((json.Length >> 24) & 0xFF);
        Buffer.BlockCopy(json, 0, frame, 4, json.Length);
        return frame;
    }

    public static JsonObject? ReadFrameRaw(Stream stream)
    {
        var hdr = new byte[4];
        if (!ReadExact(stream, hdr, 4)) return null;
        uint len = (uint)(hdr[0] | (hdr[1] << 8) | (hdr[2] << 16) | (hdr[3] << 24));
        if (len == 0 || len > MaxFrameBytes) return null;
        var payload = new byte[len];
        if (!ReadExact(stream, payload, (int)len)) return null;
        return JsonNode.Parse(payload) as JsonObject;
    }

    public static async Task<JsonObject?> ReadFrameRawAsync(Stream stream, CancellationToken ct = default)
    {
        var hdr = new byte[4];
        if (!await ReadExactAsync(stream, hdr, 4, ct).ConfigureAwait(false)) return null;
        uint len = (uint)(hdr[0] | (hdr[1] << 8) | (hdr[2] << 16) | (hdr[3] << 24));
        if (len == 0 || len > MaxFrameBytes) return null;
        var payload = new byte[len];
        if (!await ReadExactAsync(stream, payload, (int)len, ct).ConfigureAwait(false)) return null;
        return JsonNode.Parse(payload) as JsonObject;
    }

    private static bool ReadExact(Stream stream, byte[] buf, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int n = stream.Read(buf, offset, count - offset);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buf, int count, CancellationToken ct)
    {
        int offset = 0;
        while (offset < count)
        {
            int n = await stream.ReadAsync(buf.AsMemory(offset, count - offset), ct).ConfigureAwait(false);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    private async Task WriteFrameAsync(Stream stream, JsonNode message, CancellationToken ct)
    {
        byte[] frame = EncodeFrame(message);
        await _writeSem.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(frame, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeSem.Release();
        }
    }

    // ── Background Reader (true overlapped full-duplex async I/O) ───
    private async Task ReadLoopAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        try
        {
            while (_running && !ct.IsCancellationRequested)
            {
                var msg = await ReadFrameRawAsync(pipe, ct).ConfigureAwait(false);
                if (msg == null) break;
                HandleMessage(msg);
            }
        }
        catch { }
        finally
        {
            bool wasRunning = _running;
            _running = false;
            _linkSubscribed = false;
            ClearLinkSamples();
            FailAllPending("BlueCaster IPC disconnected");
            if (ReferenceEquals(_pipe, pipe))
            {
                _pipe = null;
                try { pipe.Dispose(); } catch { }
            }
            if (wasRunning) Disconnected?.Invoke();
        }
    }

    private void HandleMessage(JsonObject msg)
    {
        string? type = msg["type"]?.GetValue<string>();
        switch (type)
        {
            case "response":
            {
                long id = msg["id"]?.GetValue<long>() ?? -1;
                if (_pending.TryRemove(id, out var tcs))
                    tcs.TrySetResult(msg);
                break;
            }
            case "snapshot":
            {
                _rev = msg["rev"]?.GetValue<long>() ?? _rev;
                if (msg["state"] is JsonObject st)
                {
                    ApplySnapshot(st);
                    SyncLinkSubscription();
                    StateChanged?.Invoke();
                }
                break;
            }
            case "event":
            {
                long rev = msg["rev"]?.GetValue<long>() ?? _rev;
                if (msg["event"] is not JsonObject ev) break;
                string? kind = ev["kind"]?.GetValue<string>();
                if (kind == "bye")
                {
                    _running = false;
                    return;
                }
                if (kind == "rfcomm_data")
                {
                    if (ev["value"] is JsonObject v)
                    {
                        int cid = v["channel_id"]?.GetValue<int>() ?? -1;
                        string? b64 = v["data"]?.GetValue<string>();
                        if (cid >= 0 && !string.IsNullOrEmpty(b64))
                        {
                            try { RfcommDataReceived?.Invoke(cid, Convert.FromBase64String(b64)); } catch { }
                        }
                    }
                    return;
                }
                if (kind == "rfcomm_closed")
                {
                    if (ev["value"] is JsonObject v)
                    {
                        int cid = v["channel_id"]?.GetValue<int>() ?? -1;
                        string reason = v["reason"]?.GetValue<string>() ?? "remote";
                        if (cid >= 0)
                        {
                            _openRfcommChannels.TryRemove(cid, out _);
                            RfcommClosed?.Invoke(cid, reason);
                        }
                    }
                    return;
                }
                if (kind == "media_button")
                {
                    if (ev["value"] is JsonObject v)
                    {
                        string btn = v["button"]?.GetValue<string>() ?? "";
                        bool pressed = v["pressed"]?.GetValue<bool>() ?? false;
                        if (!string.IsNullOrEmpty(btn)) MediaButtonEvent?.Invoke(btn, pressed);
                    }
                    return;
                }
                if (kind == "link")
                {
                    if (ev["value"] is JsonObject v)
                        HandleLinkSample(v);
                    return;
                }

                // State event: check revision continuity
                bool gap = rev > _rev + 1;
                _rev = rev;
                if (ApplyEvent(kind, ev["value"]))
                {
                    SyncLinkSubscription();
                    StateChanged?.Invoke();
                }
                if (gap) _ = RefreshSnapshotAsync();
                break;
            }
        }
    }

    private void HandleLinkSample(JsonObject v)
    {
        var sample = new BcLinkSample
        {
            BytesPerSecond = v["bytes_per_second"]?.GetValue<double>() ?? 0,
            Dropped = v["dropped"]?.GetValue<long>() ?? 0,
            CaptureDropped = v["capture_dropped"]?.GetValue<long>() ?? 0,
            Airtime = v["airtime"]?.GetValue<double>() ?? 0,
            QueueMs = v["queue_ms"]?.GetValue<int>() ?? 0,
            Rssi = v["rssi"]?.GetValue<int>(),
        };

        BcLinkQuality? q;
        lock (_linkLock)
        {
            _linkSamples.Add(sample);
            if (_linkSamples.Count > 40)
                _linkSamples.RemoveAt(0);
            q = ComputeLinkQualityLocked();
            _latestLinkQuality = q;
        }
        if (q != null) LinkUpdated?.Invoke();
    }

    /// <summary>Matches BlueCaster ui_model::view::stream::link_quality exactly.</summary>
    private BcLinkQuality? ComputeLinkQualityLocked()
    {
        if (_linkSamples.Count == 0) return null;
        var last = _linkSamples[^1];
        if (last.BytesPerSecond <= 0.0 && last.Rssi == null) return null;

        int level = 4;
        var old = _linkSamples[Math.Max(0, _linkSamples.Count - 40)];
        long dropped = Math.Max(0, last.Dropped - old.Dropped);
        if (dropped > 5) level = Math.Min(level, 1);
        else if (dropped > 0) level = Math.Min(level, 2);

        int qStart = Math.Max(0, _linkSamples.Count - 16);
        int maxQueue = 0;
        for (int i = qStart; i < _linkSamples.Count; i++)
            if (_linkSamples[i].QueueMs > maxQueue) maxQueue = _linkSamples[i].QueueMs;
        if (maxQueue >= 150) level = Math.Min(level, 2);
        else if (maxQueue >= 75) level = Math.Min(level, 3);

        if (last.Airtime > 0.8) level = Math.Min(level, 2);

        bool linkGood = level >= 3;
        bool pcBusy = linkGood && last.CaptureDropped > old.CaptureDropped;
        string status = pcBusy ? "pc_busy" : (linkGood ? "good" : (level == 2 ? "fair" : "poor"));
        int liveKbps = (int)Math.Round(last.BytesPerSecond * 8.0 / 1000.0);
        return new BcLinkQuality(level, status, liveKbps, last.Rssi, maxQueue, last.Airtime);
    }

    private void ClearLinkSamples()
    {
        lock (_linkLock)
        {
            _linkSamples.Clear();
            _latestLinkQuality = null;
        }
    }

    private void SyncLinkSubscription()
    {
        if (!IsConnected) return;
        bool wantLink = Snapshot.Stream.State == "streaming";
        if (!wantLink) ClearLinkSamples();
        if (wantLink != _linkSubscribed)
        {
            _linkSubscribed = wantLink;
            _ = SubscribeLinkAsync(wantLink);
        }
    }

    // ── State Parsing ───────────────────────────────────────────────
    public void ApplySnapshot(JsonObject st)
    {
        var snap = new BcSnapshot();
        ParseAdapterInto(st["adapter"], snap);
        snap.Devices = ParseDevices(st["devices"]);
        snap.Profiles = ParseProfiles(st["profiles"]);
        snap.ActiveProfile = st["active_profile"]?.GetValue<string>();
        snap.Stream = ParseStreamStatus(st["stream"]);
        if (st["settings"] is JsonObject sets)
        {
            snap.SettingsRaw = (JsonObject)sets.DeepClone();
            snap.AutoCodec = sets["auto_codec"]?.GetValue<bool>() ?? false;
        }
        lock (_stateLock) _state = snap;
    }

    private bool ApplyEvent(string? kind, JsonNode? value)
    {
        lock (_stateLock)
        {
            switch (kind)
            {
                case "adapter":
                    ParseAdapterInto(value, _state);
                    return true;
                case "devices":
                    _state.Devices = ParseDevices(value);
                    return true;
                case "stream":
                    _state.Stream = ParseStreamStatus(value);
                    return true;
                case "profiles":
                    if (value is JsonObject p)
                    {
                        _state.Profiles = ParseProfiles(p["profiles"]);
                        _state.ActiveProfile = p["active_profile"]?.GetValue<string>();
                        return true;
                    }
                    return false;
                case "settings":
                    if (value is JsonObject sets)
                    {
                        _state.SettingsRaw = (JsonObject)sets.DeepClone();
                        _state.AutoCodec = sets["auto_codec"]?.GetValue<bool>() ?? false;
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }
    }

    private static void ParseAdapterInto(JsonNode? node, BcSnapshot target)
    {
        if (node is not JsonObject a) return;
        target.AdapterStatus = a["status"]?.GetValue<string>() ?? "stopped";
        if (a["active"] is JsonObject act)
            target.ActiveAdapterName = act["windows_name"]?.GetValue<string>() ?? act["display_name"]?.GetValue<string>();
        else if (a["adapters"] is JsonArray list)
        {
            string? picked = null;
            foreach (var it in list)
            {
                if (it is not JsonObject ad) continue;
                if (string.Equals(ad["driver"]?.GetValue<string>(), "winusb", StringComparison.OrdinalIgnoreCase))
                {
                    picked = ad["display_name"]?.GetValue<string>() ?? ad["windows_name"]?.GetValue<string>();
                    break;
                }
            }
            target.ActiveAdapterName = picked;
        }
        else
            target.ActiveAdapterName = null;
    }

    private static List<BcDevice> ParseDevices(JsonNode? node)
    {
        var list = new List<BcDevice>();
        if (node is not JsonArray arr) return list;
        foreach (var item in arr)
        {
            if (item is not JsonObject d) continue;
            var codecs = new List<string>();
            if (d["codecs"] is JsonArray ca)
                foreach (var c in ca) if (c?.GetValue<string>() is string cs) codecs.Add(cs);
            var caps = new List<BcCodecCap>();
            if (d["codec_caps"] is JsonArray cca)
            {
                foreach (var c in cca)
                {
                    if (c is not JsonObject co) continue;
                    var rates = new List<int>();
                    if (co["sample_rates"] is JsonArray ra)
                        foreach (var r in ra) if (r != null) rates.Add(r.GetValue<int>());
                    var depths = new List<int>();
                    if (co["bit_depths"] is JsonArray da)
                        foreach (var dp in da) if (dp != null) depths.Add(dp.GetValue<int>());
                    caps.Add(new BcCodecCap
                    {
                        Codec = co["codec"]?.GetValue<string>() ?? "",
                        SampleRates = rates,
                        BitDepths = depths,
                        MaxBitrate = co["max_bitrate"]?.GetValue<int>() ?? 0,
                        Lhdcv5LowLatency = co["lhdcv5_low_latency"]?.GetValue<bool>() ?? false,
                    });
                }
            }
            list.Add(new BcDevice
            {
                Address = (d["address"]?.GetValue<string>() ?? "").ToUpperInvariant(),
                Name = d["name"]?.GetValue<string>() ?? "",
                Saved = d["saved"]?.GetValue<bool>() ?? false,
                Audio = d["audio"]?.GetValue<bool>() ?? true,
                LeAudio = d["le_audio"]?.GetValue<bool>() ?? false,
                Codecs = codecs,
                CodecCaps = caps,
            });
        }
        return list;
    }

    private static List<BcProfileSummary> ParseProfiles(JsonNode? node)
    {
        var list = new List<BcProfileSummary>();
        if (node is not JsonArray arr) return list;
        foreach (var item in arr)
        {
            if (item is not JsonObject p) continue;
            list.Add(new BcProfileSummary
            {
                Name = p["name"]?.GetValue<string>() ?? "",
                DeviceAddress = (p["device_address"]?.GetValue<string>() ?? "").ToUpperInvariant(),
                DeviceName = p["device_name"]?.GetValue<string>() ?? "",
                Codec = p["codec"]?.GetValue<string>() ?? "auto",
                Quality = p["quality"]?.GetValue<string>() ?? "hq",
                Abr = p["abr"]?.GetValue<bool>() ?? false,
                Lhdcv5LowLatency = p["lhdcv5_low_latency"]?.GetValue<bool>() ?? false,
                SampleRate = p["sample_rate"]?.GetValue<int>() ?? 0,
                BitDepth = p["bit_depth"]?.GetValue<int>() ?? 0,
                HeadsetMic = p["headset_mic"]?.GetValue<string>() ?? "off",
                MicMuted = p["mic_muted"]?.GetValue<bool>() ?? false,
                MicDeviceId = p["mic_device_id"]?.GetValue<string>() ?? "",
                MediaEqEnabled = (p["media_eq"] as JsonObject)?["enabled"]?.GetValue<bool>() ?? false,
                LeAudio = p["le_audio"]?.GetValue<bool>() ?? false,
                Raw = (JsonObject)p.DeepClone(),
            });
        }
        return list;
    }

    private static BcStreamStatus ParseStreamStatus(JsonNode? node)
    {
        if (node is not JsonObject s) return new BcStreamStatus();
        BcStreamInfo? info = null;
        if (s["info"] is JsonObject i)
        {
            info = new BcStreamInfo
            {
                Codec = i["codec"]?.GetValue<string>() ?? "",
                BitrateKbps = i["bitrate_kbps"]?.GetValue<int>() ?? 0,
                SampleRate = i["sample_rate"]?.GetValue<int>() ?? 0,
                Channels = i["channels"]?.GetValue<int>() ?? 2,
                Bits = i["bits"]?.GetValue<int>() ?? 0,
                RequestedCodec = i["requested_codec"]?.GetValue<string>(),
                RequestedInUse = i["requested_in_use"]?.GetValue<bool>() ?? true,
                Abr = i["abr"]?.GetValue<bool>() ?? false,
                BitrateCapped = i["bitrate_capped"]?.GetValue<bool>() ?? false,
                HiResSet = i["hi_res_set"]?.GetValue<bool>() ?? false,
                LowLatency = i["low_latency"]?.GetValue<bool>() ?? false,
            };
        }
        string? voiceCodec = null;
        int voiceRate = 0;
        string? voiceLink = null;
        if (s["voice"] is JsonObject vo)
        {
            voiceCodec = vo["codec"]?.GetValue<string>();
            voiceRate = vo["rate"]?.GetValue<int>() ?? 0;
            voiceLink = vo["link"]?.GetValue<string>();
        }
        return new BcStreamStatus
        {
            State = s["state"]?.GetValue<string>() ?? "idle",
            Profile = s["profile"]?.GetValue<string>(),
            Info = info,
            Volume = s["volume"]?.GetValue<int>(),
            Battery = s["battery"]?.GetValue<int>(),
            SlowLink = s["slow_link"]?.GetValue<int>(),
            VoiceCodec = voiceCodec,
            VoiceRate = voiceRate,
            VoiceLink = voiceLink,
        };
    }

    // ── RPC Request / Response ──────────────────────────────────────
    public async Task<(JsonNode? Result, string? ErrorCode)> RequestAsync(
        string method, JsonObject? @params = null, int timeoutMs = 8000)
    {
        var pipe = _pipe;
        if (!IsConnected || pipe == null) return (null, "ipc.not_connected");
        long id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        var req = new JsonObject
        {
            ["type"] = "request",
            ["id"] = id,
            ["method"] = method,
        };
        if (@params != null) req["params"] = @params;

        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            using var reg = cts.Token.Register(() => tcs.TrySetCanceled());
            await WriteFrameAsync(pipe, req, cts.Token).ConfigureAwait(false);
            var resp = await tcs.Task.ConfigureAwait(false);
            if (resp["error"] is JsonObject err)
                return (null, err["code"]?.GetValue<string>() ?? "ipc.error");
            return (resp["result"], null);
        }
        catch (OperationCanceledException)
        {
            _pending.TryRemove(id, out _);
            return (null, "ipc.timeout");
        }
        catch (Exception)
        {
            _pending.TryRemove(id, out _);
            return (null, "ipc.io_error");
        }
    }

    public async Task RefreshSnapshotAsync()
    {
        var (res, err) = await RequestAsync("state.snapshot").ConfigureAwait(false);
        if (err == null && res is JsonObject st)
        {
            ApplySnapshot(st);
            StateChanged?.Invoke();
        }
    }

    public BcDevice? FindDeviceForMac(string? mac, bool leAudio = false)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        string norm = NormalizeMac(mac);
        return Snapshot.Devices.FirstOrDefault(d => d.LeAudio == leAudio && NormalizeMac(d.Address) == norm);
    }

    public BcProfileSummary? FindLeProfileForDevice(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        string norm = NormalizeMac(mac);
        return Snapshot.Profiles.FirstOrDefault(p => p.LeAudio && NormalizeMac(p.DeviceAddress) == norm);
    }

    /// <summary>
    /// Returns only the codecs actually discovered by BlueCaster for this device (matching BlueCaster's
    /// own codec dropdown: e.g. Auto, LHDC V5, AAC, SBC XQ, SBC — plus LC3/LC3 LL if LE Audio is paired).
    /// </summary>
    public CodecOption[] GetAvailableCodecOptions(string? mac, string? ensureKey = null)
    {
        var classicDev = FindDeviceForMac(mac, leAudio: false);
        var leDev = FindDeviceForMac(mac, leAudio: true);
        var leProf = FindLeProfileForDevice(mac);
        bool hasLe = leDev != null || leProf != null;

        var discovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (classicDev != null)
        {
            foreach (var c in classicDev.Codecs)
                if (!string.IsNullOrWhiteSpace(c)) discovered.Add(c.Trim().ToLowerInvariant());
            foreach (var cap in classicDev.CodecCaps)
                if (!string.IsNullOrWhiteSpace(cap.Codec)) discovered.Add(cap.Codec.Trim().ToLowerInvariant());
        }

        if (discovered.Count == 0 && !hasLe)
            return KnownCodecs.Where(c => c.Key is not ("lc3" or "lc3_ll")).ToArray();

        var result = new List<CodecOption> { new("auto", "Auto") };
        foreach (var opt in KnownCodecs)
        {
            if (opt.Key == "auto" || opt.Key is "lc3" or "lc3_ll") continue;
            if (discovered.Contains(opt.Key))
                result.Add(opt);
        }
        // Include any extra vendor codec key reported by BlueCaster that isn't in KnownCodecs
        foreach (var raw in discovered)
        {
            if (!result.Any(o => o.Key.Equals(raw, StringComparison.OrdinalIgnoreCase)))
                result.Add(new CodecOption(raw, FormatCodecDisplay(raw)));
        }
        if (hasLe)
        {
            result.Add(new CodecOption("lc3", "LC3 (LE Audio)"));
            result.Add(new CodecOption("lc3_ll", "LC3 Low Latency"));
        }
        if (!string.IsNullOrWhiteSpace(ensureKey)
            && !result.Any(o => o.Key.Equals(ensureKey, StringComparison.OrdinalIgnoreCase)))
        {
            result.Insert(1, new CodecOption(ensureKey.ToLowerInvariant(), FormatCodecDisplay(ensureKey)));
        }
        return result.ToArray();
    }

    public BcCodecCap? GetCodecCap(string? mac, string? codecKey)
    {
        if (string.IsNullOrWhiteSpace(codecKey) || codecKey.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return null;
        var dev = FindDeviceForMac(mac, leAudio: false);
        return dev?.CodecCaps.FirstOrDefault(c => c.Codec.Equals(codecKey, StringComparison.OrdinalIgnoreCase));
    }

    // ── Profile & Stream Helpers ────────────────────────────────────
    public BcProfileSummary? FindProfileForDevice(string? mac)
    {
        var snap = Snapshot;
        if (!string.IsNullOrWhiteSpace(mac))
        {
            string norm = NormalizeMac(mac);
            var byMac = snap.Profiles.FirstOrDefault(p => !p.LeAudio && NormalizeMac(p.DeviceAddress) == norm);
            if (byMac != null) return byMac;
        }
        if (!string.IsNullOrEmpty(snap.Stream.Profile))
        {
            var cur = snap.Profiles.FirstOrDefault(p => p.Name == snap.Stream.Profile);
            if (cur != null) return cur;
        }
        if (!string.IsNullOrEmpty(snap.ActiveProfile))
        {
            var act = snap.Profiles.FirstOrDefault(p => p.Name == snap.ActiveProfile);
            if (act != null) return act;
        }
        return snap.Profiles.FirstOrDefault(p => !p.LeAudio && ModelCatalog.IsSupportedName(p.DeviceName))
            ?? snap.Profiles.FirstOrDefault(p => !p.LeAudio);
    }

    public string? StreamingDeviceAddress()
    {
        var snap = Snapshot;
        // Strictly "streaming": during "connecting" A2DP is not established yet and rfcomm.open returns rfcomm.not_connected.
        if (snap.Stream.State != "streaming") return null;
        if (string.IsNullOrEmpty(snap.Stream.Profile)) return null;
        var prof = snap.Profiles.FirstOrDefault(p => p.Name == snap.Stream.Profile);
        if (prof == null || prof.LeAudio) return null;
        return prof.DeviceAddress;
    }

    public bool IsStreamingLeAudio()
    {
        var snap = Snapshot;
        if (snap.Stream.State != "streaming" || string.IsNullOrEmpty(snap.Stream.Profile)) return false;
        return snap.Profiles.FirstOrDefault(p => p.Name == snap.Stream.Profile)?.LeAudio == true;
    }

    public bool IsStreamingDevice(string mac)
    {
        var addr = StreamingDeviceAddress();
        return !string.IsNullOrEmpty(addr) && NormalizeMac(addr) == NormalizeMac(mac);
    }

    public Task<(JsonNode? Result, string? Error)> StartStreamAsync(string profileName) =>
        RequestAsync("stream.start", new JsonObject { ["profile"] = profileName }, timeoutMs: 20000);

    public Task<(JsonNode? Result, string? Error)> StopStreamAsync() =>
        RequestAsync("stream.stop", null, timeoutMs: 10000);

    public Task<(JsonNode? Result, string? Error)> ResyncStreamAsync() =>
        RequestAsync("stream.resync", null, timeoutMs: 6000);

    public Task<(JsonNode? Result, string? Error)> SetVolumeAsync(int volume0To127) =>
        RequestAsync("stream.set_volume", new JsonObject { ["volume"] = Math.Clamp(volume0To127, 0, 127) }, timeoutMs: 4000);

    public static int VolumeToPercent(int avrcp0To127) =>
        Math.Clamp((int)Math.Round(avrcp0To127 * 100.0 / 127.0), 0, 100);

    public static int PercentToVolume(int percent0To100) =>
        Math.Clamp((int)Math.Round(percent0To100 * 127.0 / 100.0), 0, 127);

    public Task<(JsonNode? Result, string? Error)> SubscribeLinkAsync(bool enabled) =>
        RequestAsync("diag.subscribe", new JsonObject { ["logs"] = null, ["link"] = enabled }, timeoutMs: 4000);

    public Task<(JsonNode? Result, string? Error)> SetHeadsetMicAsync(string? profileName, string mode)
    {
        var p = new JsonObject { ["mode"] = mode };
        if (!string.IsNullOrEmpty(profileName)) p["name"] = profileName;
        return RequestAsync("profile.set_headset_mic", p, timeoutMs: 8000);
    }

    public Task<(JsonNode? Result, string? Error)> SetMicMutedAsync(string? profileName, bool muted)
    {
        var p = new JsonObject { ["muted"] = muted };
        if (!string.IsNullOrEmpty(profileName)) p["name"] = profileName;
        return RequestAsync("profile.set_mic_muted", p, timeoutMs: 6000);
    }

    public Task<(JsonNode? Result, string? Error)> SetMediaEqAsync(string? profileName, bool enabled)
    {
        var p = new JsonObject { ["enabled"] = enabled };
        if (!string.IsNullOrEmpty(profileName)) p["name"] = profileName;
        return RequestAsync("profile.set_media_eq", p, timeoutMs: 6000);
    }

    /// <summary>
    /// Returns the existing Classic profile for this MAC, or automatically creates a standard
    /// System Loopback / Auto codec profile in BlueCaster if the device is known without a profile yet.
    /// </summary>
    public async Task<(BcProfileSummary? Profile, string? Error)> EnsureProfileForDeviceAsync(string mac, string? deviceName)
    {
        var existing = FindProfileForDevice(mac);
        if (existing != null && NormalizeMac(existing.DeviceAddress) == NormalizeMac(mac))
            return (existing, null);

        string norm = NormalizeMac(mac);
        var dev = FindDeviceForMac(norm, leAudio: false);
        string name = !string.IsNullOrWhiteSpace(dev?.Name)
            ? dev.Name
            : (!string.IsNullOrWhiteSpace(deviceName) ? deviceName : norm);
        string profName = $"{name} | Auto";
        var taken = new HashSet<string>(Snapshot.Profiles.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        if (taken.Contains(profName)) profName = name;

        var profile = new JsonObject
        {
            ["name"] = profName,
            ["device_address"] = norm,
            ["device_name"] = name,
            ["codec"] = "auto",
            ["quality"] = "hq",
            ["abr"] = false,
            ["lhdcv5_low_latency"] = false,
            ["codec_fallback"] = true,
            ["sample_rate"] = 0,
            ["bit_depth"] = 0,
            ["capture_mode"] = "loopback",
            ["audio_device_id"] = "",
            ["audio_device_name"] = "",
            ["auto_switch_device"] = true,
            ["app_exe"] = "",
            ["app_name"] = "",
            ["volume_sync"] = "auto",
            ["volume_device_id"] = "",
            ["volume_device_name"] = "",
            ["max_media_payload"] = 1023,
            ["le_audio"] = false,
            ["headset_mic"] = "auto",
            ["mic_device_id"] = "",
            ["mic_device_name"] = "",
            ["mic_muted"] = false,
            ["codec_settings"] = new JsonObject(),
        };

        var (_, err) = await RequestAsync("profile.save", new JsonObject
        {
            ["profile"] = profile,
            ["original_name"] = null,
        }).ConfigureAwait(false);
        if (err != null) return (null, err);

        await RefreshSnapshotAsync().ConfigureAwait(false);
        return (FindProfileForDevice(norm), null);
    }

    /// <summary>
    /// Reads remembered per-codec settings from Profile.codec_settings[codec] when switching codecs,
    /// mirroring BlueCaster's own Home codec picker.
    /// </summary>
    public static (string Quality, int SampleRate, int BitDepth, bool Abr, bool LowLatency) ReadCodecSettings(
        BcProfileSummary profile, string codec)
    {
        if (profile.Raw["codec_settings"] is JsonObject csMap
            && csMap[codec] is JsonObject entry)
        {
            return (
                entry["quality"]?.GetValue<string>() ?? "hq",
                entry["sample_rate"]?.GetValue<int>() ?? 0,
                entry["bit_depth"]?.GetValue<int>() ?? 0,
                entry["abr"]?.GetValue<bool>() ?? false,
                entry["lhdcv5_low_latency"]?.GetValue<bool>() ?? false
            );
        }
        if (string.Equals(profile.Codec, codec, StringComparison.OrdinalIgnoreCase))
            return (profile.Quality, profile.SampleRate, profile.BitDepth, profile.Abr, profile.Lhdcv5LowLatency);
        return ("hq", 0, 0, false, false);
    }

    /// <summary>
    /// Saves codec/tuning parameters to BlueCaster. When the edited profile is already streaming,
    /// bluecaster-core automatically restarts the stream in place (no redundant stream.start call!).
    /// </summary>
    public async Task<string?> ApplyCodecSettingsAsync(
        BcProfileSummary profile,
        string codec,
        string quality,
        int sampleRate,
        int bitDepth,
        bool abr,
        bool lhdcv5LowLatency,
        bool startIfIdle = false)
    {
        var snap = Snapshot;
        // Toggle global auto_codec only when needed (preserving all other Settings fields).
        if (codec != "auto" && snap.AutoCodec && snap.SettingsRaw != null)
        {
            var updatedSettings = (JsonObject)snap.SettingsRaw.DeepClone();
            updatedSettings["auto_codec"] = false;
            var (_, setErr) = await RequestAsync("settings.set", new JsonObject { ["settings"] = updatedSettings }).ConfigureAwait(false);
            if (setErr != null) return setErr;
        }
        else if (codec == "auto" && !snap.AutoCodec && snap.SettingsRaw != null)
        {
            var updatedSettings = (JsonObject)snap.SettingsRaw.DeepClone();
            updatedSettings["auto_codec"] = true;
            var (_, setErr) = await RequestAsync("settings.set", new JsonObject { ["settings"] = updatedSettings }).ConfigureAwait(false);
            if (setErr != null) return setErr;
        }

        // Preserve every unknown field in Profile by cloning the latest Raw JSON from snapshot
        var edited = (JsonObject)profile.Raw.DeepClone();
        if (edited["codec_settings"] is not JsonObject csMap)
        {
            csMap = new JsonObject();
            edited["codec_settings"] = csMap;
        }
        // Remember previous codec's settings before switching away
        if (!string.IsNullOrWhiteSpace(profile.Codec)
            && !string.Equals(profile.Codec, codec, StringComparison.OrdinalIgnoreCase))
        {
            var prevEntry = csMap[profile.Codec] is JsonObject prev ? (JsonObject)prev.DeepClone() : new JsonObject();
            prevEntry["quality"] = profile.Quality;
            prevEntry["sample_rate"] = profile.SampleRate;
            prevEntry["bit_depth"] = profile.BitDepth;
            prevEntry["abr"] = profile.Abr;
            prevEntry["lhdcv5_low_latency"] = profile.Lhdcv5LowLatency;
            csMap[profile.Codec] = prevEntry;
        }

        edited["codec"] = codec;
        edited["quality"] = quality;
        edited["sample_rate"] = sampleRate;
        edited["bit_depth"] = bitDepth;
        edited["abr"] = abr;
        edited["lhdcv5_low_latency"] = lhdcv5LowLatency;

        if (codec != "auto")
        {
            var entry = csMap[codec] is JsonObject existing ? (JsonObject)existing.DeepClone() : new JsonObject();
            entry["quality"] = quality;
            entry["sample_rate"] = sampleRate;
            entry["bit_depth"] = bitDepth;
            entry["abr"] = abr;
            entry["lhdcv5_low_latency"] = lhdcv5LowLatency;
            csMap[codec] = entry;
        }

        var (_, saveErr) = await RequestAsync("profile.save", new JsonObject
        {
            ["profile"] = edited,
            ["original_name"] = profile.Name,
        }).ConfigureAwait(false);
        if (saveErr != null) return saveErr;

        // If idle and caller wants immediate playback, start the stream.
        // If already streaming this profile, bluecaster-core restarts cleanly on profile.save.
        if (startIfIdle && snap.Stream.State != "streaming" && snap.Stream.State != "connecting")
        {
            var (_, startErr) = await StartStreamAsync(profile.Name).ConfigureAwait(false);
            return startErr;
        }
        return null;
    }

    // ── RFCOMM Passthrough (docs/integration.md#rfcomm-passthrough) ─
    public async Task<(int ChannelId, int Mtu, string? Error)> OpenRfcommAsync(string address, string uuid)
    {
        if (!SupportsRfcomm) return (-1, 0, "rfcomm.unsupported");
        // BlueCaster docs: wait at least 25 s for rfcomm.open
        var (res, err) = await RequestAsync("rfcomm.open", new JsonObject
        {
            ["address"] = NormalizeMac(address),
            ["uuid"] = uuid,
        }, timeoutMs: 26000).ConfigureAwait(false);
        if (err != null || res is not JsonObject obj) return (-1, 0, err ?? "rfcomm.open_failed");
        int cid = obj["channel_id"]?.GetValue<int>() ?? -1;
        int mtu = obj["mtu"]?.GetValue<int>() ?? 256;
        if (cid >= 0) _openRfcommChannels[cid] = 1;
        return cid >= 0 ? (cid, mtu, null) : (-1, 0, "rfcomm.open_failed");
    }

    public async Task<string?> SendRfcommAsync(int channelId, byte[] data)
    {
        var (_, err) = await RequestAsync("rfcomm.send", new JsonObject
        {
            ["channel_id"] = channelId,
            ["data"] = Convert.ToBase64String(data),
        }, timeoutMs: 8000).ConfigureAwait(false);
        return err;
    }

    public async Task CloseRfcommAsync(int channelId)
    {
        _openRfcommChannels.TryRemove(channelId, out _);
        if (!IsConnected) return;
        await RequestAsync("rfcomm.close", new JsonObject { ["channel_id"] = channelId }, timeoutMs: 4000).ConfigureAwait(false);
    }

    public async Task CloseAllRfcommAsync()
    {
        var ids = _openRfcommChannels.Keys.ToArray();
        foreach (int cid in ids)
            await CloseRfcommAsync(cid).ConfigureAwait(false);
    }

    public static bool IsHiResCodec(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec)) return false;
        string c = codec.Trim().ToLowerInvariant();
        return c.Contains("lhdc") || c.Contains("ldac") || c.Contains("aptx hd") || c.Contains("aptxhd")
            || c.Contains("aptx adaptive") || c.Contains("aptxad") || c.Contains("lossless");
    }

    public static string NormalizeMac(string mac)
    {
        var hex = mac.Replace(":", "").Replace("-", "").Trim().ToUpperInvariant();
        if (hex.Length != 12) return mac.Trim().ToUpperInvariant();
        return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    public static string FormatCodecDisplay(string codec) => codec.ToLowerInvariant() switch
    {
        "lhdcv5"     => "LHDC V5",
        "ldac"       => "LDAC",
        "aptxad"     => "aptX Adaptive",
        "aptxhd"     => "aptX HD",
        "aptxll"     => "aptX LL",
        "aptx"       => "aptX",
        "aac"        => "AAC",
        "sbcxq"      => "SBC XQ",
        "sbc"        => "SBC",
        "opus"       => "Opus",
        "opus05"     => "Opus 05",
        "ssc"        => "SSC",
        "lc3"        => "LC3 (LE Audio)",
        "lc3_ll"     => "LC3 Low Latency",
        "auto"       => "Auto",
        _            => codec.ToUpperInvariant(),
    };

    public static CodecOption[] QualitiesForCodec(string codec) => codec.ToLowerInvariant() switch
    {
        "lhdcv5" => new[]
        {
            new CodecOption("hq",  "HQ (1000 kbps)"),
            new CodecOption("mhq", "MHQ (900 kbps)"),
            new CodecOption("sq",  "SQ (500 kbps)"),
            new CodecOption("mq",  "MQ (400 kbps)"),
        },
        "ldac" => new[]
        {
            new CodecOption("hq", "HQ (990 kbps)"),
            new CodecOption("sq", "SQ (660 kbps)"),
            new CodecOption("mq", "MQ (330 kbps)"),
        },
        "aptxad" => new[]
        {
            new CodecOption("hq", "HQ (High Quality)"),
            new CodecOption("ll", "LL (Low Latency)"),
        },
        "lc3" or "lc3_ll" => new[]
        {
            new CodecOption("hq", "LE Audio (LC3)"),
        },
        _ => new[]
        {
            new CodecOption("hq", "HQ (Max Bitrate)"),
        }
    };

    private void FailAllPending(string reason)
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var tcs))
                tcs.TrySetCanceled();
        }
    }

    public void Disconnect()
    {
        _running = false;
        _linkSubscribed = false;
        ClearLinkSamples();
        _openRfcommChannels.Clear();
        try { _ioCts?.Cancel(); } catch { }
        try { _ioCts?.Dispose(); } catch { }
        _ioCts = null;
        FailAllPending("Disconnected");
        try { _pipe?.Dispose(); } catch { }
        _pipe = null;
    }

    public void Dispose() => Disconnect();

    // ── Win32 P/Invoke (no external packages needed) ────────────────
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_WRITE_DATA = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint SECURITY_SQOS_PRESENT = 0x00100000;
    private const uint SECURITY_IDENTIFICATION = 0x00010000;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenUser = 1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation,
        uint tokenInformationLength, out uint returnLength);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr stringSid);
}
