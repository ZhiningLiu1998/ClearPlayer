$script:originalDesignDisplay = $null
$script:designDisplayChanged = $false

function Initialize-DesignDisplay {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class LarryPlayerDesignDisplay
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPixel, Width, Height, DisplayFlags, Frequency;
        public uint ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2;
        public uint PanningWidth, PanningHeight;
    }
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int index, ref Mode mode);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettings(string device, ref Mode mode,
        IntPtr window, uint flags, IntPtr parameter);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    private static Mode Empty() => new Mode { Size = (ushort)Marshal.SizeOf<Mode>() };
    public static Mode Current()
    {
        var mode = Empty();
        if (!EnumDisplaySettings(null, -1, ref mode))
            throw new InvalidOperationException("Cannot read the current display mode.");
        return mode;
    }
    public static Mode[] Available()
    {
        var modes = new List<Mode>();
        for (int index = 0; ; index++)
        {
            var mode = Empty();
            if (!EnumDisplaySettings(null, index, ref mode)) break;
            modes.Add(mode);
        }
        return modes.ToArray();
    }
    public static int Apply(Mode mode, uint flags)
    {
        // Only resolution and color depth; no registry update, DPI, orientation or refresh change.
        mode.Fields = 0x001C0000;
        return ChangeDisplaySettings(null, ref mode, IntPtr.Zero, flags, IntPtr.Zero);
    }
}
'@
    $script:originalDesignDisplay = [LarryPlayerDesignDisplay]::Current()
    $result.designReview.display = [ordered]@{
        originalWidth = $originalDesignDisplay.Width
        originalHeight = $originalDesignDisplay.Height
        width = $originalDesignDisplay.Width
        height = $originalDesignDisplay.Height
        dpi = [LarryPlayerDesignDisplay]::GetDpiForWindow($process.MainWindowHandle)
        changed = $false
        restored = $false
    }
    if ($originalDesignDisplay.Width -ge 1600 -and $originalDesignDisplay.Height -ge 900) { return }
    if ($env:GITHUB_ACTIONS -ne 'true') {
        throw 'The design gallery needs a desktop of at least 1600 × 900; it only adjusts disposable GitHub runners automatically.'
    }
    $modes = @([LarryPlayerDesignDisplay]::Available())
    $modes | Select-Object Width, Height, BitsPerPixel, Frequency |
        ConvertTo-Json | Set-Content "$EvidenceDirectory/design-display-modes.json"
    $candidate = $modes |
        Where-Object { $_.Width -ge 1600 -and $_.Height -ge 900 -and $_.BitsPerPixel -ge 32 } |
        Sort-Object { $_.Width * $_.Height } | Select-Object -First 1
    if ($null -eq $candidate) { throw 'The runner exposes no supported display mode large enough for the wide-window review.' }
    $testResult = [LarryPlayerDesignDisplay]::Apply($candidate, 2)
    if ($testResult -ne 0) { throw "The display driver rejected the supported mode test: $testResult." }
    $applyResult = [LarryPlayerDesignDisplay]::Apply($candidate, 0)
    if ($applyResult -ne 0) { throw "The temporary display mode could not be applied: $applyResult." }
    $script:designDisplayChanged = $true
    $result.designReview.display.changed = $true
    $result.designReview.display.width = $candidate.Width
    $result.designReview.display.height = $candidate.Height
    Start-Sleep -Milliseconds 500
}

function Restore-DesignDisplay {
    if (-not $script:designDisplayChanged) { return }
    $restoreResult = [LarryPlayerDesignDisplay]::Apply($script:originalDesignDisplay, 0)
    $result.designReview.display.restoreResult = $restoreResult
    $result.designReview.display.restored = $restoreResult -eq 0
    if ($restoreResult -ne 0) { throw "Could not restore the runner's original display mode: $restoreResult." }
    $script:designDisplayChanged = $false
}

function Set-DesignWindowSize {
    param([int] $Width, [int] $Height, [switch] $Minimum)
    $outer = [LarryPlayerSmokeWindow+Rect]::new()
    $client = [LarryPlayerSmokeWindow+Rect]::new()
    if (-not [LarryPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $outer) -or
        -not [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $client)) {
        throw 'Cannot measure the window before resizing it.'
    }
    $frameWidth = $outer.Right - $outer.Left - $client.Right
    $frameHeight = $outer.Bottom - $outer.Top - $client.Bottom
    $expectedWidth = $Width
    $expectedHeight = $Height
    $systemFrame = $null
    if ($Minimum) {
        Initialize-WindowGeometryProbe
        $systemFrame = ([ClearWindowGeometryProbe]::Read($process.MainWindowHandle)).SystemFrame
        # Avalonia 11.3.23 adds the native frame to its minimum tracking size even with an extended client area.
        $expectedWidth += [Math]::Max(0, $systemFrame.Right - $systemFrame.Left - $frameWidth)
        $expectedHeight += [Math]::Max(0, $systemFrame.Bottom - $systemFrame.Top - $frameHeight)
    }
    if (-not [LarryPlayerSmokeWindow]::SetWindowPos(
        $process.MainWindowHandle, [IntPtr]::Zero, 24, 24,
        ($Width + $frameWidth), ($Height + $frameHeight), 0x0004)) {
        throw 'Cannot resize the application for design review.'
    }
    $sizeRecord = [ordered]@{
        requestedClient = @{ width = $Width; height = $Height }
        minimum = [bool] $Minimum
        measuredNonClient = @{ width = $frameWidth; height = $frameHeight }
        systemFrame = $systemFrame
        expectedClient = @{ width = $expectedWidth; height = $expectedHeight }
        status = 'running'
    }
    try {
        Wait-For -Description "a $expectedWidth by $expectedHeight client area (requested $Width by $Height)" -Condition {
            $current = [LarryPlayerSmokeWindow+Rect]::new()
            [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $current) -and
                $current.Right -eq $expectedWidth -and $current.Bottom -eq $expectedHeight
        }
        $sizeRecord.status = 'passed'
    } catch {
        $sizeRecord.status = 'failed'
        $sizeRecord['error'] = $_.Exception.Message
        throw
    } finally {
        $current = [LarryPlayerSmokeWindow+Rect]::new()
        if ([LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $current)) {
            $sizeRecord['actualClient'] = @{ width = $current.Right; height = $current.Bottom }
        }
        if (-not (Get-Variable -Name designSizeRequests -Scope Script -ErrorAction SilentlyContinue)) {
            $script:designSizeRequests = [Collections.Generic.List[object]]::new()
        }
        $script:designSizeRequests.Add($sizeRecord)
        $script:designSizeRequests | ConvertTo-Json -Depth 6 |
            Set-Content (Join-Path $EvidenceDirectory 'window-size-requests.json') -Encoding utf8
    }
    Start-Sleep -Milliseconds 250
}

function Save-DesignLayout {
    param([string] $Name, [switch] $RequireUtilityGap, [switch] $Simplified)
    if (('ClearBackdropFixture' -as [type]) -and [ClearBackdropFixture]::IsRunning) {
        [ClearBackdropFixture]::PlaceBehind($process.MainWindowHandle)
        Start-Sleep -Milliseconds 100
    }
    $rect = [LarryPlayerSmokeWindow+Rect]::new()
    if (-not [LarryPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $rect)) {
        throw 'Cannot measure the application window.'
    }
    $client = [LarryPlayerSmokeWindow+Rect]::new()
    $clientOrigin = [LarryPlayerSmokeWindow+Point]::new()
    if (-not [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $client) -or
        -not [LarryPlayerSmokeWindow]::ClientToScreen($process.MainWindowHandle, [ref] $clientOrigin)) {
        throw 'Cannot measure the application client area.'
    }
    $controls = @(
        foreach ($id in @(
            'PreviousButton', 'PlayPauseButton', 'NextButton', 'MuteButton', 'VolumeSlider',
            'SeekSlider', 'SpeedButton', 'TracksButton', 'PlaylistButton', 'SettingsButton', 'CompactButton',
            'FullscreenButton', 'MoreButton', 'TimeText', 'DurationText'
        )) {
            $control = Find-VisibleAppControl $id
            if ($null -eq $control) { continue }
            $bounds = $control.Current.BoundingRectangle
            [pscustomobject]@{
                id = $id; name = $control.Current.Name; enabled = $control.Current.IsEnabled
                hasKeyboardFocus = $control.Current.HasKeyboardFocus
                x = $bounds.X; y = $bounds.Y; width = $bounds.Width; height = $bounds.Height
            }
        }
    )
    $play = @($controls | Where-Object id -eq 'PlayPauseButton')
    if ($play.Count -ne 1) { throw 'The centered playback button is not visible.' }
    $settings = @($controls | Where-Object id -eq 'SettingsButton')
    if (-not $Simplified -and $settings.Count -ne 1) {
        throw "Settings is not reachable in the normal window in $Name."
    }
    if ($Simplified -and $settings.Count -ne 0) {
        throw "Settings remains visible in mini or full-screen mode in $Name."
    }
    $offset = [Math]::Abs(
        ($play[0].x + $play[0].width / 2) - ($clientOrigin.X + $client.Right / 2))
    $next = @($controls | Where-Object id -eq 'NextButton')
    $speed = @($controls | Where-Object id -eq 'SpeedButton')
    $utilityGap = if ($next.Count -eq 1 -and $speed.Count -eq 1) {
        $speed[0].x - ($next[0].x + $next[0].width)
    } else { $null }
    $record = [ordered]@{
        screenshot = "$Name.png"
        title = $window.Current.Name
        window = @{ left = $rect.Left; top = $rect.Top; right = $rect.Right; bottom = $rect.Bottom }
        client = @{ x = $clientOrigin.X; y = $clientOrigin.Y; width = $client.Right; height = $client.Bottom }
        dpi = [LarryPlayerDesignDisplay]::GetDpiForWindow($process.MainWindowHandle)
        playbackCenterOffsetPixels = $offset
        utilityGapPixels = $utilityGap
        controls = $controls
    }
    $record | ConvertTo-Json -Depth 5 | Set-Content "$EvidenceDirectory/$Name-layout.json"
    Save-WindowImage $Name | Out-Null
    if ($offset -gt 1.01) { throw "Playback is $offset pixels away from the window center in $Name." }
    if (($null -ne $utilityGap -and $utilityGap -lt 7.99) -or
        ($RequireUtilityGap -and $null -eq $utilityGap)) {
        throw "The playback and utility groups are only $utilityGap pixels apart in $Name."
    }
    $previous = @($controls | Where-Object id -eq 'PreviousButton')
    if ($previous.Count -eq 1 -and $next.Count -eq 1) {
        $midpoint = ($previous[0].x + $previous[0].width / 2 + $next[0].x + $next[0].width / 2) / 2
        if ([Math]::Abs($midpoint - ($play[0].x + $play[0].width / 2)) -gt 1.01) {
            throw "Previous and next are not symmetric about playback in $Name."
        }
    }
    $seek = @($controls | Where-Object id -eq 'SeekSlider')
    if ($seek.Count -eq 1 -and
        [Math]::Abs(($seek[0].x + $seek[0].width / 2) - ($clientOrigin.X + $client.Right / 2)) -gt 1.01) {
        throw "The seek slider is not centered in $Name."
    }
    for ($first = 0; $first -lt $controls.Count; $first++) {
        $a = $controls[$first]
        if ($a.width -le 0 -or $a.height -le 0 -or $a.x -lt $rect.Left -or $a.y -lt $rect.Top -or
            $a.x + $a.width -gt $rect.Right -or $a.y + $a.height -gt $rect.Bottom) {
            throw "Control $($a.id) has unusable bounds in $Name."
        }
        for ($second = $first + 1; $second -lt $controls.Count; $second++) {
            $b = $controls[$second]
            $overlapX = [Math]::Min($a.x + $a.width, $b.x + $b.width) - [Math]::Max($a.x, $b.x)
            $overlapY = [Math]::Min($a.y + $a.height, $b.y + $b.height) - [Math]::Max($a.y, $b.y)
            if ($overlapX -gt 0.5 -and $overlapY -gt 0.5) {
                throw "Controls $($a.id) and $($b.id) overlap in $Name."
            }
        }
    }
    $result.designReview.states.Add($record)
}

function Get-DesignPlaylistItems {
    $playlist = Find-VisibleAppControl 'PlaylistList'
    if ($null -eq $playlist) { throw 'The playlist must be open for this capture.' }
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty,
        [Windows.Automation.ControlType]::ListItem)
    return @($playlist.FindAll([Windows.Automation.TreeScope]::Descendants, $condition))
}

function Save-DesignPlaylistScrollbars {
    param([string] $MediaPath)
    $directory = Join-Path $temporary 'Long playlist'
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $paths = @(
        foreach ($index in 1..32) {
            $path = Join-Path $directory ('Sintel scene {0:00}.mp4' -f $index)
            New-Item -ItemType HardLink -Path $path -Value $MediaPath | Out-Null
            $path
        }
    )
    $selection = Open-NativeMediaPicker 'design-long-playlist-picker' -UseKeyboard
    $quotedPaths = ($paths | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $selection.Record.requestedPath = $quotedPaths
    $field = [IntPtr]$selection.Fields.Field.WindowHandle
    [LarryPlayerSmokeWindow]::SetControlText($field, $quotedPaths)
    $selection.Record.selectedPath = [LarryPlayerSmokeWindow]::GetControlText($field)
    if ($selection.Record.selectedPath -cne $quotedPaths) {
        throw 'The native picker did not retain the complete multi-file selection.'
    }
    Click-NativePickerButton $selection $selection.Fields.Accept 'Open'
    Focus-Application
    Wait-For -Description 'the first item in the long playlist' -Condition {
        $window.Current.Name -ceq 'Sintel scene 01.mp4 - LarryPlayer'
    }
    Wait-PlaybackState -Action Pause -Name design-long-playlist-playing
    Click-AppControl 'PlayPauseButton'
    Wait-PlaybackState -Action Play -Name design-long-playlist-paused
    Click-AppControl 'PlaylistButton'
    $scrollCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty,
        [Windows.Automation.ControlType]::ScrollBar)
    $script:designScrollbar = $null
    Wait-For -Description 'the long playlist vertical scrollbar' -Condition {
        $list = Find-VisibleAppControl 'PlaylistList'
        if ($null -eq $list) { return $false }
        $bars = @($list.FindAll([Windows.Automation.TreeScope]::Descendants, $scrollCondition) |
            Where-Object {
                -not $_.Current.IsOffscreen -and
                $_.Current.BoundingRectangle.Height -gt 100 -and
                $_.Current.BoundingRectangle.Height -gt $_.Current.BoundingRectangle.Width
            })
        if ($bars.Count -ne 1) { return $false }
        $script:designScrollbar = $bars[0]
        return $true
    }
    Move-PointerInVideo -Horizontal 0.15 -Vertical 0.2
    Start-Sleep -Milliseconds 700
    Save-DesignLayout 'design-09b-playlist-scrollbar-collapsed'
    $bar = $designScrollbar.Current.BoundingRectangle
    [LarryPlayerSmokeWindow]::SetCursorPos(
        [int]($bar.X + $bar.Width / 2), [int]($bar.Y + $bar.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 700
    Save-WindowImage 'design-09c-playlist-scrollbar-expanded' | Out-Null
    [ordered]@{
        fixtureCount = $paths.Count
        source = 'Native Ctrl+O picker with 32 actual media files.'
        scrollbar = @{ x = $bar.X; y = $bar.Y; width = $bar.Width; height = $bar.Height }
        collapsedScreenshot = 'design-09b-playlist-scrollbar-collapsed.png'
        expandedScreenshot = 'design-09c-playlist-scrollbar-expanded.png'
    } | ConvertTo-Json -Depth 4 | Set-Content "$EvidenceDirectory/design-playlist-scrollbars.json"
    $result.designReview.playlistScrollbarInput = Test-NativeScrollbarInput `
        -ApplicationProcess $process -Scrollbar $designScrollbar `
        -EvidenceDirectory $EvidenceDirectory -Name 'design-playlist-scrollbar-input'
    Move-PointerInVideo -Horizontal 0.15 -Vertical 0.2
    Click-AppControl 'PlaylistButton'
    $result.checks.Add('The native multi-file picker opens a long playlist; the full scrollbar takes input and a real edge click scrolls without resizing the window.')
}

function Invoke-DesignReviewJourney {
    param([switch] $ReuseDisplay)
    $existingDisplay = if ($ReuseDisplay) { $result.designReview.display } else { $null }
    $result.designReview = [ordered]@{
        status = 'running'
        states = [Collections.Generic.List[object]]::new()
        nativeWindowFailures = [Collections.Generic.List[object]]::new()
        visualVerdict = 'Independent review of the captured images is required.'
    }
    if ($ReuseDisplay) { $result.designReview.display = $existingDisplay }
    else { Initialize-DesignDisplay }
    Focus-Application
    Set-DesignWindowSize 1040 640
    Save-DesignLayout 'design-01-empty'
    $result.designReview.windowStates = Invoke-NativeWindowCheck -Name windowStates `
        -ApplicationProcess $process -Failures $result.designReview.nativeWindowFailures -Operation {
            Test-WindowStateTransitions -ApplicationProcess $process -EvidenceDirectory $EvidenceDirectory `
                -CaptureWindow { param($name) Save-DesignLayout $name }
        }
    Focus-Application
    $result.designReview.windowKeyboard = Invoke-NativeWindowCheck -Name windowKeyboard `
        -ApplicationProcess $process -Failures $result.designReview.nativeWindowFailures -Operation {
            Test-NativeWindowKeyboard -ApplicationProcess $process -EvidenceDirectory $EvidenceDirectory `
                -CaptureWindow { param($name) Save-DesignLayout $name }
        }
    $result.designReview.captionActions = Invoke-NativeWindowCheck -Name captionActions `
        -ApplicationProcess $process -Failures $result.designReview.nativeWindowFailures -Operation {
            Test-NativeCaptionActions -ApplicationProcess $process -EvidenceDirectory $EvidenceDirectory `
                -CaptureWindow { param($name) Save-DesignLayout $name }
        }
    $playlistToggle = Find-VisibleAppControl 'PlaylistButton'
    if ($null -ne $playlistToggle -and $playlistToggle.Current.IsEnabled) {
        Click-AppControl 'PlaylistButton'
        Save-DesignLayout 'design-01b-empty-playlist'
        Click-AppControl 'PlaylistButton'
    }

    # The public film is a review fixture only; it is never included in the application package.
    $media = Join-Path $temporary 'Sintel-trailer.mp4'
    $source = 'https://download.blender.org/durian/trailer/sintel_trailer-480p.mp4'
    Invoke-WebRequest -Uri $source -OutFile $media -TimeoutSec 60
    $mediaHash = (Get-FileHash -LiteralPath $media -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($mediaHash -ne 'b670602fa00934ca27c4351bb0efe7ea7a07fae57284e44226025eeed7c51254') {
        throw 'The public Sintel review fixture changed; inspect it before updating its expected hash.'
    }
    [ordered]@{
        title = 'Sintel trailer'
        attribution = 'Copyright Blender Foundation | www.sintel.org'
        source = $source
        license = 'Creative Commons Attribution 3.0'
        sha256 = $mediaHash
    } | ConvertTo-Json | Set-Content "$EvidenceDirectory/design-media.json"
    Invoke-FilePickerJourney -FixturePath $media
    Save-DesignLayout 'design-02a-playing'
    $seek = Find-VisibleAppControl 'SeekSlider'
    $bounds = $seek.Current.BoundingRectangle
    [LarryPlayerSmokeWindow]::ClickAt(
        [int]($bounds.X + $bounds.Width * 0.70), [int]($bounds.Y + $bounds.Height / 2))
    Start-Sleep -Milliseconds 750
    Click-AppControl 'PlayPauseButton'
    Wait-PlaybackState -Action Play -Name design-paused
    Move-PointerInVideo -Horizontal 0.15 -Vertical 0.2
    Save-DesignLayout 'design-02-playback'
    # Exercise all resize areas with the real VLC child window present, including both video edges.
    $result.designReview.windowDragging = Invoke-NativeWindowCheck -Name windowDragging `
        -ApplicationProcess $process -Failures $result.designReview.nativeWindowFailures -Operation {
            Test-NativeWindowDragging -ApplicationProcess $process -EvidenceDirectory $EvidenceDirectory `
                -CaptureWindow { param($name) Save-DesignLayout $name }
        }
    $playBounds = (Find-VisibleAppControl 'PlayPauseButton').Current.BoundingRectangle
    if (-not [LarryPlayerSmokeWindow]::SetCursorPos(
        [int]($playBounds.X + $playBounds.Width / 2), [int]($playBounds.Y + $playBounds.Height / 2))) {
        throw 'Cannot place the pointer on the playback control.'
    }
    Start-Sleep -Milliseconds 150
    Save-WindowImage 'design-02b-play-hover' | Out-Null
    $seekBounds = (Find-VisibleAppControl 'SeekSlider').Current.BoundingRectangle
    [LarryPlayerSmokeWindow]::SetCursorPos(
        [int]($seekBounds.X + $seekBounds.Width * 0.70), [int]($seekBounds.Y + $seekBounds.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 150
    Save-WindowImage 'design-02c-seek-hover' | Out-Null
    Move-PointerInVideo -Horizontal 0.15 -Vertical 0.2

    Click-AppControl 'PlaylistButton'
    foreach ($name in @('Sintel trailer 中文文件名.mp4', 'Sintel trailer with a longer filename.mp4')) {
        $copy = Join-Path $temporary $name
        Copy-Item -LiteralPath $media -Destination $copy
        $playlistBounds = (Find-VisibleAppControl 'PlaylistList').Current.BoundingRectangle
        $drop = Invoke-NativeFileDrop -Name ("design-queue-" + [IO.Path]::GetFileNameWithoutExtension($name)) `
            -MediaPath $copy -TargetX ([int]($playlistBounds.X + $playlistBounds.Width / 2)) `
            -TargetY ([int]($playlistBounds.Y + $playlistBounds.Height / 2))
        if ($drop.effect -ne 'Copy' -or $null -ne $drop.error) {
            throw 'The playlist did not accept a review fixture.'
        }
        Focus-Application
    }
    Wait-For -Description 'three playlist items' -Condition { @(Get-DesignPlaylistItems).Count -eq 3 }
    $items = @(Get-DesignPlaylistItems)
    $selectedPoint = $items[1].GetClickablePoint()
    [LarryPlayerSmokeWindow]::ClickAt([int]$selectedPoint.X, [int]$selectedPoint.Y)
    Send-ApplicationKey -VirtualKey 0x28 -Name Down
    Send-ApplicationKey -VirtualKey 0x26 -Name Up
    $hoverPoint = $items[2].GetClickablePoint()
    [LarryPlayerSmokeWindow]::SetCursorPos([int]$hoverPoint.X, [int]$hoverPoint.Y) | Out-Null
    Start-Sleep -Milliseconds 200
    Save-DesignLayout 'design-03-playlist'
    [LarryPlayerSmokeWindow]::RightClickAt([int]$selectedPoint.X, [int]$selectedPoint.Y)
    Start-Sleep -Milliseconds 250
    Save-WindowImage 'design-03a-playlist-menu' | Out-Null
    Send-ApplicationKey -VirtualKey 0x1B -Name Escape
    Set-DesignWindowSize 1440 760
    Save-DesignLayout 'design-03b-playlist-wide'
    Set-DesignWindowSize 1040 640
    Click-AppControl 'PlaylistButton'
    Click-AppControl 'NextButton'
    Wait-PlaybackState -Action Pause -Name design-next
    Click-AppControl 'PreviousButton'
    Wait-For -Description 'the resume information banner' -Condition {
        $null -ne (Find-VisibleAppControl 'MessageActionButton')
    }
    Save-DesignLayout 'design-03c-resume'
    Click-AppControl 'PlayPauseButton'
    Wait-PlaybackState -Action Play -Name design-resume-paused
    if ($null -ne (Find-VisibleAppControl 'MessageCloseButton')) {
        Click-AppControl 'MessageCloseButton'
    }
    foreach ($menu in @(@('SpeedButton', 'design-04-speed'), @('TracksButton', 'design-05-tracks'))) {
        Click-AppControl $menu[0]
        Start-Sleep -Milliseconds 250
        Save-WindowImage $menu[1] | Out-Null
        Send-ApplicationKey -VirtualKey 0x1B -Name Escape
    }
    (Find-VisibleAppControl 'PlayPauseButton').SetFocus()
    Send-ApplicationKey -VirtualKey 0x09 -Name Tab
    Start-Sleep -Milliseconds 150
    Save-DesignLayout 'design-05b-keyboard-focus'

    Send-ApplicationKey -VirtualKey 0x70 -Name F1
    Wait-For -Description 'the keyboard shortcuts window' -Condition {
        # Find the owned modal by its foreground HWND without depending on its UIA tree placement.
        $foreground = [LarryPlayerSmokeWindow]::GetForegroundWindow()
        $dialogOwner = [uint32]0
        [LarryPlayerSmokeWindow]::GetWindowThreadProcessId($foreground, [ref]$dialogOwner) | Out-Null
        if ($dialogOwner -ne $process.Id -or $foreground -eq $process.MainWindowHandle) { return $false }
        $candidate = [Windows.Automation.AutomationElement]::FromHandle($foreground)
        if ($candidate.Current.Name -notmatch 'shortcuts') { return $false }
        $script:designDialog = $candidate
        return $true
    }
    $handle = [IntPtr]$designDialog.Current.NativeWindowHandle
    Save-NativeWindowFrame -WindowHandle $process.MainWindowHandle `
        -Directory $EvidenceDirectory -Name 'window-caption-inactive'
    if (('ClearBackdropFixture' -as [type]) -and [ClearBackdropFixture]::IsRunning) {
        [ClearBackdropFixture]::PlaceBehind($handle)
        Start-Sleep -Milliseconds 100
    }
    Save-WindowImage 'design-06-shortcuts' -Handle $handle | Out-Null
    if ($Scenario -eq 'frosted-glass' -and -not $result.frostedGlass.switchVisible) {
        $frostText = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::NameProperty, 'Frosted glass')
        if ($null -ne $designDialog.FindFirst([Windows.Automation.TreeScope]::Descendants, $frostText)) {
            throw 'F1 advertises a backdrop shortcut on an unsupported renderer.'
        }
        $result.checks.Add('F1 omits the unavailable frosted-glass shortcut.')
    }
    if ([LarryPlayerSmokeWindow]::GetForegroundWindow() -ne $handle) {
        throw 'The shortcuts window lost foreground before the Escape check.'
    }
    [LarryPlayerSmokeWindow]::PressKey(0x1B)
    Wait-For -Description 'the shortcuts window closing' -Condition {
        -not [LarryPlayerSmokeWindow]::IsWindow($handle)
    }
    $result.checks.Add('F1 opens the shortcuts window and Escape closes it.')
    Focus-Application
    Set-DesignWindowSize 680 440
    Save-DesignLayout 'design-07-medium'
    Click-AppControl 'PlaylistButton'
    Save-DesignLayout 'design-07b-medium-playlist'
    Click-AppControl 'PlaylistButton'
    Set-DesignWindowSize 480 320 -Minimum
    Save-DesignLayout 'design-08-small'
    Use-BackdropSettings $window {
        param($toggle)
        if ($null -eq (Find-BackdropSettingsControl $window 'SettingsShortcutsButton')) {
            throw 'Keyboard shortcuts are missing from Settings at the minimum window size.'
        }
        Save-WindowImage 'design-08-small-settings' | Out-Null
    }
    Click-AppControl 'PlaylistButton'
    Save-DesignLayout 'design-08b-small-playlist'
    Click-AppControl 'PlaylistButton'
    $beforeMini = [LarryPlayerSmokeWindow+Rect]::new()
    if (-not [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $beforeMini)) {
        throw 'Cannot measure the client area before entering mini mode.'
    }
    Click-AppControl 'CompactButton'
    Wait-For -Description 'the default mini player client size' -Condition {
        $current = [LarryPlayerSmokeWindow+Rect]::new()
        [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $current) -and
            $current.Right -eq 480 -and $current.Bottom -eq 340
    }
    Start-Sleep -Milliseconds 250
    Save-DesignLayout 'design-09-mini-default' -Simplified
    Set-DesignWindowSize 320 200 -Minimum
    Save-DesignLayout 'design-09-mini' -Simplified
    Send-ApplicationKey -VirtualKey 0x54 -Name T
    Wait-For -Description 'the normal client size after leaving mini mode' -Condition {
        $current = [LarryPlayerSmokeWindow+Rect]::new()
        [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $current) -and
            $current.Right -eq $beforeMini.Right -and $current.Bottom -eq $beforeMini.Bottom
    }
    Set-DesignWindowSize 1040 640
    Save-DesignPlaylistScrollbars -MediaPath $media

    Send-ApplicationKey -VirtualKey 0x46 -Name F
    Wait-For -Description 'full-screen mode for design review' -Condition {
        $control = Find-VisibleAppControl 'FullscreenButton'
        $current = [LarryPlayerSmokeWindow+Rect]::new()
        $null -ne $control -and ([Windows.Automation.TogglePattern]$control.GetCurrentPattern(
            [Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState -eq [Windows.Automation.ToggleState]::On -and
            [LarryPlayerSmokeWindow]::GetClientRect($process.MainWindowHandle, [ref] $current) -and
            $current.Right -eq $result.designReview.display.width -and
            $current.Bottom -eq $result.designReview.display.height
    }
    Start-Sleep -Milliseconds 250
    Save-DesignLayout 'design-10-fullscreen' -Simplified
    Click-AppControl 'PlaylistButton'
    Click-AppControl 'ClearPlaylistButton'
    Save-DesignLayout 'design-10b-fullscreen-cleared' -Simplified
    Send-ApplicationKey -VirtualKey 0x46 -Name F
    Wait-For -Description 'leaving full screen after clearing the playlist' -Condition {
        $control = Find-VisibleAppControl 'FullscreenButton'
        $null -ne $control -and ([Windows.Automation.TogglePattern]$control.GetCurrentPattern(
            [Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState -eq [Windows.Automation.ToggleState]::Off
    }
    $result.checks.Add('The F shortcut leaves full screen after the playlist is cleared.')
    Click-AppControl 'PlaylistButton'
    if ($null -ne (Find-VisibleAppControl 'MessageCloseButton')) {
        Click-AppControl 'MessageCloseButton'
    }
    $brokenMedia = Join-Path $temporary 'Broken video.mp4'
    [IO.File]::WriteAllText($brokenMedia, 'This file deliberately contains no playable media.')
    $rect = [LarryPlayerSmokeWindow+Rect]::new()
    if (-not [LarryPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $rect)) {
        throw 'Cannot locate the application before checking the error state.'
    }
    $drop = Invoke-NativeFileDrop -Name design-invalid-media -MediaPath $brokenMedia `
        -TargetX ([int]($rect.Left + ($rect.Right - $rect.Left) * 0.3)) `
        -TargetY ([int]($rect.Top + ($rect.Bottom - $rect.Top) * 0.4))
    if ($drop.effect -ne 'Copy' -or $null -ne $drop.error) {
        throw 'The invalid-media fixture did not reach the application.'
    }
    Focus-Application
    Wait-For -Description 'a dismissible playback error' -Condition {
        $close = Find-VisibleAppControl 'MessageCloseButton'
        $null -ne $close -and $close.Current.IsEnabled
    }
    Save-DesignLayout 'design-11-error'
    Click-AppControl 'MessageCloseButton'
    if ($result.designReview.nativeWindowFailures.Count -ne 0) { $result.designReview.status = 'failed' }
    Assert-NativeWindowChecks $result.designReview.nativeWindowFailures
    $result.designReview.status = 'passed'
    $result.checks.Add('Playback stays centered and visible controls do not overlap at normal, medium, small, mini and full-screen sizes, including the playlist.')
    $result.checks.Add('Real Windows screenshots capture the empty state, film playback, playlist, menus, keyboard shortcuts, hover, keyboard focus and invalid-media error for independent visual review.')
}

function Test-StartupErrorWindow {
    param([string] $ApplicationDirectory)
    if (-not $process.HasExited) { throw 'Close the player before testing its missing-engine error window.' }
    $nativeDirectory = Join-Path $ApplicationDirectory 'libvlc'
    $heldDirectory = Join-Path $ApplicationDirectory 'libvlc-missing-engine-fixture'
    $startupProcess = $null
    $startupOut = $null
    $startupErr = $null
    $startupReport = [ordered]@{
        status = 'running'
        fixture = 'Original packaged executable; native VLC directory temporarily removed in the disposable unpacked test copy.'
        processId = $null
        exitCode = $null
        copiedTechnicalDetails = $false
        closeInput = $null
    }
    Move-Item -LiteralPath $nativeDirectory -Destination $heldDirectory
    try {
        $startupInfo = [Diagnostics.ProcessStartInfo]::new((Join-Path $ApplicationDirectory 'LarryPlayer.exe'))
        $startupInfo.WorkingDirectory = $ApplicationDirectory
        $startupInfo.UseShellExecute = $false
        $startupInfo.RedirectStandardOutput = $true
        $startupInfo.RedirectStandardError = $true
        $startupProcess = [Diagnostics.Process]::Start($startupInfo)
        $startupReport.processId = $startupProcess.Id
        $startupOut = $startupProcess.StandardOutput.ReadToEndAsync()
        $startupErr = $startupProcess.StandardError.ReadToEndAsync()
        $startupTimer = [Diagnostics.Stopwatch]::StartNew()
        do {
            $startupProcess.Refresh()
            if ($startupProcess.HasExited) { throw 'The missing-engine fixture exited before showing its error window.' }
            if ($startupProcess.MainWindowHandle -ne [IntPtr]::Zero) { break }
            Start-Sleep -Milliseconds 100
        } while ($startupTimer.Elapsed.TotalSeconds -lt 15)
        if ($startupProcess.MainWindowHandle -eq [IntPtr]::Zero) { throw 'The missing-engine error window did not open.' }
        $startupHandle = $startupProcess.MainWindowHandle
        [LarryPlayerSmokeWindow]::SetForegroundWindow($startupHandle) | Out-Null
        if ('ClearBackdropFixture' -as [type]) { [ClearBackdropFixture]::StartBehind($startupHandle) }
        Start-Sleep -Milliseconds 400
        $startupRoot = [Windows.Automation.AutomationElement]::FromHandle($startupHandle)
        $startupControls = @{}
        foreach ($id in @('StartupErrorMessage', 'CopyDetailsButton', 'StartupCloseButton')) {
            $condition = [Windows.Automation.PropertyCondition]::new(
                [Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
            $control = $startupRoot.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
            if ($null -eq $control -or $control.Current.IsOffscreen) {
                throw "The startup error window is missing $id."
            }
            $startupControls[$id] = $control
        }
        if ($startupControls.StartupErrorMessage.Current.Name -notmatch 'extract the whole zip') {
            throw 'The missing-engine error does not explain how to recover.'
        }
        Save-WindowImage 'design-12-startup-error' -Handle $startupHandle | Out-Null
        $copyPoint = $startupControls.CopyDetailsButton.GetClickablePoint()
        [LarryPlayerSmokeWindow]::ClickAt([int]$copyPoint.X, [int]$copyPoint.Y)
        $copyTimer = [Diagnostics.Stopwatch]::StartNew()
        while ($startupControls.CopyDetailsButton.Current.Name -ne 'Copied') {
            if ($copyTimer.Elapsed.TotalSeconds -gt 5) { throw 'Copy details did not confirm clipboard success.' }
            Start-Sleep -Milliseconds 100
        }
        $startupReport.copiedTechnicalDetails = $true
        $closePoint = $startupControls.StartupCloseButton.GetClickablePoint()
        [LarryPlayerSmokeWindow]::ClickAt([int]$closePoint.X, [int]$closePoint.Y)
        $startupReport.closeInput = 'Visible Close button clicked with native input'
        if (-not $startupProcess.WaitForExit(10000)) {
            throw 'The startup error window did not close normally.'
        }
        $startupReport.exitCode = $startupProcess.ExitCode
        if ($startupProcess.ExitCode -ne 0) { throw 'Closing the startup error window returned a nonzero exit code.' }
        $startupReport.status = 'passed'
    } catch {
        $startupReport['error'] = $_.Exception.Message
        throw
    } finally {
        if ('ClearBackdropFixture' -as [type]) { [ClearBackdropFixture]::Stop() }
        if ($null -ne $startupProcess) {
            if (-not $startupProcess.HasExited) {
                $startupProcess.Kill($true)
                $startupProcess.WaitForExit()
            }
            if ($null -ne $startupOut) { $startupOut.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/startup-error.stdout.log" }
            if ($null -ne $startupErr) { $startupErr.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/startup-error.stderr.log" }
            $startupProcess.Dispose()
        }
        Move-Item -LiteralPath $heldDirectory -Destination $nativeDirectory
        $startupReport | ConvertTo-Json -Depth 5 | Set-Content "$EvidenceDirectory/startup-error.json" -Encoding utf8
    }
    return $startupReport
}
