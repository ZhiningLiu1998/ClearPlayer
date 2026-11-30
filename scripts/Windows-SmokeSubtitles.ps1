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
    if ($seconds -ge 59 -or (Find-VisibleAppControl 'PlayPauseButton').Current.Name -notmatch 'Pause') {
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

function Compare-SubtitlePixels {
    param([object] $Before, [object] $After)
    if ($Before.Width -ne $After.Width -or $Before.Height -ne $After.Height) {
        throw 'The video surface resized during the subtitle toggle check.'
    }
    if ($Before.Pixels.Count -eq 0) { throw 'A visible subtitle is required as the reference image.' }
    $matched = 0
    foreach ($pixel in $Before.Pixels) {
        $x = $pixel % $Before.Width
        $y = [int][Math]::Floor($pixel / $Before.Width)
        $found = $false
        # Permit a two-pixel rasterization shift when VLC redraws the same text.
        foreach ($dy in @(-2, 0, 2)) {
            foreach ($dx in @(-2, 0, 2)) {
                $targetX = $x + $dx
                $targetY = $y + $dy
                if ($targetX -ge 0 -and $targetX -lt $After.Width -and
                    $targetY -ge 0 -and $targetY -lt $After.Height -and
                    $After.Pixels.Contains($targetY * $After.Width + $targetX)) { $found = $true; break }
            }
            if ($found) { break }
        }
        if ($found) { $matched++ }
    }
    return $matched / [double]$Before.Pixels.Count
}
