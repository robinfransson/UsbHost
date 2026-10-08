using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;

namespace ConsoleApp3;

/// <summary>
/// Serves the CLI over a named pipe. Commands: "list", "watch", and (administrators only)
/// "disable <id>" / "enable <id>", where id may be any unique part of a device id.
/// </summary>
internal sealed class UsbPipeServer(UsbState state, IUsbDeviceProvider usb, UsbActionHistory history) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var pipe = CreateServer();
            try
            {
                await pipe.WaitForConnectionAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync();
                break;
            }
            _ = HandleClientAsync(pipe, stoppingToken);
        }
    }

    private static NamedPipeServerStream CreateServer()
    {
        // The service runs as LocalSystem; let normal users connect so the CLI works without elevation.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            UsbPipe.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    /// <summary>Interfaces of composite devices (the ones with an MI_xx part in their id) cannot be disabled alone; use the parent.</summary>
    private string ToPhysicalDevice(string id)
    {
        var match = Regex.Match(id, @"^(USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4})&MI_[0-9A-F]{2}\\", RegexOptions.IgnoreCase);
        if (!match.Success) return id;

        var parents = state.Snapshot.Keys
            .Where(k => k.StartsWith(match.Groups[1].Value + "\\", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return parents.Count == 1 ? parents[0] : id;
    }

    private async Task<string> SetEnabledAsync(NamedPipeServerStream pipe, bool enable, string idFragment)
    {
        // The service runs as LocalSystem, so check the *caller* is an elevated administrator.
        var isAdmin = false;
        pipe.RunAsClient(() =>
            isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator));
        if (!isAdmin)
            return "Access denied: run the CLI from an elevated (administrator) prompt.";

        if (idFragment.Length == 0)
            return "Missing device id. Use: " + (enable ? "enable" : "disable") + " <id> (e.g. VID_046D&PID_C33A)";

        // Only ever act on devices we have enumerated, never on arbitrary input.
        var matches = state.Snapshot.Keys
            .Where(id => id.Equals(idFragment, StringComparison.OrdinalIgnoreCase)
                      || id.Contains(idFragment, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var exact = matches.FirstOrDefault(id => id.Equals(idFragment, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) matches = [exact];

        if (matches.Count == 0) return $"No USB device matches '{idFragment}'.";
        if (matches.Count > 1)
            return "Ambiguous, matches:" + string.Concat(matches.Select(m => Environment.NewLine + "  " + m));

        var target = ToPhysicalDevice(matches[0]);
        var note = target == matches[0] ? "" : $"(\"{matches[0]}\" is only an interface, using its parent device {target})" + Environment.NewLine;

        var (success, message) = await usb.SetEnabledAsync(target, enable);
        if (success)
            history.Record(target, state.Snapshot.GetValueOrDefault(target, target).Replace(" " + UsbCli.DisabledMarker, ""), enable);
        return note + (success ? "OK: " : "FAILED: ") + message;
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using var _ = pipe;
        try
        {
            using var reader = new StreamReader(pipe);
            await using var writer = new StreamWriter(pipe) { AutoFlush = true };

            var request = (await reader.ReadLineAsync(ct))?.Trim() ?? "";
            var space = request.IndexOf(' ');
            var command = (space < 0 ? request : request[..space]).ToLowerInvariant();
            var argument = space < 0 ? "" : request[(space + 1)..].Trim();

            switch (command)
            {
                case "list":
                    foreach (var device in state.Devices)
                        await writer.WriteLineAsync(device);
                    break;

                case "history":
                    foreach (var a in history.Recent)
                        await writer.WriteLineAsync($"{a.Time:yyyy-MM-dd HH:mm:ss}  {(a.Enabled ? "ENABLED " : "DISABLED")}  {a.Description}");
                    break;

                case "devices":
                    foreach (var (id, description) in state.Snapshot.OrderBy(kv => kv.Value))
                        await writer.WriteLineAsync($"{id}	{description}");
                    break;

                case "watch":
                    var channel = state.Subscribe();
                    try
                    {
                        await foreach (var line in channel.Reader.ReadAllAsync(ct))
                            await writer.WriteLineAsync(line);
                    }
                    finally
                    {
                        state.Unsubscribe(channel);
                    }
                    break;

                case "enable" or "disable":
                    string reply;
                    try
                    {
                        reply = await SetEnabledAsync(pipe, command == "enable", argument);
                    }
                    catch (Exception ex) when (ex is not (IOException or OperationCanceledException))
                    {
                        reply = $"Error: {ex.Message}";
                    }
                    await writer.WriteLineAsync(reply);
                    break;

                default:
                    await writer.WriteLineAsync("Unknown command. Use: list | devices | history | watch | enable <id> | disable <id>");
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // client went away or service is stopping
        }
    }
}
