Set-StrictMode -Version Latest

function Initialize-WindowGeometryProbe {
    if (-not ('ClearWindowGeometryProbe' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'Window-GeometryProbe.cs')
    }
}

function Save-WindowGeometry {
    param([IntPtr] $WindowHandle, [string] $Path)
    Initialize-WindowGeometryProbe
    $geometry = [ClearWindowGeometryProbe]::Read($WindowHandle)
    Assert-NativeResizeEdgeState $geometry
    $geometry | ConvertTo-Json -Depth 6 |
        Set-Content -LiteralPath $Path -Encoding utf8
}

function Assert-NativeResizeEdgeState {
    param($Geometry)
    $visible = $Geometry.Visible -and -not $Geometry.Maximized -and -not $Geometry.Minimized -and
        (($Geometry.WindowStyle -band 0x00040000) -ne 0)
    foreach ($edge in $Geometry.ResizeEdges) {
        if (($edge.ExtendedStyle -band 0x08000080) -ne 0x08000080 -or
            ($edge.ExtendedStyle -band 0x00040000) -ne 0 -or
            ($edge.Style -band [uint32]2147483648) -eq 0) {
            throw 'An auxiliary resize window can activate or appear as an application window.'
        }
        if ($edge.Visible -ne $visible) {
            throw 'An auxiliary resize window did not follow the application window state.'
        }
    }
}

function Save-NativeWindowFrame {
    param([IntPtr] $WindowHandle, [string] $Directory, [string] $Name, [switch] $IncludeResizeArea)
    Initialize-WindowGeometryProbe
    New-Item -ItemType Directory -Force -Path $Directory | Out-Null
    $geometry = [ClearWindowGeometryProbe]::Read($WindowHandle)
    Assert-NativeResizeEdgeState $geometry
    $bounds = $geometry.WindowBounds
    $padding = if ($IncludeResizeArea) { [int][Math]::Ceiling(16 * $geometry.Dpi / 96.0) } else { 0 }
    $captureBounds = @{
        x = $bounds.Left - $padding; y = $bounds.Top - $padding
        width = $bounds.Right - $bounds.Left + 2 * $padding
        height = $bounds.Bottom - $bounds.Top + 2 * $padding
    }
    $bitmap = New-Object Drawing.Bitmap $captureBounds.width, $captureBounds.height
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($captureBounds.x, $captureBounds.y, 0, 0, $bitmap.Size)
        $bitmap.Save((Join-Path $Directory "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
    @{ capturedUtc = [DateTimeOffset]::UtcNow.ToString('o'); geometry = $geometry; captureBounds = $captureBounds } |
        ConvertTo-Json -Depth 7 | Set-Content (Join-Path $Directory "$Name.json") -Encoding utf8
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
    [ClearWindowGeometryProbe]::Activate($dragWindowHandle)
    $originalFullDragging = [ClearWindowGeometryProbe]::FullWindowDragging()
    $dragReport = [ordered]@{
        status = 'running'; input = 'Native pointer hit testing and SendInput'; cases = @()
        fullWindowDragging = [ordered]@{ original = $originalFullDragging; during = $null; restored = $null }
    }
    try {
        if (-not $originalFullDragging) { [ClearWindowGeometryProbe]::SetFullWindowDragging($true) }
        $dragReport.fullWindowDragging.during = [ClearWindowGeometryProbe]::FullWindowDragging()
        if (-not $dragReport.fullWindowDragging.during) {
            throw 'The isolated desktop did not enable live window contents during dragging.'
        }
        foreach ($dragCase in @(
            @{ name = 'left-edge'; hit = 10; dx = 24; dy = 0 },
            @{ name = 'right-edge'; hit = 11; dx = 32; dy = 0 },
            @{ name = 'top-edge'; hit = 12; dx = 0; dy = 16 },
            @{ name = 'bottom-edge'; hit = 15; dx = 0; dy = 24 },
            @{ name = 'top-left'; hit = 13; dx = 16; dy = 16 },
            @{ name = 'top-right'; hit = 14; dx = 24; dy = 16 },
            @{ name = 'bottom-left'; hit = 16; dx = 16; dy = 24 },
            @{ name = 'bottom-right'; hit = 17; dx = 32; dy = 24 },
            @{ name = 'top-right-inside'; hit = 14; dx = 24; dy = 16; inside = $true },
            @{ name = 'top-right-hairline'; hit = 14; dx = 24; dy = 16; hairline = $true },
            @{ name = 'caption'; hit = 2; dx = 24; dy = 24 }
        )) {
            $innerCase = $dragCase.ContainsKey('inside') -or $dragCase.ContainsKey('hairline')
            if ($innerCase -and $original.ResizeEdges.Count -eq 0) { continue }
            if ($dragCase.ContainsKey('hairline')) {
                $geometry = [ClearWindowGeometryProbe]::Read($dragWindowHandle)
                $dragStart = [ClearWindowGeometryProbe+Point]::new()
                $dragStart.X = $geometry.WindowBounds.Right - 1
                $dragStart.Y = $geometry.WindowBounds.Top + [int][Math]::Ceiling(8 * $geometry.Dpi / 96.0) - 1
                if ([ClearWindowGeometryProbe]::HitTest($dragWindowHandle, $dragStart) -ne 14) {
                    throw 'The top-right hairline lost its diagonal resize hit area.'
                }
            } else {
                $dragStart = [ClearWindowGeometryProbe]::FindDragPoint(
                    $dragWindowHandle, $dragCase.hit, -not $innerCase)
            }
            $pointerTarget = [ClearWindowGeometryProbe]::PointerTarget($dragWindowHandle, $dragStart)
            if ($original.ResizeEdges.Count -ne 0 -and $dragCase.hit -notin @(2, 12) -and -not $innerCase -and
                $pointerTarget -eq $dragWindowHandle) {
                throw 'The outer resize strip has no native pointer hit area.'
            }
            if ($innerCase -and $pointerTarget -ne $dragWindowHandle) {
                throw 'The inner resize check unexpectedly targeted an auxiliary window.'
            }
            $focusBefore = [Windows.Automation.AutomationElement]::FocusedElement
            $focusIdBefore = $focusBefore.GetRuntimeId() -join ','
            $dragBefore = [ClearWindowGeometryProbe]::Read($dragWindowHandle)
            $captureStep = if ($dragCase.hit -in @(11, 17)) {
                [Action[int]]{
                    param($step)
                    Save-NativeWindowFrame -WindowHandle $dragWindowHandle `
                        -Directory (Join-Path $EvidenceDirectory "resize-frames/$($dragCase.name)") `
                        -Name "$step" -IncludeResizeArea
                }
            } else { $null }
            [ClearWindowGeometryProbe]::Drag($dragStart, $dragCase.dx, $dragCase.dy, $captureStep)
            Start-Sleep -Milliseconds 250
            $dragAfter = [ClearWindowGeometryProbe]::Read($dragWindowHandle)
            $focusAfter = [Windows.Automation.AutomationElement]::FocusedElement
            $focusIdAfter = $focusAfter.GetRuntimeId() -join ','
            $caseResult = [ordered]@{
                name = $dragCase.name; hitTest = $dragCase.hit; start = $dragStart
                pointerWindow = $pointerTarget.ToInt64(); ownedResizeStrip = $pointerTarget -ne $dragWindowHandle
                dx = $dragCase.dx; dy = $dragCase.dy; before = $dragBefore; after = $dragAfter
                focusBefore = $focusIdBefore; focusAfter = $focusIdAfter
            }
            $dragReport.cases += $caseResult
            if (-not $dragAfter.Foreground -or $focusIdBefore -cne $focusIdAfter) {
                throw 'Resizing or moving the frame changed the application keyboard focus.'
            }
            if ($null -ne $captureStep) {
                $changedFrames = 0
                foreach ($step in 1..6) {
                    $frame = Get-Content (Join-Path $EvidenceDirectory "resize-frames/$($dragCase.name)/$step.json") -Raw |
                        ConvertFrom-Json
                    $bounds = $frame.geometry.WindowBounds
                    if (($bounds.Right - $bounds.Left) -ne
                        ($dragBefore.WindowBounds.Right - $dragBefore.WindowBounds.Left) -or
                        ($bounds.Bottom - $bounds.Top) -ne
                        ($dragBefore.WindowBounds.Bottom - $dragBefore.WindowBounds.Top)) {
                        $changedFrames++
                    }
                }
                $caseResult['liveResizeFrames'] = @{ captured = 6; sizeChangedWhileHeld = $changedFrames }
                if ($changedFrames -eq 0) {
                    throw 'The live-resize captures did not observe a size change while the pointer was held.'
                }
            }
            & $CaptureWindow "window-drag-$($dragCase.name)" | Out-Null
            foreach ($axis in @('Left', 'Top', 'Right', 'Bottom')) {
                $affected = switch ($axis) {
                    'Left' { $dragCase.hit -in @(2, 10, 13, 16) }
                    'Right' { $dragCase.hit -in @(2, 11, 14, 17) }
                    'Top' { $dragCase.hit -in @(2, 12, 13, 14) }
                    'Bottom' { $dragCase.hit -in @(2, 15, 16, 17) }
                }
                $expectedDelta = if (-not $affected) { 0 } elseif ($axis -in @('Left', 'Right')) {
                    $dragCase.dx
                } else { $dragCase.dy }
                $actualDelta = $dragAfter.WindowBounds.$axis - $dragBefore.WindowBounds.$axis
                if ([Math]::Abs($actualDelta - $expectedDelta) -gt 3) {
                    throw "Native $($dragCase.name) drag changed $axis by $actualDelta pixels; expected $expectedDelta."
                }
            }
            [ClearWindowGeometryProbe]::RestoreBounds($dragWindowHandle, $original.WindowBounds)
            Start-Sleep -Milliseconds 150
        }
        $dragReport.status = 'passed'
    } catch {
        $dragReport.status = 'failed'
        $dragReport['error'] = $_.Exception.Message
        throw
    } finally {
        try {
            if (-not $originalFullDragging) { [ClearWindowGeometryProbe]::SetFullWindowDragging($false) }
            $dragReport.fullWindowDragging.restored = [ClearWindowGeometryProbe]::FullWindowDragging()
            if ($dragReport.fullWindowDragging.restored -ne $originalFullDragging) {
                throw 'The live-dragging setting did not return to its original value.'
            }
        } catch {
            $dragReport.status = 'failed'
            $dragReport['restoreError'] = $_.Exception.Message
            throw
        } finally {
            $dragReport | ConvertTo-Json -Depth 8 |
                Set-Content -LiteralPath (Join-Path $EvidenceDirectory 'window-native-dragging.json') -Encoding utf8
            if (-not $ApplicationProcess.HasExited) {
                [ClearWindowGeometryProbe]::RestoreBounds($dragWindowHandle, $original.WindowBounds)
            }
        }
    }
    return $dragReport
}

function Test-NativeWindowKeyboard {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $EvidenceDirectory,
        [scriptblock] $CaptureWindow
    )
    Initialize-WindowGeometryProbe
    $ApplicationProcess.Refresh()
    $handle = $ApplicationProcess.MainWindowHandle
    $before = [ClearWindowGeometryProbe]::Read($handle)
    $record = [ordered]@{
        status = 'running'
        input = 'Native SendInput keyboard shortcuts'
        winUpMaximized = $false
        winDownRestored = $false
        winLeftSnapped = $false
        altSpaceSystemMenu = $false
        snapped = $null
        workArea = $null
    }
    try {
        [ClearWindowGeometryProbe]::KeyChord($handle, 0x5B, 0x26) # Win+Up
        Wait-WindowVisualState $handle 'Maximized'
        $record.winUpMaximized = $true
        & $CaptureWindow 'window-keyboard-maximized' | Out-Null
        [ClearWindowGeometryProbe]::KeyChord($handle, 0x5B, 0x28) # Win+Down
        Wait-WindowVisualState $handle 'Normal'
        $record.winDownRestored = $true

        [ClearWindowGeometryProbe]::KeyChord($handle, 0x5B, 0x25) # Win+Left
        Start-Sleep -Milliseconds 500
        [ClearWindowGeometryProbe]::KeyChord($handle, 0, 0x1B) # Dismiss Snap Assist.
        $record.snapped = [ClearWindowGeometryProbe]::Read($handle)
        $workArea = [ClearWindowGeometryProbe]::WorkArea($handle)
        $record.workArea = $workArea
        $tolerance = 16 * $record.snapped.Dpi / 96.0
        if ([Math]::Abs($record.snapped.FrameBounds.Left - $workArea.Left) -gt $tolerance -or
            [Math]::Abs($record.snapped.FrameBounds.Right - ($workArea.Left + $workArea.Right) / 2) -gt $tolerance) {
            throw 'Win+Left did not snap the application to the left half of its monitor.'
        }
        $record.winLeftSnapped = $true
        & $CaptureWindow 'window-keyboard-snapped' | Out-Null
        [ClearWindowGeometryProbe]::RestoreBounds($handle, $before.WindowBounds)
        Start-Sleep -Milliseconds 200

        [ClearWindowGeometryProbe]::KeyChord($handle, 0x12, 0x20) # Alt+Space
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while (-not [ClearWindowGeometryProbe]::SystemMenuVisible($handle)) {
            if ($timer.Elapsed.TotalSeconds -gt 3) { throw 'Alt+Space did not open the native system menu.' }
            Start-Sleep -Milliseconds 100
        }
        $record.altSpaceSystemMenu = $true
        $record['systemMenuCommands'] = @(
            foreach ($command in @(
                @{ name = 'Move'; value = 0xF010 },
                @{ name = 'Size'; value = 0xF000 },
                @{ name = 'Minimize'; value = 0xF020 },
                @{ name = 'Maximize'; value = 0xF030 },
                @{ name = 'Close'; value = 0xF060 }
            )) {
                $enabled = [ClearWindowGeometryProbe]::SystemCommandEnabled($handle, $command.value)
                [pscustomobject]@{ name = $command.name; enabled = $enabled }
                if (-not $enabled) { throw "The native system menu disables $($command.name) in a normal window." }
            }
        )
        & $CaptureWindow 'window-system-menu' | Out-Null
        [ClearWindowGeometryProbe]::KeyChord($handle, 0, 0x1B)
        $record.status = 'passed'
    } catch {
        $record['error'] = $_.Exception.Message
        throw
    } finally {
        $record | ConvertTo-Json -Depth 7 |
            Set-Content (Join-Path $EvidenceDirectory 'window-native-keyboard.json') -Encoding utf8
        if (-not $ApplicationProcess.HasExited) {
            [ClearWindowGeometryProbe]::KeyChord($handle, 0, 0x1B)
            [ClearWindowGeometryProbe]::RequestState($handle, 0xF120)
            Wait-WindowVisualState $handle 'Normal'
            [ClearWindowGeometryProbe]::RestoreBounds($handle, $before.WindowBounds)
        }
    }
    return $record
}

function Get-AppCaptionControl {
    param($AutomationRoot, [string] $Id)
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $control = $AutomationRoot.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    if ($null -eq $control -or $control.Current.IsOffscreen -or -not $control.Current.IsEnabled) {
        throw "The usable caption control $Id was not found."
    }
    return $control
}

function Click-AppCaptionControl {
    param([IntPtr] $WindowHandle, $AutomationRoot, [string] $Id, [int] $ExpectedHitTest)
    $control = Get-AppCaptionControl $AutomationRoot $Id
    $position = $control.GetClickablePoint()
    $point = [ClearWindowGeometryProbe+Point]::new()
    $point.X = [int]$position.X
    $point.Y = [int]$position.Y
    $actualHitTest = [ClearWindowGeometryProbe]::HitTest($WindowHandle, $point)
    if ($actualHitTest -ne $ExpectedHitTest) {
        throw "$Id returns native hit test $actualHitTest; expected $ExpectedHitTest."
    }
    [ClearWindowGeometryProbe]::Click($point, $false)
}

function Close-NativeAppWindow {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [switch] $MaximizedCorner,
        [ValidateSet('ClickEdge', 'EdgeToCenter', 'CenterToEdge')][string] $Gesture = 'ClickEdge',
        [string] $EvidenceDirectory
    )
    Initialize-WindowGeometryProbe
    $ApplicationProcess.Refresh()
    $handle = $ApplicationProcess.MainWindowHandle
    $root = [Windows.Automation.AutomationElement]::FromHandle($handle)
    $closeId = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'WindowCloseButton')
    $close = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $closeId)
    if ($null -ne $close -and -not $close.Current.IsOffscreen) {
        [ClearWindowGeometryProbe]::Activate($handle)
        if ($MaximizedCorner) {
            if (-not ([ClearWindowGeometryProbe]::Read($handle)).Maximized) {
                Click-AppCaptionControl $handle $root 'WindowMaximizeButton' 9
                Wait-WindowVisualState $handle 'Maximized'
            }
            $workArea = [ClearWindowGeometryProbe]::WorkArea($handle)
            $corner = [ClearWindowGeometryProbe+Point]::new()
            $corner.X = $workArea.Right - 1
            $corner.Y = $workArea.Top
            if ([ClearWindowGeometryProbe]::HitTest($handle, $corner) -ne 20) {
                throw 'The maximized screen corner does not belong to the Close button.'
            }
            [ClearWindowGeometryProbe]::Click($corner, $false)
            return 'caption-maximized-screen-corner'
        }
        $bounds = $close.Current.BoundingRectangle
        $edge = [ClearWindowGeometryProbe+Point]::new()
        $edge.X = [int]($bounds.Right - 2)
        $edge.Y = [int](($bounds.Top + $bounds.Bottom) / 2)
        $hit = [ClearWindowGeometryProbe]::HitTest($handle, $edge)
        if ($hit -notin @(1, 20)) {
            throw "The right edge of Close is not interactive: hit test $hit."
        }
        # The app frame may route the overlap with Avalonia's old resize band as client input.
        # The caller still requires the real pointer click to close the process with exit code 0.
        if ($Gesture -eq 'ClickEdge') {
            [ClearWindowGeometryProbe]::Click($edge, $false)
        } else {
            $bounds = $close.Current.BoundingRectangle
            $center = [ClearWindowGeometryProbe+Point]::new()
            $center.X = [int](($bounds.Left + $bounds.Right) / 2)
            $center.Y = $edge.Y
            $from = if ($Gesture -eq 'EdgeToCenter') { $edge } else { $center }
            $to = if ($Gesture -eq 'EdgeToCenter') { $center } else { $edge }
            $directory = Join-Path $EvidenceDirectory "close-gestures/$($ApplicationProcess.Id)-$Gesture"
            $capture = [Action[int]]{
                param($step)
                Save-NativeWindowFrame $handle $directory "$step"
            }
            [ClearWindowGeometryProbe]::Drag($from, ($to.X - $from.X), ($to.Y - $from.Y), $capture)
            @{ gesture = $Gesture; from = $from; to = $to; rightEdgeHit = $hit } |
                ConvertTo-Json -Depth 4 | Set-Content (Join-Path $directory 'gesture.json') -Encoding utf8
        }
        return "caption-$Gesture (right-edge hit test $hit)"
    }
    if (-not $ApplicationProcess.CloseMainWindow()) {
        throw 'The application rejected its close request.'
    }
    return 'WM_CLOSE'
}

function Test-NativeScrollbarInput {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        $Scrollbar,
        [string] $EvidenceDirectory,
        [string] $Name
    )
    Initialize-WindowGeometryProbe
    $handle = $ApplicationProcess.MainWindowHandle
    [ClearWindowGeometryProbe]::Activate($handle)
    $before = [ClearWindowGeometryProbe]::Read($handle)
    $bounds = $Scrollbar.Current.BoundingRectangle
    $range = [Windows.Automation.RangeValuePattern]$Scrollbar.GetCurrentPattern(
        [Windows.Automation.RangeValuePattern]::Pattern)
    $record = [ordered]@{
        status = 'running'
        input = 'Real pointer click near the right edge of the scrollbar track'
        setup = 'UIA resets the scrollbar to its minimum before the pointer test'
        bounds = @{ x = $bounds.X; y = $bounds.Y; width = $bounds.Width; height = $bounds.Height }
        hitAreas = [Collections.Generic.List[object]]::new()
        before = $null
        after = $null
        windowUnchanged = $false
    }
    try {
        if ($range.Current.Maximum -le $range.Current.Minimum) {
            throw 'The scrollbar fixture does not overflow its viewport.'
        }
        $range.SetValue($range.Current.Minimum)
        Start-Sleep -Milliseconds 150
        $record.before = $range.Current.Value
        foreach ($x in @(($bounds.Left + 1), (($bounds.Left + $bounds.Right) / 2), ($bounds.Right - 1))) {
            foreach ($fraction in @(0.25, 0.5, 0.75)) {
                $point = [ClearWindowGeometryProbe+Point]::new()
                $point.X = [int]$x
                $point.Y = [int]($bounds.Top + $bounds.Height * $fraction)
                $hit = [ClearWindowGeometryProbe]::HitTest($handle, $point)
                $record.hitAreas.Add(@{ point = $point; hitTest = $hit })
                if ($hit -ne 1) {
                    throw "The visible scrollbar lost input at ($($point.X), $($point.Y)): hit test $hit."
                }
            }
        }
        $point = [ClearWindowGeometryProbe+Point]::new()
        $point.X = [int]($bounds.Right - 2)
        $point.Y = [int]($bounds.Top + $bounds.Height * 0.75)
        [ClearWindowGeometryProbe]::MovePointer($point)
        Start-Sleep -Milliseconds 350
        Save-NativeWindowFrame $handle $EvidenceDirectory "$Name-before"
        [ClearWindowGeometryProbe]::Click($point, $false)
        $timer = [Diagnostics.Stopwatch]::StartNew()
        do {
            $record.after = $range.Current.Value
            if ($record.after -gt $record.before) { break }
            Start-Sleep -Milliseconds 100
        } while ($timer.Elapsed.TotalSeconds -lt 5)
        if ($record.after -le $record.before) {
            throw 'Clicking the outer part of the scrollbar track did not scroll the list.'
        }
        $after = [ClearWindowGeometryProbe]::Read($handle)
        foreach ($edge in @('Left', 'Top', 'Right', 'Bottom')) {
            if ($before.WindowBounds.$edge -ne $after.WindowBounds.$edge) {
                throw 'Using the scrollbar unexpectedly moved or resized the window.'
            }
        }
        $record.windowUnchanged = $true
        Save-NativeWindowFrame $handle $EvidenceDirectory "$Name-after"
        $record.status = 'passed'
    } catch {
        $record.status = 'failed'
        $record['error'] = $_.Exception.Message
        throw
    } finally {
        $record | ConvertTo-Json -Depth 6 |
            Set-Content (Join-Path $EvidenceDirectory "$Name.json") -Encoding utf8
    }
    return $record
}

function Get-AppCaptionHitAreas {
    param([IntPtr] $WindowHandle, $AutomationRoot)
    $geometry = [ClearWindowGeometryProbe]::Read($WindowHandle)
    $maximized = $geometry.Maximized
    foreach ($caption in @(
        @{ id = 'WindowMinimizeButton'; hit = 8 },
        @{ id = 'WindowMaximizeButton'; hit = 9 },
        @{ id = 'WindowCloseButton'; hit = 20 }
    )) {
        $bounds = (Get-AppCaptionControl $AutomationRoot $caption.id).Current.BoundingRectangle
        $ys = @(($bounds.Top + $bounds.Bottom) / 2)
        if ($caption.id -eq 'WindowCloseButton' -and -not $maximized) {
            $ys = @(
                ($geometry.WindowBounds.Top + [Math]::Ceiling(8 * $geometry.Dpi / 96.0)),
                (($bounds.Top + $bounds.Bottom) / 2),
                ($bounds.Bottom - 1)
            )
        }
        foreach ($x in @(($bounds.Left + 1), (($bounds.Left + $bounds.Right) / 2), ($bounds.Right - 1))) {
            foreach ($y in $ys) {
                $point = [ClearWindowGeometryProbe+Point]::new()
                $point.X = [int]$x
                $point.Y = [int]$y
                $actual = [ClearWindowGeometryProbe]::HitTest($WindowHandle, $point)
                $expected = if ($caption.id -eq 'WindowCloseButton' -and -not $maximized) { 1 } else { $caption.hit }
                if ($actual -ne $expected) {
                    throw "$($caption.id) lost its full hit area at ($($point.X), $($point.Y)): $actual."
                }
                [pscustomobject]@{ id = $caption.id; point = $point; hitTest = $actual }
            }
        }
    }
}

function Save-NativeCaptionStates {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $EvidenceDirectory,
        [string] $Label
    )
    Initialize-WindowGeometryProbe
    $handle = $ApplicationProcess.MainWindowHandle
    $root = [Windows.Automation.AutomationElement]::FromHandle($handle)
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'WindowCloseButton')
    if ($null -eq $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)) { return }
    $before = [ClearWindowGeometryProbe]::Read($handle)
    $cancelTo = [ClearWindowGeometryProbe+Point]::new()
    $cancelTo.X = [int](($before.WindowBounds.Left + $before.WindowBounds.Right) / 2)
    $cancelTo.Y = [int](($before.WindowBounds.Top + $before.WindowBounds.Bottom) / 2)
    $targets = @(
        @{ id = 'WindowMinimizeButton'; edge = $false; name = 'WindowMinimizeButton' },
        @{ id = 'WindowMaximizeButton'; edge = $false; name = 'WindowMaximizeButton' },
        @{ id = 'WindowCloseButton'; edge = $false; name = 'WindowCloseButton' }
    )
    if (-not $before.Maximized) {
        $targets += @{ id = 'WindowCloseButton'; edge = $true; name = 'WindowCloseButton-right-edge' }
    }
    foreach ($target in $targets) {
        $id = $target.id
        $control = Get-AppCaptionControl $root $id
        $point = [ClearWindowGeometryProbe+Point]::new()
        if ($target.edge) {
            $bounds = $control.Current.BoundingRectangle
            $point.X = [int]($bounds.Right - 2)
            $point.Y = [int](($bounds.Top + $bounds.Bottom) / 2)
        } else {
            $position = $control.GetClickablePoint()
            $point.X = [int]$position.X
            $point.Y = [int]$position.Y
        }
        $directory = Join-Path $EvidenceDirectory "caption-states/$Label/$($target.name)"
        $capture = [Action[bool]]{
            param($pressed)
            $name = if ($pressed) { 'pressed' } else { 'hover' }
            # Pixel/geometry capture only: no cross-process UIA call while the mouse is held.
            Save-NativeWindowFrame -WindowHandle $handle -Directory $directory -Name $name
        }
        [ClearWindowGeometryProbe]::InspectCaptionButton($point, $cancelTo, $capture)
        if ($ApplicationProcess.HasExited) { throw "Capturing $id unexpectedly closed the application." }
        $after = [ClearWindowGeometryProbe]::Read($handle)
        if ($after.Maximized -ne $before.Maximized -or $after.Minimized -ne $before.Minimized) {
            throw "Cancelling the pressed state invoked $id."
        }
    }
    if (-not $before.Maximized) {
        $bounds = (Get-AppCaptionControl $root 'WindowCloseButton').Current.BoundingRectangle
        $middle = ($bounds.Left + $bounds.Right) / 2
        foreach ($step in 0..4) {
            $point = [ClearWindowGeometryProbe+Point]::new()
            $point.X = [int]($middle + ($bounds.Right - 2 - $middle) * $step / 4)
            $point.Y = [int](($bounds.Top + $bounds.Bottom) / 2)
            [ClearWindowGeometryProbe]::MovePointer($point)
            Start-Sleep -Milliseconds 180
            Save-NativeWindowFrame $handle `
                (Join-Path $EvidenceDirectory "caption-states/$Label/close-hover-seam") "$step"
        }
        [ClearWindowGeometryProbe]::MovePointer($cancelTo)
    }
}

function Test-NativeCaptionActions {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $EvidenceDirectory,
        [scriptblock] $CaptureWindow
    )
    Initialize-WindowGeometryProbe
    $ApplicationProcess.Refresh()
    $handle = $ApplicationProcess.MainWindowHandle
    $root = [Windows.Automation.AutomationElement]::FromHandle($handle)
    $captionId = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'WindowCloseButton')
    if ($null -eq $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $captionId)) {
        return [pscustomobject]@{ status = 'not-applicable'; reason = 'This platform uses its native caption.' }
    }
    $before = [ClearWindowGeometryProbe]::Read($handle)
    [ClearWindowGeometryProbe]::Activate($handle)
    $record = [ordered]@{
        status = 'running'
        input = 'Native pointer clicks on caption controls, double-click and taskbar restore'
        style = $before.WindowStyle
        accessibleTitle = $root.Current.Name
        nativeTitle = $ApplicationProcess.MainWindowTitle
        maximizedAndRestored = $false
        minimized = $false
        taskbarRestored = $false
        titleDoubleClick = $false
    }
    try {
        if ($before.ResizeEdges.Count -ne 3) {
            throw 'The app frame did not create its three owned resize strips.'
        }
        if ($record.accessibleTitle -cne $record.nativeTitle) {
            throw 'The accessible window name differs from its native title.'
        }
        # Keep the normal Windows window contract despite drawing the caption in the app.
        $requiredStyles = 0x00CF0000 # Caption, thick frame, system menu, minimize and maximize boxes.
        if (($before.WindowStyle -band $requiredStyles) -ne $requiredStyles) {
            throw 'The app frame removed native caption, resize or system-menu window styles.'
        }
        $record['normalHitAreas'] = @(Get-AppCaptionHitAreas $handle $root)
        Save-NativeCaptionStates $ApplicationProcess $EvidenceDirectory 'normal'
        Click-AppCaptionControl $handle $root 'WindowMaximizeButton' 9
        Wait-WindowVisualState $handle 'Maximized'
        Start-Sleep -Milliseconds 200
        $record['maximizedHitAreas'] = @(Get-AppCaptionHitAreas $handle $root)
        $workArea = [ClearWindowGeometryProbe]::WorkArea($handle)
        $topRight = [ClearWindowGeometryProbe+Point]::new()
        $topRight.X = $workArea.Right - 1
        $topRight.Y = $workArea.Top
        $cornerHit = [ClearWindowGeometryProbe]::HitTest($handle, $topRight)
        $record['maximizedTopRight'] = @{ point = $topRight; hitTest = $cornerHit }
        if ($cornerHit -ne 20) {
            throw "The maximized screen corner no longer belongs to Close: hit test $cornerHit."
        }
        Save-NativeCaptionStates $ApplicationProcess $EvidenceDirectory 'maximized'
        & $CaptureWindow 'window-caption-maximized' | Out-Null
        Click-AppCaptionControl $handle $root 'WindowMaximizeButton' 9
        Wait-WindowVisualState $handle 'Normal'
        $record.maximizedAndRestored = $true

        $titlePoint = [ClearWindowGeometryProbe]::FindDragPoint($handle, 2)
        [ClearWindowGeometryProbe]::DoubleClick($titlePoint)
        Wait-WindowVisualState $handle 'Maximized'
        $titlePoint = [ClearWindowGeometryProbe]::FindDragPoint($handle, 2)
        [ClearWindowGeometryProbe]::DoubleClick($titlePoint)
        Wait-WindowVisualState $handle 'Normal'
        $record.titleDoubleClick = $true

        Click-AppCaptionControl $handle $root 'WindowMinimizeButton' 8
        Wait-WindowVisualState $handle 'Minimized'
        $record.minimized = $true
        $record['minimizedGeometry'] = [ClearWindowGeometryProbe]::Read($handle)
        Assert-NativeResizeEdgeState $record.minimizedGeometry
        $taskbarCondition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ClassNameProperty, 'Shell_TrayWnd')
        $taskbar = [Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [Windows.Automation.TreeScope]::Children, $taskbarCondition)
        if ($null -eq $taskbar) { throw 'The native taskbar is unavailable for the restore check.' }
        $buttonCondition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
        $appName = $ApplicationProcess.ProcessName
        $buttons = @($taskbar.FindAll([Windows.Automation.TreeScope]::Descendants, $buttonCondition) |
            Where-Object {
                -not $_.Current.IsOffscreen -and
                $_.Current.Name -match ('\b' + [regex]::Escape($appName) + '\b')
            })
        if ($buttons.Count -ne 1) {
            throw "Expected one taskbar button belonging to $appName, found $($buttons.Count)."
        }
        $record['taskbarButtonName'] = $buttons[0].Current.Name
        $record['taskbarButtonCount'] = $buttons.Count
        $taskbarBounds = $taskbar.Current.BoundingRectangle
        $taskbarImage = [Drawing.Bitmap]::new([int]$taskbarBounds.Width, [int]$taskbarBounds.Height)
        $taskbarGraphics = [Drawing.Graphics]::FromImage($taskbarImage)
        try {
            $taskbarGraphics.CopyFromScreen([int]$taskbarBounds.Left, [int]$taskbarBounds.Top, 0, 0, $taskbarImage.Size)
            $taskbarImage.Save((Join-Path $EvidenceDirectory 'window-taskbar.png'), [Drawing.Imaging.ImageFormat]::Png)
        } finally {
            $taskbarGraphics.Dispose()
            $taskbarImage.Dispose()
        }
        $position = $buttons[0].GetClickablePoint()
        $point = [ClearWindowGeometryProbe+Point]::new()
        $point.X = [int]$position.X
        $point.Y = [int]$position.Y
        [ClearWindowGeometryProbe]::Click($point, $false)
        Wait-WindowVisualState $handle 'Normal'
        $record.taskbarRestored = $true
        Start-Sleep -Milliseconds 200
        & $CaptureWindow 'window-taskbar-restored' | Out-Null
        $record.status = 'passed'
    } catch {
        $record['error'] = $_.Exception.Message
        throw
    } finally {
        $record | ConvertTo-Json -Depth 5 |
            Set-Content (Join-Path $EvidenceDirectory 'window-caption-actions.json') -Encoding utf8
        if (-not $ApplicationProcess.HasExited) {
            [ClearWindowGeometryProbe]::RequestState($handle, 0xF120)
            Wait-WindowVisualState $handle 'Normal'
            [ClearWindowGeometryProbe]::RestoreBounds($handle, $before.WindowBounds)
        }
    }
    return $record
}
