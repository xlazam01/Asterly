using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.App.Views;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#380: a card's chevron folds it, a page's "Show cards" menu hides it, and both are still so after a restart.</summary>
public sealed class CardStateAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<(MainWindow Window, MainViewModel Model)> OpenAsync()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model, Width = 1400, Height = 2600 };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static CollapsibleCard Card(Window window, string id) =>
        window.GetVisualDescendants().OfType<CollapsibleCard>().Single(c => c.CardId == id && c.IsAttachedToVisualTree());

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task A_folded_card_and_a_hidden_card_are_still_so_after_a_restart()
    {
        var (window, model) = await OpenAsync();
        var twilight = Card(window, "sky.night");
        var moon = Card(window, "sky.moon");
        Assert.True(twilight.IsOpen);

        twilight.Toggle();                                   // the chevron
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        var menu = window.GetVisualDescendants().OfType<CardMenu>().Single(m => m.Name == "SkyCardMenu");
        menu.Fill();
        Assert.Contains("Moon", menu.Cards().Select(c => c.Title));
        model.Cards.SetHidden("sky.moon", true);              // what a ✓ in the menu does
        Dispatcher.UIThread.RunJobs();
        Assert.False(twilight.IsOpen);
        Assert.False(moon.IsVisible);
        Assert.Contains("Moon", menu.Cards().Select(c => c.Title));   // still listed, to bring it back
        window.Close();

        var (second, model2) = await OpenAsync();
        Assert.False(Card(second, "sky.night").IsOpen);
        Assert.False(Card(second, "sky.moon").IsVisible);
        Assert.True(model2.Cards.IsHidden("sky.moon"));

        model2.Cards.SetHidden("sky.moon", false);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Card(second, "sky.moon").IsVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task A_card_set_to_Pro_leaves_the_page_with_Pro_off_and_the_menu_marks_it()
    {
        var (window, model) = await OpenAsync();
        var moon = Card(window, "sky.moon");
        model.IsProMode = true;
        model.CardSettings.Pages.SelectMany(p => p.Cards).Single(r => r.Id == "sky.moon").Level = "Pro";   // the Settings switch
        Dispatcher.UIThread.RunJobs();
        Assert.True(moon.IsVisible);

        model.IsProMode = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(moon.IsVisible);
        var menu = window.GetVisualDescendants().OfType<CardMenu>().Single(m => m.Name == "SkyCardMenu");
        menu.Fill();
        var item = ((MenuFlyout)menu.Flyout!).Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Moon (Pro)");
        Assert.True(item.IsChecked);

        model.IsProMode = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(moon.IsVisible);
        window.Close();
    }

    /// <summary>Opens a page's "Show cards" menu as pressing the button does and gives the menu items it shows.</summary>
    private static List<MenuItem> Open(CardMenu menu)
    {
        menu.Flyout!.ShowAt(menu);
        Dispatcher.UIThread.RunJobs();
        var popup = (Avalonia.Controls.Primitives.Popup)typeof(Avalonia.Controls.Primitives.PopupFlyoutBase)
            .GetProperty("Popup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(menu.Flyout)!;
        Assert.True(popup.IsOpen);
        var presenter = Assert.IsType<MenuFlyoutPresenter>(popup.Child);
        presenter.UpdateLayout();
        return presenter.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible).ToList();
    }

    [AvaloniaTheory]
    [Trait("Requirement", "UI-002")]
    [InlineData("Sky", "SkyCardMenu")]
    [InlineData("Conditions", "TodayCardMenu")]
    [InlineData("Site", "SiteCardMenu")]
    public async Task The_Show_cards_button_opens_a_menu_with_the_pages_cards(string stage, string menuName)
    {
        // #439: the menu opened as a thin empty line; the tests above fill it without opening it.
        var (window, _) = await OpenAsync();
        window.FindControl<ListBox>("StageRail")!.Select(stage);
        Dispatcher.UIThread.RunJobs();
        // Sky and Moon's weeks ahead are worked out in the background and bring the Dark hours card when ready; wait for them, so the
        // menu is not opened before the page has all its cards (a race that failed CI on PR #460).
        await ((MainViewModel)window.DataContext!).Today.AheadLoading;
        Dispatcher.UIThread.RunJobs();
        var menu = window.GetVisualDescendants().OfType<CardMenu>().Single(m => m.Name == menuName);

        var shown = Open(menu);
        Assert.NotEmpty(shown);
        Assert.Equal(menu.Cards().Select(c => c.Title), shown.Select(i => ((string)i.Header!).Replace(" (Pro)", "")));
        Assert.All(shown, i => Assert.True(i.IsChecked));
        menu.Flyout!.Hide();
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task A_card_hidden_from_the_open_menu_is_still_listed_when_it_opens_again_and_a_Pro_card_says_so()
    {
        var (window, model) = await OpenAsync();
        var menu = window.GetVisualDescendants().OfType<CardMenu>().Single(m => m.Name == "SkyCardMenu");
        var moon = Open(menu).Single(i => (string?)i.Header == "Moon");
        moon.IsChecked = false;                                           // the click's toggle, then its Click
        moon.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.Cards.IsHidden("sky.moon"));                    // the store Settings › Cards writes
        Assert.False(Card(window, "sky.moon").IsVisible);
        menu.Flyout!.Hide();

        Assert.False(Open(menu).Single(i => (string?)i.Header == "Moon").IsChecked);   // still there, to bring it back
        menu.Flyout.Hide();

        model.Cards.SetHidden("sky.moon", false);
        model.CardSettings.Pages.SelectMany(p => p.Cards).Single(r => r.Id == "sky.moon").Level = "Pro";
        model.IsProMode = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Card(window, "sky.moon").IsVisible);
        Assert.True(Open(menu).Single(i => (string?)i.Header == "Moon (Pro)").IsChecked);
        menu.Flyout.Hide();
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_Cards_tab_of_Settings_lists_every_card_by_page_and_its_switch_hides_the_card()
    {
        var (window, model) = await OpenAsync();
        window.Height = 1400;
        model.Settings.SelectedTab = "Cards";
        model.IsSettingsOpen = true;
        Dispatcher.UIThread.RunJobs();

        var tab = window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "CardsSettings");
        Assert.True(tab.IsEffectivelyVisible);
        var texts = tab.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Sky and Moon", texts);
        Assert.Contains("Pro detail", texts);
        Assert.False(model.Settings.HasSaveAndReset);                  // each switch saves itself

        var switches = tab.GetVisualDescendants().OfType<ListBox>().ToList();
        Assert.Equal(CardCatalog.All.Count, switches.Count);
        var moon = switches.Single(s => s.DataContext is CardLevelRow { Id: "sky.moon" });
        moon.SelectedItem = "Off";
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.Cards.IsHidden("sky.moon"));

        window.CaptureRenderedFrame();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        frame.Save(Path.Combine(folder, "settings-cards.png"));

        model.IsSettingsOpen = false;
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();
        Assert.False(Card(window, "sky.moon").IsVisible);
        window.Close();
    }
}
