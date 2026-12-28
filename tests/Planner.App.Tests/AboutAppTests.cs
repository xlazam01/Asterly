using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Weather;

namespace Planner.App.Tests;

/// <summary>#141: Settings, About lists every source with its licence and credit, the version and a disclaimer.</summary>
public sealed class AboutAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    [AvaloniaFact]
    [Trait("Requirement", "COND-006")]
    public async Task About_shows_the_version_and_every_source_with_its_licence_and_credit()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        model.Settings.SelectedTab = "About";
        model.IsSettingsOpen = true;
        Dispatcher.UIThread.RunJobs();

        var about = window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "AboutSettings");
        Assert.True(about.IsEffectivelyVisible);
        var texts = about.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Concat(t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? Array.Empty<string>())).ToList();

        Assert.Contains($"Asterly {Diagnostics.AppVersion}", texts);
        // The same credit lines the pages show beside their data.
        Assert.Contains(MetNorwayClient.Attribution, texts);
        Assert.Contains(SevenTimerClient.Attribution, texts);
        Assert.Contains(texts, t => t.StartsWith(OpenMeteoClient.Attribution));
        Assert.Contains(CutoutPlan.Credit, texts);
        // #326: every survey of the Framing picker lists its credit.
        Assert.All(SkySurveys.All, survey => Assert.Contains(survey.Credit, texts));
        Assert.Contains(texts, t => t.StartsWith("OpenNGC · CC BY-SA 4.0"));
        Assert.Contains(texts, t => t.StartsWith("Astronomy Engine · MIT"));
        Assert.Contains(texts, t => t.StartsWith("Asterly advises; you decide."));
        // #428: one quiet Ko-fi link, opened in the default browser, no tracking parameters.
        var support = about.GetVisualDescendants().OfType<HyperlinkButton>().Single(b => b.Name == "AboutSupportLink");
        Assert.Equal("Support Asterly on Ko-fi", support.Content);
        Assert.Equal("https://ko-fi.com/curlycz", support.NavigateUri?.AbsoluteUri.TrimEnd('/'));
        Assert.Empty(support.NavigateUri!.Query);
        // Nothing to save on About.
        Assert.False(model.Settings.HasSaveAndReset);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-006")]
    public async Task The_cup_beside_the_gear_opens_the_Ko_fi_page_on_every_page()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now);
        var opened = new List<string>();
        model.OpenUrl = opened.Add;
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        var cup = Named<Button>("SupportButton");
        Assert.True(cup.IsEffectivelyVisible);
        Assert.Contains(cup, Named<Grid>("AccountRow").GetVisualDescendants());
        Assert.Equal("Support Asterly on Ko-fi", Avalonia.Automation.AutomationProperties.GetName(cup));
        // Beside the gear, on its line; nothing on the planning pages themselves.
        var gear = Named<Button>("SettingsButton");
        Assert.True(cup.TranslatePoint(default, window)!.Value.X < gear.TranslatePoint(default, window)!.Value.X);
        Assert.Equal(gear.TranslatePoint(default, window)!.Value.Y, cup.TranslatePoint(default, window)!.Value.Y, 1);
        Assert.DoesNotContain(cup, Named<Border>("HeaderStrip").GetVisualDescendants());

        cup.Command!.Execute(null);
        Assert.Equal(new[] { "https://ko-fi.com/curlycz" }, opened);
        Assert.False(model.IsSettingsOpen);
        window.Close();
    }
}
