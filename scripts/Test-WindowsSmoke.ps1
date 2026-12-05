#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PackagePath,
    [string] $EvidenceDirectory = (Join-Path $PSScriptRoot '../artifacts/validation/smoke'),
    [string] $ScriptCommit = '',
    [string] $ExpectedPackageCommit = '',
    [string] $PackageRunId = '',
    [ValidateSet('full', 'file-picker', 'design-review', 'frosted-glass', 'icons')][string] $Scenario = 'full'
)
. (Join-Path $PSScriptRoot 'Build-Common.ps1')
if (-not $IsWindows) { throw 'The desktop smoke test requires an interactive Windows x64 desktop.' }
$PackagePath = (Resolve-Path $PackagePath).Path
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
New-Item -ItemType Directory -Force $EvidenceDirectory | Out-Null
& (Join-Path $PSScriptRoot 'Test-SmokeCallbacks.ps1') -EvidenceDirectory (Join-Path $EvidenceDirectory 'callbacks')
if ($Scenario -eq 'full') {
    & (Join-Path $PSScriptRoot 'Test-SubtitleComparison.ps1') -EvidenceDirectory (Join-Path $EvidenceDirectory 'subtitle-comparison-tests')
}
Write-BuildEnvironment -OutputDirectory $EvidenceDirectory -RequireWindows -RuntimeOnly
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class NoPlayerSmokeWindow
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRect;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeInput { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)]
    public struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public UIntPtr ExtraInfo;
    }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(
        IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
    private delegate bool EnumWindowProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(
        IntPtr parent, EnumWindowProc callback, IntPtr parameter);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int count);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr SendText(
        IntPtr window, uint message, IntPtr wParam, string text, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr ReadText(
        IntPtr window, uint message, IntPtr wParam, StringBuilder text, uint flags, uint timeout, out IntPtr result);

    private static void Send(NativeInput[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeInput>()) != inputs.Length)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Native input was not delivered.");
    }

    public static string WindowClass(IntPtr window)
    {
        var name = new StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    public static long WindowStyle(IntPtr window) => GetWindowLongPtr(window, -16).ToInt64();

    public static IntPtr[] ChildWindows(IntPtr parent)
    {
        var windows = new List<IntPtr>();
        EnumChildWindows(parent, (window, _) => { windows.Add(window); return true; }, IntPtr.Zero);
        return windows.ToArray();
    }

    public static void SetControlText(IntPtr window, string text)
    {
        IntPtr result;
        if (SendText(window, 0x000C, IntPtr.Zero, text, 0x0002, 5000, out result) == IntPtr.Zero ||
            result == IntPtr.Zero)
            throw new InvalidOperationException("The native filename edit rejected WM_SETTEXT.");
    }

    public static string GetControlText(IntPtr window)
    {
        var text = new StringBuilder(32768);
        IntPtr result;
        if (ReadText(window, 0x000D, new IntPtr(text.Capacity), text, 0x0002, 5000, out result) == IntPtr.Zero)
            throw new InvalidOperationException("Cannot read the native filename edit.");
        return text.ToString();
    }

    public static void PressKey(ushort key) => Send(new[]
    {
        new NativeInput { Type = 1, Data = new InputData { Keyboard = new KeyboardInput { VirtualKey = key } } },
        new NativeInput { Type = 1, Data = new InputData { Keyboard = new KeyboardInput { VirtualKey = key, Flags = 2 } } }
    });

    public static void ClickAt(int x, int y)
    {
        if (!SetCursorPos(x, y))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "The pointer could not be moved.");
        LeftButton(true);
        LeftButton(false);
    }

    public static void DoubleClickAt(int x, int y)
    {
        if (!SetCursorPos(x, y))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "The pointer could not be moved.");
        Send(new[]
        {
            new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 2 } } },
            new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 4 } } },
            new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 2 } } },
            new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 4 } } }
        });
    }

    public static void Wheel(int delta) => Send(new[]
    {
        new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 0x0800, MouseData = unchecked((uint)delta) } } }
    });

    public static void RightClickAt(int x, int y)
    {
        if (!SetCursorPos(x, y))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "The pointer could not be moved.");
        Send(new[]
        {
            new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 8 } } },
            new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = 16 } } }
        });
    }

    public static void LeftButton(bool down) => Send(new[]
    {
        new NativeInput { Data = new InputData { Mouse = new MouseInput { Flags = down ? 2u : 4u } } }
    });
}
'@

function Find-VisibleAppControl {
    param([string] $AutomationId)
    try {
        $condition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::AutomationIdProperty, $AutomationId
        )
        $control = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $control -and -not $control.Current.IsOffscreen) { return $control }
    } catch [Windows.Automation.ElementNotAvailableException] {
        # Collapsed controls can leave the accessibility tree between queries.
    }
    return $null
}

function Assert-ApplicationForeground {
    $foregroundProcess = [uint32]0
    [NoPlayerSmokeWindow]::GetWindowThreadProcessId(
        [NoPlayerSmokeWindow]::GetForegroundWindow(), [ref] $foregroundProcess
    ) | Out-Null
    if ($foregroundProcess -ne $process.Id) {
        throw 'The application must have focus before sending native keyboard or mouse input.'
    }
}

function Send-ApplicationKey {
    param([ushort] $VirtualKey, [string] $Name)
    Assert-ApplicationForeground
    [NoPlayerSmokeWindow]::PressKey($VirtualKey)
    $result.nativeInput.Add([ordered]@{
        action = 'key-down-and-up'
        name = $Name
        virtualKey = $VirtualKey
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
}

function Move-PointerInVideo {
    param([double] $Horizontal, [double] $Vertical)
    Assert-ApplicationForeground
    $rect = [NoPlayerSmokeWindow+Rect]::new()
    if (-not [NoPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $rect)) {
        throw 'Could not locate the video window before moving the pointer.'
    }
    $x = [int]($rect.Left + ($rect.Right - $rect.Left) * $Horizontal)
    $y = [int]($rect.Top + ($rect.Bottom - $rect.Top) * $Vertical)
    if (-not [NoPlayerSmokeWindow]::SetCursorPos($x, $y)) {
        throw 'Could not move the pointer inside the native video surface.'
    }
    $result.nativeInput.Add([ordered]@{
        action = 'pointer-move'
        x = $x
        y = $y
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
}

function Wait-For {
    param([scriptblock] $Condition, [string] $Description, [int] $Seconds = 20)
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds($Seconds)
    do {
        if ($process.HasExited) { throw "The application exited while waiting for $Description (code $($process.ExitCode))." }
        $observed = @(& $Condition)
        if ($observed.Count -ne 1 -or $observed[0] -isnot [bool]) {
            throw "The condition for $Description must return exactly one Boolean value."
        }
        if ($observed[0]) { return }
        Start-Sleep -Milliseconds 200
    } while ([DateTimeOffset]::UtcNow -lt $deadline)
    throw "Timed out waiting for $Description."
}

function Set-TestPlaybackMuted {
    Wait-For -Description 'the mute control' -Condition {
        $mute = Find-VisibleAppControl 'MuteButton'
        $null -ne $mute -and $mute.Current.IsEnabled
    }
    if ((Find-VisibleAppControl 'MuteButton').Current.Name -eq 'Mute') {
        Click-AppControl 'MuteButton'
    }
    Wait-For -Description 'muted test playback' -Condition {
        (Find-VisibleAppControl 'MuteButton').Current.Name -eq 'Unmute'
    }
}

function Save-WindowImage {
    param([string] $Name, [IntPtr] $Handle = $process.MainWindowHandle)
    $rect = [NoPlayerSmokeWindow+Rect]::new()
    if (-not [NoPlayerSmokeWindow]::GetWindowRect($Handle, [ref] $rect)) {
        throw 'Could not read the application window rectangle.'
    }
    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    if ($width -lt 100 -or $height -lt 100) { throw 'The application window is not visible.' }
    $bitmap = [Drawing.Bitmap]::new($width, $height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, $bitmap.Size)
        $bitmap.Save((Join-Path $EvidenceDirectory "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
        Save-WindowGeometry -WindowHandle $Handle -Path (Join-Path $EvidenceDirectory "$Name-window.json")
        $samples = [Collections.Generic.List[int]]::new()
        # The middle of the window is the video surface, clear of transport and title bars.
        for ($y = [int]($height * 0.25); $y -lt [int]($height * 0.60); $y += 6) {
            for ($x = [int]($width * 0.25); $x -lt [int]($width * 0.65); $x += 6) {
                $samples.Add($bitmap.GetPixel($x, $y).ToArgb())
            }
        }
        return ,$samples.ToArray()
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Compare-VideoSamples {
    param([int[]] $Before, [int[]] $After)
    if ($Before.Length -ne $After.Length) { throw 'The window moved or resized during video capture.' }
    $changed = 0
    for ($index = 0; $index -lt $Before.Length; $index++) {
        $a = [Drawing.Color]::FromArgb($Before[$index])
        $b = [Drawing.Color]::FromArgb($After[$index])
        if (([Math]::Abs([int]$a.R - [int]$b.R) +
             [Math]::Abs([int]$a.G - [int]$b.G) +
             [Math]::Abs([int]$a.B - [int]$b.B)) -gt 60) {
            $changed++
        }
    }
    return $changed / [double]$Before.Length
}

function Close-ApplicationCleanly {
    param(
        [switch] $MaximizedCorner,
        [ValidateSet('ClickEdge', 'EdgeToCenter', 'CenterToEdge')][string] $Gesture = 'ClickEdge'
    )
    $result.closeInput = Close-NativeAppWindow $process -MaximizedCorner:$MaximizedCorner `
        -Gesture $Gesture -EvidenceDirectory $EvidenceDirectory
    if (-not $process.WaitForExit(10000)) { throw 'The application did not exit cleanly within 10 seconds.' }
    $result.exitCode = $process.ExitCode
    if ($process.ExitCode -ne 0) { throw "The application exited with code $($process.ExitCode)." }
    $result.checks.Add('The application closed normally with exit code 0.')
}

. (Join-Path $PSScriptRoot 'Windows-SmokeDrag.ps1')
. (Join-Path $PSScriptRoot 'Windows-SmokeSubtitles.ps1')
. (Join-Path $PSScriptRoot 'Windows-SmokeState.ps1')
. (Join-Path $PSScriptRoot 'Windows-SmokePicker.ps1')
. (Join-Path $PSScriptRoot 'Windows-SmokeDesign.ps1')
. (Join-Path $PSScriptRoot 'Windows-BackdropChecks.ps1')
. (Join-Path $PSScriptRoot 'Windows-IconChecks.ps1')
. (Join-Path $PSScriptRoot 'Windows-SmokeBackdrop.ps1')
. (Join-Path $PSScriptRoot 'Windows-BackdropState.ps1')
. (Join-Path $PSScriptRoot 'Windows-WindowGeometry.ps1')
Initialize-NativeAutomation

$temporary = Join-Path ([IO.Path]::GetTempPath()) "NoPlayer-smoke-$([Guid]::NewGuid().ToString('N'))"
$process = $null
$stdoutTask = $null
$stderrTask = $null
$backdropSettingsSnapshot = Backup-BackdropSettings 'NoPlayer'
$dragHelpers = [Collections.Generic.List[object]]::new()
$result = [ordered]@{
    startedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    scenario = $Scenario
    package = [IO.Path]::GetFileName($PackagePath)
    provenance = [ordered]@{
        packageSha256 = (Get-FileHash -LiteralPath $PackagePath -Algorithm SHA256).Hash.ToLowerInvariant()
        packageCommit = $null
        packageProductVersion = $null
        expectedPackageCommit = $ExpectedPackageCommit
        packageRunId = $PackageRunId
        scriptCommit = $ScriptCommit
    }
    passed = $false
    checks = [Collections.Generic.List[string]]::new()
    nativeInput = [Collections.Generic.List[object]]::new()
    dragAndDrop = [ordered]@{
        control = 'not-run'
        nativeVideo = 'not-run'
        playlist = 'not-run'
        subtitles = 'not-run'
    }
    cleanupErrors = [Collections.Generic.List[string]]::new()
    subtitleRendering = 'not-run'
    filePicker = 'not-run'
    designReview = 'not-run'
    exitCode = $null
    error = $null
}
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($PackagePath, $temporary)
    $configs = @(Get-ChildItem $temporary -Recurse -Filter '*.runtimeconfig.json')
    if ($configs.Count -ne 1) { throw 'Could not identify a single application in the portable zip.' }
    $executable = $configs[0].FullName -replace '\.runtimeconfig\.json$', '.exe'
    Confirm-PackageProvenance -ApplicationDll ($configs[0].FullName -replace '\.runtimeconfig\.json$', '.dll')
    $vlcVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo(
        (Join-Path $configs[0].Directory.FullName 'libvlc/win-x64/libvlc.dll')
    )
    $result.libVlc = [ordered]@{
        fileVersion = $vlcVersion.FileVersion
        productVersion = $vlcVersion.ProductVersion
    }
    $fixture = Join-Path $temporary 'playback.mp4'
    Copy-Item (Join-Path $PSScriptRoot '../tests/NoPlayer.App.Tests/Fixtures/smoke-playback.mp4') $fixture
    $start = [Diagnostics.ProcessStartInfo]::new($executable)
    $start.WorkingDirectory = $configs[0].Directory.FullName
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    if ($Scenario -eq 'full') { $start.ArgumentList.Add($fixture) }
    $process = [Diagnostics.Process]::Start($start)
    $result.processId = $process.Id
    $stdoutTask = $process.StandardOutput.ReadToEndAsync()
    $stderrTask = $process.StandardError.ReadToEndAsync()
    $startupTimer = [Diagnostics.Stopwatch]::StartNew()
    try {
        Wait-For -Description 'the main window' -Seconds 120 -Condition {
            $process.Refresh()
            $process.MainWindowHandle -ne [IntPtr]::Zero
        }
    } finally {
        $result.startupSeconds = $startupTimer.Elapsed.TotalSeconds
    }
    [NoPlayerSmokeWindow]::ShowWindow($process.MainWindowHandle, 9) | Out-Null
    [NoPlayerSmokeWindow]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    if ($Scenario -eq 'design-review') {
        Invoke-DesignReviewJourney
        Close-ApplicationCleanly -MaximizedCorner
        $result.startupError = Test-StartupErrorWindow -ApplicationDirectory $configs[0].Directory.FullName
        $result.passed = $true
        return
    }
    if ($Scenario -eq 'frosted-glass') {
        Invoke-BackdropPlayerJourney
        Close-ApplicationCleanly -MaximizedCorner
        $result.startupError = Test-StartupErrorWindow -ApplicationDirectory $configs[0].Directory.FullName
        $originalBackdrop = Get-Content "$EvidenceDirectory/backdrop/backdrop.json" -Raw | ConvertFrom-Json
        $result.reportedBackdropState = Invoke-BackdropStateProbe `
            -ApplicationDirectory $configs[0].Directory.FullName -ApplicationName NoPlayer `
            -EvidenceDirectory "$EvidenceDirectory/reported-backdrop-state" `
            -ExpectedPackageCommit $ExpectedPackageCommit -OriginalWindowEnvironment $originalBackdrop.windowEnvironment `
            -ExpectOpaque:($result.frostedGlass.status -eq 'unsupported')
        $result.passed = $true
        return
    }
    if ($Scenario -eq 'file-picker') {
        Invoke-FilePickerJourney -FixturePath $fixture
        Close-ApplicationCleanly
        $result.passed = $true
        return
    }
    if ($Scenario -eq 'icons') {
        $result['icons'] = Invoke-AppIconChecks -AutomationRoot $window -AppName NoPlayer `
            -EvidenceDirectory (Join-Path $EvidenceDirectory 'icons') `
            -CaptureWindow {param($name) Save-WindowImage $name | Out-Null}
        Close-ApplicationCleanly
        $result.passed = $true
        return
    }
    $buttonCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'PlayPauseButton'
    )
    $playButton = $null
    Wait-For -Description 'the playback button' -Condition {
        $script:playButton = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $buttonCondition)
        $null -ne $script:playButton
    }
    Wait-PlaybackState -Action Pause -Name initial-playing
    Set-TestPlaybackMuted
    $result.checks.Add('Portable executable started and opened the command-line media path.')
    $result['icons'] = Invoke-AppIconChecks -AutomationRoot $window -AppName NoPlayer `
        -EvidenceDirectory (Join-Path $EvidenceDirectory 'icons') `
        -CaptureWindow {param($name) Save-WindowImage $name | Out-Null}
    Start-Sleep -Milliseconds 700
    $first = Save-WindowImage 'playing-first'
    Start-Sleep -Seconds 2
    $second = Save-WindowImage 'playing-second'
    $colors = @($second | Sort-Object -Unique).Count
    $changedFraction = Compare-VideoSamples $first $second
    $result.videoSampleColors = $colors
    $result.playingChangedFraction = $changedFraction
    if ($colors -lt 32 -or $changedFraction -lt 0.005) {
        throw "The video surface did not show changing decoded frames (colors=$colors, changed=$changedFraction)."
    }
    $result.checks.Add('The visible H.264 video surface contains changing decoded frames.')

    $invoke = [Windows.Automation.InvokePattern]$playButton.GetCurrentPattern(
        [Windows.Automation.InvokePattern]::Pattern
    )
    $invoke.Invoke()
    Wait-PlaybackState -Action Play -Name button-paused
    Start-Sleep -Milliseconds 500
    $paused = Save-WindowImage 'paused'
    Start-Sleep -Milliseconds 900
    $stillPaused = Save-WindowImage 'paused-after'
    $pausedChange = Compare-VideoSamples $paused $stillPaused
    $result.pausedChangedFraction = $pausedChange
    if ($pausedChange -gt 0.005) { throw "Video kept changing while paused (changed=$pausedChange)." }
    $result.checks.Add('The accessible playback button pauses the video and the picture stays still.')
    $invoke.Invoke()
    Wait-PlaybackState -Action Pause -Name button-resumed
    Start-Sleep -Seconds 1
    $resumed = Save-WindowImage 'resumed'
    if ((Compare-VideoSamples $paused $resumed) -lt 0.005) {
        throw 'The video picture did not advance after resuming.'
    }
    $result.checks.Add('Playback resumes from the same accessible control.')

    # Establish a keyboard control case before any click on the native video.
    Focus-Application
    Save-InteractionState 'foreground-space-before'
    $result.foregroundKeyboard = 'running'
    try {
        Send-ApplicationKey -VirtualKey 0x20 -Name Space
        Wait-PlaybackState -Action Play -Name foreground-space-paused -Seconds 2
        $foregroundPaused = Save-WindowImage 'foreground-space-paused'
        Start-Sleep -Milliseconds 600
        $foregroundStillPaused = Save-WindowImage 'foreground-space-paused-after'
        $result.foregroundPausedChangedFraction = Compare-VideoSamples $foregroundPaused $foregroundStillPaused
        if ($result.foregroundPausedChangedFraction -gt 0.005) {
            throw 'Space without a native video click did not keep playback paused.'
        }
        Send-ApplicationKey -VirtualKey 0x20 -Name Space
        Wait-PlaybackState -Action Pause -Name foreground-space-resumed -Seconds 2
        Start-Sleep -Milliseconds 500
        $foregroundResumed = Save-WindowImage 'foreground-space-resumed'
        if ((Compare-VideoSamples $foregroundPaused $foregroundResumed) -lt 0.005) {
            throw 'Space without a native video click did not resume changing frames.'
        }
        $result.foregroundKeyboard = 'passed'
    } catch {
        $keyboardFailure = $_
        $result.foregroundKeyboard = 'failed'
        Invoke-KeyboardRouteDiagnostics -Name foreground-space-failure
        throw $keyboardFailure
    }

    $normalRect = [NoPlayerSmokeWindow+Rect]::new()
    if (-not [NoPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $normalRect)) {
        throw 'Could not record the normal window size.'
    }
    Assert-ApplicationForeground
    Save-InteractionState 'before-native-video-click'
    $nativeX = [int]($normalRect.Left + ($normalRect.Right - $normalRect.Left) * 0.5)
    $nativeY = [int]($normalRect.Top + ($normalRect.Bottom - $normalRect.Top) * 0.4)
    [NoPlayerSmokeWindow]::ClickAt($nativeX, $nativeY)
    $result.nativeInput.Add([ordered]@{
        action = 'native-video-click'
        x = $nativeX
        y = $nativeY
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
    Start-Sleep -Milliseconds 300
    Save-InteractionState 'after-native-video-click'
    Send-ApplicationKey -VirtualKey 0x20 -Name Space
    Save-InteractionState 'after-native-space'
    try {
        Wait-PlaybackState -Action Play -Name native-space-paused -Seconds 2
        Start-Sleep -Milliseconds 300
        $keyboardPaused = Save-WindowImage 'native-focus-keyboard-paused'
        Start-Sleep -Milliseconds 500
        $keyboardStillPaused = Save-WindowImage 'native-focus-keyboard-paused-after'
        Save-InteractionState 'native-space-pause-pixels'
        $result.nativeFocusPausedChangedFraction = Compare-VideoSamples $keyboardPaused $keyboardStillPaused
        if ($result.nativeFocusPausedChangedFraction -gt 0.005) {
            throw 'The native-video Space shortcut did not keep playback paused.'
        }
    } catch {
        $keyboardFailure = $_
        Invoke-KeyboardRouteDiagnostics -Name native-space-failure
        throw $keyboardFailure
    }
    Send-ApplicationKey -VirtualKey 0x20 -Name Space
    Wait-PlaybackState -Action Pause -Name native-space-resumed
    Start-Sleep -Milliseconds 700
    $keyboardResumed = Save-WindowImage 'native-focus-keyboard-resumed'
    $result.nativeFocusResumedChangedFraction = Compare-VideoSamples $keyboardPaused $keyboardResumed
    if ($result.nativeFocusResumedChangedFraction -lt 0.005) {
        throw 'The native-video Space shortcut did not resume changing video frames.'
    }
    $result.checks.Add('A real native-video click retains working Space pause and resume shortcuts.')
    Test-NativeVideoPointerControls
    Send-ApplicationKey -VirtualKey 0x7A -Name F11
    Wait-For -Description 'full screen' -Condition {
        $button = Find-VisibleAppControl 'FullscreenButton'
        $null -ne $button -and
            ([Windows.Automation.TogglePattern]$button.GetCurrentPattern(
                [Windows.Automation.TogglePattern]::Pattern
            )).Current.ToggleState -eq [Windows.Automation.ToggleState]::On
    }
    Move-PointerInVideo -Horizontal 0.4 -Vertical 0.4
    Save-WindowImage 'fullscreen-playing' | Out-Null
    Wait-For -Description 'automatically hidden full-screen controls' -Seconds 8 -Condition {
        $null -eq (Find-VisibleAppControl 'PlayPauseButton') -and
        $null -ne (Find-VisibleAppControl 'ProgressStrip')
    }
    Save-WindowImage 'fullscreen-hidden' | Out-Null
    # This is an OS pointer movement inside the native VLC surface, without a key
    # or accessibility invocation that could independently reveal the controls.
    Move-PointerInVideo -Horizontal 0.6 -Vertical 0.45
    Start-Sleep -Milliseconds 500
    Wait-For -Description 'controls revealed by native-video pointer movement' -Seconds 5 -Condition {
        $script:playButton = Find-VisibleAppControl 'PlayPauseButton'
        $null -ne $script:playButton -and $null -eq (Find-VisibleAppControl 'ProgressStrip')
    }
    Save-WindowImage 'fullscreen-pointer-revealed' | Out-Null
    $point = $playButton.GetClickablePoint()
    Assert-ApplicationForeground
    [NoPlayerSmokeWindow]::ClickAt([int]$point.X, [int]$point.Y)
    $result.nativeInput.Add([ordered]@{
        action = 'control-click'
        automationId = 'PlayPauseButton'
        x = [int]$point.X
        y = [int]$point.Y
        utc = [DateTimeOffset]::UtcNow.ToString('o')
    })
    Wait-PlaybackState -Action Play -Name fullscreen-button-paused
    Save-WindowImage 'fullscreen-paused' | Out-Null
    Send-ApplicationKey -VirtualKey 0x1B -Name Escape
    Wait-For -Description 'restoring the normal window after full screen' -Condition {
        $button = Find-VisibleAppControl 'FullscreenButton'
        $rect = [NoPlayerSmokeWindow+Rect]::new()
        $null -ne $button -and
        ([Windows.Automation.TogglePattern]$button.GetCurrentPattern(
            [Windows.Automation.TogglePattern]::Pattern
        )).Current.ToggleState -eq [Windows.Automation.ToggleState]::Off -and
        [NoPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $rect) -and
        [Math]::Abs(($rect.Right - $rect.Left) - ($normalRect.Right - $normalRect.Left)) -le 2 -and
        [Math]::Abs(($rect.Bottom - $rect.Top) - ($normalRect.Bottom - $normalRect.Top)) -le 2
    }
    Save-WindowImage 'windowed-after-fullscreen' | Out-Null
    $playButton = Find-VisibleAppControl 'PlayPauseButton'
    $invoke = [Windows.Automation.InvokePattern]$playButton.GetCurrentPattern(
        [Windows.Automation.InvokePattern]::Pattern
    )
    $invoke.Invoke()
    Wait-PlaybackState -Action Pause -Name windowed-resumed
    $result.checks.Add('Full-screen controls hide, return after OS pointer movement in native video, remain clickable, and restore the normal window.')

    $result.dragAndDrop.control = 'running'
    $receiver = Start-DragFixture -Mode Receive -Name control-receiver -Top 220
    $drop = Invoke-NativeFileDrop -Name control -MediaPath $fixture `
        -TargetX $receiver.Ready.centerX -TargetY $receiver.Ready.centerY
    if ($drop.effect -ne 'Copy' -or $null -ne $drop.error) {
        throw 'The ordinary Windows receiver did not accept the OS file drag. Application drag-and-drop is unverified; inspect the control evidence.'
    }
    Wait-For -Description 'the control receiver file payload' -Seconds 5 -Condition {
        Test-Path "$($receiver.Directory)/result.json"
    }
    $received = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText("$($receiver.Directory)/result.json"))
    if ($received.dropCount -ne 1 -or @($received.paths).Count -ne 1 -or $received.paths[0] -ne $fixture) {
        throw 'The control receiver did not receive the exact generated media path. Application file dragging is unverified.'
    }
    Save-WindowImage 'drag-control-received' -Handle ([IntPtr]$receiver.Ready.windowHandle) | Out-Null
    Complete-DragFixture $receiver
    $result.dragAndDrop.control = 'passed'

    $droppedMedia = Join-Path $temporary 'Dropped video 文件.mp4'
    $queuedMedia = Join-Path $temporary 'Queued video 文件.mp4'
    $subtitleFile = Join-Path $temporary 'External captions 字幕.srt'
    Copy-Item $fixture $droppedMedia
    Copy-Item (Join-Path $PSScriptRoot '../tests/NoPlayer.App.Tests/Fixtures/smoke-subtitle-background.mp4') $queuedMedia
    [IO.File]::WriteAllText($subtitleFile, "1`n00:00:00,000 --> 00:09:59,000`nNoPlayer native file-drop subtitle`n")
    $rect = [NoPlayerSmokeWindow+Rect]::new()
    if (-not [NoPlayerSmokeWindow]::GetWindowRect($process.MainWindowHandle, [ref] $rect)) {
        throw 'Could not locate the application for file dragging.'
    }
    $videoX = [int]($rect.Left + ($rect.Right - $rect.Left) * 0.3)
    $videoY = [int]($rect.Top + ($rect.Bottom - $rect.Top) * 0.4)
    $result.dragAndDrop.nativeVideo = 'running'
    $drop = Invoke-NativeFileDrop -Name native-video -MediaPath $droppedMedia -TargetX $videoX -TargetY $videoY
    if ($drop.effect -ne 'Copy' -or $null -ne $drop.error) {
        throw 'The native video area rejected the OS file drop after the control receiver passed.'
    }
    Focus-Application
    Wait-For -Description 'the media opened by dropping into native video' -Condition {
        $window.Current.Name.Contains([IO.Path]::GetFileName($droppedMedia)) -and
        (Find-VisibleAppControl 'PlayPauseButton').Current.Name -ceq 'Pause'
    }
    $firstDropFrame = Save-WindowImage 'native-drop-playing-first'
    Start-Sleep -Seconds 1
    $nextDropFrame = Save-WindowImage 'native-drop-playing-second'
    $result.droppedMediaChangedFraction = Compare-VideoSamples $firstDropFrame $nextDropFrame
    if ($result.droppedMediaChangedFraction -lt 0.005) {
        throw 'The dropped media path was displayed, but its video picture did not advance.'
    }
    $result.dragAndDrop.nativeVideo = 'passed'

    Click-AppControl 'PlaylistButton'
    Wait-For -Description 'the playlist drop target' -Condition { $null -ne (Find-VisibleAppControl 'PlaylistList') }
    $playlist = Find-VisibleAppControl 'PlaylistList'
    $bounds = $playlist.Current.BoundingRectangle
    $result.dragAndDrop.playlist = 'running'
    $drop = Invoke-NativeFileDrop -Name playlist -MediaPath $queuedMedia `
        -TargetX ([int]($bounds.X + $bounds.Width / 2)) -TargetY ([int]($bounds.Y + $bounds.Height / 2))
    if ($drop.effect -ne 'Copy' -or $null -ne $drop.error) {
        throw 'The playlist rejected the OS file drop after the control receiver passed.'
    }
    Focus-Application
    $itemCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem
    )
    $queuedNameCondition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::NameProperty, [IO.Path]::GetFileName($queuedMedia)
    )
    Wait-For -Description 'the appended playlist item' -Condition {
        $playlist.FindAll([Windows.Automation.TreeScope]::Descendants, $itemCondition).Count -eq 2 -and
        $null -ne $playlist.FindFirst([Windows.Automation.TreeScope]::Descendants, $queuedNameCondition)
    }
    if (-not $window.Current.Name.Contains([IO.Path]::GetFileName($droppedMedia))) {
        throw 'Dropping into the playlist unexpectedly replaced the currently playing media.'
    }
    Save-WindowImage 'playlist-drop-appended' | Out-Null
    Click-AppControl 'NextButton'
    Wait-For -Description 'playing the dropped playlist item' -Condition {
        $window.Current.Name.Contains([IO.Path]::GetFileName($queuedMedia)) -and
        (Find-VisibleAppControl 'PlayPauseButton').Current.Name -ceq 'Pause'
    }
    Save-WindowImage 'playlist-drop-next' | Out-Null
    $result.dragAndDrop.playlist = 'passed'
    Click-AppControl 'PlaylistButton'
    Wait-For -Description 'the playlist closing before subtitle capture' -Condition {
        $null -eq (Find-VisibleAppControl 'PlaylistList')
    }

    $beforeSubtitles = @(Read-SubtitleMenu 'tracks-before-subtitle-drop')
    if (@($beforeSubtitles | Where-Object name -NE 'Off').Count -ne 0) {
        throw 'The synthetic video unexpectedly started with a subtitle track.'
    }
    Wait-For -Description 'the plain video background without subtitle pixels' -Seconds 5 -Condition {
        $script:subtitleBackground = Capture-SubtitleFrame 'subtitle-background'
        $script:subtitleBackground.Pixels.Count -le 5
    }
    $result.dragAndDrop.subtitles = 'running'
    $drop = Invoke-NativeFileDrop -Name subtitles -MediaPath $subtitleFile -TargetX $videoX -TargetY $videoY
    if ($drop.effect -ne 'Copy' -or $null -ne $drop.error) {
        throw 'The native video area rejected the external subtitle drop after the control receiver passed.'
    }
    Focus-Application
    Wait-For -Description 'the external subtitle becoming available and selected' -Seconds 10 -Condition {
        $script:afterSubtitles = @(Read-SubtitleMenu 'tracks-after-subtitle-drop')
        @($script:afterSubtitles | Where-Object { $_.name -ne 'Off' -and $_.toggle -eq 'On' }).Count -eq 1 -and
        @($script:afterSubtitles | Where-Object { $_.name -eq 'Off' -and $_.toggle -eq 'Off' }).Count -eq 1
    }
    if (-not $window.Current.Name.Contains([IO.Path]::GetFileName($queuedMedia))) {
        throw 'Dropping an external subtitle unexpectedly replaced the media.'
    }
    $result.subtitleTracksBeforeDrop = $beforeSubtitles
    $result.subtitleTracksAfterDrop = $afterSubtitles
    if ($null -ne (Find-VisibleAppControl 'MessageCloseButton')) { Click-AppControl 'MessageCloseButton' }
    Start-Sleep -Milliseconds 300
    $result.subtitleRendering = 'running'
    Wait-For -Description 'the actual subtitle text becoming visible' -Seconds 5 -Condition {
        $script:subtitleVisible = Capture-SubtitleFrame 'subtitle-visible'
        $script:subtitleVisible.Pixels.Count -ge 30
    }
    $selectedSubtitle = @($afterSubtitles | Where-Object { $_.name -ne 'Off' -and $_.toggle -eq 'On' })[0].name
    Select-SubtitleMenuChoice 'Off'
    Wait-For -Description 'the actual subtitle text disappearing' -Seconds 5 -Condition {
        $script:subtitleOff = Capture-SubtitleFrame 'subtitle-off'
        $script:subtitleOff.Pixels.Count -le 5
    }
    Select-SubtitleMenuChoice $selectedSubtitle
    Wait-For -Description 'the same subtitle text returning without a seek input' -Seconds 5 -Condition {
        $script:subtitleRestored = Capture-SubtitleFrame 'subtitle-restored'
        $script:subtitleComparison = Compare-SubtitlePixels $subtitleVisible $script:subtitleRestored
        $script:subtitleComparison | ConvertTo-Json -Depth 5 -Compress |
            Add-Content "$EvidenceDirectory/subtitle-comparisons.jsonl"
        $script:subtitleComparison.passed
    }
    $result.subtitleRendering = [ordered]@{
        status = 'passed'
        backgroundBrightSamples = $subtitleBackground.Pixels.Count
        visibleBrightSamples = $subtitleVisible.Pixels.Count
        offBrightSamples = $subtitleOff.Pixels.Count
        restoredBrightSamples = $subtitleRestored.Pixels.Count
        restoredPixelCoverage = $subtitleComparison.coverage
        comparison = $subtitleComparison
        visiblePlaybackTime = $subtitleVisible.PlaybackTime
        restoredPlaybackTime = $subtitleRestored.PlaybackTime
        singleCueSeconds = @(0, 599)
        seekInputSent = $false
    }
    $result.dragAndDrop.subtitles = 'passed'
    $result.checks.Add('OS file dragging passed its ordinary-receiver control, replaced native-video media, appended a playable queue item, and rendered an external subtitle.')
    $result.checks.Add('The actual pixels of a single continuous subtitle disappear when disabled and return when re-enabled, without a seek input.')

    Close-ApplicationCleanly
    $result.passed = $true
} catch {
    $result.error = $_.ToString()
    if ($result.subtitleRendering -eq 'running') { $result.subtitleRendering = 'failed' }
    foreach ($key in @($result.dragAndDrop.Keys)) {
        if ($result.dragAndDrop[$key] -eq 'running') {
            $result.dragAndDrop[$key] = if ($key -eq 'control') { 'unverified' } else { 'failed' }
        }
    }
    if ($null -ne $process -and -not $process.HasExited -and $process.MainWindowHandle -ne [IntPtr]::Zero) {
        try { Save-WindowImage 'failure' | Out-Null } catch { Write-Warning "Failure screenshot unavailable: $_" }
        try { Save-InteractionState 'failure' } catch { Write-Warning "Failure input state unavailable: $_" }
    }
    throw
} finally {
    foreach ($helper in $dragHelpers) {
        try { Complete-DragFixture $helper }
        catch { $result.cleanupErrors.Add("Drag fixture cleanup: $_") }
    }
    if ($null -ne $process) {
        if (-not $process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $result.exitCode = $process.ExitCode
        if ($null -ne $stdoutTask) { $stdoutTask.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/stdout.log" }
        if ($null -ne $stderrTask) { $stderrTask.GetAwaiter().GetResult() | Set-Content "$EvidenceDirectory/stderr.log" }
        $process.Dispose()
    }
    try { Restore-BackdropSettings $backdropSettingsSnapshot }
    catch { $result.cleanupErrors.Add("Appearance settings restoration: $_") }
    $result.finishedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    try { Restore-DesignDisplay }
    catch { $result.cleanupErrors.Add("Display restoration: $_") }
    if ($result.cleanupErrors.Count -gt 0) { $result.passed = $false }
    $result | ConvertTo-Json -Depth 9 | Tee-Object -FilePath "$EvidenceDirectory/smoke-result.json" | Out-Host
    if (Test-Path $temporary) { Remove-Item $temporary -Recurse -Force }
    if ($result.cleanupErrors.Count -gt 0) {
        throw "Smoke-test fixture cleanup failed. See $EvidenceDirectory/smoke-result.json."
    }
}
