Set-StrictMode -Version Latest

function Initialize-WindowGeometryProbe {
    if (-not ('ClearWindowGeometryProbe' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'Window-GeometryProbe.cs')
    }
}

function Save-WindowGeometry {
    param([IntPtr] $WindowHandle, [string] $Path)
    Initialize-WindowGeometryProbe
    [ClearWindowGeometryProbe]::Read($WindowHandle) | ConvertTo-Json -Depth 6 |
        Set-Content -LiteralPath $Path -Encoding utf8
}

function Wait-WindowVisualState {
    param([IntPtr] $WindowHandle, [ValidateSet('Normal', 'Maximized', 'Minimized')][string] $Expected)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $geometry = [ClearWindowGeometryProbe]::Read($WindowHandle)
        $matched = switch ($Expected) {
            'Normal' { -not $geometry.Maximized -and -not $geometry.Minimized }
            'Maximized' { $geometry.Maximized -and -not $geometry.Minimized }
            'Minimized' { $geometry.Minimized }
        }
        if ($matched) { return }
        Start-Sleep -Milliseconds 100
    } while ($timer.Elapsed.TotalSeconds -lt 10)
    throw "The application did not enter the $Expected window state."
}

function Test-WindowStateTransitions {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $EvidenceDirectory,
        [scriptblock] $CaptureWindow
    )
    Initialize-WindowGeometryProbe
    $ApplicationProcess.Refresh()
    $windowHandle = $ApplicationProcess.MainWindowHandle
    $before = [ClearWindowGeometryProbe]::Read($windowHandle)
    if ($before.Maximized -or $before.Minimized) {
        throw 'Window-state verification must start from a normal window.'
    }
    $record = [ordered]@{
        status = 'running'
        input = 'WM_SYSCOMMAND: native maximize, minimize and restore commands'
        before = $before
        maximized = $null
        restored = $null
        minimizedAndRestored = $false
    }
    try {
        [ClearWindowGeometryProbe]::RequestState($windowHandle, 0xF030)
        Wait-WindowVisualState $windowHandle 'Maximized'
        Start-Sleep -Milliseconds 250
        $record.maximized = [ClearWindowGeometryProbe]::Read($windowHandle)
        & $CaptureWindow 'window-maximized' | Out-Null

        [ClearWindowGeometryProbe]::RequestState($windowHandle, 0xF120)
        Wait-WindowVisualState $windowHandle 'Normal'
        [ClearWindowGeometryProbe]::RequestState($windowHandle, 0xF020)
        Wait-WindowVisualState $windowHandle 'Minimized'
        [ClearWindowGeometryProbe]::RequestState($windowHandle, 0xF120)
        Wait-WindowVisualState $windowHandle 'Normal'
        Start-Sleep -Milliseconds 250
        $record.restored = [ClearWindowGeometryProbe]::Read($windowHandle)
        & $CaptureWindow 'window-restored' | Out-Null
        foreach ($edge in @('Left', 'Top', 'Right', 'Bottom')) {
            if ([Math]::Abs($before.WindowBounds.$edge - $record.restored.WindowBounds.$edge) -gt 2) {
                throw "Restoring the application changed its normal window bounds at $edge."
            }
        }
        $record.minimizedAndRestored = $true
        $record.status = 'passed'
    } catch {
        $record['error'] = $_.Exception.Message
        throw
    } finally {
        $record | ConvertTo-Json -Depth 7 |
            Set-Content -LiteralPath (Join-Path $EvidenceDirectory 'window-state-transitions.json') -Encoding utf8
        if (-not $ApplicationProcess.HasExited) {
            [ClearWindowGeometryProbe]::RequestState($windowHandle, 0xF120)
        }
    }
    return $record
}

function Test-NativeWindowDragging {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $EvidenceDirectory,
        [scriptblock] $CaptureWindow
    )
    Initialize-WindowGeometryProbe
    $ApplicationProcess.Refresh()
    $dragWindowHandle = $ApplicationProcess.MainWindowHandle
    $original = [ClearWindowGeometryProbe]::Read($dragWindowHandle)
    $dragReport = [ordered]@{ status = 'running'; input = 'Native pointer hit testing and SendInput'; cases = @() }
    try {
        foreach ($dragCase in @(
            @{ name = 'right-edge'; hit = 11; dx = 48; dy = 0 },
            @{ name = 'bottom-right'; hit = 17; dx = 48; dy = 36 },
            @{ name = 'caption'; hit = 2; dx = 24; dy = 24 }
        )) {
            $dragStart = [ClearWindowGeometryProbe]::FindDragPoint($dragWindowHandle, $dragCase.hit)
            $dragBefore = [ClearWindowGeometryProbe]::Read($dragWindowHandle)
            [ClearWindowGeometryProbe]::Drag($dragStart, $dragCase.dx, $dragCase.dy)
            Start-Sleep -Milliseconds 250
            $dragAfter = [ClearWindowGeometryProbe]::Read($dragWindowHandle)
            $caseResult = [ordered]@{
                name = $dragCase.name; hitTest = $dragCase.hit; start = $dragStart
                dx = $dragCase.dx; dy = $dragCase.dy; before = $dragBefore; after = $dragAfter
            }
            $dragReport.cases += $caseResult
            & $CaptureWindow "window-drag-$($dragCase.name)" | Out-Null
            foreach ($axis in @('Right', 'Bottom')) {
                $expectedDelta = if ($axis -eq 'Right') { $dragCase.dx } else { $dragCase.dy }
                $actualDelta = $dragAfter.WindowBounds.$axis - $dragBefore.WindowBounds.$axis
                if ([Math]::Abs($actualDelta - $expectedDelta) -gt 3) {
                    throw "Native $($dragCase.name) drag changed $axis by $actualDelta pixels; expected $expectedDelta."
                }
            }
            if ($dragCase.hit -eq 2 -and (
                [Math]::Abs($dragAfter.WindowBounds.Left - $dragBefore.WindowBounds.Left - $dragCase.dx) -gt 3 -or
                [Math]::Abs($dragAfter.WindowBounds.Top - $dragBefore.WindowBounds.Top - $dragCase.dy) -gt 3
            )) {
                throw 'Dragging the native caption did not move the whole window.'
            }
            [ClearWindowGeometryProbe]::RestoreBounds($dragWindowHandle, $original.WindowBounds)
            Start-Sleep -Milliseconds 150
        }
        $dragReport.status = 'passed'
    } catch {
        $dragReport['error'] = $_.Exception.Message
        throw
    } finally {
        $dragReport | ConvertTo-Json -Depth 8 |
            Set-Content -LiteralPath (Join-Path $EvidenceDirectory 'window-native-dragging.json') -Encoding utf8
        if (-not $ApplicationProcess.HasExited) {
            [ClearWindowGeometryProbe]::RestoreBounds($dragWindowHandle, $original.WindowBounds)
        }
    }
    return $dragReport
}
