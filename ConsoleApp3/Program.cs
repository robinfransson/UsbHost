using ConsoleApp3;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// `ConsoleApp3.exe cli [list|watch|...]` (no command opens a menu) talks to the running service instead of starting a new one.
if (args is ["cli", ..])
    return await UsbCli.RunAsync(args[1..]);

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "UsbDeviceLogger");
builder.Services.AddSingleton(IUsbDeviceProvider.Create());
builder.Services.AddSingleton<UsbState>();
builder.Services.AddSingleton<UsbActionHistory>();
builder.Services.AddHostedService<UsbWatcher>();
builder.Services.AddHostedService<UsbPipeServer>();
await builder.Build().RunAsync();
return 0;