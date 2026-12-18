namespace UsbGuard;

internal sealed record UsbAction(DateTime Time, string DeviceId, string Description, bool Enabled);
