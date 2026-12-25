using System.Text;

namespace AnkerWin.Core.Tests;

public class ProtocolTests
{
    private static byte[] SpaceOneBody(bool hearId = false)
    {
        byte[] profile = hearId
            ? [1, 147, 150, 142, 142, 122, 107, 97, 92, 0, 0, 1, 2, 3, 4, 0, 147, 150, 143, 143, 122, 108, 98, 92, 0, 0, 2]
            : [0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 0, 0];
        return
        [
            5, 255, .. Encoding.ASCII.GetBytes("06.87" + "3035000000000000"),
            0, 0, 120, 120, 120, 120, 120, 120, 120, 120, 120, 0, 30, 255,
            .. profile,
            0, 4, 4, 7, 3,
            0, 0x51, 0, 0, 1, 5,
            0, 1, 0, 0, 0, 49, 1, 0, 1, 0, 1, 2, 0, 90, 0, 1, 1, 0, 0, 0,
        ];
    }

    private static byte[] LifeQ30Body(params byte[] extras) =>
    [
        5, 0, 0xFE, 0xFE, 60, 180, 143, 160, 142, 180, 116, 136, 0, 0,
        .. new byte[21], 2, 0, 1, 0,
        .. Encoding.ASCII.GetBytes("02.30" + "3028000000000000"), .. extras,
    ];

    private static (HeadsetProtocol, HeadsetState) Load(byte[] body)
    {
        var protocol = HeadsetProtocol.Detect(body)!;
        return (protocol, protocol.ParseState(body));
    }

    [Fact]
    public void StateRequestMatchesKnownBytes() =>
        Assert.Equal("08EE00000001010A0002", Convert.ToHexString(new Packet(Command.State, []).ToOutboundBytes()));

    [Fact]
    public void InboundPacketsSurviveGarbageSplitsAndBadChecksums()
    {
        byte[] good = [0x09, 0xFF, 0, 0, 1, 1, 3, 11, 0, 4, 0x1C];
        byte[] bad = [.. good[..^1], 0x00];
        List<byte> buffer = [0xAA, 0x09, .. bad, .. good[..6]];
        Assert.Null(Packet.TakeInbound(buffer));
        buffer.AddRange(good[6..]);
        buffer.AddRange(good);
        for (var i = 0; i < 2; i++)
        {
            var packet = Packet.TakeInbound(buffer)!;
            Assert.Equal(Command.BatteryLevel, packet.Command);
            Assert.Equal([4], packet.Body);
        }

        Assert.Null(Packet.TakeInbound(buffer));
        Assert.Empty(buffer);
    }

    [Fact]
    public void ParsesSpaceOne()
    {
        var (_, state) = Load(SpaceOneBody());
        Assert.Equal("A3035", state.Model);
        Assert.Equal("06.87", state.Firmware);
        Assert.Equal(5, state.BatteryLevel);
        Assert.Equal(AmbientMode.NoiseCancelling, state.Mode);
        Assert.Equal(0, state.NoiseCancellingOption);
        Assert.Equal(5, state.NoiseCancellingLevel);
        Assert.Equal(5, state.TransparencyLevel);
        Assert.True(state.WindNoiseReduction);
        Assert.Equal(0, state.Equalizer.PresetId);
        Assert.False(state.HearId!.HasMeasurement);
        Assert.True(state.AutoPlayPause);
        Assert.Equal(new AutoPowerOff(true, 2), state.AutoPowerOff);
        Assert.Equal(new VolumeLimit(false, 90), state.VolumeLimit);
        Assert.True(state.VoicePrompt);
        Assert.True(state.BatteryAlert);
    }

    [Fact]
    public void ParsesLifeQ30WithAndWithoutExtras()
    {
        var (_, old) = Load(LifeQ30Body());
        Assert.Equal("A3028", old.Model);
        Assert.Equal(AmbientMode.Normal, old.Mode);
        Assert.True(old.Equalizer.IsCustom);
        Assert.Equal([-60, 60, 23, 40, 22, 60, -4, 16], old.Equalizer.Bands.ToArray());
        Assert.Null(old.AutoPowerOff);
        Assert.Null(old.HearId);

        var (_, current) = Load(LifeQ30Body(0, 1, 1, 1, 3, 1, 1));
        Assert.Equal(new AutoPowerOff(true, 3), current.AutoPowerOff);
    }

    [Fact]
    public void UnknownModelIsNotDetected() => Assert.Null(HeadsetProtocol.Detect(new byte[100]));

    [Fact]
    public void SpaceOnePresetPacketMatchesKnownBytes()
    {
        var (protocol, state) = Load(SpaceOneBody());
        var target = state with { Equalizer = Equalizer.FromPreset(protocol.Presets.Single(p => p.Name == "Acoustic")) };
        var (packet, _) = protocol.NextStep(state, target)!.Value;
        Assert.Equal(new Command(3, 0x87), packet.Command);
        Assert.Equal(
            [
                1, 0, 0, 0, 160, 130, 140, 140, 160, 160, 160, 140, 120, 0, 30, 255, 0,
                255, 255, 255, 255, 255, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 255, 255,
                255, 255, 255, 255, 255, 255, 255, 0, 125, 118, 123, 120, 124, 122, 124,
                121, 120, 0, 0,
            ],
            packet.Body);
    }

    [Fact]
    public void SpaceOneCustomPacketMatchesKnownBytes()
    {
        var (protocol, state) = Load(SpaceOneBody());
        var target = state with { Equalizer = state.Equalizer.WithBand(0, -60).WithBand(7, 60) };
        var (packet, _) = protocol.NextStep(state, target)!.Value;
        Assert.Equal(
            [
                254, 254, 0, 0, 60, 120, 120, 120, 120, 120, 120, 180, 120, 120, 30, 255,
                0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 255, 255,
                255, 255, 255, 255, 255, 255, 255, 0, 112, 124, 119, 121, 119, 121, 116,
                129, 120, 0, 0,
            ],
            packet.Body);
    }

    [Fact]
    public void EqualizerChangeKeepsHearIdProfile()
    {
        var body = SpaceOneBody(hearId: true);
        var (protocol, state) = Load(body);
        Assert.True(state.HearId!.HasMeasurement);
        var (packet, _) = protocol.NextStep(state, state with { Equalizer = state.Equalizer.WithBand(3, 10) })!.Value;
        Assert.Equal([2, 0], packet.Body[2..4]);
        Assert.Equal(body[35..37], packet.Body[14..16]);
        Assert.Equal(body[38..63], packet.Body[17..42]);
    }

    [Fact]
    public void EqualizerChangeSwitchesHearIdOffAndOnAgain()
    {
        var (protocol, state) = Load(SpaceOneBody(hearId: true));
        var target = state with { Equalizer = state.Equalizer.WithBand(3, 10) };
        var first = protocol.NextStep(state, target)!.Value;
        Assert.Equal(0, first.Packet.Body[16]);
        var second = protocol.NextStep(first.Result, target)!.Value;
        Assert.Equal(1, second.Packet.Body[16]);
        Assert.Null(protocol.NextStep(second.Result, target));
    }

    [Fact]
    public void ModeChangeKeepsUneditedFields()
    {
        var (protocol, state) = Load(SpaceOneBody());
        var (packet, result) = protocol.NextStep(state, state with { Mode = AmbientMode.Transparency })!.Value;
        Assert.Equal(Command.SetSoundModes, packet.Command);
        Assert.Equal([1, 0x51, 1, 0, 1, 5], packet.Body);
        Assert.Null(protocol.NextStep(result, state with { Mode = AmbientMode.Transparency }));
    }

    [Fact]
    public void VariantChangeFromOtherModeEntersNoiseCancellingFirst()
    {
        var (protocol, state) = Load(LifeQ30Body());
        var target = state with { Mode = AmbientMode.NoiseCancelling, NoiseCancellingOption = 2 };
        var first = protocol.NextStep(state, target)!.Value;
        Assert.Equal([0, 0, 1, 0], first.Packet.Body);
        var second = protocol.NextStep(first.Result, target)!.Value;
        Assert.Equal([0, 2, 1, 0], second.Packet.Body);
        Assert.Null(protocol.NextStep(second.Result, target));
    }

    [Fact]
    public async Task RapidEditsAreCoalescedAndEndOnTheLastValue()
    {
        var channel = new FakeChannel(SpaceOneBody());
        var headset = await Headset.LoadAsync(channel);
        channel.Gate = new TaskCompletionSource();
        var sending = headset.UpdateAsync(s => s with { NoiseCancellingLevel = 1 });
        for (var level = 2; level <= 4; level++)
        {
            var value = level;
            _ = headset.UpdateAsync(s => s with { NoiseCancellingLevel = value });
        }

        channel.Gate.SetResult();
        await sending;
        Assert.InRange(channel.Sent.Count, 1, 2);
        Assert.Equal(0x41, channel.Sent[^1].Body[1]);
    }

    [Fact]
    public async Task FailedEditRollsBack()
    {
        var channel = new FakeChannel(SpaceOneBody());
        var headset = await Headset.LoadAsync(channel);
        Exception? failure = null;
        headset.UpdateFailed += ex => failure = ex;
        channel.Fail = true;
        await headset.UpdateAsync(s => s with { Mode = AmbientMode.Normal });
        Assert.IsType<TimeoutException>(failure);
        Assert.Equal(AmbientMode.NoiseCancelling, headset.State.Mode);
    }

    [Fact]
    public async Task ButtonPressOnHeadsetUpdatesState()
    {
        var headset = await Headset.LoadAsync(new FakeChannel(SpaceOneBody()));
        var changed = false;
        headset.Changed += () => changed = true;
        headset.HandlePush(new Packet(Command.SoundModes, [1, 0x51, 1, 0, 1, 3]));
        Assert.True(changed);
        Assert.Equal(AmbientMode.Transparency, headset.State.Mode);
        Assert.Equal(3, headset.State.TransparencyLevel);
    }

    private sealed class FakeChannel(byte[] state) : IPacketChannel
    {
        public List<Packet> Sent { get; } = [];
        public TaskCompletionSource? Gate { get; set; }
        public bool Fail { get; set; }

        public async Task<Packet> RequestAsync(Packet packet, CancellationToken cancellationToken = default)
        {
            if (packet.Command == Command.State) return new Packet(Command.State, state);
            if (Gate is not null) await Gate.Task;
            if (Fail) throw new TimeoutException();
            Sent.Add(packet);
            return new Packet(packet.Command, []);
        }
    }
}
