using Avalonia.Controls;
using Planner.App.ViewModels;

namespace Planner.App.Tests;

/// <summary>Chooses a stage in the rail by name, as a click on its line would; positions in the rail change as sub-pages are added (ADR 0006).</summary>
internal static class RailExtensions
{
    public static void Select(this ListBox rail, string stage) =>
        rail.SelectedItem = rail.Items.OfType<StageViewModel>().Single(s => s.Name == stage);
}
