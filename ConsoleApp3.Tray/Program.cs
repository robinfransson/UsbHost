using Avalonia;

namespace ConsoleApp3.Tray;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // One tray icon is enough.
        using var mutex = new Mutex(true, @"Local\UsbDeviceLoggerTray", out var isFirstInstance);
        if (!isFirstInstance) return;

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args);
    }
}
