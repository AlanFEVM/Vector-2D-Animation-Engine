#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$AssemblyPath = (Join-Path $PSScriptRoot '..\native\bin\Release\net8.0-windows\VectorAnimationEngine.dll'),
    [switch]$Probe,
    [switch]$AnimationOnly,
    [ValidateRange(1, 8)][int]$Workers = [Math]::Clamp([int][Math]::Floor([Environment]::ProcessorCount / 2), 1, 2),
    [ValidateRange(0, 3600)][int]$LockTimeoutSeconds = 0
)

$ErrorActionPreference = 'Stop'
$Source = (Resolve-Path -LiteralPath $Source).Path
$AssemblyPath = (Resolve-Path -LiteralPath $AssemblyPath).Path
$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null

if ($Probe) {
    $bin = Split-Path -Parent $AssemblyPath
    [Runtime.Loader.AssemblyLoadContext]::Default.add_Resolving({
        param($context, $name)
        $candidate = Join-Path $bin ($name.Name + '.dll')
        if (Test-Path -LiteralPath $candidate) { return $context.LoadFromAssemblyPath($candidate) }
        return $null
    })
    $assembly = [Reflection.Assembly]::LoadFrom($AssemblyPath)
    $flags = [Reflection.BindingFlags]'Static,NonPublic'
    $importer = $assembly.GetType('VectorAnimationEngine.FlashDocumentImporter', $true)
    $result = $null
    $phase = 'import'
    try {
        if ($AnimationOnly) {
            $progress = [IProgress[object]].GetGenericTypeDefinition().MakeGenericType(
                $assembly.GetType('VectorAnimationEngine.FlashParseProgress', $true))
            $loadFlash = $importer.GetMethod('Load', $flags, $null, [type[]]@([string], [bool], $progress, [bool]), $null)
            $result = $loadFlash.Invoke($null, @([string]$Source, $true, $null, $true))
        } else {
            $loadFlash = $importer.GetMethod('Load', $flags, $null, [type[]]@([string], [bool]), $null)
            $result = $loadFlash.Invoke($null, @([string]$Source, $true))
        }
        $phase = 'save'
        $store = $assembly.GetType('VectorAnimationEngine.ProjectVaultStore', $true)
        $manifest = Join-Path $OutputDirectory 'Project\Imported.v2dProject'
        $saveProject = $store.GetMethod('Save', $flags, $null, [type[]]@($result.Project.GetType(), [string]), $null)
        $manifest = $saveProject.Invoke($null, @($result.Project, [string]$manifest))
        $phase = 'reopen'
        $loadProject = $store.GetMethod('Load', $flags, $null, [type[]]@([string]), $null)
        $reopened = $loadProject.Invoke($null, @([string]$manifest))
        $phase = 'compare'
        foreach ($collection in @('DrawingObjects', 'Scenes')) {
            $byId = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
            foreach ($item in $reopened.$collection) { $byId.Add($item.Id, $item) }
            foreach ($original in $result.Project.$collection) {
                $restored = $null
                if (!$byId.Remove($original.Id, [ref]$restored)) { throw "Save/Open changed $collection IDs." }
                if ($original.FrameCount -ne $restored.FrameCount) { throw "Save/Open changed frame count: $($original.Id)." }
                $originalGeometry = if ($collection -eq 'DrawingObjects') { $original.Scene } else { $original.DrawingScene }
                $restoredGeometry = if ($collection -eq 'DrawingObjects') { $restored.Scene } else { $restored.DrawingScene }
                if ($originalGeometry.ObjectCount -ne $restoredGeometry.ObjectCount) {
                    throw "Save/Open changed geometry count: $($original.Id)."
                }
                $originalKeys = $original.Timeline.CreateSnapshot() | ConvertTo-Json -Depth 60 -Compress
                $restoredKeys = $restored.Timeline.CreateSnapshot() | ConvertTo-Json -Depth 60 -Compress
                if ($originalKeys -cne $restoredKeys) { throw "Save/Open changed timeline: $($original.Id)." }
                $originalInstances = @($original.Instances | Sort-Object Id) | ConvertTo-Json -Depth 60 -Compress
                $restoredInstances = @($restored.Instances | Sort-Object Id) | ConvertTo-Json -Depth 60 -Compress
                if ($originalInstances -cne $restoredInstances) { throw "Save/Open changed instance data: $($original.Id)." }
            }
            if ($byId.Count -ne 0) { throw "Save/Open changed $collection IDs." }
        }
        [pscustomobject]@{ Path=$Source; Status='ok'; Phase=$phase; Frames=$result.FrameCount; Diagnostics=@($result.Diagnostics) } |
            ConvertTo-Json -Depth 8 -Compress
    } catch {
        $failure = $_.Exception
        while ($failure.InnerException) { $failure = $failure.InnerException }
        [pscustomobject]@{ Path=$Source; Status='failed'; Phase=$phase; Error=$failure.Message; Type=$failure.GetType().FullName } |
            ConvertTo-Json -Compress
    } finally {
        if ($result) { $null = $importer.GetMethod('DeleteTemporaryImages', $flags).Invoke($null, @(,$result.TemporaryFiles)) }
    }
    exit
}

$files = @(if (Test-Path -LiteralPath $Source -PathType Container) {
    Get-ChildItem -LiteralPath $Source -Recurse -File -Filter '*.fla' | Sort-Object FullName
} else { Get-Item -LiteralPath $Source })
if ($files.Count -eq 0) { throw 'No FLA files found.' }

$repoRoot = Split-Path -Parent $PSScriptRoot
$lockScript = Join-Path $repoRoot '.agents\skills\vector2d-validate-change\scripts\enter-validation-lock.ps1'
$validationMutex = & $lockScript -RepositoryRoot $repoRoot -LockTimeoutSeconds $LockTimeoutSeconds
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    if (Test-Path -LiteralPath (Join-Path $OutputDirectory 'inventory.csv')) { throw 'Use a new output directory for each run.' }
    $files | Select-Object FullName, Length | Export-Csv -LiteralPath (Join-Path $OutputDirectory 'inventory.csv') -NoTypeInformation
    $buildHash = (Get-FileHash -LiteralPath $AssemblyPath).Hash
    [pscustomobject]@{ Path=$AssemblyPath; Hash=$buildHash; AnimationOnly=[bool]$AnimationOnly } |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'build.json')

    $limit = [Math]::Min($Workers, $files.Count)
    $probeScript = $PSCommandPath
    $records = [object[]]::new($files.Count)
    $completed = $failed = 0
    # Each probe gets its own STA process. Only the coordinator writes results, in inventory order.
    0..($files.Count - 1) | ForEach-Object -Parallel {
        $ErrorActionPreference = 'Stop'
        $index = $_
        $path = ($using:files)[$index].FullName
        $caseDirectory = Join-Path $using:OutputDirectory ('case-{0:D4}' -f ($index + 1))
        $watch = [Diagnostics.Stopwatch]::StartNew()
        try {
            $modeArguments = @()
            if ($using:AnimationOnly) { $modeArguments += '-AnimationOnly' }
            $output = @(& pwsh -NoProfile -STA -File $using:probeScript -Source $path -OutputDirectory $caseDirectory -AssemblyPath $using:AssemblyPath -Probe @modeArguments)
            if ($LASTEXITCODE -ne 0) { throw "Probe exited with code $LASTEXITCODE." }
            $record = ($output -join [Environment]::NewLine) | ConvertFrom-Json
            if ($record -is [array] -or $record.Status -notin @('ok', 'failed') -or $record.Path -cne $path) {
                throw 'Probe returned no valid status for the requested file.'
            }
        } catch {
            $record = [pscustomobject]@{ Path=$path; Status='failed'; Phase='harness'; Error=$_.Exception.Message }
        }
        $record | Add-Member -NotePropertyName DurationMilliseconds -NotePropertyValue $watch.ElapsedMilliseconds
        [pscustomobject]@{ Index=$index; Directory=$caseDirectory; Result=$record }
    } -ThrottleLimit $limit | ForEach-Object {
        $index = $_.Index
        if ($null -ne $records[$index]) { throw "Duplicate probe result for case $index." }
        [IO.Directory]::CreateDirectory($_.Directory) | Out-Null
        $record = $_.Result
        $record | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $_.Directory 'result.json')
        $records[$index] = $record
        if ($record.Status -eq 'failed') { $failed++ }
        $completed++
        Write-Host "$completed/$($files.Count) $($record.Status): $($files[$index].Name) ($($record.DurationMilliseconds) ms)"
    }
    if ($completed -ne $files.Count) { throw "Only $completed of $($files.Count) probes returned results." }
    $records | Select-Object Path, Status, Phase, Error, DurationMilliseconds |
        Export-Csv -LiteralPath (Join-Path $OutputDirectory 'results.csv') -NoTypeInformation
    $unchangedBuild = (Get-FileHash -LiteralPath $AssemblyPath).Hash -eq $buildHash
    [pscustomobject]@{
        Total=$files.Count; Passed=($files.Count - $failed); Failed=$failed
        Workers=$limit; DurationMilliseconds=$timer.ElapsedMilliseconds
        AssemblyHash=$buildHash; UnchangedBuild=$unchangedBuild; AnimationOnly=[bool]$AnimationOnly
        Phases=@($records | Group-Object Status, Phase | Select-Object Name, Count)
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'summary.json')
    if (!$unchangedBuild) { throw 'The importer assembly changed during the scan; results do not describe one fixed build.' }
    Write-Host "Checked $($files.Count) files; $failed failed. Results: $OutputDirectory"
} finally {
    try { $validationMutex.ReleaseMutex() } finally { $validationMutex.Dispose() }
}
if ($failed -gt 0) { exit 1 }
