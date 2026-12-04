using No.Appearance;

namespace NoPlayer.App;

/// <summary>NoPlayer's settings file and its three icons (Assets/AppIcons/noplayer-&lt;style&gt;.ico).</summary>
public static class AppIcons
{
    /// <summary>The icons, each read once, when it is first shown.</summary>
    public static AppIconAssets Assets { get; } = new("NoPlayer", "noplayer");

    /// <summary>Where NoPlayer keeps its settings: the current name, then the two earlier names, read only.</summary>
    public static AppSettingsFile SettingsFile() => AppSettingsFile.ForApp("NoPlayer", "LarryPlayer", "ClearPlayer");
}
