using System.Runtime.CompilerServices;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace PbiQuality.App.Views;

/// <summary>WPF does not announce live regions by itself. Call it when the binding of the text updates.</summary>
internal static class LiveText
{
    private static readonly ConditionalWeakTable<TextBlock, string> Announced = [];

    /// <summary>Says the text to a screen reader, once: the binding also updates when the text is the same.</summary>
    public static void Announce(TextBlock text)
    {
        if (text.Text == (Announced.TryGetValue(text, out var last) ? last : "")) return;
        Announced.AddOrUpdate(text, text.Text);
        if (text.Text.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
