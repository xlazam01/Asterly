using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Planner.App.Theme;
using Planner.Core;
using SkiaSharp;

namespace Planner.App.Controls;

/// <summary>
/// The satellite loop's picture (#457): the frame scaled to fit with its proportions kept, the borders and coastlines over it, a ring
/// on the Site, the frame's time top left and EUMETSAT's credit bottom right whenever a frame is drawn. In the dark theme the picture
/// is dimmed; at night it becomes its brightness in red, dimmed (ADR 0005), as the Site map. Decoded pictures are kept while the
/// theme stays the same, so the loop plays without decoding each frame again.
/// </summary>
public sealed class SatelliteLoopView : Control
{
    public static readonly StyledProperty<string?> FramePathProperty = AvaloniaProperty.Register<SatelliteLoopView, string?>(nameof(FramePath));
    public static readonly StyledProperty<string?> BordersPathProperty = AvaloniaProperty.Register<SatelliteLoopView, string?>(nameof(BordersPath));
    public static readonly StyledProperty<SatelliteBox?> BoxProperty = AvaloniaProperty.Register<SatelliteLoopView, SatelliteBox?>(nameof(Box));
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<SatelliteLoopView, string?>(nameof(Label));
    public static readonly StyledProperty<string?> AttributionProperty = AvaloniaProperty.Register<SatelliteLoopView, string?>(nameof(Attribution));
    public static readonly StyledProperty<double> SiteXProperty = AvaloniaProperty.Register<SatelliteLoopView, double>(nameof(SiteX), 0.5);
    public static readonly StyledProperty<double> SiteYProperty = AvaloniaProperty.Register<SatelliteLoopView, double>(nameof(SiteY), 0.5);

    private readonly Dictionary<string, Bitmap?> _decoded = new();

    static SatelliteLoopView()
    {
        AffectsRender<SatelliteLoopView>(FramePathProperty, BordersPathProperty, BoxProperty, LabelProperty, AttributionProperty, SiteXProperty, SiteYProperty);
    }

    public SatelliteLoopView() => ActualThemeVariantChanged += (_, _) =>
    {
        _decoded.Clear();
        InvalidateVisual();
    };

    public string? FramePath { get => GetValue(FramePathProperty); set => SetValue(FramePathProperty, value); }

    public string? BordersPath { get => GetValue(BordersPathProperty); set => SetValue(BordersPathProperty, value); }

    public SatelliteBox? Box { get => GetValue(BoxProperty); set => SetValue(BoxProperty, value); }

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    public string? Attribution { get => GetValue(AttributionProperty); set => SetValue(AttributionProperty, value); }

    /// <summary>The Site's place on the picture, 0 to 1 from the left.</summary>
    public double SiteX { get => GetValue(SiteXProperty); set => SetValue(SiteXProperty, value); }

    /// <summary>The Site's place on the picture, 0 to 1 from the top.</summary>
    public double SiteY { get => GetValue(SiteYProperty); set => SetValue(SiteYProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width;
        var box = Box;
        var ratio = box is null ? 520.0 / 640.0 : (double)box.Height / box.Width;
        return new Size(width, Math.Min(width * ratio, 480));
    }

    private Bitmap? Picture(string? path, bool borders)
    {
        if (path is null)
            return null;
        if (_decoded.TryGetValue(path, out var known))
            return known;
        if (_decoded.Count > 64)
            _decoded.Clear();
        Bitmap? made = null;
        if (File.Exists(path))
        {
            using var decoded = SKBitmap.Decode(path);
            if (decoded is not null)
            {
                using var source = decoded.Copy(SKColorType.Bgra8888);
                var bytes = new byte[source.Width * source.Height * 4];
                if (source.RowBytes == source.Width * 4)
                    Marshal.Copy(source.GetPixels(), bytes, 0, bytes.Length);
                else
                    for (var y = 0; y < source.Height; y++)
                        Marshal.Copy(source.GetPixels() + y * source.RowBytes, bytes, y * source.Width * 4, source.Width * 4);
                var night = ActualThemeVariant == NightPalette.Variant;
                var pixels = new uint[source.Width * source.Height];
                for (var i = 0; i < pixels.Length; i++)
                {
                    // The borders are drawn light whatever their colour, so they read over dark cloud-free ground and bright cloud alike.
                    if (borders)
                    {
                        var a = bytes[4 * i + 3];
                        pixels[i] = LandscapePhoto.Pixel(230, 230, 230, a, night);
                    }
                    else
                    {
                        pixels[i] = LandscapePhoto.Pixel(bytes[4 * i], bytes[4 * i + 1], bytes[4 * i + 2], bytes[4 * i + 3], night);
                    }
                }

                made = LandscapePhoto.ToBitmap(pixels, source.Width, source.Height);
            }
        }

        _decoded[path] = made;
        return made;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, bounds, 3, 3);
        var frame = Picture(FramePath, borders: false);

        // The picture keeps its proportions, centred in the control.
        var ratio = Box is { } box ? (double)box.Width / box.Height : 640.0 / 520.0;
        var width = Math.Min(bounds.Width, bounds.Height * ratio);
        var height = width / ratio;
        var area = new Rect((bounds.Width - width) / 2, (bounds.Height - height) / 2, width, height);

        if (frame is not null)
            using (context.PushClip(area))
            using (context.PushOpacity(ActualThemeVariant == ThemeVariant.Light ? 1 : 0.85))
                context.DrawImage(frame, area);
        if (Picture(BordersPath, borders: true) is { } borders)
            using (context.PushOpacity(0.7))
                context.DrawImage(borders, area);

        var mark = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var shadow = new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 5);
        var site = new Point(area.X + SiteX * area.Width, area.Y + SiteY * area.Height);
        context.DrawEllipse(null, shadow, site, 9, 9);
        context.DrawEllipse(null, new Pen(mark, 2.5), site, 9, 9);

        if (frame is null)
        {
            var empty = ThemeBrush.Text(this, "No satellite picture kept yet. It loads while this page is shown and the MET Norway forecast is on.", 13,
                ThemeBrush.Get(this, "AsterlyDimBrush"));
            empty.MaxTextWidth = Math.Max(100, area.Width - 32);
            context.DrawText(empty, new Point(area.X + 16, area.Y + 16));
            return;
        }

        DrawTag(context, Label, area.TopLeft + new Point(6, 4), 13, "AsterlyLineBrush", right: false);
        DrawTag(context, Attribution, area.BottomRight + new Point(-6, -4), 11, "AsterlyDimBrush", right: true);
    }

    private void DrawTag(DrawingContext context, string? text, Point at, double size, string brush, bool right)
    {
        if (string.IsNullOrEmpty(text))
            return;
        var formatted = ThemeBrush.Text(this, text, size, ThemeBrush.Get(this, brush));
        var origin = right ? new Point(at.X - formatted.Width, at.Y - formatted.Height) : at;
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyCardBrush"), null, new Rect(origin.X - 4, origin.Y - 1, formatted.Width + 8, formatted.Height + 2), 2, 2);
        context.DrawText(formatted, origin);
    }
}
