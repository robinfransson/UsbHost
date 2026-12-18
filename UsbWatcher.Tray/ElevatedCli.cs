using System.ComponentModel;
using System.Diagnostics;

namespace UsbWatcher.Tray;

/// <summary>
/// The service only lets elevated administrators enable/disable devices, so when the tray app is not
/// elevated it asks Windows (UAC prompt) to run the service exe's CLI as administrator.
/// </summary>
internal static class ElevatedCli
{
    private static readonly string[] Candidates =
    [
        Path.Combine(AppContext.BaseDirectory, "UsbWatcher.exe"),
        @"C:\UsbLogger\UsbWatcher.exe",
    ];

    /// <returns>A message for the user; null when the elevated command ran.</returns>
    public static async Task<string?> RunAsync(bool enable, string deviceId)
    {
        var exe = Candidates.FirstOrDefault(File.Exists);
        if (exe is null)
            return @"Needs administrator rights, but UsbWatcher.exe was not found next to the tray app or in C:\UsbLogger.";

        var psi = new ProcessStartInfo(exe, ["cli", enable ? "enable" : "disable", deviceId])
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var process = Process.Start(psi);
            if (process is not null)
                await process.WaitForExitAsync();
            return null;
        }
        catch (Win32Exception)
        {
            return "Elevation was cancelled.";
        }
    }
}
