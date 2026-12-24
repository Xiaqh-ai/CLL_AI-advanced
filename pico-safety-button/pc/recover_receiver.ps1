# Recovery helper for the receiver Pico when an old/broken main.py is wedged
# and the receiver's serial port no longer answers the MicroPython REPL.
#
# Prerequisites:
#   - picotool on PATH (or pass -Picotool C:\path\picotool.exe)
#   - mpremote on PATH (pip install mpremote) (or pass -Mpremote C:\path\mpremote.exe)
#   - The receiver Pico in BOOTSEL mode: unplug USB, hold BOOTSEL, plug USB,
#     release when the RP2350 drive appears.
#   - Listener stopped (safety_control.ps1 disable) so COM5 is free.
#
# Steps:
#   1. Wait for the RP2350 BOOTSEL volume.
#   2. Erase the receiver flash (removes old main.py/filesystem).
#   3. Flash MicroPython v1.28.0 for Pico 2 W.
#   4. Write firmware\receiver_main.py as :main.py.
#   5. Start the PicoSafetyButtonListener scheduled task again (if present).
#
# This script is intentionally conservative: it refuses to erase anything
# until the RP2350 BOOTSEL volume is present.

param(
    [string]$Port = 'COM5',
    [string]$Uf2 = '',
    [string]$Picotool = '',
    [string]$Mpremote = '',
    [string]$TaskName = 'PicoSafetyButtonListener',
    [switch]$SkipTaskStart
)

$ErrorActionPreference = 'Stop'
$pcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$picoDir = Split-Path -Parent $pcDir

if (-not $Uf2) { $Uf2 = Join-Path $picoDir 'firmware\RPI_PICO2_W-v1.28.0.uf2' }
if (-not $Picotool) {
    $cmd = Get-Command picotool -ErrorAction SilentlyContinue
    if ($cmd) { $Picotool = $cmd.Source }
}
if (-not $Mpremote) {
    $cmd = Get-Command mpremote -ErrorAction SilentlyContinue
    if ($cmd) { $Mpremote = $cmd.Source }
}

if (-not $Picotool -or -not (Test-Path -LiteralPath $Picotool)) {
    throw 'picotool not found. Install picotool (https://github.com/raspberrypi/pico-sdk-tools/releases) and pass -Picotool.'
}
if (-not $Mpremote -or -not (Test-Path -LiteralPath $Mpremote)) {
    throw 'mpremote not found. Run: pip install mpremote, then pass -Mpremote.'
}
if (-not (Test-Path -LiteralPath $Uf2)) {
    throw "MicroPython UF2 not found: $Uf2"
}
$receiverMain = Join-Path $picoDir 'firmware\receiver_main.py'
if (-not (Test-Path -LiteralPath $receiverMain)) {
    throw "receiver_main.py not found: $receiverMain"
}

Write-Output 'Waiting for an RP2350 BOOTSEL volume...'
$deadline = (Get-Date).AddMinutes(3)
$vol = $null
while ((Get-Date) -lt $deadline) {
    $vol = (Get-CimInstance Win32_LogicalDisk | Where-Object { $_.VolumeName -eq 'RP2350' } | Select-Object -First 1).DeviceID
    if ($vol) { break }
    Start-Sleep -Seconds 2
}
if (-not $vol) {
    throw 'RP2350 BOOTSEL volume did not appear. Put the receiver into BOOTSEL first.'
}
Write-Output "Found BOOTSEL volume: $vol"

Write-Output 'Erasing receiver flash (old main.py/filesystem will be removed)...'
& $Picotool erase -a 2>&1 | Select-Object -Last 5
Start-Sleep -Seconds 2

Write-Output 'Flashing MicroPython firmware...'
$bootVolume = (Get-CimInstance Win32_LogicalDisk | Where-Object { $_.VolumeName -eq 'RP2350' } | Select-Object -First 1).DeviceID
if (-not $bootVolume) { throw 'RP2350 volume disappeared after erase.' }
Copy-Item -LiteralPath $Uf2 -Destination "$bootVolume\firmware.uf2" -Force
Start-Sleep -Seconds 12

Write-Output "Writing receiver main.py to $Port..."
& $Mpremote connect $Port fs cp $receiverMain :main.py 2>&1 | Select-Object -Last 3
& $Mpremote connect $Port reset 2>&1 | Select-Object -Last 2
Start-Sleep -Seconds 4

if (-not $SkipTaskStart) {
    $task = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    if ($task) {
        Write-Output "Starting scheduled task $TaskName..."
        Enable-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue | Out-Null
        Start-ScheduledTask -TaskName $TaskName
        Start-Sleep -Seconds 8
    } else {
        Write-Output "Scheduled task $TaskName not found; start the listener manually."
    }
}

$logPath = Join-Path $pcDir 'safety_listener.log'
if (Test-Path -LiteralPath $logPath) {
    Write-Output '--- listener log tail ---'
    Get-Content -LiteralPath $logPath -Encoding UTF8 -Tail 12
}
Write-Output 'Done. If the button/remote Pico is not running remote_main.py, reset it too.'
