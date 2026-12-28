using Avalonia.Controls;
using Planner.App.Controls;
using Planner.App.ViewModels;

namespace Planner.App.Views;

public partial class ConditionsView : UserControl
{
    public ConditionsView()
    {
        InitializeComponent();
        // The dial's hour (its present, or the one pointed at) is the "now" ring on The night's bars in the right panel (#388).
        this.FindControl<KeogramView>("NightKeogram")!.PropertyChanged += (_, e) =>
        {
            if (e.Property == KeogramView.ReadoutProperty)
                (DataContext as MainViewModel)?.ShowTilesAt((e.NewValue as Planner.Core.KeogramInsight)?.AtUtc);
        };
    }
}
