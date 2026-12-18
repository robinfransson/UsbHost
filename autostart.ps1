# Starts the UsbWatcher tray app at every logon, and starts it now.
#   .\autostart.ps1            publish the tray app and the service exe, register the logon task, start it
#   .\autostart.ps1 -Remove    remove the logon task and stop the tray app
# Runs as the current user and needs no administrator rights. The Windows service is separate: use the tray
# window (Install service) or `sc config UsbDeviceLogger start= auto` from an administrator prompt.
param([switch]$Remove)

$ErrorActionPreference = 'Stop'
$taskName = 'UsbWatcher Tray'
$installDir = Join-Path $env:LOCALAPPDATA 'UsbWatcher'
$exe = Join-Path $installDir 'UsbWatcher.Tray.exe'

Get-Process UsbWatcher.Tray -ErrorAction SilentlyContinue | Stop-Process -Force
Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue

if ($Remove) {
    Write-Host "Removed '$taskName'. Files are kept in $installDir."
    return
}

# The service exe goes next to the tray app: the tray runs it elevated for enable/disable.
foreach ($project in 'UsbWatcher.Tray', 'UsbWatcher') {
    dotnet publish (Join-Path $PSScriptRoot $project) -c Release -o $installDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $project." }
}

$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $installDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero)
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings `
    -Description 'Starts the UsbWatcher tray app at logon.' | Out-Null

Start-ScheduledTask -TaskName $taskName
Write-Host "Registered '$taskName'. The tray app starts at every logon and is running now."
