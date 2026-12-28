using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Planner.App.Views;

/// <summary>
/// The window has no system frame (ExtendClientArea with no chrome): the top strip and the brand row move it, double-clicking
/// the strip maximises it, and the three buttons at the right of the strip are the minimise, maximise and close buttons.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>The last size and place while not maximised, kept so a maximised window saves the size it goes back to (#69).</summary>
    private (double Width, double Height, PixelPoint Position)? _normal;

    public MainWindow()
    {
        InitializeComponent();
        PositionChanged += (_, _) => KeepNormal();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Restore();
        FitToWorkingArea();
        KeepNormal();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty)
            KeepNormal();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (DataContext is ViewModels.MainViewModel model)
            model.RememberPlace(_normal is { } n
                ? new WindowPlacement(n.Width, n.Height, n.Position.X, n.Position.Y, WindowState == WindowState.Maximized)
                : null);
    }

    /// <summary>
    /// Keeps the size and place to go back to. A resize the window did not start itself (another program, a window manager) changes
    /// only the client size, so Width and Height follow it here; otherwise a restore after maximising, and the next start, would bring
    /// back the size from before (#187).
    /// </summary>
    private void KeepNormal()
    {
        if (WindowState != WindowState.Normal || !IsVisible)
            return;
        if (Math.Abs(Width - ClientSize.Width) > 0.5)
            Width = ClientSize.Width;
        if (Math.Abs(Height - ClientSize.Height) > 0.5)
            Height = ClientSize.Height;
        _normal = (Width, Height, Position);
    }

    /// <summary>
    /// Puts the window where the last run left it (#69). A place on no screen now (a monitor unplugged) is not used: the window keeps
    /// the default place, and only the size and the maximised state are restored.
    /// </summary>
    private void Restore()
    {
        if (DataContext is not ViewModels.MainViewModel { SavedWindow: { } saved })
            return;

        Width = Math.Max(saved.Width, MinWidth);
        Height = Math.Max(saved.Height, MinHeight);
        var areas = Screens.All.Select(s => (s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Scaling));
        if (saved.IsOnScreen(areas))
            Position = new PixelPoint(saved.X, saved.Y);
        if (saved.Maximised)
            WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// The first window could open with its foot, and the status bar, under the taskbar (#122). It is shrunk to the screen's working
    /// area when larger and moved inside it; a screen too small for the minimum size opens it maximised.
    /// </summary>
    private void FitToWorkingArea()
    {
        if (WindowState != WindowState.Normal || (Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen)
            return;

        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        double maxWidth = area.Width / scale, maxHeight = area.Height / scale;
        if (MinWidth > maxWidth || MinHeight > maxHeight)
        {
            WindowState = WindowState.Maximized;
            return;
        }

        Width = Math.Min(Width, maxWidth);
        Height = Math.Min(Height, maxHeight);

        // The system may place a window that fits so that its foot is under the taskbar; it is moved inside the working area.
        int width = (int)Math.Ceiling(Width * scale), height = (int)Math.Ceiling(Height * scale);
        Position = new PixelPoint(
            Math.Clamp(Position.X, area.X, Math.Max(area.X, area.Right - width)),
            Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - height)));
    }

    private void OnDragRegionPressed(object? sender, PointerPressedEventArgs e)
    {
        // A press on a control inside the strip (a button, a box, the look list) is that control's, not a drag.
        if (sender is Visual strip && !Controls.WindowChrome.StartsDrag(e.Source as Visual, strip))
            return;
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnDragRegionDoubleTapped(object? sender, TappedEventArgs e) => ToggleMaximised();

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object? sender, RoutedEventArgs e) => ToggleMaximised();

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximised() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
