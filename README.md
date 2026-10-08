# USB Device Logger

A small Windows background service that watches the USB devices plugged into the machine, logs every
connect and disconnect, and lets you inspect, enable and disable devices from a command line or a menu.

Windows only (.NET 10). Device enumeration uses WMI, so it is not Native AOT compatible.

## How it works

The same `ConsoleApp3.exe` plays two roles:

- **Service**, started with no arguments. It polls the USB devices once a second, logs changes, and serves
  a named pipe (`\\.\pipe\UsbDeviceLogger`).
- **CLI**, started as `ConsoleApp3.exe cli ...`. It connects to the running service over that pipe.

The pipe is local to the machine. There is no TCP port and nothing is exposed to the network.

## Run it

```
dotnet run --project ConsoleApp3
```

Leave that running, then use the CLI from a second terminal.

### As a Windows service

The easiest way is the script, which relaunches itself elevated (UAC prompt) if needed:

```
.\service.ps1 install              # publish to C:\UsbLogger, register and start (manual start)
.\service.ps1 install -Start auto  # same, but start at every boot
.\service.ps1 update               # stop, republish, start again
.\service.ps1 uninstall            # stop and remove the service (files and logs are kept)
.\service.ps1 status
```

Or by hand, from an administrator prompt:

```
dotnet publish ConsoleApp3 -c Release -o C:\UsbLogger
sc create UsbDeviceLogger binPath= "C:\UsbLogger\ConsoleApp3.exe" start= demand
sc start UsbDeviceLogger
```

Use `start= auto` instead of `demand` to start it at every boot. Remove it with
`sc stop UsbDeviceLogger` followed by `sc delete UsbDeviceLogger`.

Stop the service before publishing over its folder, or the copy fails because the exe is locked.

## CLI

```
ConsoleApp3.exe cli                   open the interactive menu
ConsoleApp3.exe cli list              devices currently plugged in
ConsoleApp3.exe cli watch             live stream of connect/disconnect events (Ctrl+C to stop)
ConsoleApp3.exe cli history           the last 20 enable/disable actions
ConsoleApp3.exe cli disable <id>      disable a device (administrator)
ConsoleApp3.exe cli enable  <id>      enable a device (administrator)
```

`<id>` can be any unique part of a device id, for example `VID_046D&PID_C33A`. If it matches several devices,
nothing happens and the matches are listed.

### Menu

In the menu, disable and enable show a numbered list. You can type a number, a name, or a VID/PID, and you can
paste text. Tab and Shift+Tab cycle through completions, and Esc cancels. Disable only offers devices that are
enabled, and enable only offers devices that are disabled.

### Disabling devices

- Disabled devices stay in `list` and are marked `[DISABLED]`. They do not produce a disconnect event.
- Picking an interface of a composite device (an id with `&MI_xx`) disables its parent device instead, because
  Windows will not disable an interface on its own. The reply tells you when this happens.
- The service runs `pnputil /disable-device`, so the **service itself must be elevated**. An installed Windows
  service runs as LocalSystem and is fine. When you run it from an IDE or terminal, start that as administrator,
  otherwise it logs a warning at startup and disabling fails with "access denied".
- The CLI must also be elevated. If it is not, it shows the Windows UAC prompt and relaunches itself as
  administrator. This is a permission check: the pipe accepts any logged-in user, and without it any local
  process could disable your keyboard.
- Be careful with keyboards and mice. `cli enable` brings a device back.

## Logging

**File logging is off by default.** Without it, events are only visible live through `cli watch` (and the
console when run from a terminal). Turn it on with any one of:

- the command-line argument `--UsbLogger:FileLogging=true`
- the environment variable `UsbLogger__FileLogging=true`
- `{ "UsbLogger": { "FileLogging": true } }` in an `appsettings.json` next to the exe
- `.\service.ps1 install -FileLogging`, which puts the argument in the service's command line
  (for an already installed service: `sc.exe config UsbDeviceLogger binPath= "\"C:\UsbLogger\ConsoleApp3.exe\" --UsbLogger:FileLogging=true"`, then restart it)

`ILogger` output also goes to the Windows Event Log when running as a service, but only Warning and above by default.

## Files

Written next to the exe, which for a service is the publish folder, for example `C:\UsbLogger`:

| File | Contents |
|---|---|
| `usb-log.txt` | Every start, connect, disconnect and error, with timestamps. Only when file logging is on. |
| `usb-actions.json` | The last 20 successful enable/disable actions (used by `cli history`). Always written. |

To follow the log live:

```
Get-Content C:\UsbLogger\usb-log.txt -Wait -Tail 20
```

## Code layout

| File | Role |
|---|---|
| `Program.cs` | Entry point. `cli` runs the client, anything else starts the host. |
| `UsbWatcher.cs` | Background service: polls devices, logs changes, updates `UsbState`. |
| `IUsbDeviceProvider.cs` | Interface for listing and enabling/disabling devices. |
| `WindowsUsbDeviceProvider.cs` | Windows implementation (WMI for listing, `pnputil` for enable/disable). |
| `UsbState.cs` | Current devices and live-event subscribers, shared by the watcher and pipe server. |
| `UsbPipe.cs` | The pipe name constant shared by the server and the CLI. |
| `UsbPipeServer.cs` | Named-pipe server that answers the CLI commands. |
| `UsbCli.cs` | CLI client, interactive menu, tab completion and UAC relaunch. |
| `UsbAction.cs` | One recorded enable/disable action. |
| `UsbActionHistory.cs` | Persists the recent enable/disable actions. |
| `ConsoleApp3.Tray/` | The Avalonia tray app: `App.axaml` (tray icon), `MainWindow.axaml`, `ToastWindow.axaml`, `UsbPipeClient.cs` (pipe client), `ElevatedCli.cs` (UAC relaunch). |

Device access sits behind `IUsbDeviceProvider`, so another platform means adding an implementation and
returning it from `IUsbDeviceProvider.Create()`.

## Tray app

`ConsoleApp3.Tray` is an Avalonia (XAML) app that lives in the notification area and talks to the service over
the same pipe. A service cannot show a tray icon itself because it has no desktop, so this runs in your session.

```
dotnet run --project ConsoleApp3.Tray
```

- Click the icon (or right-click, Open) for the window: **Devices** (enable/disable the selected one),
  **Live events** and **History**. Closing the window only hides it; right-click, Exit quits.
- A small toast appears when devices connect or disconnect. One plug-in produces several events (hub, composite
  device, interfaces), so they are batched into a single toast.
- The tooltip shows the device count, or "service not running". It reconnects by itself when the service restarts.
- Enabling/disabling needs administrator rights. When the tray app is not elevated it asks Windows for the UAC
  prompt and runs `ConsoleApp3.exe cli enable|disable` elevated. It looks for that exe next to the tray app,
  then in `C:\UsbLogger`.
- Only one tray instance runs at a time.

## Launch profiles

`Properties/launchSettings.json` has a `Service` profile and profiles for each CLI command. Start `Service`
first, then run a CLI profile. The `disable` and `enable` profiles contain `VID_XXXX&PID_XXXX` placeholders to
replace with a real id.
