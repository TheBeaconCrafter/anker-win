using System.Collections.Immutable;

namespace AnkerWin.Core;

public enum AmbientMode : byte
{
    NoiseCancelling = 0,
    Transparency = 1,
    Normal = 2,
}

/// <summary>A noise cancelling variant the headset offers, such as "Adaptive" or "Transport".</summary>
public sealed record NoiseCancellingOption(byte Id, string Name, bool HasLevel = false);

/// <summary>HearID profile exactly as the headset reported it, so EQ writes can hand it back unchanged.</summary>
/// <param name="Options">Two bytes, one of which is the official app's "Add EQ to HearID" switch.</param>
public sealed record HearIdProfile(
    ImmutableArray<byte> Options,
    bool Enabled,
    ImmutableArray<byte> Adjustments,
    ImmutableArray<byte> Time,
    byte Type,
    ImmutableArray<byte> CustomAdjustments,
    byte Genre)
{
    public const byte NotMeasured = 0xFF;

    /// <summary>False when the hearing test was never taken, in which case there is nothing to switch on.</summary>
    public bool HasMeasurement => Adjustments[0] != NotMeasured;
}

/// <summary>Everything the app shows and edits. Null means the model does not have that setting.</summary>
public sealed record HeadsetState
{
    public required string Model { get; init; }
    public required string Firmware { get; init; }

    /// <summary>0 to 5.</summary>
    public required int BatteryLevel { get; init; }
    public bool? IsCharging { get; init; }

    public required AmbientMode Mode { get; init; }
    public required byte NoiseCancellingOption { get; init; }
    /// <summary>1 to 5.</summary>
    public int? NoiseCancellingLevel { get; init; }
    /// <summary>1 to 5.</summary>
    public int? TransparencyLevel { get; init; }
    public bool? WindNoiseReduction { get; init; }
    /// <summary>Sound mode bytes as last reported, for the fields this app does not edit.</summary>
    public required ImmutableArray<byte> RawSoundModes { get; init; }

    public required Equalizer Equalizer { get; init; }
    public HearIdProfile? HearId { get; init; }

    public bool? AutoPlayPause { get; init; }
    public bool? VoicePrompt { get; init; }
    public bool? BatteryAlert { get; init; }
    public AutoPowerOff? AutoPowerOff { get; init; }
    public VolumeLimit? VolumeLimit { get; init; }
}

/// <param name="DurationIndex">0 to 3, meaning 30, 60, 90 or 120 minutes.</param>
public readonly record struct AutoPowerOff(bool Enabled, byte DurationIndex);

/// <param name="Decibels">75 to 100 in steps of 5.</param>
public readonly record struct VolumeLimit(bool Enabled, byte Decibels);
