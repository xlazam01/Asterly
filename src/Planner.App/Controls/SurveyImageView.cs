using System.Runtime.InteropServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Planner.App.Theme;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// Draws a survey cutout from a file with the panel outlines of a mosaic (or the placed frame's outline for a single frame)
/// and the north and east directions. At night the picture is turned into dim red by its brightness, so no colour image shows.
/// Without the picture (switched off, loading or not reachable) the same outlines, the target's ellipse and the compass are drawn
/// on a plain sky of the same shape (#295), so the mosaic and the frame's turn always show; the ellipse is drawn on the survey
/// picture too (#306). It draws what it is given; it fetches nothing and decides nothing. Dragging on the picture moves the frame
/// or the whole mosaic with the pointer from where it was grabbed (#306): MoveCommand gets the new centre, as fractions of the
/// picture (#58). A press alone moves nothing, and nothing moves while MoveCommand cannot execute (the Lock box).
/// </summary>
public sealed class SurveyImageView : Control
{
    public static readonly StyledProperty<string?> ImagePathProperty =
        AvaloniaProperty.Register<SurveyImageView, string?>(nameof(ImagePath));

    public static readonly StyledProperty<CutoutPlan?> PlanProperty =
        AvaloniaProperty.Register<SurveyImageView, CutoutPlan?>(nameof(Plan));

    public static readonly StyledProperty<IReadOnlyList<FramePoint>?> OutlineProperty =
        AvaloniaProperty.Register<SurveyImageView, IReadOnlyList<FramePoint>?>(nameof(Outline));

    public static readonly StyledProperty<ICommand?> MoveCommandProperty =
        AvaloniaProperty.Register<SurveyImageView, ICommand?>(nameof(MoveCommand));

    public static readonly StyledProperty<double> PictureOpacityProperty =
        AvaloniaProperty.Register<SurveyImageView, double>(nameof(PictureOpacity), 1.0);

    public static readonly StyledProperty<bool> ReserveProperty = AvaloniaProperty.Register<SurveyImageView, bool>(nameof(Reserve));

    private Bitmap? _original;
    private Bitmap? _night;
    private Point _grabbedAt;
    private FramePoint _grabbedCentre;

    static SurveyImageView()
    {
        AffectsRender<SurveyImageView>(ImagePathProperty, PlanProperty, OutlineProperty, PictureOpacityProperty);
        AffectsMeasure<SurveyImageView>(ImagePathProperty, PlanProperty, ReserveProperty);
    }

    public SurveyImageView()
    {
        ClipToBounds = true;   // a frame moved off the picture is cut at its edge
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public string? ImagePath { get => GetValue(ImagePathProperty); set => SetValue(ImagePathProperty, value); }

    public CutoutPlan? Plan { get => GetValue(PlanProperty); set => SetValue(PlanProperty, value); }

    /// <summary>
    /// While the picture is on its way, its place is held at the size the plan asks for, so it arriving moves nothing under it (#82,
    /// #260: the picture now comes first).
    /// </summary>
    /// <summary>#321: how opaque the survey picture is drawn, 0 to 1; the outlines stay fully drawn.</summary>
    public double PictureOpacity { get => GetValue(PictureOpacityProperty); set => SetValue(PictureOpacityProperty, value); }

    public bool Reserve { get => GetValue(ReserveProperty); set => SetValue(ReserveProperty, value); }

    /// <summary>The single frame's corners on the picture, as fractions; drawn instead of a plain border when set.</summary>
    public IReadOnlyList<FramePoint>? Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }

    public ICommand? MoveCommand { get => GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Centre() is not { } centre || MoveCommand is not { } command
            || !command.CanExecute(centre) || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        _grabbedAt = e.GetPosition(this);
        _grabbedCentre = centre;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ReferenceEquals(e.Pointer.Captured, this) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            Move(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (ReferenceEquals(e.Pointer.Captured, this))
            e.Pointer.Capture(null);
    }

    private void Move(PointerEventArgs e)
    {
        if (MoveCommand is not { } command || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var shift = e.GetPosition(this) - _grabbedAt;
        var point = new FramePoint(
            Math.Clamp(_grabbedCentre.X + shift.X / Bounds.Width, 0, 1), Math.Clamp(_grabbedCentre.Y + shift.Y / Bounds.Height, 0, 1));
        if (command.CanExecute(point))
            command.Execute(point);
    }

    /// <summary>The middle of what can be dragged: the whole mosaic, or the single frame; null when there is nothing to drag.</summary>
    private FramePoint? Centre()
    {
        if (Plan?.Request is null)
            return null;

        var corners = Plan.Frames.Count > 0 ? Plan.Frames.SelectMany(f => f).ToList() : Outline?.ToList();
        return corners is { Count: > 0 } ? new FramePoint(corners.Average(c => c.X), corners.Average(c => c.Y)) : null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ImagePathProperty)
            return;

        _original?.Dispose();
        _night?.Dispose();
        _original = null;
        _night = null;
        try
        {
            // Drawn once into a 32-bit bitmap, so a greyscale picture (NASA SkyView's DSS2 red, #295) can be turned red at night too.
            if (ImagePath is { } path && File.Exists(path))
            {
                using var decoded = new Bitmap(path);
                var colour = new RenderTargetBitmap(decoded.PixelSize, new Vector(96, 96));
                using (var context = colour.CreateDrawingContext())
                    context.DrawImage(decoded, new Rect(decoded.Size));
                _original = colour;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            _original = null;   // a damaged cached file simply shows nothing; the status line says what happened
        }
    }

    private const double MaxHeight = 640;

    protected override Size MeasureOverride(Size availableSize)
    {
        // #260: the full width of the pane, the height from the picture's shape (or the shape asked for, while it loads).
        var (pixelWidth, pixelHeight) = _original is { } original ? (original.PixelSize.Width, original.PixelSize.Height)
            : Plan is { Request: { } request } ? (request.WidthPx, request.HeightPx)
            : (0, 0);
        if (pixelWidth <= 0 || pixelHeight <= 0)
            return default;

        var width = double.IsInfinity(availableSize.Width) ? 520 : availableSize.Width;
        // #295: a north-up mosaic can stand upright; it is kept to a screen's height and centred, never stretched out of shape.
        var height = Math.Min(width * pixelHeight / pixelWidth, MaxHeight);
        return new Size(height * pixelWidth / pixelHeight, height);
    }

    public override void Render(DrawingContext context)
    {
        if (Plan?.Request is null || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var target = new Rect(Bounds.Size);
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        if (_original is { } original)
        {
            var night = ActualThemeVariant == NightPalette.Variant;
            var bitmap = night ? _night ??= RedBitmap.From(original) : original;
            using (context.PushOpacity(Math.Clamp(PictureOpacity, 0, 1)))
                context.DrawImage(bitmap, new Rect(bitmap.Size), target);
        }
        else
        {
            // #295: no picture, so a plain sky.
            context.DrawRectangle(ThemeBrush.Get(this, "AsterlyCardBrush"), new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1), target.Deflate(0.5), 8, 8);
        }

        // The target's ellipse to its scale and angle, on the plain sky and on the survey picture alike (#306).
        if (Plan.Target is { } sky)
            DrawTarget(context, line, sky, target, filled: _original is null);

        var pen = new Pen(line, 2);
        if (Plan is { Frames.Count: > 0 } plan)
        {
            // #295: every panel outlined, turned by the mosaic's angle on the north-up picture, and numbered at its middle as the
            // panel lines below it count them.
            Point At(FramePoint p) => new(p.X * target.Width, p.Y * target.Height);
            for (var i = 0; i < plan.Frames.Count; i++)
            {
                var corners = plan.Frames[i];
                var panel = new StreamGeometry();
                using (var g = panel.Open())
                {
                    g.BeginFigure(At(corners[0]), false);
                    foreach (var corner in corners.Skip(1))
                        g.LineTo(At(corner));
                    g.EndFigure(true);
                }
                context.DrawGeometry(null, pen, panel);
                var middle = new Point(corners.Average(c => c.X) * target.Width, corners.Average(c => c.Y) * target.Height);
                // #306: large, on a dark disc, so it reads on a bright patch of sky.
                var number = ThemeBrush.Text(this, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 22, line);
                var radius = Math.Max(number.Width, number.Height) / 2 + 5;
                using (context.PushOpacity(0.8))
                    context.DrawEllipse(ThemeBrush.Get(this, "AsterlyCardBrush"), null, middle, radius, radius);
                context.DrawText(number, middle - new Vector(number.Width / 2, number.Height / 2));
            }
        }
        else if (Outline is { Count: > 2 } outline)
        {
            // The frame where it is placed, and a small cross on the target it is placed around.
            Point At(FramePoint p) => new(p.X * target.Width, p.Y * target.Height);
            var frame = new StreamGeometry();
            using (var g = frame.Open())
            {
                g.BeginFigure(At(outline[0]), false);
                foreach (var corner in outline.Skip(1))
                    g.LineTo(At(corner));
                g.EndFigure(true);
            }
            context.DrawGeometry(null, pen, frame);
            var middle = target.Center;
            var thin = new Pen(line, 1);
            context.DrawLine(thin, middle - new Vector(6, 0), middle + new Vector(6, 0));
            context.DrawLine(thin, middle - new Vector(0, 6), middle + new Vector(0, 6));
        }
        else
        {
            context.DrawRectangle(null, pen, target.Deflate(1));
        }

        DrawCompass(context, line, Plan?.Request?.RotationDeg ?? 0.0, target);
    }

    /// <summary>
    /// The target as a dashed ellipse, its major axis turned by the tilt (counter-clockwise on the screen); lightly filled on the
    /// plain sky, an outline only on the survey picture so the object itself shows through (#306).
    /// </summary>
    private static void DrawTarget(DrawingContext context, IBrush brush, PictureTarget sky, Rect target, bool filled)
    {
        var scale = target.Width / sky.PictureWidthDeg;
        var centre = new Point(sky.Centre.X * target.Width, sky.Centre.Y * target.Height);
        var rx = sky.MajorDeg * scale / 2;
        var ry = sky.MinorDeg * scale / 2;
        var turn = Matrix.CreateTranslation(-centre.X, -centre.Y) * Matrix.CreateRotation(-sky.TiltDeg * Math.PI / 180.0)
            * Matrix.CreateTranslation(centre.X, centre.Y);
        using (context.PushTransform(turn))
        {
            if (filled)
                using (context.PushOpacity(0.25))
                    context.DrawEllipse(brush, null, centre, rx, ry);
            context.DrawEllipse(null, new Pen(brush, 1.5, new DashStyle(new double[] { 3, 2 }, 0)), centre, rx, ry);
        }
    }

    /// <summary>
    /// North and east as arrows in the lower left corner. The picture is turned counter-clockwise on the screen by the
    /// rotation, so north (up at rotation 0) points up and to the left by that angle and east a quarter turn on from it.
    /// </summary>
    private void DrawCompass(DrawingContext context, IBrush brush, double rotationDeg, Rect target)
    {
        var radians = rotationDeg * Math.PI / 180.0;
        var north = new Vector(-Math.Sin(radians), -Math.Cos(radians));
        var east = new Vector(-Math.Cos(radians), Math.Sin(radians));
        var origin = new Point(target.X + 44, target.Bottom - 44);
        var pen = new Pen(brush, 2);
        // A dot at the origin and an arrowhead on each line, so the compass is not read as the corner of a smaller frame (#79).
        context.DrawEllipse(brush, null, origin, 3, 3);
        foreach (var (direction, label) in new[] { (north, "N"), (east, "E") })
        {
            var tip = origin + direction * 30;
            context.DrawLine(pen, origin, tip);
            var side = new Vector(-direction.Y, direction.X);
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(tip + direction * 4, true);
                g.LineTo(tip - direction * 6 + side * 5);
                g.LineTo(tip - direction * 6 - side * 5);
                g.EndFigure(true);
            }
            context.DrawGeometry(brush, null, head);
            var text = ThemeBrush.Text(this, label, 12, brush);
            context.DrawText(text, tip + direction * 8 - new Vector(text.Width / 2, text.Height / 2));
        }
    }
}

/// <summary>A picture turned into red by its brightness, for night mode.</summary>
internal static class RedBitmap
{
    private const double Dimming = 0.85;

    public static Bitmap From(Bitmap source)
    {
        var size = source.PixelSize;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            source.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        // Pixels are blue, green, red, alpha; only red is kept, scaled by the picture's brightness.
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var brightness = 0.0722 * pixels[i] + 0.7152 * pixels[i + 1] + 0.2126 * pixels[i + 2];
            pixels[i] = 0;
            pixels[i + 1] = 0;
            pixels[i + 2] = (byte)Math.Round(brightness * Dimming);
            pixels[i + 3] = 255;
        }

        var result = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var frame = result.Lock();
        for (var row = 0; row < size.Height; row++)
            Marshal.Copy(pixels, row * stride, frame.Address + row * frame.RowBytes, stride);
        return result;
    }
}
