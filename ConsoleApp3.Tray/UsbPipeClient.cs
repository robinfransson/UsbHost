using System.IO.Pipes;

namespace ConsoleApp3.Tray;

/// <summary>Talks to the UsbDeviceLogger service over its named pipe (same protocol as the CLI).</summary>
internal sealed class UsbPipeClient
{
    private const string PipeName = "UsbDeviceLogger";

    /// <summary>Sends one command and returns the reply lines, or null when the service is unreachable.</summary>
    public async Task<List<string>?> SendAsync(string command, CancellationToken ct = default)
    {
        await using var client = await ConnectAsync(ct);
        if (client is null) return null;

        var lines = new List<string>();
        try
        {
            using var reader = new StreamReader(client);
            var writer = new StreamWriter(client) { AutoFlush = true };
            await writer.WriteLineAsync(command);
            while (await reader.ReadLineAsync(ct) is { } line)
                lines.Add(line);
        }
        catch (IOException)
        {
            return null;
        }
        return lines;
    }

    /// <summary>Streams live event lines until the connection drops. Returns false if it could not connect.</summary>
    public async Task<bool> WatchAsync(Action onConnected, Action<string> onLine, CancellationToken ct)
    {
        await using var client = await ConnectAsync(ct);
        if (client is null) return false;

        try
        {
            using var reader = new StreamReader(client);
            var writer = new StreamWriter(client) { AutoFlush = true };
            await writer.WriteLineAsync("watch");
            onConnected();
            while (await reader.ReadLineAsync(ct) is { } line)
                onLine(line);
        }
        catch (IOException)
        {
            // service stopped
        }
        return true;
    }

    private static async Task<NamedPipeClientStream?> ConnectAsync(CancellationToken ct)
    {
        var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client.ConnectAsync(1500, ct);
            return client;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            await client.DisposeAsync();
            return null;
        }
    }
}
