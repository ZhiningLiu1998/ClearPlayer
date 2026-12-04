using System.Reflection;
using Avalonia.Controls;
using Xunit;

namespace No.Appearance.Tests;

/// <summary>
/// A headless window keeps the scaling it was made with. This stands in for a move to a screen with another one the way
/// the platform reports it: the window's scaling changes, then the platform's callback raises ScalingChanged.
/// </summary>
internal static class ScreenScaling
{
    public static void Set(TopLevel window, double scaling)
    {
        var impl = typeof(TopLevel).GetProperty("PlatformImpl")!.GetValue(window)!;
        var field = default(FieldInfo);
        for (var type = impl.GetType(); field is null && type is not null; type = type.BaseType)
            field = type.GetField("<RenderScaling>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(impl, scaling);
        var changed = (Action<double>?)impl.GetType().GetProperty("ScalingChanged")!.GetValue(impl);
        Assert.NotNull(changed);
        changed(scaling);
        Assert.Equal(scaling, window.RenderScaling);
    }
}
