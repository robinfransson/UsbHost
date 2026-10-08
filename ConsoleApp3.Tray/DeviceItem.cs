namespace ConsoleApp3.Tray;

/// <summary>One line of the service's "devices" reply: <c>id TAB description</c>.</summary>
internal sealed record DeviceItem(string Id, string Name, string Details, bool IsDisabled)
{
    private const string DisabledMarker = "[DISABLED]";

    public static DeviceItem? Parse(string line)
    {
        var tab = line.IndexOf('\t');
        if (tab <= 0) return null;

        var id = line[..tab];
        var description = line[(tab + 1)..];
        var disabled = description.EndsWith(DisabledMarker);

        var bracket = description.IndexOf(" [", StringComparison.Ordinal);
        var name = bracket > 0 ? description[..bracket] : description;
        return new DeviceItem(id, name, id, disabled);
    }
}
