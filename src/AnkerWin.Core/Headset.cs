namespace AnkerWin.Core;

/// <summary>
/// A headset whose settings have been read. Edits are applied to <see cref="State"/> at once and sent
/// in the background; when edits come in faster than the headset accepts them, only the latest is sent.
/// </summary>
public sealed class Headset
{
    private readonly IPacketChannel _channel;
    private readonly object _gate = new();
    private HeadsetState _confirmed;
    private HeadsetState _target;
    private bool _sending;

    private Headset(IPacketChannel channel, HeadsetProtocol protocol, HeadsetState state)
    {
        _channel = channel;
        Protocol = protocol;
        _confirmed = _target = state;
    }

    public HeadsetProtocol Protocol { get; }

    public HeadsetState State
    {
        get { lock (_gate) return _target; }
    }

    /// <summary>The headset changed on its own, or an edit was rolled back. Raised on a background thread.</summary>
    public event Action? Changed;

    /// <summary>An edit could not be sent. Raised on a background thread.</summary>
    public event Action<Exception>? UpdateFailed;

    public static async Task<Headset> LoadAsync(IPacketChannel channel, CancellationToken cancellationToken = default)
    {
        var reply = await channel.RequestAsync(new Packet(Command.State, []), cancellationToken);
        var protocol = HeadsetProtocol.Detect(reply.Body) ?? throw new NotSupportedException("This model is not supported yet.");
        return new Headset(channel, protocol, protocol.ParseState(reply.Body));
    }

    /// <summary>Applies an edit. The task completes when the headset has caught up with every edit so far.</summary>
    public Task UpdateAsync(Func<HeadsetState, HeadsetState> edit)
    {
        lock (_gate)
        {
            _target = edit(_target);
            if (_sending) return Task.CompletedTask;
            _sending = true;
        }

        return Task.Run(SendAsync);
    }

    public void HandlePush(Packet packet)
    {
        lock (_gate)
        {
            if (Protocol.ApplyPush(_confirmed, packet) is not { } confirmed) return;
            _confirmed = confirmed;
            // Pending edits win over the push; otherwise a drag would jump back while it is being sent.
            _target = _sending
                ? _target with { BatteryLevel = confirmed.BatteryLevel, IsCharging = confirmed.IsCharging }
                : confirmed;
        }

        Changed?.Invoke();
    }

    private async Task SendAsync()
    {
        while (true)
        {
            (Packet Packet, HeadsetState Result) step;
            lock (_gate)
            {
                if (Protocol.NextStep(_confirmed, _target) is not { } next)
                {
                    _sending = false;
                    return;
                }

                step = next;
            }

            try
            {
                await _channel.RequestAsync(step.Packet);
                lock (_gate)
                {
                    _confirmed = step.Result with
                    {
                        BatteryLevel = _confirmed.BatteryLevel,
                        IsCharging = _confirmed.IsCharging,
                    };
                }
            }
            catch (Exception ex)
            {
                await ReloadAsync();
                UpdateFailed?.Invoke(ex);
                return;
            }
        }
    }

    /// <summary>Drops unsent edits and shows what the headset really has.</summary>
    private async Task ReloadAsync()
    {
        HeadsetState? actual = null;
        try
        {
            actual = Protocol.ParseState((await _channel.RequestAsync(new Packet(Command.State, []))).Body);
        }
        catch (Exception)
        {
            // Link is gone; fall back to the last confirmed state.
        }

        lock (_gate)
        {
            _confirmed = _target = actual ?? _confirmed;
            _sending = false;
        }

        Changed?.Invoke();
    }
}
