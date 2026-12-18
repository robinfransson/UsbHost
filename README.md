# UsbWatcher (USB Device Logger)

A small Windows background service that watches the USB devices plugged into the machine, logs every
connect and disconnect, and lets you inspect, enable and disable devices from a command line or a menu.

Windows only (.NET 10). Device enumeration uses WMI, so it is not Native AOT compatible.

## How it works

The same `UsbWatcher.exe` plays two roles:

- **Service**, started with no arguments. It polls the USB devices once a second, logs changes, and serves
  a named pipe (`\\.\pipe\UsbDeviceLogger`).
- **CLI**, started as `UsbWatcher.exe cli ...`. It connects to the running service over that pipe.

The pipe is local to the machine. There is no TCP port and nothing is exposed to the network.

## Run it

```
dotnet run --project UsbWatcher
```

Leave that running, then use the CLI from a second terminal.

### As a Windows service

The easiest way is the tray app (below): run `run-tray.cmd`, then use **Install service** and **Start** in its
window. Installing publishes to `C:\UsbLogger`, registers the service (manual start) and starts it. Uninstalling
stops and removes it (files and logs are kept). Each action asks for administrator rights through the UAC prompt.

Or by hand, from an administrator prompt:

```
dotnet publish UsbWatcher -c Release -o C:\UsbLogger
sc create UsbDeviceLogger binPath= "C:\UsbLogger\UsbWatcher.exe" start= demand
sc start UsbDeviceLogger
```

Use `start= auto` instead of `demand` to start it at every boot. Remove it with
`sc stop UsbDeviceLogger` followed by `sc delete UsbDeviceLogger`.

Stop the service before publishing over its folder, or the copy fails because the exe is locked.

## CLI

```
UsbWatcher.exe cli                   open the interactive menu
UsbWatcher.exe cli list              devices currently plugged in
UsbWatcher.exe cli watch             live stream of connect/disconnect events (Ctrl+C to stop)
UsbWatcher.exe cli history           the last 20 enable/disable actions
UsbWatcher.exe cli disable <id>      disable a device (administrator)
UsbWatcher.exe cli enable  <id>      enable a device (administrator)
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
- the argument in the installed service's command line
  (`sc.exe config UsbDeviceLogger binPath= "\"C:\UsbLogger\UsbWatcher.exe\" --UsbLogger:FileLogging=true"`, then restart it)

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
| `UsbPollingService.cs` | Background service: polls devices, logs changes, updates `UsbState`. |
| `IUsbWatcher.cs` | Interface for listing and enabling/disabling devices. |
| `WindowsUsbWatcher.cs` | Windows implementation (WMI for listing, `pnputil` for enable/disable). |
| `UsbState.cs` | Current devices and live-event subscribers, shared by the watcher and pipe server. |
| `UsbPipe.cs` | The pipe name constant shared by the server and the CLI. |
| `UsbPipeServer.cs` | Named-pipe server that answers the CLI commands. |
| `UsbCli.cs` | CLI client, interactive menu, tab completion and UAC relaunch. |
| `UsbAction.cs` | One recorded enable/disable action. |
| `UsbActionHistory.cs` | Persists the recent enable/disable actions. |
| `UsbWatcher.Tray/` | The Avalonia tray app: `App.axaml` (tray icon), `MainWindow.axaml`, `ToastWindow.axaml`, `UsbPipeClient.cs` (pipe client), `ElevatedCli.cs` (UAC relaunch). |

Device access sits behind `IUsbWatcher`, so another platform means adding an implementation and
returning it from `IUsbWatcher.Create()`.

## Tray app

`UsbWatcher.Tray` is an Avalonia (XAML) app that lives in the notification area and talks to the service over
the same pipe. A service cannot show a tray icon itself because it has no desktop, so this runs in your session.

```
dotnet run --project UsbWatcher.Tray
```

- Click the icon (or right-click, Open) for the window: **Devices** (enable/disable the selected one),
  **Live events** and **History**. Closing the window only hides it; right-click, Exit quits.
- A small toast appears when devices connect or disconnect. One plug-in produces several events (hub, composite
  device, interfaces), so they are batched into a single toast.
- The tooltip shows the device count, or "service not running". It reconnects by itself when the service restarts.
- Enabling/disabling needs administrator rights. When the tray app is not elevated it asks Windows for the UAC
  prompt and runs `UsbWatcher.exe cli enable|disable` elevated. It looks for that exe next to the tray app,
  then in `C:\UsbLogger`.
- Only one tray instance runs at a time.

## Launch profiles

`Properties/launchSettings.json` has a `Service` profile and profiles for each CLI command. Start `Service`
first, then run a CLI profile. The `disable` and `enable` profiles contain `VID_XXXX&PID_XXXX` placeholders to
replace with a real id.

### Start at logon

```
.\autostart.ps1            publish the tray app to %LOCALAPPDATA%\UsbWatcher, register a logon task, start it now
.\autostart.ps1 -Remove    remove the logon task and stop the tray app
```

No administrator rights needed. `run-tray.cmd` starts the tray app from source without registering anything.
To start the service itself at boot, run `sc config UsbDeviceLogger start= auto` from an administrator prompt.
