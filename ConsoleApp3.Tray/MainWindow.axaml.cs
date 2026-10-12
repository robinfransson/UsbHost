using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ConsoleApp3.Tray;

public partial class MainWindow : Window
{
    private const int MaxEvents = 200;

    private readonly UsbPipeClient _client = new();
    private readonly ObservableCollection<DeviceItem> _devices = [];
    private readonly ObservableCollection<string> _events = [];
    private readonly ObservableCollection<string> _history = [];

    /// <summary>Set by the app when it is really exiting; otherwise closing the window only hides it.</summary>
    internal bool AllowClose { get; set; }

    /// <summary>Raised with a one-line summary for the tray tooltip.</summary>
    internal event Action<string>? StatusChanged;

    public MainWindow() => InitializeComponent();

    internal MainWindow(UsbPipeClient client) : this()
    {
        _client = client;
        DevicesList.ItemsSource = _devices;
        EventsList.ItemsSource = _events;
        HistoryList.ItemsSource = _history;

        Closing += (_, e) =>
        {
            if (AllowClose) return;
            e.Cancel = true;
            Hide();
        };
    }

    internal void AddEvent(string line)
    {
        _events.Insert(0, line);
        while (_events.Count > MaxEvents)
            _events.RemoveAt(_events.Count - 1);
    }

    internal void SetDisconnected() => SetStatus("Service not running", "USB Device Logger - service not running");

    internal async Task RefreshAsync()
    {
        var devices = await _client.SendAsync("devices");
        if (devices is null)
        {
            SetDisconnected();
            return;
        }

        var selectedId = (DevicesList.SelectedItem as DeviceItem)?.Id;
        _devices.Clear();
        foreach (var item in devices.Select(DeviceItem.Parse).OfType<DeviceItem>())
            _devices.Add(item);
        DevicesList.SelectedItem = _devices.FirstOrDefault(d => d.Id == selectedId);

        var disabled = _devices.Count(d => d.IsDisabled);
        var summary = $"{_devices.Count} USB devices" + (disabled > 0 ? $", {disabled} disabled" : "");
        SetStatus($"Connected to service - {summary}", $"USB Device Logger - {summary}");

        var history = await _client.SendAsync("history");
        if (history is not null)
        {
            _history.Clear();
            foreach (var line in history) _history.Add(line);
        }
    }

    private ServiceState _serviceState = ServiceState.Changing;

    internal async Task RefreshServiceAsync()
    {
        _serviceState = await ServiceControl.QueryAsync();
        ApplyServiceState();
    }

    private void ApplyServiceState()
    {
        var installed = _serviceState is not ServiceState.NotInstalled;
        InstallButton.Content = installed ? "Uninstall service" : "Install service";
        StartStopButton.Content = _serviceState == ServiceState.Running ? "Stop" : "Start";
        StartStopButton.IsEnabled = _serviceState is ServiceState.Running or ServiceState.Stopped;
        InstallButton.IsEnabled = _serviceState != ServiceState.Changing;
        ServiceStateText.Text = _serviceState switch
        {
            ServiceState.NotInstalled => "Service not installed",
            ServiceState.Stopped => "Service stopped",
            ServiceState.Running => "Service running",
            _ => "Service changing state...",
        };
    }

    private async void OnInstallClicked(object? sender, RoutedEventArgs e) =>
        await ChangeServiceAsync(_serviceState is ServiceState.NotInstalled
            ? ("Installing the service (publishes the app, can take a minute)...", ServiceControl.InstallAsync)
            : ("Removing the service...", ServiceControl.UninstallAsync));

    private async void OnStartStopClicked(object? sender, RoutedEventArgs e) =>
        await ChangeServiceAsync(_serviceState == ServiceState.Running
            ? ("Stopping the service...", ServiceControl.StopAsync)
            : ("Starting the service...", ServiceControl.StartAsync));

    private async Task ChangeServiceAsync((string Message, Func<Task<string?>> Action) change)
    {
        InstallButton.IsEnabled = StartStopButton.IsEnabled = false;
        MessageText.Text = change.Message + " Waiting for the UAC prompt...";
        try
        {
            MessageText.Text = await change.Action() ?? "Done.";
        }
        finally
        {
            await RefreshServiceAsync();
            await RefreshAsync();
        }
    }

    private void SetStatus(string text, string tooltip)
    {
        StatusText.Text = text;
        StatusChanged?.Invoke(tooltip);
    }

    private async void OnRefreshClicked(object? sender, RoutedEventArgs e) => await RefreshAsync();

    private async void OnDisableClicked(object? sender, RoutedEventArgs e) => await ChangeSelectedAsync(enable: false);

    private async void OnEnableClicked(object? sender, RoutedEventArgs e) => await ChangeSelectedAsync(enable: true);

    private async Task ChangeSelectedAsync(bool enable)
    {
        if (DevicesList.SelectedItem is not DeviceItem device)
        {
            MessageText.Text = "Select a device first.";
            return;
        }

        var verb = enable ? "enable" : "disable";
        DisableButton.IsEnabled = EnableButton.IsEnabled = false;
        try
        {
            MessageText.Text = $"Asking the service to {verb} {device.Name}...";
            var reply = await _client.SendAsync($"{verb} {device.Id}");
            if (reply is null)
            {
                MessageText.Text = "Service not running.";
                return;
            }

            var text = string.Join(Environment.NewLine, reply);
            if (text.StartsWith("Access denied", StringComparison.OrdinalIgnoreCase))
            {
                // Not elevated: let Windows show the UAC prompt and run the CLI as administrator.
                MessageText.Text = "Administrator rights needed, waiting for the UAC prompt...";
                text = await ElevatedCli.RunAsync(enable, device.Id) ?? $"Requested {verb} of {device.Name} as administrator.";
            }

            MessageText.Text = text;
            await Task.Delay(1500); // let the service's next poll pick up the change
            await RefreshAsync();
        }
        finally
        {
            DisableButton.IsEnabled = EnableButton.IsEnabled = true;
        }
    }
}
