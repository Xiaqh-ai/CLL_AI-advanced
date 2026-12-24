param(
    [ValidateSet('status', 'disable', 'enable')]
    [string]$Action = 'status'
)

$ErrorActionPreference = 'Stop'
$taskName = 'PicoSafetyButtonListener'
$baseDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$logPath = Join-Path $baseDir 'safety_listener.log'

function Get-ListenerProcesses {
    return @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue |
        Where-Object {
            $_.Name -match '^(powershell|pwsh)\.exe$' -and
            $_.CommandLine -and
            $_.CommandLine -match 'safety_listener\.ps1' -and
            $_.CommandLine -notmatch 'safety_control\.ps1' -and
            $_.ProcessId -ne $PID
        })
}

switch ($Action) {
    'disable' {
        try { Disable-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue | Out-Null } catch { }
        try { Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue } catch { }
        foreach ($p in Get-ListenerProcesses) {
            try { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue } catch { }
        }
        Write-Output 'Safety button listener disabled/stopped. The Pico receiver stays powered but its SAFETY_KILL lines will be ignored until re-enabled.'
    }
    'enable' {
        Enable-ScheduledTask -TaskName $taskName -ErrorAction Stop | Out-Null
        Start-ScheduledTask -TaskName $taskName
        Start-Sleep -Seconds 2
        Write-Output 'Safety button listener enabled/started.'
        Get-ListenerProcesses | Select-Object ProcessId,CommandLine | Format-List
    }
    default {
        Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue |
            Select-Object TaskName,State | Format-Table -AutoSize
        $procs = Get-ListenerProcesses
        if ($procs.Count -eq 0) {
            Write-Output 'Listener process: NONE'
        } else {
            $procs | Select-Object ProcessId,CommandLine | Format-List
        }
        if (Test-Path -LiteralPath $logPath) {
            Write-Output '--- last listener log lines ---'
            Get-Content -LiteralPath $logPath -Encoding UTF8 -Tail 12
        }
    }
}
