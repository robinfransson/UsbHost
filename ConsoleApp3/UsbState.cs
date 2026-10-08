using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ConsoleApp3;

/// <summary>Shared between the watcher (writer) and the pipe server (readers).</summary>
internal sealed class UsbState
{
    private readonly ConcurrentDictionary<Channel<string>, byte> _subscribers = new();
    private volatile IReadOnlyDictionary<string, string> _devices = new Dictionary<string, string>();

    public IReadOnlyList<string> Devices => _devices.Values.Order().ToList();

    public IReadOnlyDictionary<string, string> Snapshot => _devices;

    public void SetDevices(IReadOnlyDictionary<string, string> devices) => _devices = devices;

    public Channel<string> Subscribe()
    {
        var channel = Channel.CreateUnbounded<string>();
        _subscribers[channel] = 0;
        return channel;
    }

    public void Unsubscribe(Channel<string> channel) => _subscribers.TryRemove(channel, out _);

    public void Publish(string line)
    {
        foreach (var channel in _subscribers.Keys)
            channel.Writer.TryWrite(line);
    }
}
