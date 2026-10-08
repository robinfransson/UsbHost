using System.Diagnostics;
using System.Management;
using System.Runtime.Versioning;

namespace ConsoleApp3;

[SupportedOSPlatform("windows")]
internal sealed class WindowsUsbDeviceProvider : IUsbDeviceProvider
{
    private const uint CmProblemDisabled = 22;

    public TimeSpan PollInterval => TimeSpan.FromSeconds(1);

    public Dictionary<string, string> GetDevices()
    {
        var devices = new Dictionary<string, string>();
        using var searcher = new ManagementObjectSearcher(
            @"SELECT DeviceID, Name, Manufacturer, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\%'");
        foreach (var device in searcher.Get())
        {
            var id = (string)device["DeviceID"];
            var name = device["Name"] as string ?? "Unknown device";
            var manufacturer = device["Manufacturer"] as string ?? "Unknown manufacturer";
            var disabled = device["ConfigManagerErrorCode"] is uint code && code == CmProblemDisabled ? " [DISABLED]" : "";
            devices[id] = $"{name} [{manufacturer}] ({id}){disabled}";
        }
        return devices;
    }

    public async Task<(bool Success, string Message)> SetEnabledAsync(string deviceId, bool enabled)
    {
        // Passing arguments as a collection avoids any shell/quoting injection from the device id.
        var psi = new ProcessStartInfo("pnputil.exe", [enabled ? "/enable-device" : "/disable-device", deviceId])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start pnputil.");
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        var message = (output + error).Trim();
        var succeeded = process.ExitCode == 0 && !message.Contains("Failed", StringComparison.OrdinalIgnoreCase);
        return (succeeded, message.Length > 0 ? message : $"pnputil exited with {process.ExitCode}");
    }
}
