using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AnkerWin.Core;

public enum HeadsetStatus
{
    Connecting,
    Ready,
    Unsupported,
    Failed,
}

/// <summary>A connected Soundcore device. <see cref="Headset"/> is set while the status is Ready.</summary>
public sealed record HeadsetEntry(string Id, string Name, HeadsetStatus Status, Headset? Headset = null, string? Error = null);

/// <summary>Follows which Soundcore headsets are connected to Windows and keeps a control link to each.</summary>
public sealed class HeadsetMonitor : IDisposable
{
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LastRetry = TimeSpan.FromMinutes(1);

    private readonly object _gate = new();
    private readonly Dictionary<string, Session> _sessions = [];
    private readonly DeviceWatcher _watcher;

    public HeadsetMonitor()
    {
        _watcher = DeviceInformation.CreateWatcher(
            BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        _watcher.Added += (_, info) => Add(info);
        _watcher.Removed += (_, info) => Remove(info.Id);
        // Without this handler Windows does not raise Removed.
        _watcher.Updated += (_, _) => { };
    }

    /// <summary>Raised on a background thread when a headset appears, disappears or changes status.</summary>
    public event Action? Changed;

    public IReadOnlyList<HeadsetEntry> Headsets
    {
        get { lock (_gate) return [.. _sessions.Values.Select(s => s.Entry).OrderBy(e => e.Name)]; }
    }

    public void Start() => _watcher.Start();

    /// <summary>Tries failed links again now instead of waiting for the next automatic attempt.</summary>
    public void RetryFailed()
    {
        lock (_gate)
        {
            foreach (var session in _sessions.Values.Where(s => s.Entry.Status == HeadsetStatus.Failed))
                session.RetryNow.TrySetResult();
        }
    }

    public void Dispose()
    {
        if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _watcher.Stop();
        lock (_gate)
        {
            foreach (var session in _sessions.Values) session.Stop.Cancel();
            _sessions.Clear();
        }
    }

    private void Add(DeviceInformation info)
    {
        if (!info.Name.Contains("soundcore", StringComparison.OrdinalIgnoreCase)) return;

        var session = new Session(new HeadsetEntry(info.Id, info.Name, HeadsetStatus.Connecting));
        lock (_gate)
        {
            if (!_sessions.TryAdd(info.Id, session)) return;
        }

        Changed?.Invoke();
        _ = Task.Run(() => RunAsync(session));
    }

    private void Remove(string id)
    {
        lock (_gate)
        {
            if (!_sessions.Remove(id, out var session)) return;
            session.Stop.Cancel();
        }

        Changed?.Invoke();
    }

    private async Task RunAsync(Session session)
    {
        var stop = session.Stop.Token;
        var retry = FirstRetry;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var device = await BluetoothDevice.FromIdAsync(session.Entry.Id).AsTask(stop);
                using var connection = await SoundcoreConnection.OpenAsync(device, stop);
                var dropped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.Disconnected += () => dropped.TrySetResult();
                var headset = await Headset.LoadAsync(connection, stop);
                connection.PacketPushed += headset.HandlePush;
                SetEntry(session, session.Entry with { Status = HeadsetStatus.Ready, Headset = headset, Error = null });
                retry = FirstRetry;
                await dropped.Task.WaitAsync(stop);
                throw new IOException("The headset closed the connection.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (NotSupportedException)
            {
                SetEntry(session, session.Entry with { Status = HeadsetStatus.Unsupported, Headset = null });
                return;
            }
            catch (Exception ex)
            {
                session.RetryNow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                SetEntry(session, session.Entry with { Status = HeadsetStatus.Failed, Headset = null, Error = ex.Message });
            }

            await Task.WhenAny(session.RetryNow.Task, Task.Delay(retry, stop));
            retry = retry * 2 < LastRetry ? retry * 2 : LastRetry;
        }
    }

    private void SetEntry(Session session, HeadsetEntry entry)
    {
        lock (_gate) session.Entry = entry;
        Changed?.Invoke();
    }

    private sealed class Session(HeadsetEntry entry)
    {
        public HeadsetEntry Entry { get; set; } = entry;
        public CancellationTokenSource Stop { get; } = new();
        public TaskCompletionSource RetryNow { get; set; } = new();
    }
}
