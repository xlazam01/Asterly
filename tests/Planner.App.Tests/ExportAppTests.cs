using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Export.Nina;

namespace Planner.App.Tests;

public sealed class ExportAppTests : IDisposable
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json");
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private const string FullRig = """
        { "schemaVersion": 1, "name": "full",
          "scope": { "name": "Refractor", "focalLengthMm": 550 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
          "filters": [ { "name": "IR Cut", "kind": "broadband", "role": "uvIrCut" }, { "name": "L-Pro", "kind": "broadband", "role": "lightPollution" },
                       { "name": "L-Extreme", "kind": "narrowband", "role": "dualBand" } ],
          "flatsMethod": "panel" }
        """;

    private MainViewModel Create(string? template, bool withBackupCandidate = false)
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "full.json"), FullRig);
        _data.WriteCatalogue();
        if (withBackupCandidate)
        {
            // North America Nebula: 40 degrees from M31 and high in the evening, so it can stand in as the backup.
            var fields = new string[32];
            Array.Fill(fields, "");
            (fields[0], fields[1], fields[2], fields[3], fields[4], fields[5], fields[6]) = ("NGC7000", "HII", "20:59:17.00", "+44:31:44.0", "Cyg", "120", "100");
            fields[28] = "North America Nebula";
            File.AppendAllText(Path.Combine(_data.Catalogue, "NGC.csv"), "\n" + string.Join(";", fields));
        }

        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, template)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "full",
        };
    }

    private static async Task Run(AsyncRelayCommand command)
    {
        command.Execute(null);
        await command.WaitAsync();
    }

    private static async Task<MainViewModel> ToExport(MainViewModel vm)
    {
        await vm.RefreshAsync();
        vm.SelectedPick = vm.Picks!.Rows.Single(r => r.Id == "NGC0224");
        vm.SelectedStage = vm.Stages[4];
        return vm;
    }

    // ---- labelled templates (#139) ---------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public async Task Export_starts_at_the_rigs_template_takes_another_for_one_export_and_goes_back_with_the_rig()
    {
        // Two labelled templates: Plain (a copy of the fixture) is the default of Rig "full"; Gone names a file that is not there.
        Directory.CreateDirectory(Path.Combine(_data.Folder, "nina", "templates"));
        File.Copy(Fixture, Path.Combine(_data.Folder, "nina", "templates", "plain.json"));
        File.WriteAllText(Path.Combine(_data.Folder, "nina", "templates.json"), """
            { "schemaVersion": 1, "templates": [
              { "label": "Plain", "file": "templates/plain.json", "defaultFor": ["full"] },
              { "label": "Gone", "file": "templates/gone.json" } ] }
            """);
        var vm = await ToExport(Create(Fixture));

        Assert.True(vm.HasTemplateChoices);
        Assert.Equal(new[] { "Plain", "Gone", MainViewModel.SettingsTemplateChoice }, vm.ExportTemplateChoices);
        Assert.Equal("Plain", vm.SelectedExportTemplate);                        // the Rig's default
        Assert.Empty(vm.ExportPreview!.Problems);

        vm.SelectedExportTemplate = "Gone";                                       // this export only
        Assert.Contains(vm.ExportPreview!.Problems, p => p.Contains("gone.json") && p.Contains("was not found"));

        vm.SelectedRig = "main";                                                  // a Rig without a default: the Settings file
        await vm.RigChangePlanning;
        Assert.Equal(MainViewModel.SettingsTemplateChoice, vm.SelectedExportTemplate);
        vm.SelectedRig = "full";
        await vm.RigChangePlanning;
        Assert.Equal("Plain", vm.SelectedExportTemplate);
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public async Task Without_a_list_there_is_no_template_choice()
    {
        var vm = await ToExport(Create(Fixture));

        Assert.False(vm.HasTemplateChoices);
        Assert.Equal(MainViewModel.SettingsTemplateChoice, vm.SelectedExportTemplate);
        Assert.Empty(vm.ExportPreview!.Problems);
    }

    // ---- the preview -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Every_stage_of_the_rail_is_built_now()
    {
        var vm = Create(Fixture);

        Assert.All(vm.Stages, s => Assert.True(s.IsAvailable));
        Assert.Equal(new[] { "Today", "Targets", "Frame", "Preflight", "Export", "Projects", "Weather", "Sky and Moon", "Site" }, vm.Stages.Select(s => s.Label));
        vm.SelectedStage = vm.Stages[4];
        Assert.True(vm.IsExportStage);
        Assert.True(vm.IsListStage);
        Assert.False(vm.IsPlaceholderStage);
        await Task.CompletedTask;
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public async Task The_preview_says_what_the_sequence_for_the_selected_target_would_hold()
    {
        var vm = await ToExport(Create(Fixture));

        var preview = vm.ExportPreview!;
        Assert.Contains("Night of 2026-10-21 at home", preview.Summary);
        Assert.Contains(preview.Summary, l => l.StartsWith("Primary: M31 Andromeda Galaxy") && l.Contains("L-Pro 19:47-05:47"));   // the 80% Moon never blocks M31 tonight (#250)
        Assert.Contains(preview.Warnings, w => w.StartsWith("The angle written is NINA's camera angle"));
        Assert.Empty(preview.Problems);
        Assert.True(vm.CanExport);
    }

    [Fact]
    [Trait("Requirement", "EXP-003")]
    public async Task The_flats_choice_starts_at_the_rule_and_the_owner_can_change_it()
    {
        var vm = await ToExport(Create(Fixture));
        Assert.Equal(FlatsPlacement.AfterCapture, vm.SelectedFlats.Placement);     // M31 is usable at dusk and there is a panel
        Assert.Contains("Flats after capture: L-Pro", string.Join("\n", vm.ExportPreview!.Summary));

        vm.SelectedFlats = vm.FlatsChoices.Single(c => c.Placement == FlatsPlacement.StartOfNight);
        Assert.Contains("Flats at the start of the night: L-Pro", string.Join("\n", vm.ExportPreview!.Summary));

        vm.SelectedFlats = vm.FlatsChoices.Single(c => c.Placement == FlatsPlacement.None);
        Assert.Contains("No flats", vm.ExportPreview!.Summary);
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public async Task A_backup_is_in_the_preview_when_there_is_one_and_can_be_left_out()
    {
        var vm = await ToExport(Create(Fixture, withBackupCandidate: true));
        Assert.True(vm.IncludeBackup);
        Assert.Contains(vm.ExportPreview!.Summary, l => l.StartsWith("Backup: North America Nebula"));

        vm.IncludeBackup = false;
        Assert.DoesNotContain(vm.ExportPreview!.Summary, l => l.StartsWith("Backup:"));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public async Task The_preview_follows_the_selected_target()
    {
        var vm = await ToExport(Create(Fixture));

        vm.SelectedPick = vm.Picks!.Rows.Single(r => r.Id == "NGC3031");

        Assert.Contains(vm.ExportPreview!.Summary, l => l.StartsWith("Primary: M81 Bode's Galaxy"));
    }

    // ---- refusing --------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public async Task Without_a_template_of_the_owners_the_simple_one_is_used()
    {
        var vm = await ToExport(Create(null));

        Assert.True(vm.CanExport);
        Assert.Empty(vm.ExportPreview!.Problems);
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public async Task With_a_template_that_is_not_there_the_export_is_refused_and_says_why()
    {
        var vm = await ToExport(Create(Path.Combine(_data.Folder, "gone.json")));

        Assert.False(vm.CanExport);
        Assert.Contains(vm.ExportPreview!.Problems, p => p.Contains("gone.json was not found"));

        await Run(vm.ExportCommand);
        Assert.False(Directory.Exists(Path.Combine(_data.Folder, "exports")));
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public async Task Choosing_a_template_applies_at_once_to_Preflight_and_Export_and_is_kept_for_the_next_start()
    {
        var local = Directory.CreateTempSubdirectory("asterly-local-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(_data.Folder, "rigs", "full.json"), FullRig);
            _data.WriteCatalogue();
            var expected = Path.GetFullPath(Path.Combine(_data.Folder, "nina", "gone.json"));
            var vm = await ToExport(new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, expected, localFolder: local)
            {
                SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
                SelectedRig = "full",
            });

            // #85: the messages name the real place once, in one form, and point to the button rather than a start-up flag.
            var problem = Assert.Single(vm.ExportPreview!.Problems);
            Assert.Contains(expected, problem);
            Assert.Contains("Choose template", problem);
            Assert.DoesNotContain("--template", problem);
            var row = vm.SelectedPreflight!.Rows.Single(r => r.Title == "NINA template");
            Assert.Contains(expected, row.Detail);
            Assert.DoesNotContain("astro-data/", row.Detail);

            vm.UseTemplate(Fixture);

            Assert.True(vm.CanExport);                                                     // no restart
            Assert.Empty(vm.ExportPreview!.Problems);
            Assert.Equal(10, vm.SelectedPreflight!.Rows.Single(r => r.Title == "NINA template").Signal.Value);
            Assert.Equal(Fixture, LocalPaths.Load(local).TemplatePath);                     // kept for the next start
        }
        finally
        {
            Directory.Delete(local, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public async Task A_template_that_lacks_groups_lists_each_missing_one()
    {
        var plain = Path.Combine(_data.Folder, "plain.json");
        File.WriteAllText(plain, """
            { "$id": "1", "$type": "NINA.Sequencer.Container.SequenceRootContainer, NINA.Sequencer",
              "Items": { "$id": "2", "$values": [ { "$id": "3", "$type": "NINA.Sequencer.Container.StartAreaContainer, NINA.Sequencer" },
                { "$id": "4", "$type": "NINA.Sequencer.Container.TargetAreaContainer, NINA.Sequencer", "Items": { "$id": "5", "$values": [] } },
                { "$id": "6", "$type": "NINA.Sequencer.Container.EndAreaContainer, NINA.Sequencer" } ] } }
            """);

        var vm = await ToExport(Create(plain));

        Assert.False(vm.CanExport);
        Assert.Contains("The template has no group named 'Asterly: target'.", vm.ExportPreview!.Problems);

        // #486: said in words first; the page offers the simple template, and one press makes the export possible.
        Assert.StartsWith("This is a NINA sequence without the groups Asterly fills in.", vm.ExportPreview!.Problems[0]);
        Assert.True(vm.CanUseSimpleTemplate);
        vm.UseSimpleTemplateCommand.Execute(null);
        Assert.True(vm.CanExport);
        Assert.False(vm.CanUseSimpleTemplate);
    }

    [AvaloniaFact]
    [Trait("Requirement", "EXP-001")]
    public async Task The_targets_values_are_shown_and_copied_and_a_refused_template_offers_the_simple_one()
    {
        var ordinary = Path.Combine(_data.Folder, "ordinary.json");
        File.WriteAllText(ordinary, """
            { "$id": "1", "$type": "NINA.Sequencer.Container.SequenceRootContainer, NINA.Sequencer",
              "Items": { "$id": "2", "$values": [ { "$id": "3", "$type": "NINA.Sequencer.Container.StartAreaContainer, NINA.Sequencer" },
                { "$id": "4", "$type": "NINA.Sequencer.Container.TargetAreaContainer, NINA.Sequencer", "Items": { "$id": "5", "$values": [] } },
                { "$id": "6", "$type": "NINA.Sequencer.Container.EndAreaContainer, NINA.Sequencer" } ] } }
            """);
        var model = Create(ordinary);
        string? copied = null;
        model.CopyText = text => { copied = text; return Task.CompletedTask; };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Export");
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "UseSimpleTemplateButton").IsEffectivelyVisible);
        Assert.Equal(new[] { "RA (J2000)", "Dec (J2000)", "Camera angle" }, model.TargetValues!.Select(v => v.Name));   // the lanes have the times
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "export-ordinary-sequence.png"));

        await Run(model.CopyTargetCommand);
        Assert.Contains("RA (J2000): 00h 42m 44", copied);
        Assert.Contains("Times: L-Pro 19:47", copied);
        Assert.Equal("Copied", model.TargetCopied);

        model.UseSimpleTemplateCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.CanExport);
        Assert.Null(model.TargetCopied);
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "export-target-values.png"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "CAT-006")]
    public async Task A_smart_telescope_gets_the_values_to_type_into_its_own_app()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "equipment", "smarttelescopes"));
        File.WriteAllText(Path.Combine(_data.Folder, "equipment", "smarttelescopes", "seestar.json"), """
            { "schemaVersion": 1, "name": "ZWO Seestar S50", "focalLengthMm": 250, "apertureMm": 50, "sensorWidthMm": 5.6, "sensorHeightMm": 3.2,
              "pixelSizeUm": 2.9, "minAltitudeDeg": 35, "mount": "altAz" }
            """);
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "smart.json"),
            """{ "schemaVersion": 1, "name": "smart", "smartTelescope": { "part": "seestar" }, "flatsMethod": "sky" }""");
        var model = Create(null);
        model.SelectedRig = "smart";
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Export");
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("does not run NINA", Assert.Single(model.ExportPreview!.Problems));
        Assert.False(model.CanUseSimpleTemplate);                                       // another template would not help
        Assert.Equal(new[] { "RA (J2000)", "Dec (J2000)", "Times" }, model.TargetValues!.Select(v => v.Name));
        window.CaptureRenderedFrame()!.Save(Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots", "export-smart-telescope.png"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-004")]
    public async Task A_target_the_Rig_has_no_filter_for_is_listed_last_with_a_chip_and_never_chosen_first()
    {
        var model = Create(null, withBackupCandidate: true);
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "full.json"),
            FullRig.Replace("\"narrowband\", \"role\": \"dualBand\"", "\"broadband\"", StringComparison.Ordinal));
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("NGC7000", model.Picks!.Rows[^1].Id);
        Assert.NotEqual("NGC7000", model.SelectedPick!.Id);
        Assert.DoesNotContain(model.BestPicks, b => b.Pick.Id == "NGC7000");
        Assert.Contains("Needs a filter the Rig does not have", Texts(window));
        Assert.Contains("needs NB filter", Texts(window));
        window.CaptureRenderedFrame()!.Save(Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots", "pick-needs-filter.png"));
        window.Close();
    }

    // ---- exporting -------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-005")]
    public async Task Exporting_writes_one_file_for_the_night_and_says_where()
    {
        var vm = await ToExport(Create(Fixture));

        await Run(vm.ExportCommand);

        var path = Path.Combine(_data.Folder, "exports", "2026-10-21-NGC0224.json");
        Assert.True(File.Exists(path));
        Assert.Matches(@"^Written \d\d:\d\d ✓ ", vm.ExportFileNote);              // #257: done, not an overwrite still to come
        Assert.EndsWith(Path.GetFileName(path), vm.ExportFileNote);          // #285: the name; Open folder shows where
        Assert.Equal("Asterly 2026-10-21 M31 Andromeda Galaxy", JsonNode.Parse(File.ReadAllText(path))!["Name"]!.GetValue<string>());
        // #119: Today's Outputs lists it at once, not only after another night is planned.
        Assert.Equal(new[] { "2026-10-21-NGC0224.json" }, vm.RecentExports);
    }

    [Fact]
    [Trait("Requirement", "EXP-005")]
    public async Task Outputs_lists_only_the_exports_of_the_shown_night()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "exports"));
        File.WriteAllText(Path.Combine(_data.Folder, "exports", "2026-10-20-NGC7000.json"), "{}");

        var vm = await ToExport(Create(Fixture));

        Assert.Empty(vm.RecentExports);                                   // another night's file is not this night's output
    }

    // ---- what is drawn ---------------------------------------------------------------------------------------------

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "EXP-001")]
    public async Task The_export_stage_shows_the_summary_the_warnings_and_a_button_that_writes_the_file()
    {
        var model = Create(Fixture);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Export");
        Dispatcher.UIThread.RunJobs();

        // #126, #285: the flats from the plan (the lanes draw the targets); the file by its name; the primary button names what it does.
        var texts = Texts(window);
        Assert.DoesNotContain(texts, t => t.StartsWith("NGC0224: "));
        Assert.Contains(texts, t => t.StartsWith("Flats "));
        const string file = "2026-10-21-NGC0224.json";
        Assert.Contains($"Writes {file}.", texts);
        Assert.Contains("Export file", texts);
        // #258: the warnings fold into one line under the export row.
        Assert.DoesNotContain(texts, t => t.StartsWith("Warning: The angle written is NINA's camera angle"));
        window.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "ExportWarnings").IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(Texts(window), t => t.StartsWith("Warning: The angle written is NINA's camera angle"));
        // #130: Export works on the current target (the toolbar chip) without a list of its own, and draws the stretches it writes.
        Assert.False(window.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "TargetListPanel").IsVisible);
        Assert.True(window.GetVisualDescendants().OfType<ExportLanesView>().Single(b => b.Name == "ExportLanes").IsEffectivelyVisible);
        Assert.NotEmpty(model.ExportLanes!.Lanes[0].Stretches);

        var shot = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        shot.Save(Path.Combine(folder, "export.png"));

        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportButton");
        Assert.True(button.IsEffectivelyEnabled);
        await Run(model.ExportCommand);
        Dispatcher.UIThread.RunJobs();
        // #257: right after writing, the page says it is written and keeps the plain label.
        Assert.Contains(Texts(window), t => t.StartsWith("Written ") && t.EndsWith($"✓ {file}"));
        Assert.Contains("Export file", Texts(window));
        Assert.DoesNotContain("Export and replace the file", Texts(window));
        Assert.True(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OpenExportFolderButton").IsEffectivelyEnabled);

        // Once an option changes, a second export says it replaces the first (#126).
        model.SelectedFlats = model.FlatsChoices.First(c => c != model.SelectedFlats);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Export and replace the file", Texts(window));
        Assert.Contains(Texts(window), t => t.StartsWith($"Replaces {file}, written "));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_export_stage_is_only_red_on_black_at_night()
    {
        var model = Create(Path.Combine(_data.Folder, "gone.json"));
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        model.IsNightMode = true;
        window.FindControl<ListBox>("StageRail")!.Select("Export");
        Dispatcher.UIThread.RunJobs();

        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "night-export.png");
        frame.Save(path);

        NightModeTests.AssertOnlyRedAndBlack(path);
        Assert.Contains(Texts(window), t => t.StartsWith("Not exported: The template file"));
    }
}
