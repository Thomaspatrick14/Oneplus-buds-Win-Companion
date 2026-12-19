using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace OnePlusBuds4;

/// <summary>
/// Extended OPPO / OnePlus / realme RFCOMM protocol commands, decoders, and Golden Sound biquad DSP math:
/// - Push subscriptions (0x0200 / 0x0205 / 0x0201) & bud-initiated auto-replies (0x0500..0x051D, F2, F4)
/// - Batch query (0x012F), Color ID (0x010B), Active & Offered Codecs (0x0114 / 0x0123)
/// - ANC Hold Cycle (0x010C 02 / 0x0404 02), Fit Test (0x0405 / push 0x04)
/// - Golden Sound ear scan, 12-step hearing test, biquad filter radar & profile apply
/// - Personalized ANC test (0x011A / 0x0412 / push 0x0B)
/// - Tap sensitivity (0x0133 / 0x042D), Game Sound effects (0x012B / 0x0423)
/// - Preferred dual-connect device (0x0132 / 0x0429 04), Auto-Switch (0x0413)
/// - realme 3-band Dynamic Sound (0x012C / 0x041B) & device action (0x040B)
/// </summary>
public partial class BudsConnection
{
    // ── Extended query packets ──────────────────────────────────────
    public static readonly byte[] GET_BROADCAST_CODES    = Build(0x0200);
    public static readonly byte[] GET_COLOR_ID           = Build(0x010B);
    public static readonly byte[] GET_OFFERED_CODECS     = Build(0x0123);
    public static readonly byte[] GET_PERSONAL_ANC       = Build(0x011A);
    public static readonly byte[] GET_TAP_SENSITIVITY    = Build(0x0133);
    public static readonly byte[] GET_GAME_SOUND         = Build(0x012B);
    public static readonly byte[] GET_PREFERRED_DEVICE   = Build(0x0132, new byte[] { 0x02 });
    public static readonly byte[] GET_GOLDEN_ACTIVE      = Build(0x0115);
    public static readonly byte[] GET_GOLDEN_SCAN        = Build(0x011E);
    public static readonly byte[] GET_REALME_DYNAMIC_SND = Build(0x012C);

    public void RequestBroadcastCodes()    => Send(GET_BROADCAST_CODES);
    public void RequestColorId()           => Send(GET_COLOR_ID);
    public void RequestCurrentCodec()      => Send(GET_HIGH_CODEC);
    public void RequestOfferedCodecs()     => Send(GET_OFFERED_CODECS);
    public void RequestAncHoldCycle()      => Send(GetAncHoldCycle());
    public void RequestPersonalAncStored() => Send(GET_PERSONAL_ANC);
    public void RequestTapSensitivity()    => Send(GET_TAP_SENSITIVITY);
    public void RequestGameSound()         => Send(GET_GAME_SOUND);
    public void RequestPreferredDevice()   => Send(GET_PREFERRED_DEVICE);
    public void RequestGoldenActive()      => Send(GET_GOLDEN_ACTIVE);
    public void RequestGoldenScan()        => Send(GET_GOLDEN_SCAN);
    public void RequestRealmeDynamicSound()=> Send(GET_REALME_DYNAMIC_SND);

    // ── Push subscription & Batch query ─────────────────────────────
    public static byte[] SubscribeEvents(byte[] codes)
    {
        var pl = new byte[codes.Length + 1];
        pl[0] = (byte)codes.Length;
        Buffer.BlockCopy(codes, 0, pl, 1, codes.Length);
        return Build(0x0205, pl);
    }

    public static byte[] SubscribeSingleEvent(byte code) => Build(0x0201, new[] { code });

    public static byte[] BatchQuery((ushort Cmd, byte[] Payload)[] queries)
    {
        int n = Math.Min(255, queries.Length);
        var pl = new List<byte> { (byte)n };
        for (int i = 0; i < n; i++)
        {
            var (cmd, p) = queries[i];
            p ??= Array.Empty<byte>();
            pl.Add((byte)(cmd & 0xFF));
            pl.Add((byte)((cmd >> 8) & 0xFF));
            pl.Add((byte)(p.Length & 0xFF));
            pl.Add((byte)((p.Length >> 8) & 0xFF));
            pl.AddRange(p);
        }
        return Build(0x012F, pl.ToArray());
    }

    public static List<byte[]> DecodeBatchReplies(byte[] d)
    {
        var frames = new List<byte[]>();
        if (d.Length < 11 || d[4] != 0x2F || d[5] != 0x81) return frames;
        var data = ExtractReply(d, 0x2F);
        if (data == null || data.Length == 0) return frames;
        byte seq = d[6];
        int count = data[0];
        int pos = 1;
        for (int k = 0; k < count; k++)
        {
            if (pos + 4 > data.Length) break;
            byte cmdLo = data[pos];
            byte cmdHi = (byte)(data[pos + 1] | 0x80);
            int len = data[pos + 2] | (data[pos + 3] << 8);
            pos += 4;
            if (pos + len > data.Length) break;
            if (len > 0 && data[pos] != 0) { pos += len; continue; }
            var frame = new byte[9 + len];
            frame[0] = 0xAA;
            frame[1] = (byte)Math.Min(255, len + 7);
            frame[2] = 0x00;
            frame[3] = 0x00;
            frame[4] = cmdLo;
            frame[5] = cmdHi;
            frame[6] = seq;
            frame[7] = (byte)(len & 0xFF);
            frame[8] = (byte)((len >> 8) & 0xFF);
            if (len > 0) Buffer.BlockCopy(data, pos, frame, 9, len);
            pos += len;
            frames.Add(frame);
        }
        return frames;
    }

    public static byte[]? DecodeBroadcastCodes(byte[] d)
    {
        if (d.Length < 11 || d[4] != 0x00 || d[5] != 0x82 || d[9] != 0x00) return null;
        int plen = d[7] | (d[8] << 8);
        if (plen < 2) return null;
        int count = d[10];
        int end = Math.Min(d.Length, 11 + count);
        return end >= 11 ? d[11..end] : null;
    }

    /// <summary>
    /// Auto-replies to bud-initiated requests (0x0500 Unix time, 0x050C/1C/1D, push F2/F4)
    /// so firmware (e.g. Nord Buds 3 Pro & newer) does not drop the RFCOMM socket.
    /// </summary>
    public static byte[]? ReplyToBudRequest(byte[] d)
    {
        if (d.Length < 9) return null;
        byte cmdLo = d[4], cmdHi = d[5], seq = d[6];
        ushort cmd = (ushort)(cmdLo | (cmdHi << 8));
        switch (cmd)
        {
            case 0x0500:
                uint now = (uint)Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                return Build(0x8500, new byte[]
                {
                    0x00,
                    (byte)(now & 0xFF), (byte)((now >> 8) & 0xFF),
                    (byte)((now >> 16) & 0xFF), (byte)((now >> 24) & 0xFF)
                }, seq);
            case 0x050C:
                return Build(0x850C, new byte[] { 0x00, 0x01, 0x00 }, seq);
            case 0x051C:
                return Build(0x851C, new byte[] { 0x00, 0x00, 0x00 }, seq);
            case 0x051D:
                return Build(0x851D, new byte[] { 0x01 }, seq);
            case 0x0204 when d.Length >= 10 && d[9] == 0xF2:
                return Build(0x8204, new byte[] { 0x00, 0xF2 }, seq);
            case 0x0204 when d.Length >= 10 && d[9] == 0xF4:
                int plen = d[7] | (d[8] << 8);
                if (plen <= 1) return Build(0x8204, new byte[] { 0x00, 0xF4 }, seq);
                int end = Math.Min(d.Length, 9 + plen);
                try
                {
                    using var doc = JsonDocument.Parse(d[10..end]);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("cmd", out var cmdEl))
                    {
                        var ackBytes = Encoding.UTF8.GetBytes($"{{\"cmd\":{cmdEl.GetRawText()}}}");
                        var pl = new byte[2 + ackBytes.Length];
                        pl[0] = 0x00; pl[1] = 0xF4;
                        Buffer.BlockCopy(ackBytes, 0, pl, 2, ackBytes.Length);
                        return Build(0x8204, pl, seq);
                    }
                }
                catch { }
                return Build(0x8204, new byte[] { 0x01, 0xF4 }, seq);
            default:
                return null;
        }
    }

    // ── Color ID & Codecs ───────────────────────────────────────────
    public static int? DecodeColorId(byte[] d)
    {
        var data = ExtractReply(d, 0x0B);
        return (data != null && data.Length > 0) ? data[0] : null;
    }

    public static string CodecName(byte code) => code switch
    {
        1 => "SBC",
        2 => "AAC",
        3 => "LDAC",
        4 => "aptX",
        5 => "aptX HD",
        6 => "aptX Adaptive",
        7 => "LHDC",
        8 => "LHDC V5",
        9 => "LC3",
        _ => $"Codec {code}"
    };

    public static byte? DecodeCurrentCodec(byte[] d)
    {
        var data = ExtractReply(d, 0x14);
        return (data != null && data.Length > 0 && data[0] > 0) ? data[0] : null;
    }

    public static byte[]? DecodeOfferedCodecs(byte[] d)
    {
        var data = ExtractReply(d, 0x23);
        if (data == null || data.Length < 2) return null;
        ushort mask = (ushort)(data[0] | (data[1] << 8));
        var list = new List<byte>();
        // Newer OnePlus/OPPO firmware (e.g. Buds Pro 4: 0x0146) uses 1-based bit positions (bit 0 = 0, bit 8 = LHDC V5)
        if ((mask & 0x0001) == 0 && (mask & 0x0100) != 0)
        {
            if ((mask & (1 << 1)) != 0) list.Add(1); // SBC
            if ((mask & (1 << 2)) != 0) list.Add(2); // AAC
            if ((mask & (1 << 3)) != 0) list.Add(3); // LDAC
            if ((mask & (1 << 4)) != 0) list.Add(4); // aptX
            if ((mask & (1 << 5)) != 0) list.Add(5); // aptX HD
            if ((mask & (1 << 6)) != 0) list.Add(((mask & ((1 << 4) | (1 << 5))) != 0) ? (byte)6 : (byte)9); // aptX Adaptive or LC3
            if ((mask & (1 << 7)) != 0) list.Add(7); // LHDC
            if ((mask & (1 << 8)) != 0) list.Add(8); // LHDC V5
            if ((mask & (1 << 9)) != 0 && !list.Contains(9)) list.Add(9); // LC3
        }
        else
        {
            for (int bit = 0; bit < 8; bit++)
                if ((mask & (1 << bit)) != 0) list.Add((byte)(bit + 1));
            if ((mask & (1 << 8)) != 0) list.Add(9); // LC3
        }
        if (list.Contains(8)) list.Remove(7);
        return list.ToArray();
    }

    // ── ANC Hold Cycle (0x010C 02 / 0x0404 02) ──────────────────────
    public static byte[] GetAncHoldCycle(byte kind = 0x01) => Build(0x010C, new byte[] { 0x02, kind });

    public static byte[] SetAncHoldCycle(ushort mask, byte kind = 0x01) =>
        mask > 0xFF
            ? Build(0x0404, new byte[] { 0x02, kind, (byte)(mask & 0xFF), (byte)((mask >> 8) & 0xFF) })
            : Build(0x0404, new byte[] { 0x02, kind, (byte)(mask & 0xFF) });

    public static (byte Kind, ushort Mask)? DecodeAncHoldCycle(byte[] d)
    {
        if (ExtractReply(d, 0x0C) is byte[] data && data.Length >= 3 && data[0] == 0x02)
        {
            ushort mask = data.Length >= 4 ? (ushort)(data[2] | (data[3] << 8)) : data[2];
            return (data[1], mask);
        }
        if (d.Length >= 13 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x03 && d[10] == 0x02)
        {
            int plen = d[7] | (d[8] << 8);
            ushort mask = (plen >= 5 && d.Length >= 14) ? (ushort)(d[12] | (d[13] << 8)) : d[12];
            return (d[11], mask);
        }
        return null;
    }

    // ── Fit Test (0x0405 + push 0x04) ───────────────────────────────
    public static byte[] SetFitTest(bool start) => Build(0x0405, new byte[] { (byte)(start ? 1 : 0) });

    public enum FitRating { Unknown = -1, Average = 0, Good = 1, Poor = 6 }

    public record FitTestResult(FitRating? Left, FitRating? Right);

    public static FitTestResult? DecodeFitTest(byte[] d)
    {
        if (d.Length < 12 || d[4] != 0x04 || d[5] != 0x02 || d[9] != 0x04) return null;
        int plen = d[7] | (d[8] << 8);
        int end = Math.Min(d.Length, 9 + plen);
        FitRating? left = null, right = null;
        for (int pos = 10; pos + 1 < end; pos += 2)
        {
            byte dev = d[pos], val = d[pos + 1];
            var rating = val switch { 0 => FitRating.Average, 1 => FitRating.Good, 6 => FitRating.Poor, _ => FitRating.Unknown };
            if (dev == 1) left = rating;
            else if (dev == 2) right = rating;
        }
        return (left != null || right != null) ? new FitTestResult(left, right) : null;
    }

    // ── Personalized ANC Test (0x011A / 0x0412 / push 0x0B) ─────────
    /// <summary>op: 1 = run test, 2 = apply stored, 3 = cancel test.</summary>
    public static byte[] SetPersonalAnc(byte op) => Build(0x0412, new[] { op });

    public static bool? DecodePersonalAncStored(byte[] d)
    {
        var data = ExtractReply(d, 0x1A);
        return (data != null && data.Length > 0) ? data[0] != 0 : null;
    }

    public static int? DecodePersonalAncResult(byte[] d) =>
        (d.Length >= 11 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x0B) ? d[10] : null;

    // ── Tap Sensitivity (0x0133/0x042D) & Game Sound (0x012B/0x0423) ─
    public static byte[] SetTapSensitivity(int level) => Build(0x042D, new[] { (byte)Math.Clamp(level, 1, 5) });

    public static (int Level, int DefaultLevel)? DecodeTapSensitivity(byte[] d)
    {
        var data = ExtractReply(d, 0x33);
        if (data == null || data.Length < 2) return null;
        int lvl = data[0], def = data[1];
        return (lvl >= 1 && lvl <= 5) ? (lvl, (def >= 1 && def <= 5) ? def : 3) : null;
    }

    public static byte[] SetGameSound(byte type) => Build(0x0423, new byte[] { type, 0x01 });

    public record GameSoundState(byte Selected, byte[] Available);

    public static GameSoundState? DecodeGameSound(byte[] d)
    {
        var data = ExtractReply(d, 0x2B);
        if (data == null || data.Length < 2) return null;
        byte sel = data[0];
        int count = data[1];
        int end = Math.Min(data.Length, 2 + count);
        var list = new List<byte>();
        for (int i = 2; i < end; i++) list.Add(data[i]);
        if (!list.Contains(0)) list.Insert(0, 0);
        return new GameSoundState(sel, list.ToArray());
    }

    // ── Preferred Device, Auto-Switch (0x0413) & realme 0x040B ──────
    public static byte[] SetPreferredDevice(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return Build(0x0429, new byte[] { 0x04, 0x00 });
        var parts = mac.Replace('-', ':').Split(':');
        if (parts.Length != 6) return Build(0x0429, new byte[] { 0x04, 0x00 });
        var pl = new byte[8];
        pl[0] = 0x04; pl[1] = 0x01;
        for (int i = 0; i < 6; i++)
        {
            if (!byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber, null, out pl[i + 2]))
                return Build(0x0429, new byte[] { 0x04, 0x00 });
        }
        return Build(0x0429, pl);
    }

    public static bool TryDecodePreferredDevice(byte[] d, out string? mac)
    {
        mac = null;
        var data = ExtractReply(d, 0x32);
        if (data == null || data.Length < 2 || data[0] != 0x02) return false;
        if (data[1] == 0x00) { mac = null; return true; }
        if (data[1] == 0x01 && data.Length >= 8)
        {
            mac = string.Join(":", Enumerable.Range(2, 6).Select(i => $"{data[i]:X2}"));
            return true;
        }
        return false;
    }

    public static byte[] SetDualAutoSwitch(bool on) => Build(0x0413, new byte[] { 0x08, 0x00, (byte)(on ? 1 : 0) });

    /// <summary>realme Link dual-connect action (0x040B): op 00=disconnect, 01=connect, 02=forget.</summary>
    public static byte[]? SetRealmeDeviceAction(byte op, string mac)
    {
        var parts = mac.Replace('-', ':').Split(':');
        if (parts.Length != 6) return null;
        var pl = new byte[8];
        pl[0] = 0x01;
        for (int i = 0; i < 6; i++)
        {
            if (!byte.TryParse(parts[5 - i], System.Globalization.NumberStyles.HexNumber, null, out pl[i + 1]))
                return null;
        }
        pl[7] = op;
        return Build(0x040B, pl);
    }

    // ── realme 3-band Dynamic Sound (0x012C / 0x041B) ───────────────
    public static byte[] SetRealmeDynamicBand(byte band, int level)
    {
        int v = Math.Clamp(level, -5, 5);
        return Build(0x041B, new byte[] { 0xFB, 0x05, unchecked((byte)v), band });
    }

    public static Dictionary<byte, int>? DecodeRealmeDynamicSound(byte[] d)
    {
        if (ExtractReply(d, 0x2C) is byte[] data && data.Length > 0)
        {
            int count = data[0];
            var map = new Dictionary<byte, int>();
            int pos = 1;
            for (int k = 0; k < count && pos + 3 < data.Length; k++, pos += 4)
            {
                if (data[pos] == 0xFB && data[pos + 1] == 0x05)
                    map[data[pos + 3]] = (sbyte)data[pos + 2];
            }
            return map.Count > 0 ? map : null;
        }
        if (d.Length >= 13 && d[4] == 0x08 && d[5] == 0x05 && d[9] == 0xFB && d[10] == 0x05)
            return new Dictionary<byte, int> { [d[12]] = (sbyte)d[11] };
        return null;
    }

    // ── Push 0x05 (Game Mode) & Push 0x0F (Public Event) ────────────
    public static bool? DecodeGameModePush(byte[] d, string? productId)
    {
        if (d.Length < 11 || d[4] != 0x04 || d[5] != 0x02 || d[9] != 0x05) return null;
        if (productId != null && productId.ToUpperInvariant() is "062410" or "062810" or "063010" or "063410" && d.Length >= 13)
            return d[12] == 1;
        return d[10] == 1;
    }

    public readonly record struct PublicEvent(int? PromptVolume, bool HasPreferredDevice, string? PreferredDeviceMac, int? TapSensitivity);

    public static PublicEvent? DecodePublicEvent(byte[] d)
    {
        if (d.Length < 13 || d[4] != 0x04 || d[5] != 0x02 || d[9] != 0x0F) return null;
        ushort flags = (ushort)(d[10] | (d[11] << 8));
        if ((flags & 0x0001) != 0 && d[12] >= 1 && d[12] <= 10)
            return new PublicEvent(d[12], false, null, null);
        if ((flags & 0x0004) != 0)
        {
            if (d[12] == 0) return new PublicEvent(null, true, null, null);
            if (d.Length >= 19)
            {
                string mac = string.Join(":", Enumerable.Range(0, 6).Reverse().Select(i => $"{d[13 + i]:X2}"));
                return new PublicEvent(null, true, mac, null);
            }
        }
        if ((flags & 0x0010) != 0 && d[12] >= 1 && d[12] <= 5)
            return new PublicEvent(null, false, null, d[12]);
        return null;
    }

    // ── Golden Sound Calibration & Biquad Radar Math ────────────────
    public static readonly sbyte[] GoldenSliderStops =
    {
        -120, -88, -55, -52, -49, -45, -41, -38, -35, -30, -25, -22, -19, -15, -11, -8, -5, -1, 3, 5, 7, 10, 13, 15, 17
    };
    public static readonly sbyte[] GoldenSnapStops = { -55, -49, -41, -35, -25, -19, -11, -5, 3, 7, 13, 17 };
    public const int GoldenStartIndex = 9;  // -30 dB
    public const int GoldenLoudIndex  = 21; // +10 dB warning
    public static readonly double[] GoldenRadarFreqs  = { 80, 10000, 4800, 2400, 1200, 250 };
    public static readonly double[] GoldenRadarScales = { 7.5, 15, 15, 12.5, 12.5, 7.5 };

    public static sbyte SnapGoldenValue(sbyte raw)
    {
        sbyte best = -25;
        int bestDiff = int.MaxValue;
        foreach (var s in GoldenSnapStops)
        {
            int diff = Math.Abs(s - raw);
            if (diff < bestDiff) { bestDiff = diff; best = s; }
        }
        return best;
    }

    private static byte[] UidBE(uint uid) => new byte[]
    {
        (byte)((uid >> 24) & 0xFF), (byte)((uid >> 16) & 0xFF), (byte)((uid >> 8) & 0xFF), (byte)(uid & 0xFF)
    };

    private static byte[] EncodeGoldenValues(sbyte[] values)
    {
        var outB = new byte[36];
        for (int i = 0; i < 12; i++)
        {
            outB[i * 3]     = (byte)(i < 6 ? 1 : 2);
            outB[i * 3 + 1] = (byte)((i % 6) + 1);
            outB[i * 3 + 2] = unchecked((byte)(i < values.Length ? values[i] : (sbyte)-25));
        }
        return outB;
    }

    public static byte[] GoldenEarScan(bool start, uint uid)
    {
        var u = UidBE(uid);
        return Build(0x040D, new byte[] { 0x04, (byte)(start ? 1 : 0), u[0], u[1], u[2], u[3] });
    }

    public static byte[] GoldenHearingTest(bool start) => Build(0x040D, new byte[] { 0x02, (byte)(start ? 1 : 0) });

    public static byte[] GoldenTone(byte side, byte freqIndex, sbyte level) =>
        Build(0x040E, new byte[] { 0x03, 0x01, side, freqIndex, unchecked((byte)level) });

    public static readonly byte[] GOLDEN_TONE_STOP = Build(0x040E, new byte[] { 0x04 });

    public static byte[] GoldenFilterQuery(uint uid, sbyte[] values)
    {
        var pl = new List<byte> { 0x0C };
        pl.AddRange(EncodeGoldenValues(values));
        pl.AddRange(UidBE(uid));
        return Build(0x0116, pl.ToArray());
    }

    public static byte[] GoldenScanFilterQuery(uint uid, byte[] scan)
    {
        var pl = new List<byte> { (byte)(scan.Length & 0xFF), (byte)((scan.Length >> 8) & 0xFF) };
        pl.AddRange(scan);
        pl.AddRange(UidBE(uid));
        return Build(0x011F, pl.ToArray());
    }

    public static List<byte[]> GoldenApplyPackets(uint uid, string name, sbyte[] values, byte[] scan, byte desc)
    {
        var pkts = new List<byte[]>();
        if (desc != 0)
            pkts.Add(Build(0x0411, new byte[] { 0x01, 0x01, 0x01, 0x00, desc }));
        var nameBytes = Encoding.UTF8.GetBytes(name ?? "");
        if (nameBytes.Length > 24) nameBytes = nameBytes[..24];
        var commit = new List<byte> { 0x03, 0x0C };
        commit.AddRange(EncodeGoldenValues(values));
        commit.AddRange(UidBE(uid));
        commit.AddRange(nameBytes);
        pkts.Add(Build(0x040E, commit.ToArray()));
        if (scan != null && scan.Length > 0)
        {
            var scanPl = new List<byte> { 0x03, (byte)(scan.Length & 0xFF), (byte)((scan.Length >> 8) & 0xFF) };
            scanPl.AddRange(scan);
            scanPl.AddRange(UidBE(uid));
            pkts.Add(Build(0x0415, scanPl.ToArray()));
        }
        pkts.Add(Switch(FeatureId.GoldenSound, true));
        return pkts;
    }

    public sealed class GoldenRecord
    {
        public uint Uid { get; set; }
        public string Name { get; set; } = "Golden Sound";
        public sbyte[] Values { get; set; } = Enumerable.Repeat((sbyte)-25, 12).ToArray();
        public byte[] Scan { get; set; } = Array.Empty<byte>();
        public byte Desc { get; set; }
    }

    public sealed record GoldenFilterReply(uint Uid, double SampleRate, byte EnhanceType, double[] LeftBiquads, double[] RightBiquads);

    public static GoldenRecord? DecodeGoldenActive(byte[] d)
    {
        var data = ExtractReply(d, 0x15);
        if (data == null || data.Length < 42 || data[0] != 0x03 || data[1] != 0x0C) return null;
        var vals = new sbyte[12];
        for (int i = 0; i < 12; i++) vals[i] = (sbyte)data[2 + i * 3 + 2];
        uint uid = ((uint)data[38] << 24) | ((uint)data[39] << 16) | ((uint)data[40] << 8) | data[41];
        string name = data.Length > 42 ? Encoding.UTF8.GetString(data, 42, data.Length - 42).Trim('\0', ' ') : "";
        return new GoldenRecord { Uid = uid, Name = string.IsNullOrEmpty(name) ? "Golden Sound" : name, Values = vals };
    }

    public static (uint Uid, byte[] Scan)? DecodeGoldenActiveScan(byte[] d)
    {
        var data = ExtractReply(d, 0x1E);
        if (data == null || data.Length < 8 || data[0] != 0x03) return null;
        int len = data[1] | (data[2] << 8);
        if (len <= 0 || data.Length < 3 + len + 4) return null;
        var scan = data[3..(3 + len)];
        int u = 3 + len;
        uint uid = ((uint)data[u] << 24) | ((uint)data[u + 1] << 16) | ((uint)data[u + 2] << 8) | data[u + 3];
        return (uid, scan);
    }

    public static (byte Kind, byte Status)? DecodeGoldenStatusPush(byte[] d) =>
        (d.Length >= 12 && d[4] == 0x04 && d[5] == 0x02 && d[9] == 0x08) ? (d[10], d[11]) : null;

    public static (uint Uid, byte[] Scan)? DecodeGoldenEarScanPush(byte[] d)
    {
        if (d.Length < 18 || d[4] != 0x04 || d[5] != 0x02 || d[9] != 0x0E) return null;
        int len = d[11] | (d[12] << 8);
        if (len <= 0 || d.Length < 13 + len + 4) return null;
        var scan = d[13..(13 + len)];
        int u = 13 + len;
        uint uid = ((uint)d[u] << 24) | ((uint)d[u + 1] << 16) | ((uint)d[u + 2] << 8) | d[u + 3];
        return (uid, scan);
    }

    public static GoldenFilterReply? DecodeGoldenFilter(byte[] d)
    {
        bool isScan = d.Length >= 6 && d[4] == 0x1F && d[5] == 0x81;
        bool isHear = d.Length >= 6 && d[4] == 0x16 && d[5] == 0x81;
        if (!isScan && !isHear) return null;
        var data = ExtractReply(d, isScan ? (byte)0x1F : (byte)0x16);
        if (data == null || data.Length < 10) return null;
        uint uid = ((uint)data[0] << 24) | ((uint)data[1] << 16) | ((uint)data[2] << 8) | data[3];
        int pos = 5;
        double rate = 44100.0;
        byte enhance = 0;
        if (isScan)
        {
            if (data.Length < 13) return null;
            rate = data[pos] | (data[pos + 1] << 8);
            if (rate < 8000) rate = 44100.0;
            pos += 2;
        }
        if (pos + 3 > data.Length) return null;
        int count = data[pos] | (data[pos + 1] << 8);
        pos += 3;
        if (isHear)
        {
            if (pos >= data.Length) return null;
            enhance = data[pos++];
        }
        if (count <= 0 || count % 12 != 0 || pos + count * 4 > data.Length) return null;
        var floats = new double[count];
        for (int i = 0; i < count; i++)
            floats[i] = BitConverter.ToSingle(data, pos + i * 4);
        int half = count / 2;
        return new GoldenFilterReply(uid, rate, enhance, floats[..half], floats[half..]);
    }

    public static double BiquadDb(double[] coeffs, double freq, double sampleRate)
    {
        if (coeffs == null || coeffs.Length < 6 || sampleRate <= 0) return 0;
        double w = 2.0 * Math.PI * freq / sampleRate;
        double cw = Math.Cos(w), sw = Math.Sin(w);
        double c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);
        double total = 0;
        for (int i = 0; i + 5 < coeffs.Length; i += 6)
        {
            double a0 = coeffs[i], a1 = coeffs[i + 1], a2 = coeffs[i + 2];
            double b0 = coeffs[i + 3], b1 = coeffs[i + 4], b2 = coeffs[i + 5];
            double numRe = b0 + b1 * cw + b2 * c2;
            double numIm = -(b1 * sw + b2 * s2);
            double denRe = a0 + a1 * cw + a2 * c2;
            double denIm = -(a1 * sw + a2 * s2);
            double numMag = Math.Sqrt(numRe * numRe + numIm * numIm);
            double denMag = Math.Max(1e-9, Math.Sqrt(denRe * denRe + denIm * denIm));
            total += 20.0 * Math.Log10(Math.Max(1e-9, numMag / denMag));
        }
        return total;
    }

    public static (double[] Left, double[] Right) GoldenRadarRadii(GoldenFilterReply hearing, GoldenFilterReply? scan = null)
    {
        var left = new double[6];
        var right = new double[6];
        for (int i = 0; i < 6; i++)
        {
            double f = GoldenRadarFreqs[i], sc = GoldenRadarScales[i];
            double dbL = BiquadDb(hearing.LeftBiquads, f, hearing.SampleRate);
            double dbR = BiquadDb(hearing.RightBiquads, f, hearing.SampleRate);
            if (scan != null)
            {
                dbL += BiquadDb(scan.LeftBiquads, f, scan.SampleRate);
                dbR += BiquadDb(scan.RightBiquads, f, scan.SampleRate);
            }
            left[i]  = Math.Clamp(10.0 - Math.Abs(dbL) * 10.0 / sc, 2.0, 10.0);
            right[i] = Math.Clamp(10.0 - Math.Abs(dbR) * 10.0 / sc, 2.0, 10.0);
        }
        return (left, right);
    }

    public static (double[] Left, double[] Right) GoldenRadarFallback(sbyte[] values)
    {
        var left = new double[6];
        var right = new double[6];
        for (int i = 0; i < 6; i++)
        {
            double lv = i < values.Length ? values[i] : -25;
            double rv = (i + 6) < values.Length ? values[i + 6] : -25;
            left[i]  = Math.Clamp(10.0 - Math.Max(0, (lv + 55.0) / 72.0) * 7.5, 2.0, 10.0);
            right[i] = Math.Clamp(10.0 - Math.Max(0, (rv + 55.0) / 72.0) * 7.5, 2.0, 10.0);
        }
        return (left, right);
    }
}
