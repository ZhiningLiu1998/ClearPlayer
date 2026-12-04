Set-StrictMode -Version Latest

function Restart-BackdropPlayer {
    param(
        [string] $Name,
        [bool] $SavedPreference,
        [ValidateSet('ClickEdge', 'EdgeToCenter', 'CenterToEdge')][string] $CloseGesture = 'ClickEdge'
    )
    $previousId = $process.Id
    Close-ApplicationCleanly -Gesture $CloseGesture
    $closeInput = $result.closeInput
    $stdoutTask.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/$Name-previous.stdout.log"
    $stderrTask.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/$Name-previous.stderr.log"
    $process.Dispose()
    if ($PSBoundParameters.ContainsKey('SavedPreference')) {
        Write-BackdropPreferenceFixture -Snapshot $backdropSettingsSnapshot -Preferred $SavedPreference
    }
    $script:process = [Diagnostics.Process]::Start($start)
    $script:stdoutTask = $process.StandardOutput.ReadToEndAsync()
    $script:stderrTask = $process.StandardError.ReadToEndAsync()
    Wait-For -Description 'the restarted window' -Condition {
        $process.Refresh()
        $process.MainWindowHandle -ne [IntPtr]::Zero
    }
    [NoPlayerSmokeWindow]::ShowWindow($process.MainWindowHandle, 9) | Out-Null
    [NoPlayerSmokeWindow]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    $script:window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    Wait-For -Description 'the restarted playback controls' -Condition {
        $null -ne (Find-VisibleAppControl 'PlayPauseButton')
    }
    $result.frostedGlass.restarts.Add(@{
        previousProcess = $previousId; previousExitCode = 0; process = $process.Id; closeInput = $closeInput
    })
}

function Invoke-BackdropPlayerJourney {
    $result.frostedGlass = [ordered]@{
        status = 'running'
        restarts = [Collections.Generic.List[object]]::new()
        playbackSamples = @()
        decodingDroppedFrames = 'not measured; process and compositor activity are recorded separately'
        systemPolicy = $null
        nativeBackdropObserved = $false
        fallbackVerified = $false
        strengthVisible = $false
        available = $false
        fallbackPreferences = @()
    }
    $result.designReview = [ordered]@{ states = [Collections.Generic.List[object]]::new() }
    Initialize-BackdropValidation
    Initialize-DesignDisplay
    Set-DesignWindowSize 980 640
    Save-DesignLayout 'glass-empty-layout'
    Invoke-BackdropComparison -ApplicationProcess $process -EvidenceDirectory "$EvidenceDirectory/backdrop" `
        -SetPreference { param($enabled) Set-BackdropEnabledPreference $window $enabled } `
        -ReadPreference { Get-BackdropEnabledPreference $window } `
        -CanEnable { Test-BackdropAvailable $window } `
        -CaptureWindow { param($name) Save-WindowImage $name | Out-Null }
    $observed = Get-Content "$EvidenceDirectory/backdrop/backdrop.json" -Raw | ConvertFrom-Json
    $available = $observed.status -eq 'passed'
    if (-not $available -and ($observed.status -ne 'unsupported' -or -not $observed.fallbackVerified)) {
        throw 'Neither a native backdrop nor a verified opaque fallback was observed.'
    }
    $result.frostedGlass.status = $observed.status
    $result.frostedGlass.nativeBackdropObserved = $observed.nativeBackdropObserved
    $result.frostedGlass.fallbackVerified = $observed.fallbackVerified
    $result.frostedGlass.strengthVisible = Test-BackdropStrengthPresent $window
    $result.frostedGlass.available = $available
    if ($available) {
        $result.frostedGlass.systemPolicy = Test-BackdropTransparencyPreference -ApplicationProcess $process `
            -AutomationRoot $window -CaptureWindow { param($name) Save-WindowImage $name | Out-Null }
        Set-BackdropEnabledPreference $window $false
        Restart-BackdropPlayer 'saved-off' -CloseGesture EdgeToCenter
        if (Get-BackdropEnabledPreference $window) { throw 'The saved off preference was lost at startup.' }
        Set-BackdropEnabledPreference $window $true
        Restart-BackdropPlayer 'saved-on' -CloseGesture CenterToEdge
        if (-not (Get-BackdropEnabledPreference $window)) { throw 'The saved on preference was lost at startup.' }
    } else {
        Assert-BackdropStrengthUnavailable $window
        $result.frostedGlass.opaqueSurface = Assert-BackdropOpaqueSurface `
            -EvidenceDirectory "$EvidenceDirectory/backdrop" -ExpectedColor '#171717' -Edge bottom -Dpi $observed.dpi
        $result.frostedGlass.limitation = 'Native blur and its on/off performance remain unverified on this desktop.'
        foreach ($preferred in @($false, $true)) {
            $closeGesture = if ($preferred) { 'CenterToEdge' } else { 'EdgeToCenter' }
            Restart-BackdropPlayer "fallback-saved-$preferred" -SavedPreference $preferred -CloseGesture $closeGesture
            if (Test-BackdropAvailable $window) { throw 'The unsupported backdrop became available after a restart.' }
            Send-ApplicationKey -VirtualKey 0x47 -Name G
            $saved = Get-Content -LiteralPath $backdropSettingsSnapshot.path -Raw | ConvertFrom-Json
            if ($saved.frostedGlass -ne $preferred) { throw 'An unavailable backdrop changed the saved choice.' }
            $result.frostedGlass.fallbackPreferences += @{ savedPreference = $preferred; retained = $true }
        }
    }

    # The same portable executable opens real media through its existing native picker.
    Invoke-FilePickerJourney -FixturePath $fixture
    Click-AppControl 'PlaylistButton'
    Save-DesignLayout 'glass-playing-playlist'
    $openedTitle = $window.Current.Name
    $playbackModes = if ($available) { @($false, $true, $true, $false) } else { @($false) }
    foreach ($enabled in $playbackModes) {
        if ($available) { Set-BackdropEnabledPreference $window $enabled }
        $seekControl = Find-VisibleAppControl 'SeekSlider'
        $seekRange = $seekControl.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        $seekRange.SetValue(2000)
        Start-Sleep -Milliseconds 500
        if ($window.Current.Name -ne $openedTitle) { throw 'Switching appearance changed the opened media.' }
        Wait-PlaybackState -Action Pause -Name "glass-playback-$enabled"
        $result.frostedGlass.playbackSamples += Measure-BackdropProcessActivity `
            -ApplicationProcess $process -Frosted $enabled -Workload 'video playback with playlist'
    }
    if ($available) { Set-BackdropEnabledPreference $window $true }
    Click-AppControl 'PlaylistButton'
    foreach ($rateLabel in @('1.25×', '1.5×', '1.75×')) {
        Send-ApplicationKey -VirtualKey 0xDD -Name ']'
        Wait-For -Description "playback speed $rateLabel" -Condition {
            (Find-VisibleAppControl 'SpeedText').Current.Name -eq $rateLabel
        }
    }
    foreach ($size in @(@(780, 500), @(600, 380), @(620, 380), @(640, 380), @(480, 320))) {
        Set-DesignWindowSize $size[0] $size[1] -Minimum:($size[0] -eq 480)
        $sizeName = if ($size[0] -eq 480) { 'glass-size-minimum' } else { "glass-size-$($size[0])" }
        Save-DesignLayout $sizeName -RequireUtilityGap
    }
    Set-DesignWindowSize 980 640
    if ($available) {
        Send-ApplicationKey -VirtualKey 0x47 -Name G
        Wait-For -Description 'G turning the backdrop off' -Condition { -not (Get-BackdropEnabledPreference $window) }
        Send-ApplicationKey -VirtualKey 0x47 -Name G
        Wait-For -Description 'G restoring the backdrop' -Condition { Get-BackdropEnabledPreference $window }
    }
    Click-AppControl 'FullscreenButton'
    Start-Sleep -Milliseconds 400
    Save-WindowImage 'glass-fullscreen' | Out-Null
    Send-ApplicationKey 0x1B 'Escape'
    Wait-For -Description 'the playback controls after fullscreen' -Condition {
        $control = Find-VisibleAppControl 'FullscreenButton'
        $null -ne $control -and ([Windows.Automation.TogglePattern]$control.GetCurrentPattern(
            [Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState -eq [Windows.Automation.ToggleState]::Off
    }
    if ($available -and -not (Get-BackdropEnabledPreference $window)) { throw 'Fullscreen discarded the preferred backdrop.' }
    Save-DesignLayout 'glass-after-fullscreen'
    $result.frostedGlass.layoutStates = $result.designReview.states.ToArray()
    Restart-BackdropPlayer 'glass-design-review'
    try {
        [ClearBackdropFixture]::StartBehind($process.MainWindowHandle)
        Invoke-DesignReviewJourney -ReuseDisplay
    } finally {
        [ClearBackdropFixture]::Stop()
    }
    if ($available) {
        $result.checks.Add('Native backdrop changes behind-window content, turns fully opaque when off, persists both choices, and preserves playback.')
    } else {
        $result.checks.Add('Opaque fallback blocks changing behind-window content, preserves saved choices and playback; native blur is unverified.')
    }
}
