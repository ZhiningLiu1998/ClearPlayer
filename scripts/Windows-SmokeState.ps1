function Get-AutomationState {
    param([object] $Element)
    if ($null -eq $Element) { return $null }
    try {
        $current = $Element.Current
        return [ordered]@{
            automationId = $current.AutomationId
            name = $current.Name
            className = $current.ClassName
            controlType = $current.ControlType.ProgrammaticName
            processId = $current.ProcessId
            hasKeyboardFocus = $current.HasKeyboardFocus
            isOffscreen = $current.IsOffscreen
            isEnabled = $current.IsEnabled
        }
    } catch [Windows.Automation.ElementNotAvailableException] {
        return @{ unavailable = $true }
    }
}

function Get-NativeWindowState {
    param([IntPtr] $Handle)
    $owner = [uint32]0
    $thread = [NoPlayerSmokeWindow]::GetWindowThreadProcessId($Handle, [ref] $owner)
    $style = [NoPlayerSmokeWindow]::WindowStyle($Handle)
    $rect = [NoPlayerSmokeWindow+Rect]::new()
    $bounds = if ([NoPlayerSmokeWindow]::GetWindowRect($Handle, [ref] $rect)) {
        @{ left = $rect.Left; top = $rect.Top; right = $rect.Right; bottom = $rect.Bottom }
    } else { $null }
    return [ordered]@{
        handle = $Handle.ToInt64()
        className = [NoPlayerSmokeWindow]::WindowClass($Handle)
        processId = $owner
        threadId = $thread
        parent = [NoPlayerSmokeWindow]::GetParent($Handle).ToInt64()
        style = $style.ToString('X')
        disabled = ($style -band 0x08000000) -ne 0
        visible = ($style -band 0x10000000) -ne 0
        bounds = $bounds
    }
}

function Save-InteractionState {
    param([string] $Name)
    $foreground = Get-NativeWindowState ([NoPlayerSmokeWindow]::GetForegroundWindow())
    $main = Get-NativeWindowState $process.MainWindowHandle
    $info = [NoPlayerSmokeWindow+GuiThreadInfo]::new()
    $info.Size = [Runtime.InteropServices.Marshal]::SizeOf($info)
    $applicationThread = if ([NoPlayerSmokeWindow]::GetGUIThreadInfo($main.threadId, [ref] $info)) {
        @{
            id = $main.threadId
            active = Get-NativeWindowState $info.Active
            focus = Get-NativeWindowState $info.Focus
            capture = Get-NativeWindowState $info.Capture
        }
    } else {
        @{ error = [Runtime.InteropServices.Marshal]::GetLastWin32Error() }
    }
    $point = [NoPlayerSmokeWindow+Point]::new()
    $pointer = if ([NoPlayerSmokeWindow]::GetCursorPos([ref] $point)) {
        @{
            x = $point.X
            y = $point.Y
            window = Get-NativeWindowState ([NoPlayerSmokeWindow]::WindowFromPoint($point))
        }
    } else { $null }
    [ordered]@{
        capturedUtc = [DateTimeOffset]::UtcNow.ToString('o')
        playPause = Get-AutomationState (Find-VisibleAppControl 'PlayPauseButton')
        time = Get-AutomationState (Find-VisibleAppControl 'TimeText')
        focusedAutomationElement = Get-AutomationState ([Windows.Automation.AutomationElement]::FocusedElement)
        mainWindow = $main
        foreground = $foreground
        applicationThread = $applicationThread
        pointer = $pointer
        childWindows = @([NoPlayerSmokeWindow]::ChildWindows($process.MainWindowHandle) |
            ForEach-Object { Get-NativeWindowState $_ })
    } | ConvertTo-Json -Depth 6 | Set-Content "$EvidenceDirectory/$Name-input-state.json"
}

function Wait-PlaybackState {
    param(
        [ValidateSet('Play', 'Pause')][string] $Action,
        [string] $Name,
        [int] $Seconds = 10
    )
    $observations = [Collections.Generic.List[object]]::new()
    $state = @{ stableSince = $null }
    try {
        Wait-For -Description "$Name with the exact $Action action stable for 500 ms" -Seconds $Seconds -Condition {
            $script:playButton = Find-VisibleAppControl 'PlayPauseButton'
            $observedName = if ($null -ne $script:playButton) { $script:playButton.Current.Name } else { $null }
            $timeControl = Find-VisibleAppControl 'TimeText'
            $position = if ($null -ne $timeControl) { $timeControl.Current.Name } else { $null }
            $now = [DateTimeOffset]::UtcNow
            $observations.Add([ordered]@{ utc = $now.ToString('o'); name = $observedName; playbackTime = $position })
            if ($observedName -cne $Action) {
                $state.stableSince = $null
                return $false
            }
            if ($null -eq $state.stableSince) { $state.stableSince = $now }
            return ($now - $state.stableSince).TotalMilliseconds -ge 500
        }
    } finally {
        $observations | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/$Name-state-observations.json"
        try { Save-InteractionState $Name }
        catch {
            @{ error = $_.ToString() } | ConvertTo-Json | Set-Content "$EvidenceDirectory/$Name-input-state.json"
        }
    }
}

function Invoke-KeyboardRouteDiagnostics {
    param([string] $Name)
    # Preserve the original failed state before trying independent shortcuts.
    $diagnostics = [ordered]@{ context = $Name; mute = 'not-run'; fullscreen = 'not-run' }
    try {
        Save-WindowImage $Name | Out-Null
        Save-InteractionState $Name
        $before = (Find-VisibleAppControl 'MuteButton').Current.Name
        $expected = if ($before -ceq 'Mute') { 'Unmute' } elseif ($before -ceq 'Unmute') { 'Mute' } else {
            throw "Unexpected mute action name: $before"
        }
        $diagnostics.muteBefore = $before
        Send-ApplicationKey -VirtualKey 0x4D -Name M
        try {
            Wait-For -Description 'diagnostic M shortcut changing mute' -Seconds 2 -Condition {
                (Find-VisibleAppControl 'MuteButton').Current.Name -ceq $expected
            }
            $diagnostics.mute = 'responded'
        } catch { $diagnostics.mute = $_.ToString() }
        $diagnostics.muteAfter = (Find-VisibleAppControl 'MuteButton').Current.Name
        Save-WindowImage "$Name-after-m" | Out-Null
        Save-InteractionState "$Name-after-m"
        Send-ApplicationKey -VirtualKey 0x7A -Name F11
        try {
            Wait-For -Description 'diagnostic F11 shortcut entering full screen' -Seconds 2 -Condition {
                $button = Find-VisibleAppControl 'FullscreenButton'
                $null -ne $button -and
                    ([Windows.Automation.TogglePattern]$button.GetCurrentPattern(
                        [Windows.Automation.TogglePattern]::Pattern
                    )).Current.ToggleState -eq [Windows.Automation.ToggleState]::On
            }
            $diagnostics.fullscreen = 'responded'
        } catch { $diagnostics.fullscreen = $_.ToString() }
        Save-WindowImage "$Name-after-f11" | Out-Null
        Save-InteractionState "$Name-after-f11"
    } catch {
        $diagnostics.error = $_.ToString()
    } finally {
        $diagnostics | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/$Name-shortcuts.json"
    }
}

function Test-NativeVideoPointerControls {
    $volume = Find-VisibleAppControl 'VolumeSlider'
    if ($null -eq $volume) { throw 'The volume control is unavailable before the native pointer checks.' }
    $range = $volume.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
    $savedVolume = $range.Current.Value
    $range.SetValue(40)
    Wait-For -Description 'volume 40 before the native wheel check' -Condition { $range.Current.Value -eq 40 }
    Move-PointerInVideo -Horizontal 0.5 -Vertical 0.4
    Assert-ApplicationForeground
    [NoPlayerSmokeWindow]::Wheel(120)
    Wait-For -Description 'the wheel over native video raising volume by five' -Condition { $range.Current.Value -eq 45 }
    Assert-ApplicationForeground
    [NoPlayerSmokeWindow]::Wheel(-120)
    Wait-For -Description 'the wheel over native video lowering volume by five' -Condition { $range.Current.Value -eq 40 }
    $range.SetValue($savedVolume)
    Set-TestPlaybackMuted
    $result.checks.Add('The native video wheel raises and lowers volume by five.')

    foreach ($location in @('center', 'left-edge')) {
        $rect = [NoPlayerSmokeWindow+Rect]::new()
        if (-not [NoPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref]$rect)) {
            throw 'Cannot locate the normal window for the double-click check.'
        }
        $x = if ($location -eq 'center') {
            [int]($rect.Left + ($rect.Right - $rect.Left) * 0.5)
        } else { $rect.Left + 14 }
        $y = [int]($rect.Top + ($rect.Bottom - $rect.Top) * 0.4)
        Assert-ApplicationForeground
        [NoPlayerSmokeWindow]::DoubleClickAt($x, $y)
        $result.nativeInput.Add([ordered]@{action='double-click';location=$location;x=$x;y=$y;utc=[DateTimeOffset]::UtcNow.ToString('o')})
        Wait-For -Description "double-clicking the video $location to enter full screen" -Condition {
            $button = Find-VisibleAppControl 'FullscreenButton'
            $null -ne $button -and
                $button.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq
                    [Windows.Automation.ToggleState]::On
        }
        Move-PointerInVideo -Horizontal 0.5 -Vertical 0.4
        $point = [NoPlayerSmokeWindow+Point]::new()
        if (-not [NoPlayerSmokeWindow]::GetCursorPos([ref]$point)) { throw 'Cannot locate the full-screen pointer.' }
        Assert-ApplicationForeground
        [NoPlayerSmokeWindow]::DoubleClickAt($point.X, $point.Y)
        Wait-For -Description 'double-clicking full-screen video to restore the normal window' -Condition {
            $button = Find-VisibleAppControl 'FullscreenButton'
            $null -ne $button -and
                $button.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq
                    [Windows.Automation.ToggleState]::Off
        }
        Save-InteractionState ("double-click-" + $location)
    }
    $result.checks.Add('Double-clicking the video center and left edge enters full screen; double-clicking again leaves it.')
}

function Confirm-PackageProvenance {
    param([string] $ApplicationDll)
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($ApplicationDll).ProductVersion
    $result.provenance.packageProductVersion = $version
    if ($version -match '\+([0-9a-f]{40})(?:\.|$)') { $result.provenance.packageCommit = $Matches[1] }
    if ($ExpectedPackageCommit -and $result.provenance.packageCommit -cne $ExpectedPackageCommit) {
        throw "The package commit does not match its source run: expected $ExpectedPackageCommit; found $version."
    }
    $checksumFile = "$PackagePath.sha256"
    if (-not (Test-Path -LiteralPath $checksumFile)) { throw 'The package SHA-256 file is missing.' }
    $checksum = (Get-Content -LiteralPath $checksumFile -Raw).Trim()
    if ($checksum -notmatch '^([0-9a-fA-F]{64})  (.+)$' -or
        $Matches[1].ToLowerInvariant() -cne $result.provenance.packageSha256 -or
        $Matches[2] -cne [IO.Path]::GetFileName($PackagePath)) {
        throw 'The package bytes or name do not match the accompanying SHA-256 file.'
    }
    $result.provenance | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/package-provenance.json"
}
