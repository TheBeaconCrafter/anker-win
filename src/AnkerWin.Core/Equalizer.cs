using System.Collections.Immutable;

namespace AnkerWin.Core;

/// <param name="Bands">Gain of the eight visible bands in tenths of a decibel.</param>
public sealed record EqualizerPreset(ushort Id, string Name, ImmutableArray<int> Bands);

/// <summary>Active preset id plus the gain of the eight visible bands in tenths of a decibel.</summary>
public sealed record Equalizer(ushort PresetId, ImmutableArray<int> Bands)
{
    public const ushort CustomPresetId = 0xFEFE;
    public const int BandCount = 8;
    /// <summary>The range the official app offers, in tenths of a decibel.</summary>
    public const int MaximumGain = 60;

    private const int ByteOffset = 120;

    public static readonly ImmutableArray<string> BandLabels =
        ["100", "200", "400", "800", "1.6k", "3.2k", "6.4k", "12.8k"];

    public bool IsCustom => PresetId == CustomPresetId;

    public bool Equals(Equalizer? other) =>
        other is not null && PresetId == other.PresetId && Bands.SequenceEqual(other.Bands);

    public override int GetHashCode() => HashCode.Combine(PresetId, Bands[0], Bands[^1]);

    public static Equalizer FromPreset(EqualizerPreset preset) => new(preset.Id, preset.Bands);

    public Equalizer WithBand(int index, int gain) =>
        new(CustomPresetId, Bands.SetItem(index, Math.Clamp(gain, -MaximumGain, MaximumGain)));

    public static byte ToByte(int gain) => (byte)Math.Clamp(gain + ByteOffset, 0, 254);

    public static Equalizer Parse(ReadOnlySpan<byte> data)
    {
        var bands = ImmutableArray.CreateBuilder<int>(BandCount);
        for (var i = 0; i < BandCount; i++) bands.Add(data[2 + i] - ByteOffset);
        return new Equalizer((ushort)(data[0] | data[1] << 8), bands.MoveToImmutable());
    }

    // The headset does not derive its filter gains itself. The host sends them next to the visible
    // values, corrected for the overlap between neighbouring bands. Coefficients as documented by
    // the OpenSCQ30 project.
    private const double Inner = 0.85;
    private const double Outer = 0.95;
    private static readonly double[][] Overlap =
    [
        [1.26, -0.71 * Inner, 0.177, -0.0494, 0.0345, -0.0197, 0.0075, -0.00217],
        [-0.71 * Inner, 1.73 * Outer, -0.81 * Inner, 0.204, -0.068, 0.045, -0.0235, 0.0075],
        [0.177, -0.81 * Inner, 1.73 * Outer, -0.81 * Inner, 0.208, -0.07, 0.045, -0.0197],
        [-0.0494, 0.204, -0.81 * Inner, 1.73 * Outer, -0.82 * Inner, 0.208, -0.068, 0.0345],
        [0.0345, -0.068, 0.208, -0.82 * Inner, 1.73 * Outer, -0.81 * Inner, 0.204, -0.0494],
        [-0.0197, 0.045, -0.07, 0.208, -0.81 * Inner, 1.73 * Outer, -0.81 * Inner, 0.177],
        [0.0075, -0.0235, 0.045, -0.068, 0.204, -0.81 * Inner, 1.83 * Outer, -0.71 * Inner],
        [-0.00217, 0.0075, -0.0197, 0.0345, -0.0494, 0.177, -0.71 * Inner, 1.5],
    ];

    /// <summary>Filter gains, in tenths of a decibel, that produce <see cref="Bands"/>.</summary>
    public int[] FilterGains()
    {
        var gains = new int[BandCount];
        for (var row = 0; row < BandCount; row++)
        {
            double sum = 0;
            for (var column = 0; column < BandCount; column++) sum += Overlap[row][column] * Bands[column];
            gains[row] = (int)Math.Round(sum / 10, MidpointRounding.AwayFromZero);
        }

        return gains;
    }

    /// <param name="bassBoosterId">The one preset whose id differs between models.</param>
    /// <param name="rockTreble">Top two bands of Rock, which also differ between models.</param>
    internal static ImmutableArray<EqualizerPreset> CreatePresets(ushort bassBoosterId, (int, int) rockTreble) =>
    [
        new(0, "Soundcore Signature", [0, 0, 0, 0, 0, 0, 0, 0]),
        new(1, "Acoustic", [40, 10, 20, 20, 40, 40, 40, 20]),
        new(bassBoosterId, "Bass Booster", [40, 30, 10, 0, 0, 0, 0, 0]),
        new(3, "Bass Reducer", [-40, -30, -10, 0, 0, 0, 0, 0]),
        new(4, "Classical", [30, 30, -20, -20, 0, 20, 30, 40]),
        new(5, "Podcast", [-30, 20, 40, 40, 30, 20, 0, -20]),
        new(6, "Dance", [20, -30, -10, 10, 20, 20, 10, -30]),
        new(7, "Deep", [20, 10, 30, 30, 20, -20, -40, -50]),
        new(8, "Electronic", [30, 20, -20, 20, 10, 20, 30, 30]),
        new(9, "Flat", [-20, -20, -10, 0, 0, 0, -20, -20]),
        new(10, "Hip-Hop", [20, 30, -10, -10, 20, -10, 20, 30]),
        new(11, "Jazz", [20, 20, -20, -20, 0, 20, 30, 40]),
        new(12, "Latin", [0, 0, -20, -20, -20, 0, 30, 50]),
        new(13, "Lounge", [-10, 20, 40, 30, 0, -20, 20, 10]),
        new(14, "Piano", [0, 30, 30, 20, 40, 50, 30, 40]),
        new(15, "Pop", [-10, 10, 30, 30, 10, -10, -20, -30]),
        new(16, "R&B", [60, 20, -20, -20, 20, 30, 30, 40]),
        new(17, "Rock", [30, 20, -10, -10, 10, 30, rockTreble.Item1, rockTreble.Item2]),
        new(18, "Small Speakers", [40, 30, 10, 0, -20, -30, -40, -40]),
        new(19, "Spoken Word", [-30, -20, 10, 20, 20, 10, 0, -30]),
        new(20, "Treble Booster", [-20, -20, -20, -10, 10, 20, 20, 40]),
        new(21, "Treble Reducer", [0, 0, 0, -20, -30, -40, -40, -60]),
    ];
}
