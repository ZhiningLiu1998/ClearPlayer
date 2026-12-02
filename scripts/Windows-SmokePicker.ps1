function Get-NativePickerControls {
    param([IntPtr] $Handle)
    foreach ($child in @($Handle) + [LarryPlayerSmokeWindow]::ChildWindows($Handle)) {
        $owner = [uint32]0
        [LarryPlayerSmokeWindow]::GetWindowThreadProcessId($child, [ref] $owner) | Out-Null
        [pscustomobject]@{
            WindowHandle = $child.ToInt64()
            ParentHandle = [LarryPlayerSmokeWindow]::GetParent($child).ToInt64()
            Id = [LarryPlayerSmokeWindow]::GetDlgCtrlID($child)
            ProcessId = $owner
            ClassName = [LarryPlayerSmokeWindow]::WindowClass($child)
            Enabled = [LarryPlayerSmokeWindow]::IsWindowEnabled($child)
            Visible = [LarryPlayerSmokeWindow]::IsWindowVisible($child)
        }
    }
}

function Find-NativePickerFields {
    param([object[]] $Controls, [int] $ApplicationProcessId)
    $byHandle = @{}
    foreach ($control in $Controls) { $byHandle[[long]$control.WindowHandle] = $control }
    $fields = @(
        foreach ($control in $Controls) {
            if ($control.ClassName -ne 'Edit' -or -not $control.Enabled -or -not $control.Visible -or
                $control.ProcessId -ne $ApplicationProcessId) { continue }
            $ancestor = $control
            while ($null -ne $ancestor) {
                # Native common-dialog filename controls: cmb13 and edt1.
                if ($ancestor.Id -in 1148, 1152) { $control; break }
                $ancestor = $byHandle[[long]$ancestor.ParentHandle]
            }
        }
    )
    $accept = @($Controls | Where-Object {
        $_.Id -eq 1 -and $_.ClassName -eq 'Button' -and $_.Enabled -and $_.Visible -and
            $_.ProcessId -eq $ApplicationProcessId
    })
    $cancel = @($Controls | Where-Object {
        $_.Id -eq 2 -and $_.ClassName -eq 'Button' -and $_.Enabled -and $_.Visible -and
            $_.ProcessId -eq $ApplicationProcessId
    })
    if ($fields.Count -gt 1 -or $accept.Count -gt 1 -or $cancel.Count -gt 1) {
        throw 'The native file picker controls are ambiguous.'
    }
    if ($fields.Count -eq 1 -and $accept.Count -eq 1 -and $cancel.Count -eq 1) {
        return [pscustomobject]@{ Field = $fields[0]; Accept = $accept[0]; Cancel = $cancel[0] }
    }
    return $null
}

function Open-NativeMediaPicker {
    param([string] $Name, [switch] $UseKeyboard)
    if ($UseKeyboard) {
        Focus-Application
        Initialize-WindowGeometryProbe
        [ClearWindowGeometryProbe]::KeyChord($process.MainWindowHandle, 0x11, 0x4F)
        $result.nativeInput.Add([ordered]@{
            action = 'key-chord'; name = 'Ctrl+O'; utc = [DateTimeOffset]::UtcNow.ToString('o')
        })
    } else {
        Click-AppControl 'OpenButton'
    }
    $pickerDialogCondition = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id),
        [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Window)
    )
    Wait-For -Description 'the native Open files dialog' -Condition {
        $script:pickerDialog = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $pickerDialogCondition)
        $null -ne $script:pickerDialog -and $script:pickerDialog.Current.NativeWindowHandle -ne 0
    }
    $handle = [IntPtr]$pickerDialog.Current.NativeWindowHandle
    Wait-For -Description 'the native filename, Open and Cancel controls' -Condition {
        $null -ne (Find-NativePickerFields (Get-NativePickerControls $handle) $process.Id)
    }
    $controls = @(Get-NativePickerControls $handle)
    $controls | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/$Name-native-controls.json"
    $fields = Find-NativePickerFields $controls $process.Id
    $record = [ordered]@{
        name = $Name
        title = $pickerDialog.Current.Name
        className = $pickerDialog.Current.ClassName
        processId = $pickerDialog.Current.ProcessId
        windowHandle = $handle.ToInt64()
        requestedPath = $null
        selectedPath = $null
        field = $fields.Field
        accept = $fields.Accept
        cancel = $fields.Cancel
    }
    $result.filePicker.dialogs.Add($record)
    Wait-For -Description 'the native file dialog foreground window' -Seconds 5 -Condition {
        [LarryPlayerSmokeWindow]::GetForegroundWindow() -eq $handle
    }
    Save-WindowImage "$Name-open" -Handle $handle | Out-Null
    return [pscustomobject]@{ Handle = $handle; Fields = $fields; Record = $record }
}

function Click-NativePickerButton {
    param([object] $Picker, [object] $Button, [string] $Action)
    if ([LarryPlayerSmokeWindow]::GetForegroundWindow() -ne $Picker.Handle) {
        throw 'The native file dialog lost foreground before its button was clicked.'
    }
    if (-not [LarryPlayerSmokeWindow]::PostMessage([IntPtr]$Button.WindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)) {
        throw "The native file dialog rejected $Action."
    }
    $result.nativeInput.Add([ordered]@{
        action = 'native-dialog-button'
        name = $Action
        windowHandle = $Button.WindowHandle
        controlId = $Button.Id
        message = 'BM_CLICK'
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
    Wait-For -Description "the native file dialog closing after $Action" -Condition {
        -not [LarryPlayerSmokeWindow]::IsWindow($Picker.Handle)
    }
}

function Invoke-FilePickerJourney {
    param([string] $FixturePath)
    $result.filePicker = [ordered]@{
        status = 'running'
        cancelVerified = $false
        dialogs = [Collections.Generic.List[object]]::new()
    }
    try {
        Wait-For -Description 'the usable empty-state Open files button' -Condition {
            $button = Find-VisibleAppControl 'OpenButton'
            $null -ne $button -and $button.Current.IsEnabled
        }
        $initialTitle = $window.Current.Name
        if ($initialTitle -cne 'LarryPlayer') { throw "The app did not start empty: $initialTitle" }
        Save-WindowImage 'picker-empty-start' | Out-Null
        $cancelPicker = Open-NativeMediaPicker 'picker-cancel'
        Click-NativePickerButton $cancelPicker $cancelPicker.Fields.Cancel 'Cancel'
        Focus-Application
        Wait-For -Description 'the usable empty state after cancellation' -Condition {
            $open = Find-VisibleAppControl 'OpenButton'
            $play = Find-VisibleAppControl 'PlayPauseButton'
            $null -ne $open -and $open.Current.IsEnabled -and
                $null -ne $play -and -not $play.Current.IsEnabled -and $window.Current.Name -ceq $initialTitle
        }
        $result.filePicker.cancelVerified = $true
        Save-WindowImage 'picker-empty-after-cancel' | Out-Null
        $result.checks.Add('The empty-state Open files button opens the native picker; Cancel preserves a usable empty window.')

        $mediaDirectory = Join-Path $temporary 'Media files 视频'
        New-Item -ItemType Directory -Force -Path $mediaDirectory | Out-Null
        $mediaPath = Join-Path $mediaDirectory 'Chosen clip 视频.mp4'
        Copy-Item -LiteralPath $FixturePath -Destination $mediaPath
        $selection = Open-NativeMediaPicker 'picker-select'
        $selection.Record.requestedPath = $mediaPath
        $field = [IntPtr]$selection.Fields.Field.WindowHandle
        [LarryPlayerSmokeWindow]::SetControlText($field, $mediaPath)
        $selection.Record.selectedPath = [LarryPlayerSmokeWindow]::GetControlText($field)
        if ($selection.Record.selectedPath -cne $mediaPath) {
            throw 'The native filename field does not contain the requested spaces and Unicode path.'
        }
        $result.nativeInput.Add([ordered]@{
            action = 'native-dialog-filename'
            windowHandle = $field.ToInt64()
            requestedPath = $mediaPath
            readBackPath = $selection.Record.selectedPath
            messages = @('WM_SETTEXT', 'WM_GETTEXT')
            utc = [DateTimeOffset]::UtcNow.ToString('o')
        })
        Save-WindowImage 'picker-selected-path' -Handle $selection.Handle | Out-Null
        Click-NativePickerButton $selection $selection.Fields.Accept 'Open'
        Focus-Application
        $expectedTitle = "$([IO.Path]::GetFileName($mediaPath)) - LarryPlayer"
        Wait-For -Description 'the selected media title' -Condition { $window.Current.Name -ceq $expectedTitle }
        Set-TestPlaybackMuted
        Wait-PlaybackState -Action Pause -Name picker-playing
        Start-Sleep -Milliseconds 700
        $first = Save-WindowImage 'picker-playing-first'
        Start-Sleep -Seconds 2
        $second = Save-WindowImage 'picker-playing-second'
        $colors = @($second | Sort-Object -Unique).Count
        $changed = Compare-VideoSamples $first $second
        if ($colors -lt 32 -or $changed -lt 0.005) {
            throw "The selected video did not render advancing decoded frames (colors=$colors, changed=$changed)."
        }
        $result.filePicker.mediaPath = $mediaPath
        $result.filePicker.windowTitle = $window.Current.Name
        $result.filePicker.videoSampleColors = $colors
        $result.filePicker.playingChangedFraction = $changed
        $result.filePicker.status = 'passed'
        $result.checks.Add('The native picker accepts the exact spaces and Unicode media path; its title and advancing decoded video are visible.')
    } catch {
        $result.filePicker.status = 'failed'
        throw
    }
}
