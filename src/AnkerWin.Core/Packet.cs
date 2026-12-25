namespace AnkerWin.Core;

/// <summary>Two byte command id. Setters use the same group as the matching getter with the high bit set.</summary>
public readonly record struct Command(byte Group, byte Id)
{
    public static readonly Command State = new(0x01, 0x01);
    public static readonly Command BatteryLevel = new(0x01, 0x03);
    public static readonly Command BatteryCharging = new(0x01, 0x04);
    public static readonly Command SoundModes = new(0x06, 0x01);
    public static readonly Command SetSoundModes = new(0x06, 0x81);
    public static readonly Command SetEqualizer = new(0x02, 0x81);
    public static readonly Command SetEqualizerWithHearId = new(0x03, 0x87);
    public static readonly Command SetAutoPlayPause = new(0x01, 0x81);
    public static readonly Command SetAutoPowerOff = new(0x01, 0x86);
    public static readonly Command SetVoicePrompt = new(0x01, 0xAE);
    public static readonly Command SetBatteryAlert = new(0x01, 0xAF);
    public static readonly Command SetVolumeLimit = new(0x20, 0x82);

    public override string ToString() => $"{Group:X2}{Id:X2}";
}

/// <summary>
/// Wire format: 5 byte direction marker, 2 byte command, little endian total length, body, and an
/// 8 bit additive checksum over everything before it.
/// </summary>
public sealed record Packet(Command Command, byte[] Body)
{
    private const int HeaderLength = 9;
    private const int MinimumLength = HeaderLength + 1;
    private const int MaximumLength = 4096;

    private static ReadOnlySpan<byte> OutboundMarker => [0x08, 0xEE, 0x00, 0x00, 0x00];
    private static ReadOnlySpan<byte> InboundMarker => [0x09, 0xFF, 0x00, 0x00, 0x01];

    public byte[] ToOutboundBytes()
    {
        var bytes = new byte[MinimumLength + Body.Length];
        OutboundMarker.CopyTo(bytes);
        bytes[5] = Command.Group;
        bytes[6] = Command.Id;
        bytes[7] = (byte)bytes.Length;
        bytes[8] = (byte)(bytes.Length >> 8);
        Body.CopyTo(bytes, HeaderLength);
        bytes[^1] = Checksum(bytes.AsSpan(0, bytes.Length - 1));
        return bytes;
    }

    /// <summary>
    /// Takes the next inbound packet off the front of <paramref name="buffer"/>, dropping any garbage
    /// before it. Returns null when more data is needed.
    /// </summary>
    public static Packet? TakeInbound(List<byte> buffer)
    {
        while (true)
        {
            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer);
            var start = span.IndexOf(InboundMarker);
            if (start < 0)
            {
                // Keep a tail that could be the first part of a marker.
                var keep = Math.Min(span.Length, InboundMarker.Length - 1);
                buffer.RemoveRange(0, span.Length - keep);
                return null;
            }

            span = span[start..];
            if (span.Length < HeaderLength)
            {
                buffer.RemoveRange(0, start);
                return null;
            }

            var length = span[7] | span[8] << 8;
            if (length is < MinimumLength or > MaximumLength)
            {
                buffer.RemoveRange(0, start + 1);
                continue;
            }

            if (span.Length < length)
            {
                buffer.RemoveRange(0, start);
                return null;
            }

            if (Checksum(span[..(length - 1)]) != span[length - 1])
            {
                buffer.RemoveRange(0, start + 1);
                continue;
            }

            var packet = new Packet(new Command(span[5], span[6]), span[HeaderLength..(length - 1)].ToArray());
            buffer.RemoveRange(0, start + length);
            return packet;
        }
    }

    private static byte Checksum(ReadOnlySpan<byte> data)
    {
        byte sum = 0;
        foreach (var b in data) sum += b;
        return sum;
    }
}
