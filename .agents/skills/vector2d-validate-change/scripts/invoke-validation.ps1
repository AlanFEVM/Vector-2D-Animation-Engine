[CmdletBinding()]
param(
    [ValidateSet("Build", "Launcher", "Release", "Timeline", "Pressure", "Freehand", "Stress", "Render", "GpuOptics", "SelectionPerf", "RealisticInteraction", "Minecraft", "All")]
    [string[]]$Suite = @("Build"),

    [switch]$Restore,
    [switch]$NoBuild,
    [switch]$EnforcePerformanceBudget,
    [switch]$ContinueOnFailure,
    [switch]$Plan,

    [ValidateRange(1, 8)]
    [int]$Workers = [Math]::Max(1, [Math]::Min(4, [int][Math]::Floor([Environment]::ProcessorCount / 2))),

    [ValidateRange(0, 3600)]
    [int]$LockTimeoutSeconds = 0
)

$ErrorActionPreference = "Stop"

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\..\..\.."))
$nativeProject = "native\VectorAnimationEngine.Native.csproj"
$launcherProject = "launcher\VectorAnimationEngine.Launcher.csproj"
$releaseManagerProject = "release-manager\VectorAnimationEngine.ReleaseManager.csproj"
$singleExePublishScript = "scripts\publish-single-exe.ps1"
$nativeDll = "native\bin\Release\net8.0-windows\VectorAnimationEngine.dll"
$benchmarkArguments = [ordered]@{
    Timeline = "--bench-timeline"
    Pressure = "--bench-pressure"
    Freehand = "--bench-freehand"
    Stress = "--bench"
    Render = "--bench-render"
    GpuOptics = "--bench-gpu-optics"
    SelectionPerf = "--bench-selection-perf"
    RealisticInteraction = "--bench-realistic-interaction"
    Minecraft = "--bench-minecraft"
}

function Invoke-DotnetChecked {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    Write-Host ("dotnet " + ($Arguments -join " "))
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet command failed with exit code $LASTEXITCODE"
    }
}

$selected = if ($Suite -contains "All") {
    @("Build", "Launcher", "Release", "Timeline", "Pressure", "Freehand", "Stress", "Render", "GpuOptics", "Minecraft")
} else {
    @($Suite | Select-Object -Unique)
}

$benchmarkSuites = @($selected | Where-Object { $benchmarkArguments.Contains($_) })
$parallelSuites = @($benchmarkSuites | Where-Object { $Workers -gt 1 -and $_ -in "Timeline", "Freehand", "Pressure" })
$shouldBuildNative = ($selected -contains "Build") -or ($benchmarkSuites.Count -gt 0 -and -not $NoBuild)
$shouldBuildLauncher = $selected -contains "Launcher"
$shouldValidateRelease = $selected -contains "Release"
$builds = @(
    if ($shouldBuildNative) { "Native" }
    if ($shouldBuildLauncher) { "Launcher" }
    if ($shouldValidateRelease) { "ReleaseManager"; "SingleExeRelease" }
)
$results = [ordered]@{}
$stepNames = @(
    if ($shouldBuildNative) { "NativeBuild" }
    if ($shouldBuildLauncher) { "Launcher" }
    if ($shouldValidateRelease) { "Release" }
    $benchmarkSuites
)
foreach ($name in $stepNames) {
    $results[$name] = [pscustomobject]@{
        Name = $name
        Status = if ($Plan) { "Planned" } else { "NotRun" }
        Workers = if ($parallelSuites -contains $name) { $Workers } else { 1 }
        Batches = [Collections.Generic.List[object]]::new()
        DurationMilliseconds = 0
        ExitCode = $null
        FailedBudgets = @()
        Failure = $null
    }
}
$runError = $null

function Invoke-ValidationStep {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][scriptblock]$Action,
        [switch]$Required
    )

    $result = $results[$Name]
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        & $Action | ForEach-Object { Write-Host $_ }
        $result.Status = if ($result.FailedBudgets.Count -gt 0) { "PassedWithWarnings" } else { "Passed" }
    } catch {
        $result.Status = "Failed"
        $result.Failure = $_.Exception.Message
        if ($Required -or -not $ContinueOnFailure) { throw }
        Write-Warning "$Name failed: $($result.Failure)"
    } finally {
        $watch.Stop()
        $result.DurationMilliseconds = [Math]::Round($watch.Elapsed.TotalMilliseconds, 2)
    }
}

function New-ValidationSummary {
    param([Parameter(Mandatory = $true)][string]$Mode)

    [pscustomobject]@{
        Mode = $Mode
        Workers = $Workers
        ParallelCaseSuites = $parallelSuites
        DurationMilliseconds = if ($Plan) { 0 } else { [Math]::Round($runTimer.Elapsed.TotalMilliseconds, 2) }
        Suites = @($selected)
        Builds = @($builds)
        Benchmarks = @($benchmarkSuites)
        NativeBuild = $shouldBuildNative
        LauncherBuild = $shouldBuildLauncher
        ReleaseBuild = $shouldValidateRelease
        Restore = [bool]$Restore
        PerformanceBudgetEnforced = [bool]$EnforcePerformanceBudget
        AlwaysEnforcedPerformanceSuites = @($benchmarkSuites | Where-Object { $_ -eq "Minecraft" })
        ContinueOnFailure = [bool]$ContinueOnFailure
        BenchmarkArguments = $benchmarkArguments
        Status = if ($Mode -eq "Plan") { "Planned" }
            elseif ($runError -or @($results.Values | Where-Object Status -eq "Failed").Count -gt 0) { "Failed" }
            elseif (@($results.Values | Where-Object Status -eq "PassedWithWarnings").Count -gt 0) { "PassedWithWarnings" }
            else { "Passed" }
        Results = @($results.Values)
        Error = if ($runError) { $runError.Exception.Message } else { $null }
    }
}

if ($Plan) {
    New-ValidationSummary -Mode "Plan" | ConvertTo-Json -Depth 6 -Compress
    return
}

$runTimer = [Diagnostics.Stopwatch]::StartNew()
$validationMutex = $null
try {
    $validationMutex = & (Join-Path $PSScriptRoot "enter-validation-lock.ps1") -RepositoryRoot $repoRoot -LockTimeoutSeconds $LockTimeoutSeconds

    $locationPushed = $false
    try {
        Push-Location $repoRoot
        $locationPushed = $true

        if ($shouldBuildNative) {
            Invoke-ValidationStep -Name "NativeBuild" -Required -Action {
                if ($Restore) { Invoke-DotnetChecked @("restore", $nativeProject) }
                Invoke-DotnetChecked @("build", $nativeProject, "-c", "Release", "--no-restore")
            }
        }

        if ($shouldBuildLauncher) {
            Invoke-ValidationStep -Name "Launcher" -Action {
                if ($Restore) { Invoke-DotnetChecked @("restore", $launcherProject) }
                Invoke-DotnetChecked @("build", $launcherProject, "-c", "Release", "--no-restore")
                Invoke-DotnetChecked @(
                    "run", "--project", $launcherProject,
                    "-c", "Release", "--no-build", "--",
                    "--validate-development-launcher")
            }
        }

        if ($shouldValidateRelease) {
            Invoke-ValidationStep -Name "Release" -Action {
                if ($Restore) { Invoke-DotnetChecked @("restore", $releaseManagerProject) }
                Invoke-DotnetChecked @("build", $releaseManagerProject, "-c", "Release", "--no-restore")
                $validationReleaseDirectory = Join-Path $repoRoot (
                    "artifacts\validation\single-exe-" + [Guid]::NewGuid().ToString("N"))
                try {
                    & $singleExePublishScript -OutputDirectory $validationReleaseDirectory
                    $releaseFiles = @(Get-ChildItem -LiteralPath $validationReleaseDirectory -File)
                    if ($releaseFiles.Count -ne 1 -or $releaseFiles[0].Extension -ne ".exe") {
                        throw "Single-EXE release validation did not produce exactly one EXE."
                    }
                    $bootstrapValidation = Start-Process -FilePath $releaseFiles[0].FullName -ArgumentList "--validate-single-exe" -WindowStyle Hidden -Wait -PassThru
                    if ($bootstrapValidation.ExitCode -ne 0) {
                        throw "Single-EXE bootstrap validation failed with exit code $($bootstrapValidation.ExitCode)."
                    }
                } finally {
                    if (Test-Path -LiteralPath $validationReleaseDirectory) {
                        $validationRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot "artifacts\validation")) + [IO.Path]::DirectorySeparatorChar
                        if (-not [IO.Path]::GetFullPath($validationReleaseDirectory).StartsWith($validationRoot, [StringComparison]::OrdinalIgnoreCase)) {
                            throw "Refusing to remove validation output outside '$validationRoot'."
                        }
                        Remove-Item -LiteralPath $validationReleaseDirectory -Recurse -Force
                    }
                }
            }
        }

        foreach ($name in $benchmarkSuites) {
            Invoke-ValidationStep -Name $name -Action {
                if (-not (Test-Path -LiteralPath $nativeDll -PathType Leaf)) {
                    throw "Native Release DLL not found: $nativeDll"
                }
                if ($name -eq "GpuOptics" -and $env:VECTOR_BENCH_SCENE_PERFORMANCE -eq "1") {
                    throw "GpuOptics requires VECTOR_BENCH_SCENE_PERFORMANCE to be unset; that variable replaces optics checks with the manual scene performance probe."
                }
                $arguments = @($nativeDll, $benchmarkArguments[$name])
                if ($results[$name].Workers -gt 1) { $arguments += @("--workers", "$Workers") }
                Write-Host ("dotnet " + ($arguments -join " "))
                $output = [Collections.Generic.List[string]]::new()
                $failedBudgets = [Collections.Generic.List[string]]::new()
                & dotnet @arguments 2>&1 | ForEach-Object {
                    $line = $_.ToString()
                    Write-Host $line
                    if ($name -eq "Minecraft") { $output.Add($line) }
                    if ($line -match "_budget_met=false\s*$") { $failedBudgets.Add($line) }
                    if ($line -match "^regression_batch (.+)$") {
                        $results[$name].Batches.Add(($Matches[1] | ConvertFrom-Json))
                    }
                }
                $exitCode = $LASTEXITCODE
                $results[$name].ExitCode = $exitCode
                $results[$name].FailedBudgets = $failedBudgets.ToArray()
                if ($exitCode -ne 0) {
                    throw "$name validation failed with exit code $exitCode"
                }
                if ($name -eq "Minecraft") {
                    & (Join-Path $PSScriptRoot "assert-bitmap-regression.ps1") -Lines $output.ToArray()
                }

                if ($failedBudgets.Count -gt 0) {
                    if ($EnforcePerformanceBudget -or $name -eq "Minecraft") {
                        throw "$name validation exceeded a performance budget: $($failedBudgets -join ', ')"
                    }
                    Write-Warning "$name exceeded a performance budget (not enforced): $($failedBudgets -join ', ')"
                }
            }
        }
    } finally {
        if ($locationPushed) { Pop-Location }
    }
} catch {
    $runError = $_
} finally {
    if ($validationMutex) {
        try { $validationMutex.ReleaseMutex() } finally { $validationMutex.Dispose() }
    }
    $runTimer.Stop()
    New-ValidationSummary -Mode "Run" | ConvertTo-Json -Depth 6 -Compress
}

if ($runError) { throw $runError }
if (@($results.Values | Where-Object Status -eq "Failed").Count -gt 0) {
    throw "Validation failed; see Results for failed and unexecuted steps."
}
