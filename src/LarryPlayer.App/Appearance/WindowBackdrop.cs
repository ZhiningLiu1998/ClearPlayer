using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Win32;

// Shared by LarryPlayer and LarryZip; both repositories keep an identical copy (see docs/DESIGN.md).
namespace Larry.Appearance;

/// <summary>Whether the frosted window backdrop can be shown, or what turns it off.</summary>
public enum BackdropAvailability
{
    Available,
    Unsupported,
    HighContrast,
    TransparencyOff,
    EnergySaver,
    RemoteSession
}

/// <summary>Stores whether the user wants the frosted backdrop.</summary>
public interface IBackdropSettings
{
    /// <summary>The saved choice, or null when nothing usable is saved.</summary>
    bool? Load();

    void Save(bool frostedGlass);
}

/// <summary>Reads the system settings that allow or block the frosted backdrop.</summary>
public interface IBackdropPolicy
{
    BackdropAvailability Read(TopLevel topLevel);
}

/// <summary>
/// Keeps the choice in a small JSON file. Read and write problems never reach the app. A legacy file, from the app's
/// earlier name, is read only while the file does not exist; it is never written or changed.
/// </summary>
public sealed class BackdropSettingsFile : IBackdropSettings
{
    private const string Key = "frostedGlass";
    private readonly string _path;
    private readonly string? _legacyPath;

    public BackdropSettingsFile(string path, string? legacyPath = null)
    {
        _path = Path.GetFullPath(path);
        _legacyPath = legacyPath is null ? null : Path.GetFullPath(legacyPath);
    }

    /// <summary>
    /// The file in the app's local data folder, for example %LOCALAPPDATA%\LarryPlayer\settings.json, and the one of
    /// <paramref name="legacyAppName"/> as the legacy file.
    /// </summary>
    public static BackdropSettingsFile ForApp(string appName, string? legacyAppName = null)
    {
        var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new(Path.Combine(data, appName, "settings.json"),
            legacyAppName is null ? null : Path.Combine(data, legacyAppName, "settings.json"));
    }

    /// <summary>The saved choice: from the file when it exists, even if unreadable, otherwise from the legacy file.</summary>
    public bool? Load()
    {
        try
        {
            var path = File.Exists(_path) ? _path : _legacyPath;
            if (path is null || !File.Exists(path))
                return null;
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty(Key, out var value)
                   && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(bool frostedGlass)
    {
        var temporary = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var stream = File.Create(temporary))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteBoolean(Key, frostedGlass);
                writer.WriteEndObject();
            }
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The choice still applies for this session.
        }
    }
}

/// <summary>
/// A graphics adapter as DXGI describes it; <paramref name="DrivesWindowMonitor"/> is true when one of its outputs is the
/// monitor that shows the window.
/// </summary>
public readonly record struct GraphicsAdapter(uint VendorId, uint DeviceId, uint Flags, bool DrivesWindowMonitor);

/// <summary>Whether the graphics adapters can render the system backdrop.</summary>
public enum GraphicsCapability
{
    Hardware,
    SoftwareOnly,
    Unknown
}

/// <summary>Classifies the adapters DXGI lists; pure, so it can be tested with any list.</summary>
public static class GraphicsAdapters
{
    private const uint SoftwareFlag = 2;         // DXGI_ADAPTER_FLAG_SOFTWARE
    private const uint MicrosoftVendor = 0x1414;
    private const uint BasicRenderDevice = 0x8C; // Microsoft Basic Render Driver, which may lack the software flag

    public static bool IsSoftware(GraphicsAdapter adapter) =>
        (adapter.Flags & SoftwareFlag) != 0
        || (adapter.VendorId == MicrosoftVendor && adapter.DeviceId == BasicRenderDevice);

    /// <summary>
    /// Decides on the adapter that drives the window's monitor, so a hardware GPU without outputs does not count:
    /// Hardware when that adapter is not a software adapter, SoftwareOnly when it is, Unknown when the list could
    /// not be read or no adapter drives the monitor.
    /// </summary>
    public static GraphicsCapability Classify(IReadOnlyCollection<GraphicsAdapter>? adapters)
    {
        var display = adapters?.Where(adapter => adapter.DrivesWindowMonitor).ToList();
        return display is null || display.Count == 0 ? GraphicsCapability.Unknown
            : display.Any(adapter => !IsSoftware(adapter)) ? GraphicsCapability.Hardware
            : GraphicsCapability.SoftwareOnly;
    }
}

/// <summary>The operating system's graphics, accessibility, power and session settings.</summary>
public static class SystemBackdropPolicy
{
    public static IBackdropPolicy Default { get; } = new SystemPolicy();

    private sealed class SystemPolicy : IBackdropPolicy
    {
        public BackdropAvailability Read(TopLevel topLevel)
        {
            if (OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                return BackdropAvailability.Unsupported;
            // Software rendering reports acrylic but draws black behind it; an unreadable list stays opaque too.
            if (OperatingSystem.IsWindows() && ReadWindowsGraphics(topLevel) != GraphicsCapability.Hardware)
                return BackdropAvailability.Unsupported;
            if (topLevel.PlatformSettings?.GetColorValues().ContrastPreference == ColorContrastPreference.High)
                return BackdropAvailability.HighContrast;
            if (OperatingSystem.IsWindows())
                return ReadWindows();
            if (OperatingSystem.IsMacOS())
                return ReadMacOS();
            return BackdropAvailability.Available;
        }
    }

    private sealed record DxgiAdapter(uint VendorId, uint DeviceId, uint Flags, IReadOnlyList<IntPtr> Monitors);

    private static IReadOnlyList<DxgiAdapter>? s_adapters;
    private static bool s_adaptersRead;

    /// <summary>
    /// The adapters and their output monitors are read once per process; the window's monitor is looked up on every
    /// read, so a move to a monitor of another adapter applies at the next refresh.
    /// </summary>
    /// <summary>Also used by <see cref="WindowCorners"/>.</summary>
    [SupportedOSPlatform("windows")]
    internal static GraphicsCapability ReadWindowsGraphics(TopLevel topLevel)
    {
        if (!s_adaptersRead)
        {
            s_adapters = ReadDxgiAdapters();
            s_adaptersRead = true;
        }
        if (s_adapters is null || topLevel.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd })
            return GraphicsCapability.Unknown;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        return GraphicsAdapters.Classify(s_adapters
            .Select(adapter => new GraphicsAdapter(adapter.VendorId, adapter.DeviceId, adapter.Flags,
                monitor != IntPtr.Zero && adapter.Monitors.Contains(monitor)))
            .ToList());
    }

    /// <summary>Null when DXGI cannot list the adapters.</summary>
    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<DxgiAdapter>? ReadDxgiAdapters()
    {
        try
        {
            var factoryInterface = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            if (CreateDXGIFactory1(ref factoryInterface, out var factory) < 0 || factory == IntPtr.Zero)
                return null;
            try
            {
                var enumerateAdapters = Marshal.GetDelegateForFunctionPointer<EnumAdapters1>(Method(factory, 12));
                var adapters = new List<DxgiAdapter>();
                for (uint index = 0; ; index++)
                {
                    var result = enumerateAdapters(factory, index, out var adapter);
                    if (result == NotFound)
                        return adapters;
                    if (result < 0 || adapter == IntPtr.Zero)
                        return null;
                    try
                    {
                        var describe = Marshal.GetDelegateForFunctionPointer<GetDesc1>(Method(adapter, 10));
                        if (describe(adapter, out var description) < 0 || ReadMonitors(adapter) is not { } monitors)
                            return null;
                        adapters.Add(new DxgiAdapter(description.VendorId, description.DeviceId, description.Flags, monitors));
                    }
                    finally
                    {
                        Marshal.Release(adapter);
                    }
                }
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return null;
        }
    }

    private static List<IntPtr>? ReadMonitors(IntPtr adapter)
    {
        var enumerateOutputs = Marshal.GetDelegateForFunctionPointer<EnumOutputs>(Method(adapter, 7));
        var monitors = new List<IntPtr>();
        for (uint index = 0; ; index++)
        {
            var result = enumerateOutputs(adapter, index, out var output);
            if (result == NotFound)
                return monitors;
            if (result < 0 || output == IntPtr.Zero)
                return null;
            try
            {
                var describe = Marshal.GetDelegateForFunctionPointer<GetOutputDesc>(Method(output, 7));
                if (describe(output, out var description) < 0)
                    return null;
                if (description.Monitor != IntPtr.Zero)
                    monitors.Add(description.Monitor);
            }
            finally
            {
                Marshal.Release(output);
            }
        }
    }

    private static IntPtr Method(IntPtr instance, int slot) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);

    private const int NotFound = unchecked((int)0x887A0002); // DXGI_ERROR_NOT_FOUND
    private const int MonitorDefaultToNearest = 2;            // MONITOR_DEFAULTTONEAREST

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter); // IDXGIFactory1 slot 12

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1(IntPtr adapter, out AdapterDescription description); // IDXGIAdapter1 slot 10

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumOutputs(IntPtr adapter, uint index, out IntPtr output); // IDXGIAdapter slot 7

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetOutputDesc(IntPtr output, out OutputDescription description); // IDXGIOutput slot 7

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OutputDescription // DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDescription // DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLowPart;
        public int AdapterLuidHighPart;
        public uint Flags;
    }

    [SupportedOSPlatform("windows")]
    private static BackdropAvailability ReadWindows()
    {
        if (GetSystemMetrics(RemoteSessionMetric) != 0)
            return BackdropAvailability.RemoteSession;
        if (TransparencyEffectsOff())
            return BackdropAvailability.TransparencyOff;
        if (GetSystemPowerStatus(out var power) && power.SystemStatusFlag == 1)
            return BackdropAvailability.EnergySaver;
        return BackdropAvailability.Available;
    }

    [SupportedOSPlatform("windows")]
    private static bool TransparencyEffectsOff()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is 0;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static BackdropAvailability ReadMacOS()
    {
        try
        {
            var workspace = SendPointer(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
            if (workspace != IntPtr.Zero
                && SendBool(workspace, sel_registerName("accessibilityDisplayShouldReduceTransparency")) != 0)
                return BackdropAvailability.TransparencyOff;

            // Low Power Mode exists on macOS 12 and later.
            var process = SendPointer(objc_getClass("NSProcessInfo"), sel_registerName("processInfo"));
            var lowPower = sel_registerName("isLowPowerModeEnabled");
            if (process != IntPtr.Zero
                && SendBool(process, sel_registerName("respondsToSelector:"), lowPower) != 0
                && SendBool(process, lowPower) != 0)
                return BackdropAvailability.EnergySaver;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        return BackdropAvailability.Available;
    }

    private const int RemoteSessionMetric = 0x1000; // SM_REMOTESESSION

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag; // 1 while battery or energy saver is on
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjectiveC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(ObjectiveC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPointer(IntPtr receiver, IntPtr selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(IntPtr receiver, IntPtr selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(IntPtr receiver, IntPtr selector, IntPtr argument);
}

/// <summary>
/// One native frosted backdrop per window, through Avalonia's window transparency: Windows 11 acrylic of
/// the windows behind, or the macOS behind-window effect view. The window carries the "glass" class only
/// while the platform reports a blur level. That report does not prove the blur is visible: a reported
/// acrylic level can still draw black, which is why software graphics adapters are gated beforehand.
/// The effect is requested only while the window is shown and not full screen; a closed window reads no
/// more settings. <see cref="Changed"/> is raised only when what it reports changes.
/// </summary>
public sealed class WindowBackdrop
{
    public const string GlassClass = "glass";

    private static readonly IReadOnlyList<WindowTransparencyLevel> FrostLevels =
        [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur];

    // On Windows composition None is unsupported and only Transparent removes the blur visual;
    // macOS and redirected Windows windows take None.
    private static readonly IReadOnlyList<WindowTransparencyLevel> OpaqueLevels =
        [WindowTransparencyLevel.None, WindowTransparencyLevel.Transparent];

    private readonly Window _window;
    private readonly string _opaqueBackgroundKey;
    private readonly IBackdropSettings? _settings;
    private readonly IBackdropPolicy _policy;
    private BackdropAvailability _system;
    private bool _refused;
    private bool _preferred;
    private bool _active;
    private IDisposable? _opaqueBackground;
    private bool _refreshQueued;
    private bool _closed;
    private (BackdropAvailability Availability, bool Preferred, bool Active) _notified;

    private WindowBackdrop(Window window, string opaqueBackgroundKey, IBackdropSettings? settings, IBackdropPolicy policy)
    {
        _window = window;
        _opaqueBackgroundKey = opaqueBackgroundKey;
        _settings = settings;
        _policy = policy;
    }

    /// <summary>
    /// Call from the window constructor, before it is shown. <paramref name="opaqueBackgroundKey"/> names the
    /// theme brush the window uses without frost. Without <paramref name="settings"/> the choice is kept in
    /// memory only.
    /// </summary>
    public static WindowBackdrop Attach(Window window, string opaqueBackgroundKey,
        IBackdropSettings? settings = null, IBackdropPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        var backdrop = new WindowBackdrop(window, opaqueBackgroundKey, settings, policy ?? SystemBackdropPolicy.Default);
        backdrop.Start();
        return backdrop;
    }

    /// <summary>The user's choice; true unless they turned the frost off. Setting it saves the choice.</summary>
    public bool Preferred
    {
        get => _preferred;
        set
        {
            if (_preferred == value)
                return;
            _preferred = value;
            _settings?.Save(value);
            Apply();
        }
    }

    public BackdropAvailability Availability =>
        _system != BackdropAvailability.Available ? _system
        : _refused ? BackdropAvailability.Unsupported
        : BackdropAvailability.Available;

    /// <summary>
    /// True while the platform reports a blur level and the window has the "glass" class; not a check that the
    /// blur is visible on screen.
    /// </summary>
    public bool IsActive => _active;

    /// <summary>Raised when <see cref="Availability"/>, <see cref="Preferred"/> or <see cref="IsActive"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Reads the system settings again and applies them; nothing once the window is closed.</summary>
    public void Refresh()
    {
        if (_closed)
            return;
        _system = _policy.Read(_window);
        Apply();
    }

    /// <summary>
    /// Makes <paramref name="button"/> the frosted-glass switch: name, state and clicks. While a system setting
    /// turns the frost off, the switch is disabled and <paramref name="reason"/> shows why, in place. Where it can
    /// never work (<see cref="BackdropAvailability.Unsupported"/>) both are hidden; otherwise IsVisible is left
    /// to the app's styles.
    /// </summary>
    public void BindSwitch(ToggleButton button, TextBlock reason)
    {
        ArgumentNullException.ThrowIfNull(button);
        ArgumentNullException.ThrowIfNull(reason);
        AutomationProperties.SetName(button, "Frosted glass");
        button.Click += (_, _) => Preferred = button.IsChecked == true;

        void Sync()
        {
            var available = Availability == BackdropAvailability.Available;
            var text = Describe();
            if (Availability == BackdropAvailability.Unsupported)
                button.IsVisible = false;
            else
                button.ClearValue(Visual.IsVisibleProperty);
            button.IsEnabled = available;
            button.IsChecked = available && _preferred;
            AutomationProperties.SetHelpText(button, available ? null : text);
            reason.Text = available ? "" : text;
            reason.IsVisible = !available && Availability != BackdropAvailability.Unsupported;
        }

        Changed += (_, _) => Sync();
        Sync();
    }

    private void Start()
    {
        _preferred = _settings?.Load() ?? true;
        _opaqueBackground = _window.Bind(TemplatedControl.BackgroundProperty, _window.GetResourceObservable(_opaqueBackgroundKey));
        _window.Bind(TopLevel.TransparencyBackgroundFallbackProperty, _window.GetResourceObservable(_opaqueBackgroundKey));

        _window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Visual.IsVisibleProperty)
                Apply();
            else if (e.Property == TopLevel.ActualTransparencyLevelProperty)
                OnActualLevelChanged();
        };
        _window.Activated += (_, _) => Refresh();
        _window.Closed += (_, _) => Stop();
        if (_window.PlatformSettings is { } platform)
        {
            EventHandler<PlatformColorValues> colorsChanged = (_, _) => QueueRefresh();
            platform.ColorValuesChanged += colorsChanged;
            _window.Closed += (_, _) => platform.ColorValuesChanged -= colorsChanged;
        }
        if (OperatingSystem.IsWindows())
            WatchWindowsSettings();
        Refresh();
    }

    // Windows reports transparency, contrast, power and session changes to the window, so a change made
    // while the window stays active, such as energy saver turning on during playback, applies at once.
    [SupportedOSPlatform("windows")]
    private void WatchWindowsSettings()
    {
        Win32Properties.CustomWndProcHookCallback hook = (IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (message is SettingChangeMessage or PowerBroadcastMessage or SessionChangeMessage)
                QueueRefresh();
            return IntPtr.Zero;
        };
        Win32Properties.AddWndProcHookCallback(_window, hook);
        var hwnd = _window.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle ? handle.Handle : IntPtr.Zero;
        var powerNotification = hwnd != IntPtr.Zero ? RegisterPowerSettingNotification(hwnd, ref s_powerSavingStatus, 0) : IntPtr.Zero;
        var sessionNotification = hwnd != IntPtr.Zero && WTSRegisterSessionNotification(hwnd, 0);
        _window.Closed += (_, _) =>
        {
            Win32Properties.RemoveWndProcHookCallback(_window, hook);
            if (powerNotification != IntPtr.Zero)
                UnregisterPowerSettingNotification(powerNotification);
            if (sessionNotification)
                WTSUnRegisterSessionNotification(hwnd);
        };
    }

    private void QueueRefresh()
    {
        if (_refreshQueued)
            return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    // Hidden and closed windows keep no native effect; showing requests it again. A minimized window keeps its
    // request: nothing measured shows that dropping it saves anything, and it avoids an unverified switch of the
    // chrome while the window is restored.
    private bool Wanted => !_closed && _preferred && _system == BackdropAvailability.Available && _window.IsVisible
                           && _window.WindowState != WindowState.FullScreen;

    private void Apply()
    {
        if (_closed)
            return;
        if (Wanted)
        {
            _window.TransparencyLevelHint = FrostLevels;
            _refused = !IsFrost(_window.ActualTransparencyLevel);
            SetGlass(!_refused);
        }
        else
        {
            // Opaque surfaces first, then remove the native effect underneath them.
            SetGlass(false);
            _window.TransparencyLevelHint = OpaqueLevels;
        }
        NotifyIfChanged();
    }

    private void OnActualLevelChanged()
    {
        if (!Wanted)
            return;
        _refused = !IsFrost(_window.ActualTransparencyLevel);
        SetGlass(!_refused);
        NotifyIfChanged();
    }

    // Compares with the state last reported, not with the state on entry: a platform that reports the new level
    // synchronously, inside Apply, has already notified once.
    private void NotifyIfChanged()
    {
        var state = (Availability, _preferred, _active);
        if (state == _notified)
            return;
        _notified = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Stop()
    {
        _closed = true;
        SetGlass(false);
        _window.TransparencyLevelHint = OpaqueLevels;
    }

    private void SetGlass(bool on)
    {
        if (on == _active)
            return;
        _active = on;
        if (on)
        {
            _opaqueBackground?.Dispose();
            _opaqueBackground = null;
            _window.Background = Brushes.Transparent;
        }
        else
        {
            _opaqueBackground = _window.Bind(TemplatedControl.BackgroundProperty, _window.GetResourceObservable(_opaqueBackgroundKey));
        }
        _window.Classes.Set(GlassClass, on);
    }

    private const uint SettingChangeMessage = 0x001A;  // WM_SETTINGCHANGE
    private const uint PowerBroadcastMessage = 0x0218; // WM_POWERBROADCAST
    private const uint SessionChangeMessage = 0x02B1;  // WM_WTSSESSION_CHANGE, e.g. a remote connection

    // GUID_POWER_SAVING_STATUS: battery or energy saver turned on or off.
    private static Guid s_powerSavingStatus = new("E00958C0-C213-4ACE-AC77-FECCED2EEEA5");

    [DllImport("user32.dll")]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags); // NOTIFY_FOR_THIS_SESSION

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);

    private static bool IsFrost(WindowTransparencyLevel level) =>
        level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur;

    private string Describe() => Availability switch
    {
        BackdropAvailability.Available => "Frosted glass",
        BackdropAvailability.Unsupported when OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            => "Frosted glass needs Windows 11",
        BackdropAvailability.Unsupported => "Frosted glass isn't available on this system",
        BackdropAvailability.HighContrast => "Frosted glass is off in high contrast",
        BackdropAvailability.TransparencyOff when OperatingSystem.IsMacOS() => "Frosted glass is off because Reduce transparency is on",
        BackdropAvailability.TransparencyOff => "Frosted glass is off because transparency effects are off",
        BackdropAvailability.EnergySaver when OperatingSystem.IsMacOS() => "Frosted glass is off while Low Power Mode is on",
        BackdropAvailability.EnergySaver => "Frosted glass is off while energy saver is on",
        _ => "Frosted glass is off in a remote session"
    };
}
