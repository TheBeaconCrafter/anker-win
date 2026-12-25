<div align="center">

<img src="assets/icon.svg" width="88" height="88" alt="">

# AnkerWin

Control your Soundcore headphones from the Windows 11 tray.

<img src="docs/flyout.png" width="360" alt="AnkerWin flyout with noise control tiles, a cancelling level slider and an eight band equalizer">
&nbsp;&nbsp;
<img src="docs/settings.png" width="360" alt="AnkerWin settings page with wearing detection, idle power off, volume limit and voice announcements">

</div>

Anker's Soundcore app only runs on phones. AnkerWin puts the same everyday controls one click away on
your PC, in an acrylic flyout modelled on the Windows 11 volume mixer. It reads the current settings
from the headphones, so it shows what they are really set to, including changes you make with the
buttons on the ear cup.

## What you can control

- **Noise control:** noise cancelling, transparency or off, with levels and wind noise reduction
- **Equalizer:** all 22 Soundcore presets, or your own curve with eight bands from -6 to +6 dB
- **HearID:** switch your hearing profile on and off. Take the hearing test in the phone app first
- **Battery:** charge level in the flyout and in the tray tooltip
- **More settings:** wearing detection, idle power off, loud volume limit and voice announcements

Settings your model doesn't have are hidden. The flyout follows your light or dark Windows theme.

## Supported headphones

| Model | Status |
| --- | --- |
| Space One (A3035) | Tested on real headphones, firmware 05.94 |
| Life Q30 (A3028) | Built from protocol documentation, not yet tested on real headphones |
| Life Q35 (A3027) | Built from protocol documentation, not yet tested on real headphones |

Other Soundcore models show up as "not supported yet". See [Adding a model](#adding-a-model).

## Install

You need Windows 11 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). There is no
prebuilt download yet.

```powershell
git clone https://github.com/TheBeaconCrafter/anker-win
cd anker-win
dotnet publish src/AnkerWin -c Release -r win-x64 -o artifacts/AnkerWin
powershell -ExecutionPolicy Bypass -File tools/install.ps1
```

This installs AnkerWin for your user account, adds it to the Start menu and opens it. On an ARM PC, use
`win-arm64` instead of `win-x64`. To update, pull and run the last two commands again. To remove it, go to
**Settings > Apps > Installed apps**.

## Use

1. Pair and connect your headphones in Windows Bluetooth settings.
2. Click the headphones icon in the tray. Windows may put it behind the **^** arrow at first; drag it
   onto the taskbar to keep it visible.
3. To start AnkerWin with Windows, turn it on under **More headphone settings** or in the icon's
   right-click menu. You can also exit from that menu.

Click anywhere else or press <kbd>Esc</kbd> to close the flyout.

## Good to know

- **The equalizer is locked while HearID is on.** The headphones ignore equalizer changes in that state.
  Turn HearID off to use the equalizer. Your hearing profile stays stored on the headphones.
- **"Can't reach the headphones"** usually means another app holds the control link. Close the Soundcore
  app on your phone, then choose **Try again**.
- **Wearing detection** may need calibrating once in the phone app before it works well.

## Development

| Path | Contents |
| --- | --- |
| `src/AnkerWin.Core` | Bluetooth link, packet format, one protocol class per model family |
| `src/AnkerWin` | WinUI 3 flyout and tray icon |
| `tests/AnkerWin.Core.Tests` | Protocol tests, no headphones needed |
| `tools/AnkerWin.Probe` | Prints what connected headphones report, without changing anything |

```powershell
dotnet test tests/AnkerWin.Core.Tests
dotnet run --project tools/AnkerWin.Probe   # exit AnkerWin first, only one link is allowed
```

### Adding a model

1. Run the probe with `-- --raw` to get the model's state packet. It contains your serial number and
   Bluetooth address, so remove those before sharing it.
2. Add a class derived from `HeadsetProtocol` that parses that packet, and list it in `HeadsetProtocol.All`.
3. Add a test with the anonymised packet.

The flyout adapts by itself: a setting left as `null` in `HeadsetState` is not shown.

## Credits and license

The protocol knowledge builds on [OpenSCQ30](https://github.com/Oppzippy/OpenSCQ30), which supports far
more models and also runs on Linux and Android. AnkerWin is licensed under the
[GNU GPL v3](LICENSE), like OpenSCQ30.

AnkerWin is an independent project, not affiliated with or endorsed by Anker. Soundcore and HearID are
trademarks of Anker Innovations.
