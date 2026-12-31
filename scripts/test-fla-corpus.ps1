#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$AppDirectory = (Join-Path $PSScriptRoot '..\native\bin\Release\net8.0-windows'),
    [string]$ProbePath = (Join-Path $PSScriptRoot 'fla\CorpusProbe\bin\Release\net8.0-windows\CorpusProbe.dll'),
    [ValidateRange(1,3600)][int]$TimeoutSeconds = 240,
    [ValidateRange(0,3600)][int]$LockTimeoutSeconds = 0,
    [switch]$TraceFirstPan,
    [switch]$HashSoftwareBase,
    [switch]$Plan
)

# Separate processes keep the first frame cold and isolate legacy converters.
# GPU timings and validation share the repository mutex, including scheduled runs.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = (Resolve-Path -LiteralPath $Source).Path
$files = @(if (Test-Path -LiteralPath $source -PathType Container) {
    Get-ChildItem -LiteralPath $source -File -Force -Filter '*.fla' -Recurse | Sort-Object FullName
} else { Get-Item -LiteralPath $source })
if (!$files.Count -or $files.Where({ $_.Extension -ne '.fla' }).Count) { throw 'Expected FLA documents.' }
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ($Plan) {
    [pscustomobject]@{Source=$source; Files=$files.Count; Destination=$output; Workers=1; Timeout=$TimeoutSeconds}
    return
}

$app = (Resolve-Path -LiteralPath $AppDirectory).Path
$probe = (Resolve-Path -LiteralPath $ProbePath).Path
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
$engine = Join-Path $app 'VectorAnimationEngine.dll'
$lock = Join-Path $root '.agents\skills\vector2d-validate-change\scripts\enter-validation-lock.ps1'

function Measure-OperationTimes($samples, $operation, [int]$round = 0) {
    $values = @($samples | Where-Object { $_.operation -eq $operation -and (!$round -or $_.round -eq $round) } |
        ForEach-Object { $_.totalMs } | Sort-Object)
    if (!$values.Count) { return }
    [pscustomobject]@{
        Mean = [math]::Round(($values | Measure-Object -Average).Average, 4)
        P95 = [math]::Round($values[[math]::Ceiling($values.Count * 0.95)-1], 4)
        Max = [math]::Round($values[-1], 4)
    }
}

$mutex = & $lock -RepositoryRoot $root -LockTimeoutSeconds $LockTimeoutSeconds
try {
    if (Test-Path -LiteralPath $output) { throw 'Use a new directory to preserve previous measurements.' }
    [IO.Directory]::CreateDirectory($output) | Out-Null
    $files | Select-Object FullName, Length, LastWriteTimeUtc | Export-Csv -LiteralPath "$output/inventory.csv" -NoTypeInformation
    $build = Get-FileHash -LiteralPath (@($engine, $probe) + @(Get-ChildItem -LiteralPath $app -Filter 'Vector2D.*.dll' -File).FullName)
    $build | ConvertTo-Json | Set-Content -LiteralPath "$output/build.json"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $started = [DateTimeOffset]::Now
    $failed = 0
    $index = 0
    foreach ($file in $files) {
        $id = '{0:D4}' -f (++$index)
        $result = "$output/$id.json"
        $data = $null
        $failure = $null
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $process = [Diagnostics.Process]::new()
        $scratch = Join-Path $output ('.probe-' + [guid]::NewGuid().ToString('N'))
        $scratchCreated = $false
        try {
            $info = $process.StartInfo
            $info.FileName = $dotnet
            $info.UseShellExecute = $false
            $info.CreateNoWindow = $true
            $info.WorkingDirectory = $app
            $info.RedirectStandardError = $true
            $info.RedirectStandardOutput = $true
            $info.Environment['V2D_FLA_TRACE'] = if ($TraceFirstPan) { '1' } else { '0' }
            $info.Environment['V2D_FLA_HASH_BASE'] = if ($HashSoftwareBase) { '1' } else { '0' }
            # The probe normally removes its own temporary images on exit.
            # Keep its temp root private so a timeout can also be cleaned up.
            New-Item -Path $scratch -ItemType Directory | Out-Null
            $scratchCreated = $true
            $info.Environment['TEMP'] = $scratch
            $info.Environment['TMP'] = $scratch
            foreach ($value in $probe, $app, $file.FullName, $result) { $info.ArgumentList.Add($value) }
            if (!$process.Start()) { throw 'Could not start the FLA probe.' }
            $stderr = $process.StandardError.ReadToEndAsync()
            $stdout = $process.StandardOutput.ReadToEndAsync()
            if (!$process.WaitForExit($TimeoutSeconds * 1000)) {
                $failure = "Timeout after $TimeoutSeconds s"
                $process.Kill($true)
                $process.WaitForExit()
            }
            $log = $stderr.GetAwaiter().GetResult() + $stdout.GetAwaiter().GetResult()
            if ($log) { Set-Content -LiteralPath "$output/$id.log" -Value $log }
            if (Test-Path -LiteralPath $result) { $data = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json -AsHashtable }
            if (!$failure -and (!$data.ok -or $process.ExitCode -ne 0)) {
                $failure = if ($data.error) { ($data.error -split '\r?\n')[0] } else { "Probe exit $($process.ExitCode)" }
            }
        } catch { $failure = $_.Exception.Message }
        finally {
            $process.Dispose()
            if ($scratchCreated) {
                try {
                    $dir = Get-Item -LiteralPath $scratch -Force
                    if ($dir.Parent.FullName -ne [IO.Path]::GetFullPath($output) -or $dir.FullName -ne $scratch -or
                        $dir.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
                        throw "Unexpected scratch location $scratch"
                    }
                    Remove-Item -LiteralPath $dir.FullName -Recurse -Force
                } catch { $failure = "$failure Cleanup failed: $($_.Exception.Message)" }
            }
        }
        if ($failure) { $failed++ }
        $cold = Measure-OperationTimes $data.samples 'seek' 1
        $repeat = Measure-OperationTimes $data.samples 'seek' 2
        $pan = Measure-OperationTimes $data.samples 'pan'
        $zoom = Measure-OperationTimes $data.samples 'zoom'
        $row = [pscustomobject]@{
            Id=$id; Path=$file.FullName; Status=if ($failure) {'failed'} else {'ok'}
            Stage=$data.stage; Error=$failure; ElapsedMs=$timer.ElapsedMilliseconds
            ImportMs=$data.importMs; OpenMs=$data.openMs; PeakBytes=$data.peakBytes; Diagnostics=$data.diagnostics
            Frames=$data.frames; Symbols=$data.symbols; Instances=$data.instances; Images=$data.images
            InitialDrawn=$data.initial.drawn; InitialGpu=$data.initial.gpu; InitialPath=$data.initial.path
            SeekColdMean=$cold.Mean; SeekColdMax=$cold.Max; SeekRepeatMean=$repeat.Mean; SeekRepeatP95=$repeat.P95
            PanMean=$pan.Mean; PanMax=$pan.Max; ZoomMean=$zoom.Mean; ZoomMax=$zoom.Max
            SeekColdFirst=($data.samples | Where-Object operation -eq 'seek' | Select-Object -First 1).totalMs
            SeekRepeatMax=$repeat.Max; Projected=$data.initial.projected; FilteredLayers=$data.filteredLayers
            VerifiedRestores=$data.verifiedRestores
        }
        $row | Export-Csv -LiteralPath "$output/results.csv" -NoTypeInformation -Append
        Write-Output "$id/$($files.Count) $($row.Status) $($row.ElapsedMs)ms $($file.Name)"
    }
    $changed = @($build | Where-Object { (Get-FileHash -LiteralPath $_.Path).Hash -ne $_.Hash })
    $rows = @(Import-Csv -LiteralPath "$output/results.csv")
    $slowest = foreach ($metric in 'ImportMs','OpenMs','SeekColdMean','SeekRepeatMean','PanMean','ZoomMean') {
        $rows | Where-Object { $_.Status -eq 'ok' -and $_.$metric } |
            Sort-Object { [double]$_.$metric } -Descending | Select-Object -First 15 |
            Select-Object Id, @{n='Operation';e={$metric}}, @{n='Ms';e={$_.$metric}}, InitialPath, Path
    }
    $slowest | Export-Csv -LiteralPath "$output/slowest.csv" -NoTypeInformation
    [pscustomobject]@{
        Total=$files.Count; Passed=$index-$failed; Failed=$failed; Completed=$index
        Start=$started; End=[DateTimeOffset]::Now; TraceFirstPan=[bool]$TraceFirstPan; HashSoftwareBase=[bool]$HashSoftwareBase
        Failures=@($rows | Where-Object Status -eq 'failed' | Select-Object Id, Path, Stage, Error)
        DurationMs=$clock.ElapsedMilliseconds; UnchangedBuild=($changed.Count -eq 0)
    } | ConvertTo-Json | Set-Content -LiteralPath "$output/summary.json"
    if ($changed.Count) { throw 'The benchmark binaries changed during the scan.' }
} finally {
    try { $mutex.ReleaseMutex() } finally { $mutex.Dispose() }
}
if ($failed) { exit 1 }
