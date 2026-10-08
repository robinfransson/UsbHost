namespace ConsoleApp3;

/// <summary>Lists the USB devices currently attached, keyed by a stable per-device id.</summary>
internal interface IUsbDeviceProvider
{
    /// <summary>How often this provider should be polled.</summary>
    TimeSpan PollInterval { get; }

    Dictionary<string, string> GetDevices();

    /// <summary>Enables or disables one device by id. Needs administrator rights.</summary>
    Task<(bool Success, string Message)> SetEnabledAsync(string deviceId, bool enabled);

    static IUsbDeviceProvider Create()
    {
        if (OperatingSystem.IsWindows()) return new WindowsUsbDeviceProvider();
        throw new PlatformNotSupportedException("USB enumeration is only implemented for Windows.");
    }
}
