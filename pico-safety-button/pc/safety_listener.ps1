param(
    [string]$Port = "",
    [string]$ClassIslandExe = 'C:\CLL\app-2.1.0.1-0\ClassIsland.Desktop.exe',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$baseDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$logPath = Join-Path $baseDir 'safety_listener.log'
$classIslandDir = Split-Path -Parent $ClassIslandExe

function Write-Log {
    param([string]$Message)
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') $Message"
    try {
        Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    } catch {
        # Logging must never crash the safety listener.
    }
}

function Get-ReceiverPort {
    $allNames = @([System.IO.Ports.SerialPort]::GetPortNames())
    if (-not [string]::IsNullOrWhiteSpace($Port)) {
        if ($allNames -contains $Port.ToUpperInvariant()) {
            return $Port.ToUpperInvariant()
        }
        return $null
    }

    $picoPorts = @(Get-CimInstance Win32_SerialPort -ErrorAction SilentlyContinue |
        Where-Object { $_.PNPDeviceID -match 'VID_2E8A&PID_0005' -and ($allNames -contains $_.DeviceID) })
    if ($picoPorts.Count -eq 0) {
        return $null
    }

    # Prefer the receiver's usual COM port when both Picos are plugged in.
    $preferred = $picoPorts | Where-Object { $_.DeviceID -eq 'COM5' } | Select-Object -First 1
    if ($preferred) {
        return $preferred.DeviceID
    }
    return ($picoPorts | Select-Object -First 1).DeviceID
}

function Get-ClassIslandProcesses {
    return @(Get-Process -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessName -match '^ClassIsland($|\.)' })
}

function Get-ForegroundEdgeProcesses {
    # Only Edge browser processes that own a visible top-level window.
    # Background msedge processes, msedgewebview2, startup boost, crashpad,
    # GPU/utility children and MicrosoftEdgeUpdate are intentionally NOT
    # selected.  (Closing the window-owning browser process may cause its
    # renderer children to exit; the background/prefetch processes remain.)
    return @(Get-Process -ErrorAction SilentlyContinue |
        Where-Object {
            $_.ProcessName -match '^(msedge|MicrosoftEdge)$' -and
            $_.MainWindowHandle -ne [IntPtr]::Zero
        })
}

function Stop-ForegroundEdge {
    $targets = @(Get-ForegroundEdgeProcesses)
    $desc = ($targets | ForEach-Object {
        $title = if ($_.MainWindowTitle) { $_.MainWindowTitle } else { '(no title)' }
        "$($_.ProcessName):$($_.Id)[$title]"
    }) -join ', '
    if ($targets.Count -eq 0) {
        Write-Log 'NO_FOREGROUND_EDGE_PROCESS'
        return
    }
    if ($DryRun) {
        Write-Log "DRY_RUN_WOULD_KILL_FOREGROUND_EDGE $desc"
        return
    }

    try {
        $targets | Stop-Process -Force -ErrorAction Stop
        Write-Log "EDGE_FOREGROUND_KILLED $desc"
    } catch {
        Write-Log "EDGE_KILL_ERROR $($_.Exception.Message)"
    }
    Start-Sleep -Milliseconds 400
    $left = @(Get-ForegroundEdgeProcesses)
    if ($left.Count -eq 0) {
        Write-Log 'EDGE_FOREGROUND_VERIFIED_NONE'
    } else {
        $leftDesc = ($left | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ','
        Write-Log "EDGE_FOREGROUND_STILL_RUNNING $leftDesc"
    }
}

function Start-ClassIslandIfNeeded {
    $existing = @(Get-ClassIslandProcesses)
    if ($existing.Count -gt 0) {
        $desc = ($existing | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ','
        Write-Log "CLASSISLAND_ALREADY_RUNNING $desc"
        return
    }
    if ($DryRun) {
        Write-Log "DRY_RUN_WOULD_START_CLASSISLAND $ClassIslandExe"
        return
    }
    if (-not (Test-Path -LiteralPath $ClassIslandExe)) {
        Write-Log "CLASSISLAND_START_FAILED exe_not_found=$ClassIslandExe"
        return
    }

    try {
        Start-Process -FilePath $ClassIslandExe -WorkingDirectory $classIslandDir | Out-Null
        Write-Log "CLASSISLAND_START_REQUESTED $ClassIslandExe"
    } catch {
        Write-Log "CLASSISLAND_START_ERROR $($_.Exception.Message)"
        return
    }

    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        $now = @(Get-ClassIslandProcesses)
        if ($now.Count -gt 0) {
            $desc = ($now | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ','
            Write-Log "CLASSISLAND_STARTED $desc"
            return
        }
    }
    Write-Log 'CLASSISLAND_START_NOT_CONFIRMED'
}

Write-Log "LISTENER_START portArg='$Port' classIslandExe='$ClassIslandExe' dryRun=$($DryRun.IsPresent) pid=$PID"

while ($true) {
    $portName = Get-ReceiverPort
    if (-not $portName) {
        Write-Log 'WAITING_RECEIVER_PORT'
        Start-Sleep -Seconds 2
        continue
    }

    $serial = $null
    try {
        $serial = New-Object System.IO.Ports.SerialPort($portName, 115200, [System.IO.Ports.Parity]::None, 8, [System.IO.Ports.StopBits]::One)
        $serial.NewLine = "`n"
        $serial.ReadTimeout = 500
        $serial.WriteTimeout = 500
        $serial.Open()
        Write-Log "PORT_OPEN $portName"
        while ($true) {
            try {
                $line = $serial.ReadLine()
            } catch [System.TimeoutException] {
                continue
            }

            $line = $line.Trim()
            if ([string]::IsNullOrWhiteSpace($line)) {
                continue
            }
            if ($line -notmatch '^SAFETY_') {
                continue
            }

            Write-Log "RX $line"
            switch ($line) {
                'SAFETY_KILL' {
                    $targets = @(Get-ClassIslandProcesses)
                    $desc = ($targets | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ','
                    if ($targets.Count -eq 0) {
                        Write-Log 'NO_CLASSISLAND_PROCESS'
                    } elseif ($DryRun) {
                        Write-Log "DRY_RUN_WOULD_KILL $desc"
                    } else {
                        try {
                            $targets | Stop-Process -Force -ErrorAction Stop
                            Write-Log "KILLED $desc"
                        } catch {
                            Write-Log "KILL_ERROR $($_.Exception.Message)"
                        }
                        Start-Sleep -Milliseconds 300
                        $left = @(Get-ClassIslandProcesses)
                        if ($left.Count -eq 0) {
                            Write-Log 'KILL_VERIFIED_NONE'
                        } else {
                            $leftDesc = ($left | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ','
                            Write-Log "STILL_RUNNING $leftDesc"
                        }
                    }
                }
                'SAFETY_EDGE_OFF' {
                    Stop-ForegroundEdge
                }
                'SAFETY_START_CLASSISLAND' {
                    Start-ClassIslandIfNeeded
                }
            }
        }
    } catch {
        Write-Log "PORT_ERROR $($_.Exception.Message)"
    } finally {
        if ($serial) {
            try {
                if ($serial.IsOpen) { $serial.Close() }
                $serial.Dispose()
            } catch {
                # Ignore disposal errors; reconnect loop handles it.
            }
        }
    }

    Start-Sleep -Seconds 2
}
