using Avalonia;
using Avalonia.Media;

namespace Planner.App.Controls;

/// <summary>
/// A bindable way to choose how text is drawn: Avalonia's own text rendering option can be set but not bound. Set on the
/// window, it applies to everything inside it.
/// </summary>
public static class TextRendering
{
    public static readonly AttachedProperty<TextRenderingMode> ModeProperty =
        AvaloniaProperty.RegisterAttached<Visual, TextRenderingMode>("Mode", typeof(TextRendering), TextRenderingMode.SubpixelAntialias);

    static TextRendering() =>
        ModeProperty.Changed.AddClassHandler<Visual>((visual, change) =>
            RenderOptions.SetTextRenderingMode(visual, change.GetNewValue<TextRenderingMode>()));

    public static TextRenderingMode GetMode(Visual visual) => visual.GetValue(ModeProperty);

    public static void SetMode(Visual visual, TextRenderingMode value) => visual.SetValue(ModeProperty, value);
}
