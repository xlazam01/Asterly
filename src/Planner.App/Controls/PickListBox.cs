using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// The Pick list (#396). A ListBox drops its selection while it takes new rows, and the two-way binding does not push the current
/// target's row back by itself: a favourite changes the Score, the list is made again, and the row lost its highlight. This list is
/// told the current target's identifier and, once new rows are in, selects the row of that target if it has one.
/// </summary>
public sealed class PickListBox : ListBox
{
    public static readonly StyledProperty<string?> CurrentIdProperty = AvaloniaProperty.Register<PickListBox, string?>(nameof(CurrentId));

    /// <summary>The current target's identifier; the row of that target is the one highlighted.</summary>
    public string? CurrentId { get => GetValue(CurrentIdProperty); set => SetValue(CurrentIdProperty, value); }

    protected override Type StyleKeyOverride => typeof(ListBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
            Dispatcher.UIThread.Post(Restore, DispatcherPriority.Background);
    }

    private void Restore()
    {
        if (SelectedItem is null && CurrentId is { } id && ItemsSource?.OfType<PickRow>().FirstOrDefault(r => r.Id == id) is { } row)
            SelectedItem = row;
    }
}
