Set-StrictMode -Version Latest

function Restart-BackdropPlayer {
    param([string] $Name)
    $previousId = $process.Id
    Close-ApplicationCleanly
    $stdoutTask.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/$Name-previous.stdout.log"
    $stderrTask.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/$Name-previous.stderr.log"
    $process.Dispose()
    $script:process = [Diagnostics.Process]::Start($start)
    $script:stdoutTask = $process.StandardOutput.ReadToEndAsync()
    $script:stderrTask = $process.StandardError.ReadToEndAsync()
    Wait-For -Description 'the restarted window' -Condition {
        $process.Refresh()
        $process.MainWindowHandle -ne [IntPtr]::Zero
    }
    [ClearPlayerSmokeWindow]::ShowWindow($process.MainWindowHandle, 9) | Out-Null
    [ClearPlayerSmokeWindow]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    $script:window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    Wait-For -Description 'the restarted appearance control' -Condition {
        $null -ne (Find-VisibleAppControl 'FrostedGlassButton')
    }
    $result.frostedGlass.restarts.Add(@{ previousProcess = $previousId; previousExitCode = 0; process = $process.Id })
}

function Invoke-BackdropPlayerJourney {
    $result.frostedGlass = [ordered]@{
        status = 'running'
        restarts = [Collections.Generic.List[object]]::new()
        playbackSamples = @()
        decodingDroppedFrames = 'not measured; process and compositor activity are recorded separately'
        systemPolicy = $null
    }
    $result.designReview = [ordered]@{ states = [Collections.Generic.List[object]]::new() }
    Initialize-BackdropValidation
    Initialize-DesignDisplay
    Set-DesignWindowSize 980 640
    Save-DesignLayout 'glass-empty-layout'
    Invoke-BackdropComparison -ApplicationProcess $process -EvidenceDirectory "$EvidenceDirectory/backdrop" `
        -SetPreference { param($enabled) Set-BackdropToggle $window $enabled } `
        -ReadPreference { Get-BackdropToggleState $window } `
        -CanEnable { Test-BackdropAvailable $window } `
        -CaptureWindow { param($name) Save-WindowImage $name | Out-Null }
    $observed = Get-Content "$EvidenceDirectory/backdrop/backdrop.json" -Raw | ConvertFrom-Json
    if ($observed.status -ne 'passed') {
        $result.frostedGlass.status = 'unverified'
        throw 'This desktop cannot verify native frosted glass; see backdrop.json for its fallback evidence.'
    }
    $result.frostedGlass.systemPolicy = Test-BackdropTransparencyPreference -ApplicationProcess $process `
        -AutomationRoot $window -CaptureWindow { param($name) Save-WindowImage $name | Out-Null }

    Set-BackdropToggle $window $false
    Restart-BackdropPlayer 'saved-off'
    if (Get-BackdropToggleState $window) { throw 'The saved off preference was lost at startup.' }
    Set-BackdropToggle $window $true
    Restart-BackdropPlayer 'saved-on'
    if (-not (Get-BackdropToggleState $window)) { throw 'The saved on preference was lost at startup.' }

    # The same portable executable opens real media through its existing native picker.
    Invoke-FilePickerJourney -FixturePath $fixture
    Click-AppControl 'PlaylistButton'
    Save-DesignLayout 'glass-playing-playlist'
    $openedTitle = $window.Current.Name
    foreach ($enabled in @($false, $true, $true, $false)) {
        Set-BackdropToggle $window $enabled
        $seekControl = Find-VisibleAppControl 'SeekSlider'
        $seekRange = $seekControl.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        $seekRange.SetValue(2000)
        Start-Sleep -Milliseconds 500
        if ($window.Current.Name -ne $openedTitle) { throw 'Switching appearance changed the opened media.' }
        Wait-PlaybackState -Action Pause -Name "glass-playback-$enabled"
        $result.frostedGlass.playbackSamples += Measure-BackdropProcessActivity `
            -ApplicationProcess $process -Frosted $enabled -Workload 'video playback with playlist'
    }
    Set-BackdropToggle $window $true
    Click-AppControl 'PlaylistButton'
    foreach ($rateLabel in @('1.25×', '1.5×', '1.75×')) {
        Send-ApplicationKey -VirtualKey 0xDD -Name ']'
        Wait-For -Description "playback speed $rateLabel" -Condition {
            (Find-VisibleAppControl 'SpeedText').Current.Name -eq $rateLabel
        }
    }
    foreach ($size in @(@(780, 500), @(600, 380), @(620, 380), @(640, 380), @(480, 320))) {
        Set-DesignWindowSize $size[0] $size[1]
        Save-DesignLayout "glass-size-$($size[0])" -RequireUtilityGap:($size[0] -ge 600)
    }
    Set-DesignWindowSize 980 640
    Send-ApplicationKey -VirtualKey 0x47 -Name G
    Wait-For -Description 'G turning the backdrop off' -Condition { -not (Get-BackdropToggleState $window) }
    Send-ApplicationKey -VirtualKey 0x47 -Name G
    Wait-For -Description 'G restoring the backdrop' -Condition { Get-BackdropToggleState $window }
    Click-AppControl 'FullscreenButton'
    Start-Sleep -Milliseconds 400
    Save-WindowImage 'glass-fullscreen' | Out-Null
    Send-ApplicationKey 0x1B 'Escape'
    Wait-For -Description 'the appearance control after fullscreen' -Condition {
        $null -ne (Find-VisibleAppControl 'FrostedGlassButton')
    }
    if (-not (Get-BackdropToggleState $window)) { throw 'Fullscreen discarded the preferred backdrop.' }
    Save-DesignLayout 'glass-after-fullscreen'
    $result.frostedGlass.layoutStates = $result.designReview.states.ToArray()
    Restart-BackdropPlayer 'glass-design-review'
    try {
        [ClearBackdropFixture]::StartBehind($process.MainWindowHandle)
        Invoke-DesignReviewJourney -ReuseDisplay
    } finally {
        [ClearBackdropFixture]::Stop()
    }
    $result.frostedGlass.status = 'passed'
    $result.checks.Add('Native backdrop changes behind-window content, turns fully opaque when off, persists both choices, and preserves playback.')
}
