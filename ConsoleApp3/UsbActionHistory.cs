using System.Text.Json;

namespace ConsoleApp3;

/// <summary>Remembers the most recent enable/disable actions, persisted next to the exe so they survive restarts.</summary>
internal sealed class UsbActionHistory
{
    private const int MaxEntries = 20;
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "usb-actions.json");

    private readonly object _lock = new();
    private readonly List<UsbAction> _actions = Load();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<UsbAction> Recent
    {
        get
        {
            lock (_lock) return _actions.AsEnumerable().Reverse().ToList();
        }
    }

    public void Record(string deviceId, string description, bool enabled)
    {
        lock (_lock)
        {
            _actions.Add(new UsbAction(DateTime.Now, deviceId, description, enabled));
            if (_actions.Count > MaxEntries)
                _actions.RemoveRange(0, _actions.Count - MaxEntries);

            try
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(_actions));
            }
            catch (IOException)
            {
                // history is a convenience; keep the in-memory copy
            }
        }
    }

    private static List<UsbAction> Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<List<UsbAction>>(File.ReadAllText(FilePath)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }
}
