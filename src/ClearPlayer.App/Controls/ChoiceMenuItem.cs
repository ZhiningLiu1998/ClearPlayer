using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ClearPlayer.App.Controls;

/// <summary>A radio menu item that reports its checked state to assistive technology.</summary>
public sealed class ChoiceMenuItem : MenuItem
{
    public ChoiceMenuItem() => ToggleType = MenuItemToggleType.Radio;

    protected override Type StyleKeyOverride => typeof(MenuItem);

    protected override AutomationPeer OnCreateAutomationPeer() => new ChoicePeer(this);

    private sealed class ChoicePeer(ChoiceMenuItem owner) : MenuItemAutomationPeer(owner), IToggleProvider
    {
        public ToggleState ToggleState => Owner.IsChecked ? ToggleState.On : ToggleState.Off;

        public void Toggle() => Owner.RaiseEvent(new RoutedEventArgs(ClickEvent));
    }
}
