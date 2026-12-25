// Read-only diagnostic: prints what every connected Soundcore headset reports. Changes nothing.
using AnkerWin.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

var selector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
foreach (var info in await DeviceInformation.FindAllAsync(selector))
{
    Console.WriteLine($"{info.Name}");
    if (!info.Name.Contains("soundcore", StringComparison.OrdinalIgnoreCase)) continue;
    try
    {
        using var device = await BluetoothDevice.FromIdAsync(info.Id);
        using var link = await SoundcoreConnection.OpenAsync(device);
        link.PacketPushed += p => Console.WriteLine($"  push {p.Command}: {Convert.ToHexString(p.Body)}");
        var reply = await link.RequestAsync(new Packet(Command.State, []));
        // The raw packet holds the serial number and Bluetooth address, so it is only printed on request.
        if (args.Contains("--raw")) Console.WriteLine($"  raw {Convert.ToHexString(reply.Body)}");
        if (HeadsetProtocol.Detect(reply.Body) is { } protocol)
        {
            var state = protocol.ParseState(reply.Body);
            Console.WriteLine($"  {state}");
            Console.WriteLine($"  EQ {state.Equalizer.PresetId:X4}: {string.Join(", ", state.Equalizer.Bands)}");
        }
        else
        {
            Console.WriteLine("  Unknown model. Run again with --raw to see its state packet.");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  {ex.GetType().Name}: {ex.Message}");
    }
}
