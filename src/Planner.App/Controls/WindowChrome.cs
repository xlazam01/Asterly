using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Planner.App.Controls;

/// <summary>The frameless window's own chrome rules, kept out of the window's code so they can be tested.</summary>
public static class WindowChrome
{
    /// <summary>
    /// Whether a press on the top strip moves the window. A press on any control in it (a button, a check box, the look list) is that
    /// control's: a move drag captures the pointer, so the control never sees the click. Only the strip itself and plain text drag.
    /// </summary>
    public static bool StartsDrag(Visual? source, Visual strip)
    {
        for (var visual = source; visual is not null && visual != strip; visual = visual.GetVisualParent())
            if (visual is TemplatedControl)
                return false;
        return true;
    }
}
