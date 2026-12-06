#requires -Version 5.1
param(
    [Parameter(Mandatory = $true)][string] $OutputDirectory,
    [string] $Reference = '3818a21',
    [ValidateSet('Both', 'Etw', 'Sqlite')][string] $Probe = 'Both',
    [ValidateRange(1, 50)][int] $EtwRounds = 10,
    [ValidateRange(1, 100)][int] $ColdSamples = 20,
    [ValidateRange(1, 300)][int] $SteadySamples = 60
)

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Output directory must not exist: $output" }
New-Item -ItemType Directory -Path $output | Out-Null
$sha = (& git -C $repo rev-parse --verify "$Reference^{commit}")
if ($LASTEXITCODE -ne 0) { throw "Could not resolve probe reference $Reference." }
$sha | Set-Content -LiteralPath (Join-Path $output 'reference.txt') -Encoding ASCII
$zip = Join-Path $output 'source.zip'
$src = Join-Path $output 'source'
& git -C $repo archive --format=zip --output=$zip $sha
if ($LASTEXITCODE -ne 0) { throw "git archive failed ($LASTEXITCODE)." }
Expand-Archive -LiteralPath $zip -DestinationPath $src
$projectDir = Join-Path $src 'scripts/performance/RuntimeBaselines'
New-Item -ItemType Directory -Path $projectDir -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'performance/RuntimeBaselines') -File |
    Copy-Item -Destination $projectDir -Force

function Replace-Once([string] $Path, [string] $Needle, [string] $Replacement) {
    $body = [IO.File]::ReadAllText($Path).Replace("`r`n", "`n")
    $first = $body.IndexOf($Needle, [StringComparison]::Ordinal)
    if ($first -lt 0 -or $body.IndexOf($Needle, $first + $Needle.Length, [StringComparison]::Ordinal) -ge 0) {
        throw "Could not identify one measurement boundary in $Path. Update the hook for the chosen reference."
    }
    [IO.File]::WriteAllText($Path, $body.Substring(0, $first) + $Replacement.Replace("`r`n", "`n") + $body.Substring($first + $Needle.Length))
}

# Hooks exist only in this disposable archive. Record timestamps without logging or I/O on the hot path.
if ($Probe -ne 'Etw') {
    $app = Join-Path $src 'GameHelper.Desktop/App.xaml.cs'
    Replace-Once $app '        base.OnStartup(e);' @'
        if (Environment.GetEnvironmentVariable("GAMEHELPER_BASELINE_NO_STARTUP") == "1") return;
        base.OnStartup(e);
'@
    $store = Join-Path $src 'GameHelper.Infrastructure/Storage/Sqlite/SqliteControllerSupportStore.cs'
    $storeStart = '    public bool? Manual(string config, string key)'
    Replace-Once $store $storeStart @'
    internal static Action<long, long, bool?>? RuntimeBaselineManualTiming;
    public bool? Manual(string config, string key)
    {
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        var supported = ManualBody(config, key);
        RuntimeBaselineManualTiming?.Invoke(begin, System.Diagnostics.Stopwatch.GetTimestamp(), supported);
        return supported;
    }
    private bool? ManualBody(string config, string key)
'@
    $pipe = Join-Path $src 'GameHelper.Infrastructure/Ipc/GameLibraryPipe.cs'
    $send = '        await WriteAsync(pipe, request, timeout.Token).ConfigureAwait(false);'
    Replace-Once $pipe '    private const int MaxMessageBytes' @'
    internal static Action<long>? RuntimeBaselineLaunchSending;
    private const int MaxMessageBytes
'@
    Replace-Once $pipe $send @'
        if (request.Operation == GameLibraryOperation.Launch)
            RuntimeBaselineLaunchSending?.Invoke(System.Diagnostics.Stopwatch.GetTimestamp());
        await WriteAsync(pipe, request, timeout.Token).ConfigureAwait(false);
'@
}

$publish = Join-Path $output 'publish'
$buildLog = Join-Path $output 'build.log'
& dotnet publish (Join-Path $projectDir 'RuntimeBaselines.csproj') -c Release -r win-x64 --self-contained true -o $publish -p:RunAnalyzers=false --nologo > $buildLog
if ($LASTEXITCODE -ne 0) { throw "Probe build failed. See $buildLog." }
$exe = Join-Path $publish 'GameHelper.Tests.exe'
$sandbox = Join-Path $output 'data'
$raw = Join-Path $output 'raw'
New-Item -ItemType Directory -Path $sandbox, $raw | Out-Null

function Invoke-Probe([string] $Mode, [int] $Count, [string] $Name = $Mode) {
    $result = Join-Path $raw "$Name.json"
    & $exe $Mode $sandbox $Count $result
    if ($LASTEXITCODE -ne 0) { throw "Probe $Mode failed. See $result.error." }
    if ($Mode -ne 'seed') {
        # Windows PowerShell 5.1 can emit a JSON array as one pipeline item.
        foreach ($record in (Get-Content -LiteralPath $result -Raw | ConvertFrom-Json)) { $record }
    }
}

if ($Probe -ne 'Sqlite') {
    Invoke-Probe 'etw' $EtwRounds | Export-Csv -LiteralPath (Join-Path $output 'etw.csv') -NoTypeInformation
}
if ($Probe -ne 'Etw') {
    Invoke-Probe 'seed' 0
    $rows = @(
        for ($i = 0; $i -lt $ColdSamples; ++$i) { Invoke-Probe 'cold' 1 "cold-$i" }
        Invoke-Probe 'warm' $SteadySamples
        Invoke-Probe 'writer' $SteadySamples
    )
    $rows | Export-Csv -LiteralPath (Join-Path $output 'sqlite.csv') -NoTypeInformation
}
Write-Output "Runtime baselines completed for $sha. CSV and raw records: $output"
