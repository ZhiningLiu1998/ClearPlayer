#Requires -Version 7.0
[CmdletBinding()]
param([string] $EvidenceDirectory = (Join-Path $PSScriptRoot '../artifacts/validation/subtitle-comparison'))
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
New-Item -ItemType Directory -Force $EvidenceDirectory | Out-Null
. (Join-Path $PSScriptRoot 'Windows-SmokeSubtitles.ps1')
$fixture = Get-Content (Join-Path $PSScriptRoot '../tests/ClearPlayer.App.Tests/Fixtures/subtitle-pixels.json') -Raw |
    ConvertFrom-Json

function New-TestFrame {
    param([int[]] $Pixels, [int] $Width = $fixture.width)
    $mask = [Collections.Generic.HashSet[int]]::new()
    foreach ($pixel in $Pixels) { $mask.Add($pixel) | Out-Null }
    return [pscustomobject]@{ Width = $Width; Height = [int]$fixture.height; Pixels = $mask }
}

$report = [ordered]@{
    sourceRun = $fixture.sourceRun
    scope = 'Recorded caption samples and synthetic negative controls; no Windows input is simulated.'
    cases = [Collections.Generic.List[object]]::new()
    passed = $false
    error = $null
}
function Check-Comparison {
    param([string] $Name, [object] $Before, [object] $After, [bool] $Expected)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $comparison = Compare-SubtitlePixels $Before $After
    $report.cases.Add([ordered]@{
        name = $Name; expectedAccepted = $Expected; actualAccepted = $comparison.passed
        elapsedMilliseconds = $timer.ElapsedMilliseconds; comparison = $comparison
    })
    if ($comparison.passed -ne $Expected) { throw "Unexpected subtitle comparison result: $Name" }
}

try {
    $reference = New-TestFrame $fixture.visible
    $restored = New-TestFrame $fixture.restored
    Check-Comparison 'identical' $reference $reference $true
    Check-Comparison 'recorded-restoration' $reference $restored $true
    Check-Comparison 'recorded-reverse-comparison' $restored $reference $true
    Check-Comparison 'maximum-allowed-shift' $reference (
        New-TestFrame @($fixture.visible | ForEach-Object { $_ + 12 + 4 * $fixture.width })
    ) $true
    Check-Comparison 'missing-subtitle' $reference (New-TestFrame @()) $false
    Check-Comparison 'wrong-text-with-same-bounds' $reference (New-TestFrame $fixture.wrongTextPixels) $false
    Check-Comparison 'missing-middle-word' $reference (
        New-TestFrame @($fixture.visible | Where-Object { $_ % $fixture.width -lt 380 -or $_ % $fixture.width -gt 482 })
    ) $false
    Check-Comparison 'mirrored-text' $reference (
        New-TestFrame @($fixture.visible | ForEach-Object {
            $x = $_ % $fixture.width
            $_ - $x + 196 + 732 - $x
        })
    ) $false
    Check-Comparison 'horizontal-shift-too-large' $reference (
        New-TestFrame @($fixture.visible | ForEach-Object { $_ + 14 })
    ) $false
    Check-Comparison 'vertical-shift-too-large' $reference (
        New-TestFrame @($fixture.visible | ForEach-Object { $_ + 6 * $fixture.width })
    ) $false
    Check-Comparison 'changed-text-size' $reference (
        New-TestFrame @($fixture.visible | ForEach-Object {
            $x = $_ % $fixture.width
            $_ - $x + 196 + 2 * [int][Math]::Round(($x - 196) * 1.1 / 2)
        })
    ) $false
    $rejectedResize = $false
    try { Compare-SubtitlePixels $reference (New-TestFrame $fixture.visible -Width ($fixture.width + 2)) | Out-Null }
    catch {
        if ($_ -notlike '*video surface resized*') { throw }
        $rejectedResize = $true
    }
    if (-not $rejectedResize) { throw 'A resized video surface was accepted.' }
    $report.cases.Add(@{ name = 'changed-video-size'; rejected = $true })
    $report.passed = $true
} catch {
    $report.error = $_.ToString()
    throw
} finally {
    $report | ConvertTo-Json -Depth 7 | Tee-Object -FilePath "$EvidenceDirectory/subtitle-comparison-tests.json" | Out-Host
}
