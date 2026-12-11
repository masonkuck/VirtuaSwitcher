using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace VirtuaSwitcher.Views;

/// <summary>
/// The "click the box, then press the keys" area. A plain ContentControl isn't exposed to
/// UI Automation, so screen readers and test tools couldn't find or focus it; this one is.
/// </summary>
public class ShortcutBox : ContentControl
{
    protected override AutomationPeer OnCreateAutomationPeer() => new ShortcutBoxAutomationPeer(this);

    private sealed class ShortcutBoxAutomationPeer(ShortcutBox owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
        protected override string GetClassNameCore() => nameof(ShortcutBox);
        protected override bool IsKeyboardFocusableCore() => true;
    }
}
