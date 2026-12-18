using UsbWatcher;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

internal sealed class UsbPollingService(ILogger<UsbPollingService> logger, IUsbWatcher usb, UsbState state, IConfiguration configuration)
    : BackgroundService
{
    private static readonly string LogFile = Path.Combine(AppContext.BaseDirectory, "usb-log.txt");

    // Off by default. Enable with the command-line argument --UsbLogger:FileLogging=true (or the
    // UsbLogger__FileLogging environment variable, or "UsbLogger": { "FileLogging": true } in appsettings.json).
    private readonly bool _fileLogging = configuration.GetValue<bool>("UsbLogger:FileLogging");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var current = usb.GetDevices();
        state.SetDevices(current);
        Log($"Started. {current.Count} USB device(s) present:");
        foreach (var d in current.Values.OrderBy(v => v))
            Log($"  = {d}");
        Log(_fileLogging ? $"Watching for changes (logging to {LogFile})." : "Watching for changes (file logging is off).");
        if (!UsbCli.IsAdmin())
            Log("! Not running as administrator: enable/disable commands will fail (an installed Windows service runs as LocalSystem and is fine).");

        using var timer = new PeriodicTimer(usb.PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Dictionary<string, string> latest;
                try
                {
                    latest = usb.GetDevices();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log($"! USB query failed: {ex.Message}");
                    continue;
                }

                foreach (var desc in latest.Where(kv => !current.ContainsKey(kv.Key)).Select(kv => kv.Value))
                    Log($"+ CONNECTED    {desc}");
                foreach (var desc in current.Where(kv => !latest.ContainsKey(kv.Key)).Select(kv => kv.Value))
                    Log($"- DISCONNECTED {desc}");

                current = latest;
                state.SetDevices(current);
            }
        }
        catch (OperationCanceledException)
        {
        }

        Log("Stopped.");
    }

    private void Log(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}";
        logger.LogInformation("{Message}", message);
        if (_fileLogging)
            File.AppendAllText(LogFile, line + Environment.NewLine);
        state.Publish(line);
    }
}