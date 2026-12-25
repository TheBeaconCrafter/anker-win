using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace AnkerWin.Core;

public interface IPacketChannel
{
    /// <summary>Sends a packet and waits for the reply that carries the same command id.</summary>
    Task<Packet> RequestAsync(Packet packet, CancellationToken cancellationToken = default);
}

/// <summary>RFCOMM link to one headset. Requests are sent one at a time, as the official app does.</summary>
public sealed class SoundcoreConnection : IPacketChannel, IDisposable
{
    // Newer models expose 0cf12d31-fac3-4553-bd80-d6832e7xxxxx, older ones the standard serial port.
    private const string VendorServicePrefix = "0cf12d31-fac3-4553-bd80-d6832e7";
    private const int Attempts = 3;

    private readonly StreamSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<Command, TaskCompletionSource<Packet>> _pending = new();
    private readonly CancellationTokenSource _closed = new();
    private int _disconnectRaised;

    private SoundcoreConnection(StreamSocket socket) => _socket = socket;

    /// <summary>Raised on a background thread for packets the headset sends on its own.</summary>
    public event Action<Packet>? PacketPushed;

    /// <summary>Raised once, on a background thread, when the link drops.</summary>
    public event Action? Disconnected;

    public static async Task<SoundcoreConnection> OpenAsync(BluetoothDevice device, CancellationToken cancellationToken = default)
    {
        var result = await device.GetRfcommServicesAsync(BluetoothCacheMode.Cached).AsTask(cancellationToken);
        var service = FindService(result);
        if (service is null)
        {
            result = await device.GetRfcommServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken);
            service = FindService(result);
        }

        if (service is null)
            throw new IOException($"No Soundcore control service found ({result.Error}).");

        var socket = new StreamSocket();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(
                service.ConnectionHostName,
                service.ConnectionServiceName,
                SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(timeout.Token);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        var connection = new SoundcoreConnection(socket);
        _ = Task.Run(connection.ReadLoopAsync, CancellationToken.None);
        return connection;
    }

    public async Task<Packet> RequestAsync(Packet packet, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
        await _sendLock.WaitAsync(linked.Token);
        try
        {
            var bytes = packet.ToOutboundBytes().AsBuffer();
            var reply = new TaskCompletionSource<Packet>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[packet.Command] = reply;
            for (var attempt = 1; attempt <= Attempts; attempt++)
            {
                await _socket.OutputStream.WriteAsync(bytes).AsTask(linked.Token);
                try
                {
                    return await reply.Task.WaitAsync(TimeSpan.FromMilliseconds(700 * attempt), linked.Token);
                }
                catch (TimeoutException) when (attempt < Attempts)
                {
                }
            }

            throw new TimeoutException($"The headset did not answer command {packet.Command}.");
        }
        finally
        {
            _pending.TryRemove(packet.Command, out _);
            _sendLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new List<byte>();
        var chunk = new Windows.Storage.Streams.Buffer(1024);
        try
        {
            while (!_closed.IsCancellationRequested)
            {
                var read = await _socket.InputStream.ReadAsync(chunk, chunk.Capacity, InputStreamOptions.Partial);
                if (read.Length == 0) break;
                buffer.AddRange(read.ToArray());
                while (Packet.TakeInbound(buffer) is { } packet)
                {
                    if (_pending.TryGetValue(packet.Command, out var reply) && reply.TrySetResult(packet)) continue;
                    PacketPushed?.Invoke(packet);
                }
            }
        }
        catch (Exception) when (_closed.IsCancellationRequested)
        {
            // Closing the socket aborts the read.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Soundcore link lost: {ex.Message}");
        }

        Close();
        if (Interlocked.Exchange(ref _disconnectRaised, 1) == 0) Disconnected?.Invoke();
    }

    private static RfcommDeviceService? FindService(RfcommDeviceServicesResult result) =>
        result.Services.FirstOrDefault(s =>
            s.ServiceId.Uuid.ToString().StartsWith(VendorServicePrefix, StringComparison.OrdinalIgnoreCase))
        ?? result.Services.FirstOrDefault(s => s.ServiceId.Uuid == RfcommServiceId.SerialPort.Uuid);

    private void Close()
    {
        _closed.Cancel();
        _socket.Dispose();
    }

    public void Dispose() => Close();
}
