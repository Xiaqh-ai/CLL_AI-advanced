# Register the safety-button listener as a hidden, highest-privilege task that
# starts at logon. Run from an elevated PowerShell prompt.
param(
    [string]$Port = 'COM5',
    [string]$ClassIslandExe = 'C:\CLL\app-2.1.0.1-0\ClassIsland.Desktop.exe',
    [string]$TaskName = 'PicoSafetyButtonListener'
)

$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principalInfo = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principalInfo.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell prompt.'
}

$pcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$listener = Join-Path $pcDir 'safety_listener.ps1'
if (-not (Test-Path -LiteralPath $listener)) { throw "Listener not found: $listener" }
if (-not (Test-Path -LiteralPath $ClassIslandExe)) {
    Write-Warning "ClassIsland executable not found at $ClassIslandExe; the listener will log CLASSISLAND_START_FAILED on triple-click until this path is valid."
}

$user = "$env:USERDOMAIN\$env:USERNAME"
$arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$listener`" -Port $Port -ClassIslandExe `"$ClassIslandExe`""
$action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -Argument $arguments
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
    -Description 'Pico 2 W classroom safety button: kills ClassIsland, closes foreground Edge, or starts ClassIsland on serial commands from the receiver Pico.' -Force | Out-Null

Enable-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue | Out-Null
Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 2
Write-Output "Registered and started scheduled task: $TaskName"
Get-ScheduledTask -TaskName $TaskName | Select-Object TaskName, State | Format-Table -AutoSize
