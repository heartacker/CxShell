using Avalonia.Controls;

namespace CxShell.Controls;

/// <summary>
/// The glyph for the full screen mode that keeps the local taskbar reachable:
/// a screen outline with a filled strip docked inside its bottom edge. Shared
/// by the main window title bar, the detached window title bar and the floating
/// full screen bar so all three stay identical.
/// </summary>
public partial class TaskbarScreenGlyph : UserControl
{
    public TaskbarScreenGlyph()
    {
        InitializeComponent();
    }
}
