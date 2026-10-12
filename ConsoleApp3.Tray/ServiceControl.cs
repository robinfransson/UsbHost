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
    private const string NotWindows = "Only supported on Windows.";
    private const string InstallDir = @"C:\UsbLogger";
    private const int ServiceDoesNotExist = 1060;

    public static async Task<ServiceState> QueryAsync()
    {
        if (!OperatingSystem.IsWindows()) return ServiceState.NotInstalled;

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
        var error = await RunScriptAsync(
        [
            $"dotnet publish \"{project}\" -c Release -o \"{InstallDir}\" || exit /b 1",
            $"sc.exe create {ServiceName} binPath= \"\\\"{exe}\\\"\" start= demand DisplayName= \"USB Device Logger\" || exit /b 1",
            $"sc.exe start {ServiceName} || exit /b 1",
        ]);
        return error ?? await WaitForAsync(ServiceState.Running);
    }

    public static async Task<string?> UninstallAsync()
    {
        // Stop first so the delete takes effect immediately instead of when the service ends.
        var error = await RunScriptAsync([$"sc.exe stop {ServiceName}", $"sc.exe delete {ServiceName} || exit /b 1"]);
        return error ?? await WaitForAsync(ServiceState.NotInstalled);
    }

    /// <summary>
    /// Runs the lines as an elevated batch file, so quoting is the batch file's problem and not the command
    /// line's, and keeps the output in a log that is quoted back when a step fails.
    /// </summary>
    private static async Task<string?> RunScriptAsync(IEnumerable<string> lines)
    {
        if (!OperatingSystem.IsWindows()) return NotWindows;

        var script = Path.Combine(Path.GetTempPath(), "usb-logger-service.cmd");
        var log = Path.Combine(Path.GetTempPath(), "usb-logger-service.log");
        File.WriteAllLines(script,
        [
            "@echo off",
            $"call :run > \"{log}\" 2>&1",
            "exit /b %errorlevel%",
            ":run",
            .. lines,
        ]);
        File.Delete(log);

        var (error, exitCode) = await ElevateAsync(script, []);
        if (error is not null) return error;
        if (exitCode == 0) return null;

        var tail = File.Exists(log) ? string.Join(" | ", File.ReadLines(log).Where(l => l.Length > 0).TakeLast(3)) : "no output";
        return $"Failed (exit code {exitCode}): {tail}. Full log: {log}";
    }

    public static async Task<string?> StartAsync() =>
        await RunElevatedAsync("sc.exe", ["start", ServiceName]) ?? await WaitForAsync(ServiceState.Running);

    public static async Task<string?> StopAsync() =>
        await RunElevatedAsync("sc.exe", ["stop", ServiceName]) ?? await WaitForAsync(ServiceState.Stopped);

    /// <returns>Null on success, otherwise what went wrong.</returns>
    private static async Task<string?> RunElevatedAsync(string file, IEnumerable<string> arguments) =>
        (await ElevateAsync(file, arguments)).Error;

    private static async Task<(string? Error, int ExitCode)> ElevateAsync(string file, IEnumerable<string> arguments)
    {
        if (!OperatingSystem.IsWindows()) return (NotWindows, -1);

        var psi = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var process = Process.Start(psi);
            if (process is null) return ("Could not start the elevated process.", -1);
            await process.WaitForExitAsync();
            return (null, process.ExitCode);
        }
        catch (Win32Exception)
        {
            return ("Elevation was cancelled.", -1);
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
