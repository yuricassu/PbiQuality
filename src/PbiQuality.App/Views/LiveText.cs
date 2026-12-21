using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace PbiQuality.App.Views;

/// <summary>WPF does not announce live regions by itself. Call it when the binding of the text updates.</summary>
internal static class LiveText
{
    private static readonly ConditionalWeakTable<TextBlock, string> Announced = [];

    /// <summary>The text updated where the user cannot see it: nothing is said, and the next update counts as new.</summary>
    public static void Skip(TextBlock text) => Announced.Remove(text);

    /// <summary>Says the text (or the name given to it) to a screen reader, once: the binding also updates when it is the same.</summary>
    public static void Announce(TextBlock text)
    {
        var said = AutomationProperties.GetName(text) is { Length: > 0 } name ? name : text.Text;
        if (said == (Announced.TryGetValue(text, out var last) ? last : "")) return;
        Announced.AddOrUpdate(text, said);
        if (said.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
