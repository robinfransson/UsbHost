<#
.SYNOPSIS
    Installs, updates, removes or checks the UsbDeviceLogger Windows service.

.EXAMPLE
    .\service.ps1 install              # publish to C:\UsbLogger, register (manual start) and start it
    .\service.ps1 install -Start auto  # same, but start at every boot
    .\service.ps1 install -FileLogging # also write usb-log.txt (file logging is off by default)
    .\service.ps1 update               # stop, republish over the install folder, start again
    .\service.ps1 uninstall            # stop and remove the service (files and logs are kept)
    .\service.ps1 status
#>
param(
    [Parameter(Position = 0)]
    [ValidateSet('install', 'update', 'uninstall', 'status')]
    [string]$Action = 'status',

    [string]$InstallDir = 'C:\UsbLogger',

    [ValidateSet('auto', 'demand')]
    [string]$Start = 'demand',

    [switch]$FileLogging
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'UsbDeviceLogger'
$Project = Join-Path $PSScriptRoot 'ConsoleApp3\ConsoleApp3.csproj'
$Exe = Join-Path $InstallDir 'ConsoleApp3.exe'

# Creating and stopping services needs administrator rights: relaunch elevated if necessary.
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrator')
if (-not $isAdmin) {
    Write-Host 'Administrator rights required, requesting elevation...'
    $arguments = @('-NoProfile', '-NoExit', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"",
        $Action, '-InstallDir', "`"$InstallDir`"", '-Start', $Start)
    if ($FileLogging) { $arguments += '-FileLogging' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $arguments
    return
}

function Get-UsbService { Get-Service -Name $ServiceName -ErrorAction SilentlyContinue }

function Publish-App {
    Write-Host "Publishing to $InstallDir ..."
    dotnet publish $Project -c Release -o $InstallDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }
}

function Stop-UsbService {
    $service = Get-UsbService
    if ($service -and $service.Status -ne 'Stopped') {
        Write-Host 'Stopping service...'
        Stop-Service -Name $ServiceName
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
}

switch ($Action) {
    'install' {
        if (Get-UsbService) { throw "$ServiceName is already installed. Use 'update' to redeploy it." }
        Publish-App
        $startupType = if ($Start -eq 'auto') { 'Automatic' } else { 'Manual' }
        # Arguments in the service's command line reach the app; this is how file logging is switched on.
        $binaryPath = "`"$Exe`"" + $(if ($FileLogging) { ' --UsbLogger:FileLogging=true' } else { '' })
        New-Service -Name $ServiceName -BinaryPathName $binaryPath -DisplayName 'USB Device Logger' `
            -Description 'Logs USB connects/disconnects and allows enabling/disabling devices.' `
            -StartupType $startupType | Out-Null
        Start-Service -Name $ServiceName
        Write-Host "Installed and started ($startupType start). Try: $Exe cli list"
    }
    'update' {
        if (-not (Get-UsbService)) { throw "$ServiceName is not installed. Use 'install' first." }
        Stop-UsbService
        Publish-App
        Start-Service -Name $ServiceName
        Write-Host 'Updated and started.'
    }
    'uninstall' {
        if (-not (Get-UsbService)) { throw "$ServiceName is not installed." }
        Stop-UsbService
        sc.exe delete $ServiceName | Out-Null
        Write-Host "Service removed. Files and logs remain in $InstallDir."
    }
    'status' {
        $service = Get-UsbService
        if ($service) { $service | Format-List Name, DisplayName, Status, StartType }
        else { Write-Host "$ServiceName is not installed." }
    }
}
