function Start-DragFixture {
    param([string] $Mode, [string] $Name, [string] $MediaPath, [int] $Top = 20)
    $directory = Join-Path $EvidenceDirectory "drag/$Name"
    New-Item -ItemType Directory -Force $directory | Out-Null
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in @(
        '-NoLogo', '-NoProfile', '-STA', '-File',
        (Join-Path $PSScriptRoot 'Windows-DragFixture.ps1'),
        '-Mode', $Mode, '-EvidenceDirectory', $directory, '-Top', $Top.ToString()
    )) { $start.ArgumentList.Add($argument) }
    if ($MediaPath) {
        $start.ArgumentList.Add('-MediaPath')
        $start.ArgumentList.Add($MediaPath)
    }
    $helperProcess = [Diagnostics.Process]::Start($start)
    $helper = [pscustomobject]@{
        Process = $helperProcess
        Directory = $directory
        Stdout = $helperProcess.StandardOutput.ReadToEndAsync()
        Stderr = $helperProcess.StandardError.ReadToEndAsync()
        Ready = $null
        Completed = $false
    }
    $dragHelpers.Add($helper)
    Wait-For -Description "$Mode drag fixture window" -Condition {
        if (Test-Path "$directory/ready.json") { return $true }
        if ($helperProcess.HasExited) {
            throw "The $Mode drag fixture exited before creating a window (code $($helperProcess.ExitCode))."
        }
        return $false
    }
    $helper.Ready = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText("$directory/ready.json"))
    return $helper
}

function Complete-DragFixture {
    param([object] $Helper)
    if ($Helper.Completed) { return }
    $forced = $false
    if (-not $Helper.Process.HasExited) {
        if ($null -ne $Helper.Ready) {
            [NoPlayerSmokeWindow]::PostMessage([IntPtr]$Helper.Ready.windowHandle, 0x0010,
                [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        } else {
            $Helper.Process.CloseMainWindow() | Out-Null
        }
        if (-not $Helper.Process.WaitForExit(30000)) {
            $forced = $true
            $Helper.Process.Kill($true)
            $Helper.Process.WaitForExit()
        }
    }
    $Helper.Stdout.GetAwaiter().GetResult() | Set-Content "$($Helper.Directory)/stdout.log"
    $Helper.Stderr.GetAwaiter().GetResult() | Set-Content "$($Helper.Directory)/stderr.log"
    [ordered]@{ exitCode = $Helper.Process.ExitCode; forcedExit = $forced } |
        ConvertTo-Json | Set-Content "$($Helper.Directory)/process.json"
    $Helper.Process.Dispose()
    $Helper.Completed = $true
}

function Invoke-NativeFileDrop {
    param([string] $Name, [string] $MediaPath, [int] $TargetX, [int] $TargetY)
    $source = Start-DragFixture -Mode Send -Name "$Name-source" -MediaPath $MediaPath
    $inputLog = [Collections.Generic.List[object]]::new()
    $handle = [IntPtr]$source.Ready.windowHandle
    [NoPlayerSmokeWindow]::SetForegroundWindow($handle) | Out-Null
    Wait-For -Description 'drag source focus' -Seconds 5 -Condition {
        [NoPlayerSmokeWindow]::GetForegroundWindow() -eq $handle
    }
    Save-WindowImage "$Name-source" -Handle $handle | Out-Null
    $startX = [int]$source.Ready.centerX
    $startY = [int]$source.Ready.centerY
    try {
        if (-not [NoPlayerSmokeWindow]::SetCursorPos($startX, $startY)) {
            throw 'Could not move the pointer to the drag source.'
        }
        [NoPlayerSmokeWindow]::LeftButton($true)
        $inputLog.Add([ordered]@{ action = 'left-down'; x = $startX; y = $startY; utc = [DateTimeOffset]::UtcNow.ToString('o') })
        Wait-For -Description 'a native OLE drag session' -Seconds 5 -Condition {
            if (Test-Path "$($source.Directory)/drag-started") { return $true }
            if ($source.Process.HasExited) { throw 'The drag source exited before starting the OLE session.' }
            return $false
        }
        for ($step = 1; $step -le 8; $step++) {
            $x = [int]($startX + ($TargetX - $startX) * $step / 8)
            $y = [int]($startY + ($TargetY - $startY) * $step / 8)
            if (-not [NoPlayerSmokeWindow]::SetCursorPos($x, $y)) { throw 'Native drag pointer movement failed.' }
            $inputLog.Add([ordered]@{ action = 'move'; x = $x; y = $y; utc = [DateTimeOffset]::UtcNow.ToString('o') })
            Start-Sleep -Milliseconds 80
        }
        Start-Sleep -Milliseconds 300
        Save-WindowImage "$Name-drag-over" | Out-Null
    } finally {
        [NoPlayerSmokeWindow]::LeftButton($false)
        $inputLog.Add([ordered]@{ action = 'left-up'; x = $TargetX; y = $TargetY; utc = [DateTimeOffset]::UtcNow.ToString('o') })
        $inputLog | ConvertTo-Json -Depth 5 | Set-Content "$($source.Directory)/native-input.json"
    }
    Wait-For -Description 'the OS file-drop result' -Seconds 60 -Condition {
        if (Test-Path "$($source.Directory)/finished") { return $true }
        if ($source.Process.HasExited) { throw 'The drag source exited without a result.' }
        return $false
    }
    $drop = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText("$($source.Directory)/result.json"))
    Complete-DragFixture $source
    return $drop
}

function Focus-Application {
    [NoPlayerSmokeWindow]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    Wait-For -Description 'application focus' -Seconds 5 -Condition {
        $foregroundProcess = [uint32]0
        [NoPlayerSmokeWindow]::GetWindowThreadProcessId(
            [NoPlayerSmokeWindow]::GetForegroundWindow(), [ref] $foregroundProcess
        ) | Out-Null
        $foregroundProcess -eq $process.Id
    }
}

function Click-AppControl {
    param([string] $AutomationId)
    Focus-Application
    $control = Find-VisibleAppControl $AutomationId
    if ($null -eq $control) { throw "The visible control $AutomationId was not found." }
    $point = $control.GetClickablePoint()
    Assert-ApplicationForeground
    [NoPlayerSmokeWindow]::ClickAt([int]$point.X, [int]$point.Y)
    $result.nativeInput.Add([ordered]@{
        action = 'control-click'
        automationId = $AutomationId
        x = [int]$point.X
        y = [int]$point.Y
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
}

function Get-VisibleTrackMenuItems {
    param([switch] $IncludeElement)
    $processCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id
    )
    $menuCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::MenuItem
    )
    $seen = [Collections.Generic.HashSet[string]]::new()
    $roots = [Windows.Automation.AutomationElement]::RootElement.FindAll(
        [Windows.Automation.TreeScope]::Children, $processCondition
    )
    foreach ($root in $roots) {
        try { $items = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $menuCondition) }
        catch [Windows.Automation.ElementNotAvailableException] { continue }
        foreach ($item in $items) {
            try {
                if ($item.Current.IsOffscreen -or -not $seen.Add([string]::Join('.', [string[]]$item.GetRuntimeId()))) { continue }
                $pattern = $null
                $toggle = if ($item.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref] $pattern)) {
                    ([Windows.Automation.TogglePattern]$pattern).Current.ToggleState.ToString()
                } elseif ($item.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref] $pattern)) {
                    if (([Windows.Automation.SelectionItemPattern]$pattern).Current.IsSelected) { 'On' } else { 'Off' }
                } else { $null }
                $entry = [ordered]@{ name = $item.Current.Name; toggle = $toggle; enabled = $item.Current.IsEnabled }
                if ($IncludeElement) { $entry.element = $item }
                $entry
            } catch [Windows.Automation.ElementNotAvailableException] { }
        }
    }
}

function Select-SubtitleMenuChoice {
    param([string] $Name)
    Click-AppControl 'TracksButton'
    Wait-For -Description 'the subtitle selection menu' -Seconds 5 -Condition {
        @((Get-VisibleTrackMenuItems) | Where-Object name -EQ 'Subtitles').Count -eq 1
    }
    $inSubtitles = $false
    $choices = @(
        foreach ($item in Get-VisibleTrackMenuItems -IncludeElement) {
            if ($item.name -eq 'Subtitles') { $inSubtitles = $true; continue }
            if ($inSubtitles -and $item.name -eq $Name -and $null -ne $item.toggle) { $item }
        }
    )
    if ($choices.Count -ne 1) { throw "Could not find exactly one subtitle option named $Name." }
    $point = $choices[0].element.GetClickablePoint()
    Assert-ApplicationForeground
    [NoPlayerSmokeWindow]::ClickAt([int]$point.X, [int]$point.Y)
    $result.nativeInput.Add([ordered]@{
        action = 'subtitle-menu-click'
        name = $Name
        x = [int]$point.X
        y = [int]$point.Y
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
    Wait-For -Description 'the selected subtitle menu closing' -Seconds 5 -Condition {
        @(Get-VisibleTrackMenuItems).Count -eq 0
    }
}

function Read-SubtitleMenu {
    param([string] $Name)
    Click-AppControl 'TracksButton'
    Wait-For -Description 'the subtitle track menu' -Seconds 5 -Condition {
        @((Get-VisibleTrackMenuItems) | Where-Object name -EQ 'Subtitles').Count -eq 1
    }
    $items = @(Get-VisibleTrackMenuItems)
    $items | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/$Name-menu.json"
    Save-WindowImage $Name | Out-Null
    $inSubtitles = $false
    $subtitles = foreach ($item in $items) {
        if ($item.name -eq 'Subtitles') { $inSubtitles = $true; continue }
        if ($inSubtitles -and $null -ne $item.toggle) { $item }
    }
    Send-ApplicationKey -VirtualKey 0x1B -Name Escape
    Wait-For -Description 'closing the track menu' -Seconds 5 -Condition { @(Get-VisibleTrackMenuItems).Count -eq 0 }
    return @($subtitles)
}
