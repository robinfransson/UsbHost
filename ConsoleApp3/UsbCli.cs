using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleApp3;

internal static class UsbCli
{
    internal const string DisabledMarker = "[DISABLED]";

    public static async Task<int> RunAsync(string[] args)
    {
        // Set on the elevated relaunch so its console window stays open long enough to read the result.
        var pause = args is [.., "--pause"];
        if (pause) args = args[..^1];

        int result;
        if (args.Length == 0)
        {
            result = await MenuAsync();
        }
        else
        {
            // Offer to relaunch elevated for commands that need it, before the service rejects them.
            if (args[0] is "enable" or "disable" && !IsAdmin() && RelaunchElevated([.. args, "--pause"]))
                return 0;

            result = await SendAsync(string.Join(' ', args), Console.WriteLine, CancellationToken.None) ? 0 : 1;
        }

        if (pause && !Console.IsInputRedirected)
        {
            Console.WriteLine("Press any key to close...");
            Console.ReadKey(intercept: true);
        }
        return result;
    }

    internal static bool IsAdmin() =>
        OperatingSystem.IsWindows() && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Relaunches this exe elevated (shows the UAC prompt) with the given CLI arguments. True if it was launched.</summary>
    private static bool RelaunchElevated(string[] cliArgs)
    {
        Console.WriteLine("This needs administrator rights, requesting elevation...");

        var exe = Environment.ProcessPath!;
        var arguments = new List<string>();
        // Under `dotnet ConsoleApp3.dll` the process is dotnet.exe and the dll is the first argument.
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            arguments.Add(Environment.GetCommandLineArgs()[0]);
        arguments.Add("cli");
        arguments.AddRange(cliArgs);

        try
        {
            Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception) // user declined the UAC prompt
        {
            Console.WriteLine("Elevation was cancelled.");
            return false;
        }
    }

    /// <summary>Sends one command and passes each reply line to <paramref name="onLine"/>. False if the service is unreachable.</summary>
    private static async Task<bool> SendAsync(string command, Action<string> onLine, CancellationToken ct)
    {
        await using var client = new NamedPipeClientStream(".", UsbPipe.Name, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client.ConnectAsync(3000, ct);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine("Could not connect. Is the UsbDeviceLogger service running?");
            return false;
        }

        using var reader = new StreamReader(client);
        var writer = new StreamWriter(client) { AutoFlush = true };
        await writer.WriteLineAsync(command);

        try
        {
            while (await reader.ReadLineAsync(ct) is { } line)
                onLine(line);
        }
        catch (OperationCanceledException)
        {
            // user pressed Ctrl+C while watching
        }
        return true;
    }

    private static async Task<int> MenuAsync()
    {
        while (true)
        {
            Console.WriteLine();
            Console.WriteLine("USB device logger");
            Console.WriteLine("  1) List devices");
            Console.WriteLine("  2) Watch live events (Ctrl+C to return)");
            Console.WriteLine("  3) Disable a device (admin)");
            Console.WriteLine("  4) Enable a device (admin)");
            Console.WriteLine("  5) Recent enable/disable history");
            Console.WriteLine("  0) Quit");
            Console.Write("> ");

            switch (Console.ReadLine()?.Trim())
            {
                case "1":
                    if (!await SendAsync("list", Console.WriteLine, CancellationToken.None)) return 1;
                    break;
                case "2":
                    if (!await WatchAsync()) return 1;
                    break;
                case "3":
                    if (!IsAdmin() && RelaunchElevated([])) return 0;
                    if (!await PickAndSetAsync(enable: false)) return 1;
                    break;
                case "4":
                    if (!IsAdmin() && RelaunchElevated([])) return 0;
                    if (!await PickAndSetAsync(enable: true)) return 1;
                    break;
                case "5":
                    if (!await SendAsync("history", l => Console.WriteLine(l), CancellationToken.None)) return 1;
                    break;
                case "0" or null:
                    return 0;
                default:
                    Console.WriteLine("Unknown option.");
                    break;
            }
        }
    }

    private static async Task<bool> WatchAsync()
    {
        using var cts = new CancellationTokenSource();
        void OnCancel(object? _, ConsoleCancelEventArgs e)
        {
            e.Cancel = true; // stay in the menu instead of killing the process
            cts.Cancel();
        }

        Console.CancelKeyPress += OnCancel;
        try
        {
            return await SendAsync("watch", Console.WriteLine, cts.Token);
        }
        finally
        {
            Console.CancelKeyPress -= OnCancel;
        }
    }

    private static async Task<bool> PickAndSetAsync(bool enable)
    {
        var devices = new List<(string Id, string Description)>();
        if (!await SendAsync("devices", line =>
            {
                var tab = line.IndexOf('\t');
                if (tab > 0) devices.Add((line[..tab], line[(tab + 1)..]));
            }, CancellationToken.None))
            return false;

        // Only offer devices that the action would actually change.
        var pool = devices.Where(d => d.Description.EndsWith(DisabledMarker) == enable).ToList();
        if (pool.Count == 0)
        {
            Console.WriteLine(enable ? "No disabled devices." : "No devices.");
            return true;
        }

        var verb = enable ? "enable" : "disable";
        while (true)
        {
            for (var i = 0; i < pool.Count; i++)
                Console.WriteLine($"  {i + 1}) {pool[i].Description}");

            var input = ReadWithCompletion(
                $"Device to {verb} (number, name or VID/PID; Tab completes, Esc cancels): ", Completions(pool))?.Trim();
            if (string.IsNullOrEmpty(input))
            {
                Console.WriteLine("Cancelled.");
                return true;
            }

            List<(string Id, string Description)> matches;
            if (int.TryParse(input, out var number) && number >= 1 && number <= pool.Count)
                matches = [pool[number - 1]];
            else
                matches = pool.Where(d => d.Description.Contains(input, StringComparison.OrdinalIgnoreCase)).ToList();

            switch (matches.Count)
            {
                case 0:
                    Console.WriteLine($"No device matches '{input}'.");
                    return true;
                case 1:
                    return await SendAsync($"{verb} {matches[0].Id}", Console.WriteLine, CancellationToken.None);
                default:
                    Console.WriteLine($"{matches.Count} devices match, pick one:");
                    pool = matches;
                    break;
            }
        }
    }

    /// <summary>Tab-completion candidates: each device name, plus its short VID/PID form.</summary>
    private static List<string> Completions(List<(string Id, string Description)> pool)
    {
        var result = new List<string>();
        foreach (var (id, description) in pool)
        {
            var bracket = description.IndexOf(" [", StringComparison.Ordinal);
            result.Add(bracket > 0 ? description[..bracket] : description);
            var vidPid = Regex.Match(id, @"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase);
            if (vidPid.Success) result.Add(vidPid.Value);
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// ReadLine with Tab / Shift+Tab cycling through <paramref name="completions"/> containing what was typed.
    /// Pasted text arrives as ordinary key presses. Returns null on Esc.
    /// </summary>
    private static string? ReadWithCompletion(string prompt, List<string> completions)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
            return Console.ReadLine();

        var buffer = new StringBuilder();
        string? seed = null;
        var matches = new List<string>();
        var index = -1;

        void Redraw(int previousLength)
        {
            Console.Write('\r' + prompt + buffer + new string(' ', Math.Max(0, previousLength - buffer.Length)));
            Console.Write('\r' + prompt + buffer);
        }

        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            var previousLength = buffer.Length;

            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    return buffer.ToString();

                case ConsoleKey.Escape:
                    Console.WriteLine();
                    return null;

                case ConsoleKey.Backspace:
                    if (buffer.Length > 0) buffer.Length--;
                    seed = null;
                    Redraw(previousLength);
                    break;

                case ConsoleKey.Tab:
                    if (seed is null)
                    {
                        seed = buffer.ToString();
                        matches = completions
                            .Where(c => c.Contains(seed, StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(c => c.StartsWith(seed, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        index = -1;
                    }
                    if (matches.Count == 0) break;
                    var step = key.Modifiers.HasFlag(ConsoleModifiers.Shift) ? -1 : 1;
                    index = (index + step + matches.Count) % matches.Count;
                    buffer.Clear().Append(matches[index]);
                    Redraw(previousLength);
                    break;

                default:
                    if (char.IsControl(key.KeyChar)) break;
                    buffer.Append(key.KeyChar);
                    seed = null;
                    Redraw(previousLength);
                    break;
            }
        }
    }
}
