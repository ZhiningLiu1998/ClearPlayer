using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Win32;

// Shared by NoPlayer and NoZip; both repositories keep an identical copy (see docs/DESIGN.md).
namespace No.Appearance;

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

/// <summary>How the glass looks: frosted, the default, or liquid, whose chrome floats as panes over solid content.</summary>
public enum GlassStyle
{
    Frosted,
    Liquid
}

/// <summary>
/// Stores the glass strength and style beside the on or off choice of <see cref="IBackdropSettings"/>. A store that has
/// only the on or off choice still works: the strength is then 100 when on and 0 when off, and the style is not kept.
/// </summary>
public interface IGlassSettings : IBackdropSettings
{
    /// <summary>The saved strength, 0 to 100, or null when nothing usable is saved.</summary>
    int? LoadIntensity();

    /// <summary>Saves the strength; false when it could not be saved.</summary>
    bool SaveIntensity(int intensity);

    /// <summary>The saved style, or null when nothing usable is saved.</summary>
    GlassStyle? LoadStyle();

    /// <summary>Saves the style; false when it could not be saved.</summary>
    bool SaveStyle(GlassStyle style);
}

/// <summary>Reads the system settings that allow or block the frosted backdrop.</summary>
public interface IBackdropPolicy
{
    BackdropAvailability Read(TopLevel topLevel);
}

/// <summary>
/// Keeps the choices in the app's settings file (<see cref="AppSettingsFile"/>), beside its other settings: on or off as
/// "frostedGlass", the strength as "glassIntensity" and the style as "glassStyle". Files of the app's earlier names are
/// read only while the file does not exist and are never changed. A value that is missing or unusable is not rewritten.
/// </summary>
public sealed class BackdropSettingsFile : IGlassSettings
{
    private const string Key = "frostedGlass";
    private const string IntensityKey = "glassIntensity";
    private const string StyleKey = "glassStyle";
    private readonly AppSettingsFile _file;

    public BackdropSettingsFile(AppSettingsFile file) => _file = file ?? throw new ArgumentNullException(nameof(file));

    /// <param name="legacyPaths">The files of the app's earlier names, newest first.</param>
    public BackdropSettingsFile(string path, params string[] legacyPaths) : this(new AppSettingsFile(path, legacyPaths))
    {
    }

    /// <summary>
    /// %LOCALAPPDATA%\<paramref name="appName"/>\settings.json, for example NoPlayer's, with the same file of each
    /// earlier name, newest first.
    /// </summary>
    public static BackdropSettingsFile ForApp(string appName, params string[] legacyAppNames) =>
        new(AppSettingsFile.ForApp(appName, legacyAppNames));

    /// <summary>The saved choice, from the first of the file and the earlier files that exists, even if unreadable.</summary>
    public bool? Load() => _file.ReadBoolean(Key);

    // When the file cannot be written, the choice still applies for this session.
    public void Save(bool frostedGlass) => _file.Write(Key, frostedGlass);

    /// <summary>The saved whole number from 0 to 100; null for anything else, such as 101, 50.5 or "60".</summary>
    public int? LoadIntensity() => _file.ReadInteger(IntensityKey) is int value and >= 0 and <= 100 ? value : null;

    /// <summary>Saves the strength and, in the same write, whether the glass is on, which earlier versions read.</summary>
    public bool SaveIntensity(int intensity)
    {
        intensity = Math.Clamp(intensity, 0, 100);
        return _file.Write([
            KeyValuePair.Create<string, JsonNode?>(IntensityKey, JsonValue.Create(intensity)),
            KeyValuePair.Create<string, JsonNode?>(Key, JsonValue.Create(intensity > 0))
        ]);
    }

    /// <summary>"frosted" or "liquid", exactly; null for anything else.</summary>
    public GlassStyle? LoadStyle() => _file.ReadString(StyleKey) switch
    {
        "frosted" => GlassStyle.Frosted,
        "liquid" => GlassStyle.Liquid,
        _ => null
    };

    public bool SaveStyle(GlassStyle style) => _file.Write(StyleKey, style == GlassStyle.Liquid ? "liquid" : "frosted");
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
/// One native backdrop per window, through Avalonia's window transparency: Windows 11 acrylic of the windows behind,
/// or the macOS behind-window effect view, at a strength from 0, none, to 100. The window carries the "glass" class
/// only while the strength is above 0 and the platform reports a blur level. That report does not prove the blur is
/// visible: a reported acrylic level can still draw black, which is why software graphics adapters are gated
/// beforehand. The "liquid" class follows the style alone, with or without the blur. The effect is requested only
/// while the window is shown and not full screen; a closed window reads no more settings.
/// <see cref="Changed"/> is raised only when what it reports changes.
/// </summary>
public sealed class WindowBackdrop
{
    public const string GlassClass = "glass";
    public const string LiquidClass = "liquid";

    /// <summary>The strength until the user chooses one, and what turning the glass on restores when none was kept.</summary>
    public const int DefaultIntensity = 100;

    // How much of the chrome's colour gives way to the backdrop at full strength, as on the NoTools sidebar: the colour
    // keeps 82 % at strength 60 and 70 % at 100.
    private const double ChromeClear = 0.30;
    private const string TintKey = "GlassBaseBrush";
    private const string ChromeSecondaryKey = "ChromeSecondaryBrush";
    private const string AccentKey = "GlassAccentBrush";
    private const string LegacyName = "Frosted glass";
    private const string GlassName = "Glass";

    private static readonly IReadOnlyList<WindowTransparencyLevel> FrostLevels =
        [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur];

    // On Windows composition None is unsupported and only Transparent removes the blur visual;
    // macOS and redirected Windows windows take None.
    private static readonly IReadOnlyList<WindowTransparencyLevel> OpaqueLevels =
        [WindowTransparencyLevel.None, WindowTransparencyLevel.Transparent];

    private readonly Window _window;
    private readonly string _opaqueBackgroundKey;
    private readonly IBackdropSettings? _settings;
    private readonly IGlassSettings? _glass;
    private readonly IBackdropPolicy _policy;
    private readonly SolidColorBrush _tint = new(), _chromeSecondary = new(), _accent = new();
    private BackdropAvailability _system;
    private bool _refused;
    // The strength shown, the one last saved, and the one turning the glass on again restores.
    private int _intensity;
    private int _savedIntensity;
    private int _lastOn = DefaultIntensity;
    private GlassStyle _style;
    private bool _saveFailed;
    private bool _active;
    private bool _tinted;
    private IDisposable? _opaqueBackground;
    private bool _refreshQueued;
    private bool _closed;
    // Saves a strength the controls are still showing, before the window closes.
    private Action? _commit;
    private (BackdropAvailability Availability, bool Preferred, bool Active, int Intensity, GlassStyle Style, bool SaveFailed)
        _notified;

    private WindowBackdrop(Window window, string opaqueBackgroundKey, IBackdropSettings? settings, IBackdropPolicy policy)
    {
        _window = window;
        _opaqueBackgroundKey = opaqueBackgroundKey;
        _settings = settings;
        _glass = settings as IGlassSettings;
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

    /// <summary>
    /// The user's choice: true while the strength is above 0. Turning it off saves 0; turning it on saves the last
    /// strength above 0 that was kept, or <see cref="DefaultIntensity"/>.
    /// </summary>
    public bool Preferred
    {
        get => _intensity > 0;
        set
        {
            if (value != Preferred)
                SetIntensity(value ? _lastOn : 0);
        }
    }

    /// <summary>The strength shown, 0 to 100; 0 is no glass.</summary>
    public int Intensity => _intensity;

    /// <summary>
    /// Shows <paramref name="value"/>, clamped to 0 to 100, at once; with <paramref name="save"/> it is also kept. A
    /// strength that is already saved is not written again. When the save fails, the saved strength shows again and
    /// <see cref="SaveFailed"/> is set.
    /// </summary>
    public void SetIntensity(int value, bool save = true)
    {
        if (_closed)
            return;
        _intensity = Math.Clamp(value, 0, 100);
        if (save && _intensity != _savedIntensity)
        {
            if (Store(_intensity))
            {
                _savedIntensity = _intensity;
                if (_intensity > 0)
                    _lastOn = _intensity;
                _saveFailed = false;
            }
            else
            {
                _intensity = _savedIntensity;
                _saveFailed = true;
            }
        }
        Apply();
    }

    /// <summary>
    /// How the glass looks. Setting it saves it; when that fails, the style stays as it was and <see cref="SaveFailed"/>
    /// is set.
    /// </summary>
    public GlassStyle Style
    {
        get => _style;
        set
        {
            if (_closed || value == _style)
                return;
            if (_glass?.SaveStyle(value) == false)
                _saveFailed = true;
            else
            {
                _style = value;
                _saveFailed = false;
            }
            Apply();
        }
    }

    /// <summary>The last strength or style chosen could not be saved; cleared by the next save that succeeds.</summary>
    public bool SaveFailed => _saveFailed;

    public BackdropAvailability Availability =>
        _system != BackdropAvailability.Available ? _system
        : _refused ? BackdropAvailability.Unsupported
        : BackdropAvailability.Available;

    /// <summary>
    /// True while the platform reports a blur level and the window has the "glass" class; not a check that the
    /// blur is visible on screen.
    /// </summary>
    public bool IsActive => _active;

    /// <summary>
    /// Raised when <see cref="Availability"/>, <see cref="Preferred"/>, <see cref="IsActive"/>, <see cref="Intensity"/>,
    /// <see cref="Style"/> or <see cref="SaveFailed"/> changes.
    /// </summary>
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
        AutomationProperties.SetName(button, LegacyName);
        button.Click += (_, _) => Preferred = button.IsChecked == true;

        void Sync()
        {
            var available = Availability == BackdropAvailability.Available;
            var text = Describe(LegacyName);
            if (Availability == BackdropAvailability.Unsupported)
                button.IsVisible = false;
            else
                button.ClearValue(Visual.IsVisibleProperty);
            button.IsEnabled = available;
            button.IsChecked = available && Preferred;
            AutomationProperties.SetHelpText(button, available ? null : text);
            reason.Text = available ? "" : text;
            reason.IsVisible = !available && Availability != BackdropAvailability.Unsupported;
        }

        Changed += (_, _) => Sync();
        Sync();
    }

    /// <summary>
    /// Makes the glass controls. <paramref name="frosted"/> and <paramref name="liquid"/> choose the style: a click or
    /// Space chooses, the arrow keys move between them and choose, and Tab enters at the chosen one.
    /// <paramref name="strength"/>, 0 to 100, shows a strength at once while it moves; the strength is kept when a drag
    /// ends, 0.6 s after the last key or click on the track, when the slider leaves the screen, such as when Settings
    /// closes, or when the window closes. <paramref name="reading"/> shows
    /// the strength, or Off at 0. While the system or the platform rules the glass out, including where it can never
    /// work, the strength is disabled and <paramref name="reason"/> says why, in place and for assistive technology; the
    /// style stays available, since the liquid shapes need no blur. <paramref name="saveError"/> shows while
    /// <see cref="SaveFailed"/>. Visibility is left to the app.
    /// </summary>
    public void BindControls(RadioButton frosted, RadioButton liquid, Slider strength, TextBlock reading, TextBlock reason,
        TextBlock saveError)
    {
        ArgumentNullException.ThrowIfNull(frosted);
        ArgumentNullException.ThrowIfNull(liquid);
        ArgumentNullException.ThrowIfNull(strength);
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(saveError);
        AutomationProperties.SetName(strength, "Glass strength");
        var syncing = false;
        var dragging = false;
        var pending = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };

        void Commit()
        {
            pending.Stop();
            SetIntensity(_intensity);
        }

        _commit += Commit;
        pending.Tick += (_, _) => Commit();
        // Settings closing takes the slider off the screen: what it shows is kept at once, not 0.6 s later.
        strength.DetachedFromVisualTree += (_, _) =>
        {
            dragging = false;
            if (_intensity != _savedIntensity)
                Commit();
            else
                pending.Stop();
        };
        strength.PropertyChanged += (_, e) =>
        {
            if (syncing || e.Property != RangeBase.ValueProperty)
                return;
            SetIntensity((int)Math.Round(strength.Value), save: false);
            if (dragging)
                return;
            pending.Stop();
            pending.Start();
        };
        strength.AddHandler(Thumb.DragStartedEvent, (_, _) =>
        {
            dragging = true;
            pending.Stop();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        strength.AddHandler(Thumb.DragCompletedEvent, (_, _) =>
        {
            dragging = false;
            Commit();
        }, RoutingStrategies.Bubble, handledEventsToo: true);

        foreach (var (choice, style, other) in new[] { (frosted, GlassStyle.Frosted, liquid), (liquid, GlassStyle.Liquid, frosted) })
        {
            choice.IsCheckedChanged += (_, _) =>
            {
                if (syncing || choice.IsChecked != true)
                    return;
                Style = style;
                // A style that could not be saved is chosen again once the radio group has settled on this one.
                if (_style != style)
                    Dispatcher.UIThread.Post(Sync);
            };
            choice.KeyDown += (_, e) =>
            {
                if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down))
                    return;
                other.IsChecked = true;
                other.Focus(NavigationMethod.Directional);
                e.Handled = true;
            };
        }

        void Sync()
        {
            syncing = true;
            try
            {
                var available = Availability == BackdropAvailability.Available;
                var text = Describe(GlassName);
                strength.IsEnabled = available;
                if (strength.Value != _intensity)
                    strength.Value = _intensity;
                reading.Text = _intensity == 0 ? "Off" : _intensity.ToString(CultureInfo.InvariantCulture);
                AutomationProperties.SetHelpText(strength, available ? null : text);
                reason.Text = available ? "" : text;
                reason.IsVisible = !available;
                frosted.IsChecked = _style == GlassStyle.Frosted;
                liquid.IsChecked = _style == GlassStyle.Liquid;
                KeyboardNavigation.SetIsTabStop(frosted, _style == GlassStyle.Frosted);
                KeyboardNavigation.SetIsTabStop(liquid, _style == GlassStyle.Liquid);
                saveError.IsVisible = _saveFailed;
            }
            finally
            {
                syncing = false;
            }
        }

        Changed += (_, _) => Sync();
        Sync();
    }

    private void Start()
    {
        _intensity = _savedIntensity = _glass?.LoadIntensity() ?? (_settings?.Load() == false ? 0 : DefaultIntensity);
        if (_intensity > 0)
            _lastOn = _intensity;
        _style = _glass?.LoadStyle() ?? GlassStyle.Frosted;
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
        _window.ActualThemeVariantChanged += (_, _) => Tint();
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
    private bool Wanted => !_closed && _intensity > 0 && _system == BackdropAvailability.Available && _window.IsVisible
                           && _window.WindowState != WindowState.FullScreen;

    // Keeps a strength: in the glass store when there is one, otherwise as the on or off choice when that changed.
    private bool Store(int intensity)
    {
        if (_glass is not null)
            return _glass.SaveIntensity(intensity);
        if (intensity > 0 != _savedIntensity > 0)
            _settings?.Save(intensity > 0);
        return true;
    }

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
        ShowStyle();
        NotifyIfChanged();
    }

    private void OnActualLevelChanged()
    {
        if (!Wanted)
            return;
        _refused = !IsFrost(_window.ActualTransparencyLevel);
        SetGlass(!_refused);
        ShowStyle();
        NotifyIfChanged();
    }

    // The liquid shapes follow the style alone; their light edge shows only with the glass. Then the glass tones.
    private void ShowStyle()
    {
        _window.Classes.Set(LiquidClass, _style == GlassStyle.Liquid);
        Tint();
    }

    // While the glass shows: the chrome colour at the strength, and the tones drawn on it deepened just enough to keep
    // their contrast over a black or a white desktop right under the glass, so nothing about the system material is
    // assumed: 4.5:1 for chrome secondary text, 3:1 for the accent glyph of a toggled button. The window's own resources
    // carry them; without the glass they are removed and the theme's brushes apply.
    private void Tint()
    {
        var theme = _window.ActualThemeVariant;
        if (!_active || ThemeColor("SurfaceBaseBrush", theme) is not { } chrome
            || ThemeColor("TextPrimaryBrush", theme) is not { } text || ThemeColor(ChromeSecondaryKey, theme) is not { } secondary
            || ThemeColor("AccentBrush", theme) is not { } accent || ThemeColor("FillSelectedBrush", theme) is not { } selected)
        {
            if (_tinted)
            {
                _window.Resources.Remove(TintKey);
                _window.Resources.Remove(ChromeSecondaryKey);
                _window.Resources.Remove(AccentKey);
                _tinted = false;
            }
            return;
        }
        _tint.Color = Color.FromArgb((byte)Math.Round(255 * (1 - _intensity / 100.0 * ChromeClear)), chrome.R, chrome.G, chrome.B);
        Color[] grounds = [Over(_tint.Color, Colors.Black), Over(_tint.Color, Colors.White)];
        _chromeSecondary.Color = Legible(secondary, text, grounds, 4.5);
        _accent.Color = Legible(accent, text, [Over(selected, grounds[0]), Over(selected, grounds[1])], 3);
        if (_tinted)
            return;
        _window.Resources[TintKey] = _tint;
        _window.Resources[ChromeSecondaryKey] = _chromeSecondary;
        _window.Resources[AccentKey] = _accent;
        _tinted = true;
    }

    // The theme's own colour, not this window's tinted one.
    private static Color? ThemeColor(string key, ThemeVariant theme) =>
        Application.Current is { } app && app.TryGetResource(key, theme, out var value) && value is ISolidColorBrush brush
            ? brush.Color
            : null;

    private static Color Over(Color top, Color under)
    {
        var alpha = top.A / 255.0;
        byte Mix(byte over, byte below) => (byte)Math.Round(below + (over - below) * alpha);
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    // The tone, or the least step toward `toward` that reaches the ratio on every ground.
    private static Color Legible(Color tone, Color toward, Color[] grounds, double ratio)
    {
        for (var step = 0; step < 20; step++)
        {
            var amount = step / 20.0;
            byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
            var candidate = Color.FromRgb(Mix(tone.R, toward.R), Mix(tone.G, toward.G), Mix(tone.B, toward.B));
            if (grounds.All(ground => Contrast(candidate, ground) >= ratio))
                return candidate;
        }
        return toward;
    }

    // WCAG 2 contrast and relative luminance.
    private static double Contrast(Color first, Color second)
    {
        double a = Luminance(first), b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(Color color) =>
        0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);

    private static double Channel(byte value)
    {
        var part = value / 255.0;
        return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }

    // Compares with the state last reported, not with the state on entry: a platform that reports the new level
    // synchronously, inside Apply, has already notified once.
    private void NotifyIfChanged()
    {
        var state = (Availability, Preferred, _active, _intensity, _style, _saveFailed);
        if (state == _notified)
            return;
        _notified = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Stop()
    {
        _commit?.Invoke();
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

    // The switch keeps its earlier name; the glass controls say Glass.
    private string Describe(string name) => Availability switch
    {
        BackdropAvailability.Available => name,
        BackdropAvailability.Unsupported when OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            => name + " needs Windows 11",
        BackdropAvailability.Unsupported => name + " isn't available on this system",
        BackdropAvailability.HighContrast => name + " is off in high contrast",
        BackdropAvailability.TransparencyOff when OperatingSystem.IsMacOS() => name + " is off because Reduce transparency is on",
        BackdropAvailability.TransparencyOff => name + " is off because transparency effects are off",
        BackdropAvailability.EnergySaver when OperatingSystem.IsMacOS() => name + " is off while Low Power Mode is on",
        BackdropAvailability.EnergySaver => name + " is off while energy saver is on",
        _ => name + " is off in a remote session"
    };
}
