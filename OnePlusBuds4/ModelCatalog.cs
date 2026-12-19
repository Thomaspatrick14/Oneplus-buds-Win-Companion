using System;
using System.Collections.Generic;
using System.Linq;

namespace OnePlusBuds4;

public enum EarbudFormFactor { Tws, Ows, Neck }

public record NoiseMaskOption(string Label, ushort Mask);
public record EqPresetOption(byte Id, string Label);

public record NoiseProfile(
    ushort AncSend, ushort OffSend, ushort OffReply,
    ushort TransSend, ushort TransReply, ushort AdaptiveMask, ushort VocalTransMask,
    NoiseMaskOption[] Levels, NoiseMaskOption[] AdaptiveScopes, bool IsLegacy)
{
    public bool IsSupported => AncSend != 0 || TransSend != 0 || AdaptiveMask != 0;
    public bool HasAnc => AncSend != 0;
    public bool HasOff => OffSend != 0;
    public bool HasTransparency => TransSend != 0;
    public bool HasAdaptive => AdaptiveMask != 0;
    public bool HasAdaptiveScopes => AdaptiveScopes.Length > 0;
    public bool HasVocalTransparency => VocalTransMask != 0;
}

public record EarbudProfile(
    string Id, string Name, string[] Aliases, string Brand, EarbudFormFactor FormFactor, string Uuid,
    NoiseProfile Noise, EqPresetOption[] EqPresets, int[] CustomEqBands, byte[] SpatialTypes,
    bool SupportsBassWave, bool SupportsGameMode, bool SupportsWearDetection, bool SupportsHiResAudio,
    int MultiConnectLevel, bool SupportsGoldenSound, bool SupportsPersonalAnc, bool SupportsAutoVolume,
    bool SupportsPromptVolume, bool SupportsFindEarbuds, bool SupportsZenMode, bool SupportsPinch, bool SupportsGestures,
    bool SupportsSpeechPerception, bool SupportsHeadMotion, bool SupportsSleepDetection,
    bool SupportsVoiceCommand, bool SupportsSwiftPair, bool SupportsGmnVoiceAssist)
{
    public bool SupportsCustomEq => CustomEqBands.Length > 0;
    public bool SupportsSpatialAudio => SpatialTypes.Length >= 2;
    public bool SupportsHeadTracking => Array.IndexOf(SpatialTypes, (byte)2) >= 0;
    public bool SupportsDualConnection => MultiConnectLevel >= 1;
    public bool SupportsMultiConnectManager => MultiConnectLevel >= 2;
    public bool IsPro3 => Id == "064014";
    public bool IsPro4 => Id == "067814";
    public bool IsRealme => Brand.Equals("realme", StringComparison.OrdinalIgnoreCase);

    /// <summary>Models supporting the ~8s Golden Sound ear-canal acoustic scan (0x040D 04 01).</summary>
    public bool SupportsHearingScan => Id is "067814" or "064014" or "065414" or "062014" or "063414"
        or "06EC10" or "067410" or "063C10" or "068C10" or "06C010" or "06BC10";

    /// <summary>realme models using 3-band Dynamic Sound (0x012C / 0x041B with band index 0/1/2).</summary>
    public bool SupportsDynamicSound3Band => Id is "064C12" or "064812" or "063412" or "062C12" or "061812" or "066812";

    public bool SupportsWindNoise => IsRealme && Noise.IsSupported;
    // Only open-ear clip models (OPPO Enco Clip2, OnePlus Buds Clip) implement switch 0x16 fall detection
    public bool SupportsFallDetection => Id is "06E010" or "06E410";

    public bool HasSmartFeatures =>
        SupportsGameMode || SupportsHiResAudio || SupportsWearDetection || SupportsGoldenSound
        || SupportsPersonalAnc || SupportsAutoVolume || SupportsPromptVolume || SupportsFindEarbuds
        || SupportsZenMode || SupportsSpeechPerception || SupportsHeadMotion
        || SupportsSleepDetection || SupportsVoiceCommand || SupportsSwiftPair
        || SupportsWindNoise || SupportsFallDetection;

    public byte[] SwitchIdsToQuery()
    {
        var ids = new List<byte> { 0x05 }; // HeyMelody PollCommandManager always prepends 0x05
        if (SupportsWearDetection)    ids.Add(BudsConnection.FeatureId.WearDetection);
        if (SupportsGameMode)
        {
            ids.Add(BudsConnection.FeatureId.GameMode);
            ids.Add(BudsConnection.FeatureId.GameModeMain);
        }
        if (SupportsGoldenSound)      ids.Add(BudsConnection.FeatureId.GoldenSound);
        if (SupportsPersonalAnc)      ids.Add(BudsConnection.FeatureId.PersonalAnc);
        if (SupportsZenMode)          ids.Add(BudsConnection.FeatureId.ZenMode);
        if (SupportsDualConnection)   ids.Add(BudsConnection.FeatureId.DualConnection);
        if (SupportsFallDetection)    ids.Add(BudsConnection.FeatureId.LostReminder);
        if (SupportsHiResAudio)       ids.Add(BudsConnection.FeatureId.HiResAudio);
        if (SupportsVoiceCommand)     ids.Add(BudsConnection.FeatureId.VoiceCommand);
        if (SupportsWindNoise)        ids.Add(BudsConnection.FeatureId.WindNoise);
        if (SupportsSpatialAudio)     ids.Add(BudsConnection.FeatureId.SpatialSwitch);
        if (SupportsAutoVolume)       ids.Add(BudsConnection.FeatureId.AutoVolume);
        if (SupportsBassWave)         ids.Add(BudsConnection.FeatureId.BassWave);
        if (IsRealme)
        {
            ids.Add(BudsConnection.FeatureId.VocalEnhance);
            ids.Add(BudsConnection.FeatureId.VirtualBass);
        }
        if (SupportsSpeechPerception) ids.Add(BudsConnection.FeatureId.SpeechPerception);
        if (SupportsSwiftPair)        ids.Add(BudsConnection.FeatureId.SwiftPair);
        if (SupportsSleepDetection)   ids.Add(BudsConnection.FeatureId.SleepDetection);
        if (SupportsHeadMotion)       ids.Add(BudsConnection.FeatureId.HeadMotion);
        if (SupportsGmnVoiceAssist)   ids.Add(BudsConnection.FeatureId.GmnVoiceAssist);
        return ids.ToArray();
    }
}

/// <summary>Complete 85-model catalog generated from HeyMelody 17.6.5 compatibility whitelist.</summary>
public static class ModelCatalog
{
    public static readonly EarbudProfile[] All =
    {
        new EarbudProfile("06EC10", "OPPO Enco X4", new[] { "OPPO Enco Bohr" }, "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, new NoiseMaskOption[] { new("Less noise", 0x1000), new("Standard", 0x2000), new("More noise", 0x4000) }, false),
            new EqPresetOption[] { new(0x00, "Dynaudio Original"), new(0x07, "Dynaudio Hi-Res"), new(0x02, "Clear Vocals"), new(0x01, "Crisp Highs"), new(0x03, "Thundering Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1, 2 },
            true, true, true, true,
            2, true, false, true,
            true, true, true, true, true,
            true, true, true, true, true, true),
        new EarbudProfile("067410", "OPPO Enco X3", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0200, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x01, "Hi-Res Detail"), new(0x02, "Clear Vocals"), new(0x03, "Thundering Bass"), new(0x07, "Dynaudio") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1, 2 },
            false, true, true, true,
            1, true, false, true,
            false, true, false, true, true,
            false, false, false, false, false, false),
        new EarbudProfile("063C10", "OPPO Enco X2", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0200, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x03, "Joe Hisaishi"), new(0x00, "Dynaudio Original"), new(0x01, "Dynaudio Simple"), new(0x02, "Dynaudio Punchy") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, true, true,
            1, true, true, false,
            false, true, false, true, true,
            false, false, false, true, false, false),
        new EarbudProfile("061410", "OPPO Enco X", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0008, 0x0001, 0x0001, 0x0002, 0x0002, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0008), new("Low", 0x0004) }, Array.Empty<NoiseMaskOption>(), true),
            new EqPresetOption[] { new(0x00, "Default"), new(0x01, "Dynaudio Simple"), new(0x02, "Dynaudio Warm") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, false, true, true,
            0, true, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06E010", "OPPO Enco Clip2", new[] { "OPPO Enco Nobel" }, "oppo", EarbudFormFactor.Ows, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x03, "Vibrant"), new(0x02, "Clear Vocals"), new(0x04, "Dynaudio") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, true,
            2, false, false, true,
            true, false, false, false, true,
            false, false, false, true, true, false),
        new EarbudProfile("06B810", "OPPO Enco Clip", Array.Empty<string>(), "oppo", EarbudFormFactor.Ows, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Default"), new(0x01, "Vibrant"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, false,
            1, false, false, true,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06BC10", "OPPO Enco X3s", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x01, "Clear Vocals"), new(0x02, "Thundering Bass"), new(0x03, "Dynaudio") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, true, true,
            1, true, false, true,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066810", "OPPO Enco X3i", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            true, true, true, true,
            1, true, false, true,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("068C10", "OPPO Enco Free4", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x01, "Clear Vocals"), new(0x02, "Thundering Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, true, true,
            1, true, false, true,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06C010", "OPPO Enco Free4（丹拿版）", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x01, "Clear Vocals"), new(0x02, "Thundering Bass"), new(0x03, "Dynaudio") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, true, true,
            1, true, false, true,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066010", "OPPO Enco Free3", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Natural Inspiration") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, true,
            1, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062010", "OPPO Enco Free2", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0008, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Classic"), new(0x01, "Dynamic bass"), new(0x02, "Clear Vocals"), new(0x03, "Bright & clear") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, true, false,
            1, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("064010", "OPPO Enco Free2i", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0008, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Classic"), new(0x01, "Dynamic bass"), new(0x02, "Clear Vocals"), new(0x03, "Bright & clear") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, true, false,
            1, false, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("060410", "OPPO Enco Free", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06C410", "OPPO Enco Air5 Pro", new[] { "OPPO Enco Einstein 1", "OPPO Enco Einstein 3" }, "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x02, "Clear Vocals"), new(0x01, "Thundering Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("06C810", "OPPO Enco Air5s", new[] { "OPPO Enco Laplace 1", "OPPO Enco Laplace 2" }, "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x02, "Clear Vocals"), new(0x01, "Thundering Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("06E810", "OPPO Enco Air5s（星光版）", new[] { "OPPO Enco Laplace 3" }, "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x02, "Clear Vocals"), new(0x01, "Thundering Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("06D810", "OPPO Enco Air5", new[] { "OPPO Enco ohm DO", "OPPO Enco ohm EX", "OPPO Enco ohm" }, "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x01, "Clear Vocals"), new(0x02, "Thundering Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, true, false,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("067C10", "OPPO Enco Air4 Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, true,
            1, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06F010", "OPPO Enco Air4s", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, true, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06B050", "OPPO Enco Air4（新声版）", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bass boost"), new(0x01, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("069010", "OPPO Enco Air4", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, true, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065C10", "OPPO Enco Air3 Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Natural Inspiration") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, true,
            1, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("064C10", "OPPO Enco Air3", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("067010", "OPPO Enco Air3i", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("067810", "OPPO Enco Air3s", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("063810", "OPPO Enco Air2 Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0008, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, true, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066C10", "OPPO Enco Air2（新声版）", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("063410", "OPPO Enco Air2", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("069850", "OPPO Enco Air4i", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bass boost"), new(0x01, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("068810", "OPPO Enco Air 3i", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("064410", "OPPO Enco Air2i", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("061810", "OPPO Enco Air", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062810", "OPPO Enco Air Lite", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06B450", "OPPO Enco R5", new[] { "OPPO Enco xiapu OF" }, "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bass boost"), new(0x01, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06AC50", "OPPO Enco R4", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bass boost"), new(0x01, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("069C10", "OPPO Enco R3 Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Galactic Monologue"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, true,
            1, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("068410", "OPPO Enco R3", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Reno Galaxy"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065010", "OPPO Enco R Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0008, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Reno Dawn"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, true, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065810", "OPPO Enco R2", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Reno Sunrise"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("063010", "OPPO Enco R", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals"), new(0x03, "Gentle") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("060C10", "OPPO Enco W51", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, true, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("060810", "OPPO Enco W31", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, false, false, false, false,
            false, false, false, false, false, false),
        new EarbudProfile("061C10", "OPPO Enco Play", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06F450", "OPPO Enco Buds3s", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Pure Sound"), new(0x02, "Clear Vocals"), new(0x01, "Thundering Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06A010", "OPPO Enco Buds3 Pro+", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, true, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06A850", "OPPO Enco Buds3 Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bass boost"), new(0x01, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("068010", "OPPO Enco Buds2 Pro", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Bass"), new(0x01, "Bold") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("06A450", "OPPO Enco Buds3", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bass boost"), new(0x01, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("064810", "OPPO Enco Buds2", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x01, "Bass boost"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062410", "OPPO Enco Buds", Array.Empty<string>(), "oppo", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("050C10", "OPPO Enco M33", Array.Empty<string>(), "oppo", EarbudFormFactor.Neck, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Nature Balance"), new(0x02, "Bold"), new(0x03, "Clear Vocals"), new(0x01, "Bass boost") }, Array.Empty<int>(), Array.Empty<byte>(),
            true, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("050410", "OPPO Enco M31", Array.Empty<string>(), "oppo", EarbudFormFactor.Neck, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, false, false, false, false,
            false, false, false, false, false, false),
        new EarbudProfile("067414", "OnePlus Flow Buds", new[] { "OnePlus Nord Buds Laplace 4" }, "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("067814", "OnePlus Buds Pro 4", new[] { "OnePlus Buds Bohr" }, "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, new NoiseMaskOption[] { new("Less noise", 0x1000), new("Standard", 0x2000), new("More noise", 0x4000) }, false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Bold"), new(0x02, "Serenade"), new(0x03, "Bass"), new(0x07, "Dynaudio") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1, 2 },
            true, true, true, true,
            2, true, false, true,
            true, true, true, true, true,
            true, true, true, true, true, true),
        new EarbudProfile("064014", "OnePlus Buds Pro 3", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Bold"), new(0x02, "Serenade"), new(0x03, "Bass"), new(0x07, "Dynaudio") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1, 2 },
            true, true, true, true,
            1, true, false, true,
            false, true, false, true, true,
            false, false, false, false, false, false),
        new EarbudProfile("06E410", "OnePlus Buds Clip", new[] { "OnePlus Open Nobel" }, "OnePlus", EarbudFormFactor.Ows, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Vibrant"), new(0x02, "Serenade"), new(0x04, "Dynaudio") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, true,
            2, false, false, true,
            true, false, false, false, true,
            false, false, false, true, true, false),
        new EarbudProfile("065C14", "OnePlus Open Buds", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Ows, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Default"), new(0x01, "Vibrant"), new(0x02, "Clear Vocals") }, Array.Empty<int>(), new byte[] { 0, 1 },
            false, true, true, false,
            1, false, false, true,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062014", "OnePlus Buds Pro 2", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Bold"), new(0x02, "Serenade"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, true, true, true,
            1, true, true, true,
            false, true, true, true, true,
            false, false, false, false, false, false),
        new EarbudProfile("063414", "OnePlus Buds Pro 2R", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Bold"), new(0x02, "Serenade"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, true, true, true,
            1, true, true, true,
            false, true, true, true, true,
            false, false, false, false, false, false),
        new EarbudProfile("063014", "OnePlus Buds Pro 2（轻享版）", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Bold"), new(0x02, "Serenade"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, true, true, true,
            1, true, true, true,
            false, true, true, true, true,
            false, false, false, false, false, false),
        new EarbudProfile("060C14", "OnePlus Buds Pro", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0010, 0x0001, 0x0001, 0x0002, 0x0002, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0008), new("Low", 0x0004), new("Auto", 0x0010) }, Array.Empty<NoiseMaskOption>(), true),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Bold"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            false, false, true, false,
            1, true, false, false,
            false, true, true, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065414", "OnePlus Buds 4", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Clear Vocals"), new(0x02, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            1, true, false, true,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("063C14", "OnePlus Buds 3", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            1, true, false, true,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066414", "OnePlus Buds Ace 3", new[] { "OnePlus Nord Buds Einstein 1" }, "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("064C14", "OnePlus Buds Ace 2", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x03, "Balanced"), new(0x04, "Clear Vocals"), new(0x05, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, false, false,
            1, true, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("061014", "OnePlus Buds Z2", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0008, 0x0001, 0x0001, 0x0002, 0x0002, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0008), new("Low", 0x0004) }, Array.Empty<NoiseMaskOption>(), true),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Bold"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            false, false, true, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("060814", "OnePlus Buds Z", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("068814", "OnePlus Buds Z", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062814", "OnePlus Buds Ace", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Bold"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, true, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066814", "OnePlus Nord Buds 4 Pro", new[] { "OnePlus Nord Buds Einstein 2" }, "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("067014", "OnePlus Nord Buds 4", new[] { "OnePlus Nord Buds ohm EX" }, "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Clear Vocals"), new(0x02, "Bass") }, new[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, false,
            2, true, false, false,
            true, false, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("064414", "OnePlus Nord Buds 3 Pro", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x03, "Balanced"), new(0x04, "Clear Vocals"), new(0x05, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            1, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065014", "OnePlus Nord Buds 3", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x03, "Balanced"), new(0x04, "Clear Vocals"), new(0x05, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, false, false,
            1, true, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062414", "OnePlus Nord Buds 2", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Bold"), new(0x03, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, true, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066054", "OnePlus Buds 3V", new[] { "OnePlus Nord Curie DO" }, "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("064814", "OnePlus Buds V", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Bass"), new(0x01, "Bold") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("061414", "OnePlus Buds N", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Bold"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065854", "OnePlus Nord Buds 3r", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, false,
            1, false, false, false,
            true, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062C14", "OnePlus Nord Buds 2r", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Bass"), new(0x01, "Bold") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("061C14", "OnePlus Nord Buds CE", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x01, "Bass"), new(0x00, "Balanced"), new(0x02, "Clear Vocals"), new(0x03, "Gentle") }, Array.Empty<int>(), Array.Empty<byte>(),
            false, true, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("060414", "OnePlus Buds", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("068414", "OnePlus Buds", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Tws, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            Array.Empty<EqPresetOption>(), Array.Empty<int>(), Array.Empty<byte>(),
            false, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("051014", "OnePlus Bullets Wireless Z3", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Neck, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x03, "Clear Vocals"), new(0x01, "Bass"), new(0x02, "Bold") }, Array.Empty<int>(), new byte[] { 0, 1 },
            true, false, false, false,
            0, false, false, false,
            false, false, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("050C14", "OnePlus BulletsWireless Z2 ANC", Array.Empty<string>(), "OnePlus", EarbudFormFactor.Neck, "00001107-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0001, 0x0002, 0x0002, 0x0004, 0x0004, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x02, "Bold"), new(0x03, "Clear Vocals"), new(0x01, "Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, false, false, false,
            0, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        // ── realme / DIZO models (same OPPO AA RFCOMM protocol) ──
        new EarbudProfile("066812", "realme Buds Air 8 Pro", new[] { "realme Buds Air8 Pro" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals"), new(0x03, "Clear Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, true, true,
            true, true, false, true, true,
            false, false, false, false, true, false),
        new EarbudProfile("064C12", "realme Buds Air 7 Pro", new[] { "realme Buds Air7 Pro" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0800, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals"), new(0x03, "Clear Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, true, true,
            true, true, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("064812", "realme Buds Air 7", new[] { "realme Buds Air7" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals"), new(0x03, "Clear Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, false, false,
            true, true, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("063412", "realme Buds Air 6 Pro", new[] { "realme Buds Air6 Pro" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals"), new(0x03, "Clear Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("062C12", "realme Buds Air 6", new[] { "realme Buds Air6" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals"), new(0x03, "Clear Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, Array.Empty<byte>(),
            true, true, true, true,
            1, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("061812", "realme Buds Air 5 Pro", new[] { "realme Buds Air5 Pro" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040), new("Auto", 0x0080) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals"), new(0x03, "Clear Bass") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, true, true,
            2, true, true, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("066452", "realme Buds T500 Pro", Array.Empty<string>(), "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, false, false,
            2, false, false, false,
            true, true, false, false, true,
            false, false, false, false, true, false),
        new EarbudProfile("063C52", "realme Buds T310", new[] { "realme Buds N1" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, false, false,
            2, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("065452", "realme Buds T200", new[] { "realme Buds T200x" }, "realme", EarbudFormFactor.Tws, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, Array.Empty<NoiseMaskOption>(), Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            false, true, false, true,
            2, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false),
        new EarbudProfile("050C12", "realme Buds Wireless 5 ANC", new[] { "realme Buds Wireless 3" }, "realme", EarbudFormFactor.Neck, "0000079A-D102-11E1-9B23-00025B00A5A5",
            new NoiseProfile(0x0002, 0x0001, 0x0008, 0x0004, 0x0100, 0x0000, 0x0000, new NoiseMaskOption[] { new("High", 0x0010), new("Moderate", 0x0020), new("Low", 0x0040) }, Array.Empty<NoiseMaskOption>(), false),
            new EqPresetOption[] { new(0x00, "Balanced"), new(0x01, "Pure Bass"), new(0x02, "Clear Vocals") }, new[] { 62, 250, 1000, 4000, 8000, 16000 }, new byte[] { 0, 1 },
            true, true, false, false,
            2, false, false, false,
            false, true, false, false, true,
            false, false, false, false, false, false)
    };

    public static readonly Dictionary<string, EarbudProfile> ById =
        All.GroupBy(m => m.Id.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First());

    public static readonly EarbudProfile DefaultProfile = ById["065414"]; // OnePlus Buds 4

    public static int NormalizeProductId(int raw) => raw switch
    {
        1048832 or 1048833 or 1048834 => 394260, // 060414
        1049088 or 1049089 or 1049090 => 395284, // 060814
        1081600 or 1081601 or 1081602 => 427028, // 068414
        1081856 or 1081857 or 1081858 => 428052, // 068814
        _ => raw
    };

    public static string FormatProductId(int raw) => $"{NormalizeProductId(raw):X6}";

    public static EarbudProfile Resolve(string? productId, string? deviceName)
    {
        if (!string.IsNullOrWhiteSpace(productId) && ById.TryGetValue(productId.ToUpperInvariant(), out var exact))
            return exact;
        if (string.IsNullOrWhiteSpace(deviceName))
            return DefaultProfile;
        var n = NormalizeName(deviceName);

        // Colloquial Pro aliases (exclude "Nord" so Nord Buds 3 Pro keeps its own Nord profile)
        if (!n.Contains("nord"))
        {
            if (n.Contains("buds 4 pro") || n.Contains("buds pro 4") || n.Contains("buds bohr"))
                if (ById.TryGetValue("067814", out var p4)) return p4;
            if (n.Contains("buds 3 pro") || n.Contains("buds pro 3"))
                if (ById.TryGetValue("064014", out var p3)) return p3;
            if (n.Contains("buds 2 pro") || n.Contains("buds pro 2r"))
            {
                if (n.Contains("2r") && ById.TryGetValue("063414", out var p2r)) return p2r;
                if (ById.TryGetValue("062014", out var p2)) return p2;
            }
        }

        foreach (var m in All)
        {
            if (NormalizeName(m.Name) == n) return m;
            if (m.Aliases.Any(a => NormalizeName(a) == n)) return m;
        }

        EarbudProfile? best = null;
        int bestLen = 0;
        foreach (var m in All)
        {
            foreach (var c in m.Aliases.Prepend(m.Name))
            {
                var cn = NormalizeName(c);
                if (cn.Length >= 5 && (n.Contains(cn) || cn.Contains(n)) && cn.Length > bestLen)
                {
                    best = m;
                    bestLen = cn.Length;
                }
            }
        }
        return best ?? DefaultProfile;
    }

    public static bool IsSupportedName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = NormalizeName(name);
        if (n.Contains("oneplus") && (n.Contains("buds") || n.Contains("bullets"))) return true;
        if (n.Contains("nord buds") || n.Contains("flow buds") || n.Contains("open buds")) return true;
        if (n.Contains("oppo") && n.Contains("enco")) return true;
        if (n.StartsWith("enco ")) return true;
        if (n.Contains("realme") && (n.Contains("buds") || n.Contains("air") || n.Contains("wireless"))) return true;
        if (n.Contains("dizo")) return true;
        return All.Any(m => NormalizeName(m.Name) == n || m.Aliases.Any(a => NormalizeName(a) == n));
    }

    private static string NormalizeName(string s) =>
        s.ToLowerInvariant().Replace("™", "").Replace("®", "").Replace("  ", " ").Trim();
}
