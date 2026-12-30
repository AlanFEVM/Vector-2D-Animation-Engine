#Requires -Version 7.0
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
$file = (Resolve-Path -LiteralPath $Source).Path
$root = Split-Path $PSScriptRoot
$out = Join-Path $root ('artifacts/fla-interaction/' + [guid]::NewGuid())
$project = Join-Path $root 'native/VectorAnimationEngine.Native.csproj'
dotnet build $project -c Release --no-restore "-p:CustomAfterMicrosoftCommonTargets=$PSScriptRoot/fla/FlaInteraction.targets" -o $out
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Write-Host $out
$failed = $false
foreach ($mode in 'project','animation') {
    dotnet "$out/VectorAnimationEngine.dll" $file $mode "$out/$mode.csv" | Tee-Object "$out/$mode.log"
    if ($LASTEXITCODE) { $failed = $true }
}
if ($failed) { exit 1 }
