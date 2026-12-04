Set-StrictMode -Version Latest

function Initialize-BackdropValidation {
    if (-not ('ClearBackdropFixture' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'Backdrop-Fixture.cs')
    }
    Add-Type -AssemblyName System.Drawing
}

function Backup-BackdropSettings {
    param([string] $AppName)
    $settingsDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) $AppName
    $settingsPath = Join-Path $settingsDirectory 'settings.json'
    [pscustomobject]@{
        path = $settingsPath
        directory = $settingsDirectory
        directoryExisted = Test-Path -LiteralPath $settingsDirectory
        existed = Test-Path -LiteralPath $settingsPath -PathType Leaf
        bytes = if (Test-Path -LiteralPath $settingsPath -PathType Leaf) { [IO.File]::ReadAllBytes($settingsPath) } else { $null }
    }
}

function Restore-BackdropSettings {
    param($Snapshot)
    if ($null -eq $Snapshot) { return }
    if ($Snapshot.existed) {
        [IO.File]::WriteAllBytes($Snapshot.path, [byte[]]$Snapshot.bytes)
    } elseif (Test-Path -LiteralPath $Snapshot.path -PathType Leaf) {
        Remove-Item -LiteralPath $Snapshot.path
    }
    if (-not $Snapshot.directoryExisted -and (Test-Path -LiteralPath $Snapshot.directory) -and
        @(Get-ChildItem -LiteralPath $Snapshot.directory -Force).Count -eq 0) {
        Remove-Item -LiteralPath $Snapshot.directory
    }
}

function Write-BackdropPreferenceFixture {
    param($Snapshot, [bool] $Preferred)
    if ($null -eq $Snapshot) { throw 'Appearance settings must be backed up before writing a test preference.' }
    New-Item -ItemType Directory -Force -Path $Snapshot.directory | Out-Null
    [IO.File]::WriteAllText($Snapshot.path,
        (@{ frostedGlass = $Preferred } | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
}

# The glass-strength slider is a row in the Settings flyout. Each helper opens Settings, uses the slider and
# closes Settings again, so screenshots and pixel samples never include the flyout. Settings is looked up in
# the main window; the open flyout is looked up there and among the process's other top-level windows.
function Find-BackdropSettingsControl {
    param($AutomationRoot, [string] $AutomationId)
    $controlId = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId)
    $process = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ProcessIdProperty, $AutomationRoot.Current.ProcessId)
    $roots = @($AutomationRoot) + @([Windows.Automation.AutomationElement]::RootElement.FindAll(
        [Windows.Automation.TreeScope]::Children, $process))
    foreach ($root in $roots) {
        try {
            $control = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $controlId)
            if ($null -ne $control -and -not $control.Current.IsOffscreen) { return $control }
        } catch [Windows.Automation.ElementNotAvailableException] {
            # A closing flyout can leave the accessibility tree between queries.
        }
    }
    return $null
}

function Find-BackdropStrength {
    param($AutomationRoot)
    Find-BackdropSettingsControl $AutomationRoot 'GlassStrengthSlider'
}

function Get-BackdropFlyoutCount {
    param($AutomationRoot)
    $process = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ProcessIdProperty, $AutomationRoot.Current.ProcessId)
    @([Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $process) |
        Where-Object { $_.Current.NativeWindowHandle -ne $AutomationRoot.Current.NativeWindowHandle }).Count
}

function Use-BackdropSettings {
    param($AutomationRoot, [scriptblock] $Action)
    $settingsId = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'SettingsButton')
    $settings = $AutomationRoot.FindFirst([Windows.Automation.TreeScope]::Descendants, $settingsId)
    if ($null -eq $settings -or $settings.Current.IsOffscreen) { return & $Action $null }
    $flyoutsBefore = Get-BackdropFlyoutCount $AutomationRoot
    $invoke = $settings.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
    $invoke.Invoke()
    try {
        $openWait = [Diagnostics.Stopwatch]::StartNew()
        $strength = Find-BackdropStrength $AutomationRoot
        # Both apps keep Advanced available when native blur is unsupported.
        while ($null -eq $strength -and
               $null -eq (Find-BackdropSettingsControl $AutomationRoot 'SettingsShortcutsButton') -and
               $null -eq (Find-BackdropSettingsControl $AutomationRoot 'AdvancedButton')) {
            if ($openWait.Elapsed.TotalSeconds -gt 5) { throw 'Settings did not open.' }
            Start-Sleep -Milliseconds 50
            $strength = Find-BackdropStrength $AutomationRoot
        }
        return & $Action $strength
    } finally {
        if ($null -ne (Find-BackdropStrength $AutomationRoot) -or
            $null -ne (Find-BackdropSettingsControl $AutomationRoot 'SettingsShortcutsButton') -or
            $null -ne (Find-BackdropSettingsControl $AutomationRoot 'AdvancedButton') -or
            (Get-BackdropFlyoutCount $AutomationRoot) -gt $flyoutsBefore) {
            $invoke.Invoke()
        }
        $closeWait = [Diagnostics.Stopwatch]::StartNew()
        while ($null -ne (Find-BackdropStrength $AutomationRoot) -or
               $null -ne (Find-BackdropSettingsControl $AutomationRoot 'SettingsShortcutsButton') -or
               $null -ne (Find-BackdropSettingsControl $AutomationRoot 'AdvancedButton') -or
               (Get-BackdropFlyoutCount $AutomationRoot) -gt $flyoutsBefore) {
            if ($closeWait.Elapsed.TotalSeconds -gt 5) { throw 'Settings did not close.' }
            Start-Sleep -Milliseconds 50
        }
    }
}

function Get-BackdropEnabledPreference {
    param($AutomationRoot)
    Use-BackdropSettings $AutomationRoot {
        param($strength)
        if ($null -eq $strength) { throw 'The glass-strength slider is missing from Settings.' }
        $pattern = $strength.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        $pattern.Current.Value -gt 0
    }
}

function Test-BackdropAvailable {
    param($AutomationRoot)
    [bool](Use-BackdropSettings $AutomationRoot { param($strength) $null -ne $strength -and $strength.Current.IsEnabled })
}

function Test-BackdropStrengthPresent {
    param($AutomationRoot)
    [bool](Use-BackdropSettings $AutomationRoot { param($strength) $null -ne $strength })
}

function Assert-BackdropStrengthUnavailable {
    param($AutomationRoot)
    if (-not (Test-BackdropStrengthPresent $AutomationRoot) -or (Test-BackdropAvailable $AutomationRoot)) {
        throw 'An unsupported renderer must show a disabled glass-strength slider.'
    }
}

function Set-BackdropEnabledPreference {
    param($AutomationRoot, [bool] $Enabled)
    Use-BackdropSettings $AutomationRoot {
        param($strength)
        if ($null -eq $strength) { throw 'The glass-strength slider is missing from Settings.' }
        if (-not $strength.Current.IsEnabled) { throw 'Glass is unavailable on this desktop.' }
        $pattern = $strength.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        $value = if ($Enabled) { 100 } else { 0 }
        $pattern.SetValue($value)
        $strengthWait = [Diagnostics.Stopwatch]::StartNew()
        while ($pattern.Current.Value -ne $value) {
            if ($strengthWait.Elapsed.TotalSeconds -gt 10) { throw 'The glass strength did not change.' }
            Start-Sleep -Milliseconds 50
        }
    } | Out-Null
}

# Waits with Settings open until the slider reports the expected availability, then reads the saved choice.
function Wait-BackdropStrengthEnabled {
    param($AutomationRoot, [bool] $Enabled, [string] $Failure)
    Use-BackdropSettings $AutomationRoot {
        param($strength)
        if ($null -eq $strength) { throw 'The glass-strength slider is missing from Settings.' }
        $policyWait = [Diagnostics.Stopwatch]::StartNew()
        while ($strength.Current.IsEnabled -ne $Enabled) {
            if ($policyWait.Elapsed.TotalSeconds -gt 10) { throw $Failure }
            Start-Sleep -Milliseconds 100
        }
        $pattern = $strength.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
        $pattern.Current.Value -gt 0
    }
}

function Test-BackdropTransparencyPreference {
    param([Diagnostics.Process] $ApplicationProcess, $AutomationRoot, [scriptblock] $CaptureWindow)
    if ($env:NO_TEST_DISPOSABLE_DESKTOP -ne '1') {
        return [pscustomobject]@{ status = 'not-run'; reason = 'System preferences are changed only on explicitly enabled disposable test desktops.' }
    }
    if (-not (Test-BackdropAvailable $AutomationRoot)) {
        return [pscustomobject]@{ status = 'unverified'; reason = 'Native blur is unavailable before this check.' }
    }
    $registryPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    $registryExisted = Test-Path -LiteralPath $registryPath
    $originalValue = if ($registryExisted) {
        (Get-Item -LiteralPath $registryPath).GetValue('EnableTransparency', $null)
    } else { $null }
    $preferredBefore = Get-BackdropEnabledPreference $AutomationRoot
    try {
        if (-not $registryExisted) { New-Item -Path $registryPath -Force | Out-Null }
        New-ItemProperty -LiteralPath $registryPath -Name EnableTransparency -PropertyType DWord -Value 0 -Force | Out-Null
        [ClearBackdropFixture]::NotifySettingsChanged($ApplicationProcess.MainWindowHandle)
        $preferredWhileDisabled = Wait-BackdropStrengthEnabled $AutomationRoot $false 'The running app did not react to disabled system transparency.'
        if ($preferredWhileDisabled -ne $preferredBefore) {
            throw 'Disabling system transparency changed the saved strength.'
        }
        & $CaptureWindow 'system-transparency-off'
    } finally {
        if ($null -ne $originalValue) {
            New-ItemProperty -LiteralPath $registryPath -Name EnableTransparency -PropertyType DWord -Value $originalValue -Force | Out-Null
        } else {
            Remove-ItemProperty -LiteralPath $registryPath -Name EnableTransparency -ErrorAction SilentlyContinue
            $registryKey = Get-Item -LiteralPath $registryPath
            if (-not $registryExisted -and $registryKey.ValueCount -eq 0 -and $registryKey.SubKeyCount -eq 0) {
                Remove-Item -LiteralPath $registryPath
            }
        }
        [ClearBackdropFixture]::NotifySettingsChanged($ApplicationProcess.MainWindowHandle)
    }
    $preferredAfter = Wait-BackdropStrengthEnabled $AutomationRoot $true 'Restoring system transparency did not restore slider availability.'
    if ($preferredAfter -ne $preferredBefore) {
        throw 'A system policy change overwrote the saved appearance preference.'
    }
    & $CaptureWindow 'system-transparency-restored'
    return [pscustomobject]@{ status = 'passed'; preferencePreserved = $true; foregroundNotification = $true }
}

function Save-BackdropClient {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $Path
    )
    $ApplicationProcess.Refresh()
    $bounds = [ClearBackdropFixture]::ClientBounds($ApplicationProcess.MainWindowHandle)
    $bitmap = New-Object Drawing.Bitmap ($bounds.Right - $bounds.Left), ($bounds.Bottom - $bounds.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bitmap.Size)
        $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Save-BackdropCaption {
    param([Diagnostics.Process] $ApplicationProcess, [string] $Path)
    $ApplicationProcess.Refresh()
    $handle = $ApplicationProcess.MainWindowHandle
    $client = [ClearBackdropFixture]::ClientBounds($handle)
    $outer = New-Object ClearBackdropFixture+Rect
    if (-not [ClearBackdropFixture]::GetWindowRect($handle, [ref]$outer)) {
        throw 'Cannot locate the application caption.'
    }
    $scale = [ClearBackdropFixture]::GetDpiForWindow($handle) / 96.0
    $width = [int](64 * $scale)
    $height = [int](8 * $scale)
    $x = [int](($outer.Left + $outer.Right - $width) / 2)
    $y = $client.Top - [int](12 * $scale)
    $root = [Windows.Automation.AutomationElement]::FromHandle($handle)
    # The decorative title is absent from Windows' UIA control view; caption buttons are exposed.
    $captionId = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'WindowCloseButton')
    $captionButton = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $captionId)
    $captionKind = 'native'
    if ($null -ne $captionButton -and -not $captionButton.Current.IsOffscreen) {
        $captionKind = 'app-frame'
        $bounds = $captionButton.Current.BoundingRectangle
        $y = [int]($bounds.Y + ($bounds.Height - $height) / 2)
        if ($bounds.Height -lt $height -or $y -lt $client.Top -or $y + $height -gt $client.Top + 40 * $scale) {
            throw 'The app-drawn caption is outside its expected visible title-bar area.'
        }
    } elseif ($y -lt $outer.Top -or $y + $height -gt $client.Top) {
        throw 'The normal window has no measurable native or app-drawn caption.'
    }
    $bitmap = New-Object Drawing.Bitmap $width, $height
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        # Hit testing can work even when the caption is invisible. Check its actual pixels.
        $graphics.CopyFromScreen($x, $y, 0, 0, $bitmap.Size)
        $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
    @{ x = $x; y = $y; width = $width; height = $height; dpi = 96 * $scale; captionKind = $captionKind } |
        ConvertTo-Json | Set-Content ([IO.Path]::ChangeExtension($Path, '.json')) -Encoding utf8
}

function Compare-BackdropClients {
    param([string] $First, [string] $Second, [int] $Inset = 8)
    $a = [Drawing.Bitmap]::FromFile($First)
    $b = [Drawing.Bitmap]::FromFile($Second)
    try {
        if ($a.Width -ne $b.Width -or $a.Height -ne $b.Height) {
            throw 'The application changed size during a backdrop comparison.'
        }
        [double] $difference = 0
        [long] $changed = 0
        [long] $samples = 0
        # Exclude rounded corners and sample at a step that does not alias the fixture grid.
        for ($y = $Inset; $y -lt $a.Height - $Inset; $y += 3) {
            for ($x = $Inset; $x -lt $a.Width - $Inset; $x += 3) {
                $left = $a.GetPixel($x, $y)
                $right = $b.GetPixel($x, $y)
                $delta = [Math]::Abs([int]$left.R - [int]$right.R) +
                    [Math]::Abs([int]$left.G - [int]$right.G) +
                    [Math]::Abs([int]$left.B - [int]$right.B)
                $difference += $delta
                if ($delta -gt 9) { $changed++ }
                $samples++
            }
        }
        [pscustomobject]@{
            samples = $samples
            changedSamples = $changed
            changedFraction = if ($samples) { $changed / [double]$samples } else { 0 }
            meanChannelDifference = if ($samples) { $difference / (3 * $samples) } else { 0 }
        }
    } finally {
        $a.Dispose()
        $b.Dispose()
    }
}

function Assert-BackdropOpaqueSurface {
    param(
        [string] $EvidenceDirectory,
        [string] $ExpectedColor,
        [ValidateSet('top', 'bottom')][string] $Edge,
        [double] $Dpi,
        [double] $TopOffset = 0
    )
    $samples = @()
    $matches = $true
    foreach ($name in @('off-a-client.png', 'off-b-client.png')) {
        $image = [Drawing.Bitmap]::FromFile((Join-Path $EvidenceDirectory $name))
        try {
            $inset = [int](24 * $Dpi / 96)
            $edgeInset = [int](4 * $Dpi / 96)
            $y = if ($Edge -eq 'top') { [int]($TopOffset * $Dpi / 96) + $edgeInset } else { $image.Height - $edgeInset - 1 }
            foreach ($x in @($inset, [int]($image.Width / 2), ($image.Width - $inset - 1))) {
                # These small patches are inside the chrome padding, away from controls and rounded corners.
                for ($dy = 0; $dy -lt 3; $dy++) {
                    for ($dx = 0; $dx -lt 3; $dx++) {
                        $pixel = $image.GetPixel($x + $dx, $y + $dy)
                        $color = '#{0:X2}{1:X2}{2:X2}' -f $pixel.R, $pixel.G, $pixel.B
                        if ($color -ne $ExpectedColor) { $matches = $false }
                        $samples += @{ image = $name; x = $x + $dx; y = $y + $dy; color = $color }
                    }
                }
            }
        } finally {
            $image.Dispose()
        }
    }
    $record = [ordered]@{ expectedColor = $ExpectedColor; topOffset = $TopOffset; exactMatch = $matches; samples = $samples }
    $record | ConvertTo-Json -Depth 5 |
        Set-Content (Join-Path $EvidenceDirectory 'opaque-surface.json') -Encoding utf8
    if (-not $matches) { throw "The original exe chrome is not the opaque design color $ExpectedColor." }
    return $record
}

function Get-BackdropWindowEnvironment {
    param([Diagnostics.Process] $ApplicationProcess)
    $rectangle = New-Object ClearBackdropFixture+Rect
    if (-not [ClearBackdropFixture]::GetWindowRect($ApplicationProcess.MainWindowHandle, [ref]$rectangle)) {
        throw 'Cannot locate the original application window.'
    }
    [pscustomobject]@{
        machineName = [Environment]::MachineName
        sessionId = $ApplicationProcess.SessionId
        monitorHandle = '0x' + [ClearBackdropFixture]::MonitorFromWindow(
            $ApplicationProcess.MainWindowHandle, 2).ToInt64().ToString('X')
        x = $rectangle.Left
        y = $rectangle.Top
    }
}

function Measure-BackdropProcessActivity {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [bool] $Frosted,
        [string] $Workload,
        [int] $Seconds = 5
    )
    $ApplicationProcess.Refresh()
    if ($ApplicationProcess.HasExited) { throw 'The application exited before activity sampling.' }
    $beforeCpu = $ApplicationProcess.TotalProcessorTime.TotalMilliseconds
    $beforePrivate = $ApplicationProcess.PrivateMemorySize64
    $beforeDwm = @{}
    foreach ($dwm in @(Get-Process dwm -ErrorAction SilentlyContinue)) {
        $beforeDwm[$dwm.Id] = $dwm.TotalProcessorTime.TotalMilliseconds
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $gpu = [ordered]@{ status = 'unavailable'; scope = 'per-engine counters, not total GPU utilization'; samples = @() }
    try {
        $counter = Get-Counter -ListSet 'GPU Engine' -ErrorAction Stop
        if ($counter) {
            $trackedIds = @($ApplicationProcess.Id) + @(Get-Process dwm -ErrorAction SilentlyContinue | ForEach-Object Id)
            $readings = Get-Counter '\GPU Engine(*)\Utilization Percentage' -SampleInterval 1 `
                -MaxSamples $Seconds -ErrorAction Stop
            foreach ($reading in $readings) {
                foreach ($sample in $reading.CounterSamples) {
                    if ($sample.InstanceName -match '^pid_(\d+)_') {
                        $counterProcessId = [int]$Matches[1]
                        if ($trackedIds -contains $counterProcessId) {
                            $gpu.samples += [pscustomobject]@{
                                processId = $counterProcessId
                                engine = $sample.InstanceName
                                timestamp = $reading.Timestamp.ToUniversalTime().ToString('o')
                                utilizationPercent = $sample.CookedValue
                            }
                        }
                    }
                }
            }
            if ($gpu.samples.Count) { $gpu.status = 'measured' }
        }
    } catch {
        $gpu['reason'] = $_.Exception.Message
    }
    $remainingMs = [Math]::Max(0, 1000 * $Seconds - $timer.Elapsed.TotalMilliseconds)
    if ($remainingMs -gt 0) { Start-Sleep -Milliseconds ([int]$remainingMs) }
    $ApplicationProcess.Refresh()
    if ($ApplicationProcess.HasExited) { throw 'The application exited during activity sampling.' }
    $timer.Stop()
    $cpuMs = $ApplicationProcess.TotalProcessorTime.TotalMilliseconds - $beforeCpu
    $compositor = @(
        foreach ($dwm in @(Get-Process dwm -ErrorAction SilentlyContinue)) {
            if ($beforeDwm.ContainsKey($dwm.Id)) {
                $dwmCpuMs = $dwm.TotalProcessorTime.TotalMilliseconds - $beforeDwm[$dwm.Id]
                [pscustomobject]@{
                    processId = $dwm.Id
                    cpuMs = $dwmCpuMs
                    cpuPercentOfOneCore = 100 * $dwmCpuMs / $timer.Elapsed.TotalMilliseconds
                }
            }
        }
    )
    [pscustomobject]@{
        frosted = $Frosted
        workload = $Workload
        elapsedMs = $timer.Elapsed.TotalMilliseconds
        processCpuMs = $cpuMs
        processCpuPercentOfOneCore = 100 * $cpuMs / $timer.Elapsed.TotalMilliseconds
        privateBytesBefore = $beforePrivate
        privateBytesAfter = $ApplicationProcess.PrivateMemorySize64
        workingSetBytes = $ApplicationProcess.WorkingSet64
        gpu = $gpu
        compositorCpu = $compositor
    }
}

function Invoke-BackdropComparison {
    param(
        [Diagnostics.Process] $ApplicationProcess,
        [string] $EvidenceDirectory,
        [scriptblock] $SetPreference,
        [scriptblock] $ReadPreference,
        [scriptblock] $CaptureWindow,
        [scriptblock] $CanEnable,
        [string] $Workload = 'idle'
    )
    Initialize-BackdropValidation
    New-Item -ItemType Directory -Force -Path $EvidenceDirectory | Out-Null
    $ApplicationProcess.Refresh()
    $desktop = [ordered]@{
        native = [ClearBackdropFixture]::ReadNativeState($ApplicationProcess.MainWindowHandle)
        videoControllers = @()
    }
    try {
        $desktop.videoControllers = @(Get-CimInstance Win32_VideoController -ErrorAction Stop |
            Select-Object Name, AdapterCompatibility, DriverVersion, Status)
    } catch {
        $desktop['videoControllerError'] = $_.Exception.Message
    }
    $result = [ordered]@{
        workload = $Workload
        osVersion = [Environment]::OSVersion.Version.ToString()
        processId = $ApplicationProcess.Id
        windowEnvironment = Get-BackdropWindowEnvironment $ApplicationProcess
        dpi = [ClearBackdropFixture]::GetDpiForWindow($ApplicationProcess.MainWindowHandle)
        nativeBackdropAvailable = [bool](& $CanEnable)
        behindWindowContent = 'test-owned native GDI window; two static patterns'
        samples = @()
        offDifference = $null
        onDifference = $null
        captionDifference = $null
        opaqueCaptionVerified = $false
        nativeBackdropObserved = $false
        fallbackVerified = $false
        desktop = $desktop
        nativeStates = @()
        originalPreference = if ([bool](& $CanEnable)) { [bool](& $ReadPreference) } else { $null }
        cleanupSucceeded = $false
        status = 'running'
    }
    try {
        [ClearBackdropFixture]::StartBehind($ApplicationProcess.MainWindowHandle)
        $modes = if ($result.nativeBackdropAvailable) { @($false, $true) } else { @($false) }
        foreach ($enabled in $modes) {
            if ($result.nativeBackdropAvailable) {
                & $SetPreference $enabled | Out-Null
                if ([bool](& $ReadPreference) -ne $enabled) {
                    throw 'The appearance preference did not match the slider value.'
                }
            }
            $result.nativeStates += [pscustomobject]@{
                frosted = $enabled
                native = [ClearBackdropFixture]::ReadNativeState($ApplicationProcess.MainWindowHandle)
            }
            $prefix = if ($enabled) { 'on' } else { 'off' }
            [ClearBackdropFixture]::SetPattern(0)
            Start-Sleep -Milliseconds 600
            Save-BackdropClient -ApplicationProcess $ApplicationProcess -Path "$EvidenceDirectory/$prefix-a-client.png"
            Save-NativeWindowFrame -WindowHandle $ApplicationProcess.MainWindowHandle `
                -Directory $EvidenceDirectory -Name "$prefix-a-outline" -IncludeResizeArea
            if (-not $enabled) {
                Save-BackdropCaption -ApplicationProcess $ApplicationProcess -Path "$EvidenceDirectory/off-a-caption.png"
            }
            & $CaptureWindow "frosted-$prefix-a"
            [ClearBackdropFixture]::SetPattern(1)
            Start-Sleep -Milliseconds 600
            Save-BackdropClient -ApplicationProcess $ApplicationProcess -Path "$EvidenceDirectory/$prefix-b-client.png"
            Save-NativeWindowFrame -WindowHandle $ApplicationProcess.MainWindowHandle `
                -Directory $EvidenceDirectory -Name "$prefix-b-outline" -IncludeResizeArea
            if (-not $enabled) {
                Save-BackdropCaption -ApplicationProcess $ApplicationProcess -Path "$EvidenceDirectory/off-b-caption.png"
            }
            & $CaptureWindow "frosted-$prefix-b"
            $difference = Compare-BackdropClients "$EvidenceDirectory/$prefix-a-client.png" "$EvidenceDirectory/$prefix-b-client.png"
            if ($enabled) { $result.onDifference = $difference }
            else { $result.offDifference = $difference }
        }
        if ($result.offDifference.meanChannelDifference -gt 0.3 -or
            $result.offDifference.changedFraction -gt 0.01) {
            throw 'Changing the window behind affected the supposedly opaque application.'
        }
        $result.captionDifference = Compare-BackdropClients "$EvidenceDirectory/off-a-caption.png" `
            "$EvidenceDirectory/off-b-caption.png" -Inset 0
        if ($result.captionDifference.samples -eq 0 -or
            $result.captionDifference.meanChannelDifference -gt 0.3 -or
            $result.captionDifference.changedFraction -gt 0.01) {
            throw 'The native caption reveals the window behind; inspect the frame screenshots.'
        }
        $result.opaqueCaptionVerified = $true
        $result.fallbackVerified = $true
        if (-not $result.nativeBackdropAvailable) {
            $result.status = 'unsupported'
            return
        }
        $result.nativeBackdropObserved =
            $result.onDifference.meanChannelDifference -gt 0.3 -and
            $result.onDifference.changedSamples -gt 100
        if (-not $result.nativeBackdropObserved) {
            throw 'The enabled preference did not reveal changing content from the window behind.'
        }

        # Balanced order reduces the effect of startup and warm-up on this small comparison.
        foreach ($enabled in @($false, $true, $true, $false)) {
            & $SetPreference $enabled | Out-Null
            Start-Sleep -Milliseconds 500
            $result.samples += Measure-BackdropProcessActivity -ApplicationProcess $ApplicationProcess `
                -Frosted $enabled -Workload $Workload
        }
        $result.status = 'passed'
    } catch {
        $result.status = 'failed'
        $result['error'] = $_.Exception.Message
        throw
    } finally {
        try {
            if ($result.nativeBackdropAvailable -and -not $ApplicationProcess.HasExited) {
                & $SetPreference $result.originalPreference | Out-Null
            }
        } finally {
            try {
                [ClearBackdropFixture]::Stop()
                $result.cleanupSucceeded = $true
            } finally {
                $result | ConvertTo-Json -Depth 7 |
                    Set-Content (Join-Path $EvidenceDirectory 'backdrop.json') -Encoding utf8
            }
        }
    }
}
