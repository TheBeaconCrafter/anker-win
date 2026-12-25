using System.Collections.Immutable;
using System.Text;

namespace AnkerWin.Core;

/// <summary>Translates between <see cref="HeadsetState"/> and one model family's packets.</summary>
public abstract class HeadsetProtocol
{
    private static readonly HeadsetProtocol[] All = [new SpaceOneProtocol(), new LifeQProtocol()];

    public abstract ImmutableArray<EqualizerPreset> Presets { get; }
    public abstract ImmutableArray<NoiseCancellingOption> NoiseCancellingOptions { get; }

    /// <summary>
    /// Picks the protocol from the model number that starts the serial number inside the state packet.
    /// Null for models this app does not know.
    /// </summary>
    public static HeadsetProtocol? Detect(byte[] stateBody) => All.FirstOrDefault(p => p.Matches(stateBody));

    public abstract HeadsetState ParseState(byte[] body);

    protected abstract bool Matches(byte[] stateBody);
    protected abstract HeadsetState WithSoundModes(HeadsetState state, ReadOnlySpan<byte> data);
    protected abstract byte[] SoundModeBytes(HeadsetState state);
    protected abstract Packet EqualizerPacket(HeadsetState state);

    /// <summary>Applies a packet the headset sent on its own. Returns null when it changes nothing we track.</summary>
    public HeadsetState? ApplyPush(HeadsetState state, Packet packet)
    {
        if (packet.Command == Command.State && Matches(packet.Body)) return ParseState(packet.Body);
        if (packet.Command == Command.BatteryLevel && packet.Body.Length >= 1)
            return state with { BatteryLevel = packet.Body[0] };
        if (packet.Command == Command.BatteryCharging && packet.Body.Length >= 1)
            return state with { IsCharging = packet.Body[0] == 1 };
        if (packet.Command == Command.SoundModes && packet.Body.Length >= state.RawSoundModes.Length)
            return WithSoundModes(state, packet.Body);
        return null;
    }

    /// <summary>
    /// The next packet needed to move from <paramref name="current"/> towards <paramref name="target"/>,
    /// with the state the headset is in once it has been accepted. Null when nothing is left to do.
    /// </summary>
    public (Packet Packet, HeadsetState Result)? NextStep(HeadsetState current, HeadsetState target)
    {
        var modes = SoundModeBytes(target);
        if (!modes.AsSpan().SequenceEqual(SoundModeBytes(current)))
        {
            // Changing the noise cancelling variant outside noise cancelling mode makes the headset
            // switch modes without saying so, so enter that mode first.
            var needsMode = current.Mode != AmbientMode.NoiseCancelling
                && target.Mode == AmbientMode.NoiseCancelling
                && current.NoiseCancellingOption != target.NoiseCancellingOption;
            var next = needsMode ? current with { Mode = AmbientMode.NoiseCancelling } : target;
            var bytes = SoundModeBytes(next);
            return (new Packet(Command.SetSoundModes, bytes), WithSoundModes(current, bytes));
        }

        if (target.Equalizer != current.Equalizer || target.HearId?.Enabled != current.HearId?.Enabled)
        {
            // The headset accepts EQ changes while HearID is on but silently drops them, so switch
            // HearID off for the change and let the next step switch it back on.
            var next = current with { Equalizer = target.Equalizer, HearId = target.HearId };
            if (target.Equalizer != current.Equalizer && next.HearId is { Enabled: true } hearId)
                next = next with { HearId = hearId with { Enabled = false } };
            return (EqualizerPacket(next), next);
        }

        if (target.AutoPlayPause is { } play && play != current.AutoPlayPause)
            return (Flag(Command.SetAutoPlayPause, play), current with { AutoPlayPause = play });

        if (target.VoicePrompt is { } voice && voice != current.VoicePrompt)
            return (Flag(Command.SetVoicePrompt, voice), current with { VoicePrompt = voice });

        if (target.BatteryAlert is { } alert && alert != current.BatteryAlert)
            return (Flag(Command.SetBatteryAlert, alert), current with { BatteryAlert = alert });

        if (target.AutoPowerOff is { } off && off != current.AutoPowerOff)
            return (new Packet(Command.SetAutoPowerOff, [ToByte(off.Enabled), off.DurationIndex]),
                current with { AutoPowerOff = off });

        if (target.VolumeLimit is { } limit && limit != current.VolumeLimit)
            return (new Packet(Command.SetVolumeLimit, [ToByte(limit.Enabled), limit.Decibels]),
                current with { VolumeLimit = limit });

        return null;
    }

    protected static byte ToByte(bool value) => value ? (byte)1 : (byte)0;

    protected static AmbientMode ToMode(byte value) =>
        value <= (byte)AmbientMode.Normal ? (AmbientMode)value : AmbientMode.Normal;

    protected static bool HasTextAt(byte[] body, int offset, string text) =>
        body.Length >= offset + text.Length && Encoding.ASCII.GetString(body, offset, text.Length) == text;

    private static Packet Flag(Command command, bool value) => new(command, [ToByte(value)]);
}

/// <summary>Space One (A3035).</summary>
public sealed class SpaceOneProtocol : HeadsetProtocol
{
    private const string ModelNumber = "3035";
    private const int StoredBands = 10;

    private const int FirmwareOffset = 2;
    private const int SerialOffset = 7;
    private const int EqualizerOffset = 23;
    private const int HearIdOptionsOffset = 35;
    private const int HearIdOffset = 37;
    private const int SoundModesOffset = 69;
    private const int SoundModesLength = 6;
    private const int AutoPlayPauseOffset = 76;
    private const int AutoPowerOffOffset = 85;
    private const int VolumeLimitOffset = 87;
    private const int VoicePromptOffset = 90;
    private const int BatteryAlertOffset = 91;

    private const byte Manual = 0;

    public override ImmutableArray<EqualizerPreset> Presets { get; } = Equalizer.CreatePresets(0x7E7E, (40, 50));

    public override ImmutableArray<NoiseCancellingOption> NoiseCancellingOptions { get; } =
        [new(1, "Adaptive"), new(Manual, "Manual", HasLevel: true)];

    protected override bool Matches(byte[] body) =>
        body.Length > BatteryAlertOffset && HasTextAt(body, SerialOffset, ModelNumber);

    public override HeadsetState ParseState(byte[] body)
    {
        var hearId = body.AsSpan(HearIdOffset);
        var state = new HeadsetState
        {
            Model = "A" + ModelNumber,
            Firmware = Encoding.ASCII.GetString(body, FirmwareOffset, SerialOffset - FirmwareOffset),
            BatteryLevel = body[0],
            Mode = AmbientMode.Normal,
            NoiseCancellingOption = Manual,
            RawSoundModes = [],
            Equalizer = Equalizer.Parse(body.AsSpan(EqualizerOffset)),
            HearId = new HearIdProfile(
                [.. body.AsSpan(HearIdOptionsOffset, 2)],
                hearId[0] == 1,
                [.. hearId.Slice(1, StoredBands)],
                [.. hearId.Slice(11, 4)],
                hearId[15],
                [.. hearId.Slice(16, StoredBands)],
                hearId[26]),
            AutoPlayPause = body[AutoPlayPauseOffset] == 1,
            AutoPowerOff = new AutoPowerOff(body[AutoPowerOffOffset] == 1, body[AutoPowerOffOffset + 1]),
            VolumeLimit = new VolumeLimit(body[VolumeLimitOffset] == 1, body[VolumeLimitOffset + 1]),
            VoicePrompt = body[VoicePromptOffset] == 1,
            BatteryAlert = body[BatteryAlertOffset] == 1,
        };
        return WithSoundModes(state, body.AsSpan(SoundModesOffset, SoundModesLength));
    }

    // Mode, manual level and adaptive level nibbles, transparency variant, variant, wind noise, transparency level.
    protected override HeadsetState WithSoundModes(HeadsetState state, ReadOnlySpan<byte> data) => state with
    {
        Mode = ToMode(data[0]),
        NoiseCancellingLevel = Math.Clamp(data[1] >> 4, 1, 5),
        NoiseCancellingOption = data[3],
        WindNoiseReduction = data[4] == 1,
        TransparencyLevel = Math.Clamp((int)data[5], 1, 5),
        RawSoundModes = [.. data[..SoundModesLength]],
    };

    protected override byte[] SoundModeBytes(HeadsetState state) =>
    [
        (byte)state.Mode,
        (byte)((state.NoiseCancellingLevel ?? 5) << 4 | state.RawSoundModes[1] & 0x0F),
        // Variant 1 is the one that uses the transparency level.
        state.Mode == AmbientMode.Transparency ? (byte)1 : state.RawSoundModes[2],
        state.NoiseCancellingOption,
        ToByte(state.WindNoiseReduction ?? false),
        (byte)(state.TransparencyLevel ?? 5),
    ];

    // EQ and HearID share one packet, so the stored HearID profile has to be sent back with every EQ change.
    protected override Packet EqualizerPacket(HeadsetState state)
    {
        var equalizer = state.Equalizer;
        var hearId = state.HearId!;
        byte[] body =
        [
            (byte)equalizer.PresetId, (byte)(equalizer.PresetId >> 8),
            hearId.Genre, 0,
            .. equalizer.Bands.Select(Equalizer.ToByte), Equalizer.ToByte(0), equalizer.IsCustom ? Equalizer.ToByte(0) : (byte)0,
            .. hearId.Options,
            ToByte(hearId.Enabled),
            .. hearId.Adjustments,
            .. hearId.Time,
            hearId.Type,
            .. hearId.CustomAdjustments,
            .. equalizer.FilterGains().Select(Equalizer.ToByte), Equalizer.ToByte(0), 0,
            0,
        ];
        return new Packet(Command.SetEqualizerWithHearId, body);
    }
}

/// <summary>Life Q30 (A3028) and Life Q35 (A3027).</summary>
public sealed class LifeQProtocol : HeadsetProtocol
{
    private const string LifeQ30 = "3028";
    private const string LifeQ35 = "3027";

    private const int EqualizerOffset = 2;
    private const int SoundModesOffset = 35;
    private const int SoundModesLength = 4;
    private const int FirmwareOffset = 39;
    private const int SerialOffset = 44;
    private const int ExtrasOffset = 60;
    private const int AutoPowerOffOffset = ExtrasOffset + 3;

    public override ImmutableArray<EqualizerPreset> Presets { get; } = Equalizer.CreatePresets(0x0002, (30, 30));

    public override ImmutableArray<NoiseCancellingOption> NoiseCancellingOptions { get; } =
        [new(0, "Transport"), new(1, "Outdoor"), new(2, "Indoor")];

    protected override bool Matches(byte[] body) =>
        HasTextAt(body, SerialOffset, LifeQ30) || HasTextAt(body, SerialOffset, LifeQ35);

    public override HeadsetState ParseState(byte[] body)
    {
        var isQ30 = HasTextAt(body, SerialOffset, LifeQ30);
        var state = new HeadsetState
        {
            Model = "A" + (isQ30 ? LifeQ30 : LifeQ35),
            Firmware = Encoding.ASCII.GetString(body, FirmwareOffset, SerialOffset - FirmwareOffset),
            BatteryLevel = body[0],
            IsCharging = body[1] == 1,
            Mode = AmbientMode.Normal,
            NoiseCancellingOption = 0,
            RawSoundModes = [],
            Equalizer = Equalizer.Parse(body.AsSpan(EqualizerOffset)),
            // Old firmware leaves out the fields after the serial number.
            AutoPowerOff = isQ30 && body.Length > AutoPowerOffOffset + 1
                ? new AutoPowerOff(body[AutoPowerOffOffset] == 1, body[AutoPowerOffOffset + 1])
                : null,
            AutoPlayPause = !isQ30 && body.Length > ExtrasOffset ? body[ExtrasOffset] == 1 : null,
        };
        return WithSoundModes(state, body.AsSpan(SoundModesOffset, SoundModesLength));
    }

    // Mode, variant, and two fields for custom modes these models do not have.
    protected override HeadsetState WithSoundModes(HeadsetState state, ReadOnlySpan<byte> data) => state with
    {
        Mode = ToMode(data[0]),
        NoiseCancellingOption = data[1],
        RawSoundModes = [.. data[..SoundModesLength]],
    };

    protected override byte[] SoundModeBytes(HeadsetState state) =>
        [(byte)state.Mode, state.NoiseCancellingOption, state.RawSoundModes[2], state.RawSoundModes[3]];

    protected override Packet EqualizerPacket(HeadsetState state) => new(
        Command.SetEqualizer,
        [
            (byte)state.Equalizer.PresetId, (byte)(state.Equalizer.PresetId >> 8),
            .. state.Equalizer.Bands.Select(Equalizer.ToByte),
        ]);
}
