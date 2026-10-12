using System.ComponentModel;
using System.Diagnostics;

namespace ConsoleApp3.Tray;

internal enum ServiceState
{
    NotInstalled,
    Stopped,
    Running,
    Changing,
}

/// <summary>
/// Installs, removes, starts and stops the UsbDeviceLogger Windows service. Querying needs no rights;
/// changing it runs elevated, so Windows shows the UAC prompt.
/// </summary>
internal static class ServiceControl
{
    private const string ServiceName = "UsbDeviceLogger";
    private const string InstallDir = @"C:\UsbLogger";
    private const int ServiceDoesNotExist = 1060;

    public static async Task<ServiceState> QueryAsync()
    {
        var psi = new ProcessStartInfo("sc.exe", ["query", ServiceName])
        {
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        if (process.ExitCode == ServiceDoesNotExist) return ServiceState.NotInstalled;
        if (output.Contains("RUNNING")) return ServiceState.Running;
        if (output.Contains("STOPPED")) return ServiceState.Stopped;
        return ServiceState.Changing;
    }

    /// <summary>Publishes to C:\UsbLogger, registers the service and starts it.</summary>
    public static async Task<string?> InstallAsync()
    {
        var project = FindUp(Path.Combine("ConsoleApp3", "ConsoleApp3.csproj"));
        if (project is null)
            return "ConsoleApp3.csproj was not found above the tray app. Run the tray app from the repository.";

        var exe = Path.Combine(InstallDir, "ConsoleApp3.exe");
        var script = $"dotnet publish \"{project}\" -c Release -o \"{InstallDir}\" " +
                     $"&& sc.exe create {ServiceName} binPath= \"\\\"{exe}\\\"\" start= demand DisplayName= \"USB Device Logger\" " +
                     $"&& sc.exe start {ServiceName}";
        return await RunElevatedAsync("cmd.exe", ["/c", script]) ?? await WaitForAsync(ServiceState.Running);
    }

    public static async Task<string?> UninstallAsync()
    {
        // Stop first so the delete takes effect immediately instead of when the service ends.
        var error = await RunElevatedAsync("cmd.exe", ["/c", $"sc.exe stop {ServiceName} & sc.exe delete {ServiceName}"]);
        return error ?? await WaitForAsync(ServiceState.NotInstalled);
    }

    public static async Task<string?> StartAsync() =>
        await RunElevatedAsync("sc.exe", ["start", ServiceName]) ?? await WaitForAsync(ServiceState.Running);

    public static async Task<string?> StopAsync() =>
        await RunElevatedAsync("sc.exe", ["stop", ServiceName]) ?? await WaitForAsync(ServiceState.Stopped);

    /// <returns>Null on success, otherwise what went wrong.</returns>
    private static async Task<string?> RunElevatedAsync(string file, IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var process = Process.Start(psi);
            if (process is null) return "Could not start the elevated process.";
            await process.WaitForExitAsync();
            return null; // sc.exe exit codes are checked by waiting for the expected state instead
        }
        catch (Win32Exception)
        {
            return "Elevation was cancelled.";
        }
    }

    private static async Task<string?> WaitForAsync(ServiceState expected)
    {
        for (var i = 0; i < 40; i++)
        {
            if (await QueryAsync() == expected) return null;
            await Task.Delay(500);
        }

        return $"The service did not reach the state '{expected}'.";
    }

    private static string? FindUp(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }
}
