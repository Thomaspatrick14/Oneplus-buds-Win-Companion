using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace OnePlusBuds4;

/// <summary>Raw SOCKADDR_BTH endpoint for an RFCOMM channel (mirrors Python's winsock connect).</summary>
internal sealed class BtEndPoint : EndPoint
{
    private readonly ulong _addr;
    private readonly int _port;
    public BtEndPoint(ulong addr, int port) { _addr = addr; _port = port; }
    public override AddressFamily AddressFamily => (AddressFamily)32; // AF_BTH

    public override SocketAddress Serialize()
    {
        var sa = new SocketAddress((AddressFamily)32, 30); // SOCKADDR_BTH = 30 bytes
        for (int i = 0; i < 8; i++) sa[2 + i] = (byte)((_addr >> (8 * i)) & 0xFF); // BTH_ADDR (LE)
        sa[26] = (byte)(_port & 0xFF);          // port (RFCOMM channel), ULONG LE
        sa[27] = (byte)((_port >> 8) & 0xFF);
        return sa;
    }

    public override EndPoint Create(SocketAddress socketAddress) => this;

    public static ulong ParseMac(string mac)
    {
        var hex = mac.Replace(":", "").Replace("-", "").Trim();
        return Convert.ToUInt64(hex, 16);
    }
}

/// <summary>
/// Persistent RFCOMM connection to OnePlus Buds / OPPO Enco (Bluetooth Classic, channel 15).
/// Protocol verified against HeyMelody 17.6.5.
/// </summary>
public partial class BudsConnection : IDisposable
{
    public const int CHANNEL = 15;

    public static bool IsSupportedName(string name) => ModelCatalog.IsSupportedName(name);

    public static class FeatureId
    {
        public const byte WearDetection    = 0x04;
        public const byte GameMode         = 0x06;
        public const byte VocalEnhance     = 0x09;
        public const byte GoldenSound      = 0x0B;
        public const byte PersonalAnc      = 0x0C;
        public const byte DoubleTapCamera  = 0x0D;
        public const byte ZenMode          = 0x0F;
        public const byte DualConnection   = 0x11;
        public const byte LostReminder     = 0x16;
        public const byte HiResAudio       = 0x18;
        public const byte VoiceCommand     = 0x19;
        public const byte WindNoise        = 0x1A;
        public const byte SpatialSwitch    = 0x1B;
        public const byte AutoVolume       = 0x1C;
        public const byte BassWave         = 0x1D;
        public const byte GameSoundSwitch  = 0x27;
        public const byte GameModeMain     = 0x28;
        public const byte SpeechPerception = 0x32;
        public const byte VirtualBass      = 0x36;
        public const byte SwiftPair        = 0x37;
        public const byte SleepDetection   = 0x3A;
        public const byte HeadMotion       = 0x3B;
        public const byte GmnVoiceAssist   = 0x3D;

        public static string Name(byte id) => id switch
        {
            WearDetection    => "In-ear detection",
            GameMode or GameModeMain => "Game Mode",
            VocalEnhance     => "Vocal enhance",
            GoldenSound      => "Golden Sound",
            PersonalAnc      => "Personalized ANC",
            DoubleTapCamera  => "Camera control",
            ZenMode          => "Zen Mode Air",
            DualConnection   => "Dual connection",
            LostReminder     => "Fall detection",
            HiResAudio       => "Hi-Res Audio",
            VoiceCommand     => "Voice commands",
            WindNoise        => "Wind noise reduction",
            SpatialSwitch    => "Spatial Audio",
            AutoVolume       => "Auto volume",
            BassWave         => "BassWave",
            GameSoundSwitch  => "Game sound effects",
            SpeechPerception => "Conversation awareness",
            VirtualBass      => "Virtual bass",
            SwiftPair        => "Swift Pair",
            SleepDetection   => "Sleep detection",
            HeadMotion       => "Head motion",
            GmnVoiceAssist   => "AI Voice Assistant",
            _                => $"Switch 0x{id:X2}"
        };
    }

    private readonly string _mac;
    private Socket? _sock;
    private BlueCasterClient? _bc;
    private int _bcChannelId = -1;
    private readonly FrameAssembler _bcAssembler = new();
    private readonly object _lock = new();
    private readonly Queue<byte[]> _urgentQueue = new();
    private readonly Queue<byte[]> _sendQueue = new();
    private readonly object _sendQueueLock = new();
    private readonly AutoResetEvent _sendWake = new(false);
    private Thread? _senderThread;
    private volatile bool _senderRun;

    private const AddressFamily AF_BTH = (AddressFamily)32;
    private const ProtocolType BTHPROTO_RFCOMM = (ProtocolType)3;

    public BudsConnection(string mac) => _mac = mac;

    public string Mac => _mac;
    public bool IsUsingBlueCaster => _bc != null && _bcChannelId >= 0;
    public bool IsConnected => (_sock?.Connected ?? false) || (_bc?.IsConnected == true && _bcChannelId >= 0);

    /// <summary>List paired Bluetooth audio devices from the Windows registry as (name, MAC).</summary>
    public static List<(string Name, string Mac)> PairedDevices()
    {
        var list = new List<(string, string)>();
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices");
            if (key == null) return list;
            foreach (var sub in key.GetSubKeyNames())
            {
                if (sub.Length != 12) continue;
                string pretty = string.Join(":", Enumerable.Range(0, 6)
                    .Select(i => sub.Substring(i * 2, 2).ToUpperInvariant()));
                string name = pretty;
                using (var dk = key.OpenSubKey(sub))
                {
                    var nm = dk?.GetValue("Name");
                    if (nm is byte[] b) name = Encoding.UTF8.GetString(b).TrimEnd('\0');
                    else if (nm is string sx) name = sx;
                }
                list.Add((name, pretty));
            }
        }
        catch { }
        return list;
    }

    // ── Generic AA frame builder (LEB128 length for >=128-byte packets) ─
    public static byte[] Build(ushort cmd, byte[]? payload = null, byte seq = 0)
    {
        payload ??= Array.Empty<byte>();
        int plen = payload.Length;
        int bodyLen = 7 + plen;
        var hdr = new List<byte>(4) { 0xAA };
        int rem = bodyLen;
        do
        {
            byte b = (byte)(rem & 0x7F);
            rem >>= 7;
            if (rem != 0) b |= 0x80;
            hdr.Add(b);
        } while (rem != 0);

        var frame = new byte[hdr.Count + bodyLen];
        for (int i = 0; i < hdr.Count; i++) frame[i] = hdr[i];
        int o = hdr.Count;
        frame[o]     = 0x00;
        frame[o + 1] = 0x00;
        frame[o + 2] = (byte)(cmd & 0xFF);
        frame[o + 3] = (byte)((cmd >> 8) & 0xFF);
        frame[o + 4] = seq;
        frame[o + 5] = (byte)(plen & 0xFF);
        frame[o + 6] = (byte)((plen >> 8) & 0xFF);
        if (plen > 0) Buffer.BlockCopy(payload, 0, frame, o + 7, plen);
        return frame;
    }

    /// <summary>
    /// Stateful AA-protocol stream framer supporting LEB128 body lengths (>127 bytes)
    /// and multi-part fragmented replies (body[0] = 0x01 first, 0x02 middle, 0x03 last).
    /// Emits normalized frames [0xAA, lenByte, 0x00, 0x00, cmdLo, cmdHi, seq, plenLo, plenHi, payload...].
    /// </summary>
    public sealed class FrameAssembler
    {
        private readonly List<byte> _buf = new();
        private readonly List<byte> _pieces = new();
        private const int MaxLength = 4096;

        public void Reset()
        {
            _buf.Clear();
            _pieces.Clear();
        }

        public List<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++) _buf.Add(data[i]);
            var outFrames = new List<byte[]>();
            while (true)
            {
                int start = _buf.IndexOf(0xAA);
                if (start < 0) { _buf.Clear(); return outFrames; }
                if (start > 0) _buf.RemoveRange(0, start);
                if (!TryReadLeb128(_buf, out int length, out int headerLen)) return outFrames;
                if (length < 2 || length > MaxLength)
                {
                    _buf.RemoveAt(0);
                    continue;
                }
                int total = headerLen + length;
                if (_buf.Count < total) return outFrames;
                var body = _buf.GetRange(headerLen, length);
                _buf.RemoveRange(0, total);

                byte flag = body[0];
                if (flag == 0x00)
                {
                    if (body.Count >= 2)
                    {
                        var norm = new byte[4 + body.Count - 2];
                        norm[0] = 0xAA;
                        norm[1] = (byte)Math.Min(255, body.Count);
                        norm[2] = 0x00;
                        norm[3] = 0x00;
                        body.CopyTo(2, norm, 4, body.Count - 2);
                        outFrames.Add(norm);
                    }
                }
                else if (flag is 0x01 or 0x02 or 0x03)
                {
                    if (flag == 0x01) _pieces.Clear();
                    for (int k = 3; k < body.Count; k++) _pieces.Add(body[k]);
                    if (flag == 0x03 && _pieces.Count > 0)
                    {
                        var norm = new byte[4 + _pieces.Count];
                        norm[0] = 0xAA;
                        norm[1] = (byte)Math.Min(255, _pieces.Count + 2);
                        norm[2] = 0x00;
                        norm[3] = 0x00;
                        _pieces.CopyTo(0, norm, 4, _pieces.Count);
                        _pieces.Clear();
                        outFrames.Add(norm);
                    }
                }
                else
                {
                    var raw = new byte[2 + body.Count];
                    raw[0] = 0xAA;
                    raw[1] = (byte)Math.Min(255, body.Count);
                    body.CopyTo(0, raw, 2, body.Count);
                    outFrames.Add(raw);
                }
            }
        }

        private static bool TryReadLeb128(List<byte> buf, out int length, out int headerLen)
        {
            length = 0;
            headerLen = 0;
            int limit = Math.Min(buf.Count, 4);
            if (limit < 2) return false;
            for (int i = 1; i < limit; i++)
            {
                byte b = buf[i];
                length |= (b & 0x7F) << (7 * (i - 1));
                if ((b & 0x80) == 0)
                {
                    headerLen = i + 1;
                    return true;
                }
            }
            if (buf.Count >= 4)
            {
                length = int.MaxValue;
                headerLen = 0;
                return true;
            }
            return false;
        }
    }

    // ── Fixed packets ───────────────────────────────────────────────
    static readonly byte[] HELLO    = { 0xAA, 0x07, 0x00, 0x00, 0x00, 0x01, 0x23, 0x00, 0x00, 0x12 };
    static readonly byte[] REGISTER = { 0xAA, 0x0C, 0x00, 0x00, 0x00, 0x85, 0x41, 0x05, 0x00, 0x00, 0xB5, 0x50, 0xA0, 0x69 };

    static readonly byte[] GET_PRODUCT_ID   = Build(0x0103);
    static readonly byte[] GET_CAPABILITIES = Build(0x0100);
    static readonly byte[] GET_FIRMWARE     = Build(0x0105);
    static readonly byte[] BATTERY          = { 0xAA, 0x07, 0x00, 0x00, 0x06, 0x01, 0x25, 0x00, 0x00 };
    static readonly byte[] GET_GESTURES     = Build(0x0108);
    static readonly byte[] GET_WEAR         = Build(0x0109);
    static readonly byte[] GET_ANC_NOW      = Build(0x010C, new byte[] { 0x01, 0x01 });
    static readonly byte[] GET_ANC_AUTO     = Build(0x010C, new byte[] { 0x04, 0x01 });
    static readonly byte[] GET_BW_SWITCH    = GetFeatureSwitches(new[] { FeatureId.BassWave });
    static readonly byte[] GET_EQ           = Build(0x010F);
    static readonly byte[] GET_MULTI_CONN   = Build(0x0112);
    static readonly byte[] GET_HIGH_CODEC   = Build(0x0114);
    static readonly byte[] GET_CUSTOM_EQ    = Build(0x0122);
    static readonly byte[] GET_BW_VALUE     = Build(0x0124);
    static readonly byte[] GET_SPATIAL      = Build(0x012A);
    static readonly byte[] GET_PROMPT_VOL   = Build(0x0130);
    static readonly byte[] GET_HEAD_MOTION  = Build(0x0134);

    // ── Packet builders ─────────────────────────────────────────────
    public static byte[] GetFeatureSwitches(byte[] ids)
    {
        if (ids == null || ids.Length == 0) return GET_BW_SWITCH;
        var pl = new byte[ids.Length + 1];
        pl[0] = (byte)ids.Length;
        Buffer.BlockCopy(ids, 0, pl, 1, ids.Length);
        return Build(0x010D, pl);
    }

    public static byte[] Anc(byte mode) => new byte[] { 0xAA, 0x0A, 0x00, 0x00, 0x04, 0x04, 0x42, 0x03, 0x00, 0x01, 0x01, mode };
    public static byte[] AncMask(ushort mask)
    {
        if (mask <= 0x00FF && (mask == 0x01 || mask == 0x02 || mask == 0x04 || mask == 0x08))
            return Anc((byte)mask);
        return new byte[] { 0xAA, 0x0B, 0x00, 0x00, 0x04, 0x04, 0x42, 0x04, 0x00, 0x01, 0x01, (byte)(mask & 0xFF), (byte)((mask >> 8) & 0xFF) };
    }
    public static byte[] AncLevel(byte hi) => AncMask(hi);
    public static byte[] AncAdaptive() => AncMask(0x0800);
    public static byte[] AncAdaptiveScope(ushort mask) => AncMask(mask);
    public static byte[] Eq(byte preset) => Build(0x0406, new[] { preset });
    public static byte[] BassWave(int value)
    {
        value = Math.Clamp(value, -5, 5);
        return Build(0x041B, new byte[] { 0xFB, 0x05, unchecked((byte)value) });
    }
    public static byte[] Switch(byte feature, bool on) =>
        Build(0x0403, new byte[] { feature, (byte)(on ? 1 : 0) });
    public static byte[] SetGesture(byte side, byte category, byte gestureId, byte actionId) =>
        Build(0x0408, new[] { side, category, gestureId, actionId });
    public static byte[] SetKeyFunction(byte side, byte category, byte gestureId, byte actionId) =>
        Build(0x0401, new[] { (byte)1, category == 6 ? (byte)4 : side, category, gestureId, actionId });
    public static byte[] SetSpatialAudio(byte mode) => Build(0x0422, new[] { mode });
    public static byte[] SetHighAudioCodec(byte codecType = 8, bool hiRes = true, byte allCapability = 0) =>
        Build(0x041A, new byte[] { codecType, (byte)(hiRes ? 1 : 0), allCapability });
    public static byte[] SetPromptVolume(int level) => Build(0x0427, new[] { (byte)Math.Clamp(level, 1, 10) });
    public static byte[] SetHeadMotionType(int type) => Build(0x0431, new[] { (byte)(type == 1 ? 1 : 0) });
    public static byte[] SetFindMode(bool on) => Build(0x0400, new[] { (byte)(on ? 1 : 0) });

    public static byte[]? SetMultiConnectOp(byte op, string mac)
    {
        var parts = mac.Replace('-', ':').Split(':');
        if (parts.Length != 6) return null;
        var pl = new byte[7];
        pl[0] = op;
        for (int i = 0; i < 6; i++)
        {
            if (!byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber, null, out pl[i + 1]))
                return null;
        }
        return Build(0x0429, pl);
    }

    public static readonly int[] EqBands   = { 62, 250, 1000, 4000, 8000, 16000 };
    public static readonly int[] EqBands10 = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

    public static byte[] CustomEq(string name, int[] db, byte op = 1, byte eqId = 0, int[]? bands = null)
    {
        var activeBands = (bands != null && bands.Length > 0) ? bands : EqBands;
        var nameB = Encoding.UTF8.GetBytes(name ?? "");
        if (nameB.Length > 24) nameB = nameB[..24];
        var pl = new List<byte> { op, unchecked((byte)-6), 6, eqId, (byte)nameB.Length };
        pl.AddRange(nameB);
        pl.Add((byte)activeBands.Length);
        for (int i = 0; i < activeBands.Length; i++)
        {
            int f = activeBands[i];
            pl.Add((byte)(f & 0xFF));
            pl.Add((byte)((f >> 8) & 0xFF));
            int g = i < db.Length ? Math.Clamp(db[i], -6, 6) : 0;
            pl.Add(unchecked((byte)g));
        }
        return Build(0x0418, pl.ToArray());
    }

    // ── Connection & notification listener ──────────────────────────
    public event Action<byte[]>? PacketReceived;
    public event Action<byte[]>? PacketSent;
    public event Action? Disconnected;

    private Thread? _reader;
    private volatile bool _readerRun;

    public void Connect()
    {
        lock (_lock)
        {
            StopReader();
            Close();
            var ep = new BtEndPoint(BtEndPoint.ParseMac(_mac), CHANNEL);
            _sock = new Socket(AF_BTH, SocketType.Stream, BTHPROTO_RFCOMM);
            try { _sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); } catch { }

            _sock.Connect(ep);

            _sock.ReceiveTimeout = 1500;
            _sock.SendTimeout = 2000;
            WriteRaw(HELLO); Thread.Sleep(700); DrainQuiet();
            WriteRaw(REGISTER);
        }
        StartSender();
        StartReader();
        Thread.Sleep(600);
    }

    /// <summary>
    /// Connect to OnePlus/OPPO earbuds through BlueCaster's IPC RFCOMM passthrough
    /// (works while BlueCaster owns the USB Bluetooth adapter via WinUSB for LHDC V5 / LDAC).
    /// </summary>
    public void ConnectViaBlueCaster(BlueCasterClient bc, string? preferredUuid = null)
    {
        if (!bc.IsConnected || !bc.SupportsRfcomm)
            throw new InvalidOperationException("BlueCaster RFCOMM passthrough is unavailable");

        lock (_lock)
        {
            StopReader();
            Close();
        }
        // Close any leftover RFCOMM channel owned by this IPC client so the earbuds don't refuse with 0x71.
        try { bc.CloseAllRfcommAsync().Wait(1500); } catch { }

        var uuids = new List<string>();
        if (!string.IsNullOrWhiteSpace(preferredUuid)) uuids.Add(preferredUuid.ToLowerInvariant());
        foreach (var u in BlueCasterClient.HeyMelodyServiceUuids)
            if (!uuids.Contains(u, StringComparer.OrdinalIgnoreCase)) uuids.Add(u);

        int openedId = -1;
        string? lastErr = null;
        foreach (var uuid in uuids)
        {
            var (cid, _, err) = bc.OpenRfcommAsync(_mac, uuid).GetAwaiter().GetResult();
            if (cid < 0 && (err == "rfcomm.busy" || err == "rfcomm.open_failed"))
            {
                // BlueCaster's own startup probe or a just-closed channel may briefly hold the service; retry once.
                Thread.Sleep(err == "rfcomm.busy" ? 1500 : 500);
                (cid, _, err) = bc.OpenRfcommAsync(_mac, uuid).GetAwaiter().GetResult();
            }
            if (cid >= 0) { openedId = cid; break; }
            lastErr = err;
            // Only try alternate UUIDs when the device didn't advertise or refused that specific service UUID.
            if (err != "rfcomm.service_not_found" && err != "rfcomm.open_failed") break;
        }
        if (openedId < 0)
            throw new InvalidOperationException($"BlueCaster rfcomm.open failed ({lastErr ?? "unknown"})");

        lock (_lock)
        {
            _bc = bc;
            _bcChannelId = openedId;
            _bcAssembler.Reset();
            bc.RfcommDataReceived += OnBlueCasterRfcommData;
            bc.RfcommClosed += OnBlueCasterRfcommClosed;
            bc.Disconnected += OnBlueCasterDisconnected;
        }

        Thread.Sleep(300);
        WriteRaw(HELLO);
        Thread.Sleep(350);
        WriteRaw(REGISTER);
        StartSender();
        Thread.Sleep(300);
    }

    private void OnBlueCasterRfcommData(int channelId, byte[] data)
    {
        if (channelId != _bcChannelId) return;
        List<byte[]> frames;
        lock (_bcAssembler) frames = _bcAssembler.Feed(data);
        foreach (var f in frames) PacketReceived?.Invoke(f);
    }

    private void OnBlueCasterRfcommClosed(int channelId, string reason)
    {
        if (channelId != _bcChannelId) return;
        DetachBlueCaster(sendClose: false);
        Disconnected?.Invoke();
    }

    private void OnBlueCasterDisconnected()
    {
        if (_bcChannelId < 0) return;
        DetachBlueCaster(sendClose: false);
        Disconnected?.Invoke();
    }

    private void DetachBlueCaster(bool sendClose)
    {
        BlueCasterClient? bc;
        int cid;
        lock (_lock)
        {
            bc = _bc;
            cid = _bcChannelId;
            _bc = null;
            _bcChannelId = -1;
            _bcAssembler.Reset();
        }
        if (bc != null)
        {
            bc.RfcommDataReceived -= OnBlueCasterRfcommData;
            bc.RfcommClosed -= OnBlueCasterRfcommClosed;
            bc.Disconnected -= OnBlueCasterDisconnected;
            if (sendClose && cid >= 0 && bc.IsConnected)
            {
                try { bc.CloseRfcommAsync(cid).Wait(1500); } catch { }
            }
        }
    }

    private void StartSender()
    {
        StopSender();
        _senderRun = true;
        _senderThread = new Thread(SenderLoop) { IsBackground = true, Name = "BudsSender" };
        _senderThread.Start();
    }

    private void StopSender()
    {
        _senderRun = false;
        lock (_sendQueueLock)
        {
            _urgentQueue.Clear();
            _sendQueue.Clear();
        }
        try { _sendWake.Set(); } catch { }
        _senderThread = null;
    }

    private void SenderLoop()
    {
        while (_senderRun)
        {
            byte[]? next = null;
            bool wasUrgent = false;
            lock (_sendQueueLock)
            {
                if (_urgentQueue.Count > 0) { next = _urgentQueue.Dequeue(); wasUrgent = true; }
                else if (_sendQueue.Count > 0) next = _sendQueue.Dequeue();
            }
            if (next != null)
            {
                try
                {
                    lock (_lock)
                    {
                        if (_sock != null || (_bc != null && _bcChannelId >= 0))
                            WriteRaw(next);
                    }
                }
                catch { }
                // Urgent bud-request replies go out immediately; normal commands pace at 28ms
                if (!wasUrgent) Thread.Sleep(28);
            }
            else
            {
                _sendWake.WaitOne(200);
            }
        }
    }

    public void Send(byte[] packet, bool urgent = false)
    {
        if (!_senderRun)
        {
            lock (_lock)
            {
                if (_sock == null && (_bc == null || _bcChannelId < 0))
                    throw new InvalidOperationException("Not connected");
                WriteRaw(packet);
            }
            return;
        }
        if (!IsConnected) throw new InvalidOperationException("Not connected");
        lock (_sendQueueLock)
        {
            if (urgent) _urgentQueue.Enqueue(packet);
            else _sendQueue.Enqueue(packet);
        }
        _sendWake.Set();
    }

    public void RequestProductId()      => Send(GET_PRODUCT_ID);
    public void RequestCapabilities()   => Send(GET_CAPABILITIES);
    public void RequestFirmware()       => Send(GET_FIRMWARE);
    public void RequestBattery()        => Send(BATTERY);
    public void RequestCustomEqList()   => Send(GET_CUSTOM_EQ);
    public void RequestEqState()        => Send(GET_EQ);
    public void RequestBassWaveValue()  => Send(GET_BW_VALUE);
    public void RequestBassWaveOn()     => Send(GET_BW_SWITCH);
    public void RequestSwitches(byte[] ids) => Send(GetFeatureSwitches(ids));
    public void RequestGestures()       => Send(GET_GESTURES);
    public void RequestWear()           => Send(GET_WEAR);
    public void RequestAncNow()         { Send(GET_ANC_NOW); Send(GET_ANC_AUTO); }
    public void RequestSpatialAudio()   => Send(GET_SPATIAL);
    public void RequestPromptVolume()   => Send(GET_PROMPT_VOL);
    public void RequestHeadMotionType() => Send(GET_HEAD_MOTION);
    public void RequestMultiConnect()   => Send(GET_MULTI_CONN);

    public void RequestFullState(EarbudProfile? profile = null)
    {
        RequestBattery();
        if (profile == null || profile.Noise.IsSupported)
        {
            RequestAncNow();
            RequestAncHoldCycle();
        }
        if (profile == null || profile.EqPresets.Length > 0) RequestEqState();
        if (profile?.SupportsDynamicSound3Band == true) RequestRealmeDynamicSound();
        else if (profile == null || profile.SupportsBassWave) RequestBassWaveValue();
        var sw = profile?.SwitchIdsToQuery();
        if (sw != null && sw.Length > 0) RequestSwitches(sw);
        else RequestBassWaveOn();
        RequestWear();
        if (profile == null || profile.SupportsCustomEq) RequestCustomEqList();
        if (profile == null || profile.SupportsGestures) RequestGestures();
        if (profile?.SupportsSpatialAudio == true) RequestSpatialAudio();
        if (profile?.SupportsPromptVolume == true) RequestPromptVolume();
        if (profile?.SupportsHeadMotion == true) RequestHeadMotionType();
        if (profile?.SupportsMultiConnectManager == true) RequestMultiConnect();
    }

    private void WriteRaw(byte[] data)
    {
        if (_bc != null && _bcChannelId >= 0)
        {
            var err = _bc.SendRfcommAsync(_bcChannelId, data).GetAwaiter().GetResult();
            if (err != null) throw new IOException($"BlueCaster rfcomm.send failed: {err}");
        }
        else
        {
            _sock!.Send(data);
        }
        PacketSent?.Invoke(data);
    }

    public static string FormatHex(byte[] d) => BitConverter.ToString(d).Replace("-", " ");

    // HeyMelody Protocol.java 69-entry capability table
    private static readonly ushort[][] CapabilityTable =
    {
        new ushort[]{261}, new ushort[]{262}, new ushort[]{263}, new ushort[]{264, 1025, 1046}, new ushort[]{265},
        new ushort[]{1024}, new ushort[]{1026}, new ushort[]{1027}, new ushort[]{268, 1028}, new ushort[]{1029},
        new ushort[]{1030, 271}, new ushort[]{1031}, Array.Empty<ushort>(), new ushort[]{1032}, new ushort[]{1033},
        Array.Empty<ushort>(), Array.Empty<ushort>(), new ushort[]{276}, Array.Empty<ushort>(), new ushort[]{1038, 1037, 277, 278},
        new ushort[]{1039}, new ushort[]{1040, 281}, new ushort[]{517}, new ushort[]{3840}, Array.Empty<ushort>(),
        new ushort[]{280, 1041}, new ushort[]{282, 1042}, new ushort[]{284, 1043}, Array.Empty<ushort>(), new ushort[]{274, 1035},
        new ushort[]{286, 287, 1045}, new ushort[]{1037}, Array.Empty<ushort>(), new ushort[]{289, 1047}, new ushort[]{290, 1048},
        new ushort[]{1049}, new ushort[]{285, 1044}, new ushort[]{291, 1050}, new ushort[]{292, 1051}, new ushort[]{293, 1052, 295, 1053, 1055},
        new ushort[]{1057, 35, 36, 34, 294, 297}, new ushort[]{61185}, new ushort[]{61186}, new ushort[]{61187, 1054}, new ushort[]{1056},
        new ushort[]{28}, Array.Empty<ushort>(), new ushort[]{1058, 298}, new ushort[]{61188}, new ushort[]{1059, 299},
        Array.Empty<ushort>(), new ushort[]{1060}, new ushort[]{61190}, Array.Empty<ushort>(), Array.Empty<ushort>(),
        new ushort[]{1061, 302, 1062}, new ushort[]{303}, new ushort[]{1063, 304}, new ushort[]{305, 1064}, new ushort[]{1065, 306},
        new ushort[]{20}, new ushort[]{1069, 307}, new ushort[]{1070}, new ushort[]{61191}, new ushort[]{61192, 310, 1075},
        new ushort[]{61193}, new ushort[]{1073, 308}, new ushort[]{1074, 309, 1077}, new ushort[]{279}
    };

    public static string AnnotatePacket(byte[] d, bool incoming)
    {
        if (d == null || d.Length < 6) return "";
        byte cmdLo = d[4], cmdHi = d[5];
        int cmd16 = cmdLo | (cmdHi << 8);

        if (!incoming)
        {
            return cmd16 switch
            {
                0x0100 => "Hello / Query Capabilities",
                0x8500 => "Register / Time Reply",
                0x850C => "Reply Foreground Check",
                0x851C => "Reply Host Capability",
                0x851D => "Reply Phone Spatial",
                0x8204 => "Ack Push Event",
                0x0103 => "Query Product ID",
                0x0104 => "Query Upgrade Capability",
                0x0105 => "Query Firmware Version",
                0x0106 => "Query Battery",
                0x0108 => "Query Gestures",
                0x0109 => "Query Wear",
                0x010B => "Query Color ID",
                0x010C => (d.Length >= 10 && d[9] == 0x02) ? "Query ANC Hold Cycle" : "Query ANC State",
                0x010D => "Query Feature Switches",
                0x010F => "Query EQ Preset",
                0x0112 => "Query Multi-Connect Devices",
                0x0114 => "Query Active Codec",
                0x0115 => "Query Golden Sound Active",
                0x0116 => "Query Golden Sound Filter",
                0x011A => "Query Personalized ANC Stored",
                0x011E => "Query Golden Sound Scan",
                0x011F => "Query Golden Scan Filter",
                0x0122 => "Query Custom EQ",
                0x0123 => "Query Offered Codecs",
                0x0124 => "Query BassWave Value",
                0x012A => "Query Spatial Audio",
                0x012B => "Query Game Sound",
                0x012C => "Query Dynamic Sound (3-band)",
                0x012F => "Batch Query",
                0x0130 => "Query Prompt Volume",
                0x0132 => "Query Preferred Device",
                0x0133 => "Query Tap Sensitivity",
                0x0134 => "Query Head Motion Type",
                0x0200 => "Query Push Broadcast Codes",
                0x0201 => $"Subscribe Push 0x{d[^1]:X2}",
                0x0205 => $"Subscribe Push Events ({(d.Length >= 10 ? d[9] : 0)})",
                0x0400 => $"Find My Earbuds ({(d[^1] == 1 ? "ring" : "stop")})",
                0x0401 when d.Length >= 5 => $"Set KeyFunc (side {d[^4]}, cat {d[^3]}, gid {d[^2]} -> act {d[^1]})",
                0x0403 when d.Length >= 2 => $"Set {FeatureId.Name(d[^2])}={(d[^1] == 1 ? "on" : "off")}",
                0x0404 => (d.Length >= 10 && d[9] == 0x02) ? "Set ANC Hold Cycle" : "Set ANC (cmd 0x0404)",
                0x0405 => $"Fit Test ({(d[^1] == 1 ? "start" : "stop")})",
                0x0406 => $"Set EQ preset {d[^1]}",
                0x0408 when d.Length >= 4 => $"Set Gesture (side {d[^4]}, cat {d[^3]}, gid {d[^2]} -> act {d[^1]})",
                0x040B => "realme Device Action",
                0x040D => "Golden Sound Control",
                0x040E => "Golden Sound Tone / Commit",
                0x0411 => "Golden Sound Descriptor",
                0x0412 => $"Personalized ANC (op={d[^1]})",
                0x0413 => "Dual Auto-Switch Sync",
                0x0415 => "Golden Sound Scan Commit",
                0x0418 => "Set Custom EQ",
                0x041A when d.Length >= 3 => $"Set High Audio Codec (type={d[^3]}, hiRes={d[^2]}, cap={d[^1]})",
                0x041B => $"Set BassWave {(sbyte)d[^1]}",
                0x0422 => $"Set Spatial Audio ({(d[^1] == 0 ? "Off" : d[^1] == 1 ? "Fixed" : "Head-tracking")})",
                0x0423 => $"Set Game Sound ({(d.Length >= 10 ? d[9] : 0)})",
                0x0427 => $"Set Prompt Volume ({d[^1] * 10}%)",
                0x0429 when d.Length >= 10 => $"Multi-Connect Op {d[9]}",
                0x042D => $"Set Tap Sensitivity ({d[^1]})",
                0x0431 => $"Set Head Motion Type ({(d[^1] == 0 ? "Nod=Answer" : "Shake=Answer")})",
                _ => $"Cmd 0x{cmd16:X4}"
            };
        }

        if (cmdHi == 0x84 && d.Length >= 10)
            return $"Ack for cmd 0x{cmdLo:X2} (status={d[9]}{(d[9] == 0 ? " OK" : " ERR")})";
        if (cmdHi == 0x82 && d.Length >= 10)
        {
            if (cmdLo == 0x00 && DecodeBroadcastCodes(d) is byte[] codes)
                return $"Reply Push Codes ({codes.Length}: {string.Join(" ", codes.Select(c => $"{c:X2}"))})";
            return $"Ack Push 0x{cmdLo:X2}82 (status={d[9]})";
        }
        if (cmdHi == 0x05)
        {
            return cmdLo switch
            {
                0x00 => "Bud Request: Unix Time (0x0500)",
                0x03 => $"Push Switches ({DecodeFeatureSwitches(d).Count})",
                0x04 => $"Push EQ Preset ({DecodeEqPreset(d)?.ToString() ?? "?"})",
                0x06 => "Push Custom EQ List",
                0x08 => "Push BassWave / Dynamic Sound",
                0x0C => "Bud Request: Foreground App (0x050C)",
                0x10 => $"Push Spatial Audio ({DecodeSpatialAudio(d)?.ToString() ?? "?"})",
                0x1C => "Bud Request: Host Capability (0x051C)",
                0x1D => "Bud Request: Phone Spatial (0x051D)",
                _ => DecodeStatus(d) is string st ? $"Change Notification: {st}" : $"Change Notification (0x05{cmdLo:X2})"
            };
        }
        if (cmdHi == 0x02 && cmdLo == 0x04 && d.Length >= 10)
        {
            return d[9] switch
            {
                0x01 => DecodeBattery(d) is string bs ? $"Push Battery ({bs})" : "Push Battery",
                0x02 => DecodeWear(d) is WearState w ? $"Push Wear (L={w.LeftState} R={w.RightState} C={w.CaseState})" : "Push Wear State",
                0x03 when d.Length >= 13 && d[10] == 0x02 => "Push ANC Hold Cycle",
                0x03 when d.Length >= 14 && (d[7] | (d[8] << 8)) == 5 && d[10] == 0x01 => $"Live ANC Mode: {DescribeNoiseMask(d[12] | (d[13] << 8))}",
                0x03 when d.Length >= 14 && (d[7] | (d[8] << 8)) == 5 && d[10] == 0x04 => $"Live Auto Level: {DescribeNoiseMask(d[12] | (d[13] << 8))}",
                0x03 => "Push ANC Event",
                0x04 => "Push Fit Test Result",
                0x05 => "Push Game Mode",
                0x06 => "Push Multi-Connect List",
                0x08 => "Push Golden Sound Status",
                0x0B => "Push Personalized ANC Result",
                0x0E => "Push Golden Ear Scan Data",
                0x0F => "Push Public Event",
                0xF1 => $"Gesture Event ({((d.Length > 10 && d[10] == 1) ? "Left" : (d.Length > 10 && d[10] == 2 ? "Right" : ""))}): {FormatHex(d[9..])}",
                0xF2 => "Push Ring/F2 (needs ack)",
                0xF4 => "Push AI/F4 (needs ack)",
                0xF5 => "Push Head Motion Type",
                _ => $"Live Push 0x{d[9]:X2}"
            };
        }
        if (cmdHi == 0x81)
        {
            return cmdLo switch
            {
                0x00 => $"Reply Capabilities ({DecodeCapabilities(d)?.Count ?? 0} cmds)",
                0x03 => DecodeProductId(d) is string pid
                    ? $"Reply Product ID ({pid} · {(ModelCatalog.ById.TryGetValue(pid, out var p) ? p.Name : "Unknown")})"
                    : "Reply Product ID",
                0x04 => "Reply Upgrade Capability",
                0x05 => $"Reply Firmware ({DecodeFirmwareVersion(d) ?? "?"})",
                0x06 => DecodeBattery(d) is string bs ? $"Reply Battery ({bs})" : "Reply Battery",
                0x08 => "Reply Gestures",
                0x09 => DecodeWear(d) is WearState w ? $"Reply Wear (L={w.LeftState} R={w.RightState} C={w.CaseState})" : "Reply Wear",
                0x0B => $"Reply Color ID ({DecodeColorId(d)?.ToString() ?? "?"})",
                0x0C => (d.Length >= 11 && d[10] == 0x02) ? "Reply ANC Hold Cycle" : "Reply ANC State",
                0x0D => $"Reply Switch Status ({DecodeFeatureSwitches(d).Count} switches)",
                0x0F => $"Reply EQ Preset ({d[^1]})",
                0x12 => $"Reply Multi-Connect ({DecodeMultiConnect(d)?.Count ?? 0} devices)",
                0x14 => $"Reply Active Codec ({(DecodeCurrentCodec(d) is byte cc ? CodecName(cc) : "?")})",
                0x15 => "Reply Golden Sound Active",
                0x16 => "Reply Golden Sound Filter",
                0x1A => $"Reply Personalized ANC Stored ({(DecodePersonalAncStored(d) is bool st ? (st ? "yes" : "no") : "?")})",
                0x1E => "Reply Golden Ear Scan",
                0x1F => "Reply Golden Scan Filter",
                0x22 => "Reply Custom EQ",
                0x23 => $"Reply Offered Codecs ({(DecodeOfferedCodecs(d) is byte[] oc ? string.Join(", ", oc.Select(CodecName)) : "?")})",
                0x24 => $"Reply BassWave Value ({(sbyte)d[^1]})",
                0x2A => $"Reply Spatial Audio ({DecodeSpatialAudio(d)?.ToString() ?? "?"})",
                0x2B => "Reply Game Sound",
                0x2C => "Reply Dynamic Sound (3-band)",
                0x2F => $"Reply Batch ({DecodeBatchReplies(d).Count} sub-replies)",
                0x30 => $"Reply Prompt Volume ({(DecodePromptVolume(d) is int pv ? $"{pv * 10}%" : "?")})",
                0x32 => "Reply Preferred Device",
                0x33 => $"Reply Tap Sensitivity ({(DecodeTapSensitivity(d) is var ts && ts.HasValue ? ts.Value.Level.ToString() : "?")})",
                0x34 => $"Reply Head Motion Type ({DecodeHeadMotionType(d)?.ToString() ?? "?"})",
                _ => $"Reply 0x{cmdLo:X2}81"
            };
        }
        if (cmdHi == 0x25 && cmdLo == 0x81) return "Reply Battery (0x8125)";
        return $"Packet 0x{cmd16:X4}";
    }

    private static string DescribeNoiseMask(int v) => v switch
    {
        0x0008 => "Off",
        0x0100 => "Transparency",
        0x0200 => "Vocal Transparency",
        0x0800 => "Adaptive",
        0x1000 => "Adaptive · Less noise",
        0x2000 => "Adaptive · Standard",
        0x4000 => "Adaptive · More noise",
        0x0010 => "ANC High",
        0x0020 => "ANC Moderate",
        0x0040 => "ANC Low",
        0x0080 => "ANC Auto",
        _ => $"0x{v:X4}"
    };

    // ── Background reader ────────────────────────────────────────────
    private void StartReader()
    {
        StopReader();
        if (_sock == null) return;
        _sock.ReceiveTimeout = 0;
        _readerRun = true;
        _reader = new Thread(ReaderLoop) { IsBackground = true, Name = "BudsReader" };
        _reader.Start();
    }

    private void StopReader()
    {
        _readerRun = false;
        _reader = null;
    }

    private void ReaderLoop()
    {
        var assembler = new FrameAssembler();
        var buf = new byte[2048];
        var sock = _sock;
        while (_readerRun && sock != null)
        {
            int n;
            try { n = sock.Receive(buf); }
            catch { break; }
            if (n <= 0) break;
            foreach (var frame in assembler.Feed(new ReadOnlySpan<byte>(buf, 0, n)))
                PacketReceived?.Invoke(frame);
        }
        if (_readerRun) Disconnected?.Invoke();
    }

    private void DrainQuiet()
    {
        try { var b = new byte[2048]; _sock!.Receive(b); } catch { }
    }

    // ── Reply payload extractor ─────────────────────────────────────
    public static byte[]? ExtractReply(byte[] d, byte cmdLo)
    {
        int i = IndexOf(d, new byte[] { cmdLo, 0x81 });
        if (i < 0 || i + 6 > d.Length) return null;
        int plen = d[i + 3] | (d[i + 4] << 8);
        if (plen < 1) return null;
        int statusIdx = i + 5;
        if (statusIdx >= d.Length || d[statusIdx] != 0) return null;
        int start = statusIdx + 1;
        int end = Math.Min(statusIdx + plen, d.Length);
        if (start > end) return null;
        return d[start..end];
    }

    // ── Decoders ────────────────────────────────────────────────────
    public static string? DecodeProductId(byte[] d)
    {
        var data = ExtractReply(d, 0x03);
        if (data == null || data.Length < 3) return null;
        int raw = data[0] | (data[1] << 8) | (data[2] << 16);
        return ModelCatalog.FormatProductId(raw);
    }

    public static HashSet<ushort>? DecodeCapabilities(byte[] d)
    {
        var data = ExtractReply(d, 0x00);
        if (data == null || data.Length == 0) return null;
        var set = new HashSet<ushort>();
        int maxBits = Math.Min(data.Length * 8, CapabilityTable.Length);
        for (int bit = 0; bit < maxBits; bit++)
        {
            if ((data[bit / 8] & (1 << (bit % 8))) != 0)
                foreach (var cmd in CapabilityTable[bit]) set.Add(cmd);
        }
        return set;
    }

    public static string? DecodeFirmwareVersion(byte[] d)
    {
        var data = ExtractReply(d, 0x05);
        if (data == null || data.Length < 2) return null;
        string raw = Encoding.UTF8.GetString(data, 1, data.Length - 1);
        var parts = raw.Split(',').Select(s => s.Trim()).ToArray();
        // HeyMelody CommandUtil.m triplets: (deviceType, versionType, versionString)
        // Join all versionType == "2" (SW) entries -> e.g. "116.116.105" (L.R.Case).
        var swVersions = new List<string>();
        string? fallback = null;
        for (int i = 0; i + 2 < parts.Length; i += 3)
        {
            string ver = parts[i + 2];
            if (!string.IsNullOrEmpty(ver))
            {
                if (parts[i + 1] == "2") swVersions.Add(ver);
                fallback ??= ver;
            }
        }
        if (swVersions.Count > 0) return string.Join(".", swVersions);
        return fallback ?? (string.IsNullOrEmpty(raw) ? null : raw);
    }

    public static Dictionary<byte, bool> DecodeFeatureSwitches(byte[] d)
    {
        var map = new Dictionary<byte, bool>();
        byte[]? data = ExtractReply(d, 0x0D);
        if (data == null && d.Length >= 10 && d[4] == 0x03 && d[5] == 0x05)
        {
            int plen = d[7] | (d[8] << 8);
            int end = Math.Min(d.Length, 9 + plen);
            data = d[9..end];
        }
        if (data == null || data.Length == 0) return map;
        int count = data[0];
        int pos = 1;
        for (int k = 0; k < count && pos + 1 < data.Length; k++)
        {
            map[data[pos]] = data[pos + 1] == 1;
            pos += 2;
        }
        return map;
    }

    public static byte? DecodeSpatialAudio(byte[] d)
    {
        var data = ExtractReply(d, 0x2A);
        if (data != null && data.Length > 0) return data[0];
        if (d.Length >= 10 && d[4] == 0x10 && d[5] == 0x05) return d[9];
        return null;
    }

    public static int? DecodePromptVolume(byte[] d)
    {
        var data = ExtractReply(d, 0x30);
        if (data == null || data.Length == 0) return null;
        int v = data[0];
        return (v >= 1 && v <= 10) ? v : null;
    }

    public static int? DecodeHeadMotionType(byte[] d)
    {
        var data = ExtractReply(d, 0x34);
        if (data != null && data.Length > 0)
        {
            int v = data[0];
            return (v == 0 || v == 1) ? v : null;
        }
        if (d.Length >= 11 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0xF5)
        {
            int v = d[10];
            return (v == 0 || v == 1) ? v : null;
        }
        return null;
    }

    public record MultiConnectDevice(string Mac, string Name, int ConnectionState, bool IsCurrentDevice, bool IsMainAudio, bool IsAudioActive, int DeviceType)
    {
        public bool IsConnected => ConnectionState == 2;
    }

    public static List<MultiConnectDevice>? DecodeMultiConnect(byte[] d)
    {
        var data = ExtractReply(d, 0x12);
        if (data != null) return ParseMultiConnectPayload(data);
        if (d.Length >= 12 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x06)
            return ParseMultiConnectPayload(d[10..]);
        return null;
    }

    private static List<MultiConnectDevice>? ParseMultiConnectPayload(byte[] data)
    {
        if (data.Length == 0) return null;
        int count = data[0];
        var list = new List<MultiConnectDevice>();
        int pos = 1;
        for (int i = 0; i < count; i++)
        {
            if (pos + 10 > data.Length) break;
            string mac = string.Join(":", Enumerable.Range(0, 6).Reverse().Select(k => $"{data[pos + k]:X2}"));
            int itemLen = data[pos + 6];
            int connState = data[pos + 7];
            byte flags = data[pos + 8];
            bool isCur = (flags & 1) != 0;
            bool isMain = (flags & 2) != 0;
            bool isAct = (flags & 4) != 0;
            int devType = (flags >> 3) & 0x07;
            int nameLen = data[pos + 9];
            int nameStart = pos + 10;
            int nameEnd = nameStart + nameLen;
            if (nameEnd > data.Length) break;
            string name = Encoding.UTF8.GetString(data, nameStart, nameLen);
            pos = nameEnd + Math.Max(0, itemLen - nameLen - 3);
            if (!mac.Equals("00:00:00:00:00:00", StringComparison.OrdinalIgnoreCase))
                list.Add(new MultiConnectDevice(mac, string.IsNullOrEmpty(name) ? mac : name, connState, isCur, isMain, isAct, devType));
        }
        return list;
    }

    public static string? DecodeStatus(byte[] d)
    {
        byte[] marker = { 0x05, 0x00, 0x03 };
        string? level = null, onoff = null;
        for (int i = 0; i + 7 <= d.Length; i++)
        {
            if (d[i] != marker[0] || d[i + 1] != marker[1] || d[i + 2] != marker[2]) continue;
            byte key = d[i + 3];
            int tail = (d[i + 5] << 8) | d[i + 6];
            string name = tail switch
            {
                0x0800 => "OFF",
                0x0001 => "Transparency",
                0x1000 => "ANC High",
                0x2000 => "ANC Moderate",
                0x4000 => "ANC Low",
                0x8000 => "ANC (Auto)",
                _ => $"0x{tail:X4}"
            };
            if (key == 0x04) level = "Auto → " + name;
            else if (key == 0x01) level = name;
            else if (key == 0x02) onoff = (tail == 0x0200) ? "ANC on" : "ANC off";
        }
        return level ?? onoff;
    }

    public sealed record BatteryEntry(string Name, int Percent, bool Charging);

    public static List<BatteryEntry>? DecodeBatteryEntries(byte[] d)
    {
        static List<BatteryEntry>? ParsePairs(byte[] buf, int start, int end)
        {
            if (start >= end) return null;
            int count = buf[start];
            if (count <= 0 || start + 1 + count * 2 > end) return null;
            var names = new[] { "", "Left", "Right", "Case" };
            var list = new List<BatteryEntry>();
            int pos = start + 1;
            for (int k = 0; k < count; k++)
            {
                int id = buf[pos], raw = buf[pos + 1];
                pos += 2;
                int pct = raw & 0x7F;
                if (pct == 0 || pct > 100) continue; // 0 = unknown / closed lid
                bool charging = (raw & 0x80) != 0;
                string nm = id < names.Length ? names[id] : $"id{id}";
                list.Add(new BatteryEntry(nm, pct, charging));
            }
            return list.Count > 0 ? list : null;
        }

        // Push 0x0204 code 0x01
        if (d.Length >= 12 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x01)
        {
            int plen = d[7] | (d[8] << 8);
            return ParsePairs(d, 10, Math.Min(d.Length, 9 + plen));
        }
        // Standard 0x8106 reply
        if (ExtractReply(d, 0x06) is byte[] data && data.Length > 0)
            return ParsePairs(data, 0, data.Length);
        // Legacy seq=0x25 marker
        int i = IndexOf(d, new byte[] { 0x81, 0x25 });
        if (i >= 0 && i + 4 <= d.Length)
        {
            int plen = d[i + 2] | (d[i + 3] << 8);
            int start = i + 4;
            if (start + plen <= d.Length && plen >= 2)
                return ParsePairs(d, start + 1, start + plen);
        }
        return null;
    }

    public static string? DecodeBattery(byte[] d)
    {
        var entries = DecodeBatteryEntries(d);
        if (entries == null || entries.Count == 0) return null;
        return string.Join("   ", entries.Select(e => $"{e.Name}: {e.Percent}%{(e.Charging ? " ⚡" : "")}"));
    }

    public record EqEntry(byte Id, string Name, bool IsSelected, int[] DbValues, int[]? Frequencies = null);

    public static List<EqEntry> DecodeCustomEqList(byte[] d)
    {
        if (ExtractReply(d, 0x22) is byte[] data && data.Length > 0)
            return ParseCustomEqBytes(data);
        if (d.Length >= 10 && d[4] == 0x06 && d[5] == 0x05)
        {
            int plen = d[7] | (d[8] << 8);
            return ParseCustomEqBytes(d[9..Math.Min(d.Length, 9 + plen)]);
        }
        int i = IndexOf(d, new byte[] { 0x22, 0x81, 0x00 });
        if (i >= 0 && i + 6 <= d.Length)
            return ParseCustomEqBytes(d[(i + 6)..]);
        return new List<EqEntry>();
    }

    private static List<EqEntry> ParseCustomEqBytes(byte[] data)
    {
        var result = new List<EqEntry>();
        if (data.Length == 0) return result;
        int pos = 0;
        int count = data[pos++];
        for (int k = 0; k < count && pos < data.Length; k++)
        {
            if (pos + 4 > data.Length) break;
            int isSelected = data[pos++];
            pos += 2;
            byte eqId = data[pos++];
            if (pos >= data.Length) break;
            int nameLen = data[pos++];
            string name = nameLen > 0 && pos + nameLen <= data.Length
                ? Encoding.UTF8.GetString(data, pos, nameLen) : "";
            pos += nameLen;
            if (pos >= data.Length) break;
            int freqCount = data[pos++];
            var freqs = new int[freqCount];
            var db = new int[freqCount];
            for (int f = 0; f < freqCount; f++)
            {
                if (pos + 2 >= data.Length) break;
                freqs[f] = data[pos] | (data[pos + 1] << 8);
                pos += 2;
                db[f] = (sbyte)data[pos++];
            }
            result.Add(new EqEntry(eqId, string.IsNullOrEmpty(name) ? $"Slot {eqId}" : name, isSelected == 1, db, freqs));
        }
        return result;
    }

    public static int? DecodeBassWaveValue(byte[] d)
    {
        if (ExtractReply(d, 0x24) is byte[] data && data.Length >= 3)
            return (sbyte)data[2];
        if (d.Length >= 12 && d[4] == 0x08 && d[5] == 0x05 && d[9] == 0xFB && d[10] == 0x05)
            return (sbyte)d[11];
        int i = IndexOf(d, new byte[] { 0x24, 0x81 });
        if (i >= 0 && i + 9 <= d.Length) return (sbyte)d[i + 8];
        return null;
    }

    public static bool? DecodeBassWaveOn(byte[] d) =>
        DecodeFeatureSwitches(d).TryGetValue(FeatureId.BassWave, out var on) ? on : null;

    public static byte? DecodeEqPreset(byte[] d)
    {
        if (ExtractReply(d, 0x0F) is byte[] data && data.Length > 0) return data[0];
        if (d.Length >= 10 && d[4] == 0x04 && d[5] == 0x05) return d[9];
        int i = IndexOf(d, new byte[] { 0x0F, 0x81 });
        if (i >= 0 && i + 7 <= d.Length) return d[i + 6];
        return null;
    }

    public readonly record struct AncState(bool Valid, bool Off, bool Trans, bool VocalTrans, bool Anc, bool Auto, bool Adaptive, string Level, string AdaptiveScope);

    private static bool IsAncMask(byte[] d, byte field) =>
        d.Length >= 13 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x03 && d[10] == field;

    public static AncState DecodeAncMode(byte[] d, EarbudProfile? profile = null)
    {
        if (!IsAncMask(d, 0x01)) return default;
        int plen = d[7] | (d[8] << 8);
        int v = (plen >= 5 && d.Length >= 14) ? (d[12] | (d[13] << 8)) : d[12];
        return MapAncValue(v, profile);
    }

    public static AncState DecodeAncReply(byte[] d, EarbudProfile? profile = null)
    {
        int i = IndexOf(d, new byte[] { 0x0C, 0x81 });
        if (i < 0 || i + 9 > d.Length || d[i + 6] != 0x01) return default;
        int v = (i + 10 <= d.Length) ? (d[i + 8] | (d[i + 9] << 8)) : d[i + 8];
        return MapAncValue(v, profile);
    }

    public static string? DecodeAncReplyAutoLevel(byte[] d)
    {
        int i = IndexOf(d, new byte[] { 0x0C, 0x81 });
        if (i < 0 || i + 10 > d.Length || d[i + 6] != 0x04) return null;
        return (d[i + 8] | (d[i + 9] << 8)) switch
        {
            0x0010 => "High",
            0x0020 => "Moderate",
            0x0040 => "Low",
            _      => null
        };
    }

    public static AncState MapAncValue(int v, EarbudProfile? profile = null)
    {
        if (profile != null && (profile.Noise.IsLegacy || profile.Noise.OffSend != 0x0001))
        {
            if (v == profile.Noise.OffReply || v == profile.Noise.OffSend) return new(true, true, false, false, false, false, false, "", "");
            if (v == profile.Noise.TransReply || v == profile.Noise.TransSend) return new(true, false, true, false, false, false, false, "", "");
            if (profile.Noise.VocalTransMask != 0 && v == profile.Noise.VocalTransMask) return new(true, false, true, true, false, false, false, "", "");
            var lvl = Array.Find(profile.Noise.Levels, x => x.Mask == v);
            if (lvl != null) return new(true, false, false, false, true, lvl.Label == "Auto", false, lvl.Label, "");
            if (v == profile.Noise.AncSend) return new(true, false, false, false, true, false, false, "", "");
        }
        return v switch
        {
            0x0008 => new(true, true,  false, false, false, false, false, "", ""),
            0x0100 => new(true, false, true,  false, false, false, false, "", ""),
            0x0200 => new(true, false, true,  true,  false, false, false, "", ""),
            0x0800 => new(true, false, false, false, false, false, true,  "Adaptive", ""),
            0x1000 => new(true, false, false, false, false, false, true,  "Adaptive", "Less noise"),
            0x2000 => new(true, false, false, false, false, false, true,  "Adaptive", "Standard"),
            0x4000 => new(true, false, false, false, false, false, true,  "Adaptive", "More noise"),
            0x0010 => new(true, false, false, false, true,  false, false, "High", ""),
            0x0020 => new(true, false, false, false, true,  false, false, "Moderate", ""),
            0x0040 => new(true, false, false, false, true,  false, false, "Low", ""),
            0x0080 => new(true, false, false, false, true,  true,  false, "Auto", ""),
            _      => default
        };
    }

    public static string? DecodeAncAutoLevel(byte[] d)
    {
        if (!IsAncMask(d, 0x04) || d.Length < 14) return null;
        return (d[12] | (d[13] << 8)) switch
        {
            0x0010 => "High",
            0x0020 => "Moderate",
            0x0040 => "Low",
            _      => null
        };
    }

    public readonly record struct WearState(
        bool BothInCase, bool AnyInEar,
        byte? LeftState = null, byte? RightState = null, byte? CaseState = null,
        bool LidJustClosed = false, bool FallDetected = false, bool BothInEar = false);

    private static WearState? ParseWearPairs(byte[] buf, int start, int end)
    {
        if (start >= end) return null;
        int count = buf[start];
        if (count <= 0 || count > 4 || start + 1 + count * 2 > end) return null;
        byte? l = null, r = null, c = null;
        bool fall = false;
        int pos = start + 1;
        for (int k = 0; k < count; k++)
        {
            byte part = buf[pos], raw = buf[pos + 1];
            pos += 2;
            if (part < 1 || part > 3) return null;
            if ((raw & 0x08) != 0) fall = true;
            byte clean = (byte)(raw & 0x07);
            if (part == 1) l = clean;
            else if (part == 2) r = clean;
            else if (part == 3) c = clean;
        }
        byte lv = l ?? 0, rv = r ?? 0;
        bool bothInCase = (lv & 1) == 0 && (rv & 1) == 0;
        bool anyInEar = (lv & 2) != 0 || (rv & 2) != 0;
        bool bothInEar = (lv & 2) != 0 && (rv & 2) != 0;
        bool lidClosed = l == 0 && r == 0 && c == 0;
        return new WearState(bothInCase, anyInEar, l, r, c, lidClosed, fall, bothInEar);
    }

    public static WearState? DecodeWear(byte[] d)
    {
        // Push 0x0204 code 0x02
        if (d.Length >= 12 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x02)
        {
            int plen = d[7] | (d[8] << 8);
            return ParseWearPairs(d, 10, Math.Min(d.Length, 9 + plen));
        }
        if (ExtractReply(d, 0x09) is byte[] data && data.Length > 0)
            return ParseWearPairs(data, 0, data.Length);
        if (d.Length >= 12 && d[4] == 0x09 && d[5] == 0x81)
        {
            int plen = d[7] | (d[8] << 8);
            int end = Math.Min(d.Length, 9 + plen);
            if (end > 9 && ParseWearPairs(d, 9, end) is WearState w) return w;
        }
        return null;
    }

    public record GestureEntry(byte Side, byte Category, byte GestureId, byte ActionId);

    public static List<GestureEntry> DecodeGestures(byte[] d)
    {
        var list = new List<GestureEntry>();
        int i = IndexOf(d, new byte[] { 0x08, 0x81 });
        if (i < 0 || i + 7 > d.Length) return list;
        int count = d[i + 6];
        int start = i + 7;
        for (int k = 0; k < count; k++)
        {
            int p = start + k * 4;
            if (p + 3 >= d.Length) break;
            list.Add(new GestureEntry(d[p], d[p + 1], d[p + 2], d[p + 3]));
        }
        return list;
    }

    private static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++) if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }

    public static bool HasMarker(byte[] d, byte a, byte b) => IndexOf(d, new[] { a, b }) >= 0;

    public void Close()
    {
        _readerRun = false;
        StopSender();
        DetachBlueCaster(sendClose: true);
        try { _sock?.Close(); } catch { }
        _sock = null;
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_INFO
    {
        public int dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public ushort stLastSeen_wYear, stLastSeen_wMonth, stLastSeen_wDayOfWeek, stLastSeen_wDay, stLastSeen_wHour, stLastSeen_wMinute, stLastSeen_wSecond, stLastSeen_wMilliseconds;
        public ushort stLastUsed_wYear, stLastUsed_wMonth, stLastUsed_wDayOfWeek, stLastUsed_wDay, stLastUsed_wHour, stLastUsed_wMinute, stLastUsed_wSecond, stLastUsed_wMilliseconds;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothGetDeviceInfo(IntPtr hRadio, ref BLUETOOTH_DEVICE_INFO pbdi);

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS { public uint dwSize; }

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp, out IntPtr phRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextRadio(IntPtr hFind, out IntPtr phRadio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindRadioClose(IntPtr hFind);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("winmm.dll", CharSet = CharSet.Auto)]
    private static extern int waveOutGetNumDevs();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct WAVEOUTCAPS
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
        public uint dwSupport;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Auto)]
    private static extern int waveOutGetDevCaps(IntPtr uDeviceID, out WAVEOUTCAPS pwoc, uint cbuoc);

    public static bool IsDeviceConnected(string mac, string? deviceName = null)
    {
        ulong addr = 0;
        try { addr = BtEndPoint.ParseMac(mac); } catch { }

        if (addr != 0)
        {
            try
            {
                var bdi = new BLUETOOTH_DEVICE_INFO { dwSize = Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(), Address = addr };
                if (BluetoothGetDeviceInfo(IntPtr.Zero, ref bdi) == 0 && bdi.fConnected)
                    return true;
            }
            catch { }

            try
            {
                var p = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
                IntPtr hFind = BluetoothFindFirstRadio(ref p, out IntPtr hRadio);
                if (hFind != IntPtr.Zero)
                {
                    try
                    {
                        do
                        {
                            var bdi = new BLUETOOTH_DEVICE_INFO { dwSize = Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(), Address = addr };
                            if (BluetoothGetDeviceInfo(hRadio, ref bdi) == 0 && bdi.fConnected)
                            {
                                CloseHandle(hRadio);
                                return true;
                            }
                            CloseHandle(hRadio);
                        } while (BluetoothFindNextRadio(hFind, out hRadio));
                    }
                    finally { BluetoothFindRadioClose(hFind); }
                }
            }
            catch { }
        }

        try
        {
            int numDevs = waveOutGetNumDevs();
            for (int i = 0; i < numDevs; i++)
            {
                if (waveOutGetDevCaps((IntPtr)i, out WAVEOUTCAPS caps, (uint)Marshal.SizeOf<WAVEOUTCAPS>()) == 0
                    && !string.IsNullOrEmpty(caps.szPname))
                {
                    if (caps.szPname.Contains("OnePlus", StringComparison.OrdinalIgnoreCase)
                        || caps.szPname.Contains("Buds", StringComparison.OrdinalIgnoreCase)
                        || caps.szPname.Contains("Enco", StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrEmpty(deviceName) && caps.szPname.Contains(deviceName, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
        }
        catch { }

        return false;
    }
}
