[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PublishDirectory,
    [ValidateSet('Both', 'Open', 'Closed')][string] $Library = 'Both',
    [string] $ControllerSetup = 'not recorded',
    [ValidateRange(1, 600)][int] $Seconds = 60,
    [ValidateRange(1, 20)][int] $Repeats = 3,
    [string] $OutputCsv,
    [switch] $VerifyLifecycle
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
$desktop = (Resolve-Path -LiteralPath (Join-Path $publish 'desktop/GameHelper.Desktop.exe')).Path
$hostImage = Join-Path $publish 'GameHelper.ConsoleHost.exe'
$isolated = Join-Path ([IO.Path]::GetTempPath()) ('GameHelper.WakeMeasure.' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $isolated | Out-Null
$config = Join-Path $isolated 'config.yml'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$scope = $identity.User.Value + '|' + $config.ToUpperInvariant()
$identity.Dispose()
$hash = [Security.Cryptography.SHA256]::Create()
$digest = [BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($scope))).Replace('-', '')
$hash.Dispose()
$libraryMutex = 'Local\GameHelper.Library.v1.' + $digest.Substring(0, 24) + '.Desktop'
$quotedConfig = [regex]::Escape($config)
$configArgument = '(?:^|\s)--config\s+(?:"' + $quotedConfig + '"|' + $quotedConfig + ')(?=\s|$)'
$formerData = $env:GAMEHELPER_DATA_DIR
$formerOffscreen = $env:GAMEHELPER_TEST_OFFSCREEN
$previousSingleInstance = $env:GAMEHELPER_CONSOLEHOST_DISABLE_SINGLE_INSTANCE
$libraryWindow = $null
$broker = $null
$parentProbe = $null

function Start-Library {
    Start-Process -FilePath $desktop -ArgumentList "--config `"$config`" --no-start-host" -WindowStyle Hidden -PassThru
}

function Stop-ProbeProcess($Process) {
    if ($null -eq $Process) { return }
    try {
        if (-not $Process.HasExited) { $Process.Kill(); $Process.WaitForExit() }
    } finally { $Process.Dispose() }
}

function Test-LibraryPresent {
    $claim = $null
    if (-not [Threading.Mutex]::TryOpenExisting($libraryMutex, [ref] $claim)) { return $false }
    $claim.Dispose()
    return $true
}

function Wait-Library($Process) {
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($Process.HasExited) { throw "Isolated library exited with code $($Process.ExitCode)." }
        # The offscreen GUI need not have a visible main window; the ownership mutex is authoritative.
        if (Test-LibraryPresent) { return }
        Start-Sleep -Milliseconds 50
    } while ($deadline.Elapsed.TotalSeconds -lt 15)
    throw 'Isolated library did not claim the isolated input namespace.'
}

function Stop-UnexpectedProbeChildren {
    # A real chord can start an extra Desktop and, from it, a host. Match both the exact
    # image and unique config argument, never stop all processes with a matching executable name.
    foreach ($image in @($desktop, $hostImage)) {
        $exeName = [IO.Path]::GetFileName($image)
        foreach ($candidate in (Get-CimInstance Win32_Process -Filter "Name='$exeName'")) {
            if ($candidate.ExecutablePath -ne $image -or $candidate.CommandLine -notmatch $configArgument) { continue }
            $child = Get-Process -Id $candidate.ProcessId -ErrorAction SilentlyContinue
            if ($null -eq $child) { continue }
            try {
                $null = $child.SafeHandle # Keep the verified process identity through termination.
                if ($child.HasExited -or $child.Path -ne $image -or
                    [math]::Abs(($child.StartTime - $candidate.CreationDate).TotalSeconds) -gt 1) { continue }
                $child.Kill()
                $child.WaitForExit()
            } catch {
                if (-not $child.HasExited) { throw }
            } finally {
                $child.Dispose()
            }
        }
    }
}

function Read-Broker($Process) {
    $threads = @{}
    # PerfProc exposes cumulative raw context switches. This is a scheduler proxy, not an SDL poll count.
    foreach ($thread in (Get-CimInstance Win32_PerfRawData_PerfProc_Thread -Filter "IDProcess=$($Process.Id)")) {
        $threads[[int] $thread.IDThread] = [long] $thread.ContextSwitchesPersec
    }
    $Process.Refresh()
    if ($Process.HasExited) { throw "Isolated listener exited with code $($Process.ExitCode)." }
    [pscustomobject]@{
        Tick = [Diagnostics.Stopwatch]::GetTimestamp()
        CpuMs = $Process.TotalProcessorTime.TotalMilliseconds
        PrivateMiB = $Process.PrivateMemorySize64 / 1MB
        WorkingMiB = $Process.WorkingSet64 / 1MB
        Threads = $threads
    }
}

try {
    $env:GAMEHELPER_DATA_DIR = $isolated
    $env:GAMEHELPER_TEST_OFFSCREEN = '1'
    $env:GAMEHELPER_CONSOLEHOST_DISABLE_SINGLE_INSTANCE = '1'
    $parentId = $PID
    if ($VerifyLifecycle) {
        # The listener uses this PID only as a liveness handle. No actual user host is stopped.
        $psExe = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell/v1.0/powershell.exe'
        $parentProbe = Start-Process -FilePath $psExe -ArgumentList '-NoProfile -Command "Start-Sleep -Seconds 3600"' -WindowStyle Hidden -PassThru
        $parentId = $parentProbe.Id
    }
    $broker = Start-Process -FilePath $desktop -ArgumentList "--config `"$config`" --controller-wake $parentId" -WindowStyle Hidden -PassThru
    $states = if ($Library -eq 'Both') { @('Closed', 'Open') } else { @($Library) }
    $rows = @(for ($round = 1; $round -le $Repeats; $round++) {
        foreach ($state in $states) {
            if ($state -eq 'Open' -and $null -eq $libraryWindow) {
                $libraryWindow = Start-Library
                Wait-Library $libraryWindow
            } elseif ($state -eq 'Closed' -and $null -ne $libraryWindow) {
                Stop-ProbeProcess $libraryWindow
                $libraryWindow = $null
            }
            Start-Sleep -Seconds 3
            $start = Read-Broker $broker
            Start-Sleep -Seconds $Seconds
            $end = Read-Broker $broker
            if ($state -eq 'Closed' -and (Test-LibraryPresent)) {
                throw 'An unexpected library opened in the idle capture. Do not press the wake chord while sampling.'
            }
            $elapsed = ($end.Tick - $start.Tick) / [Diagnostics.Stopwatch]::Frequency
            $switches = 0L
            foreach ($tid in $start.Threads.Keys) {
                if ($end.Threads.ContainsKey($tid) -and $end.Threads[$tid] -ge $start.Threads[$tid]) {
                    $switches += $end.Threads[$tid] - $start.Threads[$tid]
                }
            }
            $switchRate = if ($start.Threads.Count -and $end.Threads.Count) { [math]::Round($switches / $elapsed, 2) }
            [pscustomobject]@{
                Library = $state
                ControllerSetup = $ControllerSetup
                Round = $round
                Seconds = [math]::Round($elapsed, 2)
                CpuMsPerMinute = [math]::Round(($end.CpuMs - $start.CpuMs) * 60 / $elapsed, 1)
                ContextSwitchesPerSecond = $switchRate
                PrivateMiB = [math]::Round($end.PrivateMiB, 1)
                WorkingMiB = [math]::Round($end.WorkingMiB, 1)
            }
        }
    })
    if ($VerifyLifecycle) {
        Stop-ProbeProcess $parentProbe
        $parentProbe = $null
        if (-not $broker.WaitForExit(5000) -or $broker.ExitCode -ne 0) {
            throw 'The isolated listener did not exit successfully after its parent exited.'
        }
        Write-Host 'Isolated listener exited after its parent exited.'
    }
    if ($OutputCsv) { $rows | Export-Csv -LiteralPath $OutputCsv -NoTypeInformation -Encoding UTF8 }
    $rows
} finally {
    try {
        foreach ($probe in @($broker, $libraryWindow, $parentProbe)) { Stop-ProbeProcess $probe }
        Stop-UnexpectedProbeChildren
        # Only our unique directory directly beneath the OS temp directory can be removed.
        $resolved = (Resolve-Path -LiteralPath $isolated).Path
        if ((Split-Path -Parent $resolved) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
            (Split-Path -Leaf $resolved) -match '^GameHelper\.WakeMeasure\.[a-f0-9]{32}$' -and
            -not ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    } finally {
        $env:GAMEHELPER_DATA_DIR = $formerData
        $env:GAMEHELPER_TEST_OFFSCREEN = $formerOffscreen
        $env:GAMEHELPER_CONSOLEHOST_DISABLE_SINGLE_INSTANCE = $previousSingleInstance
    }
}
