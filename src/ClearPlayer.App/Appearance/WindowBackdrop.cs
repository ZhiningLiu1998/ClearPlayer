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

// Shared by ClearPlayer and ClearArchive; both repositories keep an identical copy (see docs/DESIGN.md).
namespace Clear.Appearance;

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

/// <summary>Keeps the choice in a small JSON file. Read and write problems never reach the app.</summary>
public sealed class BackdropSettingsFile : IBackdropSettings
{
    private const string Key = "frostedGlass";
    private readonly string _path;

    public BackdropSettingsFile(string path) => _path = Path.GetFullPath(path);

    /// <summary>The file in the app's local data folder, for example %LOCALAPPDATA%\ClearPlayer\settings.json.</summary>
    public static BackdropSettingsFile ForApp(string appName) => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appName, "settings.json"));

    public bool? Load()
    {
        try
        {
            if (!File.Exists(_path))
                return null;
            using var document = JsonDocument.Parse(File.ReadAllBytes(_path));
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

/// <summary>The operating system's accessibility, power and session settings.</summary>
public static class SystemBackdropPolicy
{
    public static IBackdropPolicy Default { get; } = new SystemPolicy();

    private sealed class SystemPolicy : IBackdropPolicy
    {
        public BackdropAvailability Read(TopLevel topLevel)
        {
            if (OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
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
/// while the platform reports a blur level, so styles never turn translucent over nothing.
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

    /// <summary>True while the platform draws the blur and the window has the "glass" class.</summary>
    public bool IsActive => _active;

    public event EventHandler? Changed;

    /// <summary>Reads the system settings again and applies them.</summary>
    public void Refresh()
    {
        _system = _policy.Read(_window);
        Apply();
    }

    /// <summary>
    /// Makes <paramref name="button"/> the frosted-glass switch: name, state, clicks, and the reason when a
    /// system setting turns the frost off. Where it can never work (<see cref="BackdropAvailability.Unsupported"/>)
    /// the switch is hidden; otherwise IsVisible is left to the app's styles.
    /// </summary>
    public void BindSwitch(ToggleButton button)
    {
        ArgumentNullException.ThrowIfNull(button);
        AutomationProperties.SetName(button, "Frosted glass");
        ToolTip.SetShowOnDisabled(button, true);
        button.Click += (_, _) => Preferred = button.IsChecked == true;

        void Sync()
        {
            var available = Availability == BackdropAvailability.Available;
            var reason = Describe();
            if (Availability == BackdropAvailability.Unsupported)
                button.IsVisible = false;
            else
                button.ClearValue(Visual.IsVisibleProperty);
            button.IsEnabled = available;
            button.IsChecked = available && _preferred;
            ToolTip.SetTip(button, reason);
            AutomationProperties.SetHelpText(button, available ? null : reason);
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
            if (e.Property == Window.WindowStateProperty)
                Apply();
            else if (e.Property == TopLevel.ActualTransparencyLevelProperty)
                OnActualLevelChanged();
        };
        _window.Activated += (_, _) => Refresh();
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

    private bool Wanted => _preferred && _system == BackdropAvailability.Available
                                      && _window.WindowState != WindowState.FullScreen;

    private void Apply()
    {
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
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnActualLevelChanged()
    {
        if (!Wanted)
            return;
        _refused = !IsFrost(_window.ActualTransparencyLevel);
        SetGlass(!_refused);
        Changed?.Invoke(this, EventArgs.Empty);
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
        BackdropAvailability.Unsupported when _system == BackdropAvailability.Unsupported => "Frosted glass needs Windows 11",
        BackdropAvailability.Unsupported => "Frosted glass isn't available on this system",
        BackdropAvailability.HighContrast => "Frosted glass is off in high contrast",
        BackdropAvailability.TransparencyOff when OperatingSystem.IsMacOS() => "Frosted glass is off because Reduce transparency is on",
        BackdropAvailability.TransparencyOff => "Frosted glass is off because transparency effects are off",
        BackdropAvailability.EnergySaver when OperatingSystem.IsMacOS() => "Frosted glass is off while Low Power Mode is on",
        BackdropAvailability.EnergySaver => "Frosted glass is off while energy saver is on",
        _ => "Frosted glass is off in a remote session"
    };
}
