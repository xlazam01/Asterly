using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#430: each card Basic, Pro or Off, kept in app-settings.json, read from the #380 hiddenCards, and shown by one rule.</summary>
public sealed class CardLevelTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private string SettingsPath => Path.Combine(_data.Folder, AppSettings.FileName);

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now);
    }

    [Theory]
    [Trait("Requirement", "UI-002")]
    [InlineData(CardLevel.Basic, false, true)]
    [InlineData(CardLevel.Basic, true, true)]
    [InlineData(CardLevel.Pro, false, false)]
    [InlineData(CardLevel.Pro, true, true)]
    [InlineData(CardLevel.Off, false, false)]
    [InlineData(CardLevel.Off, true, false)]
    public void Basic_shows_in_both_views_Pro_only_with_Pro_on_and_Off_in_neither(CardLevel level, bool pro, bool shown) =>
        Assert.Equal(shown, CardCatalog.IsShown(level, pro));

    [Fact]
    public void The_defaults_are_todays_views_every_card_Basic_but_Pro_detail()
    {
        var vm = Create();
        Assert.Equal(CardLevel.Pro, vm.Cards.Level("pick.pro"));
        Assert.All(CardCatalog.All.Where(c => c.Id != "pick.pro"), c => Assert.Equal(CardLevel.Basic, vm.Cards.Level(c.Id)));
        Assert.False(vm.Cards.HasCardChoices);
    }

    [Fact]
    public void Every_card_id_in_the_views_is_in_the_catalogue()
    {
        var views = Path.Combine(HeadlessUiTests.RepositoryRoot(), "src", "Planner.App", "Views");
        var ids = Directory.GetFiles(views, "*.axaml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "CardId=\"([a-z.]+)\"").Select(m => m.Groups[1].Value))
            .Concat(new[] { "site.power", "site.light" })            // SitePanelView binds these from SiteDevicesViewModel.CardId
            .Distinct().ToList();
        Assert.True(ids.Count > 20);
        Assert.All(ids, id => Assert.NotNull(CardCatalog.Find(id)));
        Assert.Equal(CardCatalog.All.Count, CardCatalog.All.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void A_card_set_to_Pro_goes_with_Pro_off_and_comes_back_with_Pro_on_and_Off_hides_it_in_both()
    {
        var vm = Create();
        vm.Cards.SetLevel("sky.moon", CardLevel.Pro);
        vm.IsProMode = false;
        Assert.False(vm.Cards.IsShown("sky.moon"));
        Assert.False(vm.ShowProPanel);
        vm.IsProMode = true;
        Assert.True(vm.Cards.IsShown("sky.moon"));
        Assert.True(vm.ShowProPanel);

        vm.Cards.SetLevel("sky.moon", CardLevel.Off);
        Assert.False(vm.Cards.IsShown("sky.moon"));
        vm.IsProMode = false;
        Assert.False(vm.Cards.IsShown("sky.moon"));

        vm.Cards.SetLevel("pick.pro", CardLevel.Basic);                // Pro detail can be shown in Basic too
        Assert.True(vm.ShowProPanel);
    }

    [Fact]
    public void Levels_survive_a_restart_and_only_the_choices_are_written()
    {
        var first = Create();
        first.Cards.SetLevel("weather.sources", CardLevel.Pro);
        first.Cards.SetLevel("pick.pro", CardLevel.Basic);
        first.Cards.SetLevel("site.year", CardLevel.Off);
        first.Cards.SetLevel("site.year", CardLevel.Basic);            // back to the default: no entry

        var levels = JsonNode.Parse(File.ReadAllText(SettingsPath))!["cardLevels"]!.AsObject();
        Assert.Equal(new[] { "pick.pro", "weather.sources" }, levels.Select(p => p.Key).Order());
        Assert.Equal("pro", (string)levels["weather.sources"]!);
        Assert.Equal("basic", (string)levels["pick.pro"]!);

        var second = Create();
        Assert.Equal(CardLevel.Pro, second.Cards.Level("weather.sources"));
        Assert.Equal(CardLevel.Basic, second.Cards.Level("pick.pro"));
        Assert.Equal(CardLevel.Basic, second.Cards.Level("site.year"));
    }

    [Fact]
    public void Old_hidden_cards_load_as_Off_and_are_written_as_levels()
    {
        File.WriteAllText(SettingsPath,
            "{ \"hiddenCards\": [\"site.power\", \"today.outputs\", \"\"], \"cardLevels\": { \"today.outputs\": \"pro\", \"sky.map\": \"maybe\" } }");

        var vm = Create();
        Assert.Equal(CardLevel.Off, vm.Cards.Level("site.power"));
        Assert.Equal(CardLevel.Pro, vm.Cards.Level("today.outputs"));  // a level of its own wins over the old list
        Assert.Equal(CardLevel.Basic, vm.Cards.Level("sky.map"));       // a word it does not know reads as no choice

        vm.Cards.SetOpen("site.dome", false);                          // any save writes the new form
        var root = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        Assert.Null(root["hiddenCards"]);
        Assert.Equal("off", (string)root["cardLevels"]!["site.power"]!);
        Assert.Equal(CardLevel.Off, Create().Cards.Level("site.power"));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_page_menu_turns_a_card_Off_and_back_to_the_level_it_had()
    {
        var vm = Create();
        vm.Cards.SetLevel("sky.ahead", CardLevel.Pro);
        vm.Cards.SetHidden("sky.ahead", true);
        Assert.Equal(CardLevel.Off, vm.Cards.Level("sky.ahead"));
        vm.Cards.SetHidden("sky.ahead", false);
        Assert.Equal(CardLevel.Pro, vm.Cards.Level("sky.ahead"));

        vm.Cards.SetLevel("pick.pro", CardLevel.Off);                  // hidden in Settings: the menu gives back the default
        vm.Cards.SetHidden("pick.pro", false);
        Assert.Equal(CardLevel.Pro, vm.Cards.Level("pick.pro"));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_Settings_list_and_the_page_menu_agree_and_reset_brings_the_defaults_back()
    {
        var vm = Create();
        var cards = vm.CardSettings;
        Assert.Equal(new[] { "Today", "Weather", "Sky and Moon", "Site", "Targets", "Projects", "Framing", "Export" }, cards.Pages.Select(p => p.Page));
        var moon = cards.Pages.SelectMany(p => p.Cards).Single(r => r.Id == "sky.moon");
        var pro = cards.Pages.SelectMany(p => p.Cards).Single(r => r.Id == "pick.pro");
        Assert.Equal("Basic", moon.Level);
        Assert.Equal("Pro", pro.Level);
        Assert.Equal(new[] { "Basic", "Pro", "Off" }, CardLevelRow.Levels);

        var raised = new List<string?>();
        moon.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Cards.SetHidden("sky.moon", true);                          // the menu
        Assert.Equal("Off", moon.Level);
        Assert.Contains(nameof(CardLevelRow.Level), raised);

        pro.Level = "Off";                                             // the Settings switch
        Assert.True(vm.Cards.IsHidden("pick.pro"));
        Assert.True(cards.HasChoices);

        cards.ResetCommand.Execute(null);
        Assert.Equal("Basic", moon.Level);
        Assert.Equal("Pro", pro.Level);
        Assert.False(cards.HasChoices);
        Assert.False(Create().Cards.HasCardChoices);
    }
}
