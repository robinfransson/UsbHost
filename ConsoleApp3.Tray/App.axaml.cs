using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace ConsoleApp3.Tray;

public partial class App : Application
{
    // "2026-10-08 21:20:59 + CONNECTED    G413 [Logitech] (USB\VID_...)"
    private static readonly Regex EventPattern =
        new(@"^\S+ \S+ (?<sign>[+-]) (?:CONNECTED|DISCONNECTED)\s+(?<desc>.+)$", RegexOptions.Compiled);

    private readonly UsbPipeClient _client = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<(bool Connected, string Name)> _pending = [];
    private readonly DispatcherTimer _batchTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    private MainWindow? _window;
    private IClassicDesktopStyleApplicationLifetime? _lifetime;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            _lifetime = lifetime;
            lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown; // live in the tray, no window needed

            _window = new MainWindow(_client);
            _window.StatusChanged += tooltip =>
            {
                if (TrayIcon.GetIcons(this) is { Count: > 0 } icons)
                    icons[0].ToolTipText = tooltip;
            };

            _batchTimer.Tick += (_, _) => FlushPending();
            _window.Show(); // launcher window on start; closing it still leaves the tray icon
            _ = _window.RefreshServiceAsync();
            _ = _window.RefreshAsync();
            _ = WatchLoopAsync(_cts.Token);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Keeps a "watch" connection open, reconnecting when the service restarts.</summary>
    private async Task WatchLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await _client.WatchAsync(
                    onConnected: () => Dispatcher.UIThread.Post(() => _ = _window!.RefreshAsync()),
                    onLine: line => Dispatcher.UIThread.Post(() => OnServiceLine(line)),
                    ct);

                Dispatcher.UIThread.Post(() => _window!.SetDisconnected());
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnServiceLine(string line)
    {
        var match = EventPattern.Match(line);
        if (!match.Success) return;

        _window!.AddEvent(line);

        // One plug-in produces several events (hub, composite device, interfaces): batch them into one toast.
        var description = match.Groups["desc"].Value;
        var bracket = description.IndexOf(" [", StringComparison.Ordinal);
        _pending.Add((match.Groups["sign"].Value == "+", bracket > 0 ? description[..bracket] : description));
        _batchTimer.Stop();
        _batchTimer.Start();
    }

    private void FlushPending()
    {
        _batchTimer.Stop();
        if (_pending.Count == 0) return;

        var lines = _pending
            .Select(p => $"{(p.Connected ? "+" : "-")} {p.Name}")
            .Distinct()
            .ToList();
        _pending.Clear();

        var body = string.Join(Environment.NewLine, lines.Take(4));
        if (lines.Count > 4) body += $"{Environment.NewLine}and {lines.Count - 4} more";

        new ToastWindow("USB devices changed", body).Show();
        _ = _window!.RefreshAsync();
    }

    private void OnTrayClicked(object? sender, EventArgs e) => ShowWindow();

    private void OnOpenClicked(object? sender, EventArgs e) => ShowWindow();

    private void OnExitClicked(object? sender, EventArgs e)
    {
        _cts.Cancel();
        _window!.AllowClose = true;
        if (TrayIcon.GetIcons(this) is { } icons) icons.Clear();
        _lifetime?.Shutdown();
    }

    private void ShowWindow()
    {
        _window!.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
        _ = _window.RefreshAsync();
    }
}
