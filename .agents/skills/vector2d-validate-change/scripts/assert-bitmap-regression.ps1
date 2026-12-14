[CmdletBinding()]
param([Parameter(Mandatory)][AllowEmptyCollection()][AllowEmptyString()][string[]]$Lines)

$ErrorActionPreference = 'Stop'

# A missing case produces no failed budget marker. Keep the acceptance limits independent
# of the product benchmark, including when a stale DLL is supplied through -NoBuild.
function Get-Evidence {
    param([string]$Prefix, [string]$Pattern)
    $rows = @($Lines | Where-Object { $_.StartsWith($Prefix, [StringComparison]::Ordinal) })
    if ($rows.Count -ne 1 -or $rows[0].Substring($Prefix.Length) -cnotmatch "^$Pattern`$") {
        throw "Missing, duplicate or invalid bitmap evidence: $Prefix"
    }
    return $Matches
}

function Assert-InteractiveBudget {
    param([string]$Case, [int]$MinimumSamples)
    $timing = Get-Evidence "minecraft_perf case=$Case " ('samples=(?<samples>\d+) first_ms=(?<first>[\d.]+) avg_ms=(?<average>[\d.]+) ' +
        'p95_ms=(?<p95>[\d.]+)/(?<p95Limit>[\d.]+) max_ms=(?<peak>[\d.]+)/(?<peakLimit>[\d.]+)')
    if ([int]$timing.samples -lt $MinimumSamples -or [double]$timing.p95Limit -gt 33.333 -or [double]$timing.peakLimit -gt 100 -or
        [double]$timing.p95 -gt [double]$timing.p95Limit -or [double]$timing.peak -gt [double]$timing.peakLimit -or
        [double]$timing.first -gt [double]$timing.peak -or [double]$timing.average -gt [double]$timing.peak -or
        [double]$timing.p95 -gt [double]$timing.peak -or [double]$timing.average -le 0) {
        throw "Invalid samples or exceeded bitmap budget: $Case"
    }
    $null = Get-Evidence "minecraft_${Case}_budget_met=" 'true'
    return [int]$timing.samples
}

foreach ($operation in 'wheel', 'pan') {
    $case = "large_camera_$operation"
    $minimum = if ($operation -eq 'pan') { 24 } else { 8 }
    $samples = Assert-InteractiveBudget $case $minimum
    $nav = Get-Evidence "minecraft_navigation case=$case " ('viewport=(?<width>\d+)x(?<height>\d+) objects=(?<objects>\d+) reference=True ' +
        'min_drawn=(?<drawn>\d+) gpu=True tile_draws=(?<draws>\d+) tile_builds=0 tile_uploads=0')
    if ([int]$nav.width -lt 960 -or [int]$nav.height -lt 480 -or [int]$nav.objects -lt 30721 -or
        [int]$nav.drawn -ne [int]$nav.objects -or [int]$nav.draws -lt $samples) {
        throw "Incomplete camera rendering: $case"
    }
}

$samples = Assert-InteractiveBudget 'large_edit' 24
$edit = Get-Evidence 'minecraft_composition case=large_edit ' ('viewport=960x540 objects=(?<objects>\d+) min_drawn=(?<drawn>\d+) ' +
    'gpu=True tile_draws=(?<draws>\d+) tile_builds=0 tile_uploads=0 reuses=(?<reuses>\d+)')
$saved = Get-Evidence 'minecraft_editability ' 'faces=(?<faces>\d+) keys=(?<keyCount>\d+) texture=true undo=true reorder=true reopen=true'
if ([int]$saved.faces -lt 30720 -or [int]$saved.keyCount -ne $samples -or [int]$edit.objects -lt ([int]$saved.faces + 4) -or
    [int]$edit.drawn -ne [int]$edit.objects -or [int]$edit.draws -lt $samples -or [int]$edit.reuses -lt $samples) {
    throw 'Incomplete editable terrain composition or cache reuse.'
}

$seams = Get-Evidence 'minecraft_stage_seams ' 'samples=(\d+) terrain_pixels=(\d+) white_pixels=0 gpu=True'
if ([int]$seams[1] -le 100000 -or [int]$seams[2] -lt [int]$seams[1] * 0.95) {
    throw 'Insufficient terrain pixel coverage.'
}
$null = Get-Evidence 'minecraft_export case=base ' 'format=PngSequence size=645x430 frames=8 seam_scan=True'
$null = Get-Evidence 'minecraft_export_seams fixture=base ' 'white_pixels=0 uncovered_pixels=0 first_uncovered='
