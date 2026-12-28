using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Export.Nina;

namespace Planner.App.Tests;

/// <summary>#71: Settings shows, then copies, the facts for a bug report, and never a secret or the Site's position.</summary>
public sealed class DiagnosticsAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _ninaFolder = Directory.CreateTempSubdirectory("asterly-diag-").FullName;
    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private const string MadeUpPassword = "pw-Kx81-secret", User = "observer-joe";

    public DiagnosticsAppTests() => File.WriteAllText(Path.Combine(_ninaFolder, StationsFile.FileName), """{ "stations": [] }""");

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_ninaFolder, recursive: true);
    }

    private async Task<MainViewModel> CreateAsync()
    {
        _data.WriteCatalogue();
        var nina = new StationsViewModel(_ninaFolder, new MemoryCredentialStore(),
            (_, _, _) => Task.FromResult(StationStatus.Of(new NinaStatus(true, "2.2.15.2", "3.2.0.9001", true, new[] { "L-Pro" }, Now, null))), () => Now)
        {
            FormName = "AstroPC", FormHost = "astropc", FormPort = "1888", FormUser = User, FormPassword = MadeUpPassword,
        };
        nina.AddCommand.Execute(null);
        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();

        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, stations: nina);
        await model.RefreshAsync();
        return model;
    }

    [Fact]
    [Trait("Requirement", "UI-006")]
    public async Task The_text_holds_the_listed_facts_and_none_of_a_password_user_name_or_coordinate()
    {
        var model = await CreateAsync();
        // A changed threshold, saved; and an error shown in the window.
        model.Settings.Groups.SelectMany(g => g.Rows).Single(r => r.Key == "baseScale").Text = "60";
        model.Settings.SaveCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();
        model.EditValue = null;
        model.SetSkyDarknessCommand.Execute(null);
        await model.SetSkyDarknessCommand.WaitAsync();

        var text = model.DiagnosticsText();

        Assert.Contains($"Asterly {Diagnostics.AppVersion}", text);
        Assert.Contains(".NET ", text);
        Assert.Contains($"Data folder: {Path.GetFileName(_data.Folder)}", text);
        Assert.Contains("Catalogue folder: catalogue", text);
        Assert.Contains("NINA: AstroPC, NINA 3.2.0.9001", text);
        Assert.Contains("Filter wheel connected", text);
        Assert.Contains("(default 80)", text);
        Assert.Contains(": 60", text);
        Assert.Contains("Sky darkness: enter a number first.", text);

        Assert.DoesNotContain(MadeUpPassword, text);
        Assert.DoesNotContain(User, text);
        Assert.DoesNotContain("50.0755", text);
        Assert.DoesNotContain("14.4378", text);
        Assert.DoesNotContain("50,0755", text);
        // Folders by name only: the path above them carries the Windows user name.
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('\\'), text);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task The_text_is_shown_on_the_page_before_Copy_is_offered_and_Copy_puts_exactly_it_on_the_clipboard()
    {
        var model = await CreateAsync();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        model.IsSettingsOpen = true;
        Dispatcher.UIThread.RunJobs();
        Control Named(string name) => window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

        Assert.False(Named("CopyDiagnosticsButton").IsEffectivelyVisible);
        Assert.False(Named("DiagnosticsBox").IsEffectivelyVisible);

        model.Settings.ShowDiagnosticsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named("DiagnosticsBox").IsEffectivelyVisible);
        Assert.Equal(model.Settings.DiagnosticsText, ((TextBox)Named("DiagnosticsBox")).Text);
        Assert.True(Named("CopyDiagnosticsButton").IsEffectivelyVisible);

        string? copied = null;
        model.Settings.CopyText = t => { copied = t; return Task.CompletedTask; };
        model.Settings.CopyDiagnosticsCommand.Execute(null);
        await model.Settings.CopyDiagnosticsCommand.WaitAsync();
        Assert.Equal(model.Settings.DiagnosticsText, copied);
        window.Close();
    }
}
