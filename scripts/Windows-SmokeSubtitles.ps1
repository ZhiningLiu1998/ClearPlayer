function Capture-SubtitleFrame {
    param([string] $Name)
    $video = Find-VisibleAppControl 'VideoView'
    if ($null -eq $video) { throw 'The native video bounds are unavailable for subtitle capture.' }
    $videoBounds = $video.Current.BoundingRectangle
    $windowBounds = [ClearPlayerSmokeWindow+Rect]::new()
    if (-not [ClearPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $windowBounds)) {
        throw 'The application bounds are unavailable for subtitle capture.'
    }
    $position = (Find-VisibleAppControl 'TimeText').Current.Name
    if ($position -notmatch '^\d+:\d{2}(:\d{2})?$') { throw "Could not read playback time: $position" }
    $seconds = 0
    foreach ($part in $position.Split(':')) { $seconds = $seconds * 60 + [int]$part }
    if ($seconds -ge 59 -or (Find-VisibleAppControl 'PlayPauseButton').Current.Name -cne 'Pause') {
        throw 'Subtitle rendering must be checked while the same 0–59 second cue is still playing.'
    }
    Save-WindowImage $Name | Out-Null
    $image = [Drawing.Bitmap]::new((Join-Path $EvidenceDirectory "$Name.png"))
    $caption = $null
    try {
        # The plain fixture has no bright pixels. Only the lower video surface
        # is inspected, excluding the application transport, messages and menus.
        $region = [Drawing.Rectangle]::new(
            [int]($videoBounds.X - $windowBounds.Left + $videoBounds.Width * 0.05),
            [int]($videoBounds.Y - $windowBounds.Top + $videoBounds.Height * 0.5),
            [int]($videoBounds.Width * 0.9),
            [int]($videoBounds.Height * 0.5 - 2)
        )
        if ($region.Width -lt 100 -or $region.Height -lt 20 -or
            $region.Left -lt 0 -or $region.Top -lt 0 -or
            $region.Right -gt $image.Width -or $region.Bottom -gt $image.Height) {
            throw 'The subtitle capture region is outside the visible video.'
        }
        $caption = $image.Clone($region, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $caption.Save((Join-Path $EvidenceDirectory "$Name-caption.png"), [Drawing.Imaging.ImageFormat]::Png)
        $pixels = [Collections.Generic.HashSet[int]]::new()
        for ($y = 0; $y -lt $caption.Height; $y += 2) {
            for ($x = 0; $x -lt $caption.Width; $x += 2) {
                $color = $caption.GetPixel($x, $y)
                if ($color.R -ge 220 -and $color.G -ge 220 -and $color.B -ge 220) {
                    $pixels.Add($y * $caption.Width + $x) | Out-Null
                }
            }
        }
        [ordered]@{
            capturedUtc = [DateTimeOffset]::UtcNow.ToString('o')
            playbackTime = $position
            brightSamples = $pixels.Count
            region = @{ x = $region.X; y = $region.Y; width = $region.Width; height = $region.Height }
        } | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/$Name-caption.json"
        return [pscustomobject]@{
            Width = $caption.Width
            Height = $caption.Height
            Pixels = $pixels
            PlaybackTime = $position
        }
    } finally {
        if ($null -ne $caption) { $caption.Dispose() }
        $image.Dispose()
    }
}

function Measure-SubtitlePixels {
    param([object] $Frame)
    $left = $Frame.Width
    $top = $Frame.Height
    $right = $bottom = 0
    $expanded = [Collections.Generic.HashSet[int]]::new()
    foreach ($pixel in $Frame.Pixels) {
        $x = $pixel % $Frame.Width
        $y = [int][Math]::Floor($pixel / $Frame.Width)
        $left = [Math]::Min($left, $x)
        $right = [Math]::Max($right, $x)
        $top = [Math]::Min($top, $y)
        $bottom = [Math]::Max($bottom, $y)
        foreach ($dy in -2, 0, 2) {
            foreach ($dx in -2, 0, 2) {
                $targetX = $x + $dx
                $targetY = $y + $dy
                if ($targetX -ge 0 -and $targetX -lt $Frame.Width -and
                    $targetY -ge 0 -and $targetY -lt $Frame.Height) {
                    $expanded.Add($targetY * $Frame.Width + $targetX) | Out-Null
                }
            }
        }
    }
    return [pscustomobject]@{
        Bounds = [ordered]@{
            left = $left; top = $top; right = $right; bottom = $bottom
            width = $right - $left + 1; height = $bottom - $top + 1
        }
        Expanded = $expanded
    }
}

function Get-SubtitleCoverage {
    param([object] $Source, [Collections.Generic.HashSet[int]] $TargetPixels, [int] $Dx, [int] $Dy)
    $matched = 0
    foreach ($pixel in $Source.Pixels) {
        $x = $pixel % $Source.Width + $Dx
        $y = [int][Math]::Floor($pixel / $Source.Width) + $Dy
        if ($x -ge 0 -and $x -lt $Source.Width -and $y -ge 0 -and $y -lt $Source.Height -and
            $TargetPixels.Contains($y * $Source.Width + $x)) { $matched++ }
    }
    return $matched / [double]$Source.Pixels.Count
}

function Compare-SubtitlePixels {
    param([object] $Before, [object] $After)
    if ($Before.Width -ne $After.Width -or $Before.Height -ne $After.Height) {
        throw 'The video surface resized during the subtitle toggle check.'
    }
    if ($Before.Pixels.Count -eq 0) { throw 'A visible subtitle is required as the reference image.' }
    $limits = [ordered]@{
        horizontalShift = 12; verticalShift = 4; sizeDifference = 4; rasterTolerance = 2
        minimumCoverage = 0.9; minimumPixelRatio = 0.7; maximumPixelRatio = 1.3
    }
    $comparison = [ordered]@{
        capturedUtc = [DateTimeOffset]::UtcNow.ToString('o')
        passed = $false
        reason = 'missing-subtitle'
        coverage = 0.0
        referenceCoverage = 0.0
        restoredCoverage = 0.0
        pixelRatio = $After.Pixels.Count / [double]$Before.Pixels.Count
        offsetX = $null
        offsetY = $null
        referenceBounds = $null
        restoredBounds = $null
        limits = $limits
    }
    if ($After.Pixels.Count -eq 0) { return $comparison }
    $reference = Measure-SubtitlePixels $Before
    $restored = Measure-SubtitlePixels $After
    $a = $comparison.referenceBounds = $reference.Bounds
    $b = $comparison.restoredBounds = $restored.Bounds
    if ([Math]::Abs($a.width - $b.width) -gt $limits.sizeDifference -or
        [Math]::Abs($a.height - $b.height) -gt $limits.sizeDifference) {
        $comparison.reason = 'subtitle-size-changed'
        return $comparison
    }
    $centerX = ($b.left + $b.right - $a.left - $a.right) / 2.0
    $centerY = ($b.top + $b.bottom - $a.top - $a.bottom) / 2.0
    if ([Math]::Abs($centerX) -gt $limits.horizontalShift -or [Math]::Abs($centerY) -gt $limits.verticalShift) {
        $comparison.reason = 'subtitle-position-changed'
        return $comparison
    }
    if ($comparison.pixelRatio -lt $limits.minimumPixelRatio -or $comparison.pixelRatio -gt $limits.maximumPixelRatio) {
        $comparison.reason = 'subtitle-pixel-count-changed'
        return $comparison
    }
    $bestDistance = [double]::PositiveInfinity
    # Align one whole text image near its measured center; do not scale it or
    # move individual glyphs. Keep the original two-pixel rasterization tolerance.
    for ($dx = -$limits.horizontalShift; $dx -le $limits.horizontalShift; $dx += 2) {
        if ([Math]::Abs($dx - $centerX) -gt 2) { continue }
        for ($dy = -$limits.verticalShift; $dy -le $limits.verticalShift; $dy += 2) {
            if ([Math]::Abs($dy - $centerY) -gt 2) { continue }
            $forward = Get-SubtitleCoverage $Before $restored.Expanded $dx $dy
            $reverse = Get-SubtitleCoverage $After $reference.Expanded (-$dx) (-$dy)
            $coverage = [Math]::Min($forward, $reverse)
            $distance = [Math]::Abs($dx - $centerX) + [Math]::Abs($dy - $centerY)
            if ($coverage -gt $comparison.coverage -or
                ($coverage -eq $comparison.coverage -and $distance -lt $bestDistance)) {
                $comparison.coverage = $coverage
                $comparison.referenceCoverage = $forward
                $comparison.restoredCoverage = $reverse
                $comparison.offsetX = $dx
                $comparison.offsetY = $dy
                $bestDistance = $distance
            }
        }
    }
    $comparison.passed = $comparison.coverage -ge $limits.minimumCoverage
    $comparison.reason = if ($comparison.passed) { 'matched' } else { 'subtitle-shape-changed' }
    return $comparison
}
