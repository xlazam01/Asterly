using Avalonia;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;

namespace Planner.App.Tests;

/// <summary>Settings and the profile editors after the UX review of 2026-11-16: #391 (new Rig), #394 (time zone), #395 (cues and checks).</summary>
public sealed class SettingsFormAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
    }

    // ---- #391: a new Rig -------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_new_Rig_starts_with_every_slot_at_None_and_says_so_in_the_slot_words()
    {
        var editor = Create().Settings.RigEditor;
        editor.Selected = "main";
        Assert.True(editor.HasInlineSections);                                // main keeps its equipment in its own file

        editor.NewCommand.Execute(null);

        Assert.True(editor.IsNew);
        Assert.All(new[] { editor.ScopePart, editor.CameraPart, editor.FilterSetPart, editor.MountPart, editor.RotatorPart, editor.SmartTelescopePart },
            slot => Assert.Equal("", slot));
        Assert.False(editor.HasInlineSections);                              // no "convert to parts" for a Rig with no file
        Assert.Equal("None", Words(editor.ScopePart, isNew: true));
        Assert.Equal("In this Rig's file (convert to parts)", Words("", isNew: false));
        Assert.Equal("ed100", Words("ed100", isNew: true));
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_new_Rig_opened_from_Settings_with_a_parts_Rig_in_the_rail_starts_with_every_slot_at_None()
    {
        // The path of the live app (#391): a Rig built from parts is chosen in the rail, Settings opens on it, then New Rig.
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.ConvertToPartsCommand.Execute(null);
        editor.SaveCommand.Execute(null);
        Assert.False(editor.HasInlineSections);
        Assert.NotEqual("", editor.ScopePart);
        model.SelectedRig = "main";

        model.IsSettingsOpen = true;
        Assert.Equal("main", editor.Selected);
        Assert.NotEqual("", editor.CameraPart);
        editor.NewCommand.Execute(null);

        Assert.True(editor.IsNew);
        Assert.All(new[] { editor.ScopePart, editor.CameraPart, editor.FilterSetPart, editor.MountPart, editor.RotatorPart, editor.SmartTelescopePart },
            slot => Assert.Equal("", slot));
        Assert.All(RigPartSections(editor), section => Assert.Equal("", section.Part));
        Assert.Equal("", editor.ScopeName);
        Assert.Equal("", editor.CameraName);
        Assert.Single(editor.Filters);
        Assert.Equal("", editor.Filters[0].Name);

        editor.SaveCommand.Execute(null);                                    // "Filter 1 has no name" is the new Rig's own blank filter line
        Assert.Contains("Name is empty", editor.Message);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_slot_dropdowns_show_None_after_New_Rig_with_a_parts_Rig_in_the_rail()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.ConvertToPartsCommand.Execute(null);
        editor.SaveCommand.Execute(null);
        model.SelectedRig = "main";
        var window = new Planner.App.Views.MainWindow { DataContext = model, Width = 1440, Height = 1300 };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Rigs";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var scope = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ComboBox>().Single(c => c.Name == "RigScopePartChoice");
        Assert.NotEqual("", scope.SelectedItem);

        editor.NewCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        foreach (var name in new[] { "RigScopePartChoice", "RigCameraPartChoice", "RigFilterSetPartChoice", "RigReducerPartChoice" })
        {
            var box = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ComboBox>().Single(c => c.Name == name);
            Assert.True(box.SelectedItem is "" or null, $"{name} shows {box.SelectedItem}");
        }

        Assert.Equal("", editor.ScopePart);
        window.Close();
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_Site_and_Rig_fields_end_where_the_Basic_fields_end_and_a_shared_part_is_marked_at_its_slot()
    {
        var model = Create();
        var rigs = model.Settings.RigEditor;
        rigs.ConvertToPartsCommand.Execute(null);
        rigs.SaveCommand.Execute(null);
        rigs.NewCommand.Execute(null);
        rigs.Name = "second";
        rigs.ScopeName = "Lens";
        rigs.FocalLength = "135";
        rigs.CameraPart = rigs.CameraParts[1];
        rigs.FilterSetPart = rigs.FilterSetParts[1];
        rigs.SaveCommand.Execute(null);
        var window = new Planner.App.Views.MainWindow { DataContext = model, Width = 1440, Height = 1300 };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;

        double Right<T>(string name) where T : Avalonia.Controls.Control
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var c = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<T>().First(x => x.Name == name && x.IsEffectivelyVisible);
            return c.TranslatePoint(new Avalonia.Point(c.Bounds.Width, 0), window)!.Value.X;
        }

        model.Settings.SelectedTab = "Basic";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var basic = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.TextBox>()
            .Where(b => b.IsEffectivelyVisible && b.DataContext is SettingRow).Max(b => b.TranslatePoint(new Avalonia.Point(b.Bounds.Width, 0), window)!.Value.X);
        model.Settings.SelectedTab = "Sites";
        Assert.Equal(basic, Right<Avalonia.Controls.TextBox>("SiteLatitudeInput"), 1);
        Assert.Equal(basic, Right<Avalonia.Controls.TextBox>("SiteMinAltitudeInput"), 1);
        model.Settings.SelectedTab = "Rigs";
        Assert.Equal(basic, Right<Avalonia.Controls.ComboBox>("RigCameraPartChoice"), 1);

        var texts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.Text is not null).Select(t => t.Text!).ToList();
        Assert.DoesNotContain(texts, t => t.Contains("a change here changes them too"));
        Assert.Equal("Shared with second", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ContentControl>()
            .Single(c => c.Name == "RigCameraShared").Content is string s ? $"Shared with {s}" : "");
        Assert.False(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ContentControl>()
            .Single(c => c.Name == "RigScopeShared").IsVisible);
        window.Close();
    }

    private static IEnumerable<ExtraSectionViewModel> RigPartSections(RigEditorViewModel editor) =>
        new[] { editor.ReducerSection, editor.GuideScopeSection, editor.GuideCameraSection, editor.FocuserSection, editor.FlatPanelSection, editor.PowerBoxSection };

    private static string? Words(string part, bool isNew) =>
        RigEditorViewModel.SlotWords.Convert(new object?[] { part, isNew }, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture) as string;

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_refused_save_marks_each_problem_at_its_field_and_an_edit_takes_the_mark_away()
    {
        var editor = Create().Settings.RigEditor;
        editor.NewCommand.Execute(null);
        Assert.StartsWith("A new Rig:", editor.Message);                     // the view shows it at the top of the form

        editor.SaveCommand.Execute(null);

        Assert.True(editor.IsDirty);
        Assert.Equal("Name is empty.", editor.Errors.Name);
        Assert.Contains("Telescope is empty.", editor.Errors.Scope);
        Assert.Contains("Focal length is empty.", editor.Errors.Scope);
        Assert.Contains("Camera is empty.", editor.Errors.Camera);
        Assert.Contains("Sensor width is empty.", editor.Errors.Camera);
        Assert.Contains("Filter 1 has no name.", editor.Errors.FilterSet);
        Assert.Null(editor.Errors.Light);
        Assert.StartsWith("Nothing was saved: Name is empty.", editor.Message);  // the bar keeps the whole list

        editor.Name = "second";
        Assert.True(editor.Errors.IsEmpty);                                  // marks go with the next edit; Save checks again
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Light_frame_problems_are_marked_in_the_light_frame_slot()
    {
        var editor = Create().Settings.RigEditor;
        editor.Selected = "main";
        editor.LightExposure = "0";
        editor.LightBinning = "9";
        editor.SaveCommand.Execute(null);

        Assert.Equal("Light exposure must be from 0.1 to 3600 s. Binning must be from 1 to 4.", editor.Errors.Light);
        Assert.Null(editor.Errors.Scope);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_Rig_and_Site_editors_open_on_the_rail_choice_unless_they_hold_unsaved_edits()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "second.json"), TestData.MainRig.Replace("\"main\"", "\"second\""));
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "away.json"), TestData.HomeSite.Replace("\"home\"", "\"away\""));
        var model = Create();

        model.SelectedRig = "second";
        model.SelectedSite = "away";
        model.IsSettingsOpen = true;

        Assert.Equal("second", model.Settings.RigEditor.Selected);
        Assert.Equal("away", model.Settings.SiteEditor.Selected);

        // An editor with unsaved edits keeps what it shows.
        model.IsSettingsOpen = false;
        model.Settings.RigEditor.ScopeName = "Edited";
        model.SelectedRig = "main";
        model.IsSettingsOpen = true;
        Assert.Equal("second", model.Settings.RigEditor.Selected);
        Assert.Equal("Edited", model.Settings.RigEditor.ScopeName);
    }

    // ---- #394: a new Site's time zone ------------------------------------------------------------------------------

    [Theory]
    [Trait("Requirement", "UI-007")]
    [InlineData("Central Europe Standard Time", "CZ", "Europe/Prague")]       // the Windows id alone maps to Europe/Budapest
    [InlineData("Central Europe Standard Time", "HU", "Europe/Budapest")]
    [InlineData("Europe/Prague", "CZ", "Europe/Prague")]                      // already an IANA id (Linux, macOS)
    public void A_new_Site_takes_the_zone_of_the_computers_region(string localId, string region, string expected) =>
        Assert.Equal(expected, SiteEditorViewModel.SystemTimeZone(localId, region, "Europe/Vienna"));

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_zone_with_no_IANA_name_falls_back_to_the_zone_of_the_Site_shown()
    {
        Assert.Equal("Europe/Prague", SiteEditorViewModel.SystemTimeZone("No Such Standard Time", "CZ", "Europe/Prague"));
        Assert.Equal("", SiteEditorViewModel.SystemTimeZone("No Such Standard Time", "CZ", null));
    }

    // ---- #395: checks, cues and messages -------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_line_is_checked_as_it_is_typed_and_shows_its_range_before_that()
    {
        var settings = Create().Settings;
        var pick = settings.Rows.Single(r => r.Key == "pickListLength");
        Assert.Equal("5 to 100", pick.Placeholder);
        Assert.Null(pick.Error);

        pick.Text = "abc";
        Assert.Equal("Enter a whole number from 5 to 100.", pick.Error);       // before any Save
        pick.Text = "40";
        Assert.Null(pick.Error);

        var wind = settings.Groups.SelectMany(g => g.Rows).Single(r => r.Key == "windWarningMs");
        Assert.Equal("1 to 40", wind.Placeholder);
        wind.Text = "0";
        Assert.Equal("Enter a number from 1 to 40.", wind.Error);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void The_gear_dot_shows_while_Settings_holds_unsaved_changes_on_any_page()
    {
        var model = Create();
        Assert.False(model.HasUnsavedSettings);
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        model.Settings.Rows.Single(r => r.Key == "recentLimit").Text = "12";
        Assert.True(model.HasUnsavedSettings);
        Assert.Contains(nameof(MainViewModel.HasUnsavedSettings), raised);

        model.IsSettingsOpen = true;
        model.IsSettingsOpen = false;                                           // Back keeps the draft, and the dot says so
        Assert.True(model.HasUnsavedSettings);

        model.Settings.RevertCommand.Execute(null);
        Assert.False(model.HasUnsavedSettings);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Error_lines_are_for_tabs_with_changes_only_and_save_messages_clear_on_a_tab_switch()
    {
        var settings = Create().Settings;
        settings.Rows.Single(r => r.Key == "pickListLength").Text = "abc";      // Basic changed; Expert did not

        settings.SaveCommand.Execute(null);

        Assert.Equal(new[] { "Basic" }, settings.SaveResults.Select(r => r.Tab));
        Assert.DoesNotContain("Expert", settings.Message);

        // Expert changed too: it is told its part waits for the marked lines on Basic.
        settings.Groups[0].Rows[0].Text = settings.Groups[0].Rows[0].DefaultText + "0";
        settings.Groups[0].Rows[0].Text = settings.Groups[0].Rows[0].DefaultText == "1" ? "2" : "1";
        settings.SaveCommand.Execute(null);
        Assert.Contains(settings.SaveResults, r => r.Tab == "Expert" && r.Text.Contains("marked lines on Basic"));

        settings.SelectedTab = "Rigs";
        Assert.False(settings.HasSaveResults);
        Assert.Null(settings.Message);
    }
}
