using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Planner.App.Theme;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using Planner.App.ViewModels;

namespace Planner.App.Controls;

/// <summary>
/// The site camera's live stream (#227): LibVLC plays <see cref="CameraDeviceViewModel.Stream"/> with the login as options while the Site
/// page is shown, and stops when the stream goes (page left, Site changed). Without LibVLC on the system it says so in place of the picture.
/// The video is a native window, so nothing is drawn over it: the move pad sits beside it. Night mode shows no colour picture, and a
/// native video cannot be turned red, so the stream stops in night mode and the card says so.
/// </summary>
public sealed class CameraLiveView : Decorator
{
    public static readonly StyledProperty<CameraDeviceViewModel?> CameraProperty =
        AvaloniaProperty.Register<CameraLiveView, CameraDeviceViewModel?>(nameof(Camera));

    private static LibVLC? _vlc;
    private static string? _vlcProblem;
    private MediaPlayer? _player;
    private CameraDeviceViewModel? _watched;
    private DispatcherTimer? _frames;

    /// <summary>How often the view checks that the video's time still advances; two checks without progress say the stream hangs.</summary>
    public static readonly TimeSpan FrameCheckEvery = TimeSpan.FromSeconds(2);

    public CameraDeviceViewModel? Camera { get => GetValue(CameraProperty); set => SetValue(CameraProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != CameraProperty)
            return;
        if (_watched is not null)
            _watched.PropertyChanged -= CameraChanged;
        _watched = Camera;
        if (_watched is not null)
            _watched.PropertyChanged += CameraChanged;
        Play();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Stop();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Play();
    }

    public CameraLiveView() => ActualThemeVariantChanged += (_, _) => Play();

    private void CameraChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CameraDeviceViewModel.Stream))
            Play();
    }

    private void Play()
    {
        Stop();
        if (Camera is not { Stream: { } stream } camera || VisualRoot is null)
            return;

        if (ActualThemeVariant == NightPalette.Variant)
        {
            Child = new TextBlock { Text = "No video in night mode.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            camera.Playing(false, "no video in night mode");
            return;
        }

        if (Vlc() is not { } vlc)
        {
            Child = new TextBlock { Text = _vlcProblem, TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            camera.Playing(false, _vlcProblem);
            return;
        }

        _player = new MediaPlayer(vlc);
        _player.Playing += (_, _) => Dispatcher.UIThread.Post(() => camera.Playing(true));
        _player.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() => camera.Playing(false, "the stream did not open"));
        _player.EndReached += (_, _) => Dispatcher.UIThread.Post(() => camera.Playing(false));
        Child = new LibVLCSharp.Avalonia.VideoView { MediaPlayer = _player };
        using var media = new Media(vlc, stream, camera.StreamOptions.ToArray());
        _player.Play(media);
        WatchFrames(_player, camera);
    }

    /// <summary>
    /// The corner mark's other half: a stream can hang without an error, so the video's time is compared every
    /// <see cref="FrameCheckEvery"/>. Two checks without progress mark it not live ("no new frames"); progress again marks it live.
    /// </summary>
    private void WatchFrames(MediaPlayer player, CameraDeviceViewModel camera)
    {
        long last = -1;
        var still = 0;
        _frames = new DispatcherTimer { Interval = FrameCheckEvery };
        _frames.Tick += (_, _) =>
        {
            if (!ReferenceEquals(player, _player))
                return;
            var time = player.Time;
            if (time > last)
            {
                still = 0;
                if (!camera.IsLive && last >= 0)
                    camera.Playing(true);
            }
            else if (++still == 2 && camera.IsLive)
            {
                camera.Playing(false, "no new frames");
            }

            last = time;
        };
        _frames.Start();
    }

    private void Stop()
    {
        _frames?.Stop();
        _frames = null;
        if (_player is { } player)
        {
            _player = null;
            // The video view hands its window back to the player when Avalonia tears the native control down, a moment after it leaves
            // the tree. Unhook the player here, while it is alive: a view still holding it would call a disposed player then, and the
            // native access violation ends the app.
            if (Child is LibVLCSharp.Avalonia.VideoView view)
                view.MediaPlayer = null;
            // Stopping blocks until the stream closes; off the interface thread so leaving the page stays quick.
            Task.Run(() =>
            {
                player.Stop();
                player.Dispose();
            });
        }

        Child = null;
    }

    /// <summary>The app's one LibVLC, made on first use; null when the system has none. On Windows its UDP ports stay on this PC (#438).</summary>
    public static LibVLC? Vlc()
    {
        if (_vlc is not null || _vlcProblem is not null)
            return _vlc;
        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            VlcLoopbackUdp.Install(Path.Combine(AppContext.BaseDirectory, "libvlc",
                "win-" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()));
            _vlc = new LibVLC("--no-audio");
        }
        catch (Exception ex) when (ex is VLCException or DllNotFoundException or TypeInitializationException or InvalidOperationException)
        {
            _vlcProblem = "The stream needs VLC's libvlc on this system; it was not found.";
        }

        return _vlc;
    }
}

/// <summary>
/// Pan, tilt and zoom for an ONVIF camera that has them: a move runs while its button is held and stops when it is let go.
/// </summary>
public sealed class CameraMovePad : Grid
{
    public static readonly StyledProperty<CameraDeviceViewModel?> CameraProperty =
        AvaloniaProperty.Register<CameraMovePad, CameraDeviceViewModel?>(nameof(Camera));

    public CameraMovePad()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto");
        RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto");
        Add("▲", "Tilt up", 0, 1, 0, 0.5, 0);
        Add("◀", "Pan left", 1, 0, -0.5, 0, 0);
        Add("▶", "Pan right", 1, 2, 0.5, 0, 0);
        Add("▼", "Tilt down", 2, 1, 0, -0.5, 0);
        Add("+", "Zoom in", 3, 0, 0, 0, 0.5);
        Add("−", "Zoom out", 3, 2, 0, 0, -0.5);
    }

    public CameraDeviceViewModel? Camera { get => GetValue(CameraProperty); set => SetValue(CameraProperty, value); }

    private void Add(string text, string name, int row, int column, double pan, double tilt, double zoom)
    {
        var button = new Button { Content = text, Width = 34, Height = 30, Margin = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        SetRow(button, row);
        SetColumn(button, column);
        // A Button marks the press handled, so the pad listens to handled events too.
        button.AddHandler(PointerPressedEvent, async (_, _) =>
        {
            if (Camera is { } camera)
                await camera.MoveAsync(pan, tilt, zoom);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        button.AddHandler(PointerReleasedEvent, async (_, _) =>
        {
            if (Camera is { } camera)
                await camera.StopAsync();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Children.Add(button);
    }
}

/// <summary>
/// A device's picture at the full width it is given, as tall as its proportions ask (up to <see cref="MaxPictureHeight"/>); at night its
/// brightness in red alone, like the survey picture (ADR 0005).
/// </summary>
public sealed class DevicePictureView : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<DevicePictureView, Bitmap?>(nameof(Source));

    /// <summary>#449: when set, only this circle of the picture is drawn, as a square as tall as <see cref="Side"/> allows.</summary>
    public static readonly StyledProperty<Engine.SkyCircle?> CircleProperty =
        AvaloniaProperty.Register<DevicePictureView, Engine.SkyCircle?>(nameof(Circle));

    /// <summary>#449: the largest side of the circle's square; the Site page sets the Sky dome's size, so the two stand the same height.</summary>
    public static readonly StyledProperty<double> SideProperty = AvaloniaProperty.Register<DevicePictureView, double>(nameof(Side), 520);

    private Bitmap? _nightOf;
    private Bitmap? _night;

    static DevicePictureView()
    {
        AffectsRender<DevicePictureView>(SourceProperty, CircleProperty);
        AffectsMeasure<DevicePictureView>(SourceProperty, CircleProperty, SideProperty);
    }

    public DevicePictureView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    public Engine.SkyCircle? Circle { get => GetValue(CircleProperty); set => SetValue(CircleProperty, value); }

    public double Side { get => GetValue(SideProperty); set => SetValue(SideProperty, value); }

    public const double MaxPictureHeight = 720;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 480 : availableSize.Width;
        if (Circle is not null)
        {
            var side = Math.Min(width, Side);
            return new Size(side, side);
        }

        var aspect = Source is { } source ? source.Size.Height / source.Size.Width : 9.0 / 16;
        return new Size(width, Math.Min(width * aspect, MaxPictureHeight));
    }

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source)
            return;
        var bitmap = source;
        if (ActualThemeVariant == NightPalette.Variant)
        {
            if (_nightOf != source)
                (_nightOf, _night) = (source, RedBitmap.From(source));
            bitmap = _night!;
        }

        if (Circle is { } circle)
        {
            // Only the sky: the square around the circle, clipped to the circle, so the black sides and the corner text are cut.
            var (left, top, size) = circle.SquareIn(bitmap.Size.Width, bitmap.Size.Height);
            if (size <= 0)
                return;
            var side = Math.Min(Bounds.Width, Bounds.Height);
            var target = new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
            using (context.PushGeometryClip(new EllipseGeometry(target)))
                context.DrawImage(bitmap, new Rect(left, top, size, size), target);
            return;
        }

        var scale = Math.Min(Bounds.Width / bitmap.Size.Width, Bounds.Height / bitmap.Size.Height);
        var drawn = bitmap.Size * scale;
        context.DrawImage(bitmap, new Rect(bitmap.Size), new Rect((Bounds.Width - drawn.Width) / 2, (Bounds.Height - drawn.Height) / 2, drawn.Width, drawn.Height));
    }
}
